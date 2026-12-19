// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.App;
using AndroidX.Camera.Core;
using AndroidX.Camera.Lifecycle;
using AndroidX.Camera.Video;
using AndroidX.Camera.View;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using AndroidX.Core.Util;
using ShotNoTrack.Core;
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

[Activity(
    Label = "Shot No Track Camera",
    Theme = "@style/MyTheme.NoActionBar",
    Exported = false,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize)]
public class CameraActivity : AppCompatActivity
{
    public const string ExtraBaseCount = "shotnotrack.camera.base_count";
    public const string ExtraSlotsPerBase = "shotnotrack.camera.slots_per_base";
    public const string ExtraSlotBodySize = "shotnotrack.camera.slot_body_size";
    public const string ExtraBaseIndex = "shotnotrack.camera.base_index";
    public const string ExtraSlotIndex = "shotnotrack.camera.slot_index";
    public const string ExtraInitialVideoMode = "shotnotrack.camera.initial_video_mode";

    private const int CameraPermissionRequest = 1001;
    private const long MaxVideoBytesCap = 256L * 1024 * 1024;
    private const long MaxVideoDurationMillis = 10 * 60 * 1000;
    private const double NearLimitBytesFraction = 0.85;
    private const long NearLimitTimeRemainingMillis = 30_000;

