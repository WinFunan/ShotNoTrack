// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;

namespace ShotNoTrack.Android;

/// <summary>
/// Camera shutter control matching the shared product design: a white outer
/// ring around a white inner circle in photo mode or red in video mode. Touch
/// down darkens and slightly shrinks the inner circle, then eases back.
/// </summary>
public sealed class CameraCaptureButtonView : View
{
    private static readonly Color RingColor = Color.ParseColor("#FAFAFA");
    private static readonly Color PhotoColor = Color.ParseColor("#FAFAFA");
    private static readonly Color PhotoPressedColor = Color.ParseColor("#9E9EA4");
    private static readonly Color VideoColor = Color.ParseColor("#E5484D");
    private static readonly Color VideoPressedColor = Color.ParseColor("#7A2329");

    private readonly Paint _ringPaint = new(PaintFlags.AntiAlias);
    private readonly Paint _innerPaint = new(PaintFlags.AntiAlias);
    private readonly Handler _handler = new(Looper.MainLooper!);
    private bool _videoMode;
    private bool _recording;
    private float _press;
    private float _pressTarget;
    private bool _animating;
    private bool _pressed;
    private long _lastFrameMs;

    public CameraCaptureButtonView(Context context) : base(context)
    {
        Clickable = true;
        Focusable = true;
        _ringPaint.SetStyle(Paint.Style.Stroke);
        _ringPaint.Color = RingColor;
        _innerPaint.SetStyle(Paint.Style.Fill);
        _innerPaint.Color = PhotoColor;
    }

    public bool VideoMode
    {
        get => _videoMode;
        set
        {
            if (_videoMode == value)
            {
                return;
            }

            _videoMode = value;
            Invalidate();
        }
    }

    public bool Recording
    {
        get => _recording;
        set
        {
            if (_recording == value)
            {
                return;
            }

            _recording = value;
            Invalidate();
        }
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null || !Enabled)
        {
            return false;
        }

        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                _pressed = true;
                AnimatePress(1f);
                return true;
            case MotionEventActions.Up:
                if (!_pressed)
                {
                    return true;
                }

                _pressed = false;
                AnimatePress(0f);
                var x = e.GetX();
                var y = e.GetY();
                if (x >= 0 && y >= 0 && x <= Width && y <= Height)
                {
                    base.PerformClick();
                }

                return true;
            case MotionEventActions.Cancel:
                _pressed = false;
                AnimatePress(0f);
                return true;
            default:
                return true;
        }
    }

    private void AnimatePress(float target)
    {
        _pressTarget = target;
        if (_animating)
        {
            return;
        }

        _animating = true;
        _lastFrameMs = SystemClock.UptimeMillis();
        _handler.Post(AnimateFrame);
    }

    private void AnimateFrame()
    {
        if (!_animating)
        {
            return;
        }

        var now = SystemClock.UptimeMillis();
        var elapsed = Math.Clamp(now - _lastFrameMs, 0, 50) / 1000f;
        _lastFrameMs = now;
        var duration = _pressTarget > _press ? 0.09f : 0.16f;
        var delta = elapsed / duration;
        if (_press < _pressTarget)
        {
            _press = Math.Min(_pressTarget, _press + delta);
        }
        else if (_press > _pressTarget)
        {
            _press = Math.Max(_pressTarget, _press - delta);
        }

        Invalidate();
        if (Math.Abs(_press - _pressTarget) < 0.001f)
        {
            _press = _pressTarget;
            _animating = false;
            return;
        }

        _handler.PostDelayed(AnimateFrame, 16);
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        var width = Width;
        var height = Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var cx = width / 2f;
        var cy = height / 2f;
        var outerRadius = Math.Min(width, height) / 2f - Dp(5);
        if (outerRadius <= 4)
        {
            return;
        }

        _ringPaint.StrokeWidth = Math.Max(Dp(2.5f), outerRadius * 0.075f);
        canvas.DrawCircle(cx, cy, outerRadius, _ringPaint);

        var innerRadius = outerRadius * 0.70f * (1f - 0.09f * _press);
        var baseColor = _videoMode ? VideoColor : PhotoColor;
        var pressedColor = _videoMode ? VideoPressedColor : PhotoPressedColor;
        _innerPaint.Color = Blend(baseColor, pressedColor, _press);
        canvas.DrawCircle(cx, cy, innerRadius, _innerPaint);

        if (_recording && _videoMode)
        {
            var half = innerRadius * 0.58f;
            _innerPaint.Color = Color.ParseColor("#D9FFFFFF");
            var square = new RectF(cx - half, cy - half, cx + half, cy + half);
            canvas.DrawRoundRect(square, half * 0.32f, half * 0.32f, _innerPaint);
        }
    }

    protected override void OnDetachedFromWindow()
    {
        _animating = false;
        _handler.RemoveCallbacksAndMessages(null);
        base.OnDetachedFromWindow();
    }

    private float Dp(float value)
        => value * (Resources?.DisplayMetrics?.Density ?? 1f);

    private static Color Blend(Color from, Color to, float amount)
    {
        var t = Math.Clamp(amount, 0f, 1f);
        return Color.Argb(
            (byte)Math.Round(from.A + (to.A - from.A) * t),
            (byte)Math.Round(from.R + (to.R - from.R) * t),
            (byte)Math.Round(from.G + (to.G - from.G) * t),
            (byte)Math.Round(from.B + (to.B - from.B) * t));
    }
}
