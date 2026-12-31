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

        using var source = DecodeUpright(jpegBytes);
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

    /// <summary>
    /// Decodes a JPEG and applies its EXIF orientation to actual pixels, so
    /// preview and manual-blur coordinates always use an upright image. Android
    /// camera JPEGs may be stored landscape with a 90/270-degree EXIF tag.
    /// </summary>
    public static SKBitmap DecodeUpright(byte[] jpegBytes)
    {
        ArgumentNullException.ThrowIfNull(jpegBytes);
        using var stream = new SKMemoryStream(jpegBytes);
        using var codec = SKCodec.Create(stream)
            ?? throw new InvalidDataException("Could not read the JPEG image.");
        var raw = SKBitmap.Decode(codec)
            ?? throw new InvalidDataException("Could not decode the JPEG image.");
        try
        {
            return ApplyOrientation(raw, codec.EncodedOrigin);
        }
        catch
        {
            raw.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Returns a lossless PNG copy with EXIF orientation baked into the pixels
    /// for Avalonia preview display.
    /// </summary>
    public static byte[] CreateUprightPreviewPng(byte[] jpegBytes)
    {
        using var upright = DecodeUpright(jpegBytes);
        using var image = SKImage.FromBitmap(upright);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("Could not encode the preview image.");
        return data.ToArray();
    }

    private static SKBitmap ApplyOrientation(SKBitmap raw, SKEncodedOrigin origin)
    {
        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default)
        {
            return raw;
        }

        var width = raw.Width;
        var height = raw.Height;
        var swapDimensions = origin is
            SKEncodedOrigin.LeftTop or
            SKEncodedOrigin.RightTop or
            SKEncodedOrigin.RightBottom or
            SKEncodedOrigin.LeftBottom;
        var destWidth = swapDimensions ? height : width;
        var destHeight = swapDimensions ? width : height;

        var matrix = origin switch
        {
            SKEncodedOrigin.TopRight => Matrix(-1, 0, width, 0, 1, 0),
            SKEncodedOrigin.BottomRight => Matrix(-1, 0, width, 0, -1, height),
            SKEncodedOrigin.BottomLeft => Matrix(1, 0, 0, 0, -1, height),
            SKEncodedOrigin.LeftTop => Matrix(0, 1, 0, 1, 0, 0),
            SKEncodedOrigin.RightTop => Matrix(0, -1, height, 1, 0, 0),
            SKEncodedOrigin.RightBottom => Matrix(0, -1, height, -1, 0, width),
            SKEncodedOrigin.LeftBottom => Matrix(0, 1, 0, -1, 0, width),
            _ => SKMatrix.CreateIdentity(),
        };

        var oriented = new SKBitmap(new SKImageInfo(
            destWidth,
            destHeight,
            raw.ColorType,
            raw.AlphaType));
        using (var canvas = new SKCanvas(oriented))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.SetMatrix(matrix);
            using var paint = new SKPaint { IsAntialias = false };
            canvas.DrawBitmap(raw, 0, 0, paint);
            canvas.Flush();
        }

        raw.Dispose();
        return oriented;
    }

    private static SKMatrix Matrix(
        float scaleX,
        float skewX,
        float transX,
        float skewY,
        float scaleY,
        float transY) => new()
    {
        ScaleX = scaleX,
        SkewX = skewX,
        TransX = transX,
        SkewY = skewY,
        ScaleY = scaleY,
        TransY = transY,
        Persp0 = 0,
        Persp1 = 0,
        Persp2 = 1,
    };
}
