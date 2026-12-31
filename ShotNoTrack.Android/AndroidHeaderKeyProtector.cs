// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Hardware.Biometrics;
using Android.Security.Keystore;
using Javax.Crypto;
using Javax.Crypto.Spec;
using ShotNoTrack.Core;
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

/// <summary>
/// Strictly device-bound header-key protection using Android Keystore.
/// The AES-256-GCM key is non-exportable, requires user authentication for
/// every use, and is invalidated when biometrics are re-enrolled. The vault
/// header key is wrapped only after a successful BiometricPrompt (with
/// device-credential fallback).
/// </summary>
public sealed class AndroidHeaderKeyProtector : IVaultHeaderKeyProtector
{
    private const string LogTag = "ShotNoTrack";
    private const string DefaultKeyAlias = "shotnotrack_vault_header_v4";
    private const string KeyStoreName = "AndroidKeyStore";
    private const string Transformation = "AES/GCM/NoPadding";
    private const int GcmTagBits = 128;
    private const int LegacyAuthValiditySeconds = 30;

    private readonly Activity _activity;
    private readonly string _keyAlias;
    private readonly Java.Util.Concurrent.IExecutor _callbackExecutor =
        Java.Util.Concurrent.Executors.NewSingleThreadExecutor();
    private readonly object _resumeSync = new();
    private readonly object _authSync = new();
    private bool _activityResumed;
    private bool _activityDestroyed;
    private TaskCompletionSource<bool>? _resumeSignal;
    private TaskCompletionSource<bool>? _pendingAuthentication;
    private global::Android.OS.CancellationSignal? _pendingCancellation;

    public AndroidHeaderKeyProtector(Activity activity, string keyAlias = DefaultKeyAlias)
    {
        if (string.IsNullOrWhiteSpace(keyAlias))
        {
            throw new ArgumentException("Keystore alias is required.", nameof(keyAlias));
        }

        _activity = activity;
        _keyAlias = keyAlias;
    }

    /// <summary>
    /// Called from MainActivity's pause/resume callbacks. BiometricPrompt's
    /// onActivityResult callback can arrive before the calling Activity is
    /// resumed again; UI state transitions (showing the main vault screen)
    /// must be deferred until the Activity is actually resumed to avoid
    /// controls being created while Avalonia's view is still stopped.
    /// </summary>
    public void SetActivityResumed(bool resumed)
    {
        lock (_resumeSync)
        {
            if (_activityDestroyed)
            {
                return;
            }

            _activityResumed = resumed;
            if (resumed)
            {
                _resumeSignal?.TrySetResult(true);
                _resumeSignal = null;
            }
        }
    }

    /// <summary>
    /// Called from MainActivity.OnDestroy. Cancels pending resume waits and
    /// BiometricPrompt completions so a destroyed Activity cannot leave an
    /// authenticated cipher or operation hanging indefinitely.
    /// </summary>
    public void SetActivityDestroyed()
    {
        lock (_resumeSync)
        {
            _activityDestroyed = true;
            _activityResumed = false;
            _resumeSignal?.TrySetCanceled();
            _resumeSignal = null;
        }

        lock (_authSync)
        {
            try
            {
                _pendingCancellation?.Cancel();
            }
            catch
            {
                // Prompt may already have been dismissed.
            }

            _pendingAuthentication?.TrySetResult(false);
            _pendingAuthentication = null;
            _pendingCancellation = null;
        }
    }

    private async Task WaitForActivityResumeAsync()
    {
        Task waitTask;
        lock (_resumeSync)
        {
            if (_activityDestroyed)
            {
                throw new OperationCanceledException("Activity was destroyed.");
            }

            if (_activityResumed)
            {
                return;
            }

            _resumeSignal ??= new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            waitTask = _resumeSignal.Task;
        }

        var completed = await Task.WhenAny(waitTask, Task.Delay(5000)).ConfigureAwait(false);
        if (completed != waitTask)
        {
            throw new TimeoutException("Timed out waiting for the activity to resume.");
        }

        await waitTask.ConfigureAwait(false);
    }

