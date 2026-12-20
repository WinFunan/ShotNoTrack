// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace ShotNoTrack.Desktop;

/// <summary>
/// Converts the BGR24 bottom-up frames emitted by the vendored MIT UsbCamera
/// sample grabber into preview/JPEG data without touching System.Drawing.
/// </summary>
internal static class CameraFrameCodec
{
    public static bool HasExpectedLength(byte[]? frame, int width, int height)
        => frame is not null &&
           width > 0 &&
           height > 0 &&
           frame.Length == width * height * 3;

    public static void CopyToBgraTopDown(byte[] bgrBottomUp, int width, int height, byte[] destination)
    {
        var sourceStride = width * 3;
        var destinationStride = width * 4;
        if (destination.Length < destinationStride * height)
        {
            throw new ArgumentException("Destination buffer is too small.", nameof(destination));
        }

        for (var y = 0; y < height; y++)
        {
            var src = (height - 1 - y) * sourceStride;
            var dst = y * destinationStride;
            for (var x = 0; x < width; x++)
            {
                var s = src + x * 3;
                var d = dst + x * 4;
                destination[d + 0] = bgrBottomUp[s + 0];
                destination[d + 1] = bgrBottomUp[s + 1];
                destination[d + 2] = bgrBottomUp[s + 2];
                destination[d + 3] = 0xFF;
            }
        }
    }

    public static void CopyToWriteableBitmap(
        byte[] bgrBottomUp,
        int width,
        int height,
        byte[] bgraScratch,
        WriteableBitmap bitmap)
    {
        CopyToBgraTopDown(bgrBottomUp, width, height, bgraScratch);
        using var framebuffer = bitmap.Lock();
        var rowBytes = width * 4;
        if (framebuffer.RowBytes == rowBytes)
        {
            Marshal.Copy(bgraScratch, 0, framebuffer.Address, bgraScratch.Length);
            return;
        }

        for (var y = 0; y < height; y++)
        {
            Marshal.Copy(
                bgraScratch,
                y * rowBytes,
                IntPtr.Add(framebuffer.Address, y * framebuffer.RowBytes),
                rowBytes);
        }
    }

    public static byte[]? EncodeJpeg(byte[] bgrBottomUp, int width, int height, int quality)
    {
        if (!HasExpectedLength(bgrBottomUp, width, height))
        {
            return null;
        }

        var bgra = new byte[width * height * 4];
        try
        {
            CopyToBgraTopDown(bgrBottomUp, width, height, bgra);
            using var bitmap = new SKBitmap(new SKImageInfo(
                width,
                height,
                SKColorType.Bgra8888,
                SKAlphaType.Opaque));
            Marshal.Copy(bgra, 0, bitmap.GetPixels(), bgra.Length);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, quality);
            return data?.ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bgra);
        }
    }
}

/// <summary>
/// AviWriter.Close disposes the stream it wrote to; this subclass keeps the
/// backing MemoryStream alive so the caller can copy the finished AVI and then
/// zero/dispose it explicitly.
/// </summary>
internal sealed class NonClosingMemoryStream : MemoryStream
{
    protected override void Dispose(bool disposing)
    {
        // Deliberately keep open; AviWriter.Close and RiffFile.Close call
        // Close/Dispose on this stream before we read the completed bytes.
    }

    public void CloseUnderlying()
    {
        base.Dispose(true);
        GC.SuppressFinalize(this);
    }
}
