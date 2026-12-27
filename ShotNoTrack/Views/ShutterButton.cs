// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using ShotNoTrack.Services;

namespace ShotNoTrack.Views;

/// <summary>
/// Camera shutter control: a white outer ring with an inner white circle in
/// photo mode or a red circle in video mode. Pressing darkens the inner circle
/// and slightly shrinks it, then eases back on release.
/// </summary>
public sealed class ShutterButton : Control
{
    private static readonly IBrush RingBrush = UiTheme.WhiteBrush;
    private static readonly Color PhotoColor = Color.Parse("#FAFAFA");
    private static readonly Color PhotoPressedColor = Color.Parse("#9E9EA4");
    private static readonly Color VideoColor = Color.Parse("#E5484D");
    private static readonly Color VideoPressedColor = Color.Parse("#7A2329");

    private readonly DispatcherTimer _animationTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private double _press;
    private double _pressTarget;
    private DateTimeOffset _lastTick;
    private bool _pressed;
    private bool _pointerCaptured;
    private bool _isVideoMode;
    private bool _isRecording;

    public event EventHandler? Clicked;

    public bool IsVideoMode
    {
        get => _isVideoMode;
        set
        {
            if (_isVideoMode == value)
            {
                return;
            }

            _isVideoMode = value;
            InvalidateVisual();
        }
    }

    public bool IsRecording
    {
        get => _isRecording;
        set
        {
            if (_isRecording == value)
            {
                return;
            }

            _isRecording = value;
            InvalidateVisual();
        }
    }

    public ShutterButton()
    {
        Focusable = true;
        ClipToBounds = true;
        _animationTimer.Tick += OnAnimationTick;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsEnabled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _pressed = true;
        _pointerCaptured = true;
        e.Pointer.Capture(this);
        AnimateTo(1);
        e.Handled = true;
        Focus();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_pressed)
        {
            return;
        }

        _pressed = false;
        var inside = new Rect(Bounds.Size).Contains(e.GetPosition(this));
        if (_pointerCaptured)
        {
            _pointerCaptured = false;
            e.Pointer.Capture(null);
        }

        AnimateTo(0);
        e.Handled = true;
        if (inside && IsEnabled)
        {
            Clicked?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (!_pressed)
        {
            return;
        }

        _pressed = false;
        _pointerCaptured = false;
        AnimateTo(0);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is not (Key.Enter or Key.Space) || !IsEnabled)
        {
            return;
        }

        e.Handled = true;
        PressFromKeyboard();
    }

    private async void PressFromKeyboard()
    {
        AnimateTo(1);
        await Task.Delay(110);
        AnimateTo(0);
        if (IsEnabled)
        {
            Clicked?.Invoke(this, EventArgs.Empty);
        }
    }

    private void AnimateTo(double target)
    {
        _pressTarget = target;
        _lastTick = DateTimeOffset.UtcNow;
        if (!_animationTimer.IsEnabled)
        {
            _animationTimer.Start();
        }
    }

    private void OnAnimationTick(object? sender, EventArgs e)
    {
        var now = DateTimeOffset.UtcNow;
        var elapsed = Math.Clamp((now - _lastTick).TotalSeconds, 0, 0.05);
        _lastTick = now;
        var duration = _pressTarget > _press ? 0.09 : 0.16;
        var delta = elapsed / duration;
        if (_press < _pressTarget)
        {
            _press = Math.Min(_pressTarget, _press + delta);
        }
        else if (_press > _pressTarget)
        {
            _press = Math.Max(_pressTarget, _press - delta);
        }

        InvalidateVisual();
        if (Math.Abs(_press - _pressTarget) < 0.001)
        {
            _press = _pressTarget;
            _animationTimer.Stop();
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var outerRadius = Math.Min(Bounds.Width, Bounds.Height) / 2 - 5;
        if (outerRadius <= 4)
        {
            return;
        }

        var enabledOpacity = IsEnabled ? 1.0 : 0.4;
        var ringPen = new Pen(RingBrush, Math.Max(2.5, outerRadius * 0.075), lineCap: PenLineCap.Round)
        {
            Brush = RingBrush,
        };
        using (context.PushOpacity(enabledOpacity))
        {
            context.DrawEllipse(null, ringPen, center, outerRadius, outerRadius);

            var innerRadius = outerRadius * 0.70 * (1 - 0.09 * _press);
            var baseColor = IsVideoMode ? VideoColor : PhotoColor;
            var pressedColor = IsVideoMode ? VideoPressedColor : PhotoPressedColor;
            var innerBrush = new SolidColorBrush(Blend(baseColor, pressedColor, _press));
            context.DrawEllipse(innerBrush, null, center, innerRadius, innerRadius);

            if (IsRecording && IsVideoMode)
            {
                var square = innerRadius * 0.62;
                var rect = new Rect(center.X - square, center.Y - square, square * 2, square * 2);
                var squareBrush = new SolidColorBrush(Blend(Colors.White, Colors.White, 0.85));
                context.DrawRectangle(squareBrush, null, rect, square * 0.30, square * 0.30);
            }
        }
    }

    private static Color Blend(Color from, Color to, double amount)
    {
        var t = Math.Clamp(amount, 0, 1);
        return Color.FromArgb(
            (byte)Math.Round(from.A + (to.A - from.A) * t),
            (byte)Math.Round(from.R + (to.R - from.R) * t),
            (byte)Math.Round(from.G + (to.G - from.G) * t),
            (byte)Math.Round(from.B + (to.B - from.B) * t));
    }
}
