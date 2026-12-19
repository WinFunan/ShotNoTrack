// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Security.Cryptography;
using ShotNoTrack.Core;

namespace ShotNoTrack.Services;

/// <summary>
/// Stores the opt-in convenience auto-unlock key in the app's private
/// directory next to the vault. This is deliberately a weaker mode: anyone
/// who can read the app's private files (root, backup extraction, malware in
/// the same sandbox, forensic image) can unwrap the vault header without the
/// recovery key or Keystore authentication. The recovery-key wrap remains
/// valid as a fallback.
/// </summary>
public static class LocalAutoUnlockStore
{
    private const string KeyFileName = "auto_unlock.key";
    private const int KeySize = 32;

    public static string? TryGetKeyPath()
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
                : Path.Combine(directory, KeyFileName);
        }
        catch
        {
            return null;
        }
    }

    public static PinnedByteBuffer CreateAndSaveKey()
    {
        var path = TryGetKeyPath()
            ?? throw new InvalidOperationException("Auto-unlock key path is unavailable.");
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporaryPath = path + ".tmp";
        var key = new PinnedByteBuffer(KeySize);
        try
        {
            RandomNumberGenerator.Fill(key.AsSpan());
            var options = new FileStreamOptions
            {
                Mode = FileMode.Create,
                Access = FileAccess.Write,
                Share = FileShare.None,
            };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            using (var stream = new FileStream(temporaryPath, options))
            {
                stream.Write(key.AsReadOnlySpan());
                stream.Flush(true);
            }

            if (!OperatingSystem.IsWindows())
            {
                try
                {
                    File.SetUnixFileMode(
                        temporaryPath,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
                catch
                {
                    // Best-effort permission tightening on Android/filesystems without chmod.
                }
            }

            // Atomic replace within the same directory so a crash never leaves a
            // half-written key file or silently truncates the previous one.
            File.Move(temporaryPath, path, overwrite: true);
            return key;
        }
        catch
        {
            key.Dispose();
            WipeAndDeleteFile(temporaryPath);
            throw;
        }
    }

    /// <summary>
    /// Removes a leftover temporary key file from a previous process death.
    /// Called at startup and before reading the key.
    /// </summary>
    public static void CleanupStaleTempFile()
    {
        try
        {
            var path = TryGetKeyPath();
            if (path is not null)
            {
                WipeAndDeleteFile(path + ".tmp");
            }
        }
        catch
        {
            // Best-effort startup cleanup.
        }
    }

    public static PinnedByteBuffer? TryReadKey()
    {
        CleanupStaleTempFile();
        PinnedByteBuffer? key = null;
        try
        {
            var path = TryGetKeyPath();
            if (path is null || !File.Exists(path))
            {
                return null;
            }

            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read);
            if (stream.Length != KeySize)
            {
                return null;
            }

            key = new PinnedByteBuffer(KeySize);
            stream.ReadExactly(key.AsSpan());
            return key;
        }
        catch
        {
            key?.Dispose();
            return null;
        }
    }

    public static void DeleteKey()
    {
        try
        {
            var path = TryGetKeyPath();
            if (path is not null)
            {
                WipeAndDeleteFile(path);
                WipeAndDeleteFile(path + ".tmp");
            }
        }
        catch
        {
            // Best-effort removal; the vault's auto-unlock wrap is cleared separately.
        }
    }

    private static void WipeAndDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var length = new FileInfo(path).Length;
                using (var stream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Write,
                    FileShare.None))
                {
                    var zeros = new byte[Math.Min(Math.Max(length, 1), 4096)];
                    long remaining = length;
                    while (remaining > 0)
                    {
                        var count = (int)Math.Min(zeros.Length, remaining);
                        stream.Write(zeros, 0, count);
                        remaining -= count;
                    }

                    stream.Flush(true);
                }
            }
        }
        catch
        {
            // Best-effort overwrite; deletion below still runs.
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort deletion of the local key/temp file.
        }
    }
}
