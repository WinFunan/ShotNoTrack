// SPDX-License-Identifier: GPL-3.0-or-later
namespace ShotNoTrack.Core;

/// <summary>
/// Shared slot-count arithmetic for media capture/sharding. These helpers keep
/// the camera's size limit and the vault's write validation in agreement.
/// </summary>
public static class MediaSlotSizing
{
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
}
