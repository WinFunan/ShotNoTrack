// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
namespace ShotNoTrack.Core;

public enum SlotMediaType : uint
{
    Unknown = 0,
    Photo = 1,
    Video = 2,
    Audio = 3,
    Text = 4,
    Index = 5,
    Shard = 6,
}

public sealed record SlotInfo(int Index, SlotMediaType Type, int Length);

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

public sealed class InvalidPasswordException : Exception
{
    public InvalidPasswordException(string message) : base(message)
    {
    }
}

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
