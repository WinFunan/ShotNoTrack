// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Security.Cryptography;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using ShotNoTrack.Core;
using ShotNoTrack.Services;

namespace ShotNoTrack.Desktop;

/// <summary>
/// Exports decrypted slot bytes through the system Save dialog. JPEG photos are
/// sanitized again immediately before writing, matching the Android exporter's
/// defense-in-depth behaviour.
/// </summary>
public sealed class DesktopSlotExporter : ISlotExporter
{
    private readonly Func<Window?> _windowProvider;

    public DesktopSlotExporter(Func<Window?> windowProvider)
    {
        _windowProvider = windowProvider;
    }

    public bool IsSupported => true;

    public async Task<string?> ExportAsync(byte[] data, SlotMediaType type, int slotIndex)
    {
        var window = _windowProvider()
            ?? throw new InvalidOperationException("No active window for the export dialog.");

        var isAviVideo = type == SlotMediaType.Video && IsRiffAvi(data);
        var (extension, defaultExtension, fileType) = type switch
        {
            SlotMediaType.Photo => (
                ".jpg",
                "jpg",
                new FilePickerFileType("JPEG image")
                {
                    Patterns = new[] { "*.jpg", "*.jpeg" },
                    MimeTypes = new[] { "image/jpeg" },
                }),
            SlotMediaType.Video when isAviVideo => (
                ".avi",
                "avi",
                new FilePickerFileType("AVI video")
                {
                    Patterns = new[] { "*.avi" },
                    MimeTypes = new[] { "video/x-msvideo" },
                }),
            SlotMediaType.Video => (
                ".mp4",
                "mp4",
                new FilePickerFileType("MP4 video")
                {
                    Patterns = new[] { "*.mp4" },
                    MimeTypes = new[] { "video/mp4" },
                }),
            SlotMediaType.Audio when IsRiffWave(data) => (
                ".wav",
                "wav",
                new FilePickerFileType("WAV audio")
                {
                    Patterns = new[] { "*.wav" },
                    MimeTypes = new[] { "audio/wav" },
                }),
            SlotMediaType.Audio => (
                ".m4a",
                "m4a",
                new FilePickerFileType("M4A audio")
                {
                    Patterns = new[] { "*.m4a" },
                    MimeTypes = new[] { "audio/mp4" },
                }),
            SlotMediaType.Text => (
                ".txt",
                "txt",
                new FilePickerFileType("Text file")
                {
                    Patterns = new[] { "*.txt" },
                    MimeTypes = new[] { "text/plain" },
                }),
            _ => (
                ".bin",
                "bin",
                new FilePickerFileType("Binary file")
                {
                    Patterns = new[] { "*.bin" },
                    MimeTypes = new[] { "application/octet-stream" },
                }),
        };

        var suggestedName = $"ShotNoTrack_slot{slotIndex:00}_{DateTime.Now:yyyyMMdd_HHmmss_fff}{extension}";
        var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Localization.Current.ExportSlotButton,
            SuggestedFileName = suggestedName,
            DefaultExtension = defaultExtension,
            FileTypeChoices = new[] { fileType },
            ShowOverwritePrompt = true,
        });

        if (file is null)
        {
            return null;
        }

        // Record whether the chosen target already existed so a failed write
        // never deletes a pre-existing user file that was overwritten. If the
        // provider has no local path, conservatively keep the target.
        var localPath = file.TryGetLocalPath();
        var targetExistedBefore = !string.IsNullOrEmpty(localPath) && File.Exists(localPath);
        byte[]? sanitizedPhoto = null;
        try
        {
            var payload = data;
            if (type == SlotMediaType.Photo)
            {
                sanitizedPhoto = JpegSanitizer.Sanitize(data);
                payload = sanitizedPhoto;
            }

            try
            {
                await using var output = await file.OpenWriteAsync();
                await output.WriteAsync(payload);
                await output.FlushAsync();
            }
            catch
            {
                if (!targetExistedBefore)
                {
                    try
                    {
                        await file.DeleteAsync();
                    }
                    catch
                    {
                        // Best-effort removal of a failed/incomplete new export.
                    }
                }

                throw;
            }

            return localPath ?? file.Path.ToString();
        }
        finally
        {
            if (sanitizedPhoto is not null)
            {
                CryptographicOperations.ZeroMemory(sanitizedPhoto);
            }
        }
    }

    private static bool IsRiffAvi(byte[] data)
        => data.Length >= 12 &&
           data[0] == (byte)'R' &&
           data[1] == (byte)'I' &&
           data[2] == (byte)'F' &&
           data[3] == (byte)'F' &&
           data[8] == (byte)'A' &&
           data[9] == (byte)'V' &&
           data[10] == (byte)'I' &&
           data[11] == (byte)' ';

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
}
