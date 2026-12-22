// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Avalonia.Controls;
using ShotNoTrack.Services;

namespace ShotNoTrack.Desktop;

/// <summary>
/// Opens the desktop camera window and returns its in-memory JPEG/AVI result
/// to the shared camera capture contract. One camera window is allowed at a
/// time, and it is modal to the current main or Base operations window.
/// </summary>
public sealed class WindowsCameraCaptureLauncher : ICameraCaptureLauncher
{
    private readonly Func<Window?> _ownerProvider;
    private bool _isOpen;

    public WindowsCameraCaptureLauncher(Func<Window?> ownerProvider)
    {
        _ownerProvider = ownerProvider;
    }

    public bool IsSupported => OperatingSystem.IsWindows();

    public async Task<CameraCaptureResult?> CaptureAsync(CameraCaptureOptions options)
    {
        if (!IsSupported || _isOpen)
        {
            return null;
        }

        var owner = _ownerProvider();
        if (owner is null)
        {
            return null;
        }

        _isOpen = true;
        WindowsCameraWindow? window = null;
        try
        {
            window = new WindowsCameraWindow(options, owner.Icon);
            DesktopWindowLayout.FitToWorkingArea(window, owner);
            DesktopWindowSecurity.ConfigureWindow(window);
            await window.ShowDialog(owner);
            return await window.Result;
        }
        catch
        {
            if (window is not null)
            {
                try
                {
                    window.Close();
                }
                catch
                {
                    // Best-effort cleanup when the modal camera window fails.
                }
            }

            return null;
        }
        finally
        {
            _isOpen = false;
        }
    }
}
