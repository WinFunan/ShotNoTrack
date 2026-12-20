// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
namespace ShotNoTrack.Services;

/// <summary>
/// Platform key-protection wrapper for the vault header key. The Android
/// implementation uses a non-exportable, user-authentication-required AES-GCM
/// key in Android Keystore and prompts BiometricPrompt before every wrap/unwrap
/// operation. A future Windows implementation is planned to use Windows CNG /
/// TPM (with Windows Hello user confirmation) behind this same interface and
/// fall back to the recovery key; callers must not assume Android-only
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
    /// authentication. Returns the wrapped header-key blob expected by the
    /// vault envelope. The current vault layout reserves 60 bytes (12-byte IV +
    /// 48-byte GCM output, used by the Android Keystore implementation); a
    /// Windows CNG adapter must either keep that format or be paired with a
    /// vault wrap-format upgrade.
    /// </summary>
    Task<byte[]> WrapHeaderKeyAsync(byte[] headerKey);

    /// <summary>
    /// Authenticates the user and unwraps the header key. Returns null when the
    /// user cancels, authentication fails, or the Keystore entry is missing or
    /// invalidated; callers must then fall back to recovery-key entry.
    /// </summary>
    Task<byte[]?> UnwrapHeaderKeyAsync(byte[] keystoreWrap);

    void DeleteKeystoreKey();
}
