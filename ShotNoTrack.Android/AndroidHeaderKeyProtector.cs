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
    private const string KeyAlias = "shotnotrack_vault_header_v4";
    private const string KeyStoreName = "AndroidKeyStore";
    private const string Transformation = "AES/GCM/NoPadding";
    private const int GcmTagBits = 128;
    private const int LegacyAuthValiditySeconds = 30;

    private readonly Activity _activity;
    private readonly Java.Util.Concurrent.IExecutor _callbackExecutor =
        Java.Util.Concurrent.Executors.NewSingleThreadExecutor();
    private readonly object _resumeSync = new();
    private bool _activityResumed;
    private TaskCompletionSource<bool>? _resumeSignal;

    public AndroidHeaderKeyProtector(Activity activity)
    {
        _activity = activity;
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
            _activityResumed = resumed;
            if (resumed)
            {
                _resumeSignal?.TrySetResult(true);
                _resumeSignal = null;
            }
        }
    }

    private Task WaitForActivityResumeAsync()
    {
        lock (_resumeSync)
        {
            if (_activityResumed)
            {
                return Task.CompletedTask;
            }

            _resumeSignal ??= new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            return _resumeSignal.Task;
        }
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
                return keyStore.ContainsAlias(KeyAlias);
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn(LogTag, "Keystore alias check failed: " + ex.Message);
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
            if (!keyStore.ContainsAlias(KeyAlias))
            {
                return null;
            }

            var key = keyStore.GetKey(KeyAlias, null);
            if (key is null)
            {
                return null;
            }

            var iv = new byte[VaultLayout.AesNonceSize];
            Array.Copy(keystoreWrap, 0, iv, 0, iv.Length);
            var ciphertext = new byte[keystoreWrap.Length - iv.Length];
            Array.Copy(keystoreWrap, iv.Length, ciphertext, 0, ciphertext.Length);

            Cipher cipher;
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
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

            global::Android.Util.Log.Warn(LogTag, "Keystore unwrap failed: " + ex.Message);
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
            if (keyStore.ContainsAlias(KeyAlias))
            {
                keyStore.DeleteEntry(KeyAlias);
            }
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn(LogTag, "Keystore delete failed: " + ex.Message);
        }
    }

    private static Java.Security.KeyStore OpenKeyStore()
    {
        var keyStore = Java.Security.KeyStore.GetInstance(KeyStoreName)
            ?? throw new InvalidOperationException("AndroidKeyStore is unavailable.");
        keyStore.Load(null, null);
        return keyStore;
    }

    private static Java.Security.IKey LoadKey()
    {
        var keyStore = OpenKeyStore();
        return keyStore.GetKey(KeyAlias, null)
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

    private static void EnsureKey()
    {
        var keyStore = OpenKeyStore();
        if (keyStore.ContainsAlias(KeyAlias))
        {
            return;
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
                global::Android.Util.Log.Warn(LogTag, "StrongBox key generation failed, retrying: " + ex.Message);
                try
                {
                    var cleanup = OpenKeyStore();
                    if (cleanup.ContainsAlias(KeyAlias))
                    {
                        cleanup.DeleteEntry(KeyAlias);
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

    private static void GenerateKey(bool useStrongBox)
    {
        var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, KeyStoreName)
            ?? throw new InvalidOperationException("Keystore AES key generator is unavailable.");
        var builder = new KeyGenParameterSpec.Builder(
                KeyAlias,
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

    private Task<bool> AuthenticateAsync(Cipher? cipher)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            return Task.FromResult(false);
        }

        var completion = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _activity.RunOnUiThread(() =>
        {
            try
            {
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
        return completion.Task;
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
