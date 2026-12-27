// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using ShotNoTrack.Services;

namespace ShotNoTrack.Desktop;

/// <summary>
/// Desktop file pickers for whole-vault <c>.sntex</c> export/import. Core
/// writes/reads a local file path; the system dialogs are used only to let the
/// user choose the destination/source.
/// </summary>
public sealed class DesktopSntexFileService : ISntexFileService
{
    private static readonly FilePickerFileType SntexFileType = new("Shot No Track exchange")
    {
        Patterns = new[] { "*.sntex" },
        MimeTypes = new[] { "application/octet-stream" },
    };

    private readonly Func<Window?> _windowProvider;

    public DesktopSntexFileService(Func<Window?> windowProvider)
    {
        _windowProvider = windowProvider;
    }

    public bool IsSupported => OperatingSystem.IsWindows();

    public async Task<SntexExportTarget?> PickExportTargetAsync(string suggestedFileName)
    {
        var window = _windowProvider()
            ?? throw new InvalidOperationException("No active window for the export dialog.");

        var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Localization.Current.SntexExportFilePickerTitle,
            SuggestedFileName = suggestedFileName,
            DefaultExtension = "sntex",
            FileTypeChoices = new[] { SntexFileType },
            ShowOverwritePrompt = true,
        });

        if (file is null)
        {
            return null;
        }

        var localPath = file.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(localPath))
        {
            throw new NotSupportedException("The selected export location is not a local file path.");
        }

        return new SntexExportTarget(localPath, localPath);
    }

    public async Task<SntexImportSource?> PickImportSourceAsync()
    {
        var window = _windowProvider()
            ?? throw new InvalidOperationException("No active window for the import dialog.");

        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Localization.Current.SntexImportFilePickerTitle,
            AllowMultiple = false,
            FileTypeFilter = new[] { SntexFileType, FilePickerFileTypes.All },
        });

        if (files.Count == 0)
        {
            return null;
        }

        var localPath = files[0].TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(localPath))
        {
            throw new NotSupportedException("The selected import file is not a local file path.");
        }

        return new SntexImportSource(localPath, Path.GetFileName(localPath));
    }
}
