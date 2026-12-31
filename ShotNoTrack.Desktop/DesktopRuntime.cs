// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using ShotNoTrack.Core;
using ShotNoTrack.Services;
using ShotNoTrack.ViewModels;
using ShotNoTrack.Views;

namespace ShotNoTrack.Desktop;

/// <summary>
/// Owns the Windows host's platform services and the main-window lifecycle.
/// The vault, crypto and shared Avalonia UI stay in ShotNoTrack.Core and
/// ShotNoTrack; this class only supplies Windows file dialogs, browser launch,
/// base-operations window hosting, capture exclusion and Danger Mode shutdown.
/// </summary>
public sealed class DesktopRuntime : IDisposable
{
    private MainWindow? _mainWindow;
    private MainViewModel? _mainViewModel;
    private DesktopBaseOperationsLauncher? _baseOperationsLauncher;
    private DesktopFileImportLauncher? _fileImportLauncher;
    private DesktopSlotExporter? _slotExporter;
    private DesktopSntexFileService? _sntexFiles;
    private DesktopBrowserLauncher? _browserLauncher;
    private DesktopDangerStressTrigger? _dangerStressTrigger;
    private WindowsCngHeaderKeyProtector? _headerKeyProtector;
    private WindowsCngHeaderKeyProtector? _simpleModeKeyProtector;
    private WindowsCameraCaptureLauncher? _cameraLauncher;
    private DesktopVaultLocationPicker? _vaultLocationPicker;
    private DesktopScreenshotProtectionController? _screenshotProtection;
    private bool _servicesRegistered;
    private bool _disposed;

    public Window? ActiveWindow =>
        _baseOperationsLauncher?.CurrentWindow ?? _mainWindow;

    public Window? MainWindow => _mainWindow;

    private IntPtr ResolveActiveWindowHandle()
    {
        var window = ActiveWindow ?? _mainWindow;
        try
        {
            return window?.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    public void RegisterServices()
    {
        if (_servicesRegistered)
        {
            return;
        }

        _servicesRegistered = true;

        // PlatformServices.IsDesktopPlatform / PlatformDisplayName are set by
        // Program.Main before Avalonia creates the shared views so initial
        // bindings and localized strings observe the desktop host immediately.
        PlatformServices.IsDesktopPlatform = true;
        PlatformServices.PlatformDisplayName = "Windows";

        _fileImportLauncher = new DesktopFileImportLauncher(() => ActiveWindow);
        _slotExporter = new DesktopSlotExporter(() => ActiveWindow);
        _sntexFiles = new DesktopSntexFileService(() => ActiveWindow ?? _mainWindow);
        _baseOperationsLauncher = new DesktopBaseOperationsLauncher(this);
        _browserLauncher = new DesktopBrowserLauncher();
        _dangerStressTrigger = new DesktopDangerStressTrigger(TriggerDangerExit);
        _headerKeyProtector = new WindowsCngHeaderKeyProtector(ResolveActiveWindowHandle);
        _simpleModeKeyProtector = new WindowsCngHeaderKeyProtector(
            "ShotNoTrack_SimpleBuffer_v1",
            ResolveActiveWindowHandle,
            requireUserPresence: true,
            allowSoftwareFallback: false);
        _cameraLauncher = new WindowsCameraCaptureLauncher(() => ActiveWindow);
        _vaultLocationPicker = new DesktopVaultLocationPicker(() => ActiveWindow ?? _mainWindow);
        _screenshotProtection = new DesktopScreenshotProtectionController();

        PlatformServices.Camera = _cameraLauncher;
        PlatformServices.BaseOperationsCamera = _cameraLauncher;
        PlatformServices.AccessibilityPrivacy = null;
        PlatformServices.TapjackingProtection = null;
        PlatformServices.ScreenshotProtection = _screenshotProtection;
        PlatformServices.ToastNotifier = null;
        PlatformServices.HeaderKeyProtector = _headerKeyProtector;
        PlatformServices.SimpleModeKeyProtector = _simpleModeKeyProtector;
        PlatformServices.Browser = _browserLauncher;
        PlatformServices.BaseOperations = _baseOperationsLauncher;
        PlatformServices.SlotExporter = _slotExporter;
        PlatformServices.FileImport = _fileImportLauncher;
        PlatformServices.SntexFiles = _sntexFiles;
        PlatformServices.VaultLocationPicker = _vaultLocationPicker;
        PlatformServices.DangerStressTrigger = _dangerStressTrigger;
    }

    public MainWindow CreateMainWindow()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var viewModel = new MainViewModel();
        var window = new MainWindow
        {
            DataContext = viewModel,
        };

        _mainWindow = window;
        _mainViewModel = viewModel;
        DesktopWindowLayout.FitToWorkingArea(window);
        DesktopWindowSecurity.ConfigureWindow(window);
        window.Deactivated += OnMainWindowDeactivated;
        window.Closed += OnMainWindowClosed;
        return window;
    }

    private static void OnMainWindowDeactivated(object? sender, EventArgs e)
    {
        if (DangerModeState.IsEnabled)
        {
            VaultHeaderSession.Clear();
        }
    }

    private void OnMainWindowClosed(object? sender, EventArgs e)
    {
        var mainWindow = _mainWindow;
        if (mainWindow is not null && ReferenceEquals(sender, mainWindow))
        {
            mainWindow.Closed -= OnMainWindowClosed;
            mainWindow.Deactivated -= OnMainWindowDeactivated;
            _mainWindow = null;
        }

        // Dispose the main view model first so its BaseOperationsEvents.Closed
        // handler is unsubscribed before the child window is torn down.
        _mainViewModel?.Dispose();
        _mainViewModel = null;
        _baseOperationsLauncher?.CloseCurrentWindow();
        UnregisterServices();
    }

    /// <summary>
    /// Emergency shutdown used by Danger Mode's desktop emergency-exit buttons
    /// and stress trigger. Clears the in-memory auth session, disposes both
    /// view models (which closes vault handles and zeroes pinned buffers),
    /// closes windows, asks Avalonia to shut down, and then force-terminates
    /// the process so immutable secret strings and frame/AVI buffers are not
    /// left to GC finalization during a graceful shutdown window.
    /// </summary>
    public void TriggerDangerExit()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(TriggerDangerExit);
            return;
        }

