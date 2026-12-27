// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Globalization;
using ShotNoTrack.Core;

namespace ShotNoTrack.Services;

public enum StartupScreenKind
{
    Main,
    Camera,
}

/// <summary>
/// Small persisted user preferences (currently the screen shown on launch).
/// Stored next to the vault in the app's private directory.
/// </summary>
public static class AppPreferences
{
    private const string StartupFileName = "startup.txt";
    private const string SecureKeyboardFileName = "secure_keyboard.txt";
    private const string CoverTrafficFileName = "cover_traffic.txt";
    private const string FlipMtimeFileName = "mtime_flip.txt";
    private const string KeystoreHeaderFileName = "keystore_header.txt";
    private const string LocalAutoUnlockFileName = "local_auto_unlock.txt";
    private const string DangerEnhancedStressFileName = "danger_enhanced_stress.txt";
    private const string DangerPcHoldKeyFileName = "danger_pc_hold_key.txt";
    private const string PcRandomizeContainerDatesFileName = "pc_randomize_container_dates.txt";
    private const string ScreenshotProtectionFileName = "screenshot_protection.txt";
    private const string ScreenshotProtectionChallengeFailuresFileName = "screenshot_challenge_failures.txt";
    private const string ScreenshotProtectionChallengeLockoutUntilFileName = "screenshot_challenge_lockout_until.txt";
    private const string CngNoPresenceCompatFileName = "cng_no_presence_compat.txt";
    private const string VideoOverflowSlotPickerFileName = "video_overflow_slot_picker.txt";
    private const string AccessibilityBlockedFileName = "accessibility_blocked.txt";
    private const string TapjackingProtectionFileName = "tapjacking_protection.txt";
    private const string OobeKeystoreRequestedFileName = "oobe_keystore_requested.txt";

    private static StartupScreenKind? _startupScreen;
    private static bool? _secureKeyboardEnabled;
    private static bool? _coverTrafficOnScreenOff;
    private static bool? _flipMtimeOnScreenOff;
    private static bool? _keystoreHeaderEnabled;
    private static bool? _localAutoUnlockEnabled;
    private static bool? _dangerEnhancedStressEnabled;
    private static bool? _dangerPcHoldKeyEnabled;
    private static bool? _pcRandomizeContainerDatesEnabled;
    private static bool? _screenshotProtectionEnabled;
    private static int? _screenshotProtectionChallengeFailures;
    private static long? _screenshotProtectionChallengeLockedUntilUtcTicks;
    private static bool? _windowsCngNoPresenceCompatEnabled;
    private static bool? _videoOverflowSlotPickerEnabled;
    private static bool? _accessibilityBlocked;
    private static bool? _tapjackingProtectionEnabled;
    private static bool? _oobeKeystoreRequested;

    /// <summary>
    /// Default true: apply Android's filterTouchesWhenObscured to sensitive
    /// windows so touches passing through another app's overlay are discarded.
    /// Persisted; can be disabled in OOBE or Settings.
    /// </summary>
    public static bool TapjackingProtectionEnabled
    {
        get => _tapjackingProtectionEnabled ??= TryLoadBool(TapjackingProtectionFileName) ?? true;
        set
        {
            if (_tapjackingProtectionEnabled == value)
            {
                return;
            }

            _tapjackingProtectionEnabled = value;
            TrySaveBool(TapjackingProtectionFileName, value);
        }
    }

    /// <summary>
    /// Default true: hide the app's UI from accessibility services (except
    /// OOBE so users can still turn this off with a screen reader). Persisted;
    /// can be disabled in OOBE or Settings.
    /// </summary>
    public static bool AccessibilityBlocked
    {
        get => _accessibilityBlocked ??= TryLoadBool(AccessibilityBlockedFileName) ?? true;
        set
        {
            if (_accessibilityBlocked == value)
            {
                return;
            }

            _accessibilityBlocked = value;
            TrySaveBool(AccessibilityBlockedFileName, value);
        }
    }

