// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ShotNoTrack.ViewModels;

namespace ShotNoTrack.Views;

public partial class BaseOperationsView : UserControl
{
    private readonly HashSet<int> _holdPointerIds = new();

    public BaseOperationsView()
    {
        InitializeComponent();
    }

    private void OnDangerHoldBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not BaseOperationsViewModel viewModel ||
            !viewModel.IsDangerHoldRequired ||
            !viewModel.IsDangerPointerHoldAvailable ||
            sender is not Control control)
        {
            return;
        }

        if (_holdPointerIds.Add(e.Pointer.Id))
        {
            e.Pointer.Capture(control);
            viewModel.BeginDangerHold();
            e.Handled = true;
        }
    }

    private void OnDangerHoldBarPointerMoved(object? sender, PointerEventArgs e)
    {
        if (sender is not Control control ||
            !_holdPointerIds.Contains(e.Pointer.Id))
        {
            return;
        }

        var position = e.GetPosition(control);
        if (position.X >= 0 &&
            position.Y >= 0 &&
            position.X <= control.Bounds.Width &&
            position.Y <= control.Bounds.Height)
        {
            return;
        }

        // The finger left the fixed enable area: treat it like releasing the switch.
        _holdPointerIds.Remove(e.Pointer.Id);
        e.Pointer.Capture(null);
        e.Handled = true;
        ReleaseHoldIfNoPointersRemain();
    }

    private void OnDangerHoldBarPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_holdPointerIds.Remove(e.Pointer.Id))
        {
            return;
        }

        e.Pointer.Capture(null);
        e.Handled = true;
        ReleaseHoldIfNoPointersRemain();
    }

    private void OnDangerHoldBarPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_holdPointerIds.Remove(e.Pointer.Id))
        {
            ReleaseHoldIfNoPointersRemain();
        }
    }

    private void ReleaseHoldIfNoPointersRemain()
    {
        if (_holdPointerIds.Count == 0 && DataContext is BaseOperationsViewModel viewModel)
        {
            viewModel.EndDangerHold();
        }
    }

    private void OnBlurUndoClick(object? sender, RoutedEventArgs e)
        => BlurEditorControl?.UndoLastRegion();

    private void OnBlurClearClick(object? sender, RoutedEventArgs e)
        => BlurEditorControl?.ClearRegions();

    private async void OnBlurExportClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BaseOperationsViewModel viewModel && BlurEditorControl is not null)
        {
            await viewModel.ApplyManualBlurAndExportAsync(BlurEditorControl.SnapshotRegions());
        }
    }

    private async void OnBlurSaveCopyClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BaseOperationsViewModel viewModel && BlurEditorControl is not null)
        {
            await viewModel.ApplyManualBlurAndSaveCopyAsync(BlurEditorControl.SnapshotRegions());
        }
    }
}
