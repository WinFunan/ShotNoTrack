// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Diagnostics;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using GitHub.secile.Avi;
using GitHub.secile.Video;
using ShotNoTrack.Core;
using ShotNoTrack.Services;
using ShotNoTrack.Views;

namespace ShotNoTrack.Desktop;

/// <summary>
/// Desktop camera window built on the vendored MIT secile/UsbCamera DirectShow
/// wrapper (raw byte[] frame mode) and MIT secile/MotionJPEGWriter AVI writer.
/// Photos are re-encoded to JPEG with SkiaSharp and sanitized with the shared
/// JpegSanitizer; videos are kept entirely in memory as silent MJPEG AVI until
/// returned to the vault writer (no plaintext temporary video file).
/// </summary>
public sealed class WindowsCameraWindow : Window
{
    private const int PreviewIntervalMs = 66;
    private const int VideoFrameIntervalMs = 100;
    private const float VideoFps = 10f;
    private const int DesktopMaxVideoBytes = 64 * 1024 * 1024;
    private const int VideoContainerOverheadMargin = 64 * 1024;

    private readonly CameraCaptureOptions _options;
    private readonly TaskCompletionSource<CameraCaptureResult?> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Localization L = Localization.Current;

    private readonly ComboBox _cameraCombo = new();
    private readonly ComboBox _formatCombo = new();
    private readonly ComboBox _baseCombo = new();
    private readonly ComboBox _slotCombo = new();
    private readonly TextBox _maxSlotsBox = new() { Text = "1", Width = 96 };
    private readonly TextBlock _maxSlotsHint = new()
    {
        FontSize = 12,
        Foreground = UiTheme.TextTertiaryBrush,
        TextWrapping = TextWrapping.Wrap,
    };
    private readonly StackPanel _maxSlotsPanel = new() { Spacing = 8 };
    private readonly TextBlock _statusText = new()
    {
        TextWrapping = TextWrapping.Wrap,
        FontSize = 13,
        Foreground = UiTheme.TextSecondaryBrush,
        TextAlignment = TextAlignment.Center,
    };
    private readonly Image _previewImage = new() { Stretch = Stretch.Uniform };
    private readonly Border _focusReticle = new()
    {
        Width = 64,
        Height = 64,
        CornerRadius = new CornerRadius(10),
        BorderBrush = UiTheme.WhiteBrush,
        BorderThickness = new Thickness(1.5),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false,
        IsVisible = false,
    };
    private readonly Button _modeButton = new();
    private readonly ShutterButton _captureButton = new();
    private readonly Button _focusButton = new();
    private readonly Button _stopButton = new();
    private readonly Button _closeButton = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(PreviewIntervalMs) };
    private readonly DispatcherTimer _focusReticleTimer = new() { Interval = TimeSpan.FromMilliseconds(850) };

    private string[] _deviceNames = Array.Empty<string>();
    private UsbCamera.VideoFormat[] _formatOptions = Array.Empty<UsbCamera.VideoFormat>();
    private int[] _baseIndices = Array.Empty<int>();
    private int[] _slotIndices = Array.Empty<int>();
    private bool _suppressSelection;
    private UsbCamera? _camera;
    private WriteableBitmap? _previewBitmap;
    private byte[]? _bgraScratch;
    private int _frameWidth;
    private int _frameHeight;
    private CameraCaptureMode _mode;
    private bool _recording;
    private NonClosingMemoryStream? _recordingStream;
    private AviWriter? _recordingWriter;
    private Stopwatch? _recordingStopwatch;
    private long _lastVideoFrameMs;
    private int _lastRecordingSecond = -1;
    private int _recordedFrames;
    private long _recordMaxBytes;
    private int _recordBaseIndex;
    private int _recordStartSlot;
    private int _recordMaxSlots;
    private bool _completed;
    private bool _initialized;
    private bool _closed;

    public WindowsCameraWindow(CameraCaptureOptions options, WindowIcon? icon)
    {
        _options = options;
        _mode = options.InitialMode;
        Title = L.DesktopCameraTitle;
        Icon = icon;
        Width = 1120;
        Height = 740;
        MinWidth = 960;
        MinHeight = 640;
        Background = UiTheme.CanvasBrush;
        Foreground = UiTheme.TextPrimaryBrush;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Content = BuildContent();
        _timer.Tick += OnTimerTick;
        _focusReticleTimer.Tick += (_, _) =>
        {
            _focusReticleTimer.Stop();
            _focusReticle.IsVisible = false;
        };
        Deactivated += (_, _) =>
        {
            if (DangerModeState.IsEnabled)
            {
                CancelAndClose();
            }
        };
    }

    public Task<CameraCaptureResult?> Result => _completion.Task;

    private Control BuildContent()
    {
        var root = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("64,*"),
            Background = UiTheme.CanvasBrush,
        };

        var rail = BuildCameraRail();
        Grid.SetColumn(rail, 0);
        root.Children.Add(rail);

        var layout = new Grid
        {
            Margin = new Thickness(16),
            ColumnDefinitions = new ColumnDefinitions("*,320"),
            ColumnSpacing = 16,
        };
        Grid.SetColumn(layout, 1);
        root.Children.Add(layout);

        // Preview and bottom capture controls.
        var left = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        var previewGrid = new Grid();
        previewGrid.Children.Add(_previewImage);
        previewGrid.Children.Add(_focusReticle);
        var previewBorder = new Border
        {
            Background = UiTheme.CameraBackdropBrush,
            CornerRadius = new CornerRadius(18),
            ClipToBounds = true,
            Child = previewGrid,
        };
        Grid.SetRow(previewBorder, 0);
        left.Children.Add(previewBorder);

        var controlArea = new StackPanel
        {
            Spacing = 12,
            Margin = new Thickness(0, 12, 0, 0),
        };
        _statusText.Text = L.DesktopCameraStarting;
        controlArea.Children.Add(_statusText);

        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Spacing = 24,
        };

        _focusButton.Classes.Add("icon");
        _focusButton.Width = 52;
        _focusButton.Height = 52;
        _focusButton.CornerRadius = new CornerRadius(26);
        _focusButton.Content = UiTheme.CreateLineIcon(UiTheme.IconFocusPath, UiTheme.TextPrimaryBrush, 22);
        _focusButton.Click += (_, _) => FocusCamera();
        ToolTip.SetTip(_focusButton, L.CameraFocusButton);
        controls.Children.Add(_focusButton);

        _captureButton.Width = 84;
        _captureButton.Height = 84;
        _captureButton.Clicked += (_, _) => OnCaptureClicked();
        controls.Children.Add(_captureButton);

        _stopButton.Content = L.CameraStopButton;
        _stopButton.Classes.Add("danger");
        _stopButton.Classes.Add("small");
        _stopButton.VerticalAlignment = VerticalAlignment.Center;
        _stopButton.Margin = new Thickness(0, 0, 0, 0);
        _stopButton.Click += (_, _) => StopRecording(limitReached: false);
        var stopHost = new Border
        {
            Width = 96,
            Child = _stopButton,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        controls.Children.Add(stopHost);
        controlArea.Children.Add(controls);
        Grid.SetRow(controlArea, 1);
        left.Children.Add(controlArea);
        Grid.SetColumn(left, 0);
        layout.Children.Add(left);

        var sidePanel = BuildCameraSidePanel();
        Grid.SetColumn(sidePanel, 1);
        layout.Children.Add(sidePanel);

        InitializeTargets();
        UpdateModeUi();
        return root;
    }

    private Control BuildCameraRail()
    {
        var rail = new Border
        {
            Background = UiTheme.SurfaceBrush,
            BorderBrush = UiTheme.DividerBrush,
            BorderThickness = new Thickness(0, 0, 1, 0),
        };

        var content = new Grid
        {
            Margin = new Thickness(8, 16, 8, 12),
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            RowSpacing = 8,
        };

        var mark = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(10),
            Background = UiTheme.AccentSurfaceBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock
            {
                Text = "S",
                FontSize = 18,
                FontWeight = FontWeight.SemiBold,
                Foreground = UiTheme.AccentTextBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        Grid.SetRow(mark, 0);
        content.Children.Add(mark);

        var nav = new StackPanel { Spacing = 6, Margin = new Thickness(0, 12, 0, 0) };
        var vaultButton = new Button
        {
            Width = 48,
            Height = 48,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(12),
            HorizontalAlignment = HorizontalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
            Content = UiTheme.CreateLineIcon(UiTheme.IconVaultPath, UiTheme.TextSecondaryBrush, 20),
        };
        ToolTip.SetTip(vaultButton, L.NavVault);
        vaultButton.Click += (_, _) => CancelAndClose();
        nav.Children.Add(vaultButton);

        var cameraButton = new Button
        {
            Width = 48,
            Height = 48,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(12),
            HorizontalAlignment = HorizontalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = UiTheme.AccentSurfaceBrush,
            Content = UiTheme.CreateLineIcon(UiTheme.IconCameraPath, UiTheme.AccentTextBrush, 20),
        };
        ToolTip.SetTip(cameraButton, L.NavCamera);
        nav.Children.Add(cameraButton);
        Grid.SetRow(nav, 1);
        content.Children.Add(nav);

        var closeRailButton = new Button
        {
            Width = 48,
            Height = 48,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(12),
            HorizontalAlignment = HorizontalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
            Content = UiTheme.CreateLineIcon(UiTheme.IconClosePath, UiTheme.TextSecondaryBrush, 18),
        };
        ToolTip.SetTip(closeRailButton, L.CloseButton);
        closeRailButton.Click += (_, _) => CancelAndClose();
        Grid.SetRow(closeRailButton, 2);
        content.Children.Add(closeRailButton);

        rail.Child = content;
        return rail;
    }

    private Control BuildCameraSidePanel()
    {
        var panel = new StackPanel { Spacing = 16 };

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var titles = new StackPanel { Spacing = 4 };
        titles.Children.Add(new TextBlock
        {
            Text = L.NavCamera,
            FontSize = 20,
            FontWeight = FontWeight.SemiBold,
        });
        titles.Children.Add(Caption(L.DesktopCameraTitle));
        Grid.SetColumn(titles, 0);
        header.Children.Add(titles);

        _closeButton.Classes.Add("icon");
        _closeButton.Width = 40;
        _closeButton.Height = 40;
        _closeButton.CornerRadius = new CornerRadius(20);
        _closeButton.Content = UiTheme.CreateLineIcon(UiTheme.IconClosePath, UiTheme.TextSecondaryBrush, 18);
        ToolTip.SetTip(_closeButton, L.CloseButton);
        _closeButton.Click += (_, _) => CancelAndClose();
        Grid.SetColumn(_closeButton, 1);
        header.Children.Add(_closeButton);
        panel.Children.Add(header);
        panel.Children.Add(Divider());

        panel.Children.Add(SectionLabel(L.DesktopCameraCaptureSection));
        _modeButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        _modeButton.Click += (_, _) => ToggleMode();
        panel.Children.Add(_modeButton);

        if (!_options.HideTargetSelectors)
        {
            panel.Children.Add(SectionLabel(L.DesktopCameraTargetSection));
            _baseCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
            _baseCombo.SelectionChanged += OnTargetSelectionChanged;
            panel.Children.Add(Field(L.DesktopCameraTargetBaseLabel, _baseCombo));

            _slotCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
            _slotCombo.SelectionChanged += OnTargetSelectionChanged;
            panel.Children.Add(Field(L.DesktopCameraStartSlotLabel, _slotCombo));
        }

        _maxSlotsPanel.Children.Add(Caption(L.DesktopCameraMaxSlotsLabel));
        _maxSlotsBox.HorizontalAlignment = HorizontalAlignment.Left;
        _maxSlotsPanel.Children.Add(_maxSlotsBox);
        _maxSlotsPanel.Children.Add(_maxSlotsHint);
        panel.Children.Add(_maxSlotsPanel);

        panel.Children.Add(Divider());
        panel.Children.Add(SectionLabel(L.DesktopCameraDeviceSection));

        _cameraCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
        _cameraCombo.SelectionChanged += OnCameraSelectionChanged;
        panel.Children.Add(Field(L.DesktopCameraDeviceLabel, _cameraCombo));

        _formatCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
        _formatCombo.SelectionChanged += OnFormatSelectionChanged;
        panel.Children.Add(Field(L.DesktopCameraFormatLabel, _formatCombo));

        panel.Children.Add(new TextBlock
        {
            Text = L.DesktopCameraVideoFormatNote,
            FontSize = 12,
            Foreground = UiTheme.TextTertiaryBrush,
            TextWrapping = TextWrapping.Wrap,
        });

        var border = new Border
        {
            Background = UiTheme.SurfaceBrush,
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(20),
            Child = new ScrollViewer
            {
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                Content = panel,
            },
        };
        return border;
    }

    private static TextBlock Caption(string text)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = 12,
            Foreground = UiTheme.TextTertiaryBrush,
            TextWrapping = TextWrapping.Wrap,
        };
        return block;
    }

    private static TextBlock SectionLabel(string text)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiTheme.TextPrimaryBrush,
        };
        return block;
    }

    private static Control Divider()
        => new Border
        {
            Height = 1,
            Background = UiTheme.DividerBrush,
        };

    private static Control Field(string label, Control input)
    {
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(Caption(label));
        stack.Children.Add(input);
        return stack;
    }

    private void InitializeTargets()
    {
        _baseIndices = _options.LockBase
            ? new[] { _options.InitialBaseIndex }
            : Enumerable.Range(0, _options.BaseCount).ToArray();
        _suppressSelection = true;
        _baseCombo.ItemsSource = _baseIndices.Select(index => $"Base {index:00}").ToArray();
        _baseCombo.SelectedIndex = Array.IndexOf(_baseIndices, _options.InitialBaseIndex) is var basePos and >= 0
            ? basePos
            : 0;
        _baseCombo.IsEnabled = !_options.LockBase;

        _slotIndices = _options.AllowedSlotIndices is { Count: > 0 } allowed
            ? allowed.Distinct().OrderBy(index => index).ToArray()
            : Enumerable.Range(0, _options.SlotsPerBase).ToArray();
        _slotCombo.ItemsSource = _slotIndices.Select(index => $"Slot {index:00}").ToArray();
        var slotPos = Array.IndexOf(_slotIndices, _options.InitialSlotIndex);
        _slotCombo.SelectedIndex = slotPos >= 0 ? slotPos : (_slotIndices.Length > 0 ? 0 : -1);
        _slotCombo.IsEnabled = _slotIndices.Length > 0;
        _suppressSelection = false;
        UpdateMaxSlotsHint();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        LoadCameras();
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        Cleanup();
        _completion.TrySetResult(null);
        base.OnClosed(e);
    }

    private void Complete(CameraCaptureResult result)
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        _completion.TrySetResult(result);
        Close();
    }

    private void CancelAndClose()
    {
        if (_closed)
        {
            return;
        }

        Close();
    }

    private void LoadCameras()
    {
        try
        {
            _deviceNames = UsbCamera.FindDevices() ?? Array.Empty<string>();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Camera enumeration failed: {ex.Message}");
            _deviceNames = Array.Empty<string>();
        }

        _suppressSelection = true;
        if (_deviceNames.Length == 0)
        {
            _cameraCombo.ItemsSource = new[] { L.DesktopCameraNoCamera };
            _cameraCombo.SelectedIndex = 0;
            _cameraCombo.IsEnabled = false;
            _formatCombo.ItemsSource = Array.Empty<string>();
            _formatCombo.IsEnabled = false;
            _captureButton.IsEnabled = false;
            _suppressSelection = false;
            _statusText.Text = L.DesktopCameraNoCamera;
            return;
        }

        _cameraCombo.ItemsSource = _deviceNames
            .Select((name, index) => $"{index + 1}: {name}")
            .ToArray();
        _cameraCombo.SelectedIndex = 0;
        _cameraCombo.IsEnabled = true;
        _formatCombo.IsEnabled = true;
        _suppressSelection = false;
        LoadFormatsForSelectedCamera();
        StartSelectedCamera();
    }

    private void OnCameraSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || _recording || _closed || _deviceNames.Length == 0)
        {
            return;
        }

        LoadFormatsForSelectedCamera();
        StartSelectedCamera();
    }

    private void OnFormatSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || _recording || _closed || _deviceNames.Length == 0)
        {
            return;
        }

        StartSelectedCamera();
    }

    private void LoadFormatsForSelectedCamera()
    {
        _suppressSelection = true;
        try
        {
            var cameraIndex = _cameraCombo.SelectedIndex;
            if (cameraIndex < 0 || cameraIndex >= _deviceNames.Length)
            {
                _formatOptions = Array.Empty<UsbCamera.VideoFormat>();
            }
            else
            {
                UsbCamera.VideoFormat[] rawFormats;
                try
                {
                    rawFormats = UsbCamera.GetVideoFormat(cameraIndex) ?? Array.Empty<UsbCamera.VideoFormat>();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Camera format enumeration failed: {ex.Message}");
                    rawFormats = Array.Empty<UsbCamera.VideoFormat>();
                }

                var filtered = rawFormats
                    .Where(IsUsableFormat)
                    .GroupBy(FormatKey, StringComparer.Ordinal)
                    .Select(group => group.First())
                    .OrderByDescending(FormatScore)
                    .Take(16)
                    .ToList();
                if (filtered.Count == 0)
                {
                    filtered.Add(UsbCamera.VideoFormat.Default);
                }

                _formatOptions = filtered.ToArray();
            }
        }
        finally
        {
            _formatCombo.ItemsSource = _formatOptions.Select(FormatLabel).ToArray();
            _formatCombo.SelectedIndex = _formatOptions.Length > 0 ? 0 : -1;
            _suppressSelection = false;
        }
    }

    private static bool IsUsableFormat(UsbCamera.VideoFormat format)
    {
        if (ReferenceEquals(format, UsbCamera.VideoFormat.Default))
        {
            return true;
        }

        var subType = format.SubType ?? string.Empty;
        if (subType.Contains("Y800", StringComparison.OrdinalIgnoreCase) ||
            subType.Contains("Y16", StringComparison.OrdinalIgnoreCase) ||
            subType.Equals("Y8", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return CameraFrameCodec.IsValidDimensions(format.Size.Width, format.Size.Height);
    }

    private static int FormatScore(UsbCamera.VideoFormat format)
    {
        if (ReferenceEquals(format, UsbCamera.VideoFormat.Default))
        {
            return -1;
        }

        var score = 0;
        var width = format.Size.Width;
        var height = format.Size.Height;
        if (width <= 1280 && height <= 720)
        {
            score += 1000;
        }
        else if (width <= 1920 && height <= 1080)
        {
            score += 500;
        }

        if (width >= 640 && height >= 480)
        {
            score += 200;
        }

        score += Math.Min(format.Fps, 30);
        if ((format.SubType ?? string.Empty).Contains("MJPG", StringComparison.OrdinalIgnoreCase))
        {
            score += 50;
        }

        return score;
    }

    private static string FormatKey(UsbCamera.VideoFormat format)
        => ReferenceEquals(format, UsbCamera.VideoFormat.Default)
            ? "default"
            : $"{format.Size.Width}x{format.Size.Height}:{format.SubType}:{format.Fps}";

    private string FormatLabel(UsbCamera.VideoFormat format)
    {
        if (ReferenceEquals(format, UsbCamera.VideoFormat.Default))
        {
            return L.DesktopCameraDefaultFormat;
        }

        return $"{format.Size.Width}x{format.Size.Height} {format.SubType} {format.Fps}fps";
    }

    private void StartSelectedCamera()
    {
        StopCamera();
        if (_closed || _recording)
        {
            return;
        }

        var cameraIndex = _cameraCombo.SelectedIndex;
        var formatIndex = _formatCombo.SelectedIndex;
        if (cameraIndex < 0 || cameraIndex >= _deviceNames.Length ||
            formatIndex < 0 || formatIndex >= _formatOptions.Length)
        {
            _captureButton.IsEnabled = false;
            _statusText.Text = L.DesktopCameraNoCamera;
            return;
        }

        try
        {
            _statusText.Text = L.DesktopCameraStarting;
            _captureButton.IsEnabled = false;
            var camera = new UsbCamera(cameraIndex, _formatOptions[formatIndex]);
            var width = camera.Size.Width;
            var height = camera.Size.Height;
            if (!CameraFrameCodec.IsValidDimensions(width, height))
            {
                camera.Release();
                throw new InvalidOperationException("Camera returned an invalid or unsupported frame size.");
            }

            camera.Start?.Invoke();
            _camera = camera;
            _frameWidth = width;
            _frameHeight = height;
            _bgraScratch = new byte[checked(width * height * 4)];
            _previewBitmap = new WriteableBitmap(
                new PixelSize(width, height),
                new Vector(96, 96),
                PixelFormat.Bgra8888,
                AlphaFormat.Opaque);
            _previewImage.Source = _previewBitmap;
            _captureButton.IsEnabled = true;
            _statusText.Text = L.DesktopCameraReady;
            _lastRecordingSecond = -1;
            UpdateModeUi();
            _timer.Start();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Camera start failed: {ex.Message}");
            StopCamera();
            UpdateModeUi();
            _captureButton.IsEnabled = false;
            _statusText.Text = _deviceNames.Length == 0
                ? L.DesktopCameraNoCamera
                : L.DesktopCameraOpenFailed;
        }
    }

    private void StopCamera()
    {
        _timer.Stop();
        var camera = _camera;
        _camera = null;
        if (camera is not null)
        {
            try
            {
                camera.Stop?.Invoke();
            }
            catch
            {
                // Best-effort DirectShow stop while switching cameras or closing.
            }

            try
            {
                camera.Release();
            }
            catch
            {
                // Best-effort COM graph release.
            }
        }

        _previewImage.Source = null;
        _previewBitmap?.Dispose();
        _previewBitmap = null;
        _bgraScratch = null;
        _frameWidth = 0;
        _frameHeight = 0;
    }

    private void OnTargetSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || _recording)
        {
            return;
        }

        UpdateModeUi();
    }

    private void ToggleMode()
    {
        if (_recording)
        {
            return;
        }

        _mode = _mode == CameraCaptureMode.Photo
            ? CameraCaptureMode.Video
            : CameraCaptureMode.Photo;
        UpdateModeUi();
    }

    private void UpdateModeUi()
    {
        var isVideo = _mode == CameraCaptureMode.Video;
        _maxSlotsPanel.IsVisible = isVideo;
        _modeButton.Content = isVideo
            ? L.DesktopCameraSwitchToPhoto
            : L.DesktopCameraSwitchToVideo;
        _captureButton.IsVideoMode = isVideo;
        _captureButton.IsRecording = _recording;
        ToolTip.SetTip(_captureButton, isVideo ? L.CameraRecordButton : L.CameraCaptureButton);
        _stopButton.IsVisible = _recording;
        _cameraCombo.IsEnabled = !_recording && _deviceNames.Length > 1;
        _formatCombo.IsEnabled = !_recording && _formatOptions.Length > 0;
        _baseCombo.IsEnabled = !_recording && !_options.LockBase;
        _slotCombo.IsEnabled = !_recording && _slotIndices.Length > 0;
        _modeButton.IsEnabled = !_recording;
        _maxSlotsBox.IsEnabled = !_recording;
        _focusButton.IsEnabled = _camera is not null && !_recording;
        _closeButton.IsEnabled = true;
        if (_camera is null)
        {
            _captureButton.IsEnabled = false;
        }
        else
        {
            _captureButton.IsEnabled = !_recording;
        }

        if (isVideo)
        {
            UpdateMaxSlotsHint();
        }
    }

    private void FocusCamera()
    {
        _focusReticle.IsVisible = true;
        _focusReticleTimer.Stop();
        _focusReticleTimer.Start();
        var camera = _camera;
        if (camera is null)
        {
            return;
        }

        try
        {
            var focus = camera.Properties[DirectShow.CameraControlProperty.Focus];
            if (focus.Available && focus.CanAuto)
            {
                focus.SetValue(DirectShow.CameraControlFlags.Auto, 0);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Desktop camera focus failed: {ex.Message}");
        }
    }

    private int GetSelectedBaseIndex()
        => _baseCombo.SelectedIndex >= 0 && _baseCombo.SelectedIndex < _baseIndices.Length
            ? _baseIndices[_baseCombo.SelectedIndex]
            : _options.InitialBaseIndex;

    private int GetSelectedSlotIndex()
        => _slotCombo.SelectedIndex >= 0 && _slotCombo.SelectedIndex < _slotIndices.Length
            ? _slotIndices[_slotCombo.SelectedIndex]
            : _options.InitialSlotIndex;

    private int GetMaxAllowedSlots(int slotIndex)
    {
        if (_options.LockBase && _slotIndices.Length > 0)
        {
            return _slotIndices.Length;
        }

        return Math.Max(1, _options.SlotsPerBase - Math.Clamp(slotIndex, 0, Math.Max(0, _options.SlotsPerBase - 1)));
    }

    private void UpdateMaxSlotsHint()
    {
        var max = GetMaxAllowedSlots(GetSelectedSlotIndex());
        _maxSlotsHint.Text = L.DesktopCameraMaxSlotsHint(max);
        if (int.TryParse(_maxSlotsBox.Text?.Trim(), out var parsed) && parsed >= 1 && parsed <= max)
        {
            return;
        }

        _maxSlotsBox.Text = Math.Min(4, max).ToString();
    }

    private byte[]? TryGrabFrame()
    {
        var camera = _camera;
        if (camera is null || _frameWidth <= 0 || _frameHeight <= 0)
        {
            return null;
        }

        try
        {
            if (!camera.IsReady)
            {
                return null;
            }

            var frameObject = camera.GetBitmap?.Invoke();
            if (frameObject is not byte[] frame || !CameraFrameCodec.HasExpectedLength(frame, _frameWidth, _frameHeight))
            {
                if (frameObject is byte[] unused)
                {
                    CryptographicOperations.ZeroMemory(unused);
                }

                return null;
            }

            return frame;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Camera frame read failed: {ex.Message}");
            return null;
        }
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        if (_closed)
        {
            return;
        }

        if (_recording)
        {
            RecordVideoFrameIfDue();
            if (_closed || !_recording)
            {
                return;
            }
        }

        UpdatePreview();
    }

    private void UpdatePreview()
    {
        var bitmap = _previewBitmap;
        var scratch = _bgraScratch;
        if (bitmap is null || scratch is null)
        {
            return;
        }

        var frame = TryGrabFrame();
        if (frame is null)
        {
            return;
        }

        try
        {
            CameraFrameCodec.CopyToWriteableBitmap(frame, _frameWidth, _frameHeight, scratch, bitmap);
            _previewImage.InvalidateVisual();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Camera preview update failed: {ex.Message}");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(frame);
        }
    }

    private void OnCaptureClicked()
    {
        if (_recording || _closed)
        {
            return;
        }

        if (_camera is null)
        {
            _statusText.Text = L.DesktopCameraNoCamera;
            return;
        }

        if (_slotIndices.Length == 0)
        {
            _statusText.Text = L.DesktopCameraNoFreeSlot;
            return;
        }

        if (_mode == CameraCaptureMode.Video)
        {
            StartRecording();
            return;
        }

        CapturePhoto();
    }

    private void CapturePhoto()
    {
        var raw = TryGrabFrame();
        if (raw is null)
        {
            _statusText.Text = L.DesktopCameraFrameNotReady;
            return;
        }

        byte[]? jpeg = null;
        byte[]? sanitized = null;
        try
        {
            jpeg = CameraFrameCodec.EncodeJpeg(raw, _frameWidth, _frameHeight, 90);
            if (jpeg is null || jpeg.Length == 0)
            {
                _statusText.Text = L.DesktopCameraJpegFailed;
                return;
            }

            sanitized = JpegSanitizer.Sanitize(jpeg);
            if (sanitized.Length == 0)
            {
                _statusText.Text = L.DesktopCameraJpegFailed;
                return;
            }

            var result = new CameraCaptureResult(
                sanitized,
                CameraCaptureMode.Photo,
                GetSelectedBaseIndex(),
                GetSelectedSlotIndex(),
                MaxSlots: 0);
            sanitized = null; // ownership transferred to the vault writer
            Complete(result);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Desktop photo capture failed: {ex.Message}");
            _statusText.Text = L.DesktopCameraJpegFailed;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
            if (jpeg is not null)
            {
                CryptographicOperations.ZeroMemory(jpeg);
            }

            if (sanitized is not null)
            {
                CryptographicOperations.ZeroMemory(sanitized);
            }
        }
    }

    private void StartRecording()
    {
        var slotIndex = GetSelectedSlotIndex();
        var maxAllowed = GetMaxAllowedSlots(slotIndex);
        if (!int.TryParse(_maxSlotsBox.Text?.Trim(), out var maxSlots) ||
            maxSlots < 1 ||
            maxSlots > maxAllowed)
        {
            _statusText.Text = L.DesktopCameraVideoMaxSlotsInvalid(maxAllowed);
            return;
        }

        var probeFrame = TryGrabFrame();
        if (probeFrame is null)
        {
            _statusText.Text = L.DesktopCameraFrameNotReady;
            return;
        }

        CryptographicOperations.ZeroMemory(probeFrame);

        var maxBytes = Math.Min(
            (long)DesktopMaxVideoBytes,
            MediaSlotSizing.GetMaxMediaBytes(maxSlots, _options.SlotBodySize));
        if (maxBytes <= VideoContainerOverheadMargin)
        {
            _statusText.Text = L.DesktopCameraRecordingBudgetTooSmall;
            return;
        }

        try
        {
            var stream = new NonClosingMemoryStream();
            AviWriter? writer = null;
            try
            {
                writer = new AviWriter(stream, "MJPG", _frameWidth, _frameHeight, VideoFps);
            }
            catch
            {
                stream.CloseUnderlying();
                throw;
            }

            _recordingStream = stream;
            _recordingWriter = writer;
            _recordingStopwatch = Stopwatch.StartNew();
            _lastVideoFrameMs = 0;
            _lastRecordingSecond = -1;
            _recordedFrames = 0;
            _recordMaxBytes = maxBytes;
            _recordBaseIndex = GetSelectedBaseIndex();
            _recordStartSlot = slotIndex;
            _recordMaxSlots = maxSlots;
            _recording = true;
            UpdateModeUi();
            _statusText.Text = L.CameraRecordingStatus(0);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Desktop video start failed: {ex.Message}");
            CleanupRecording();
            _statusText.Text = L.DesktopCameraRecordingFailed;
        }
    }

    private void RecordVideoFrameIfDue()
    {
        var stopwatch = _recordingStopwatch;
        var stream = _recordingStream;
        var writer = _recordingWriter;
        if (!_recording || stopwatch is null || stream is null || writer is null)
        {
            return;
        }

        if (stopwatch.ElapsedMilliseconds - _lastVideoFrameMs >= VideoFrameIntervalMs)
        {
            _lastVideoFrameMs = stopwatch.ElapsedMilliseconds;
            var raw = TryGrabFrame();
            if (raw is not null)
            {
                byte[]? jpeg = null;
                try
                {
                    jpeg = CameraFrameCodec.EncodeJpeg(raw, _frameWidth, _frameHeight, 70);
                    if (jpeg is { Length: > 0 })
                    {
                        // Uphold the same JPEG metadata-clean invariant as photo
                        // capture before a frame enters the AVI container.
                        var sanitizedFrame = JpegSanitizer.Sanitize(jpeg);
                        CryptographicOperations.ZeroMemory(jpeg);
                        jpeg = sanitizedFrame;
                        if (jpeg.Length == 0)
                        {
                            throw new InvalidOperationException("Sanitized video frame is empty.");
                        }

                        if (stream.Length + jpeg.Length + VideoContainerOverheadMargin > _recordMaxBytes)
                        {
                            StopRecording(limitReached: true);
                            return;
                        }

                        writer.AddImage(jpeg);
                        _recordedFrames++;
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Desktop video frame encode failed: {ex.Message}");
                    StopRecording(limitReached: false, failed: true);
                    return;
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(raw);
                    if (jpeg is not null)
                    {
                        CryptographicOperations.ZeroMemory(jpeg);
                    }
                }
            }
        }

        var seconds = (int)stopwatch.Elapsed.TotalSeconds;
        if (seconds != _lastRecordingSecond)
        {
            _lastRecordingSecond = seconds;
            _statusText.Text = L.CameraRecordingStatus(seconds);
        }
    }

    private void StopRecording(bool limitReached, bool failed = false)
    {
        if (!_recording)
        {
            return;
        }

        _recording = false;
        var stream = _recordingStream;
        var writer = _recordingWriter;
        var frames = _recordedFrames;
        var maxBytes = _recordMaxBytes;
        var baseIndex = _recordBaseIndex;
        var startSlot = _recordStartSlot;
        var maxSlots = _recordMaxSlots;
        _recordingStopwatch?.Stop();
        _recordingStopwatch = null;
        _recordingStream = null;
        _recordingWriter = null;
        _recordedFrames = 0;

        byte[]? data = null;
        var error = failed;
        try
        {
            if (writer is not null)
            {
                writer.Close();
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Desktop video finalize failed: {ex.Message}");
            error = true;
        }

        try
        {
            if (!error && stream is not null && frames > 0)
            {
                data = stream.ToArray();
                if (data.Length == 0 || data.Length > maxBytes)
                {
                    error = true;
                    CryptographicOperations.ZeroMemory(data);
                    data = null;
                }
            }
            else if (!error)
            {
                error = true;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Desktop video copy failed: {ex.Message}");
            error = true;
        }
        finally
        {
            if (stream is not null)
            {
                try
                {
                    if (stream.TryGetBuffer(out var segment) && segment.Array is not null)
                    {
                        CryptographicOperations.ZeroMemory(segment.Array.AsSpan(segment.Offset, (int)stream.Length));
                    }
                }
                catch
                {
                    // Best-effort zeroing of the in-memory AVI buffer.
                }

                stream.CloseUnderlying();
            }
        }

        if (error || data is null)
        {
            if (data is not null)
            {
                CryptographicOperations.ZeroMemory(data);
            }

            _statusText.Text = L.DesktopCameraRecordingFailed;
            UpdateModeUi();
            return;
        }

        if (limitReached)
        {
            _statusText.Text = L.DesktopCameraRecordingLimitReached;
        }

        Complete(new CameraCaptureResult(
            data,
            CameraCaptureMode.Video,
            baseIndex,
            startSlot,
            maxSlots,
            ShardSlotCandidates: null));
    }

    private void CleanupRecording()
    {
        _recording = false;
        var stream = _recordingStream;
        var writer = _recordingWriter;
        _recordingStream = null;
        _recordingWriter = null;
        _recordingStopwatch?.Stop();
        _recordingStopwatch = null;
        _recordedFrames = 0;
        if (writer is not null)
        {
            try
            {
                writer.Close();
            }
            catch
            {
                // Best-effort AVI finalize during window teardown.
            }
        }

        if (stream is not null)
        {
            try
            {
                if (stream.TryGetBuffer(out var segment) && segment.Array is not null)
                {
                    CryptographicOperations.ZeroMemory(segment.Array.AsSpan(segment.Offset, (int)stream.Length));
                }
            }
            catch
            {
                // Best-effort zeroing.
            }

            stream.CloseUnderlying();
        }
    }

    private void Cleanup()
    {
        _timer.Stop();
        _focusReticleTimer.Stop();
        CleanupRecording();
        StopCamera();
        if (_bgraScratch is not null)
        {
            CryptographicOperations.ZeroMemory(_bgraScratch);
            _bgraScratch = null;
        }
    }

}
