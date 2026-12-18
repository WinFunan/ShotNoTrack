// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.App;
using AndroidX.Camera.Core;
using AndroidX.Camera.Lifecycle;
using AndroidX.Camera.View;
using AndroidX.Core.App;
using AndroidX.Core.Content;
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
    public const string ExtraBaseIndex = "shotnotrack.camera.base_index";
    public const string ExtraSlotIndex = "shotnotrack.camera.slot_index";

    private const int CameraPermissionRequest = 1001;

    private FrameLayout? _root;
    private PreviewView? _previewView;
    private Spinner? _baseSpinner;
    private Spinner? _slotSpinner;
    private ImageCapture? _imageCapture;
    private ProcessCameraProvider? _cameraProvider;
    private ICameraControl? _cameraControl;
    private TextView? _focusIndicator;
    private bool _capturing;
    private int _pendingBaseIndex;
    private int _pendingSlotIndex;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        Title = Localization.Current.CameraTitle;
        Window?.SetFlags(WindowManagerFlags.Secure, WindowManagerFlags.Secure);
        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);

        var intent = Intent;
        var baseCount = Math.Clamp(intent?.GetIntExtra(ExtraBaseCount, 1) ?? 1, 1, 32);
        var slotsPerBase = Math.Clamp(intent?.GetIntExtra(ExtraSlotsPerBase, 1) ?? 1, 1, 128);
        var initialBase = Math.Clamp(intent?.GetIntExtra(ExtraBaseIndex, 0) ?? 0, 0, baseCount - 1);
        var initialSlot = Math.Clamp(intent?.GetIntExtra(ExtraSlotIndex, 0) ?? 0, 0, slotsPerBase - 1);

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

        var selectors = new LinearLayout(this)
        {
            Orientation = Orientation.Horizontal,
            Gravity = GravityFlags.CenterVertical,
        };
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

        var bottomPanel = new LinearLayout(this)
        {
            Orientation = Orientation.Horizontal,
            Gravity = GravityFlags.Center,
        };

        var focusButton = new Button(this) { Text = Localization.Current.CameraFocusButton };
        focusButton.Click += (_, _) => FocusAtCenter();
        var focusParams = new LinearLayout.LayoutParams(Dp(112), Dp(56));
        focusParams.RightMargin = Dp(12);
        bottomPanel.AddView(focusButton, focusParams);

        var captureButton = new Button(this) { Text = Localization.Current.CameraCaptureButton };
        captureButton.Click += (_, _) => Capture();
        bottomPanel.AddView(captureButton, new LinearLayout.LayoutParams(Dp(180), Dp(56)));

        var bottomParams = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent,
            ViewGroup.LayoutParams.WrapContent,
            GravityFlags.Bottom | GravityFlags.CenterHorizontal);
        bottomParams.BottomMargin = Dp(48);
        root.AddView(bottomPanel, bottomParams);

        SetContentView(root);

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
            cameraProvider.UnbindAll();

            var preview = new Preview.Builder().Build();
            var imageCapture = new ImageCapture.Builder()
                .SetCaptureMode(ImageCapture.CaptureModeMinimizeLatency)
                .SetTargetResolution(new global::Android.Util.Size(1280, 720))
                .SetJpegQuality(80)
                .Build();
            _imageCapture = imageCapture;

            var selector = CameraSelector.DefaultBackCamera
                ?? throw new InvalidOperationException("No back camera is available.");
            var previewView = _previewView
                ?? throw new InvalidOperationException("Preview view is unavailable.");

            var camera = cameraProvider.BindToLifecycle(this, selector, preview, imageCapture);
            _cameraControl = camera?.CameraControl;
            preview.SurfaceProvider = previewView.SurfaceProvider;
        }
        catch (Exception ex)
        {
            Toast.MakeText(this, Localization.Current.CameraStartFailed(ex.Message), ToastLength.Long)?.Show();
            SetResult(Result.Canceled);
            Finish();
        }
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

    private void Capture()
    {
        var imageCapture = _imageCapture;
        if (_capturing || imageCapture is null)
        {
            return;
        }

        _capturing = true;
        _pendingBaseIndex = _baseSpinner?.SelectedItemPosition ?? 0;
        _pendingSlotIndex = _slotSpinner?.SelectedItemPosition ?? 0;
        try
        {
            imageCapture.TakePicture(
                ContextCompat.GetMainExecutor(this),
                new CaptureCallback(OnCaptured, OnCaptureError));
        }
        catch (Exception ex)
        {
            _capturing = false;
            OnCaptureError(ex);
        }
    }

    private void OnCaptured(byte[] jpeg)
    {
        _capturing = false;
        CameraCaptureBridge.PendingJpeg = jpeg;
        CameraCaptureBridge.PendingBaseIndex = _pendingBaseIndex;
        CameraCaptureBridge.PendingSlotIndex = _pendingSlotIndex;
        SetResult(Result.Ok);
        Finish();
    }

    private void OnCaptureError(Exception ex)
    {
        _capturing = false;
        Toast.MakeText(this, Localization.Current.CaptureFailed(ex.Message), ToastLength.Long)?.Show();
    }

    private int Dp(int value)
        => (int)(value * (Resources?.DisplayMetrics?.Density ?? 1f));

    protected override void OnDestroy()
    {
        _cameraProvider?.UnbindAll();
        _cameraProvider = null;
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
