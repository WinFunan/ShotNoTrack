// SPDX-License-Identifier: GPL-3.0-or-later
namespace ShotNoTrack.Core;

public enum SlotMediaType : uint
{
    Unknown = 0,
    Photo = 1,
    Video = 2,
    Audio = 3,
    Text = 4,
}

public sealed record SlotInfo(int Index, SlotMediaType Type, int Length);

public sealed record SlotReadResult(SlotInfo Info, byte[] Data);

public sealed class InvalidPasswordException : Exception
{
    public InvalidPasswordException(string message) : base(message)
    {
    }
}
