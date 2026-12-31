// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Security.Cryptography;

namespace ShotNoTrack.Core;

/// <summary>
/// Result of a role-agnostic cross-Base slot copy/move operation. An Index
/// slot is copied together with all its referenced shard slots; the
/// destination slots are always chosen from currently empty destination
/// slots.
/// </summary>
public sealed record SlotTransferResult(
    int SourceBaseIndex,
    int SourceSlotIndex,
    int DestinationBaseIndex,
    int DestinationIndexSlot,
    SlotMediaType MediaType,
    int Length,
    IReadOnlyList<int> DestinationShardSlots,
    bool SourceCleared)
{
    public int DestinationSlotCount => 1 + DestinationShardSlots.Count;
}

/// <summary>
/// Generic, role-agnostic cross-Base slot transfer helpers. The upper layer
/// may use these to implement user-facing capture buffers or album moves
/// without teaching the vault format about roles. Writes are per-slot WAL
/// operations, not a multi-slot atomic transaction: a crash or failure after
/// the destination write but before clearing the source can leave a duplicate
/// in both Bases, but never clears the source first. Plaintext is zeroed
/// before returning.
/// </summary>
public static class VaultTransfer
{
    /// <summary>
    /// Copies one standalone slot, or one Index slot together with all its
    /// shard slots, from <paramref name="source"/> to free slots in
    /// <paramref name="destination"/>. The source remains unchanged.
    /// </summary>
    public static SlotTransferResult CopySlot(
        VaultSession source,
        int sourceSlotIndex,
        VaultSession destination)
        => TransferSlot(source, sourceSlotIndex, destination, clearSource: false);

    /// <summary>
    /// Copies one slot/media group to free destination slots, verifies the
    /// destination metadata, and only then clears the source slot/media group.
    /// A failure or process interruption before the clear leaves the source
    /// intact (possibly with a duplicate in the destination).
    /// </summary>
    public static SlotTransferResult MoveSlot(
        VaultSession source,
        int sourceSlotIndex,
        VaultSession destination)
        => TransferSlot(source, sourceSlotIndex, destination, clearSource: true);

    /// <summary>
    /// Returns how many destination slots a transfer of the given source slot
    /// requires (including the index slot for sharded media). Returns 0 for an
    /// empty slot. Throws for a direct Shard slot.
    /// </summary>
    public static int GetRequiredDestinationSlots(VaultSession source, int sourceSlotIndex)
    {
        ArgumentNullException.ThrowIfNull(source);
        var info = source.TryGetSlotInfo(sourceSlotIndex);
        if (info is null)
        {
            return 0;
        }

        if (info.Type == SlotMediaType.Shard)
        {
            throw new InvalidOperationException(
                "Shard slots must be transferred through their Index slot.");
        }

        if (info.Type != SlotMediaType.Index)
        {
            return 1;
        }

        var plan = source.GetSlotClearPlan(sourceSlotIndex);
        return plan?.TotalSlotCount ?? 1;
    }

    private static SlotTransferResult TransferSlot(
        VaultSession source,
        int sourceSlotIndex,
        VaultSession destination,
        bool clearSource)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        if (!ReferenceEquals(source.Owner, destination.Owner))
        {
            throw new ArgumentException("Source and destination sessions must belong to the same unlocked vault.");
        }

        if (ReferenceEquals(source, destination))
        {
            throw new ArgumentException("Source and destination sessions must be different Bases.");
        }

        var info = source.TryGetSlotInfo(sourceSlotIndex)
            ?? throw new InvalidOperationException("Source slot is empty.");
        if (info.Type == SlotMediaType.Shard)
        {
            throw new InvalidOperationException(
                "Shard slots must be transferred through their Index slot.");
        }

        if (info.Type == SlotMediaType.Index)
        {
            return TransferSharded(source, sourceSlotIndex, destination, clearSource);
        }

