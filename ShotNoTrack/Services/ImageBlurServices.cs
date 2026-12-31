// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Security.Cryptography;
using ShotNoTrack.Core;
using SkiaSharp;

namespace ShotNoTrack.Services;

/// <summary>
/// Normalized blur rectangle relative to the decoded image (0..1 on both axes).
/// </summary>
public readonly record struct ImageBlurRegion(double X, double Y, double Width, double Height)
{
    public bool IsUsable =>
        double.IsFinite(X) &&
        double.IsFinite(Y) &&
        double.IsFinite(Width) &&
        double.IsFinite(Height) &&
        Width > 0.001 &&
        Height > 0.001;
}

/// <summary>
/// In-memory manual face/region blur for JPEG photos. The original JPEG bytes
/// are never modified; a sanitized blurred JPEG is returned for export or for
/// encrypting as a new copy. Only user-selected rectangles are blurred; no
/// automatic face detection or network SDK is involved.
/// </summary>
public static class ManualImageBlur
{
    public static byte[] ApplyBlur(byte[] jpegBytes, IReadOnlyList<ImageBlurRegion> regions)
    {
        ArgumentNullException.ThrowIfNull(jpegBytes);
        ArgumentNullException.ThrowIfNull(regions);
        if (jpegBytes.Length == 0)
        {
            throw new ArgumentException("JPEG data is empty.", nameof(jpegBytes));
        }

        using var source = SKBitmap.Decode(jpegBytes)
            ?? throw new InvalidDataException("Could not decode the JPEG image.");
        if (source.Width <= 0 || source.Height <= 0)
        {
            throw new InvalidDataException("The decoded image has no pixels.");
        }

        using var target = source.Copy()
            ?? throw new InvalidOperationException("Could not allocate the blurred image.");
        using var canvas = new SKCanvas(target);
        var applied = 0;
        foreach (var region in regions)
        {
            if (!region.IsUsable)
            {
                continue;
            }

            var left = Math.Clamp(region.X, 0d, 1d);
            var top = Math.Clamp(region.Y, 0d, 1d);
            var right = Math.Clamp(region.X + region.Width, 0d, 1d);
            var bottom = Math.Clamp(region.Y + region.Height, 0d, 1d);
            var rect = new SKRect(
                (float)(left * source.Width),
                (float)(top * source.Height),
                (float)(right * source.Width),
                (float)(bottom * source.Height));
            if (rect.Width < 2f || rect.Height < 2f)
            {
                continue;
            }

            var sigma = Math.Clamp(Math.Min(rect.Width, rect.Height) / 9f, 4f, 48f);
            canvas.Save();
            canvas.ClipRect(rect);
            using var filter = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp);
            using var paint = new SKPaint
            {
                ImageFilter = filter,
                IsAntialias = true,
            };
            canvas.DrawBitmap(source, 0, 0, paint);
            canvas.Restore();
            applied++;
        }

        if (applied == 0)
        {
            throw new ArgumentException("No usable blur region was provided.", nameof(regions));
        }

        canvas.Flush();
        using var image = SKImage.FromBitmap(target);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 92)
            ?? throw new InvalidOperationException("Could not encode the blurred JPEG.");
        var encoded = data.ToArray();
        try
        {
            return JpegSanitizer.Sanitize(encoded);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encoded);
        }
    }
}
