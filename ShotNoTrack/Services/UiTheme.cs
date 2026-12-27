// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Avalonia.Media;
using AvaloniaPath = Avalonia.Controls.Shapes.Path;

namespace ShotNoTrack.Services;

/// <summary>
/// Shared visual tokens for the neutral dark product UI. XAML consumes the
/// matching resources declared in App.axaml; code-built desktop surfaces use
/// these brushes so camera and shell chrome stay consistent.
/// </summary>
public static class UiTheme
{
    public static readonly IBrush CanvasBrush = new SolidColorBrush(Color.Parse("#0F0F10"));
    public static readonly IBrush SurfaceBrush = new SolidColorBrush(Color.Parse("#171719"));
    public static readonly IBrush SurfaceRaisedBrush = new SolidColorBrush(Color.Parse("#222225"));
    public static readonly IBrush SurfaceHoverBrush = new SolidColorBrush(Color.Parse("#2B2B30"));
    public static readonly IBrush DividerBrush = new SolidColorBrush(Color.Parse("#14FFFFFF"));
    public static readonly IBrush BorderSubtleBrush = new SolidColorBrush(Color.Parse("#1FFFFFFF"));
    public static readonly IBrush TextPrimaryBrush = new SolidColorBrush(Color.Parse("#FAFAFA"));
    public static readonly IBrush TextSecondaryBrush = new SolidColorBrush(Color.Parse("#A1A1AA"));
    public static readonly IBrush TextTertiaryBrush = new SolidColorBrush(Color.Parse("#71717A"));
    public static readonly IBrush AccentBrush = new SolidColorBrush(Color.Parse("#2D6CDF"));
    public static readonly IBrush AccentSurfaceBrush = new SolidColorBrush(Color.Parse("#1B2A42"));
    public static readonly IBrush AccentTextBrush = new SolidColorBrush(Color.Parse("#A8C7FF"));
    public static readonly IBrush DangerBrush = new SolidColorBrush(Color.Parse("#E06C65"));
    public static readonly IBrush DangerSurfaceBrush = new SolidColorBrush(Color.Parse("#331D1D"));
    public static readonly IBrush WarningBrush = new SolidColorBrush(Color.Parse("#E0B15A"));
    public static readonly IBrush WhiteBrush = new SolidColorBrush(Color.Parse("#FAFAFA"));
    public static readonly IBrush CameraBackdropBrush = new SolidColorBrush(Color.Parse("#050506"));

    public const string IconVaultPath =
        "M7,10V7a5,5 0 0,1 10,0v3 M6,10h12a1,1 0 0,1 1,1v8a1,1 0 0,1 -1,1H6a1,1 0 0,1 -1,-1v-8a1,1 0 0,1 1,-1z M12,14v2";
    public const string IconCameraPath =
        "M4,8h3l1.5,-2h7L17,8h3a1,1 0 0,1 1,1v9a1,1 0 0,1 -1,1H4a1,1 0 0,1 -1,-1V9a1,1 0 0,1 1,-1z M12,16a3,3 0 1,0 0,-6a3,3 0 0,0 0,6z";
    public const string IconFocusPath =
        "M4,4h6v2H6v4H4V4z M20,4v6h-2V6h-4V4h6z M4,20v-6h2v4h4v2H4z M20,20h-6v-2h4v-4h2v6z M12,8a4,4 0 1,0 0,8a4,4 0 0,0 0,-8z";
    public const string IconClosePath = "M6,6l12,12 M18,6L6,18";
    public const string IconChevronLeftPath = "M15,6l-6,6l6,6";

    public static AvaloniaPath CreateLineIcon(string data, IBrush stroke, double size = 20, double thickness = 1.7)
    {
        return new AvaloniaPath
        {
            Data = Geometry.Parse(data),
            Stroke = stroke,
            StrokeThickness = thickness,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Fill = Brushes.Transparent,
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };
    }
}