    /// <summary>
    /// OOBE recommendation (default true): offer to enable Android Keystore
    /// header protection after the first vault is created.
    /// </summary>
    public static bool OobeKeystoreRequested
    {
        get => _oobeKeystoreRequested ??= TryLoadBool(OobeKeystoreRequestedFileName) ?? true;
        set
        {
            if (_oobeKeystoreRequested == value)
            {
                return;
            }

            _oobeKeystoreRequested = value;
            TrySaveBool(OobeKeystoreRequestedFileName, value);
        }
    }

    /// <summary>
    /// Off by default. When enabled, reaching the confirmed video slot budget
    /// pauses recording and opens a slot picker so the user can explicitly
    /// check additional slots (not required to be contiguous) for the overflow.
    /// </summary>
    public static bool VideoOverflowSlotPickerEnabled
    {
        get => _videoOverflowSlotPickerEnabled ??= TryLoadBool(VideoOverflowSlotPickerFileName) ?? false;
        set
        {
            if (_videoOverflowSlotPickerEnabled == value)
            {
                return;
            }

            _videoOverflowSlotPickerEnabled = value;
            TrySaveBool(VideoOverflowSlotPickerFileName, value);
        }
    }

    /// <summary>
    /// Danger Mode sub-option: treat strong shaking like screen-off emergency
    /// stress, and require a fixed hold-to-enable area on the slot page.
    /// </summary>
    public static bool DangerEnhancedStressEnabled
    {
        get => _dangerEnhancedStressEnabled ??= TryLoadBool(DangerEnhancedStressFileName) ?? false;
        set
        {
            if (_dangerEnhancedStressEnabled == value)
            {
                return;
            }

            _dangerEnhancedStressEnabled = value;
            TrySaveBool(DangerEnhancedStressFileName, value);
        }
    }

    /// <summary>
    /// Windows desktop Danger Mode sub-option: require continuously holding F8
    /// while operating a Base; releasing the key, losing window focus or
    /// closing the Base window without an active hold triggers emergency exit.
    /// </summary>
    public static bool DangerPcHoldKeyEnabled
    {
        get => _dangerPcHoldKeyEnabled ??= TryLoadBool(DangerPcHoldKeyFileName) ?? false;
        set
        {
            if (_dangerPcHoldKeyEnabled == value)
            {
                return;
            }

            _dangerPcHoldKeyEnabled = value;
            TrySaveBool(DangerPcHoldKeyFileName, value);
        }
    }

    /// <summary>
    /// Windows desktop privacy option (default enabled): after container
    /// operations, randomize the container file's creation, last-access and
    /// last-write timestamps (plus change time on Windows where supported).
    /// </summary>
    public static bool PcRandomizeContainerDatesEnabled
    {
        get => _pcRandomizeContainerDatesEnabled ??= TryLoadBool(PcRandomizeContainerDatesFileName) ?? true;
        set
        {
            if (_pcRandomizeContainerDatesEnabled == value)
            {
                return;
            }

            _pcRandomizeContainerDatesEnabled = value;
            TrySaveBool(PcRandomizeContainerDatesFileName, value);
        }
    }

    /// <summary>
    /// Screenshot/screen-recording protection preference (default enabled).
    /// On Android this controls FLAG_SECURE; on Windows it controls
    /// SetWindowDisplayAffinity capture exclusion. It may only be changed from
    /// Settings after completing the randomized-position challenge; OOBE does
    /// not expose it.
    /// </summary>
    public static bool ScreenshotProtectionEnabled
    {
        get => _screenshotProtectionEnabled ??= TryLoadBool(ScreenshotProtectionFileName) ?? true;
        set
        {
            if (_screenshotProtectionEnabled == value)
            {
                return;
            }

            _screenshotProtectionEnabled = value;
            TrySaveBool(ScreenshotProtectionFileName, value);
        }
    }

    /// <summary>
    /// Cumulative failed clicks in the screenshot-protection challenge.
    /// Persisted so restarting the app cannot bypass the 10-second or
    /// 1-hour lockout tiers; reset only after the challenge succeeds.
    /// </summary>
    public static int ScreenshotProtectionChallengeFailures
    {
        get
        {
            if (_screenshotProtectionChallengeFailures is null)
            {
                var loaded = TryLoadLong(ScreenshotProtectionChallengeFailuresFileName) ?? 0;
                _screenshotProtectionChallengeFailures = loaded <= 0
                    ? 0
                    : (int)Math.Min(loaded, int.MaxValue);
            }

            return _screenshotProtectionChallengeFailures.Value;
        }
        set
        {
            var normalized = Math.Max(0, value);
            if (_screenshotProtectionChallengeFailures == normalized)
            {
                return;
            }

            _screenshotProtectionChallengeFailures = normalized;
            TrySaveLong(ScreenshotProtectionChallengeFailuresFileName, normalized);
        }
    }