        return TransferSingle(source, sourceSlotIndex, destination, info, clearSource);
    }

    private static SlotTransferResult TransferSingle(
        VaultSession source,
        int sourceSlotIndex,
        VaultSession destination,
        SlotInfo info,
        bool clearSource)
    {
        var freeSlots = destination.GetFreeSlots();
        if (freeSlots.Count < 1)
        {
            throw new InsufficientSlotsException(1, freeSlots.Count, 0);
        }

        var destinationSlot = freeSlots[0];
        var slot = source.ReadSlotWithInfo(sourceSlotIndex);
        var data = slot.Data;
        try
        {
            destination.SaveSlotIfFree(destinationSlot, data, info.Type);
            VerifySingle(destination, destinationSlot, info.Type, data.Length);
            if (clearSource)
            {
                source.ClearSlot(sourceSlotIndex);
            }

            return new SlotTransferResult(
                source.BaseIndex,
                sourceSlotIndex,
                destination.BaseIndex,
                destinationSlot,
                info.Type,
                data.Length,
                Array.Empty<int>(),
                clearSource);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(data);
        }
    }

    private static SlotTransferResult TransferSharded(
        VaultSession source,
        int sourceSlotIndex,
        VaultSession destination,
        bool clearSource)
    {
        var sharded = source.ReadShardedMedia(sourceSlotIndex);
        var data = sharded.Data;
        try
        {
            var shardCount = sharded.ShardSlots.Count;
            var requiredSlots = 1 + shardCount;
            var freeSlots = destination.GetFreeSlots();
            if (freeSlots.Count < requiredSlots)
            {
                throw new InsufficientSlotsException(requiredSlots, freeSlots.Count, 0);
            }

            var destinationIndexSlot = freeSlots[0];
            var destinationShardSlots = new int[shardCount];
            for (var i = 0; i < shardCount; i++)
            {
                destinationShardSlots[i] = freeSlots[1 + i];
            }

            destination.Owner.SaveShardedMedia(
                destination.BaseIndex,
                destinationIndexSlot,
                sharded.MediaType,
                data,
                destinationShardSlots);
            VerifySharded(
                destination,
                destinationIndexSlot,
                sharded.MediaType,
                sharded.TotalLength,
                destinationShardSlots);

            if (clearSource)
            {
                source.ClearSlot(sourceSlotIndex);
            }

            var length = sharded.TotalLength > int.MaxValue
                ? int.MaxValue
                : (int)sharded.TotalLength;
            return new SlotTransferResult(
                source.BaseIndex,
                sourceSlotIndex,
                destination.BaseIndex,
                destinationIndexSlot,
                sharded.MediaType,
                length,
                destinationShardSlots,
                clearSource);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(data);
        }
    }

    private static void VerifySingle(
        VaultSession destination,
        int destinationSlot,
        SlotMediaType expectedType,
        int expectedLength)
    {
        var written = destination.TryGetSlotInfo(destinationSlot);
        if (written is null ||
            written.Type != expectedType ||
            written.Length != expectedLength)
        {
            throw new InvalidDataException("Destination slot verification failed after transfer.");
        }
    }

    private static void VerifySharded(
        VaultSession destination,
        int destinationIndexSlot,
        SlotMediaType expectedMediaType,
        long expectedLength,
        IReadOnlyList<int> expectedShardSlots)
    {
        var indexInfo = destination.TryGetSlotInfo(destinationIndexSlot);
        if (indexInfo is null || indexInfo.Type != SlotMediaType.Index)
        {
            throw new InvalidDataException("Destination index slot verification failed after transfer.");
        }

        var indexSlot = destination.ReadSlotWithInfo(destinationIndexSlot);
        try
        {
            var parsed = ShardedMediaFormat.Parse(
                indexSlot.Data,
                destination.SlotCount,
                destination.SlotSize,
                destinationIndexSlot);
            if (parsed.MediaType != expectedMediaType ||
                parsed.TotalLength != expectedLength ||
                parsed.ShardSlots.Length != expectedShardSlots.Count)
            {
                throw new InvalidDataException("Destination media index verification failed after transfer.");
            }

            for (var i = 0; i < expectedShardSlots.Count; i++)
            {
                if (parsed.ShardSlots[i] != expectedShardSlots[i])
                {
                    throw new InvalidDataException("Destination shard mapping verification failed after transfer.");
                }

                var shardInfo = destination.TryGetSlotInfo(expectedShardSlots[i]);
                var expectedShardLength = (int)Math.Min(
                    destination.SlotSize,
                    expectedLength - (long)i * destination.SlotSize);
                if (shardInfo is null ||
                    shardInfo.Type != SlotMediaType.Shard ||
                    shardInfo.Length != expectedShardLength)
                {
                    throw new InvalidDataException("Destination shard slot verification failed after transfer.");
                }
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(indexSlot.Data);
        }
    }
}
