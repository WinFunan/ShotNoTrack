// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ShotNoTrack.Core;
using ShotNoTrack.Services;
using ShotNoTrack.ViewModels;
using ShotNoTrack.Views;

namespace ShotNoTrack.Desktop;

/// <summary>
/// Opens Base operations in a modal desktop window owned by the main window.
/// The main view model hands over Vault/VaultSession ownership through the
/// BaseOperationsContext, mirroring the Android child Activity flow.
/// </summary>
public sealed class DesktopBaseOperationsLauncher : IBaseOperationsLauncher
{
    private readonly DesktopRuntime _runtime;
    private readonly Dictionary<Window, BaseOperationsViewModel> _trackedWindows = new();
    private readonly HashSet<Window> _closingWindows = new();
    private Window? _currentWindow;

    public DesktopBaseOperationsLauncher(DesktopRuntime runtime)
    {
        _runtime = runtime;
    }

    public bool IsSupported => true;

    public Window? CurrentWindow => _currentWindow;

    public void Open(BaseOperationsContext context)
    {
        if (_currentWindow is not null)
        {
            context.Dispose();
            throw new InvalidOperationException("Base operations are already open.");
        }

        var owner = _runtime.MainWindow;
        if (owner is null)
        {
            context.Dispose();
            throw new InvalidOperationException("The main window is not available.");
        }

        Window? window = null;
        var viewModel = new BaseOperationsViewModel(context, () => window?.Close());
        var view = new BaseOperationsView
        {
            DataContext = viewModel,
        };

        window = new Window
        {
            Title = Localization.Current.BaseOperationsTitle,
            Content = view,
            Width = 540,
            Height = 900,
            MinWidth = 420,
            MinHeight = 620,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Icon = owner.Icon,
        };

        var openedWindow = window;
        _currentWindow = openedWindow;
        _trackedWindows.Add(openedWindow, viewModel);

        openedWindow.Deactivated += OnBaseWindowDeactivated;
        openedWindow.Closing += OnBaseWindowClosing;
        openedWindow.Closed += (_, _) => HandleWindowClosed(openedWindow, viewModel);
        openedWindow.AddHandler(
            InputElement.KeyDownEvent,
            OnBaseWindowKeyDown,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        openedWindow.AddHandler(
            InputElement.KeyUpEvent,
            OnBaseWindowKeyUp,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        DesktopWindowLayout.FitToWorkingArea(openedWindow, owner);
        DesktopWindowSecurity.ConfigureWindow(openedWindow);

        _ = ShowDialogSafeAsync(openedWindow, owner, viewModel);
    }

    private void OnBaseWindowDeactivated(object? sender, EventArgs e)
    {
        if (DangerModeState.IsEnabled)
        {
            VaultHeaderSession.Clear();
        }

        if (sender is Window window &&
            !_closingWindows.Contains(window) &&
            _trackedWindows.TryGetValue(window, out var viewModel))
        {
            // Losing window focus means the held key can no longer be verified;
            // fail closed like an Android hold-area release.
            viewModel.TriggerDangerHoldFailure();
        }
    }

    private void OnBaseWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (sender is not Window window || !_closingWindows.Add(window))
        {
            return;
        }

        if (_trackedWindows.TryGetValue(window, out var viewModel) &&
            viewModel.IsDangerHoldRequired &&
            !viewModel.IsHoldRequirementSatisfied)
        {
            // Closing without an active F8 hold is treated as a dead-man's
            // switch failure. Closing while holding F8 is a normal close.
            viewModel.TriggerDangerHoldFailure();
        }
    }

    private void OnBaseWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.F8 ||
            sender is not Window window ||
            _closingWindows.Contains(window) ||
            !_trackedWindows.TryGetValue(window, out var viewModel) ||
            !viewModel.IsDangerHoldRequired)
        {
            return;
        }

        viewModel.BeginDangerHold();
        e.Handled = true;
    }

    private void OnBaseWindowKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.F8 ||
            sender is not Window window ||
            _closingWindows.Contains(window) ||
            !_trackedWindows.TryGetValue(window, out var viewModel) ||
            !viewModel.IsDangerHoldRequired)
        {
            return;
        }

        e.Handled = true;
        viewModel.EndDangerHold();
    }

    private async Task ShowDialogSafeAsync(
        Window window,
        Window owner,
        BaseOperationsViewModel viewModel)
    {
        try
        {
            await window.ShowDialog(owner);
        }
        catch
        {
            // If showing the dialog failed before Closed was raised, make sure
            // the unlocked session and sensitive UI state are still released.
            if (window.IsVisible)
            {
                try
                {
                    window.Close();
                }
                catch
                {
                    // Best-effort cleanup of a failed dialog.
                }
            }

            HandleWindowClosed(window, viewModel);
        }
    }

    private void HandleWindowClosed(Window window, BaseOperationsViewModel viewModel)
    {
        // Guard against both ShowDialog failure handling and the Closed event
        // trying to finish the same window.
        if (!_trackedWindows.Remove(window))
        {
            return;
        }

        window.Deactivated -= OnBaseWindowDeactivated;
        window.Closing -= OnBaseWindowClosing;
        _closingWindows.Remove(window);
        if (ReferenceEquals(_currentWindow, window))
        {
            _currentWindow = null;
        }

        viewModel.Dispose();
        BaseOperationsEvents.RaiseClosed();
    }

    public void CloseCurrentWindow()
    {
        var window = _currentWindow;
        if (window is null)
        {
            return;
        }

        try
        {
            window.Close();
        }
        catch
        {
            // Window may already be closing as part of owner teardown; make
            // sure a still-tracked session is not leaked if Close fails.
            if (_trackedWindows.TryGetValue(window, out var viewModel))
            {
                HandleWindowClosed(window, viewModel);
            }
        }
    }

    public void Dispose()
    {
        CloseCurrentWindow();

        // Defensive cleanup for any tracked window that could not be closed.
        if (_trackedWindows.Count > 0)
        {
            foreach (var pair in _trackedWindows.ToArray())
            {
                HandleWindowClosed(pair.Key, pair.Value);
            }
        }
    }
}
