// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Content;
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

/// <summary>
/// Android Storage Access Framework bridge for whole-vault <c>.sntex</c>
/// export/import. Core works with local file paths, so exports are staged in
/// the app cache and copied to the chosen document on commit; imports are
/// copied to an app-private cache file and deleted on dispose. These staged
/// files are ciphertext, never plaintext vault data.
/// </summary>
public sealed class AndroidSntexFileService : ISntexFileService
{
    private const int ImportRequestCode = 0x534E58; // "SNX"
    private const int ExportRequestCode = 0x534E59; // "SNY"
    private const string CreateDocumentTitleExtra = "android.intent.extra.TITLE";

    private readonly Activity _activity;
    private TaskCompletionSource<SntexImportSource?>? _pendingImport;
    private TaskCompletionSource<SntexExportTarget?>? _pendingExport;
    private string _suggestedExportName = "ShotNoTrack.sntex";

    public AndroidSntexFileService(Activity activity)
    {
        _activity = activity;
    }

    public bool IsSupported => true;

    public Task<SntexExportTarget?> PickExportTargetAsync(string suggestedFileName)
    {
        if (_pendingExport is not null || _pendingImport is not null)
        {
            return Task.FromResult<SntexExportTarget?>(null);
        }

        _pendingExport = new TaskCompletionSource<SntexExportTarget?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _suggestedExportName = string.IsNullOrWhiteSpace(suggestedFileName)
            ? "ShotNoTrack.sntex"
            : suggestedFileName;

        try
        {
            var intent = new Intent(Intent.ActionCreateDocument);
            intent.SetType("application/octet-stream");
            intent.PutExtra(CreateDocumentTitleExtra, _suggestedExportName);
            _activity.StartActivityForResult(intent, ExportRequestCode);
            return _pendingExport.Task;
        }
        catch (Exception ex)
        {
            _pendingExport = null;
            return Task.FromException<SntexExportTarget?>(ex);
        }
    }

    public Task<SntexImportSource?> PickImportSourceAsync()
    {
        if (_pendingImport is not null || _pendingExport is not null)
        {
            return Task.FromResult<SntexImportSource?>(null);
        }

        _pendingImport = new TaskCompletionSource<SntexImportSource?>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        try
        {
            var intent = new Intent(Intent.ActionOpenDocument);
            intent.AddCategory(Intent.CategoryOpenable);
            intent.SetType("*/*");
            intent.AddFlags(ActivityFlags.GrantReadUriPermission);
            _activity.StartActivityForResult(intent, ImportRequestCode);
            return _pendingImport.Task;
        }
        catch (Exception ex)
        {
            _pendingImport = null;
            return Task.FromException<SntexImportSource?>(ex);
        }
    }

    public void HandleActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode == ImportRequestCode)
        {
            HandleImportResult(resultCode, data);
        }
        else if (requestCode == ExportRequestCode)
        {
            HandleExportResult(resultCode, data);
        }
    }

    private void HandleImportResult(Result resultCode, Intent? data)
    {
        var pending = _pendingImport;
        _pendingImport = null;
        if (pending is null)
        {
            return;
        }

        if (resultCode != Result.Ok || data?.Data is not { } uri)
        {
            pending.TrySetResult(null);
            return;
        }

        _ = Task.Run(() =>
        {
            string? tempPath = null;
            try
            {
                tempPath = CopyUriToTempFile(uri, "sntex-import-");
                var name = uri.LastPathSegment;
                if (string.IsNullOrWhiteSpace(name))
                {
                    name = "file.sntex";
                }

                var capturedPath = tempPath;
                tempPath = null;
                pending.TrySetResult(new SntexImportSource(
                    capturedPath,
                    name,
                    () => DeleteTempFileAsync(capturedPath)));
            }
            catch (Exception ex)
            {
                if (tempPath is not null)
                {
                    TryDeleteFile(tempPath);
                }

                pending.TrySetException(ex);
            }
        });
    }

    private void HandleExportResult(Result resultCode, Intent? data)
    {
        var pending = _pendingExport;
        var suggestedName = _suggestedExportName;
        _pendingExport = null;
        _suggestedExportName = "ShotNoTrack.sntex";
        if (pending is null)
        {
            return;
        }

        if (resultCode != Result.Ok || data?.Data is not { } uri)
        {
            pending.TrySetResult(null);
            return;
        }

        try
        {
            var tempPath = CreateTempPath("sntex-export-");
            var displayName = uri.LastPathSegment;
            if (string.IsNullOrWhiteSpace(displayName))
            {
                displayName = suggestedName;
            }

            pending.TrySetResult(new SntexExportTarget(
                tempPath,
                displayName,
                commit: () => CopyExportToUriAsync(uri, tempPath),
                abort: () => AbortExportAsync(uri, tempPath)));
        }
        catch (Exception ex)
        {
            pending.TrySetException(ex);
        }
    }

    private string CopyUriToTempFile(global::Android.Net.Uri uri, string prefix)
    {
        var resolver = _activity.ContentResolver
            ?? throw new InvalidOperationException("Content resolver is unavailable.");
        var tempPath = CreateTempPath(prefix);
        try
        {
            using (var input = resolver.OpenInputStream(uri)
                ?? throw new IOException("Could not open the selected file."))
            using (var output = new FileStream(
                       tempPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       1 << 16))
            {
                var buffer = new byte[81920];
                while (true)
                {
                    var read = input.Read(buffer, 0, buffer.Length);
                    if (read <= 0)
                    {
                        break;
                    }

                    output.Write(buffer, 0, read);
                }

                output.Flush(true);
            }

            return tempPath;
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    private async ValueTask CopyExportToUriAsync(global::Android.Net.Uri uri, string tempPath)
    {
        try
        {
            await Task.Run(() =>
            {
                var resolver = _activity.ContentResolver
                    ?? throw new InvalidOperationException("Content resolver is unavailable.");
                using var input = new FileStream(
                    tempPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    1 << 16);
                using var output = resolver.OpenOutputStream(uri)
                    ?? throw new IOException("Could not open the export destination.");
                var buffer = new byte[81920];
                while (true)
                {
                    var read = input.Read(buffer, 0, buffer.Length);
                    if (read <= 0)
                    {
                        break;
                    }

                    output.Write(buffer, 0, read);
                }

                output.Flush();
            });
        }
        catch
        {
            TryDeleteUri(uri);
            throw;
        }
        finally
        {
            TryDeleteFile(tempPath);
        }
    }

    private async ValueTask AbortExportAsync(global::Android.Net.Uri uri, string tempPath)
    {
        await Task.Run(() =>
        {
            TryDeleteUri(uri);
            TryDeleteFile(tempPath);
        });
    }

    private ValueTask DeleteTempFileAsync(string path)
        => new(Task.Run(() => TryDeleteFile(path)));

    private string CreateTempPath(string prefix)
    {
        var cacheDir = _activity.CacheDir?.AbsolutePath
            ?? _activity.FilesDir?.AbsolutePath
            ?? Path.GetTempPath();
        Directory.CreateDirectory(cacheDir);
        return Path.Combine(cacheDir, prefix + Guid.NewGuid().ToString("N") + ".sntex");
    }

    private void TryDeleteUri(global::Android.Net.Uri uri)
    {
        try
        {
            _activity.ContentResolver?.Delete(uri, null, null);
        }
        catch
        {
            // Best-effort cleanup of a failed/incomplete SAF document.
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup of a staged ciphertext file.
        }
    }
}
