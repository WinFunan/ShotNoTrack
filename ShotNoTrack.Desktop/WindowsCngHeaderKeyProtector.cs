// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Avalonia.Threading;
using ShotNoTrack.Core;
using ShotNoTrack.Services;

namespace ShotNoTrack.Desktop;

/// <summary>
/// Windows CNG-backed header-key protector for .sntw containers. A
/// non-exportable RSA-2048 key persisted in a CNG key storage provider wraps
/// the random 32-byte vault header key with RSA-OAEP-SHA256. The production
/// path uses only the Microsoft Platform Crypto Provider (TPM); failure fails
/// closed to the recovery key and never silently falls back to a software KSP.
/// The software provider is reserved for the isolated --self-test-cng path.
///
/// The Windows (.sntw) envelope profile reserves a 268-byte inline CNG wrap
/// slot inside the 512-byte header envelope, so there is no external
/// vault_header.cngwrap sidecar file. Slot layout:
///   version (1) | provider id (1) | lookup token (10) | RSA-OAEP ciphertext (256)
/// The RSA plaintext is 44 bytes:
///   payload version (1) | provider id (1) | lookup token (10) | header key (32)
/// Version, provider and token are authenticated by OAEP and must match the
/// plaintext before the header key is released.
///
/// Before every wrap/unwrap, Windows Hello user presence is required through
/// WinRT UserConsentVerifierInterop unless the user explicitly enables the
/// Settings compatibility option for systems where Hello cannot be configured
/// (for example an account without a password). The compatibility option only
/// removes this application-level presence prompt; it never enables a software
/// KSP or other fallback. This is an application-level gate; it is not
/// provider-enforced fresh cross-process authorization for direct CNG API calls
/// by a same-user process, and disabling it has the risks shown in Settings.
/// </summary>
public sealed class WindowsCngHeaderKeyProtector :
    IVaultHeaderKeyProtector,
    IHeaderKeyProtectorInfo,
    IVaultBoundHeaderKeyProtector,
    IUserPresenceConfigurableHeaderKeyProtector
{
    private const string DefaultKeyName = "ShotNoTrack_VaultHeader_v4";
    private const int RsaKeyBits = 2048;
    private const int RsaCiphertextSize = RsaKeyBits / 8;
    private const int TokenSize = VaultLayout.WindowsCngWrapTokenSize; // 10 bytes
    private const int HeaderKeySize = VaultLayout.HeaderKeySize; // 32 bytes
    private const int PayloadMetadataSize = 2; // payload version + provider id
    private const int PayloadSize = PayloadMetadataSize + TokenSize + HeaderKeySize; // 44 bytes
    private const byte PayloadVersion = 1;
    private const byte ProviderPlatform = 1;
    private const byte ProviderSoftware = 2;

    private static readonly ProviderCandidate[] ProviderCandidates =
    {
        new(WindowsCngNative.PlatformProvider, ProviderPlatform, IsPlatformProvider: true),
        new(WindowsCngNative.SoftwareProvider, ProviderSoftware, IsPlatformProvider: false),
    };

    private readonly string _keyName;
    private readonly Func<IntPtr>? _windowHandleProvider;
    private volatile bool _requireUserPresence;
    private readonly ProviderCandidate[] _allowedProviders;
    private readonly Lazy<bool> _isAvailable;
    private readonly object _activeVaultSync = new();
    private string? _activeVaultPath;
    private byte[]? _cachedKeystoreSlot;

    public WindowsCngHeaderKeyProtector()
        : this(DefaultKeyName, windowHandleProvider: null, requireUserPresence: true, allowSoftwareFallback: false)
    {
    }

    /// <summary>
    /// Production constructor used by the Desktop runtime. Requires Windows
    /// Hello presence and only accepts the TPM-backed Platform Crypto Provider.
    /// </summary>
    public WindowsCngHeaderKeyProtector(Func<IntPtr> windowHandleProvider)
        : this(
            DefaultKeyName,
            windowHandleProvider,
            requireUserPresence: true,
            allowSoftwareFallback: false)
    {
    }

    /// <summary>
    /// Test seam used by the built-in --self-test-cng mode and unit-style
    /// diagnostics. Production callers use the production constructors.
    /// </summary>
    internal WindowsCngHeaderKeyProtector(
        string keyName,
        Func<IntPtr>? windowHandleProvider = null,
        bool requireUserPresence = true,
        bool allowSoftwareFallback = false)
    {
        if (string.IsNullOrWhiteSpace(keyName))
        {
            throw new ArgumentException("CNG key name is required.", nameof(keyName));
        }

        _keyName = keyName;
        _windowHandleProvider = windowHandleProvider;
        _requireUserPresence = requireUserPresence;
        _allowedProviders = allowSoftwareFallback
            ? ProviderCandidates
            : new[] { ProviderCandidates[0] };
        _isAvailable = new Lazy<bool>(ProbeAvailable, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public bool IsAvailable => _isAvailable.Value;

    public bool NeedsKeyUpgrade => false;

    public bool RequiresUserPresence => _requireUserPresence;

    public void SetRequiresUserPresence(bool required)
    {
        _requireUserPresence = required;
    }

    public string? ActiveProviderName => GetActiveProviderId() switch
    {
        ProviderPlatform => "Microsoft Platform Crypto Provider (TPM)",
        ProviderSoftware => "Microsoft Software Key Storage Provider",
        _ => null,
    };

    public bool IsHardwareBacked => GetActiveProviderId() == ProviderPlatform;

    public void SetActiveVaultPath(string? vaultPath)
    {
        var normalized = string.IsNullOrWhiteSpace(vaultPath) ? null : vaultPath;
        lock (_activeVaultSync)
        {
            if (!string.Equals(_activeVaultPath, normalized, StringComparison.Ordinal))
            {
                ClearCachedSlotLocked();
                _activeVaultPath = normalized;
            }
        }
    }

    public void SetActiveKeystoreSlot(byte[]? keystoreSlot)
    {
        lock (_activeVaultSync)
        {
            ClearCachedSlotLocked();
            if (keystoreSlot is { Length: > 0 })
            {
                _cachedKeystoreSlot = (byte[])keystoreSlot.Clone();
            }
        }
    }

    private byte[]? GetActiveSlotCopy()
    {
        string? path;
        lock (_activeVaultSync)
        {
            if (_cachedKeystoreSlot is not null)
            {
                return (byte[])_cachedKeystoreSlot.Clone();
            }

            path = _activeVaultPath;
        }

        return string.IsNullOrWhiteSpace(path)
            ? null
            : Vault.ReadKeystoreWrap(path, VaultEnvelopeProfile.Windows);
    }

    private void ClearCachedSlotLocked()
    {
        if (_cachedKeystoreSlot is not null)
        {
            CryptographicOperations.ZeroMemory(_cachedKeystoreSlot);
            _cachedKeystoreSlot = null;
        }
    }

    public bool HasKeystoreKey
    {
        get
        {
            if (!IsAvailable)
            {
                return false;
            }

            byte[]? slot = null;
            try
            {
                slot = GetActiveSlotCopy();
                if (slot is null || !TryParseSlot(slot, out var record))
                {
                    return false;
                }

                try
                {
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
                finally
                {
                    CryptographicOperations.ZeroMemory(record.Token);
                    CryptographicOperations.ZeroMemory(record.Ciphertext);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"CNG key presence check failed: {ex.Message}");
                return false;
            }
            finally
            {
                if (slot is not null)
                {
                    CryptographicOperations.ZeroMemory(slot);
                }
            }
        }
    }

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
        if (keystoreWrap.Length != VaultLayout.WindowsEnvelopeCngWrapSize || !IsAvailable)
        {
            return null;
        }

        if (!await RequireUserPresenceAsync(Localization.Current.WindowsHelloPromptUnwrap).ConfigureAwait(true))
        {
            return null;
        }

        var slotCopy = (byte[])keystoreWrap.Clone();
        try
        {
            return await Task.Run(() => UnwrapCore(slotCopy)).ConfigureAwait(true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(slotCopy);
        }
    }

    public void DeleteKeystoreKey()
    {
        foreach (var candidate in ProviderCandidates)
        {
            TryDeletePersistedKey(candidate.Name, _keyName);
        }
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

    private bool ProbeAvailable()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        foreach (var candidate in _allowedProviders)
        {
            try
            {
                var status = WindowsCngNative.NCryptOpenStorageProvider(out var provider, candidate.Name, 0);
                if (!WindowsCngNative.IsSuccess(status) || provider == IntPtr.Zero)
                {
                    continue;
                }

                try
                {
                    var supported = WindowsCngNative.NCryptIsAlgSupported(
                        provider,
                        WindowsCngNative.RsaAlgorithm,
                        0);
                    if (WindowsCngNative.IsSuccess(supported))
                    {
                        return true;
                    }
                }
                finally
                {
                    WindowsCngNative.NCryptFreeObject(provider);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"CNG provider probe failed: {ex.Message}");
            }
        }

        return false;
    }

    private byte[] WrapCore(byte[] headerKey)
    {
        var token = RandomNumberGenerator.GetBytes(TokenSize);
        try
        {
            foreach (var candidate in _allowedProviders)
            {
                if (TryWrapWithProvider(candidate, token, headerKey, out var slotBlob))
                {
                    return slotBlob;
                }
            }

            throw new CryptographicException("No usable Windows CNG key storage provider could wrap the vault header key.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(token);
        }
    }

    private bool TryWrapWithProvider(
        ProviderCandidate candidate,
        byte[] token,
        byte[] headerKey,
        out byte[] slotBlob)
    {
        slotBlob = Array.Empty<byte>();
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

            try
            {
                var blob = new byte[VaultLayout.WindowsEnvelopeCngWrapSize];
                blob[VaultLayout.WindowsCngWrapVersionOffset] = VaultLayout.WindowsCngWrapVersion;
                blob[VaultLayout.WindowsCngWrapProviderOffset] = candidate.Id;
                token.AsSpan().CopyTo(blob.AsSpan(VaultLayout.WindowsCngWrapTokenOffset, TokenSize));
                wrapped.AsSpan().CopyTo(blob.AsSpan(
                    VaultLayout.WindowsCngWrapCiphertextOffset,
                    VaultLayout.WindowsCngWrapCiphertextSize));
                slotBlob = blob;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(wrapped);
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

    private byte[]? UnwrapCore(byte[] slotBlob)
    {
        IntPtr provider = IntPtr.Zero;
        IntPtr key = IntPtr.Zero;
        SlotRecord? record = null;
        var plaintext = new byte[PayloadSize];
        try
        {
            if (!TryParseSlot(slotBlob, out var parsed) || !IsProviderAllowed(parsed.Provider))
            {
                return null;
            }

            record = parsed;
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

            if (!TryRsaOaepDecrypt(key, record.Ciphertext, plaintext))
            {
                return null;
            }

            // Payload version, provider id and lookup token are authenticated
            // by RSA-OAEP; verify them against the slot metadata before
            // releasing the header key.
            if (plaintext[0] != PayloadVersion ||
                plaintext[1] != record.Provider ||
                !CryptographicOperations.FixedTimeEquals(
                    plaintext.AsSpan(PayloadMetadataSize, TokenSize),
                    record.Token))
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
                CryptographicOperations.ZeroMemory(record.Ciphertext);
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

    private static bool TryParseSlot(byte[] slotBlob, out SlotRecord record)
    {
        record = default!;
        if (slotBlob.Length != VaultLayout.WindowsEnvelopeCngWrapSize ||
            slotBlob[VaultLayout.WindowsCngWrapVersionOffset] != VaultLayout.WindowsCngWrapVersion)
        {
            return false;
        }

        var provider = slotBlob[VaultLayout.WindowsCngWrapProviderOffset];
        if (provider != ProviderPlatform && provider != ProviderSoftware)
        {
            return false;
        }

        record = new SlotRecord(
            provider,
            slotBlob.AsSpan(VaultLayout.WindowsCngWrapTokenOffset, TokenSize).ToArray(),
            slotBlob.AsSpan(
                VaultLayout.WindowsCngWrapCiphertextOffset,
                RsaCiphertextSize).ToArray());
        return true;
    }

    private byte GetActiveProviderId()
    {
        byte[]? slot = null;
        try
        {
            slot = GetActiveSlotCopy();
            if (slot is null || !TryParseSlot(slot, out var record))
            {
                return 0;
            }

            var provider = record.Provider;
            CryptographicOperations.ZeroMemory(record.Token);
            CryptographicOperations.ZeroMemory(record.Ciphertext);
            return provider;
        }
        catch
        {
            return 0;
        }
        finally
        {
            if (slot is not null)
            {
                CryptographicOperations.ZeroMemory(slot);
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

    private sealed record ProviderCandidate(string Name, byte Id, bool IsPlatformProvider);

    private sealed record SlotRecord(byte Provider, byte[] Token, byte[] Ciphertext);
}
