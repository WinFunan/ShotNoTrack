// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Avalonia.Threading;
using ShotNoTrack.Core;
using ShotNoTrack.Services;

namespace ShotNoTrack.Desktop;

/// <summary>
/// Windows CNG-backed header-key protector, the desktop counterpart of
/// AndroidHeaderKeyProtector. A non-exportable RSA-2048 key persisted in a CNG
/// key storage provider wraps the random 32-byte vault header key with
/// RSA-OAEP-SHA256. The Microsoft Platform Crypto Provider (TPM) is preferred;
/// if it is unavailable or cannot create the key, the Microsoft Software Key
/// Storage Provider is used as a fallback.
///
/// The CNG-wrapped blob is larger than the v4 header's fixed 60-byte Keystore
/// wrap slot, so the blob is stored in a local wrap file next to the vault and
/// the vault header slot holds a random 60-byte lookup token that is also
/// authenticated inside the RSA plaintext together with format version and
/// provider id. Losing or tampering with the local wrap file simply falls back
/// to the external recovery key; the recovery-key wrap in the vault header is
/// never modified.
///
/// Production protection is TPM-only: if the Platform Crypto Provider is
/// unavailable or cannot complete a TPM key, the protector fails closed and
/// the UI keeps using the recovery key instead of silently downgrading to the
/// software KSP. The optional software fallback is reserved for the isolated
/// --self-test-cng diagnostic path. Before any wrap or unwrap, Windows Hello
/// user-presence verification is required through UserConsentVerifierInterop;
/// cancellation/failure returns null or throws OperationCanceledException and
/// falls back to the recovery key.
/// </summary>
public sealed class WindowsCngHeaderKeyProtector : IVaultHeaderKeyProtector, IHeaderKeyProtectorInfo
{
    private const string DefaultKeyName = "ShotNoTrack_VaultHeader_v4";
    private const string WrapFileName = "vault_header.cngwrap";
    private const int RsaKeyBits = 2048;
    private const int RsaCiphertextSize = RsaKeyBits / 8;
    private const int TokenSize = VaultLayout.EnvelopeKeystoreWrapSize; // 60 bytes
    private const int HeaderKeySize = VaultLayout.HeaderKeySize; // 32 bytes
    private const int PayloadMetadataSize = 2; // version + provider id
    private const int PayloadSize = PayloadMetadataSize + TokenSize + HeaderKeySize; // 94 bytes
    private const byte PayloadVersion = 1;
    private const byte ProviderPlatform = 1;
    private const byte ProviderSoftware = 2;
    private const byte FormatVersion = 1;
    private const int FileHeaderSize = 8 + 1 + 1 + 2 + TokenSize + 4;
    private const int MaxFileSize = 16 * 1024;
    private const string WrapMagic = "SNTCNG01";

    private static readonly ProviderCandidate[] ProviderCandidates =
    {
        new(WindowsCngNative.PlatformProvider, ProviderPlatform, IsPlatformProvider: true),
        new(WindowsCngNative.SoftwareProvider, ProviderSoftware, IsPlatformProvider: false),
    };

    private readonly string _keyName;
    private readonly string? _wrapFilePathOverride;
    private readonly Func<IntPtr>? _windowHandleProvider;
    private readonly bool _requireUserPresence;
    private readonly ProviderCandidate[] _allowedProviders;
    private readonly Lazy<bool> _isAvailable;

    public WindowsCngHeaderKeyProtector()
        : this(DefaultKeyName, wrapFilePathOverride: null)
    {
    }

    /// <summary>
    /// Production constructor used by the Desktop runtime. Requires Windows
    /// Hello presence and only accepts the TPM-backed Platform Crypto Provider.
    /// </summary>
    public WindowsCngHeaderKeyProtector(Func<IntPtr> windowHandleProvider)
        : this(
            DefaultKeyName,
            wrapFilePathOverride: null,
            windowHandleProvider,
            requireUserPresence: true,
            allowSoftwareFallback: false)
    {
    }

