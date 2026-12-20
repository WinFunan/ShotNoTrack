// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Content;
using Android.OS;
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

/// <summary>
/// Opens the system document picker and reads the chosen file into memory only
/// (no plaintext temp file). The picker grant is temporary to this Activity.
/// </summary>
public sealed class AndroidFileImportLauncher : IFileImportLauncher
{
    private const int RequestCode = 0x534E49; // "SNI"

    private readonly Activity _activity;
    private TaskCompletionSource<PickedImportFile?>? _pending;
    private int _maxBytes;

    public AndroidFileImportLauncher(Activity activity)
    {
        _activity = activity;
    }

    public bool IsSupported => true;

    public Task<PickedImportFile?> PickFileAsync(int maxBytes)
    {
        if (_pending is not null)
        {
            return Task.FromResult<PickedImportFile?>(null);
        }

        _pending = new TaskCompletionSource<PickedImportFile?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _maxBytes = Math.Max(1, maxBytes);

        try
        {
            var intent = new Intent(Intent.ActionOpenDocument);
            intent.AddCategory(Intent.CategoryOpenable);
            intent.SetType("*/*");
            intent.AddFlags(ActivityFlags.GrantReadUriPermission);
            _activity.StartActivityForResult(intent, RequestCode);
            return _pending.Task;
        }
        catch (Exception ex)
        {
            _pending = null;
            return Task.FromException<PickedImportFile?>(ex);
        }
    }

    public void HandleActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestCode)
        {
            return;
        }

        var pending = _pending;
        _pending = null;
        if (pending is null)
        {
            return;
        }

        if (resultCode != Result.Ok || data?.Data is not { } uri)
        {
            pending.TrySetResult(null);
            return;
        }

        var maxBytes = _maxBytes;
        _ = Task.Run(() =>
        {
            try
            {
                pending.TrySetResult(ReadSelectedFile(uri, maxBytes));
            }
            catch (Exception ex)
            {
                pending.TrySetException(ex);
            }
        });
    }

    private PickedImportFile ReadSelectedFile(Android.Net.Uri uri, int maxBytes)
    {
        var resolver = _activity.ContentResolver
            ?? throw new InvalidOperationException("Content resolver is unavailable.");
        using var input = resolver.OpenInputStream(uri)
            ?? throw new IOException("Could not open the selected file.");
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
                    memory.SetLength(0);
                    return new PickedImportFile(null, TooLarge: true);
                }

                memory.Write(buffer, 0, read);
            }

            return new PickedImportFile(memory.ToArray(), TooLarge: false);
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(buffer);
        }
    }
}
