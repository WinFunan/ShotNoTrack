// SPDX-License-Identifier: GPL-3.0-or-later
using System.Security.Cryptography;

namespace ShotNoTrack.Core;

/// <summary>
/// In-process header-key cache implementing the N-minute authentication grace
/// period. Nothing here is persisted; a process restart always requires
/// Keystore authentication or the external recovery key. Entries are zeroed on
/// expiry or explicit clear.
/// </summary>
public static class VaultHeaderSession
{
    public static readonly TimeSpan GracePeriod = TimeSpan.FromMinutes(15);

    private static readonly object Sync = new();
    private static byte[]? _headerKey;
    private static DateTimeOffset _verifiedAt;
    private static string? _path;

    internal static Func<DateTimeOffset> Clock { get; set; } = static () => DateTimeOffset.UtcNow;

    public static bool TryGet(string path, out byte[] headerKey)
    {
        headerKey = Array.Empty<byte>();
        lock (Sync)
        {
            if (_headerKey is null ||
                !string.Equals(_path, path, StringComparison.Ordinal) ||
                Clock() - _verifiedAt > GracePeriod)
            {
                ClearLocked();
                return false;
            }

            headerKey = _headerKey.ToArray();
            return true;
        }
    }

    public static void Store(string path, ReadOnlySpan<byte> headerKey)
    {
        if (headerKey.Length == 0)
        {
            return;
        }

        lock (Sync)
        {
            ClearLocked();
            _headerKey = headerKey.ToArray();
            _verifiedAt = Clock();
            _path = path;
        }
    }

    public static void Clear()
    {
        lock (Sync)
        {
            ClearLocked();
        }
    }

    private static void ClearLocked()
    {
        if (_headerKey is not null)
        {
            CryptographicOperations.ZeroMemory(_headerKey);
            _headerKey = null;
        }

        _path = null;
        _verifiedAt = default;
    }
}
