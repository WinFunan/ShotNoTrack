// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

/// <summary>
/// In-process hand-off for captured photo/video bytes and the base/slot
/// selected in the camera screen. The camera activity and the Avalonia activity
/// live in the same process, so the media never touches persistent storage
/// through this hand-off. Video recording itself uses a temporary app-private
/// cache file that is overwritten and deleted before hand-off.
/// </summary>
internal static class CameraCaptureBridge
{
    public static byte[]? PendingData { get; set; }

    public static CameraCaptureMode PendingMode { get; set; }

    public static int PendingBaseIndex { get; set; }

    public static int PendingSlotIndex { get; set; }

    public static int PendingMaxSlots { get; set; }

    public static int[]? PendingShardSlots { get; set; }

    public static void Clear()
    {
        if (PendingData is not null)
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(PendingData);
            PendingData = null;
        }

        PendingMode = CameraCaptureMode.Photo;
        PendingBaseIndex = 0;
        PendingSlotIndex = 0;
        PendingMaxSlots = 0;
        PendingShardSlots = null;
    }
}
