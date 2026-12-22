// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using ShotNoTrack.Core;

namespace ShotNoTrack.Services;

/// <summary>
/// Platform folder picker used by the desktop host to choose the vault
/// container directory. The vault itself is always named vault.snt inside the
/// chosen directory. Implementations must not rely on shell/Shell MRU history
/// or record the previously opened folder.
/// </summary>
public interface IVaultLocationPicker
{
    bool IsSupported { get; }

    /// <summary>
    /// Shows a folder chooser and returns the selected filesystem directory,
    /// or null when cancelled. The picker must not persist or log the chosen
    /// path or keep a "last opened folder" history.
    /// </summary>
    Task<string?> PickFolderAsync(string? initialDirectory);
}

/// <summary>
/// Desktop vault-container location preference store. Standard app preferences
/// (including this store's own files, auto-unlock key and Windows CNG wrap
/// file) stay in the app's local data directory; only the vault.snt path is
/// affected by the custom location.
///
/// When "do not persist location" is enabled, only a boolean preference is
/// stored. Any previously stored custom path file is overwritten and deleted,
/// and every app launch must ask the user to choose the container folder again.
/// </summary>
public static class VaultLocationStore
{
    public const string VaultFileName = "vault.snt";
    private const string LocationFileName = "vault_location.txt";
    private const string DoNotPersistFileName = "vault_location_ephemeral.txt";

    public static bool DoNotPersist
    {
        get => TryLoadBool(DoNotPersistFileName) ?? false;
        set => TrySaveBool(DoNotPersistFileName, value);
    }

    /// <summary>
    /// Resolves the startup vault path on desktop. When
    /// <paramref name="requiresManualSelection"/> is true, no path is available
    /// and the UI must ask the user to choose a container folder; the returned
    /// string is then empty.
    /// </summary>
    public static string ResolveStartupVaultPath(out bool requiresManualSelection)
    {
        if (DoNotPersist)
        {
            requiresManualSelection = true;
            return string.Empty;
        }

        requiresManualSelection = false;
        return TryReadPersistedVaultPath() ?? VaultPaths.DefaultVaultPath;
    }

    public static string CombineFolderAndVaultPath(string folder)
    {
        var fullFolder = Path.GetFullPath(folder.Trim().Trim('"'));
        if (!Directory.Exists(fullFolder))
        {
            throw new DirectoryNotFoundException("The selected vault directory does not exist.");
        }

        return Path.Combine(fullFolder, VaultFileName);
    }

    /// <summary>
    /// Records the currently chosen location according to the persistence
    /// setting. In non-persistent mode the stored path file is deleted; in
    /// persistent mode custom paths are stored and the default path uses no
    /// override file (falling back to the default app data path on startup).
    /// </summary>
    public static void SaveSelection(string vaultPath, bool doNotPersist)
    {
        TrySaveBool(DoNotPersistFileName, doNotPersist);
        if (doNotPersist)
        {
            DeleteStoredPath();
            return;
        }

        SaveCustomPathIfNeeded(vaultPath);
    }

    /// <summary>
    /// Updates the persistence toggle. Enabling non-persistence immediately
    /// removes any stored path; disabling it persists the current session path
    /// when one is available.
    /// </summary>
    public static void SetDoNotPersist(bool doNotPersist, string? currentVaultPath)
    {
        TrySaveBool(DoNotPersistFileName, doNotPersist);
        if (doNotPersist)
        {
            DeleteStoredPath();
        }
        else if (!string.IsNullOrWhiteSpace(currentVaultPath))
        {
            SaveCustomPathIfNeeded(currentVaultPath);
        }
    }

    public static bool IsDefaultVaultPath(string vaultPath)
    {
        try
        {
            return string.Equals(
                Path.GetFullPath(vaultPath),
                Path.GetFullPath(VaultPaths.DefaultVaultPath),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static void SaveCustomPathIfNeeded(string vaultPath)
    {
        try
        {
            var normalized = Path.GetFullPath(vaultPath);
            if (IsDefaultVaultPath(normalized))
            {
                DeleteStoredPath();
                return;
            }

            var path = TryGetStoreFilePath(LocationFileName);
            if (path is not null)
            {
                File.WriteAllText(path, normalized);
            }
        }
        catch
        {
            // Best-effort persistence; the current session still uses the chosen path.
        }
    }

    private static string? TryReadPersistedVaultPath()
    {
        try
        {
            var path = TryGetStoreFilePath(LocationFileName);
            if (path is null || !File.Exists(path))
            {
                return null;
            }

            var stored = File.ReadAllText(path).Trim();
            if (string.IsNullOrWhiteSpace(stored))
            {
                return null;
            }

            var fullPath = Path.GetFullPath(stored);
            if (!Path.IsPathFullyQualified(fullPath) ||
                !string.Equals(Path.GetFileName(fullPath), VaultFileName, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return fullPath;
        }
        catch
        {
            return null;
        }
    }

    private static void DeleteStoredPath()
    {
        try
        {
            var path = TryGetStoreFilePath(LocationFileName);
            if (path is null || !File.Exists(path))
            {
                return;
            }

            // Best-effort overwrite before deletion so the last chosen folder
            // is not left in plaintext in the preference file.
            var length = (int)Math.Clamp(new FileInfo(path).Length, 1, 32 * 1024);
            var wipe = new byte[length];
            try
            {
                System.Security.Cryptography.RandomNumberGenerator.Fill(wipe);
                using (var stream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Write,
                    FileShare.None))
                {
                    stream.Write(wipe, 0, wipe.Length);
                    stream.Flush(true);
                }
            }
            finally
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(wipe);
            }

            File.Delete(path);
        }
        catch
        {
            try
            {
                var path = TryGetStoreFilePath(LocationFileName);
                if (path is not null && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // Best-effort cleanup of the stored path.
            }
        }
    }

    private static bool? TryLoadBool(string fileName)
    {
        try
        {
            var path = TryGetStoreFilePath(fileName);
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
            var path = TryGetStoreFilePath(fileName);
            if (path is not null)
            {
                File.WriteAllText(path, value ? "1" : "0");
            }
        }
        catch
        {
            // Best-effort preference persistence.
        }
    }

    private static string? TryGetStoreFilePath(string fileName)
    {
        try
        {
            var defaultVaultPath = VaultPaths.DefaultVaultPath;
            if (string.IsNullOrWhiteSpace(defaultVaultPath))
            {
                return null;
            }

            var directory = Path.GetDirectoryName(defaultVaultPath);
            return string.IsNullOrEmpty(directory) ? null : Path.Combine(directory, fileName);
        }
        catch
        {
            return null;
        }
    }
}
