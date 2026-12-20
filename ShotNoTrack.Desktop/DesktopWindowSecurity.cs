// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace ShotNoTrack.Desktop;

/// <summary>
/// Applies a Windows capture-exclusion affinity to sensitive windows, roughly
/// analogous to Android's FLAG_SECURE. Windows 10 2004+ supports
/// WDA_EXCLUDEFROMCAPTURE (window omitted from capture APIs); older builds fall
/// back to WDA_MONITOR. Best-effort only: some capture drivers, virtual machines
/// or remote-desktop stacks may ignore or not support the affinity.
/// </summary>
internal static class DesktopWindowSecurity
{
    private const uint WdaMonitor = 0x00000001;
    private const uint WdaExcludeFromCapture = 0x00000011;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    public static void ProtectFromCapture(Window window)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        window.Opened += OnWindowOpened;
    }

    private static void OnWindowOpened(object? sender, EventArgs e)
    {
        if (sender is not Window window)
        {
            return;
        }

        window.Opened -= OnWindowOpened;
        try
        {
            var handle = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            if (!SetWindowDisplayAffinity(handle, WdaExcludeFromCapture))
            {
                _ = SetWindowDisplayAffinity(handle, WdaMonitor);
            }
        }
        catch
        {
            // Capture exclusion is a defense-in-depth mitigation; never let a
            // graphics/capture-driver limitation prevent the app from running.
        }
    }
}