    /// <summary>
    /// UTC ticks until which the screenshot-protection challenge is frozen,
    /// or 0 when it is not frozen. Persisted so a restart cannot clear an
    /// active lockout.
    /// </summary>
    public static long ScreenshotProtectionChallengeLockedUntilUtcTicks
    {
        get
        {
            if (_screenshotProtectionChallengeLockedUntilUtcTicks is null)
            {
                var loaded = TryLoadLong(ScreenshotProtectionChallengeLockoutUntilFileName) ?? 0;
                _screenshotProtectionChallengeLockedUntilUtcTicks =
                    loaded > 0 && loaded <= DateTimeOffset.MaxValue.UtcTicks ? loaded : 0;
            }

            return _screenshotProtectionChallengeLockedUntilUtcTicks.Value;
        }
        set
        {
            var normalized = value > 0 && value <= DateTimeOffset.MaxValue.UtcTicks ? value : 0;
            if (_screenshotProtectionChallengeLockedUntilUtcTicks == normalized)
            {
                return;
            }

            _screenshotProtectionChallengeLockedUntilUtcTicks = normalized;
            TrySaveLong(ScreenshotProtectionChallengeLockoutUntilFileName, normalized);
        }
    }

    /// <summary>
    /// Windows CNG compatibility option (default disabled): allow TPM-backed
    /// CNG wrap/unwrap without the application-level Windows Hello user-presence
    /// prompt, for systems where Hello cannot be configured (for example an
    /// account without a password). This does not enable a software KSP and is
    /// an explicit security trade-off requiring the UI risk warning.
    /// </summary>
    public static bool WindowsCngNoPresenceCompatEnabled
    {
        get => _windowsCngNoPresenceCompatEnabled ??= TryLoadBool(CngNoPresenceCompatFileName) ?? false;
        set
        {
            if (_windowsCngNoPresenceCompatEnabled == value)
            {
                return;
            }

            _windowsCngNoPresenceCompatEnabled = value;
            TrySaveBool(CngNoPresenceCompatFileName, value);
        }
    }

    /// <summary>
    /// Opt-in convenience mode: when Keystore unlock is disabled, opening the
    /// vault header still requires the recovery key unless the user explicitly
    /// accepts this weaker local-key auto-unlock trade-off.
    /// </summary>
    public static bool LocalAutoUnlockEnabled
    {
        get => _localAutoUnlockEnabled ??= TryLoadBool(LocalAutoUnlockFileName) ?? false;
        set
        {
            if (_localAutoUnlockEnabled == value)
            {
                return;
            }

            _localAutoUnlockEnabled = value;
            TrySaveBool(LocalAutoUnlockFileName, value);
        }
    }

    /// <summary>
    /// Opt-in strict-device binding of the vault header key to Android
    /// Keystore + biometric/lockscreen authentication. Disabled by default;
    /// the user must explicitly enable it in Settings. When disabled, opening
    /// the vault header requires the external recovery key.
    /// </summary>
    public static bool KeystoreHeaderEnabled
    {
        get => _keystoreHeaderEnabled ??= TryLoadBool(KeystoreHeaderFileName) ?? false;
        set
        {
            if (_keystoreHeaderEnabled == value)
            {
                return;
            }

            _keystoreHeaderEnabled = value;
            TrySaveBool(KeystoreHeaderFileName, value);
        }
    }

    public static bool FlipMtimeOnScreenOff
    {
        get => _flipMtimeOnScreenOff ??= TryLoadBool(FlipMtimeFileName) ?? true;
        set
        {
            if (_flipMtimeOnScreenOff == value)
            {
                return;
            }

            _flipMtimeOnScreenOff = value;
            TrySaveBool(FlipMtimeFileName, value);
        }
    }

