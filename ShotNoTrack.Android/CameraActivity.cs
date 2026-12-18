// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Content.PM;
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
    private const int CameraPermissionRequest = 1001;

    private PreviewView? _previewView;
    private ImageCapture? _imageCapture;
    private ProcessCameraProvider? _cameraProvider;
    private bool _capturing;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        Title = Localization.Current.CameraTitle;
        Window?.SetFlags(WindowManagerFlags.Secure, WindowManagerFlags.Secure);
        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);

        var root = new FrameLayout(this);

        _previewView = new PreviewView(this);
        root.AddView(
            _previewView,
            new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.MatchParent));

        var captureButton = new Button(this) { Text = Localization.Current.CameraCaptureButton };
        captureButton.Click += (_, _) => Capture();
        var buttonParams = new FrameLayout.LayoutParams(
            420,
            140,
            GravityFlags.Bottom | GravityFlags.CenterHorizontal);
        buttonParams.BottomMargin = 96;
        root.AddView(captureButton, buttonParams);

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

            cameraProvider.BindToLifecycle(this, selector, preview, imageCapture);
            preview.SurfaceProvider = previewView.SurfaceProvider;
        }
        catch (Exception ex)
        {
            Toast.MakeText(this, Localization.Current.CameraStartFailed(ex.Message), ToastLength.Long)?.Show();
            SetResult(Result.Canceled);
            Finish();
        }
    }

    private void Capture()
    {
        var imageCapture = _imageCapture;
        if (_capturing || imageCapture is null)
        {
            return;
        }

        _capturing = true;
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
        SetResult(Result.Ok);
        Finish();
    }

    private void OnCaptureError(Exception ex)
    {
        _capturing = false;
        Toast.MakeText(this, Localization.Current.CaptureFailed(ex.Message), ToastLength.Long)?.Show();
    }

    protected override void OnDestroy()
    {
        _cameraProvider?.UnbindAll();
        _cameraProvider = null;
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
