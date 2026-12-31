// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Security.Cryptography;

namespace ShotNoTrack.Android;

/// <summary>
/// In-process hand-off for recorded audio bytes and the base/slot target
/// selected before opening the recorder. The temporary recording file is
/// overwritten and deleted inside AudioRecordActivity before hand-off.
/// </summary>
internal static class AudioCaptureBridge
{
    public static byte[]? PendingData { get; set; }

    public static int PendingBaseIndex { get; set; }

    public static int PendingSlotIndex { get; set; }

    public static int PendingMaxSlots { get; set; }

    public static void Clear()
    {
        if (PendingData is not null)
        {
            CryptographicOperations.ZeroMemory(PendingData);
            PendingData = null;
        }

        PendingBaseIndex = 0;
        PendingSlotIndex = 0;
        PendingMaxSlots = 0;
    }
}