    /// <summary>
    /// Test seam used by the built-in --self-test-cng mode and unit-style
    /// diagnostics. Production callers use the parameterless or window-handle
    /// constructor.
    /// </summary>
    internal WindowsCngHeaderKeyProtector(
        string keyName,
        string? wrapFilePathOverride,
        Func<IntPtr>? windowHandleProvider = null,
        bool requireUserPresence = true,
        bool allowSoftwareFallback = false)
    {
        if (string.IsNullOrWhiteSpace(keyName))
        {
            throw new ArgumentException("CNG key name is required.", nameof(keyName));
        }

        _keyName = keyName;
        _wrapFilePathOverride = wrapFilePathOverride;
        _windowHandleProvider = windowHandleProvider;
        _requireUserPresence = requireUserPresence;
        _allowedProviders = allowSoftwareFallback
            ? ProviderCandidates
            : new[] { ProviderCandidates[0] };
        _isAvailable = new Lazy<bool>(ProbeAvailable, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public bool IsAvailable => _isAvailable.Value;

    public string? ActiveProviderName => GetActiveProviderId() switch
    {
        ProviderPlatform => "Microsoft Platform Crypto Provider (TPM)",
        ProviderSoftware => "Microsoft Software Key Storage Provider",
        _ => null,
    };

    public bool IsHardwareBacked => GetActiveProviderId() == ProviderPlatform;

    public bool HasKeystoreKey
    {
        get
        {
            if (!IsAvailable)
            {
                return false;
            }

            try
            {
                var path = TryGetWrapFilePath();
                if (path is null || !File.Exists(path))
                {
                    return false;
                }

                var record = TryReadWrapRecord(path);
                if (record is null)
                {
                    return false;
                }

                if (!IsProviderAllowed(record.Provider))
                {
                    return false;
                }

                var providerName = GetProviderName(record.Provider);
                if (providerName is null)
                {
                    return false;
                }

                if (!TryOpenPersistedKey(providerName, _keyName, out var providerHandle, out var keyHandle))
                {
                    return false;
                }

                try
                {
                    return true;
                }
                finally
                {
                    WindowsCngNative.NCryptFreeObject(keyHandle);
                    WindowsCngNative.NCryptFreeObject(providerHandle);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"CNG key presence check failed: {ex.Message}");
                return false;
            }
        }
    }

    // The Windows implementation has no legacy Android 10 time-bound key
    // migration; every CNG key is already created with the current policy.
    public bool NeedsKeyUpgrade => false;

    public async Task<byte[]> WrapHeaderKeyAsync(byte[] headerKey)
    {
        if (headerKey.Length != HeaderKeySize)
        {
            throw new ArgumentException("Header key must be 32 bytes.", nameof(headerKey));
        }

        if (!IsAvailable)
        {
            throw new NotSupportedException("Windows CNG key storage is unavailable.");
        }

        if (!await RequireUserPresenceAsync(Localization.Current.WindowsHelloPromptWrap).ConfigureAwait(true))
        {
            throw new OperationCanceledException("Windows Hello verification was cancelled or failed.");
        }

        return await Task.Run(() => WrapCore(headerKey)).ConfigureAwait(true);
    }

    public async Task<byte[]?> UnwrapHeaderKeyAsync(byte[] keystoreWrap)
    {
        if (keystoreWrap.Length != TokenSize || !IsAvailable)
        {
            return null;
        }

        if (!await RequireUserPresenceAsync(Localization.Current.WindowsHelloPromptUnwrap).ConfigureAwait(true))
        {
            return null;
        }

        return await Task.Run(() => UnwrapCore(keystoreWrap)).ConfigureAwait(true);
    }

    private async Task<bool> RequireUserPresenceAsync(string message)
    {
        if (!_requireUserPresence)
        {
            return true;
        }

        if (!Dispatcher.UIThread.CheckAccess())
        {
            var completion = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    completion.TrySetResult(await RequireUserPresenceCoreAsync(message).ConfigureAwait(true));
                }
                catch (Exception ex)
                {
                    completion.TrySetException(ex);
                }
            });
            return await completion.Task.ConfigureAwait(true);
        }

