// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;

namespace ShotNoTrack.Desktop;

/// <summary>
/// Applies Windows privacy and presentation hardening to app windows:
/// capture exclusion (WDA_EXCLUDEFROMCAPTURE, falling back to WDA_MONITOR),
/// neutral Windows 11 accent-border color, and explicit activation after
/// opening.
///
/// Capture affinity must be set before the window is first shown. Setting it
/// after the window has been presented (for example in Avalonia's Opened
/// event) can leave DWM/composition state stale, which makes Windows 11 leave
/// accent-colored border residue while dragging and can delay pointer
/// interaction until the window is moved. If the Win32 handle is not yet
/// available, the affinity is deferred until after the first frame has had
/// time to present instead of being applied mid-composition.
/// </summary>
internal static class DesktopWindowSecurity
{
    private const uint WdaMonitor = 0x00000001;
    private const uint WdaExcludeFromCapture = 0x00000011;
    private const int DwmwaBorderColor = 34;
    private const int DwmColorNone = unchecked((int)0xFFFFFFFE);
    private static readonly TimeSpan PostShowFallbackDelay = TimeSpan.FromMilliseconds(500);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int attribute,
        ref int value,
        int valueSize);

    public static void ConfigureWindow(Window window)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // Preferred path: Avalonia creates the Win32 handle before Show /
        // ShowDialog, so affinity and border styling are applied before the
        // window is ever presented to DWM. No unprotected first-frame window.
        var affinityApplied = TryApplyWindowProtection(window);

        window.Opened += OnWindowOpenedForActivation;
        if (!affinityApplied)
        {
            window.Opened += OnWindowOpenedForDeferredAffinity;
        }
    }

    private static void OnWindowOpenedForActivation(object? sender, EventArgs e)
    {
        if (sender is not Window window)
        {
            return;
        }

        window.Opened -= OnWindowOpenedForActivation;

        // Ensure a freshly shown main/modal window really owns foreground
        // input; a window opened while another top-level is still settling can
        // otherwise swallow the first click until it is moved.
        Dispatcher.UIThread.Post(
            () =>
            {
                if (window.IsVisible)
                {
                    window.Activate();
                }
            },
            DispatcherPriority.Input);
    }

    private static void OnWindowOpenedForDeferredAffinity(object? sender, EventArgs e)
    {
        if (sender is not Window window)
        {
            return;
        }

        window.Opened -= OnWindowOpenedForDeferredAffinity;

        // Fallback for platforms/handles not available before showing: wait
        // until the first frame has presented instead of changing affinity in
        // the middle of first composition.
        DispatcherTimer.RunOnce(
            () =>
            {
                if (!window.IsVisible)
                {
                    return;
                }

                _ = TryApplyWindowProtection(window);
            },
            PostShowFallbackDelay);
    }

    private static bool TryApplyWindowProtection(Window window)
    {
        try
        {
            var handle = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero)
            {
                return false;
            }

            ApplyNeutralBorderColor(handle);

            return SetWindowDisplayAffinity(handle, WdaExcludeFromCapture) ||
                   SetWindowDisplayAffinity(handle, WdaMonitor);
        }
        catch
        {
            // Capture exclusion is a defense-in-depth mitigation; never let a
            // graphics/capture-driver limitation prevent the app from running.
            return false;
        }
    }

    private static void ApplyNeutralBorderColor(IntPtr handle)
    {
        // Windows 11 draws a 1px system-accent border around active windows.
        // Suppress it so dragging/resizing cannot leave accent-colored border
        // residue. Ignored on Windows 10 and older builds.
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            return;
        }

        try
        {
            var none = DwmColorNone;
            _ = DwmSetWindowAttribute(handle, DwmwaBorderColor, ref none, sizeof(int));
        }
        catch
        {
            // Best-effort visual polish; never block window creation.
        }
    }
}
