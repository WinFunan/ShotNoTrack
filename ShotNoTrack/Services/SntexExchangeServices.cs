// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
namespace ShotNoTrack.Services;

/// <summary>
/// A user-selected destination for a <c>.sntex</c> export. Core writes the
/// encrypted exchange file to <see cref="LocalPath"/>, then the caller invokes
/// <see cref="CommitAsync"/> to publish/copy it to the final destination, or
/// <see cref="AbortAsync"/> to discard an unfinished export.
/// </summary>
public sealed class SntexExportTarget
{
    private readonly Func<ValueTask>? _commit;
    private readonly Func<ValueTask>? _abort;

    public SntexExportTarget(
        string localPath,
        string displayName,
        Func<ValueTask>? commit = null,
        Func<ValueTask>? abort = null)
    {
        LocalPath = localPath;
        DisplayName = displayName;
        _commit = commit;
        _abort = abort;
    }

    public string LocalPath { get; }

    public string DisplayName { get; }

    public ValueTask CommitAsync() => _commit?.Invoke() ?? ValueTask.CompletedTask;

    public ValueTask AbortAsync() => _abort?.Invoke() ?? ValueTask.CompletedTask;
}

/// <summary>
/// A user-selected <c>.sntex</c> import source. <see cref="LocalPath"/> is a
/// local path readable by Core; on Android it is an app-private temporary copy
/// that is deleted on dispose. No plaintext vault data is exposed here.
/// </summary>
public sealed class SntexImportSource : IAsyncDisposable
{
    private readonly Func<ValueTask>? _cleanup;

    public SntexImportSource(string localPath, string displayName, Func<ValueTask>? cleanup = null)
    {
        LocalPath = localPath;
        DisplayName = displayName;
        _cleanup = cleanup;
    }

    public string LocalPath { get; }

    public string DisplayName { get; }

    public ValueTask DisposeAsync() => _cleanup?.Invoke() ?? ValueTask.CompletedTask;
}

/// <summary>
/// Platform file pickers/bridges for whole-vault <c>.sntex</c> exchange.
/// Picker implementations must not retain paths, write logs, or record visited
/// folders in Shell MRU history.
/// </summary>
public interface ISntexFileService
{
    bool IsSupported { get; }

    /// <summary>
    /// Opens the platform save dialog for an export. Returns null when the user
    /// cancels, otherwise a target whose LocalPath Core can write to.
    /// </summary>
    Task<SntexExportTarget?> PickExportTargetAsync(string suggestedFileName);

    /// <summary>
    /// Opens the platform document picker for import and returns a local source
    /// for Core, or null when the user cancels.
    /// </summary>
    Task<SntexImportSource?> PickImportSourceAsync();
}
