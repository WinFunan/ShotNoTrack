// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.Content;
using Android.Provider;
using ShotNoTrack.Core;
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

/// <summary>
/// Exports decrypted slot content to a user-visible location. On Android 10+
/// this uses MediaStore (Pictures/ShotNoTrack, Movies/ShotNoTrack or
/// Download/ShotNoTrack) without requiring legacy storage permissions; older
/// versions fall back to the app's external files directory.
/// </summary>
public sealed class AndroidSlotExporter : ISlotExporter
{
    private readonly Context _context;

    public AndroidSlotExporter(Context context)
    {
        _context = context;
    }

    public bool IsSupported => true;

    public Task<string?> ExportAsync(byte[] data, SlotMediaType type, int slotIndex)
        => Task.Run(() => ExportCore(data, type, slotIndex));

    private string ExportCore(byte[] data, SlotMediaType type, int slotIndex)
    {
        var (extension, mimeType, kind) = type switch
        {
            SlotMediaType.Photo => (".jpg", "image/jpeg", ExportKind.Image),
            SlotMediaType.Video => (".mp4", "video/mp4", ExportKind.Video),
            SlotMediaType.Audio when IsRiffWave(data) => (".wav", "audio/wav", ExportKind.Download),
            SlotMediaType.Audio => (".m4a", "audio/mp4", ExportKind.Download),
            SlotMediaType.Text => (".txt", "text/plain", ExportKind.Download),
            _ => (".bin", "application/octet-stream", ExportKind.Download),
        };

        var fileName = $"ShotNoTrack_slot{slotIndex:00}_{DateTime.Now:yyyyMMdd_HHmmss_fff}{extension}";

        byte[]? sanitizedPhoto = null;
        try
        {
            // Defense in depth: even if a photo was stored before capture-time
            // sanitization existed (or came from another path), never export
            // EXIF/XMP/IPTC/COM metadata to shared storage.
            var payload = data;
            if (type == SlotMediaType.Photo)
            {
                sanitizedPhoto = JpegSanitizer.Sanitize(data);
                payload = sanitizedPhoto;
            }

            if (OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                return ExportViaMediaStore(payload, fileName, mimeType, kind);
            }

            var baseDir = _context.GetExternalFilesDir(kind switch
                {
                    ExportKind.Image => "Pictures",
                    ExportKind.Video => "Movies",
                    _ => "Download",
                })?.AbsolutePath
                ?? _context.FilesDir?.AbsolutePath
                ?? Path.GetTempPath();
            Directory.CreateDirectory(baseDir);
            var path = Path.Combine(baseDir, fileName);
            File.WriteAllBytes(path, payload);
            return path;
        }
        finally
        {
            if (sanitizedPhoto is not null)
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(sanitizedPhoto);
            }
        }
    }

    private string ExportViaMediaStore(
        byte[] data,
        string fileName,
        string mimeType,
        ExportKind kind)
    {
        var resolver = _context.ContentResolver
            ?? throw new InvalidOperationException("Content resolver is unavailable.");
        var relativeDirectory = kind switch
        {
            ExportKind.Image => "Pictures/ShotNoTrack",
            ExportKind.Video => "Movies/ShotNoTrack",
            _ => "Download/ShotNoTrack",
        };
        var values = new ContentValues();
        values.Put(MediaStore.IMediaColumns.DisplayName, fileName);
        values.Put(MediaStore.IMediaColumns.MimeType, mimeType);
        values.Put(MediaStore.IMediaColumns.RelativePath, relativeDirectory);
        values.Put(MediaStore.IMediaColumns.IsPending, 1);

        var collection = kind switch
        {
            ExportKind.Image => MediaStore.Images.Media.GetContentUri(MediaStore.VolumeExternalPrimary),
            ExportKind.Video => MediaStore.Video.Media.GetContentUri(MediaStore.VolumeExternalPrimary),
            _ => MediaStore.Downloads.GetContentUri(MediaStore.VolumeExternalPrimary),
        };
        var uri = resolver.Insert(collection, values)
            ?? throw new IOException("Could not create a MediaStore entry.");
        try
        {
            using (var output = resolver.OpenOutputStream(uri)
                ?? throw new IOException("Could not open the export stream."))
            {
                output.Write(data, 0, data.Length);
                output.Flush();
            }

            values.Clear();
            values.Put(MediaStore.IMediaColumns.IsPending, 0);
            resolver.Update(uri, values, null, null);
            return relativeDirectory + "/" + fileName;
        }
        catch
        {
            try
            {
                resolver.Delete(uri, null, null);
            }
            catch
            {
                // Best-effort cleanup of the half-written MediaStore entry.
            }

            throw;
        }
    }

    private static bool IsRiffWave(byte[] data)
        => data.Length >= 12 &&
           data[0] == (byte)'R' &&
           data[1] == (byte)'I' &&
           data[2] == (byte)'F' &&
           data[3] == (byte)'F' &&
           data[8] == (byte)'W' &&
           data[9] == (byte)'A' &&
           data[10] == (byte)'V' &&
           data[11] == (byte)'E';

    private enum ExportKind
    {
        Image,
        Video,
        Download,
    }
}