    public static bool CoverTrafficOnScreenOff
    {
        get => _coverTrafficOnScreenOff ??= TryLoadBool(CoverTrafficFileName) ?? true;
        set
        {
            if (_coverTrafficOnScreenOff == value)
            {
                return;
            }

            _coverTrafficOnScreenOff = value;
            TrySaveBool(CoverTrafficFileName, value);
        }
    }

    public static bool SecureKeyboardEnabled
    {
        get => _secureKeyboardEnabled ??= TryLoadSecureKeyboard() ?? false;
        set
        {
            if (_secureKeyboardEnabled == value)
            {
                return;
            }

            _secureKeyboardEnabled = value;
            TrySaveSecureKeyboard(value);
        }
    }

    public static StartupScreenKind StartupScreen
    {
        get => _startupScreen ??= TryLoadStartupScreen() ?? StartupScreenKind.Main;
        set
        {
            if (_startupScreen == value)
            {
                return;
            }

            _startupScreen = value;
            TrySaveStartupScreen(value);
        }
    }

    private static StartupScreenKind? TryLoadStartupScreen()
    {
        try
        {
            var path = TryGetFilePath(StartupFileName);
            if (path is null || !File.Exists(path))
            {
                return null;
            }

            return File.ReadAllText(path).Trim().ToLowerInvariant() switch
            {
                "camera" => StartupScreenKind.Camera,
                "main" => StartupScreenKind.Main,
                _ => null,
            };
        }
        catch
        {
            return null;
        }
    }

    private static void TrySaveStartupScreen(StartupScreenKind screen)
    {
        try
        {
            var path = TryGetFilePath(StartupFileName);
            if (path is not null)
            {
                File.WriteAllText(path, screen == StartupScreenKind.Camera ? "camera" : "main");
            }
        }
        catch
        {
            // Persisting preferences is best-effort only.
        }
    }

    private static bool? TryLoadSecureKeyboard()
    {
        try
        {
            var path = TryGetFilePath(SecureKeyboardFileName);
            if (path is null || !File.Exists(path))
            {
                return null;
            }

            return File.ReadAllText(path).Trim().ToLowerInvariant() switch
            {
                "1" or "true" or "yes" => true,
                "0" or "false" or "no" => false,
                _ => null,
            };
        }
        catch
        {
            return null;
        }
    }

    private static void TrySaveSecureKeyboard(bool enabled)
    {
        try
        {
            var path = TryGetFilePath(SecureKeyboardFileName);
            if (path is not null)
            {
                File.WriteAllText(path, enabled ? "1" : "0");
            }
        }
        catch
        {
            // Persisting preferences is best-effort only.
        }
    }

    private static bool? TryLoadBool(string fileName)
    {
        try
        {
            var path = TryGetFilePath(fileName);
            if (path is null || !File.Exists(path))
            {
                return null;
            }

            return File.ReadAllText(path).Trim().ToLowerInvariant() switch
            {
                "1" or "true" or "yes" => true,
                "0" or "false" or "no" => false,
                _ => null,
            };
        }
        catch
        {
            return null;
        }
    }

    private static void TrySaveBool(string fileName, bool value)
    {
        try
        {
            var path = TryGetFilePath(fileName);
            if (path is not null)
            {
                File.WriteAllText(path, value ? "1" : "0");
            }
        }
        catch
        {
            // Persisting preferences is best-effort only.
        }
    }

    private static long? TryLoadLong(string fileName)
    {
        try
        {
            var path = TryGetFilePath(fileName);
            if (path is null || !File.Exists(path))
            {
                return null;
            }

            return long.TryParse(
                File.ReadAllText(path).Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var value)
                ? value
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static void TrySaveLong(string fileName, long value)
    {
        try
        {
            var path = TryGetFilePath(fileName);
            if (path is not null)
            {
                File.WriteAllText(path, value.ToString(CultureInfo.InvariantCulture));
            }
        }
        catch
        {
            // Persisting preferences is best-effort only.
        }
    }

    private static string? TryGetFilePath(string fileName)
    {
        try
        {
            var directory = VaultPaths.DefaultVaultDirectory;
            return string.IsNullOrEmpty(directory)
                ? null
                : Path.Combine(directory, fileName);
        }
        catch
        {
            return null;
        }
    }
}
