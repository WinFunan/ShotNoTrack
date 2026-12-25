// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
namespace ShotNoTrack.Core;

/// <summary>
/// Media type stored in a slot's encrypted manifest metadata.
/// </summary>
public enum SlotMediaType : uint
{
    Unknown = 0,
    Photo = 1,
    Video = 2,
    Audio = 3,
    Text = 4,
    Index = 5,
    Shard = 6,
    File = 7,
}

/// <summary>
/// Logical slot metadata: slot index, media type and plaintext length in bytes.
/// </summary>
public sealed record SlotInfo(int Index, SlotMediaType Type, int Length);

/// <summary>
/// Logical slot metadata together with its decrypted payload bytes.
/// </summary>
public sealed record SlotReadResult(SlotInfo Info, byte[] Data);

/// <summary>
/// Result of writing a media object split across an index slot and shard slots.
/// </summary>
public sealed record ShardedMediaWriteResult(
    int IndexSlot,
    SlotMediaType MediaType,
    long TotalLength,
    IReadOnlyList<int> ShardSlots);

/// <summary>
/// Reassembled media read from an encrypted index slot and its shard slots.
/// </summary>
public sealed record ShardedMediaReadResult(
    int IndexSlot,
    SlotMediaType MediaType,
    long TotalLength,
    IReadOnlyList<int> ShardSlots,
    byte[] Data);

/// <summary>
/// Describes what clearing a slot will erase. For an Index slot,
/// <see cref="ShardSlots"/> lists the shard slots referenced by its encrypted
/// index; clearing the index therefore clears the whole media group.
/// </summary>
public sealed record SlotClearPlan(
    int SlotIndex,
    SlotMediaType Type,
    IReadOnlyList<int> ShardSlots)
{
    public int TotalSlotCount => 1 + ShardSlots.Count;
}

/// <summary>
/// Result of clearing one standalone slot or an index plus all its shards.
/// </summary>
public sealed record SlotClearResult(
    int SlotIndex,
    SlotMediaType Type,
    IReadOnlyList<int> ClearedSlots);

/// <summary>
/// Thrown when a Base password does not authenticate its encrypted private key.
/// </summary>
public sealed class InvalidPasswordException : Exception
{
    public InvalidPasswordException(string message) : base(message)
    {
    }
}

/// <summary>
/// Thrown when sharded media does not fit in the available contiguous free slots.
/// </summary>
public sealed class InsufficientSlotsException : Exception
{
    public InsufficientSlotsException(int requiredSlots, int availableSlots, int startSlotIndex)
        : base(
            $"Sharded media needs {requiredSlots} consecutive slot(s) from slot {startSlotIndex}, " +
            $"but only {availableSlots} slot(s) are available.")
    {
        RequiredSlots = requiredSlots;
        AvailableSlots = availableSlots;
        StartSlotIndex = startSlotIndex;
    }

    public int RequiredSlots { get; }

    public int AvailableSlots { get; }

    public int StartSlotIndex { get; }
}
