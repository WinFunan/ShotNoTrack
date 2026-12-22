// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Avalonia.Controls;

namespace ShotNoTrack.Desktop;

/// <summary>
/// Keeps desktop windows within the owner screen's working area in DIPs. The
/// fixed 900-DIP designs otherwise overflow 768p/900p displays or 1080p panels
/// at 125%–150% scaling, pushing the title bar off-screen and making the
/// window awkward or impossible to move/interact with.
/// </summary>
internal static class DesktopWindowLayout
{
    private const double HorizontalMargin = 24;
    private const double VerticalMargin = 24;
    private const double FrameAllowance = 40;
    private const double MinimumUsableWidth = 320;
    private const double MinimumUsableHeight = 360;

    public static void FitToWorkingArea(Window window, Window? owner = null)
    {
        try
        {
            var screens = owner?.Screens ?? window.Screens;
            var screen = (owner is not null ? screens.ScreenFromWindow(owner) : null) ?? screens.Primary;
            if (screen is null)
            {
                return;
            }

            var scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
            var availableWidth = Math.Max(
                MinimumUsableWidth,
                screen.WorkingArea.Width / scaling - HorizontalMargin * 2);
            var availableHeight = Math.Max(
                MinimumUsableHeight,
                screen.WorkingArea.Height / scaling - VerticalMargin * 2 - FrameAllowance);

            if (window.Width > availableWidth)
            {
                window.Width = availableWidth;
            }

            if (window.Height > availableHeight)
            {
                window.Height = availableHeight;
            }

            if (window.MinWidth > window.Width)
            {
                window.MinWidth = window.Width;
            }

            if (window.MinHeight > window.Height)
            {
                window.MinHeight = window.Height;
            }
        }
        catch
        {
            // Window sizing is usability polish; fall back to XAML defaults if
            // screen metrics are unavailable.
        }
    }
}
