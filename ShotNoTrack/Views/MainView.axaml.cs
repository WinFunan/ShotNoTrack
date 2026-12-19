// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using ShotNoTrack.ViewModels;

namespace ShotNoTrack.Views;

public partial class MainView : UserControl
{
    public MainView()
    {
        InitializeComponent();
    }

    private void OnSecurePasswordFieldPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.OpenSecureKeyboard();
            e.Handled = true;
        }
    }

    private async void OnCopyRecoveryKeyClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel ||
            string.IsNullOrEmpty(viewModel.RecoveryKeyText))
        {
            return;
        }

        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is not null)
            {
                await clipboard.SetValueAsync(DataFormat.Text, viewModel.RecoveryKeyText);
            }
        }
        catch
        {
            // Clipboard access is best-effort; the key remains visible for manual copy.
        }
    }
}