    private FrameLayout? _root;
    private PreviewView? _previewView;
    private Spinner? _baseSpinner;
    private Spinner? _slotSpinner;
    private Button? _focusButton;
    private Button? _modeButton;
    private Button? _captureButton;
    private TextView? _statusText;
    private ImageCapture? _imageCapture;
    private VideoCapture? _videoCapture;
    private Recorder? _recorder;
    private Preview? _preview;
    private CameraSelector? _cameraSelector;
    private ProcessCameraProvider? _cameraProvider;
    private ICameraControl? _cameraControl;
    private TextView? _focusIndicator;
    private Recording? _recording;
    private Handler? _recordingTimerHandler;
    private string? _tempVideoPath;
    private bool _videoMode;
    private bool _capturing;
    private bool _recordingInProgress;
    private bool _stoppingRecording;
    private bool _finalizing;
    private bool _nearLimitWarning;
    private bool _nearLimitToastShown;
    private bool _overflowPickerEnabled;
    private bool _overflowPromptVisible;
    private bool _discardRecording;
    private bool _destroyed;
    private long _recordingStartedAtMs;
    private long _maxVideoBytes = MaxVideoBytesCap;
    private long _recordingFileSizeLimit = MaxVideoBytesCap;
    private int _slotsPerBase = 1;
    private int _slotBodySize = 2 * 1024 * 1024;
    private int _pendingBaseIndex;
    private int _pendingSlotIndex;
    private int _pendingMaxSlots;
    private readonly List<int> _confirmedShardSlots = new();
    private byte[]? _pendingOverflowBytes;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        Title = Localization.Current.CameraTitle;
        Window?.SetFlags(WindowManagerFlags.Secure, WindowManagerFlags.Secure);
        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);

        var intent = Intent;
        var baseCount = Math.Clamp(intent?.GetIntExtra(ExtraBaseCount, 1) ?? 1, 1, 32);
        var slotsPerBase = Math.Clamp(intent?.GetIntExtra(ExtraSlotsPerBase, 1) ?? 1, 1, 128);
        const int fallbackSlotBodySize = 2 * 1024 * 1024;
        var slotBodySize = Math.Clamp(
            intent?.GetIntExtra(ExtraSlotBodySize, fallbackSlotBodySize) ?? fallbackSlotBodySize,
            VaultLayout.MinSlotBodySize,
            VaultLayout.MaxSlotBodySize);
        _slotsPerBase = slotsPerBase;
        _slotBodySize = slotBodySize;
        var initialBase = Math.Clamp(intent?.GetIntExtra(ExtraBaseIndex, 0) ?? 0, 0, baseCount - 1);
        var initialSlot = Math.Clamp(intent?.GetIntExtra(ExtraSlotIndex, 0) ?? 0, 0, slotsPerBase - 1);
        _videoMode = intent?.GetBooleanExtra(ExtraInitialVideoMode, false) ?? false;
        _maxVideoBytes = Math.Min(
            MaxVideoBytesCap,
            Math.Max(1L, (long)slotBodySize * slotsPerBase));

        var root = new FrameLayout(this);
        _root = root;

        _previewView = new PreviewView(this);
        _previewView.Touch += OnPreviewTouch;
        root.AddView(
            _previewView,
            new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.MatchParent));

        var topPanel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        topPanel.SetBackgroundColor(Color.ParseColor("#99000000"));
        topPanel.SetPadding(Dp(12), Dp(12), Dp(12), Dp(8));

        var selectors = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        selectors.SetGravity(GravityFlags.CenterVertical);
        selectors.AddView(CreateOverlayLabel("Base"));
        _baseSpinner = CreateSpinner(
            Enumerable.Range(0, baseCount).Select(i => $"Base {i:00}").ToList(),
            initialBase);
        selectors.AddView(_baseSpinner, new LinearLayout.LayoutParams(0, Dp(44), 1f));

        var slotLabel = CreateOverlayLabel("Slot");
        slotLabel.SetPadding(Dp(12), 0, Dp(4), 0);
        selectors.AddView(slotLabel);
        _slotSpinner = CreateSpinner(
            Enumerable.Range(0, slotsPerBase).Select(i => $"Slot {i:00}").ToList(),
            initialSlot);
        selectors.AddView(_slotSpinner, new LinearLayout.LayoutParams(0, Dp(44), 1f));

        topPanel.AddView(selectors);
        var focusHint = new TextView(this)
        {
            Text = Localization.Current.CameraFocusHint,
        };
        focusHint.SetTextColor(Color.ParseColor("#D0D0D0"));
        focusHint.TextSize = 12;
        focusHint.SetPadding(0, Dp(4), 0, 0);
        topPanel.AddView(focusHint);

        var topParams = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent,
            GravityFlags.Top);
        topParams.LeftMargin = Dp(12);
        topParams.RightMargin = Dp(12);
        topParams.TopMargin = Dp(12);
        root.AddView(topPanel, topParams);

        var bottomPanel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        bottomPanel.SetGravity(GravityFlags.Center);
        _statusText = new TextView(this)
        {
            Text = string.Empty,
            Gravity = GravityFlags.Center,
        };
        _statusText.SetTextColor(Color.ParseColor("#FFFF6B6B"));
        _statusText.TextSize = 13;
        _statusText.SetPadding(0, 0, 0, Dp(6));
        _statusText.Visibility = ViewStates.Gone;
        bottomPanel.AddView(
            _statusText,
            new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent));

        var buttonRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        buttonRow.SetGravity(GravityFlags.Center);

        _focusButton = new Button(this) { Text = Localization.Current.CameraFocusButton };
        _focusButton.Click += (_, _) => FocusAtCenter();
        var focusParams = new LinearLayout.LayoutParams(0, Dp(56), 1f);
        focusParams.LeftMargin = Dp(4);
        focusParams.RightMargin = Dp(4);
        buttonRow.AddView(_focusButton, focusParams);

        _modeButton = new Button(this);
        _modeButton.Click += (_, _) => ToggleMode();
        var modeParams = new LinearLayout.LayoutParams(0, Dp(56), 1f);
        modeParams.LeftMargin = Dp(4);
        modeParams.RightMargin = Dp(4);
        buttonRow.AddView(_modeButton, modeParams);

        _captureButton = new Button(this);
        _captureButton.Click += (_, _) => OnCaptureButtonClick();
        var captureParams = new LinearLayout.LayoutParams(0, Dp(56), 1.15f);
        captureParams.LeftMargin = Dp(4);
        captureParams.RightMargin = Dp(4);
        buttonRow.AddView(_captureButton, captureParams);

        bottomPanel.AddView(
            buttonRow,
            new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent));

        var bottomParams = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent,
            GravityFlags.Bottom | GravityFlags.CenterHorizontal);
        bottomParams.LeftMargin = Dp(8);
        bottomParams.RightMargin = Dp(8);
        bottomParams.BottomMargin = Dp(40);
        root.AddView(bottomPanel, bottomParams);

        SetContentView(root);
        UpdateModeUi();

        if (ContextCompat.CheckSelfPermission(this, global::Android.Manifest.Permission.Camera) != Permission.Granted)
        {
            ActivityCompat.RequestPermissions(
                this,
                new[] { global::Android.Manifest.Permission.Camera },
                CameraPermissionRequest);
        }
        else
        {
            StartCamera();
        }
    }

    public override void OnRequestPermissionsResult(
        int requestCode,
        string[] permissions,
        Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);

        if (requestCode != CameraPermissionRequest)
        {
            return;
        }

        if (grantResults.Length > 0 && grantResults[0] == Permission.Granted)
        {
            StartCamera();
        }
        else
        {
            Toast.MakeText(this, Localization.Current.CameraPermissionDenied, ToastLength.Short)?.Show();
            SetResult(Result.Canceled);
            Finish();
        }
    }

    private TextView CreateOverlayLabel(string text)
    {
        var label = new TextView(this) { Text = text };
        label.SetTextColor(Color.White);
        label.TextSize = 14;
        label.SetPadding(0, 0, Dp(4), 0);
        return label;
    }

    private Spinner CreateSpinner(IList<string> items, int selectedIndex)
    {
        var spinner = new Spinner(this);
        var adapter = new ArrayAdapter<string>(this, Resource.Layout.camera_spinner_item, items);
        adapter.SetDropDownViewResource(Resource.Layout.camera_spinner_dropdown_item);
        spinner.Adapter = adapter;
        spinner.SetSelection(Math.Clamp(selectedIndex, 0, Math.Max(0, items.Count - 1)));
        return spinner;
    }

    private void StartCamera()
    {
        var future = ProcessCameraProvider.GetInstance(this);
        future.AddListener(
            new RunnableAction(StartCameraOnMainThread),
            ContextCompat.GetMainExecutor(this));
    }

    private void StartCameraOnMainThread()
    {
        try
        {
            // Both calls return the same singleton future; the listener is
            // invoked after it completes.
            var cameraProvider = (ProcessCameraProvider?)ProcessCameraProvider.GetInstance(this).Get()
                ?? throw new InvalidOperationException("Camera provider is unavailable.");
            _cameraProvider = cameraProvider;
            _cameraSelector = CameraSelector.DefaultBackCamera
                ?? throw new InvalidOperationException("No back camera is available.");
            var previewView = _previewView
                ?? throw new InvalidOperationException("Preview view is unavailable.");

            _preview = new Preview.Builder().Build();
            _preview.SurfaceProvider = previewView.SurfaceProvider;
            BindUseCases();
            UpdateModeUi();
        }
        catch (Exception ex)
        {
            Toast.MakeText(this, Localization.Current.CameraStartFailed(ex.Message), ToastLength.Long)?.Show();
            SetResult(Result.Canceled);
            Finish();
        }
    }

    private void BindUseCases()
    {
        var cameraProvider = _cameraProvider;
        var selector = _cameraSelector;
        var preview = _preview;
        if (cameraProvider is null || selector is null || preview is null)
        {
            return;
        }

        cameraProvider.UnbindAll();
        _imageCapture = null;
        _videoCapture = null;
        _recorder = null;
        _cameraControl = null;

        if (_videoMode)
        {
            var recorder = new Recorder.Builder()
                .SetQualitySelector(QualitySelector.From(
                    Quality.Hd,
                    FallbackStrategy.LowerQualityOrHigherThan(Quality.Sd)))
                .SetTargetVideoEncodingBitRate(MediaSlotSizing.DefaultVideoEncodingBitRate)
                .Build();
            var videoCapture = VideoCapture.WithOutput(recorder);
            _recorder = recorder;
            _videoCapture = videoCapture;
            var camera = cameraProvider.BindToLifecycle(this, selector, preview, videoCapture);
            _cameraControl = camera?.CameraControl;
        }
        else
        {
            var imageCapture = new ImageCapture.Builder()
                .SetCaptureMode(ImageCapture.CaptureModeMinimizeLatency)
                .SetTargetResolution(new global::Android.Util.Size(1280, 720))
                .SetJpegQuality(80)
                .Build();
            _imageCapture = imageCapture;
            var camera = cameraProvider.BindToLifecycle(this, selector, preview, imageCapture);
            _cameraControl = camera?.CameraControl;
        }
    }

    private void UpdateModeUi()
    {
        var localization = Localization.Current;
        var mode = _videoMode ? CameraCaptureMode.Video : CameraCaptureMode.Photo;
        if (_modeButton is not null)
        {
            _modeButton.Text = localization.CameraModeButton(mode);
            _modeButton.Enabled = !_capturing && !_finalizing;
        }

        if (_captureButton is not null)
        {
            _captureButton.Text = _videoMode
                ? (_recordingInProgress
                    ? (_nearLimitWarning ? localization.CameraStopNowButton : localization.CameraStopButton)
                    : localization.CameraRecordButton)
                : localization.CameraCaptureButton;
            _captureButton.Enabled = !_finalizing &&
                (!_capturing || (_recordingInProgress && !_stoppingRecording));
        }

        if (_focusButton is not null)
        {
            _focusButton.Enabled = !_capturing && !_finalizing;
        }

        if (_baseSpinner is not null)
        {
            _baseSpinner.Enabled = !_capturing && !_finalizing;
        }

        if (_slotSpinner is not null)
        {
            _slotSpinner.Enabled = !_capturing && !_finalizing;
        }

        if (!_recordingInProgress && !_finalizing && _statusText is not null)
        {
            _statusText.Visibility = ViewStates.Gone;
        }
    }

    private void ToggleMode()
    {
        if (_capturing || _finalizing || _recordingInProgress)
        {
            return;
        }

        _videoMode = !_videoMode;
        try
        {
            BindUseCases();
            UpdateModeUi();
        }
        catch (Exception ex)
        {
            _videoMode = !_videoMode;
            try
            {
                BindUseCases();
            }
            catch
            {
                // The original mode's bind error is handled by StartCamera or a later retry.
            }

            UpdateModeUi();
            Toast.MakeText(this, Localization.Current.CameraStartFailed(ex.Message), ToastLength.Long)?.Show();
        }
    }

    private void OnCaptureButtonClick()
    {
        if (_videoMode)
        {
            if (_recordingInProgress)
            {
                StopRecording();
            }
            else
            {
                ShowVideoConfirmationDialog();
            }

            return;
        }

        CapturePhoto();
    }

    private void OnPreviewTouch(object? sender, View.TouchEventArgs e)
    {
        var motionEvent = e.Event;
        if (motionEvent is null)
        {
            return;
        }

        if (motionEvent.ActionMasked == MotionEventActions.Down)
        {
            FocusAt(motionEvent.GetX(), motionEvent.GetY());
        }

        e.Handled = true;
    }

    private void FocusAtCenter()
    {
        var previewView = _previewView;
        if (previewView is null || previewView.Width <= 0 || previewView.Height <= 0)
        {
            return;
        }

        FocusAt(previewView.Width / 2f, previewView.Height / 2f);
    }

    private void FocusAt(float x, float y)
    {
        var cameraControl = _cameraControl;
        var meteringPointFactory = _previewView?.MeteringPointFactory;
        if (cameraControl is null || meteringPointFactory is null)
        {
            return;
        }

        try
        {
            var point = meteringPointFactory.CreatePoint(x, y);
            var action = new FocusMeteringAction.Builder(
                point,
                FocusMeteringAction.FlagAf | FocusMeteringAction.FlagAe).Build();
            cameraControl.StartFocusAndMetering(action);
            ShowFocusIndicator(x, y);
        }
        catch
        {
            // Focus failures (for example, camera no longer bound) must not crash capture.
        }
    }

    private void ShowFocusIndicator(float x, float y)
    {
        var root = _root;
        if (root is null)
        {
            return;
        }

        if (_focusIndicator is not null)
        {
            root.RemoveView(_focusIndicator);
        }

        var size = Dp(48);
        var indicator = new TextView(this) { Text = "◎" };
        indicator.SetTextColor(Color.White);
        indicator.TextSize = 28;
        indicator.Gravity = GravityFlags.Center;

        var layoutParams = new FrameLayout.LayoutParams(size, size);
        layoutParams.LeftMargin = Math.Max(0, (int)x - size / 2);
        layoutParams.TopMargin = Math.Max(0, (int)y - size / 2);
        _focusIndicator = indicator;
        root.AddView(indicator, layoutParams);

        root.PostDelayed(
            () =>
            {
                if (ReferenceEquals(_focusIndicator, indicator))
                {
                    root.RemoveView(indicator);
                    _focusIndicator = null;
                }
            },
            800);
    }

    private void CapturePhoto()
    {
        var imageCapture = _imageCapture;
        if (_capturing || imageCapture is null)
        {
            return;
        }

        _capturing = true;
        _pendingBaseIndex = _baseSpinner?.SelectedItemPosition ?? 0;
        _pendingSlotIndex = _slotSpinner?.SelectedItemPosition ?? 0;
        UpdateModeUi();
        try
        {
            imageCapture.TakePicture(
                ContextCompat.GetMainExecutor(this),
                new CaptureCallback(OnPhotoCaptured, OnPhotoCaptureError));
        }
        catch (Exception ex)
        {
            OnPhotoCaptureError(ex);
        }
    }

    private void OnPhotoCaptured(byte[] jpeg)
    {
        if (_destroyed)
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(jpeg);
            return;
        }

        _capturing = false;
        CameraCaptureBridge.Clear();
        CameraCaptureBridge.PendingData = jpeg;
        CameraCaptureBridge.PendingMode = CameraCaptureMode.Photo;
        CameraCaptureBridge.PendingBaseIndex = _pendingBaseIndex;
        CameraCaptureBridge.PendingSlotIndex = _pendingSlotIndex;
        CameraCaptureBridge.PendingMaxSlots = 0;
        SetResult(Result.Ok);
        Finish();
    }

    private void OnPhotoCaptureError(Exception ex)
    {
        _capturing = false;
        UpdateModeUi();
        Toast.MakeText(this, Localization.Current.CaptureFailed(ex.Message), ToastLength.Long)?.Show();
    }

    private void ShowVideoConfirmationDialog(string? initialText = null)
    {
        if (_capturing || _finalizing || _recordingInProgress)
        {
            return;
        }

        var baseIndex = _baseSpinner?.SelectedItemPosition ?? 0;
        var startSlot = _slotSpinner?.SelectedItemPosition ?? 0;
        var availableSlots = Math.Max(1, _slotsPerBase - startSlot);
        var localization = Localization.Current;

        var layout = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var horizontalPadding = Dp(20);
        layout.SetPadding(horizontalPadding, Dp(8), horizontalPadding, 0);

        var message = new TextView(this)
        {
            Text = localization.CameraVideoConfirmMessage(baseIndex, startSlot, availableSlots),
        };
        message.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 14);
        layout.AddView(message);

        var label = new TextView(this)
        {
            Text = localization.CameraVideoMaxSlotsLabel,
        };
        label.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 14);
        label.SetPadding(0, Dp(12), 0, Dp(4));
        layout.AddView(label);

        var input = new EditText(this)
        {
            InputType = global::Android.Text.InputTypes.ClassNumber,
            Hint = localization.CameraVideoMaxSlotsHint(availableSlots),
        };
        layout.AddView(input);

        var estimate = new TextView(this);
        estimate.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 13);
        estimate.SetPadding(0, Dp(8), 0, 0);
        layout.AddView(estimate);

        var maxDurationSeconds = (int)(MaxVideoDurationMillis / 1000);
        void UpdateEstimate(string text)
        {
            if (int.TryParse(text.Trim(), out var maxSlots) &&
                maxSlots >= 1 &&
                maxSlots <= availableSlots)
            {
                var maxBytes = Math.Min(
                    MaxVideoBytesCap,
                    MediaSlotSizing.GetMaxMediaBytes(maxSlots, _slotBodySize));
                var estimatedSeconds = MediaSlotSizing.EstimateVideoSeconds(
                    maxBytes,
                    maxDurationSeconds);
                estimate.Text = localization.CameraVideoEstimatedDuration(estimatedSeconds);
            }
            else
            {
                estimate.Text = localization.CameraVideoEstimatePrompt(availableSlots);
            }
        }

        if (!string.IsNullOrEmpty(initialText))
        {
            input.Text = initialText;
        }

        UpdateEstimate(initialText ?? string.Empty);
        input.AddTextChangedListener(new EstimateTextWatcher(UpdateEstimate));

        var builder = new global::Android.App.AlertDialog.Builder(this)
            .SetTitle(localization.CameraVideoConfirmTitle)
            .SetView(layout)
            .SetNegativeButton(localization.CancelButton, (_, _) => { })
            .SetPositiveButton(localization.CameraVideoConfirmButton, (_, _) =>
            {
                var text = (input.Text ?? string.Empty).Trim();
                if (!int.TryParse(text, out var maxSlots) ||
                    maxSlots < 1 ||
                    maxSlots > availableSlots)
                {
                    Toast.MakeText(
                        this,
                        localization.CameraVideoMaxSlotsInvalid(1, availableSlots),
                        ToastLength.Long)?.Show();
                    // Positive-button clicks dismiss the AlertDialog; reopen it
                    // with the same target and entered text until valid.
                    ShowVideoConfirmationDialog(text);
                    return;
                }

                StartRecording(baseIndex, startSlot, maxSlots);
            });
        builder.Show();
    }

    private void WriteCameraDiagnostic(string message)
    {
        try
        {
            var directory = CacheDir?.AbsolutePath;
            if (string.IsNullOrEmpty(directory))
            {
                return;
            }

            File.AppendAllText(
                System.IO.Path.Combine(directory, "camera_diag.txt"),
                $"{DateTime.Now:HH:mm:ss.fff} {message}\n");
        }
        catch
        {
            // Diagnostics are best-effort only.
        }
    }

    private void StartRecording(int baseIndex, int startSlot, int maxSlots)
    {
        WriteCameraDiagnostic(
            $"StartRecording enter: capturing={_capturing}, finalizing={_finalizing}, recording={_recordingInProgress}, videoCapture={_videoCapture is not null}, recorder={_recorder is not null}, mode={_videoMode}");
        if (_capturing || _finalizing || _recordingInProgress)
        {
            return;
        }

        if (_videoCapture is null || _recorder is null)
        {
            WriteCameraDiagnostic("StartRecording skipped: video use cases not ready");
            global::Android.Util.Log.Error(
                "ShotNoTrack",
                $"StartRecording skipped: videoCapture={_videoCapture is not null}, recorder={_recorder is not null}, mode={_videoMode}");
            Toast.MakeText(
                this,
                Localization.Current.CaptureFailed("Video capture is not ready."),
                ToastLength.Long)?.Show();
            return;
        }

        string? path = null;
        try
        {
            ZeroPendingOverflowBytes();
            _overflowPickerEnabled = AppPreferences.VideoOverflowSlotPickerEnabled;
            _confirmedShardSlots.Clear();
            for (var i = 1; i < maxSlots; i++)
            {
                _confirmedShardSlots.Add(startSlot + i);
            }

            var maxVideoBytes = Math.Min(
                MaxVideoBytesCap,
                MediaSlotSizing.GetMaxMediaBytes(maxSlots, _slotBodySize));
            var hardLimit = _overflowPickerEnabled
                ? Math.Min(
                    MaxVideoBytesCap,
                    MediaSlotSizing.GetMaxMediaBytes(_slotsPerBase, _slotBodySize))
                : maxVideoBytes;
            var directory = CacheDir?.AbsolutePath ?? FilesDir?.AbsolutePath
                ?? throw new InvalidOperationException("Temporary directory is unavailable.");
            Directory.CreateDirectory(directory);
            path = System.IO.Path.Combine(directory, $"snt-rec-{Guid.NewGuid():N}.mp4");
            var optionsBuilder = new FileOutputOptions.Builder(new Java.IO.File(path));
            optionsBuilder.SetDurationLimitMillis(MaxVideoDurationMillis);
            optionsBuilder.SetFileSizeLimitReturnJavaLangObject(hardLimit);
            var outputOptions = optionsBuilder.Build();

            _pendingBaseIndex = baseIndex;
            _pendingSlotIndex = startSlot;
            _pendingMaxSlots = maxSlots;
            _maxVideoBytes = maxVideoBytes;
            _recordingFileSizeLimit = hardLimit;
            _tempVideoPath = path;
            _recordingInProgress = true;
            _stoppingRecording = false;
            _nearLimitWarning = false;
            _nearLimitToastShown = false;
            _overflowPromptVisible = false;
            _discardRecording = false;
            _capturing = true;
            _recordingStartedAtMs = SystemClock.ElapsedRealtime();
            if (_statusText is not null)
            {
                _statusText.Text = Localization.Current.CameraPreparingRecording;
                _statusText.Visibility = ViewStates.Visible;
            }

            UpdateModeUi();
            WriteCameraDiagnostic(
                $"Preparing recording: path={path}, hardLimit={hardLimit}, budget={maxVideoBytes}, overflowPicker={_overflowPickerEnabled}");
            var pending = _recorder.PrepareRecording(this, outputOptions);
            _recording = pending.Start(
                ContextCompat.GetMainExecutor(this),
                new RecordingEventConsumer(OnVideoRecordEvent));
            WriteCameraDiagnostic($"Recording.Start returned: recording={_recording is not null}");
            if (_recording is null)
            {
                throw new InvalidOperationException("Recorder did not start.");
            }
        }
        catch (Exception ex)
        {
            WriteCameraDiagnostic("StartRecording failed: " + ex);
            global::Android.Util.Log.Error(
                "ShotNoTrack",
                "StartRecording failed: " + ex);
            _recording = null;
            _recordingInProgress = false;
            _stoppingRecording = false;
            _overflowPromptVisible = false;
            _discardRecording = false;
            _capturing = false;
            _tempVideoPath = null;
            _confirmedShardSlots.Clear();
            if (!string.IsNullOrEmpty(path))
            {
                var cleanupPath = path;
                Task.Run(() => OverwriteAndDeleteFile(cleanupPath));
            }

            UpdateModeUi();
            Toast.MakeText(this, Localization.Current.CaptureFailed(ex.Message), ToastLength.Long)?.Show();
        }
    }

    private void StopRecording()
    {
        if (!_recordingInProgress || _stoppingRecording)
        {
            return;
        }

        _stoppingRecording = true;
        UpdateModeUi();
        try
        {
            _recording?.Stop();
        }
        catch (Exception ex)
        {
            CancelVideoRecording(ex.Message);
        }
    }

    private void OnVideoRecordEvent(Java.Lang.Object? value)
    {
        if (_destroyed || value is null)
        {
            return;
        }

        var className = value.Class?.Name ?? string.Empty;
        WriteCameraDiagnostic("VideoRecordEvent: " + className);
        global::Android.Util.Log.Info("ShotNoTrack", "VideoRecordEvent: " + className);
        if (className.EndsWith("VideoRecordEvent$Start", StringComparison.Ordinal))
        {
            _recordingStartedAtMs = SystemClock.ElapsedRealtime();
            StartRecordingTimer();
            UpdateModeUi();
            return;
        }

        if (className.EndsWith("VideoRecordEvent$Finalize", StringComparison.Ordinal))
        {
            VideoRecordEvent.Finalize? finalize = null;
            try
            {
                finalize = value.JavaCast<VideoRecordEvent.Finalize>();
            }
            catch
            {
                // Handled below as a finalize error.
            }

            if (finalize is null)
            {
                CancelVideoRecording("Video finalize event is unavailable.");
                return;
            }

            HandleVideoFinalize(finalize.Error, finalize.Cause?.Message);
        }
    }

    private void HandleVideoFinalize(int error, string? message)
    {
        WriteCameraDiagnostic($"Finalize error={error} message={message}");
        global::Android.Util.Log.Info(
            "ShotNoTrack",
            $"VideoRecordEvent Finalize error={error} message={message}");
        StopRecordingTimer();
        var path = _tempVideoPath;
        _tempVideoPath = null;
        _recording = null;
        _recordingInProgress = false;
        _stoppingRecording = false;
        _nearLimitWarning = false;
        _nearLimitToastShown = false;
        _overflowPromptVisible = false;
        var discardRequested = _discardRecording;
        _discardRecording = false;

        if (discardRequested)
        {
            if (!string.IsNullOrEmpty(path))
            {
                var cleanupPath = path;
                Task.Run(() => OverwriteAndDeleteFile(cleanupPath));
            }

            _confirmedShardSlots.Clear();
            _pendingMaxSlots = 0;
            _capturing = false;
            _finalizing = false;
            if (_statusText is not null)
            {
                _statusText.Visibility = ViewStates.Gone;
            }

            UpdateModeUi();
            Toast.MakeText(
                this,
                Localization.Current.CameraRecordingDiscarded,
                ToastLength.Long)?.Show();
            return;
        }

        var success = error == VideoRecordEvent.Finalize.ErrorNone &&
            !string.IsNullOrEmpty(path) &&
            File.Exists(path);
        if (!success)
        {
            _capturing = false;
            _confirmedShardSlots.Clear();
            if (!string.IsNullOrEmpty(path))
            {
                var cleanupPath = path;
                Task.Run(() => OverwriteAndDeleteFile(cleanupPath));
            }

            if (_statusText is not null)
            {
                _statusText.Visibility = ViewStates.Gone;
            }

            UpdateModeUi();
            Toast.MakeText(
                this,
                Localization.Current.CameraVideoFinalizeError(error, message),
                ToastLength.Long)?.Show();
            return;
        }

        _finalizing = true;
        UpdateModeUi();
        if (_statusText is not null)
        {
            _statusText.Text = Localization.Current.CameraPreparingRecording;
            _statusText.Visibility = ViewStates.Visible;
        }

        var baseIndex = _pendingBaseIndex;
        var slotIndex = _pendingSlotIndex;
        var maxFileBytes = _recordingFileSizeLimit;
        var finalizePath = path!;
        Task.Run(() => ReadZeroAndDeleteVideo(finalizePath, maxFileBytes))
            .ContinueWith(
                task => RunOnUiThread(() => CompleteVideoHandoff(task, baseIndex, slotIndex)),
                TaskScheduler.Default);
    }

    private static byte[] ReadZeroAndDeleteVideo(string path, long maxBytes)
    {
        try
        {
            var length = new FileInfo(path).Length;
            if (length <= 0 || length > maxBytes || length > int.MaxValue)
            {
                throw new InvalidOperationException(
                    "Video output is empty or exceeds the vault/slot capacity.");
            }

            return File.ReadAllBytes(path);
        }
        finally
        {
            OverwriteAndDeleteFile(path);
        }
    }

    private void CompleteVideoHandoff(
        Task<byte[]> task,
        int baseIndex,
        int slotIndex)
    {
        if (_destroyed || IsFinishing || IsDestroyed)
        {
            if (task.Status == TaskStatus.RanToCompletion)
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(task.Result);
            }

            _finalizing = false;
            return;
        }

        if (task.Status != TaskStatus.RanToCompletion)
        {
            var message = task.Exception?.GetBaseException().Message ?? "Video output could not be read.";
            ResetAfterVideoReadFailure(message);
            return;
        }

        var bytes = task.Result;
        if (bytes.Length == 0)
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
            ResetAfterVideoReadFailure("Video output is empty.");
            return;
        }

        var requiredSlots = MediaSlotSizing.GetRequiredSlots(bytes.Length, _slotBodySize);
        var allowedSlots = 1 + _confirmedShardSlots.Count;
        if (requiredSlots > allowedSlots)
        {
            var neededExtra = requiredSlots - allowedSlots;
            var available = GetAvailableExtraSlots();
            if (!_overflowPickerEnabled || available.Count < neededExtra)
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
                var errorMessage = _overflowPickerEnabled
                    ? Localization.Current.CameraVideoOverflowNoSpace(neededExtra, available.Count)
                    : Localization.Current.MediaExceedsConfirmedSlots(requiredSlots, allowedSlots);
                ResetAfterVideoReadFailure(errorMessage);
                return;
            }

            _pendingOverflowBytes = bytes;
            ShowOverflowSlotDialog(
                neededExtra,
                requiredSlots,
                allowedSlots,
                available,
                selected =>
                {
                    _pendingOverflowBytes = null;
                    AppendExtraSlots(selected);
                    _pendingMaxSlots = 1 + _confirmedShardSlots.Count;
                    FinishVideoHandoff(bytes, baseIndex, slotIndex);
                },
                () =>
                {
                    _pendingOverflowBytes = null;
                    System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
                    ResetAfterVideoDiscarded();
                });
            return;
        }

        FinishVideoHandoff(bytes, baseIndex, slotIndex);
    }

    private void FinishVideoHandoff(byte[] bytes, int baseIndex, int slotIndex)
    {
        var maxSlots = 1 + _confirmedShardSlots.Count;
        _pendingMaxSlots = maxSlots;
        CameraCaptureBridge.Clear();
        CameraCaptureBridge.PendingData = bytes;
        CameraCaptureBridge.PendingMode = CameraCaptureMode.Video;
        CameraCaptureBridge.PendingBaseIndex = baseIndex;
        CameraCaptureBridge.PendingSlotIndex = slotIndex;
        CameraCaptureBridge.PendingMaxSlots = maxSlots;
        CameraCaptureBridge.PendingShardSlots = _confirmedShardSlots.ToArray();
        SetResult(Result.Ok);
        Finish();
    }

    private void ResetAfterVideoReadFailure(string message)
    {
        _finalizing = false;
        _capturing = false;
        _overflowPromptVisible = false;
        _discardRecording = false;
        if (_statusText is not null)
        {
            _statusText.Visibility = ViewStates.Gone;
        }

        UpdateModeUi();
        Toast.MakeText(this, Localization.Current.CaptureFailed(message), ToastLength.Long)?.Show();
    }

    private void ResetAfterVideoDiscarded()
    {
        _finalizing = false;
        _capturing = false;
        _overflowPromptVisible = false;
        _discardRecording = false;
        _confirmedShardSlots.Clear();
        _pendingMaxSlots = 0;
        if (_statusText is not null)
        {
            _statusText.Visibility = ViewStates.Gone;
        }

        UpdateModeUi();
        Toast.MakeText(
            this,
            Localization.Current.CameraRecordingDiscarded,
            ToastLength.Long)?.Show();
    }

    private void CancelVideoRecording(string message)
    {
        StopRecordingTimer();
        var path = _tempVideoPath;
        _tempVideoPath = null;
        _recording = null;
        _recordingInProgress = false;
        _stoppingRecording = false;
        _nearLimitWarning = false;
        _nearLimitToastShown = false;
        _overflowPromptVisible = false;
        _discardRecording = false;
        _capturing = false;
        _confirmedShardSlots.Clear();
        ZeroPendingOverflowBytes();
        if (!string.IsNullOrEmpty(path))
        {
            var cleanupPath = path;
            Task.Run(() => OverwriteAndDeleteFile(cleanupPath));
        }

        if (_statusText is not null)
        {
            _statusText.Visibility = ViewStates.Gone;
        }

        UpdateModeUi();
        Toast.MakeText(this, Localization.Current.CaptureFailed(message), ToastLength.Long)?.Show();
    }

    private List<int> GetAvailableExtraSlots()
    {
        var allocated = new HashSet<int>(_confirmedShardSlots) { _pendingSlotIndex };
        var available = new List<int>();
        for (var slot = 0; slot < _slotsPerBase; slot++)
        {
            if (!allocated.Contains(slot))
            {
                available.Add(slot);
            }
        }

        return available;
    }

    private void AppendExtraSlots(IReadOnlyList<int> selectedSlots)
    {
        foreach (var slot in selectedSlots)
        {
            if (slot >= 0 && slot < _slotsPerBase && !_confirmedShardSlots.Contains(slot))
            {
                _confirmedShardSlots.Add(slot);
            }
        }
    }

    private bool TryPauseRecording()
    {
        if (_recording is null)
        {
            return false;
        }

        try
        {
            _recording.Pause();
            return true;
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("ShotNoTrack", "Recording pause failed: " + ex.Message);
            return false;
        }
    }

    private void TryResumeRecording()
    {
        try
        {
            _recording?.Resume();
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("ShotNoTrack", "Recording resume failed: " + ex.Message);
        }
    }

    private void DiscardCurrentRecording()
    {
        StopRecordingTimer();
        _nearLimitWarning = false;
        _nearLimitToastShown = false;
        _overflowPromptVisible = false;
        if (_recording is null)
        {
            ResetAfterVideoDiscarded();
            return;
        }

        _discardRecording = true;
        _stoppingRecording = true;
        UpdateModeUi();
        try
        {
            _recording.Stop();
        }
        catch (Exception ex)
        {
            _discardRecording = false;
            CancelVideoRecording(ex.Message);
        }
    }

    private void ShowOverflowSlotDialogForRecording(
        int neededExtra,
        int requiredSlots,
        int allowedSlots,
        bool paused)
    {
        var available = GetAvailableExtraSlots();
        ShowOverflowSlotDialog(
            neededExtra,
            requiredSlots,
            allowedSlots,
            available,
            selected =>
            {
                AppendExtraSlots(selected);
                _pendingMaxSlots = 1 + _confirmedShardSlots.Count;
                _maxVideoBytes = Math.Min(
                    MaxVideoBytesCap,
                    MediaSlotSizing.GetMaxMediaBytes(_pendingMaxSlots, _slotBodySize));
                _nearLimitWarning = false;
                _nearLimitToastShown = false;
                _overflowPromptVisible = false;
                if (paused)
                {
                    TryResumeRecording();
                }

                UpdateModeUi();
                Toast.MakeText(
                    this,
                    Localization.Current.CameraVideoOverflowAdded(selected.Count, _pendingMaxSlots),
                    ToastLength.Long)?.Show();
                StartRecordingTimer();
            },
            () =>
            {
                _overflowPromptVisible = false;
                DiscardCurrentRecording();
            });
    }

    private void ShowOverflowSlotDialog(
        int neededExtra,
        int requiredSlots,
        int allowedSlots,
        IReadOnlyList<int> available,
        Action<List<int>> onSelected,
        Action onDiscard)
    {
        var localization = Localization.Current;
        var layout = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var horizontalPadding = Dp(20);
        layout.SetPadding(horizontalPadding, Dp(8), horizontalPadding, 0);

        var messageText = localization.CameraVideoOverflowMessage(
            _pendingBaseIndex,
            _pendingSlotIndex,
            allowedSlots,
            requiredSlots,
            neededExtra);
        if (available.Count < neededExtra)
        {
            messageText += "\n\n" + localization.CameraVideoOverflowNoSpace(
                neededExtra,
                available.Count);
        }

        var message = new TextView(this) { Text = messageText };
        message.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 14);
        layout.AddView(message);

        var slotListLayout = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var checks = new List<(int Slot, CheckBox Box)>();
        foreach (var slot in available)
        {
            var checkBox = new CheckBox(this) { Text = $"Slot {slot:00}" };
            checks.Add((slot, checkBox));
            slotListLayout.AddView(checkBox);
        }

        var scroll = new ScrollView(this);
        scroll.AddView(slotListLayout);
        var listHeight = Math.Min(Dp(300), Math.Max(Dp(72), available.Count * Dp(48)));
        layout.AddView(
            scroll,
            new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, listHeight));

        var builder = new global::Android.App.AlertDialog.Builder(this)
            .SetTitle(localization.CameraVideoOverflowTitle)
            .SetView(layout)
            .SetCancelable(false)
            .SetNegativeButton(localization.CameraVideoStopDiscardButton, (_, _) => onDiscard());
        if (available.Count >= neededExtra)
        {
            builder.SetPositiveButton(localization.CameraVideoOverflowConfirmButton, (_, _) =>
            {
                var selected = new List<int>();
                foreach (var (slot, box) in checks)
                {
                    if (box.Checked)
                    {
                        selected.Add(slot);
                    }
                }

                selected.Sort();
                if (selected.Count < neededExtra)
                {
                    Toast.MakeText(
                        this,
                        localization.CameraVideoOverflowSelectEnough(neededExtra),
                        ToastLength.Long)?.Show();
                    ShowOverflowSlotDialog(
                        neededExtra,
                        requiredSlots,
                        allowedSlots,
                        available,
                        onSelected,
                        onDiscard);
                    return;
                }

                onSelected(selected);
            });
        }

        builder.Show();
    }

    private void ZeroPendingOverflowBytes()
    {
        var pending = _pendingOverflowBytes;
        _pendingOverflowBytes = null;
        if (pending is not null)
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(pending);
        }
    }

    private void StartRecordingTimer()
    {
        StopRecordingTimer();
        var handler = new Handler(Looper.MainLooper!);
        _recordingTimerHandler = handler;
        UpdateRecordingTimer();
    }

    private void UpdateRecordingTimer()
    {
        if (!_recordingInProgress || _destroyed)
        {
            return;
        }

        var elapsedMillis = Math.Max(0, SystemClock.ElapsedRealtime() - _recordingStartedAtMs);
        var elapsedSeconds = (int)(elapsedMillis / 1000);
        var timeRemainingMillis = Math.Max(0, MaxVideoDurationMillis - elapsedMillis);
        var bytesRecorded = TryGetRecordingBytes();
        if (_overflowPickerEnabled && !_overflowPromptVisible && bytesRecorded > 0)
        {
            var recordedLength = (int)Math.Min(bytesRecorded, int.MaxValue);
            var requiredSlots = MediaSlotSizing.GetRequiredSlots(recordedLength, _slotBodySize);
            var allowedSlots = 1 + _confirmedShardSlots.Count;
            if (requiredSlots > allowedSlots)
            {
                StopRecordingTimer();
                _overflowPromptVisible = true;
                var paused = TryPauseRecording();
                ShowOverflowSlotDialogForRecording(
                    requiredSlots - allowedSlots,
                    requiredSlots,
                    allowedSlots,
                    paused);
                return;
            }
        }

        var bytesRemaining = Math.Max(0, _maxVideoBytes - bytesRecorded);
        var bytesFraction = _maxVideoBytes > 0 ? (double)bytesRecorded / _maxVideoBytes : 1.0;
        var nearLimit = bytesFraction >= NearLimitBytesFraction ||
            timeRemainingMillis <= NearLimitTimeRemainingMillis;
        if (nearLimit && _statusText is not null)
        {
            var remainingMiB = bytesRemaining / (1024.0 * 1024.0);
            var remainingSeconds = (int)Math.Ceiling(timeRemainingMillis / 1000.0);
            _statusText.Text = Localization.Current.CameraRecordingNearLimitStatus(
                elapsedSeconds,
                remainingMiB,
                remainingSeconds);
            _statusText.Visibility = ViewStates.Visible;
            if (!_nearLimitWarning)
            {
                _nearLimitWarning = true;
                UpdateModeUi();
            }

            if (!_nearLimitToastShown)
            {
                _nearLimitToastShown = true;
                Toast.MakeText(
                    this,
                    Localization.Current.CameraRecordingNearLimitToast(remainingMiB, remainingSeconds),
                    ToastLength.Long)?.Show();
            }
        }
        else if (_statusText is not null)
        {
            _statusText.Text = Localization.Current.CameraRecordingStatus(elapsedSeconds);
            _statusText.Visibility = ViewStates.Visible;
        }

        _recordingTimerHandler?.PostDelayed(new RunnableAction(UpdateRecordingTimer), 500);
    }

    private long TryGetRecordingBytes()
    {
        var path = _tempVideoPath;
        if (string.IsNullOrEmpty(path))
        {
            return 0;
        }

        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch
        {
            return 0;
        }
    }

    private void StopRecordingTimer()
    {
        var handler = _recordingTimerHandler;
        _recordingTimerHandler = null;
        handler?.RemoveCallbacksAndMessages(null);
    }

    private static void OverwriteAndDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var length = new FileInfo(path).Length;
                using var stream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Write,
                    FileShare.None);
                var zeros = new byte[64 * 1024];
                long remaining = length;
                while (remaining > 0)
                {
                    var count = (int)Math.Min(zeros.Length, remaining);
                    stream.Write(zeros, 0, count);
                    remaining -= count;
                }

                stream.Flush(true);
            }
        }
        catch
        {
            // Best-effort overwrite; deletion below still runs.
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup of the temporary plaintext video file.
        }
    }

    private int Dp(int value)
        => (int)(value * (Resources?.DisplayMetrics?.Density ?? 1f));

    protected override void OnDestroy()
    {
        _destroyed = true;
        StopRecordingTimer();
        if (_recording is not null)
        {
            try
            {
                _recording.Stop();
            }
            catch
            {
                // Recording may already be finalizing.
            }

            try
            {
                _recording.Close();
            }
            catch
            {
                // Best-effort close.
            }

            _recording = null;
        }

        var tempPath = _tempVideoPath;
        _tempVideoPath = null;
        if (!string.IsNullOrEmpty(tempPath))
        {
            var cleanupPath = tempPath;
            Task.Run(() => OverwriteAndDeleteFile(cleanupPath));
        }

        _recordingInProgress = false;
        _stoppingRecording = false;
        _overflowPromptVisible = false;
        _discardRecording = false;
        _capturing = false;
        _confirmedShardSlots.Clear();
        ZeroPendingOverflowBytes();

        _cameraProvider?.UnbindAll();
        _cameraProvider = null;
        _cameraSelector = null;
        _preview = null;
        _imageCapture = null;
        _videoCapture = null;
        _recorder = null;
        _cameraControl = null;
        if (_previewView is not null)
        {
            _previewView.Touch -= OnPreviewTouch;
        }

        base.OnDestroy();
    }

    private sealed class RunnableAction : Java.Lang.Object, Java.Lang.IRunnable
    {
        private readonly Action _action;

        public RunnableAction(Action action)
        {
            _action = action;
        }

        public void Run() => _action();
    }

    private sealed class EstimateTextWatcher : Java.Lang.Object, global::Android.Text.ITextWatcher
    {
        private readonly Action<string> _onChanged;

        public EstimateTextWatcher(Action<string> onChanged)
        {
            _onChanged = onChanged;
        }

        public void AfterTextChanged(global::Android.Text.IEditable? s)
            => _onChanged(s?.ToString() ?? string.Empty);

        public void BeforeTextChanged(Java.Lang.ICharSequence? s, int start, int count, int after)
        {
        }

        public void OnTextChanged(Java.Lang.ICharSequence? s, int start, int before, int count)
        {
        }
    }

    private sealed class RecordingEventConsumer : Java.Lang.Object, IConsumer
    {
        private readonly Action<Java.Lang.Object?> _onEvent;

        public RecordingEventConsumer(Action<Java.Lang.Object?> onEvent)
        {
            _onEvent = onEvent;
        }

        public void Accept(Java.Lang.Object? value) => _onEvent(value);
    }

    private sealed class CaptureCallback : ImageCapture.OnImageCapturedCallback
    {
        private readonly Action<byte[]> _onCaptured;
        private readonly Action<Exception> _onError;

        public CaptureCallback(Action<byte[]> onCaptured, Action<Exception> onError)
        {
            _onCaptured = onCaptured;
            _onError = onError;
        }

        public override void OnCaptureSuccess(IImageProxy? image)
        {
            if (image is null)
            {
                _onError(new InvalidOperationException("Camera returned no image."));
                return;
            }

            try
            {
                var plane = image.GetPlanes()?.FirstOrDefault();
                var buffer = plane?.Buffer;
                if (buffer is null)
                {
                    _onError(new InvalidOperationException("Camera returned no image buffer."));
                    return;
                }

                var bytes = new byte[buffer.Remaining()];
                buffer.Get(bytes);
                _onCaptured(bytes);
            }
            catch (Exception ex)
            {
                _onError(ex);
            }
            finally
            {
                image.Close();
            }
        }

        public override void OnError(ImageCaptureException? exception)
        {
            if (exception is null)
            {
                _onError(new InvalidOperationException("Unknown camera error."));
                return;
            }

            _onError(exception);
        }
    }
}
