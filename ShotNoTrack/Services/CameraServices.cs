// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
namespace ShotNoTrack.Services;

public enum CameraCaptureMode
{
    Photo,
    Video,
}

public sealed record CameraCaptureOptions(
    int BaseCount,
    int SlotsPerBase,
    int SlotBodySize,
    int InitialBaseIndex,
    int InitialSlotIndex,
    CameraCaptureMode InitialMode,
    bool LockBase = false,
    IReadOnlyList<int>? AllowedSlotIndices = null,
    bool HideTargetSelectors = false);

public sealed record CameraCaptureResult(
    byte[] Data,
    CameraCaptureMode Mode,
    int BaseIndex,
    int SlotIndex,
    int MaxSlots,
    int[]? ShardSlotCandidates = null);

public interface ICameraCaptureLauncher
{
    bool IsSupported { get; }

    /// <summary>
    /// Opens the platform camera and returns the captured JPEG/MP4 bytes in
    /// memory together with the base/slot target selected inside the camera
    /// screen. The caller is responsible for encrypting/sharding and zeroing
    /// the buffer.
    /// </summary>
    Task<CameraCaptureResult?> CaptureAsync(CameraCaptureOptions options);
}

public interface IExternalBrowserLauncher
{
    bool IsSupported { get; }
    void Open(string url);
}

public interface IDangerStressTrigger
{
    bool IsSupported { get; }
    void Trigger();
}

public interface IToastNotifier
{
    bool IsSupported { get; }
    void Show(string message);
}

public interface IAccessibilityPrivacyController
{
    bool IsSupported { get; }

    /// <summary>
    /// Applies the accessibility visibility policy: when
    /// <paramref name="blockAccessibility"/> is true, UI is hidden from
    /// accessibility services unless <paramref name="allowOobe"/> is true.
    /// </summary>
    void Apply(bool blockAccessibility, bool allowOobe);
}

public interface ITapjackingProtectionController
{
    bool IsSupported { get; }

    /// <summary>
    /// Applies or clears the platform tapjacking touch filter on the active
    /// window. The setting is enabled by default and configurable in OOBE
    /// or Settings.
    /// </summary>
    void Apply(bool enabled);
}

/// <summary>
/// Platform screenshot/screen-recording protection controller. Enabling uses
/// Android FLAG_SECURE or Windows display-affinity capture exclusion; disabling
/// clears the protection on current and future app windows.
/// </summary>
public interface IScreenshotProtectionController
{
    bool IsSupported { get; }

    void Apply(bool enabled);
}

public static class PlatformServices
{
    /// <summary>
    /// True when the shared UI is hosted by the Windows desktop shell. Used only
    /// to hide Android-only controls and adjust platform-specific wording; the
    /// core vault and shared UI do not branch on this for cryptographic policy.
    /// </summary>
    public static bool IsDesktopPlatform { get; set; }

    /// <summary>
    /// Human-readable host name shown in the subtitle. Android keeps the
    /// default; the desktop shell sets this to "Windows" before startup.
    /// </summary>
    public static string PlatformDisplayName { get; set; } = "Android";

    public static ICameraCaptureLauncher? Camera { get; set; }
    public static IAudioCaptureLauncher? AudioCapture { get; set; }
    public static IExternalBrowserLauncher? Browser { get; set; }
    public static IBaseOperationsLauncher? BaseOperations { get; set; }
    public static ISlotExporter? SlotExporter { get; set; }
    public static IVaultHeaderKeyProtector? HeaderKeyProtector { get; set; }

    /// <summary>
    /// Dedicated platform key protector for the simple-mode capture-buffer
    /// password. Implementations use a separate Android Keystore alias or CNG
    /// key name from the vault header protector and keep the same TPM-only /
    /// user-presence guarantees; it wraps a random 32-byte secret.
    /// </summary>
    public static IVaultHeaderKeyProtector? SimpleModeKeyProtector { get; set; }
    public static IDangerStressTrigger? DangerStressTrigger { get; set; }
    public static IToastNotifier? ToastNotifier { get; set; }
    public static IAccessibilityPrivacyController? AccessibilityPrivacy { get; set; }
    public static ITapjackingProtectionController? TapjackingProtection { get; set; }
    public static IScreenshotProtectionController? ScreenshotProtection { get; set; }
    public static ICameraCaptureLauncher? BaseOperationsCamera { get; set; }
    public static IFileImportLauncher? FileImport { get; set; }
    public static IVaultLocationPicker? VaultLocationPicker { get; set; }
    public static ISntexFileService? SntexFiles { get; set; }

    /// <summary>
    /// Registered by the active vault view model; invoked in the background
    /// when the screen turns off (unless Danger Mode exits the app first).
    /// Applies cover traffic and/or flips the mtime obfuscation bit.
    /// </summary>
    public static Func<Task>? ScreenOffMaintenanceHandler { get; set; }
}
