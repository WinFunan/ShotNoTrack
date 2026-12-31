// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ShotNoTrack.Services;

namespace ShotNoTrack.Views;

/// <summary>
/// Manual privacy blur selector: displays a fitted photo and lets the user
/// drag one or more rectangles over faces or other sensitive regions. Regions
/// are stored in normalized image coordinates (0..1) so the same selection can
/// be applied at full decoded resolution.
/// </summary>
public sealed class ManualBlurEditorControl : Control
{
    private const double MinNormalizedSize = 0.01;

    private static readonly IBrush BackdropBrush = new SolidColorBrush(Color.Parse("#101114"));
    private static readonly IBrush RegionFillBrush = new SolidColorBrush(Color.FromArgb(68, 45, 108, 223));
    private static readonly Pen RegionPen = new(new SolidColorBrush(Color.Parse("#9FC2FF")), 2);
    private static readonly Pen DragPen = new(new SolidColorBrush(Color.Parse("#FFFFFF")), 2);

    private readonly List<ImageBlurRegion> _regions = new();
    private bool _dragging;
    private Point _dragStart;
    private Point _dragCurrent;

    public static readonly StyledProperty<Bitmap?> SourceProperty =
        AvaloniaProperty.Register<ManualBlurEditorControl, Bitmap?>(nameof(Source));

    public static readonly StyledProperty<int> SessionProperty =
        AvaloniaProperty.Register<ManualBlurEditorControl, int>(nameof(Session));

    public Bitmap? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public int Session
    {
        get => GetValue(SessionProperty);
        set => SetValue(SessionProperty, value);
    }

    public ManualBlurEditorControl()
    {
        ClipToBounds = true;
    }

    public ImageBlurRegion[] SnapshotRegions() => _regions.ToArray();

    public void ClearRegions()
    {
        _regions.Clear();
        CancelDrag();
        InvalidateVisual();
    }

    public void UndoLastRegion()
    {
        if (_regions.Count > 0)
        {
            _regions.RemoveAt(_regions.Count - 1);
            InvalidateVisual();
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty || change.Property == SessionProperty)
        {
            ClearRegions();
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Source is null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        if (e.Pointer.Type == PointerType.Mouse &&
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (!TryGetNormalizedPoint(e.GetPosition(this), out var point))
        {
            return;
        }

        _dragging = true;
        _dragStart = point;
        _dragCurrent = point;
        e.Pointer.Capture(this);
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging)
        {
            return;
        }

        if (TryGetNormalizedPoint(e.GetPosition(this), out var point))
        {
            _dragCurrent = point;
            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging)
        {
            return;
        }

        if (TryGetNormalizedPoint(e.GetPosition(this), out var point))
        {
            _dragCurrent = point;
        }

        var region = BuildRegion();
        _dragging = false;
        e.Pointer.Capture(null);
        if (region is { } usable)
        {
            _regions.Add(usable);
        }

        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_dragging)
        {
            CancelDrag();
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(BackdropBrush, bounds);
        var source = Source;
        if (source is null || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        var pixelWidth = (double)source.PixelSize.Width;
        var pixelHeight = (double)source.PixelSize.Height;
        if (pixelWidth <= 0 || pixelHeight <= 0)
        {
            return;
        }

        var rect = GetImageRect(bounds, pixelWidth, pixelHeight);
        context.DrawImage(source, new Rect(0, 0, pixelWidth, pixelHeight), rect);
        foreach (var region in _regions)
        {
            var regionRect = ToPixelRect(rect, region.X, region.Y, region.X + region.Width, region.Y + region.Height);
            context.DrawRectangle(RegionFillBrush, RegionPen, regionRect);
        }

        if (_dragging)
        {
            var minX = Math.Min(_dragStart.X, _dragCurrent.X);
            var minY = Math.Min(_dragStart.Y, _dragCurrent.Y);
            var maxX = Math.Max(_dragStart.X, _dragCurrent.X);
            var maxY = Math.Max(_dragStart.Y, _dragCurrent.Y);
            var dragRect = ToPixelRect(rect, minX, minY, maxX, maxY);
            context.DrawRectangle(RegionFillBrush, DragPen, dragRect);
        }
    }

    private bool TryGetNormalizedPoint(Point position, out Point normalized)
    {
        normalized = default;
        var source = Source;
        if (source is null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return false;
        }

        var bounds = new Rect(Bounds.Size);
        var rect = GetImageRect(bounds, source.PixelSize.Width, source.PixelSize.Height);
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return false;
        }

        var x = Math.Clamp((position.X - rect.X) / rect.Width, 0d, 1d);
        var y = Math.Clamp((position.Y - rect.Y) / rect.Height, 0d, 1d);
        normalized = new Point(x, y);
        return true;
    }

    private ImageBlurRegion? BuildRegion()
    {
        var x = Math.Min(_dragStart.X, _dragCurrent.X);
        var y = Math.Min(_dragStart.Y, _dragCurrent.Y);
        var width = Math.Abs(_dragCurrent.X - _dragStart.X);
        var height = Math.Abs(_dragCurrent.Y - _dragStart.Y);
        if (width < MinNormalizedSize || height < MinNormalizedSize)
        {
            return null;
        }

        return new ImageBlurRegion(x, y, width, height);
    }

    private void CancelDrag()
    {
        _dragging = false;
        _dragStart = default;
        _dragCurrent = default;
    }

    private static Rect GetImageRect(Rect bounds, double pixelWidth, double pixelHeight)
    {
        if (pixelWidth <= 0 || pixelHeight <= 0)
        {
            return default;
        }

        var scale = Math.Min(bounds.Width / pixelWidth, bounds.Height / pixelHeight);
        var width = pixelWidth * scale;
        var height = pixelHeight * scale;
        return new Rect(
            bounds.X + (bounds.Width - width) / 2,
            bounds.Y + (bounds.Height - height) / 2,
            width,
            height);
    }

    private static Rect ToPixelRect(Rect imageRect, double x1, double y1, double x2, double y2)
    {
        var left = imageRect.X + x1 * imageRect.Width;
        var top = imageRect.Y + y1 * imageRect.Height;
        var right = imageRect.X + x2 * imageRect.Width;
        var bottom = imageRect.Y + y2 * imageRect.Height;
        return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }
}
