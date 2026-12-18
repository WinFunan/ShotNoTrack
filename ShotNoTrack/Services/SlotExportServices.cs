// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using ShotNoTrack.Core;

namespace ShotNoTrack.Services;

public interface ISlotExporter
{
    bool IsSupported { get; }

    /// <summary>
    /// Exports decrypted slot bytes to a user-visible location and returns a
    /// display path/URI, or null/empty if the user cancelled.
    /// </summary>
    Task<string?> ExportAsync(byte[] data, SlotMediaType type, int slotIndex);
}
