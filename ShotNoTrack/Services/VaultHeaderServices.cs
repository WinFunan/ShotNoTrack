// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
namespace ShotNoTrack.Services;

/// <summary>
/// Platform key-protection wrapper for the vault header key. The Android
/// implementation uses a non-exportable, user-authentication-required AES-GCM
/// key in Android Keystore and prompts BiometricPrompt before every wrap/unwrap
/// operation. The Windows desktop implementation uses Windows CNG (preferring a
/// TPM-backed platform provider, falling back to the software provider) behind
/// this same interface and falls back to the recovery key; per-use Windows
/// Hello confirmation is planned. Callers must not assume Android-only
/// semantics beyond the members below.
/// </summary>
public interface IVaultHeaderKeyProtector
{
    bool IsAvailable { get; }

    bool HasKeystoreKey { get; }

    /// <summary>
    /// True when an existing Keystore key was created with the legacy
    /// time-bound authentication mode but the current OS expects per-use
    /// authentication (for example after upgrading Android 10 to 11+).
    /// Callers should re-bind the header key after a successful unlock.
    /// </summary>
    bool NeedsKeyUpgrade { get; }

    /// <summary>
    /// Wraps the 32-byte header key with the platform key after user
    /// authentication and returns the 60-byte opaque record expected by the
    /// vault envelope. Android stores the AES-GCM wrap directly (12-byte IV +
    /// 48-byte ciphertext/tag); Windows CNG stores the larger RSA-OAEP wrap in
    /// a local wrap file and places a random 60-byte lookup token here.
    /// </summary>
    Task<byte[]> WrapHeaderKeyAsync(byte[] headerKey);

    /// <summary>
    /// Authenticates the user and unwraps the header key using the 60-byte
    /// platform record returned by <see cref="WrapHeaderKeyAsync"/>. Returns
    /// null when authentication fails, the platform key or wrap data is
    /// missing/invalidated, or the record does not match; callers must then
    /// fall back to recovery-key entry.
    /// </summary>
    Task<byte[]?> UnwrapHeaderKeyAsync(byte[] keystoreWrap);

    void DeleteKeystoreKey();
}
