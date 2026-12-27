// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Avalonia.Controls;
using ShotNoTrack.ViewModels;
using ShotNoTrack.Views;

namespace ShotNoTrack;

/// <summary>
/// One-shot view routing for AvaloniaMainActivity instances. The main Activity
/// uses the default MainView; the child base-operations Activity installs an
/// override immediately before base.OnCreate so Avalonia creates its view.
/// </summary>
public static class AppViewFactory
{
    private static MainViewModel? _mainViewModel;

    public static Func<Control>? Override { get; set; }

    public static bool IsRecoveryKeyDialogVisible =>
        _mainViewModel?.IsRecoveryKeyDialogVisible == true;

    public static bool HasBlockingSntexDialog =>
        _mainViewModel?.IsSntexExportResultVisible == true ||
        _mainViewModel?.IsSntexImportDialogVisible == true ||
        _mainViewModel?.IsSntexImportOverwriteConfirmVisible == true;

    public static void RefreshPlatformCapabilities() =>
        _mainViewModel?.RefreshPlatformCapabilities();

    public static void UpdateAccessibilityPolicy() =>
        _mainViewModel?.ApplyAccessibilityPolicy();

    public static void UpdateTapjackingProtectionPolicy() =>
        _mainViewModel?.ApplyTapjackingProtectionPolicy();

    public static Control CreateMainView()
    {
        var factory = Override;
        Override = null;
        if (factory is not null)
        {
            return factory();
        }

        var viewModel = new MainViewModel();
        _mainViewModel = viewModel;
        return new MainView { DataContext = viewModel };
    }

    /// <summary>
    /// Called from MainActivity.OnDestroy. Disposes the main ViewModel so its
    /// vault file handle is released before a new Activity instance is created
    /// in the same surviving process (e.g. Back, then relaunch from launcher).
    /// </summary>
    public static void ReleaseMainViewModel()
    {
        var viewModel = _mainViewModel;
        _mainViewModel = null;
        viewModel?.Dispose();
    }
}
