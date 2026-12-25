// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using ShotNoTrack.Services;

namespace ShotNoTrack.Desktop;

/// <summary>
/// Desktop document picker backed by Avalonia's StorageProvider. The selected
/// file is streamed into memory only, never copied to a plaintext temp file,
/// and its display name/path are intentionally discarded after reading.
/// </summary>
public sealed class DesktopFileImportLauncher : IFileImportLauncher
{
    private readonly Func<Window?> _windowProvider;

    public DesktopFileImportLauncher(Func<Window?> windowProvider)
    {
        _windowProvider = windowProvider;
    }

    public bool IsSupported => true;

    public async Task<PickedImportFile?> PickFileAsync(int maxBytes)
    {
        var window = _windowProvider()
            ?? throw new InvalidOperationException("No active window for the file picker.");

        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Localization.Current.ImportFileButton,
            AllowMultiple = false,
            FileTypeFilter = new[] { FilePickerFileTypes.All },
        });

        if (files.Count == 0)
        {
            return null;
        }

        var limit = Math.Max(1, maxBytes);
        await using var input = await files[0].OpenReadAsync();
        return await Task.Run(() => ReadSelectedFile(input, limit));
    }

    private static PickedImportFile ReadSelectedFile(Stream input, int maxBytes)
    {
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        try
        {
            while (true)
            {
                var read = input.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                {
                    break;
                }

                if (memory.Length + read > maxBytes)
                {
                    ZeroMemoryStream(memory);
                    return new PickedImportFile(null, TooLarge: true);
                }

                memory.Write(buffer, 0, read);
            }

            var result = memory.ToArray();
            ZeroMemoryStream(memory);
            return new PickedImportFile(result, TooLarge: false);
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(buffer);
        }
    }

    private static void ZeroMemoryStream(MemoryStream memory)
    {
        if (memory.TryGetBuffer(out var segment) && segment.Array is not null)
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(
                segment.Array.AsSpan(segment.Offset, (int)memory.Length));
        }

        memory.SetLength(0);
    }
}
