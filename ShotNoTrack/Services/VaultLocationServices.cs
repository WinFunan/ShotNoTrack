// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using ShotNoTrack.Core;

namespace ShotNoTrack.Services;

public enum VaultLocationPathError
{
    None,
    InvalidFolder,
    InvalidFileName,
}

/// <summary>
/// Platform container picker used by the desktop host to choose the vault
/// container folder and file name (including an optional custom extension).
/// The default file name is vault.sntw, but any valid file name is accepted;
/// using an extension other than .sntw is allowed with a UI hint that it is
/// not recommended. Implementations must not rely on shell/Shell MRU history
/// or record the previously opened folder.
/// </summary>
public interface IVaultLocationPicker
{
    bool IsSupported { get; }

    /// <summary>
    /// Shows a container chooser and returns the selected filesystem file path
    /// (folder + custom file name), or null when cancelled. The picker must not
    /// persist or log the chosen path or keep a "last opened folder" history.
    /// </summary>
    Task<string?> PickVaultPathAsync(string? initialVaultPath);
}

/// <summary>
/// Desktop vault-container location preference store. App preferences and the
/// auto-unlock key stay in the app's local data directory; only the vault
/// container path is affected by the custom location. Windows CNG wrap data is
/// inline in the container file header and moves with the container.
///
/// The default Windows file name is vault.sntw, but a user-selected file name
/// and extension are allowed (a non-.sntw extension works but is not
/// recommended). When "do not persist location" is enabled, only a boolean
/// preference is stored. Any previously stored custom path file is overwritten
/// and deleted, and every app launch must ask the user to choose the container
/// path again.
/// </summary>
public static class VaultLocationStore
{
    /// <summary>Default container file name used for new Windows vaults.</summary>
    public const string VaultFileName = "vault.sntw";
    private const string LocationFileName = "vault_location.txt";
    private const string DoNotPersistFileName = "vault_location_ephemeral.txt";

    private static readonly char[] WindowsInvalidFileNameChars = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    public static bool DoNotPersist
    {
        get => TryLoadBool(DoNotPersistFileName) ?? false;
        set => TrySaveBool(DoNotPersistFileName, value);
    }

    /// <summary>
    /// Resolves the startup vault path on desktop. When
    /// <paramref name="requiresManualSelection"/> is true, no path is available
    /// and the UI must ask the user to choose a container path; the returned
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
        return TryReadPersistedVaultPath() ?? VaultPaths.DefaultWindowsVaultPath;
    }

    public static string CombineFolderAndVaultPath(string folder)
    {
        if (!TryCombineFolderAndFileName(folder, VaultFileName, out var fullPath, out var error))
        {
            throw error == VaultLocationPathError.InvalidFolder
                ? new DirectoryNotFoundException("The selected vault directory does not exist.")
                : new ArgumentException("The vault file name is invalid.", nameof(folder));
        }

        return fullPath;
    }

    /// <summary>
    /// Combines an existing folder with a user-supplied container file name.
    /// Any valid file name and extension is accepted; no extension is appended.
    /// </summary>
    public static bool TryCombineFolderAndFileName(
        string? folder,
        string? fileName,
        out string fullPath,
        out VaultLocationPathError error)
    {
        fullPath = string.Empty;
        error = VaultLocationPathError.None;

        if (string.IsNullOrWhiteSpace(folder))
        {
            error = VaultLocationPathError.InvalidFolder;
            return false;
        }

        string normalizedFolder;
        try
        {
            normalizedFolder = Path.GetFullPath(folder.Trim().Trim('"'));
        }
        catch
        {
            error = VaultLocationPathError.InvalidFolder;
            return false;
        }

        if (!Directory.Exists(normalizedFolder))
        {
            error = VaultLocationPathError.InvalidFolder;
            return false;
        }

        if (!TryValidateFileName(fileName, out var normalizedFileName))
        {
            error = VaultLocationPathError.InvalidFileName;
            return false;
        }

        try
        {
            var candidate = Path.GetFullPath(Path.Combine(normalizedFolder, normalizedFileName));
            if (Directory.Exists(candidate))
            {
                error = VaultLocationPathError.InvalidFileName;
                return false;
            }

            fullPath = candidate;
            return true;
        }
        catch
        {
            error = VaultLocationPathError.InvalidFileName;
            return false;
        }
    }

    /// <summary>
    /// Validates and normalizes a full container file path (folder + custom
    /// file name). The parent folder must exist; the file itself may or may not
    /// exist yet.
    /// </summary>
    public static bool TryNormalizeVaultFilePath(
        string? vaultPath,
        out string fullPath,
        out VaultLocationPathError error)
    {
        fullPath = string.Empty;
        error = VaultLocationPathError.None;

        if (string.IsNullOrWhiteSpace(vaultPath))
        {
            error = VaultLocationPathError.InvalidFolder;
            return false;
        }

        var raw = vaultPath.Trim().Trim('"');
        if (raw.Length == 0 || Path.EndsInDirectorySeparator(raw))
        {
            error = VaultLocationPathError.InvalidFileName;
            return false;
        }

        string? directory;
        string fileName;
        try
        {
            directory = Path.GetDirectoryName(raw);
            fileName = Path.GetFileName(raw);
        }
        catch
        {
            error = VaultLocationPathError.InvalidFolder;
            return false;
        }

        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            error = VaultLocationPathError.InvalidFolder;
            return false;
        }

        if (!TryValidateFileName(fileName, out var normalizedFileName))
        {
            error = VaultLocationPathError.InvalidFileName;
            return false;
        }

        try
        {
            var candidate = Path.GetFullPath(Path.Combine(Path.GetFullPath(directory), normalizedFileName));
            if (Directory.Exists(candidate))
            {
                error = VaultLocationPathError.InvalidFileName;
                return false;
            }

            fullPath = candidate;
            return true;
        }
        catch
        {
            error = VaultLocationPathError.InvalidFileName;
            return false;
        }
    }

    private static bool TryValidateFileName(string? fileName, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        var trimmed = fileName.Trim();
        if (trimmed.Length == 0 || trimmed.Length > 255 || trimmed is "." or "..")
        {
            return false;
        }

        if (trimmed[^1] is ' ' or '.')
        {
            return false;
        }

        var invalidChars = Path.GetInvalidFileNameChars();
        foreach (var c in trimmed)
        {
            if (c < 32 || Array.IndexOf(WindowsInvalidFileNameChars, c) >= 0 || Array.IndexOf(invalidChars, c) >= 0)
            {
                return false;
            }
        }

        // Windows reserves device names regardless of extension (for example
        // CON.txt or NUL.dat). Reject them before a file operation can normalize
        // or fail unexpectedly.
        var baseName = trimmed.Split('.')[0];
        if (IsReservedDeviceName(baseName))
        {
            return false;
        }

        normalized = trimmed;
        return true;
    }

    private static bool IsReservedDeviceName(string name)
    {
        if (name.Equals("CON", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("AUX", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("NUL", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (name.Length == 4 &&
            (name.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
             name.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
            name[3] is >= '1' and <= '9')
        {
            return true;
        }

        return false;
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
                Path.GetFullPath(VaultPaths.DefaultWindowsVaultPath),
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

            if (!Path.IsPathFullyQualified(stored) ||
                !TryNormalizeVaultFilePath(stored, out var fullPath, out _))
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
            var directory = VaultPaths.DefaultVaultDirectory;
            return string.IsNullOrEmpty(directory) ? null : Path.Combine(directory, fileName);
        }
        catch
        {
            return null;
        }
    }
}