    public bool IsAvailable => OperatingSystem.IsAndroidVersionAtLeast(29);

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
                var keyStore = OpenKeyStore();
                return keyStore.ContainsAlias(_keyAlias);
            }
            catch (Exception ex)
            {
                LogWarn("Keystore alias check failed.", ex);
                return false;
            }
        }
    }

    public bool NeedsKeyUpgrade
    {
        get
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                return false;
            }

            try
            {
                var keyStore = OpenKeyStore();
                if (!keyStore.ContainsAlias(_keyAlias))
                {
                    return false;
                }

                var key = keyStore.GetKey(_keyAlias, null);
                return key is not null && !IsPerUseAuthKey(key);
            }
            catch (Exception ex)
            {
                LogWarn("Keystore key info check failed.", ex);
                return false;
            }
        }
    }

    public async Task<byte[]> WrapHeaderKeyAsync(byte[] headerKey)
    {
        if (!IsAvailable)
        {
            throw new NotSupportedException("Keystore authentication requires Android 10+.");
        }

        if (headerKey.Length != VaultLayout.HeaderKeySize)
        {
            throw new ArgumentException("Header key must be 32 bytes.", nameof(headerKey));
        }

        EnsureKey();
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            // Per-use authentication: the BiometricPrompt CryptoObject
            // authorizes this specific cipher operation.
            var cipher = CreateEncryptCipher(LoadKey());
            var authenticated = await AuthenticateAsync(cipher);
            if (!authenticated)
            {
                throw new OperationCanceledException("Keystore authentication was cancelled.");
            }

            await WaitForActivityResumeAsync();
            return EncryptWithCipher(cipher, headerKey);
        }
        else
        {
            // Android 10 does not support device-credential auth together with
            // a CryptoObject for per-use keys. Time-bound keys (30s) can be
            // authorized by either biometrics or the lockscreen credential.
            var authenticated = await AuthenticateAsync(cipher: null);
            if (!authenticated)
            {
                throw new OperationCanceledException("Keystore authentication was cancelled.");
            }

            await WaitForActivityResumeAsync();
            var cipher = CreateEncryptCipher(LoadKey());
            return EncryptWithCipher(cipher, headerKey);
        }
    }

    public async Task<byte[]?> UnwrapHeaderKeyAsync(byte[] keystoreWrap)
    {
        if (!IsAvailable || keystoreWrap.Length != VaultLayout.EnvelopeKeystoreWrapSize)
        {
            return null;
        }

        try
        {
            var keyStore = OpenKeyStore();
            if (!keyStore.ContainsAlias(_keyAlias))
            {
                return null;
            }

            var key = keyStore.GetKey(_keyAlias, null);
            if (key is null)
            {
                return null;
            }

            var iv = new byte[VaultLayout.AesNonceSize];
            Array.Copy(keystoreWrap, 0, iv, 0, iv.Length);
            var ciphertext = new byte[keystoreWrap.Length - iv.Length];
            Array.Copy(keystoreWrap, iv.Length, ciphertext, 0, ciphertext.Length);

            Cipher cipher;
            if (OperatingSystem.IsAndroidVersionAtLeast(30) && IsPerUseAuthKey(key))
            {
                cipher = CreateDecryptCipher(key, iv);
                var authenticated = await AuthenticateAsync(cipher);
                if (!authenticated)
                {
                    return null;
                }

                await WaitForActivityResumeAsync();
            }
            else
            {
                // Android 10 time-bound keys (including keys created before an
                // OS upgrade to Android 11+) require the legacy auth-then-use
                // flow; MainViewModel upgrades them to per-use keys afterwards.
                var authenticated = await AuthenticateAsync(cipher: null);
                if (!authenticated)
                {
                    return null;
                }

                await WaitForActivityResumeAsync();
                cipher = CreateDecryptCipher(key, iv);
            }

            var headerKey = DecryptWithCipher(cipher, ciphertext);
            return headerKey;
        }
        catch (Exception ex)
        {
            if (ex is KeyPermanentlyInvalidatedException ||
                ex.ToString().Contains(nameof(KeyPermanentlyInvalidatedException), StringComparison.Ordinal))
            {
                DeleteKeystoreKey();
            }

            LogWarn("Keystore unwrap failed.", ex);
            return null;
        }
    }

    public void DeleteKeystoreKey()
    {
        if (!IsAvailable)
        {
            return;
        }

        try
        {
            var keyStore = OpenKeyStore();
            if (keyStore.ContainsAlias(_keyAlias))
            {
                keyStore.DeleteEntry(_keyAlias);
            }
        }
        catch (Exception ex)
        {
            LogWarn("Keystore delete failed.", ex);
        }
    }

    private static Java.Security.KeyStore OpenKeyStore()
    {
        var keyStore = Java.Security.KeyStore.GetInstance(KeyStoreName)
            ?? throw new InvalidOperationException("AndroidKeyStore is unavailable.");
        keyStore.Load(null, null);
        return keyStore;
    }

    private Java.Security.IKey LoadKey()
    {
        var keyStore = OpenKeyStore();
        return keyStore.GetKey(_keyAlias, null)
            ?? throw new InvalidOperationException("Keystore key is unavailable.");
    }

    private static Cipher CreateEncryptCipher(Java.Security.IKey key)
    {
        var cipher = Cipher.GetInstance(Transformation)
            ?? throw new InvalidOperationException("AES-GCM cipher is unavailable.");
        cipher.Init(CipherMode.EncryptMode, key);
        return cipher;
    }

    private static Cipher CreateDecryptCipher(Java.Security.IKey key, byte[] iv)
    {
        var cipher = Cipher.GetInstance(Transformation)
            ?? throw new InvalidOperationException("AES-GCM cipher is unavailable.");
        cipher.Init(CipherMode.DecryptMode, key, new GCMParameterSpec(GcmTagBits, iv));
        return cipher;
    }

    private static byte[] EncryptWithCipher(Cipher cipher, byte[] headerKey)
    {
        var iv = cipher.GetIV() ?? throw new InvalidOperationException("Keystore cipher produced no IV.");
        var encrypted = cipher.DoFinal(headerKey)
            ?? throw new InvalidOperationException("Keystore encryption returned no data.");
        if (iv.Length != VaultLayout.AesNonceSize ||
            encrypted.Length != VaultLayout.EnvelopeKeystoreWrapSize - VaultLayout.AesNonceSize)
        {
            throw new InvalidOperationException(
                $"Unexpected Keystore wrap lengths: IV={iv.Length}, ciphertext={encrypted.Length}.");
        }

        var blob = new byte[VaultLayout.EnvelopeKeystoreWrapSize];
        iv.CopyTo(blob, 0);
        encrypted.CopyTo(blob, VaultLayout.AesNonceSize);
        return blob;
    }

    private static byte[]? DecryptWithCipher(Cipher cipher, byte[] ciphertext)
    {
        var headerKey = cipher.DoFinal(ciphertext);
        if (headerKey is null || headerKey.Length != VaultLayout.HeaderKeySize)
        {
            if (headerKey is not null)
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(headerKey);
            }

            return null;
        }

        return headerKey;
    }

    private void EnsureKey()
    {
        var keyStore = OpenKeyStore();
        if (keyStore.ContainsAlias(_keyAlias))
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                return;
            }

            var existing = keyStore.GetKey(_keyAlias, null);
            if (existing is not null && IsPerUseAuthKey(existing))
            {
                return;
            }

            LogWarn("Existing Keystore key uses legacy time-bound authentication; regenerating per-use key.");
            keyStore.DeleteEntry(_keyAlias);
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            try
            {
                GenerateKey(useStrongBox: true);
                return;
            }
            catch (Exception ex)
            {
                LogWarn("StrongBox key generation failed, retrying without StrongBox.", ex);
                try
                {
                    var cleanup = OpenKeyStore();
                    if (cleanup.ContainsAlias(_keyAlias))
                    {
                        cleanup.DeleteEntry(_keyAlias);
                    }
                }
                catch
                {
                    // Best-effort cleanup before retry without StrongBox.
                }
            }
        }

        GenerateKey(useStrongBox: false);
    }

    private static bool IsPerUseAuthKey(Java.Security.IKey key)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            return false;
        }

        try
        {
            var factory = Java.Security.KeyFactory.GetInstance(KeyProperties.KeyAlgorithmAes, KeyStoreName)
                ?? throw new InvalidOperationException("Keystore KeyFactory is unavailable.");
            var info = factory.GetKeySpec(key, Java.Lang.Class.FromType(typeof(KeyInfo))) as KeyInfo;
            if (info is null || !info.IsUserAuthenticationRequired)
            {
                return false;
            }

            return info.UserAuthenticationValidityDurationSeconds == 0;
        }
        catch (Exception ex)
        {
            LogWarn("Keystore key info query failed.", ex);
            return false;
        }
    }

    private void GenerateKey(bool useStrongBox)
    {
        var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, KeyStoreName)
            ?? throw new InvalidOperationException("Keystore AES key generator is unavailable.");
        var builder = new KeyGenParameterSpec.Builder(
                _keyAlias,
                KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetKeySize(256)
            .SetBlockModes(KeyProperties.BlockModeGcm)
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)
            .SetUserAuthenticationRequired(true)
            .SetInvalidatedByBiometricEnrollment(true);

        if (OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            builder.SetUnlockedDeviceRequired(true);
            if (useStrongBox)
            {
                builder.SetIsStrongBoxBacked(true);
            }
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            var authenticators =
                (int)KeyPropertiesAuthType.BiometricStrong |
                (int)KeyPropertiesAuthType.DeviceCredential;
            builder.SetUserAuthenticationParameters(0, authenticators);
        }
        else
        {
            builder.SetUserAuthenticationValidityDurationSeconds(LegacyAuthValiditySeconds);
        }

        generator.Init(builder.Build());
        generator.GenerateKey();
    }

    private async Task<bool> AuthenticateAsync(Cipher? cipher)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            return false;
        }

        var completion = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_authSync)
        {
            if (_activityDestroyed)
            {
                return false;
            }

            _pendingAuthentication = completion;
            _pendingCancellation = null;
        }

        try
        {
            _activity.RunOnUiThread(() =>
            {
                try
                {
                    if (_activity.IsFinishing || _activity.IsDestroyed)
                    {
                        completion.TrySetResult(false);
                        return;
                    }

                    var builder = new BiometricPrompt.Builder(_activity)
                        .SetTitle(Localization.Current.KeystorePromptTitle)
                        .SetSubtitle(Localization.Current.KeystorePromptSubtitle);
                    if (OperatingSystem.IsAndroidVersionAtLeast(30))
                    {
                        var authenticators =
                            (int)KeyPropertiesAuthType.BiometricStrong |
                            (int)KeyPropertiesAuthType.DeviceCredential;
                        builder.SetAllowedAuthenticators(authenticators);
                    }
                    else
                    {
#pragma warning disable CA1422
                        builder.SetDeviceCredentialAllowed(true);
#pragma warning restore CA1422
                    }

                    var prompt = builder.Build();
                    // The platform BiometricPrompt on Android 10 requires a
                    // non-null CancellationSignal.
                    var cancellationSignal = new global::Android.OS.CancellationSignal();
                    lock (_authSync)
                    {
                        if (_activityDestroyed)
                        {
                            cancellationSignal.Cancel();
                            completion.TrySetResult(false);
                            return;
                        }

                        _pendingCancellation = cancellationSignal;
                    }

                    if (cipher is not null)
                    {
                        prompt.Authenticate(
                            new BiometricPrompt.CryptoObject(cipher),
                            cancellationSignal,
                            _callbackExecutor,
                            new AuthenticationCallback(completion));
                    }
                    else
                    {
                        prompt.Authenticate(
                            cancellationSignal,
                            _callbackExecutor,
                            new AuthenticationCallback(completion));
                    }
                }
                catch (Exception ex)
                {
                    completion.TrySetException(ex);
                }
            });
            return await completion.Task.ConfigureAwait(false);
        }
        finally
        {
            lock (_authSync)
            {
                if (ReferenceEquals(_pendingAuthentication, completion))
                {
                    _pendingAuthentication = null;
                    _pendingCancellation = null;
                }
            }
        }
    }

    private static void LogWarn(string message, Exception? ex = null)
    {
#if DEBUG
        global::Android.Util.Log.Warn(LogTag, ex is null ? message : $"{message}: {ex.Message}");
#else
        _ = ex;
        global::Android.Util.Log.Warn(LogTag, message);
#endif
    }

    private sealed class AuthenticationCallback : BiometricPrompt.AuthenticationCallback
    {
        private readonly TaskCompletionSource<bool> _completion;

        public AuthenticationCallback(TaskCompletionSource<bool> completion)
        {
            _completion = completion;
        }

        public override void OnAuthenticationSucceeded(BiometricPrompt.AuthenticationResult? result)
        {
            _completion.TrySetResult(true);
        }

        public override void OnAuthenticationError(
            BiometricErrorCode errorCode,
            Java.Lang.ICharSequence? errString)
        {
            _completion.TrySetResult(false);
        }

        public override void OnAuthenticationFailed()
        {
            // Keep the prompt open; the platform retries until success or error.
        }
    }
}
