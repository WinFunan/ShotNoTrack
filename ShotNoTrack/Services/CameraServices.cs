// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
namespace ShotNoTrack.Services;

public interface ICameraCaptureLauncher
{
    bool IsSupported { get; }

    /// <summary>
    /// Opens the platform camera and returns the captured JPEG bytes in memory.
    /// The caller is responsible for encrypting and zeroing the buffer.
    /// </summary>
    Task<byte[]?> CaptureAsync();
}

public static class PlatformServices
{
    public static ICameraCaptureLauncher? Camera { get; set; }
}
