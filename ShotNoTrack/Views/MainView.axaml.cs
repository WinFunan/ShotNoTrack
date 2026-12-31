// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ShotNoTrack.Services;
using ShotNoTrack.ViewModels;

namespace ShotNoTrack.Views;

public partial class MainView : UserControl
{
    private const double SwipeThreshold = 10;
    private const double EdgeSwipeWidth = 32;
    private const double DrawerAnimationMs = 220;

    private MainViewModel? _viewModel;
    private bool _syncingSystemPassword;
    private bool _syncingSimpleAdditionalPassword;
    private bool _syncingSimpleAddAlbumPassword;
    private bool _syncingSimpleResetPassword;
    private bool _syncingRecoveryCode;

    private bool _swipeCandidate;
    private bool _swipeActive;
    private IPointer? _swipePointer;
    private Point _swipeStart;
    private DateTimeOffset _swipeStartedAt;
    private double _drawerProgress;
    private double _mobileDrawerWidth;
    private bool _drawerAnimatingToOpen;
    private double _drawerAnimFrom;
    private double _drawerAnimTo;
    private DateTimeOffset _drawerAnimStartedAt;
    private DispatcherTimer? _drawerAnimTimer;

    public MainView()
    {
        InitializeComponent();
        SystemPasswordBox.TextChanged += OnSystemPasswordTextChanged;
        OobeSystemPasswordBox.TextChanged += OnSystemPasswordTextChanged;
        SimpleSystemPasswordBox.TextChanged += OnSystemPasswordTextChanged;
        OobeSimpleAdditionalPasswordBox1.TextChanged += OnSimpleAdditionalPasswordTextChanged;
        OobeSimpleAdditionalPasswordBox2.TextChanged += OnSimpleAdditionalPasswordTextChanged;
        SimpleAddAlbumPasswordBox.TextChanged += OnSimpleAddAlbumPasswordTextChanged;
        SimpleAddAlbumConfirmPasswordBox.TextChanged += OnSimpleAddAlbumPasswordTextChanged;
        SimpleResetPasswordBox.TextChanged += OnSimpleResetPasswordTextChanged;
        SimpleResetConfirmPasswordBox.TextChanged += OnSimpleResetPasswordTextChanged;
        RecoveryCodeBox.TextChanged += OnRecoveryCodeTextChanged;
        ScreenshotProtectionChallengeCanvas.ProgressChanged += OnScreenshotProtectionChallengeProgress;
        ScreenshotProtectionChallengeCanvas.ChallengeFailed += OnScreenshotProtectionChallengeFailed;
        ScreenshotProtectionChallengeCanvas.ChallengeCompleted += OnScreenshotProtectionChallengeCompleted;

        AddHandler(PointerPressedEvent, OnRootPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, OnRootPointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnRootPointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerCaptureLostEvent, OnRootPointerCaptureLost, RoutingStrategies.Tunnel, handledEventsToo: true);
        SizeChanged += OnViewSizeChanged;
    }

