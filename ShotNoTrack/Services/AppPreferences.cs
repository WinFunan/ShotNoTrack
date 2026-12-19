// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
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

    private static StartupScreenKind? _startupScreen;
    private static bool? _secureKeyboardEnabled;
    private static bool? _coverTrafficOnScreenOff;
    private static bool? _flipMtimeOnScreenOff;
    private static bool? _keystoreHeaderEnabled;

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

    private static string? TryGetFilePath(string fileName)
    {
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
                : Path.Combine(directory, fileName);
        }
        catch
        {
            return null;
        }
    }
}
