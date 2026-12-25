// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
namespace ShotNoTrack.Core;

/// <summary>
/// Default local vault directory and container path helpers.
/// </summary>
public static class VaultPaths
{
    public static string DefaultVaultDirectory
    {
        get
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(root))
            {
                root = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
            }

            if (string.IsNullOrWhiteSpace(root))
            {
                root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            }

            if (string.IsNullOrWhiteSpace(root))
            {
                root = Path.GetTempPath();
            }

            var dir = Path.Combine(root, "ShotNoTrack");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string DefaultVaultPath => Path.Combine(DefaultVaultDirectory, "vault.snt");

    public static string DefaultWindowsVaultPath => Path.Combine(DefaultVaultDirectory, "vault.sntw");
}