        if (_disposed)
        {
            return;
        }

        VaultHeaderSession.Clear();

        // Drop the main view model first so closing the base window cannot
        // post a vault reload during emergency shutdown.
        var viewModel = _mainViewModel;
        _mainViewModel = null;
        viewModel?.Dispose();
        _baseOperationsLauncher?.CloseCurrentWindow();

        var mainWindow = _mainWindow;
        _mainWindow = null;
        if (mainWindow is not null)
        {
            mainWindow.Closed -= OnMainWindowClosed;
            mainWindow.Deactivated -= OnMainWindowDeactivated;
            try
            {
                mainWindow.Close();
            }
            catch
            {
                // Continue to lifetime shutdown even if window teardown fails.
            }
        }

        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime)
        {
            lifetime.Shutdown();
        }

        // Android uses Process.KillProcess after clearing session state; do the
        // equivalent here after a short grace period for window teardown so
        // immutable strings and unmanaged buffers cannot linger in the process.
        _ = Task.Delay(200).ContinueWith(
            _ => Environment.Exit(0),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private void UnregisterServices()
    {
        if (!_servicesRegistered)
        {
            return;
        }

        _servicesRegistered = false;

        if (ReferenceEquals(PlatformServices.Browser, _browserLauncher))
        {
            PlatformServices.Browser = null;
        }

        if (ReferenceEquals(PlatformServices.BaseOperations, _baseOperationsLauncher))
        {
            PlatformServices.BaseOperations = null;
        }

        if (ReferenceEquals(PlatformServices.SlotExporter, _slotExporter))
        {
            PlatformServices.SlotExporter = null;
        }

        if (ReferenceEquals(PlatformServices.FileImport, _fileImportLauncher))
        {
            PlatformServices.FileImport = null;
        }

        if (ReferenceEquals(PlatformServices.SntexFiles, _sntexFiles))
        {
            PlatformServices.SntexFiles = null;
        }

        if (ReferenceEquals(PlatformServices.DangerStressTrigger, _dangerStressTrigger))
        {
            PlatformServices.DangerStressTrigger = null;
        }

        if (ReferenceEquals(PlatformServices.ScreenshotProtection, _screenshotProtection))
        {
            PlatformServices.ScreenshotProtection = null;
        }

        if (ReferenceEquals(PlatformServices.HeaderKeyProtector, _headerKeyProtector))
        {
            PlatformServices.HeaderKeyProtector = null;
        }

        if (ReferenceEquals(PlatformServices.SimpleModeKeyProtector, _simpleModeKeyProtector))
        {
            PlatformServices.SimpleModeKeyProtector = null;
        }

        if (ReferenceEquals(PlatformServices.Camera, _cameraLauncher))
        {
            PlatformServices.Camera = null;
        }

        if (ReferenceEquals(PlatformServices.BaseOperationsCamera, _cameraLauncher))
        {
            PlatformServices.BaseOperationsCamera = null;
        }

        if (ReferenceEquals(PlatformServices.VaultLocationPicker, _vaultLocationPicker))
        {
            PlatformServices.VaultLocationPicker = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_mainWindow is not null)
        {
            _mainWindow.Closed -= OnMainWindowClosed;
            _mainWindow.Deactivated -= OnMainWindowDeactivated;
            _mainWindow = null;
        }

        _mainViewModel?.Dispose();
        _mainViewModel = null;
        _baseOperationsLauncher?.Dispose();
        _baseOperationsLauncher = null;
        UnregisterServices();
    }
}