        return await RequireUserPresenceCoreAsync(message).ConfigureAwait(true);
    }

    private async Task<bool> RequireUserPresenceCoreAsync(string message)
    {
        var handleProvider = _windowHandleProvider;
        if (handleProvider is null)
        {
            return false;
        }

        var handle = handleProvider();
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        return await WindowsHelloConsent.VerifyAsync(handle, message).ConfigureAwait(true);
    }

    public void DeleteKeystoreKey()
    {
        // Always remove the local wrap file even if CNG is temporarily
        // unavailable, and try to delete the key from every known provider so
        // disabling the setting or a partial fallback cannot leave orphans.
        var path = TryGetWrapFilePath();
        if (path is not null)
        {
            // Best-effort overwrite before unlink; the file contains ciphertext
            // and the random lookup token, but avoid leaving stale copies.
            TryWipeAndDeleteFile(path);
            TryWipeAndDeleteFile(path + ".tmp");
        }

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        foreach (var candidate in ProviderCandidates)
        {
            TryDeletePersistedKey(candidate.Name, _keyName);
        }
    }

    private bool ProbeAvailable()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        foreach (var candidate in _allowedProviders)
        {
            IntPtr provider = IntPtr.Zero;
            try
            {
                var status = WindowsCngNative.NCryptOpenStorageProvider(out provider, candidate.Name, 0);
                if (!WindowsCngNative.IsSuccess(status) || provider == IntPtr.Zero)
                {
                    continue;
                }

                if (WindowsCngNative.IsSuccess(
                        WindowsCngNative.NCryptIsAlgSupported(
                            provider,
                            WindowsCngNative.RsaAlgorithm,
                            0)))
                {
                    return true;
                }
            }
            catch (DllNotFoundException)
            {
                return false;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
            finally
            {
                if (provider != IntPtr.Zero)
                {
                    WindowsCngNative.NCryptFreeObject(provider);
                }
            }
        }

        return false;
    }

    private byte[] WrapCore(byte[] headerKey)
    {
        var token = RandomNumberGenerator.GetBytes(TokenSize);
        foreach (var candidate in _allowedProviders)
        {
            if (TryWrapWithProvider(candidate, token, headerKey, out _))
            {
                return token;
            }
        }

        throw new CryptographicException("No usable Windows CNG key storage provider could wrap the vault header key.");
    }

    private bool TryWrapWithProvider(
        ProviderCandidate candidate,
        byte[] token,
        byte[] headerKey,
        out byte[] tokenToReturn)
    {
        tokenToReturn = token;
        IntPtr provider = IntPtr.Zero;
        IntPtr key = IntPtr.Zero;
        var success = false;
        var payload = new byte[PayloadSize];
        payload[0] = PayloadVersion;
        payload[1] = candidate.Id;
        token.AsSpan().CopyTo(payload.AsSpan(PayloadMetadataSize, TokenSize));
        headerKey.AsSpan().CopyTo(payload.AsSpan(PayloadMetadataSize + TokenSize, HeaderKeySize));
        try
        {
            if (!WindowsCngNative.IsSuccess(
                    WindowsCngNative.NCryptOpenStorageProvider(out provider, candidate.Name, 0)) ||
                provider == IntPtr.Zero)
            {
                return false;
            }

            // Remove any previous key with this name before generating a fresh
            // one so enabling protection never reuses an old or partial key.
            TryDeletePersistedKey(provider, _keyName);

            var status = WindowsCngNative.NCryptCreatePersistedKey(
                provider,
                out key,
                WindowsCngNative.RsaAlgorithm,
                _keyName,
                0,
                0);
            if (!WindowsCngNative.IsSuccess(status) || key == IntPtr.Zero)
            {
                return false;
            }

            if (!TrySetDwordProperty(key, WindowsCngNative.LengthProperty, RsaKeyBits) ||
                !TrySetDwordProperty(key, WindowsCngNative.ExportPolicyProperty, 0) ||
                !TrySetDwordProperty(key, WindowsCngNative.KeyUsageProperty, WindowsCngNative.NcryptAllowDecryptFlag))
            {
                return false;
            }

            if (candidate.IsPlatformProvider &&
                !TrySetDwordProperty(key, WindowsCngNative.PcpKeyUsagePolicyProperty, WindowsCngNative.NcryptPcpEncryptionKey))
            {
                return false;
            }

            status = WindowsCngNative.NCryptFinalizeKey(key, WindowsCngNative.NcryptSilentFlag);
            if (!WindowsCngNative.IsSuccess(status))
            {
                return false;
            }

            if (!TryRsaOaepEncrypt(key, payload, out var wrapped))
            {
                return false;
            }

            byte[] blob;
            try
            {
                blob = BuildWrapFile(candidate.Id, token, wrapped);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(wrapped);
            }

            try
            {
                WriteWrapFile(blob);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(blob);
            }

            success = true;
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"CNG wrap with {candidate.Name} failed: {ex.Message}");
            return false;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
            if (key != IntPtr.Zero)
            {
                if (!success)
                {
                    // Remove any newly created key object (including an
                    // unfinalized one) and free the handle on failure.
                    if (!WindowsCngNative.IsSuccess(
                            WindowsCngNative.NCryptDeleteKey(key, WindowsCngNative.NcryptSilentFlag)))
                    {
                        WindowsCngNative.NCryptFreeObject(key);
                    }
                }
                else
                {
                    // On success the key stays persisted; release only the handle.
                    WindowsCngNative.NCryptFreeObject(key);
                }
            }

            if (provider != IntPtr.Zero)
            {
                WindowsCngNative.NCryptFreeObject(provider);
            }
        }
    }

    private byte[]? UnwrapCore(byte[] keystoreWrap)
    {
        string? path = null;
        WrapRecord? record = null;
        IntPtr provider = IntPtr.Zero;
        IntPtr key = IntPtr.Zero;
        var plaintext = new byte[PayloadSize];
        try
        {
            path = TryGetWrapFilePath();
            if (path is null)
            {
                return null;
            }

            record = TryReadWrapRecord(path);
            if (record is null ||
                !IsProviderAllowed(record.Provider) ||
                !CryptographicOperations.FixedTimeEquals(record.Token, keystoreWrap))
            {
                return null;
            }

            var providerName = GetProviderName(record.Provider);
            if (providerName is null)
            {
                return null;
            }

            if (!WindowsCngNative.IsSuccess(
                    WindowsCngNative.NCryptOpenStorageProvider(out provider, providerName, 0)) ||
                provider == IntPtr.Zero)
            {
                return null;
            }

            var status = WindowsCngNative.NCryptOpenKey(provider, out key, _keyName, 0, 0);
            if (!WindowsCngNative.IsSuccess(status) || key == IntPtr.Zero)
            {
                return null;
            }

            if (!TryRsaOaepDecrypt(key, record.Blob, plaintext))
            {
                return null;
            }

            // Format version, provider id, and lookup token are all
            // authenticated by RSA-OAEP as part of the plaintext. Reject any
            // mismatch before releasing the header key to the caller.
            if (plaintext[0] != PayloadVersion ||
                plaintext[1] != record.Provider ||
                !CryptographicOperations.FixedTimeEquals(
                    plaintext.AsSpan(PayloadMetadataSize, TokenSize),
                    keystoreWrap))
            {
                return null;
            }

            return plaintext.AsSpan(PayloadMetadataSize + TokenSize, HeaderKeySize).ToArray();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"CNG unwrap failed: {ex.Message}");
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            if (record is not null)
            {
                CryptographicOperations.ZeroMemory(record.Token);
                CryptographicOperations.ZeroMemory(record.Blob);
            }

            if (key != IntPtr.Zero)
            {
                WindowsCngNative.NCryptFreeObject(key);
            }

            if (provider != IntPtr.Zero)
            {
                WindowsCngNative.NCryptFreeObject(provider);
            }
        }
    }

    private static bool TryRsaOaepEncrypt(IntPtr key, byte[] plaintext, out byte[] ciphertext)
    {
        ciphertext = Array.Empty<byte>();
        var output = new byte[RsaCiphertextSize];
        var algId = Marshal.StringToHGlobalUni("SHA256");
        try
        {
            var padding = new WindowsCngNative.BcryptOaepPaddingInfo
            {
                pszAlgId = algId,
                pbLabel = IntPtr.Zero,
                cbLabel = 0,
            };

            var status = WindowsCngNative.NCryptEncrypt(
                key,
                plaintext,
                (uint)plaintext.Length,
                ref padding,
                output,
                (uint)output.Length,
                out var written,
                WindowsCngNative.NcryptPadOaepFlag);

            if (!WindowsCngNative.IsSuccess(status) || written != RsaCiphertextSize)
            {
                CryptographicOperations.ZeroMemory(output);
                return false;
            }

            ciphertext = output;
            return true;
        }
        finally
        {
            if (algId != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(algId);
            }
        }
    }

    private static bool TryRsaOaepDecrypt(IntPtr key, byte[] ciphertext, byte[] plaintextOutput)
    {
        if (ciphertext.Length != RsaCiphertextSize)
        {
            return false;
        }

        var algId = Marshal.StringToHGlobalUni("SHA256");
        try
        {
            var padding = new WindowsCngNative.BcryptOaepPaddingInfo
            {
                pszAlgId = algId,
                pbLabel = IntPtr.Zero,
                cbLabel = 0,
            };

            var status = WindowsCngNative.NCryptDecrypt(
                key,
                ciphertext,
                (uint)ciphertext.Length,
                ref padding,
                plaintextOutput,
                (uint)plaintextOutput.Length,
                out var written,
                WindowsCngNative.NcryptPadOaepFlag);

            return WindowsCngNative.IsSuccess(status) && written == (uint)PayloadSize;
        }
        finally
        {
            if (algId != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(algId);
            }
        }
    }

    private static bool TrySetDwordProperty(IntPtr key, string property, uint value)
    {
        var bytes = WindowsCngNative.DwordBytes(value);
        return WindowsCngNative.IsSuccess(
            WindowsCngNative.NCryptSetProperty(key, property, bytes, (uint)bytes.Length, 0));
    }

    private static bool TryOpenPersistedKey(
        string providerName,
        string keyName,
        out IntPtr provider,
        out IntPtr key)
    {
        provider = IntPtr.Zero;
        key = IntPtr.Zero;
        if (!WindowsCngNative.IsSuccess(
                WindowsCngNative.NCryptOpenStorageProvider(out provider, providerName, 0)) ||
            provider == IntPtr.Zero)
        {
            provider = IntPtr.Zero;
            return false;
        }

        if (!WindowsCngNative.IsSuccess(
                WindowsCngNative.NCryptOpenKey(provider, out key, keyName, 0, 0)) ||
            key == IntPtr.Zero)
        {
            WindowsCngNative.NCryptFreeObject(provider);
            provider = IntPtr.Zero;
            key = IntPtr.Zero;
            return false;
        }

        return true;
    }

    private static void TryDeletePersistedKey(string providerName, string keyName)
    {
        if (!WindowsCngNative.IsSuccess(
                WindowsCngNative.NCryptOpenStorageProvider(out var provider, providerName, 0)) ||
            provider == IntPtr.Zero)
        {
            return;
        }

        try
        {
            TryDeletePersistedKey(provider, keyName);
        }
        finally
        {
            WindowsCngNative.NCryptFreeObject(provider);
        }
    }

    private static void TryDeletePersistedKey(IntPtr provider, string keyName)
    {
        try
        {
            var status = WindowsCngNative.NCryptOpenKey(provider, out var key, keyName, 0, 0);
            if (!WindowsCngNative.IsSuccess(status) || key == IntPtr.Zero)
            {
                return;
            }

            // NCryptDeleteKey frees the key handle when it succeeds.
            status = WindowsCngNative.NCryptDeleteKey(key, WindowsCngNative.NcryptSilentFlag);
            if (!WindowsCngNative.IsSuccess(status))
            {
                WindowsCngNative.NCryptFreeObject(key);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"CNG delete key failed: {ex.Message}");
        }
    }

    private static string? GetProviderName(byte providerId) => providerId switch
    {
        ProviderPlatform => WindowsCngNative.PlatformProvider,
        ProviderSoftware => WindowsCngNative.SoftwareProvider,
        _ => null,
    };

    private bool IsProviderAllowed(byte providerId)
    {
        foreach (var candidate in _allowedProviders)
        {
            if (candidate.Id == providerId)
            {
                return true;
            }
        }

        return false;
    }

    private byte GetActiveProviderId()
    {
        var path = TryGetWrapFilePath();
        if (path is null)
        {
            return 0;
        }

        var record = TryReadWrapRecord(path);
        if (record is null)
        {
            return 0;
        }

        var providerId = record.Provider;
        CryptographicOperations.ZeroMemory(record.Token);
        CryptographicOperations.ZeroMemory(record.Blob);
        return providerId;
    }

    private string? TryGetWrapFilePath()
    {
        if (!string.IsNullOrWhiteSpace(_wrapFilePathOverride))
        {
            return _wrapFilePathOverride;
        }

        try
        {
            var vaultPath = VaultPaths.DefaultVaultPath;
            if (string.IsNullOrWhiteSpace(vaultPath))
            {
                return null;
            }

            var directory = Path.GetDirectoryName(vaultPath);
            return string.IsNullOrEmpty(directory)
                ? null
                : Path.Combine(directory, WrapFileName);
        }
        catch
        {
            return null;
        }
    }

    private static byte[] BuildWrapFile(byte provider, byte[] token, byte[] wrappedBlob)
    {
        var blob = new byte[FileHeaderSize + wrappedBlob.Length];
        var span = blob.AsSpan();
        System.Text.Encoding.ASCII.GetBytes(WrapMagic, span[..8]);
        span[8] = FormatVersion;
        span[9] = provider;
        span[10] = 0;
        span[11] = 0;
        token.AsSpan().CopyTo(span.Slice(12, TokenSize));
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(12 + TokenSize, 4), (uint)wrappedBlob.Length);
        wrappedBlob.AsSpan().CopyTo(span[FileHeaderSize..]);
        return blob;
    }

    private static WrapRecord? TryReadWrapRecord(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length < FileHeaderSize || info.Length > MaxFileSize)
            {
                return null;
            }

            var bytes = File.ReadAllBytes(path);
            try
            {
                if (bytes.Length < FileHeaderSize ||
                    bytes.Length > MaxFileSize)
                {
                    return null;
                }

                var span = bytes.AsSpan();
                if (!span[..8].SequenceEqual(System.Text.Encoding.ASCII.GetBytes(WrapMagic)) ||
                    span[8] != FormatVersion ||
                    (span[9] != ProviderPlatform && span[9] != ProviderSoftware) ||
                    span[10] != 0 ||
                    span[11] != 0)
                {
                    return null;
                }

                var blobLength = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(12 + TokenSize, 4));
                if (blobLength != RsaCiphertextSize ||
                    bytes.Length != FileHeaderSize + (int)blobLength)
                {
                    return null;
                }

                var token = span.Slice(12, TokenSize).ToArray();
                var wrappedBlob = span.Slice(FileHeaderSize, (int)blobLength).ToArray();
                return new WrapRecord(span[9], token, wrappedBlob);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
        catch
        {
            return null;
        }
    }

    private void WriteWrapFile(byte[] blob)
    {
        var path = TryGetWrapFilePath()
            ?? throw new InvalidOperationException("CNG wrap file path is unavailable.");
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporaryPath = path + ".tmp";
        try
        {
            using (var stream = new FileStream(
                temporaryPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None))
            {
                stream.Write(blob, 0, blob.Length);
                stream.Flush(true);
            }

            HardenWrapFileAcl(temporaryPath);
            File.Move(temporaryPath, path, overwrite: true);
        }
        catch
        {
            TryWipeAndDeleteFile(temporaryPath);
            throw;
        }
    }

    private static void HardenWrapFileAcl(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var currentUser = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("Could not resolve the current Windows user SID.");
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        // The newly created temp file is already owned by the current user;
        // setting an explicit protected DACL without changing ownership avoids
        // needing SeRestorePrivilege/WRITE_OWNER on locked-down accounts.
        security.AddAccessRule(new FileSystemAccessRule(
            currentUser,
            FileSystemRights.FullControl,
            AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            FileSystemRights.FullControl,
            AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            FileSystemRights.FullControl,
            AccessControlType.Allow));
        new FileInfo(path).SetAccessControl(security);
    }

    private static void TryWipeAndDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var length = new FileInfo(path).Length;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
                {
                    var zeros = new byte[Math.Min(Math.Max(length, 1), 4096)];
                    long remaining = length;
                    while (remaining > 0)
                    {
                        var count = (int)Math.Min(zeros.Length, remaining);
                        stream.Write(zeros, 0, count);
                        remaining -= count;
                    }

                    stream.Flush(true);
                }
            }
        }
        catch
        {
            // Best-effort overwrite; deletion below still runs.
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort deletion.
        }
    }

    private sealed record ProviderCandidate(string Name, byte Id, bool IsPlatformProvider);

    private sealed record WrapRecord(byte Provider, byte[] Token, byte[] Blob);
}
