// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
namespace ShotNoTrack.Services;

/// <summary>
/// Platform Keystore wrapper for the vault header key. The Android
/// implementation uses a non-exportable, user-authentication-required AES-GCM
/// key and prompts BiometricPrompt before every wrap/unwrap operation.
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
    /// Wraps the 32-byte header key with the Keystore key after user
    /// authentication. Returns a 60-byte blob (12-byte IV + 48-byte GCM output).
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
