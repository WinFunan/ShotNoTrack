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
    public const string ExtraLockBase = "shotnotrack.camera.lock_base";
    public const string ExtraAllowedSlots = "shotnotrack.camera.allowed_slots";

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
    private TaskCompletionSource<bool>? _pendingVideoCleanup;
    private static CameraActivity? _current;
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
    private bool _lockBase;
    private HashSet<int>? _allowedSlots;
    private int[] _slotChoices = Array.Empty<int>();
    private int _pendingBaseIndex;
    private int _pendingSlotIndex;
    private int _pendingMaxSlots;
    private readonly List<int> _confirmedShardSlots = new();
    private byte[]? _pendingOverflowBytes;

    protected override void OnResume()
    {
        base.OnResume();
        AndroidAccessibilityPrivacy.ApplyCurrentPreferenceToNonOobeActivity(this);
        AndroidTapjackingProtection.ApplyCurrentPreferenceToActivity(this);
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        global::System.Threading.Volatile.Write(ref _current, this);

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
        _lockBase = intent?.GetBooleanExtra(ExtraLockBase, false) ?? false;
        var allowedExtra = intent?.GetIntArrayExtra(ExtraAllowedSlots);
        if (allowedExtra is not null)
        {
            _allowedSlots = new HashSet<int>();
            foreach (var slot in allowedExtra)
            {
                if (slot >= 0 && slot < slotsPerBase)
                {
                    _allowedSlots.Add(slot);
                }
            }
        }

        var slotChoices = new List<int>();
        for (var slot = 0; slot < slotsPerBase; slot++)
        {
            if (_allowedSlots is null || _allowedSlots.Contains(slot))
            {
                slotChoices.Add(slot);
            }
        }

        if (slotChoices.Count == 0)
        {
            SetResult(Result.Canceled);
            Finish();
            return;
        }

        _slotChoices = slotChoices.ToArray();
        if (!_slotChoices.Contains(initialSlot))
        {
            initialSlot = _slotChoices[0];
        }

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
            _slotChoices.Select(i => $"Slot {i:00}").ToList(),
            Array.IndexOf(_slotChoices, initialSlot));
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
        AndroidAccessibilityPrivacy.ApplyCurrentPreferenceToNonOobeActivity(this);
        AndroidTapjackingProtection.ApplyCurrentPreferenceToActivity(this);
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
        catch
        {
            Toast.MakeText(this, Localization.Current.CameraStartFailed, ToastLength.Long)?.Show();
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
            _baseSpinner.Enabled = !_lockBase && !_capturing && !_finalizing;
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
        catch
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
            Toast.MakeText(this, Localization.Current.CameraStartFailed, ToastLength.Long)?.Show();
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
        _pendingSlotIndex = GetSelectedSlotIndex();
        UpdateModeUi();
        try
        {
            imageCapture.TakePicture(
                ContextCompat.GetMainExecutor(this),
                new CaptureCallback(OnPhotoCaptured, _ => OnPhotoCaptureError()));
        }
        catch
        {
            OnPhotoCaptureError();
        }
    }

    private void OnPhotoCaptured(byte[] jpeg)
    {
        if (_destroyed)
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(jpeg);
            return;
        }

        byte[] sanitized;
        try
        {
            sanitized = JpegSanitizer.Sanitize(jpeg);
        }
        catch
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(jpeg);
            _capturing = false;
            UpdateModeUi();
            Toast.MakeText(
                this,
                Localization.Current.PhotoSanitizationFailed,
                ToastLength.Long)?.Show();
            return;
        }

        // Never keep the original EXIF-bearing buffer around; only the
        // sanitized JPEG crosses the in-process bridge to the vault writer.
        System.Security.Cryptography.CryptographicOperations.ZeroMemory(jpeg);
        _capturing = false;
        CameraCaptureBridge.Clear();
        CameraCaptureBridge.PendingData = sanitized;
        CameraCaptureBridge.PendingMode = CameraCaptureMode.Photo;
        CameraCaptureBridge.PendingBaseIndex = _pendingBaseIndex;
        CameraCaptureBridge.PendingSlotIndex = _pendingSlotIndex;
        CameraCaptureBridge.PendingMaxSlots = 0;
        SetResult(Result.Ok);
        Finish();
    }

    private void OnPhotoCaptureError()
    {
        _capturing = false;
        UpdateModeUi();
        Toast.MakeText(this, Localization.Current.CaptureFailed, ToastLength.Long)?.Show();
    }

    private void ShowVideoConfirmationDialog(string? initialText = null)
    {
        if (_capturing || _finalizing || _recordingInProgress)
        {
            return;
        }

        var baseIndex = _baseSpinner?.SelectedItemPosition ?? 0;
        var startSlot = GetSelectedSlotIndex();
        var availableSlots = GetAvailableSlotsFrom(startSlot);
        if (availableSlots <= 0)
        {
            Toast.MakeText(
                this,
                Localization.Current.CameraStartFailed,
                ToastLength.Long)?.Show();
            return;
        }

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
        SecureDialog(builder.Show());
    }

    private void StartRecording(int baseIndex, int startSlot, int maxSlots)
    {
        if (_capturing || _finalizing || _recordingInProgress)
        {
            return;
        }

        if (_videoCapture is null || _recorder is null)
        {
#if DEBUG
            global::Android.Util.Log.Error(
                "ShotNoTrack",
                $"StartRecording skipped: videoCapture={_videoCapture is not null}, recorder={_recorder is not null}, mode={_videoMode}");
#endif
            Toast.MakeText(
                this,
                Localization.Current.CaptureFailed,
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
            var allowedSlotCount = _allowedSlots?.Count ?? _slotsPerBase;
            var hardLimit = _overflowPickerEnabled
                ? Math.Min(
                    MaxVideoBytesCap,
                    MediaSlotSizing.GetMaxMediaBytes(allowedSlotCount, _slotBodySize))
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
            BeginPendingVideoCleanupTracking();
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
            var pending = _recorder.PrepareRecording(this, outputOptions);
            _recording = pending.Start(
                ContextCompat.GetMainExecutor(this),
                new RecordingEventConsumer(OnVideoRecordEvent));
            if (_recording is null)
            {
                throw new InvalidOperationException("Recorder did not start.");
            }
        }
        catch (Exception ex)
        {
#if DEBUG
            global::Android.Util.Log.Error(
                "ShotNoTrack",
                "StartRecording failed: " + ex);
#else
            _ = ex;
            global::Android.Util.Log.Error("ShotNoTrack", "StartRecording failed.");
#endif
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
                ScheduleVideoFileCleanup(path);
            }
            else
            {
                CompletePendingVideoCleanup(Volatile.Read(ref _pendingVideoCleanup));
            }

            UpdateModeUi();
            Toast.MakeText(this, Localization.Current.CaptureFailed, ToastLength.Long)?.Show();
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
        catch
        {
            CancelVideoRecording();
        }
    }

    private void OnVideoRecordEvent(Java.Lang.Object? value)
    {
        if (value is null)
        {
            return;
        }

        var className = value.Class?.Name ?? string.Empty;
#if DEBUG
        global::Android.Util.Log.Info("ShotNoTrack", "VideoRecordEvent: " + className);
#endif
        if (className.EndsWith("VideoRecordEvent$Start", StringComparison.Ordinal))
        {
            if (_destroyed)
            {
                return;
            }

            _recordingStartedAtMs = SystemClock.ElapsedRealtime();
            StartRecordingTimer();
            UpdateModeUi();
            return;
        }

        if (!className.EndsWith("VideoRecordEvent$Finalize", StringComparison.Ordinal))
        {
            return;
        }

        VideoRecordEvent.Finalize? finalize = null;
        try
        {
            finalize = value.JavaCast<VideoRecordEvent.Finalize>();
        }
        catch
        {
            // Handled below as a finalize error.
        }

        if (_destroyed || IsFinishing || IsDestroyed)
        {
            // The Activity may be finishing (for example Danger Mode stress
            // exit), but Finalize still tells us the Recorder has released the
            // file. Close it and clean up only now, after the last write.
            HandleVideoFinalizeAfterDestroy();
            return;
        }

        if (finalize is null)
        {
            CancelVideoRecording();
            return;
        }

        HandleVideoFinalize(finalize.Error, finalize.Cause?.Message);
    }

    private void HandleVideoFinalizeAfterDestroy()
    {
        StopRecordingTimer();
        var recording = _recording;
        _recording = null;
        if (recording is not null)
        {
            try
            {
                recording.Close();
            }
            catch
            {
                // Best-effort close; cleanup below still runs.
            }
        }

        var path = _tempVideoPath;
        _tempVideoPath = null;
        _recordingInProgress = false;
        _stoppingRecording = false;
        _capturing = false;
        _discardRecording = false;
        _finalizing = false;
        _confirmedShardSlots.Clear();
        _pendingMaxSlots = 0;
        ZeroPendingOverflowBytes();

        if (!string.IsNullOrEmpty(path))
        {
            ScheduleVideoFileCleanup(path);
        }
        else
        {
            CompletePendingVideoCleanup(Volatile.Read(ref _pendingVideoCleanup));
        }
    }

    private void HandleVideoFinalize(int error, string? message)
    {
#if DEBUG
        global::Android.Util.Log.Info(
            "ShotNoTrack",
            $"VideoRecordEvent Finalize error={error} message={message}");
#else
        _ = message;
#endif
        StopRecordingTimer();
        // Finalize means the Recorder has finished writing; close the recording
        // before reading or overwriting/deleting the file so no writer can race
        // with cleanup.
        var recording = _recording;
        _recording = null;
        if (recording is not null)
        {
            try
            {
                recording.Close();
            }
            catch
            {
                // Best-effort close; no further writes are expected after Finalize.
            }
        }

        var path = _tempVideoPath;
        _tempVideoPath = null;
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
                ScheduleVideoFileCleanup(path);
            }
            else
            {
                CompletePendingVideoCleanup(Volatile.Read(ref _pendingVideoCleanup));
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
                ScheduleVideoFileCleanup(path);
            }
            else
            {
                CompletePendingVideoCleanup(Volatile.Read(ref _pendingVideoCleanup));
            }

            if (_statusText is not null)
            {
                _statusText.Visibility = ViewStates.Gone;
            }

            UpdateModeUi();
            Toast.MakeText(
                this,
                Localization.Current.CameraVideoFinalizeError,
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
        var cleanupTcs = Volatile.Read(ref _pendingVideoCleanup);
        Task.Run(() => ReadZeroAndDeleteVideo(finalizePath, maxFileBytes))
            .ContinueWith(
                task =>
                {
                    // The file is already overwritten/deleted in the task's
                    // finally block; release any Danger Mode exit waiter before
                    // handing bytes back to the UI activity.
                    CompletePendingVideoCleanup(cleanupTcs);
                    RunOnUiThread(() => CompleteVideoHandoff(task, baseIndex, slotIndex));
                },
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
            AndroidVideoTempCleanup.OverwriteAndDeleteFile(path);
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
            ResetAfterVideoReadFailure();
            return;
        }

        var bytes = task.Result;
        if (bytes.Length == 0)
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
            ResetAfterVideoReadFailure();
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

    private void ResetAfterVideoReadFailure(string? safeReason = null)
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
        var message = safeReason is null
            ? Localization.Current.CaptureFailed
            : Localization.Current.CaptureFailedWithReason(safeReason);
        Toast.MakeText(this, message, ToastLength.Long)?.Show();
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

    private void CancelVideoRecording()
    {
        StopRecordingTimer();
        var recording = _recording;
        _recording = null;
        if (recording is not null)
        {
            try
            {
                recording.Close();
            }
            catch
            {
                // Best-effort close before cleanup.
            }
        }

        var path = _tempVideoPath;
        _tempVideoPath = null;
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
            ScheduleVideoFileCleanup(path);
        }
        else
        {
            CompletePendingVideoCleanup(Volatile.Read(ref _pendingVideoCleanup));
        }

        if (_statusText is not null)
        {
            _statusText.Visibility = ViewStates.Gone;
        }

        UpdateModeUi();
        Toast.MakeText(this, Localization.Current.CaptureFailed, ToastLength.Long)?.Show();
    }

    private List<int> GetAvailableExtraSlots()
    {
        var allocated = new HashSet<int>(_confirmedShardSlots) { _pendingSlotIndex };
        var available = new List<int>();
        for (var slot = 0; slot < _slotsPerBase; slot++)
        {
            if ((_allowedSlots is null || _allowedSlots.Contains(slot)) &&
                !allocated.Contains(slot))
            {
                available.Add(slot);
            }
        }

        return available;
    }

    private int GetSelectedSlotIndex()
    {
        var position = _slotSpinner?.SelectedItemPosition ?? -1;
        if (position >= 0 && position < _slotChoices.Length)
        {
            return _slotChoices[position];
        }

        return _slotChoices.Length > 0 ? _slotChoices[0] : 0;
    }

    private int GetAvailableSlotsFrom(int startSlot)
    {
        if (_allowedSlots is null)
        {
            return Math.Max(1, _slotsPerBase - startSlot);
        }

        var count = 0;
        for (var slot = startSlot; slot < _slotsPerBase; slot++)
        {
            if (!_allowedSlots.Contains(slot))
            {
                break;
            }

            count++;
        }

        return count;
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
#if DEBUG
            global::Android.Util.Log.Warn("ShotNoTrack", "Recording pause failed: " + ex.Message);
#else
            _ = ex;
#endif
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
#if DEBUG
            global::Android.Util.Log.Warn("ShotNoTrack", "Recording resume failed: " + ex.Message);
#else
            _ = ex;
#endif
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
        catch
        {
            _discardRecording = false;
            CancelVideoRecording();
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

        SecureDialog(builder.Show());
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

    private void BeginPendingVideoCleanupTracking()
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var previous = Interlocked.Exchange(ref _pendingVideoCleanup, tcs);
        previous?.TrySetResult(true);
    }

    private void CompletePendingVideoCleanup(TaskCompletionSource<bool>? tcs)
    {
        tcs?.TrySetResult(true);
        if (tcs is not null)
        {
            Interlocked.CompareExchange(ref _pendingVideoCleanup, null, tcs);
        }

        if (_destroyed && Volatile.Read(ref _pendingVideoCleanup) is null)
        {
            Interlocked.CompareExchange(ref _current, null, this);
        }
    }

    private void ScheduleVideoFileCleanup(string path)
    {
        var tcs = Volatile.Read(ref _pendingVideoCleanup);
        Task.Run(() =>
        {
            try
            {
                AndroidVideoTempCleanup.OverwriteAndDeleteFile(path);
            }
            finally
            {
                CompletePendingVideoCleanup(tcs);
            }
        });
    }

    private void ForceCloseAndCleanupRecording()
    {
        var recording = _recording;
        _recording = null;
        if (recording is not null)
        {
            try
            {
                recording.Close();
            }
            catch
            {
                // Best-effort close before cleanup.
            }
        }

        var path = _tempVideoPath;
        _tempVideoPath = null;
        _recordingInProgress = false;
        _stoppingRecording = false;
        _capturing = false;
        _finalizing = false;
        _discardRecording = false;
        _confirmedShardSlots.Clear();
        _pendingMaxSlots = 0;
        if (!string.IsNullOrEmpty(path))
        {
            ScheduleVideoFileCleanup(path);
        }
        else
        {
            CompletePendingVideoCleanup(Volatile.Read(ref _pendingVideoCleanup));
        }
    }

    private void ScheduleDestroyCleanupFallback(string capturedPath)
    {
        var handler = new Handler(Looper.MainLooper!);
        handler.PostDelayed(
            () =>
            {
                if (!string.Equals(_tempVideoPath, capturedPath, StringComparison.Ordinal))
                {
                    return;
                }

                // Finalize never arrived; stop waiting and force best-effort cleanup.
                ForceCloseAndCleanupRecording();
            },
            2000);
    }

    /// <summary>
    /// Called by Danger Mode stress exit before the process is killed. Stops
    /// any active recording and returns a task that completes only after the
    /// plaintext temp file has been overwritten/deleted (or cleanup attempted).
    /// </summary>
    internal Task EmergencyCleanupAsync()
    {
        var tcs = Volatile.Read(ref _pendingVideoCleanup);
        if (_recordingInProgress && _recording is not null)
        {
            _discardRecording = true;
            if (!_stoppingRecording)
            {
                _stoppingRecording = true;
                try
                {
                    _recording.Stop();
                }
                catch
                {
                    ForceCloseAndCleanupRecording();
                }
            }

            return tcs?.Task ?? Task.CompletedTask;
        }

        if (_recording is not null)
        {
            ForceCloseAndCleanupRecording();
            return tcs?.Task ?? Task.CompletedTask;
        }

        if (!string.IsNullOrEmpty(_tempVideoPath))
        {
            var path = _tempVideoPath;
            _tempVideoPath = null;
            ScheduleVideoFileCleanup(path);
        }

        return tcs?.Task ?? Task.CompletedTask;
    }

    internal static Task EmergencyCleanupPendingVideoAsync()
    {
        var current = Volatile.Read(ref _current);
        return current is null ? Task.CompletedTask : current.EmergencyCleanupAsync();
    }

    private void SecureDialog(global::Android.App.AlertDialog? dialog)
    {
        try
        {
            // AlertDialog windows do not inherit the Activity's FLAG_SECURE.
            dialog?.Window?.SetFlags(WindowManagerFlags.Secure, WindowManagerFlags.Secure);
        }
        catch
        {
            // Best-effort screenshot protection for the dialog window.
        }

        AndroidAccessibilityPrivacy.ApplyCurrentPreferenceToDialog(dialog);
        AndroidTapjackingProtection.ApplyCurrentPreferenceToDialog(dialog);
    }

    private int Dp(int value)
        => (int)(value * (Resources?.DisplayMetrics?.Density ?? 1f));

    protected override void OnDestroy()
    {
        _destroyed = true;
        StopRecordingTimer();

        var recording = _recording;
        var waitingForFinalize = recording is not null && _recordingInProgress;
        if (waitingForFinalize)
        {
            // Stop and wait for CameraX Finalize instead of deleting while the
            // Recorder still holds the file. Finalize is still handled even
            // after OnDestroy (see OnVideoRecordEvent).
            _discardRecording = true;
            if (!_stoppingRecording)
            {
                _stoppingRecording = true;
                try
                {
                    recording!.Stop();
                }
                catch
                {
                    ForceCloseAndCleanupRecording();
                    waitingForFinalize = false;
                }
            }

            if (waitingForFinalize && !string.IsNullOrEmpty(_tempVideoPath))
            {
                ScheduleDestroyCleanupFallback(_tempVideoPath);
            }
        }
        else if (recording is not null)
        {
            ForceCloseAndCleanupRecording();
        }
        else if (!_finalizing && !string.IsNullOrEmpty(_tempVideoPath))
        {
            var tempPath = _tempVideoPath;
            _tempVideoPath = null;
            ScheduleVideoFileCleanup(tempPath);
        }

        if (!waitingForFinalize)
        {
            _recordingInProgress = false;
            _stoppingRecording = false;
            _overflowPromptVisible = false;
            _discardRecording = false;
            _capturing = false;
            _confirmedShardSlots.Clear();
            ZeroPendingOverflowBytes();
        }

        if (Volatile.Read(ref _pendingVideoCleanup) is null)
        {
            Interlocked.CompareExchange(ref _current, null, this);
        }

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
