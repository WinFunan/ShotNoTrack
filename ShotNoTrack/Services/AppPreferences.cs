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

    private static StartupScreenKind? _startupScreen;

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
            var path = TryGetFilePath();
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
            var path = TryGetFilePath();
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

    private static string? TryGetFilePath()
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
                : Path.Combine(directory, StartupFileName);
        }
        catch
        {
            return null;
        }
    }
}
