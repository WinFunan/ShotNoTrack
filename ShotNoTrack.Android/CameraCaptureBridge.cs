// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
namespace ShotNoTrack.Android;

/// <summary>
/// In-process hand-off for the captured JPEG and the base/slot selected in the
/// camera screen. The camera activity and the Avalonia activity live in the
/// same process, so the bytes never touch disk.
/// </summary>
internal static class CameraCaptureBridge
{
    public static byte[]? PendingJpeg { get; set; }

    public static int PendingBaseIndex { get; set; }

    public static int PendingSlotIndex { get; set; }
}
