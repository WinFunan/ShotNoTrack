// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Security.Cryptography;

namespace ShotNoTrack.Core;

/// <summary>
/// In-process header-key cache implementing the N-minute authentication grace
/// period. Nothing here is persisted; a process restart always requires
/// Keystore authentication or the external recovery key. The cached key lives
/// in a pinned buffer and is zeroed on expiry or explicit clear.
/// </summary>
public static class VaultHeaderSession
{
    public static readonly TimeSpan GracePeriod = TimeSpan.FromMinutes(15);

    private static readonly object Sync = new();
    private static PinnedByteBuffer? _headerKey;
    private static DateTimeOffset _verifiedAt;
    private static string? _path;

    internal static Func<DateTimeOffset> Clock { get; set; } = static () => DateTimeOffset.UtcNow;

    public static bool TryGet(string path, out byte[] headerKey)
    {
        headerKey = Array.Empty<byte>();
        lock (Sync)
        {
            if (!IsValidLocked(path))
            {
                return false;
            }

            headerKey = _headerKey!.AsReadOnlySpan().ToArray();
            return true;
        }
    }

    /// <summary>
    /// Copies the cached header key directly into a caller-supplied
    /// (preferably pinned) buffer, avoiding an extra ordinary heap copy.
    /// </summary>
    public static bool TryCopy(string path, Span<byte> headerKey)
    {
        lock (Sync)
        {
            if (!IsValidLocked(path))
            {
                return false;
            }

            var source = _headerKey!.AsReadOnlySpan();
            if (headerKey.Length < source.Length)
            {
                throw new ArgumentException(
                    "Destination buffer is too small for the cached header key.",
                    nameof(headerKey));
            }

            source.CopyTo(headerKey);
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
            var buffer = new PinnedByteBuffer(headerKey.Length);
            headerKey.CopyTo(buffer.AsSpan());
            _headerKey = buffer;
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

    private static bool IsValidLocked(string path)
    {
        if (_headerKey is null ||
            !string.Equals(_path, path, StringComparison.Ordinal) ||
            Clock() - _verifiedAt > GracePeriod)
        {
            ClearLocked();
            return false;
        }

        return true;
    }

    private static void ClearLocked()
    {
        if (_headerKey is not null)
        {
            _headerKey.Dispose();
            _headerKey = null;
        }

        _path = null;
        _verifiedAt = default;
    }
}
