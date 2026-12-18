// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
namespace ShotNoTrack.Android;

/// <summary>
/// In-process hand-off for the captured JPEG. The camera activity and the
/// Avalonia activity live in the same process, so the bytes never touch disk.
/// </summary>
internal static class CameraCaptureBridge
{
    public static byte[]? PendingJpeg { get; set; }
}
