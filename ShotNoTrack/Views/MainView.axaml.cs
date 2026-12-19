// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using ShotNoTrack.ViewModels;

namespace ShotNoTrack.Views;

public partial class MainView : UserControl
{
    private MainViewModel? _viewModel;
    private bool _syncingSystemPassword;
    private bool _syncingRecoveryCode;

    public MainView()
    {
        InitializeComponent();
        SystemPasswordBox.TextChanged += OnSystemPasswordTextChanged;
        RecoveryCodeBox.TextChanged += OnRecoveryCodeTextChanged;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PasswordFieldCleared -= OnPasswordFieldCleared;
            _viewModel.RecoveryCodeFieldCleared -= OnRecoveryCodeFieldCleared;
        }

        base.OnDataContextChanged(e);
        _viewModel = DataContext as MainViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PasswordFieldCleared += OnPasswordFieldCleared;
            _viewModel.RecoveryCodeFieldCleared += OnRecoveryCodeFieldCleared;
        }
    }

    private void OnSystemPasswordTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_syncingSystemPassword || DataContext is not MainViewModel viewModel)
        {
            return;
        }

        viewModel.ReplacePassword((SystemPasswordBox.Text ?? string.Empty).AsSpan());
    }

    private void OnRecoveryCodeTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_syncingRecoveryCode || DataContext is not MainViewModel viewModel)
        {
            return;
        }

        viewModel.ReplaceRecoveryCodeInput((RecoveryCodeBox.Text ?? string.Empty).AsSpan());
    }

    private void OnPasswordFieldCleared()
    {
        _syncingSystemPassword = true;
        try
        {
            if (!string.IsNullOrEmpty(SystemPasswordBox.Text))
            {
                SystemPasswordBox.Text = string.Empty;
            }
        }
        finally
        {
            _syncingSystemPassword = false;
        }
    }

    private void OnRecoveryCodeFieldCleared()
    {
        _syncingRecoveryCode = true;
        try
        {
            if (!string.IsNullOrEmpty(RecoveryCodeBox.Text))
            {
                RecoveryCodeBox.Text = string.Empty;
            }
        }
        finally
        {
            _syncingRecoveryCode = false;
        }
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
