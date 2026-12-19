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

        var key = new PinnedByteBuffer(KeySize);
        try
        {
            RandomNumberGenerator.Fill(key.AsSpan());
            using var stream = new FileStream(
                path,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None);
            stream.Write(key.AsReadOnlySpan());
            stream.Flush(true);
            return key;
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    public static PinnedByteBuffer? TryReadKey()
    {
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
            if (path is not null && File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort removal; the vault's auto-unlock wrap is cleared separately.
        }
    }
}
