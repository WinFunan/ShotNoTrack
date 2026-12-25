// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
namespace ShotNoTrack.Services;

/// <summary>
/// Platform key-protection wrapper for the vault header key. The Android
/// implementation uses a non-exportable, user-authentication-required AES-GCM
/// key in Android Keystore and prompts BiometricPrompt before every wrap/unwrap
/// operation. The Windows desktop implementation uses a TPM-only Windows CNG
/// Platform Crypto Provider key plus an application-level Windows Hello prompt
/// (UserConsentVerifierInterop) before every wrap/unwrap; it fails closed to
/// the recovery key and never silently falls back to a software KSP. Callers
/// must treat null/cancelled outcomes as failed user authentication and must
/// not assume provider-enforced cross-process per-use authorization beyond the
/// members below.
/// </summary>
public interface IVaultHeaderKeyProtector
{
    bool IsAvailable { get; }

    bool HasKeystoreKey { get; }

    /// <summary>
    /// True when an existing platform key was created with the legacy
    /// time-bound authentication mode but the current OS expects per-use
    /// authentication (for example after upgrading Android 10 to 11+).
    /// Windows CNG has no legacy key format and always returns false.
    /// </summary>
    bool NeedsKeyUpgrade { get; }

    /// <summary>
    /// Wraps the 32-byte header key with the platform key and returns the
    /// 60-byte opaque record expected by the vault envelope. Implementations
    /// must require platform user presence/authentication before releasing a
    /// wrap when the platform supports it (Android BiometricPrompt; Windows
    /// Hello via UserConsentVerifier). Android stores the AES-GCM wrap directly
    /// (12-byte IV + 48-byte ciphertext/tag); Windows CNG stores the larger
    /// RSA-OAEP wrap in a local wrap file and places a random 60-byte lookup
    /// token here. Throws <see cref="OperationCanceledException"/> when user
    /// authentication is cancelled or fails.
    /// </summary>
    Task<byte[]> WrapHeaderKeyAsync(byte[] headerKey);

    /// <summary>
    /// Requires platform user presence/authentication and unwraps the header
    /// key using the 60-byte platform record returned by
    /// <see cref="WrapHeaderKeyAsync"/>. Returns null when authentication is
    /// cancelled/fails, the platform key or wrap data is missing/invalidated,
    /// or the record does not match; callers must then fall back to
    /// recovery-key entry. Callers must not treat the result as a successful
    /// authentication if this method returns null.
    /// </summary>
    Task<byte[]?> UnwrapHeaderKeyAsync(byte[] keystoreWrap);

    void DeleteKeystoreKey();
}

/// <summary>
/// Optional capability for protectors that keep their wrapped material inside
/// the active vault container (Windows .sntw inline CNG slot) and therefore
/// need the current vault path for presence checks and provider display.
/// </summary>
public interface IVaultBoundHeaderKeyProtector
{
    void SetActiveVaultPath(string? vaultPath);

    /// <summary>
    /// Supplies a copy of the inline keystore wrap slot for the currently open
    /// vault, or null when no vault is open. Protectors can use this instead of
    /// reopening the locked vault file.
    /// </summary>
    void SetActiveKeystoreSlot(byte[]? keystoreSlot);
}

/// <summary>
/// Optional capability for protectors whose user-presence gate can be relaxed
/// by an explicit user option (Windows CNG compatibility mode for systems
/// where Windows Hello cannot be configured). Implementations must not change
/// their allowed backing providers when this policy changes; for example
/// Windows remains TPM-only and never falls back to a software KSP.
/// </summary>
public interface IUserPresenceConfigurableHeaderKeyProtector
{
    bool RequiresUserPresence { get; }

    void SetRequiresUserPresence(bool required);
}

/// <summary>
/// Optional descriptive capability exposed by a header-key protector so UI can
/// show which backing provider (for example Windows TPM vs software KSP) is
/// actually protecting the current vault header.
/// </summary>
public interface IHeaderKeyProtectorInfo
{
    /// <summary>Provider name in English, or null when no persisted wrap exists.</summary>
    string? ActiveProviderName { get; }

    /// <summary>True when the active provider is hardware-backed (for example TPM).</summary>
    bool IsHardwareBacked { get; }
}
