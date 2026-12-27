// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.Content;
using Android.Graphics;
using Android.Views;

namespace ShotNoTrack.Android;

/// <summary>
/// Minimal focus reticle: four rounded corner brackets and a center dot.
/// </summary>
public sealed class CameraFocusReticleView : View
{
    private readonly Paint _paint = new(PaintFlags.AntiAlias);

    public CameraFocusReticleView(Context context) : base(context)
    {
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.Color = Color.White;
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

        var padding = width * 0.12f;
        var arm = width * 0.22f;
        var radius = width * 0.10f;
        var left = padding;
        var top = padding;
        var right = width - padding;
        var bottom = height - padding;
        _paint.StrokeWidth = Math.Max(2f, width * 0.045f);

        var path = new global::Android.Graphics.Path();
        // Top-left
        path.MoveTo(left, top + arm);
        path.LineTo(left, top + radius);
        path.QuadTo(left, top, left + radius, top);
        path.LineTo(left + arm, top);
        // Top-right
        path.MoveTo(right - arm, top);
        path.LineTo(right - radius, top);
        path.QuadTo(right, top, right, top + radius);
        path.LineTo(right, top + arm);
        // Bottom-right
        path.MoveTo(right, bottom - arm);
        path.LineTo(right, bottom - radius);
        path.QuadTo(right, bottom, right - radius, bottom);
        path.LineTo(right - arm, bottom);
        // Bottom-left
        path.MoveTo(left + arm, bottom);
        path.LineTo(left + radius, bottom);
        path.QuadTo(left, bottom, left, bottom - radius);
        path.LineTo(left, bottom - arm);
        canvas.DrawPath(path, _paint);

        _paint.SetStyle(Paint.Style.Fill);
        canvas.DrawCircle(width / 2f, height / 2f, Math.Max(2f, width * 0.045f), _paint);
    }
}