    private void OnScreenshotProtectionChallengeProgress(object? sender, int completed)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.ReportScreenshotProtectionChallengeProgress(completed);
        }
    }

    private void OnScreenshotProtectionChallengeFailed(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.ReportScreenshotProtectionChallengeFailed();
        }
    }

    private void OnScreenshotProtectionChallengeCompleted(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.ReportScreenshotProtectionChallengeCompleted();
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PasswordFieldCleared -= OnPasswordFieldCleared;
            _viewModel.SimpleAdditionalPasswordCleared -= OnSimpleAdditionalPasswordCleared;
            _viewModel.SimpleAddAlbumFieldsCleared -= OnSimpleAddAlbumFieldsCleared;
            _viewModel.SimpleResetFieldsCleared -= OnSimpleResetFieldsCleared;
            _viewModel.RecoveryCodeFieldCleared -= OnRecoveryCodeFieldCleared;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        base.OnDataContextChanged(e);
        CloseDrawerImmediately();
        _viewModel = DataContext as MainViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PasswordFieldCleared += OnPasswordFieldCleared;
            _viewModel.SimpleAdditionalPasswordCleared += OnSimpleAdditionalPasswordCleared;
            _viewModel.SimpleAddAlbumFieldsCleared += OnSimpleAddAlbumFieldsCleared;
            _viewModel.SimpleResetFieldsCleared += OnSimpleResetFieldsCleared;
            _viewModel.RecoveryCodeFieldCleared += OnRecoveryCodeFieldCleared;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.IsMainVisible) or nameof(MainViewModel.IsDesktopLayout))
        {
            if (_viewModel is null || !_viewModel.IsMainVisible || _viewModel.IsDesktopLayout)
            {
                CloseDrawerImmediately();
            }
        }
    }

    private void OnSystemPasswordTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_syncingSystemPassword || DataContext is not MainViewModel viewModel)
        {
            return;
        }

        var text = sender switch
        {
            TextBox box => box.Text ?? string.Empty,
            _ => string.Empty,
        };
        viewModel.ReplacePassword(text.AsSpan());
    }

    private void OnSimpleAdditionalPasswordTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_syncingSimpleAdditionalPassword || DataContext is not MainViewModel viewModel)
        {
            return;
        }

        var text = sender is TextBox box ? box.Text ?? string.Empty : string.Empty;
        if (ReferenceEquals(sender, OobeSimpleAdditionalPasswordBox1))
        {
            viewModel.ReplaceSimpleAdditionalPassword(1, text.AsSpan());
        }
        else if (ReferenceEquals(sender, OobeSimpleAdditionalPasswordBox2))
        {
            viewModel.ReplaceSimpleAdditionalPassword(2, text.AsSpan());
        }
    }

    private void OnSimpleAdditionalPasswordCleared()
    {
        _syncingSimpleAdditionalPassword = true;
        try
        {
            if (!string.IsNullOrEmpty(OobeSimpleAdditionalPasswordBox1.Text))
            {
                OobeSimpleAdditionalPasswordBox1.Text = string.Empty;
            }

            if (!string.IsNullOrEmpty(OobeSimpleAdditionalPasswordBox2.Text))
            {
                OobeSimpleAdditionalPasswordBox2.Text = string.Empty;
            }
        }
        finally
        {
            _syncingSimpleAdditionalPassword = false;
        }
    }

    private void OnSimpleAddAlbumPasswordTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_syncingSimpleAddAlbumPassword || DataContext is not MainViewModel viewModel)
        {
            return;
        }

        var text = sender is TextBox box ? box.Text ?? string.Empty : string.Empty;
        if (ReferenceEquals(sender, SimpleAddAlbumPasswordBox))
        {
            viewModel.ReplaceSimpleAddAlbumPassword(text.AsSpan());
        }
        else if (ReferenceEquals(sender, SimpleAddAlbumConfirmPasswordBox))
        {
            viewModel.ReplaceSimpleAddAlbumConfirmPassword(text.AsSpan());
        }
    }

    private void OnSimpleAddAlbumFieldsCleared()
    {
        _syncingSimpleAddAlbumPassword = true;
        try
        {
            if (!string.IsNullOrEmpty(SimpleAddAlbumPasswordBox.Text))
            {
                SimpleAddAlbumPasswordBox.Text = string.Empty;
            }

            if (!string.IsNullOrEmpty(SimpleAddAlbumConfirmPasswordBox.Text))
            {
                SimpleAddAlbumConfirmPasswordBox.Text = string.Empty;
            }
        }
        finally
        {
            _syncingSimpleAddAlbumPassword = false;
        }
    }

    private void OnSimpleResetPasswordTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_syncingSimpleResetPassword || DataContext is not MainViewModel viewModel)
        {
            return;
        }

        var text = sender is TextBox box ? box.Text ?? string.Empty : string.Empty;
        if (ReferenceEquals(sender, SimpleResetPasswordBox))
        {
            viewModel.ReplaceSimpleResetPassword(text.AsSpan());
        }
        else if (ReferenceEquals(sender, SimpleResetConfirmPasswordBox))
        {
            viewModel.ReplaceSimpleResetConfirmPassword(text.AsSpan());
        }
    }

    private void OnSimpleResetFieldsCleared()
    {
        _syncingSimpleResetPassword = true;
        try
        {
            if (!string.IsNullOrEmpty(SimpleResetPasswordBox.Text))
            {
                SimpleResetPasswordBox.Text = string.Empty;
            }

            if (!string.IsNullOrEmpty(SimpleResetConfirmPasswordBox.Text))
            {
                SimpleResetConfirmPasswordBox.Text = string.Empty;
            }
        }
        finally
        {
            _syncingSimpleResetPassword = false;
        }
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

            if (!string.IsNullOrEmpty(OobeSystemPasswordBox.Text))
            {
                OobeSystemPasswordBox.Text = string.Empty;
            }

            if (!string.IsNullOrEmpty(SimpleSystemPasswordBox.Text))
            {
                SimpleSystemPasswordBox.Text = string.Empty;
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

    private void OnMobileScrimPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!MobileNavigationOverlay.IsVisible)
        {
            return;
        }

        e.Handled = true;
        AnimateDrawer(false);
    }

    private void OnNavigationItemClick(object? sender, RoutedEventArgs e)
    {
        if (!PlatformServices.IsDesktopPlatform)
        {
            CloseDrawerImmediately();
        }
    }

    private void OnOpenNavigationDrawerClick(object? sender, RoutedEventArgs e)
    {
        if (PlatformServices.IsDesktopPlatform ||
            _viewModel is null ||
            !_viewModel.IsMainVisible ||
            _viewModel.IsSettingsVisible ||
            _viewModel.IsAboutVisible)
        {
            return;
        }

        CloseDrawerImmediately();
        _mobileDrawerWidth = GetDrawerWidth();
        MobileNavigationOverlay.IsVisible = true;
        ApplyDrawerVisuals(0);
        AnimateDrawer(true);
    }

    private void OnViewSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (!MobileNavigationOverlay.IsVisible)
        {
            return;
        }

        _mobileDrawerWidth = GetDrawerWidth();
        ApplyDrawerVisuals(_drawerProgress);
    }

    private void OnRootPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (PlatformServices.IsDesktopPlatform ||
            MobileNavigationOverlay.IsVisible ||
            _swipeCandidate ||
            _swipeActive ||
            _viewModel is null ||
            !_viewModel.IsMainVisible ||
            IsOverlayBlockingDrawer(_viewModel))
        {
            return;
        }

        if (e.Pointer.Type != PointerType.Touch &&
            !e.GetCurrentPoint(RootLayout).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var position = e.GetPosition(RootLayout);
        if (position.X < 0 || position.X > RootLayout.Bounds.Width)
        {
            return;
        }

        // A thin left-edge strip always starts the drawer gesture, even when
        // it overlaps a control. Elsewhere only text-entry and other
        // drag-consuming controls keep their native gesture; buttons and list
        // items still click normally because the swipe only engages after the
        // horizontal threshold cancels the tap.
        if (position.X > EdgeSwipeWidth && IsInteractiveSource(e.Source))
        {
            return;
        }

        _swipeCandidate = true;
        _swipeActive = false;
        _swipePointer = e.Pointer;
        _swipeStart = position;
        _swipeStartedAt = DateTimeOffset.UtcNow;
    }

    private void OnRootPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_swipeCandidate || _swipePointer is null || e.Pointer != _swipePointer)
        {
            return;
        }

        var position = e.GetPosition(RootLayout);
        var deltaX = position.X - _swipeStart.X;
        var deltaY = position.Y - _swipeStart.Y;

        if (!_swipeActive)
        {
            if (Math.Abs(deltaX) < SwipeThreshold && Math.Abs(deltaY) < SwipeThreshold)
            {
                return;
            }

            if (deltaX <= 0 || Math.Abs(deltaY) > Math.Abs(deltaX) * 0.85)
            {
                CancelSwipeCandidate();
                return;
            }

            _swipeActive = true;
            _mobileDrawerWidth = GetDrawerWidth();
            MobileNavigationOverlay.IsVisible = true;
            e.Pointer.Capture(this);
        }

        var progress = Math.Clamp(deltaX / Math.Max(120, _mobileDrawerWidth), 0, 1);
        _drawerProgress = progress;
        ApplyDrawerVisuals(progress);
        e.Handled = true;
    }

    private void OnRootPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_swipePointer is null || e.Pointer != _swipePointer)
        {
            return;
        }

        if (!_swipeActive)
        {
            CancelSwipeCandidate();
            return;
        }

        var elapsedMs = Math.Max(1, (DateTimeOffset.UtcNow - _swipeStartedAt).TotalMilliseconds);
        var deltaX = e.GetPosition(RootLayout).X - _swipeStart.X;
        var velocity = deltaX / elapsedMs;
        var shouldOpen = _drawerProgress >= 0.35 || (velocity > 0.45 && deltaX > 24);

        _swipeCandidate = false;
        _swipeActive = false;
        _swipePointer = null;
        e.Pointer.Capture(null);
        e.Handled = true;
        AnimateDrawer(shouldOpen);
    }

    private void OnRootPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (!_swipeActive && !_swipeCandidate)
        {
            return;
        }

        _swipeCandidate = false;
        _swipeActive = false;
        _swipePointer = null;
        if (MobileNavigationOverlay.IsVisible && !_drawerAnimatingToOpen && _drawerProgress > 0.01)
        {
            AnimateDrawer(false);
        }
    }

    private void CancelSwipeCandidate()
    {
        _swipeCandidate = false;
        _swipeActive = false;
        _swipePointer = null;
    }

    private static bool IsOverlayBlockingDrawer(MainViewModel viewModel) =>
        viewModel.IsSettingsVisible ||
        viewModel.IsAboutVisible ||
        viewModel.IsSecureKeyboardVisible ||
        viewModel.IsScreenshotProtectionChallengeVisible ||
        viewModel.IsSimpleAddAlbumDialogVisible ||
        viewModel.IsSimpleDeleteConfirmVisible ||
        viewModel.IsSimpleResetAlbumDialogVisible ||
        viewModel.IsCreateConfirmVisible ||
        viewModel.IsRecoveryKeyDialogVisible ||
        viewModel.IsActivateConfirmVisible ||
        viewModel.IsExternalLinkConfirmVisible ||
        viewModel.IsSntexExportResultVisible ||
        viewModel.IsSntexImportDialogVisible ||
        viewModel.IsSntexImportOverwriteConfirmVisible ||
        viewModel.IsLocalAutoUnlockConfirmVisible;

    private bool IsInteractiveSource(object? source)
    {
        if (source is not Visual visual)
        {
            return false;
        }

        for (var current = visual; current is not null && !ReferenceEquals(current, this); current = current.GetVisualParent())
        {
            if (current is TextBox or Slider or ScrollBar or TabControl or TabItem)
            {
                return true;
            }

            if (current is Border border && border.Classes.Contains("password-box"))
            {
                return true;
            }
        }

        return false;
    }

    private double GetDrawerWidth()
    {
        var width = RootLayout.Bounds.Width;
        if (double.IsNaN(width) || width <= 0)
        {
            width = Bounds.Width;
        }

        return Math.Max(140, width / 2);
    }

    private void ApplyDrawerVisuals(double progress)
    {
        _drawerProgress = Math.Clamp(progress, 0, 1);
        if (_mobileDrawerWidth <= 0)
        {
            _mobileDrawerWidth = GetDrawerWidth();
        }

        MobileNavigationDrawer.Width = _mobileDrawerWidth;
        if (MobileNavigationDrawer.RenderTransform is not TranslateTransform transform)
        {
            transform = new TranslateTransform();
            MobileNavigationDrawer.RenderTransform = transform;
        }

        transform.X = (_drawerProgress - 1) * _mobileDrawerWidth;
        MobileNavigationScrim.Opacity = _drawerProgress;
    }

    private void AnimateDrawer(bool open)
    {
        _mobileDrawerWidth = GetDrawerWidth();
        MobileNavigationOverlay.IsVisible = true;
        _drawerAnimFrom = _drawerProgress;
        _drawerAnimTo = open ? 1 : 0;
        _drawerAnimatingToOpen = open;
        _drawerAnimStartedAt = DateTimeOffset.UtcNow;
        if (_drawerAnimTimer is null)
        {
            _drawerAnimTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _drawerAnimTimer.Tick += OnDrawerAnimationTick;
        }

        _drawerAnimTimer.Start();
    }

    private void OnDrawerAnimationTick(object? sender, EventArgs e)
    {
        var elapsed = (DateTimeOffset.UtcNow - _drawerAnimStartedAt).TotalMilliseconds;
        var t = Math.Clamp(elapsed / DrawerAnimationMs, 0, 1);
        var eased = 1 - Math.Pow(1 - t, 3);
        var progress = _drawerAnimFrom + (_drawerAnimTo - _drawerAnimFrom) * eased;
        ApplyDrawerVisuals(progress);
        if (t < 1)
        {
            return;
        }

        _drawerAnimTimer?.Stop();
        if (!_drawerAnimatingToOpen)
        {
            CloseDrawerImmediately();
        }
    }

    private void CloseDrawerImmediately()
    {
        _drawerAnimTimer?.Stop();
        _swipeCandidate = false;
        _swipeActive = false;
        _swipePointer = null;
        _drawerAnimatingToOpen = false;
        _drawerProgress = 0;
        if (MobileNavigationOverlay is null)
        {
            return;
        }

        ApplyDrawerVisuals(0);
        MobileNavigationOverlay.IsVisible = false;
    }
}
