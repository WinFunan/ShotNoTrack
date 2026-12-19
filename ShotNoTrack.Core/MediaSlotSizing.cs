// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
namespace ShotNoTrack.Core;

/// <summary>
/// Shared slot-count arithmetic for media capture/sharding. These helpers keep
/// the camera's size limit and the vault's write validation in agreement.
/// </summary>
public static class MediaSlotSizing
{
    /// <summary>
    /// Target video encoding bitrate used by the camera and the capture-time
    /// estimate shown before recording. 4 Mbps corresponds to 500,000 bytes/s
    /// (actual output size varies slightly with encoder and scene content).
    /// </summary>
    public const int DefaultVideoEncodingBitRate = 4_000_000;

    public const long DefaultVideoBytesPerSecond = DefaultVideoEncodingBitRate / 8;

    /// <summary>
    /// Total slots a media payload occupies: 1 for a single-slot save, or
    /// 1 index slot + ceil(length / slotBodySize) shard slots when it does not
    /// fit in one slot.
    /// </summary>
    public static int GetRequiredSlots(int totalLength, int slotBodySize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(totalLength);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotBodySize);
        if (totalLength <= slotBodySize)
        {
            return 1;
        }

        var shardCount = ((long)totalLength + slotBodySize - 1) / slotBodySize;
        var required = 1 + shardCount;
        if (required > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(totalLength));
        }

        return (int)required;
    }

    /// <summary>
    /// Largest media payload that can be stored using at most
    /// <paramref name="maxSlots"/> total slots (including a possible index
    /// slot). A 1-slot budget means a single-slot save; for 2 slots the payload
    /// must still fit in one slot, because any larger payload would need 1 index
    /// + 2 shards = 3 slots. Budgets of 3+ slots allow the sharded layout.
    /// </summary>
    public static long GetMaxMediaBytes(int maxSlots, int slotBodySize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSlots);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotBodySize);
        if (maxSlots == 1)
        {
            return slotBodySize;
        }

        return (long)(maxSlots - 1) * slotBodySize;
    }

    /// <summary>
    /// Estimates the maximum recordable duration in seconds for a byte budget,
    /// capped by <paramref name="maxDurationSeconds"/>. Returns 1 second for a
    /// positive budget smaller than one second's worth of bytes so the UI does
    /// not show "0 seconds" for tiny test slots.
    /// </summary>
    public static int EstimateVideoSeconds(
        long maxMediaBytes,
        int maxDurationSeconds,
        long bytesPerSecond = DefaultVideoBytesPerSecond)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDurationSeconds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bytesPerSecond);
        if (maxMediaBytes <= 0)
        {
            return 0;
        }

        var rawSeconds = Math.Max(1L, maxMediaBytes / bytesPerSecond);
        return (int)Math.Min(maxDurationSeconds, rawSeconds);
    }
}
