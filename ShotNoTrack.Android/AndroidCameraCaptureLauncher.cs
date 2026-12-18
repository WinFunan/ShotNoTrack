// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Content;
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

public sealed class AndroidCameraCaptureLauncher : ICameraCaptureLauncher
{
    private const int RequestCode = 0x534E54; // "SNT"

    private readonly Activity _activity;
    private TaskCompletionSource<CameraCaptureResult?>? _pending;

    public AndroidCameraCaptureLauncher(Activity activity)
    {
        _activity = activity;
    }

    public bool IsSupported => true;

    public Task<CameraCaptureResult?> CaptureAsync(CameraCaptureOptions options)
    {
        if (_pending is not null)
        {
            return Task.FromResult<CameraCaptureResult?>(null);
        }

        _pending = new TaskCompletionSource<CameraCaptureResult?>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        try
        {
            var intent = new Intent(_activity, typeof(CameraActivity));
            intent.PutExtra(CameraActivity.ExtraBaseCount, options.BaseCount);
            intent.PutExtra(CameraActivity.ExtraSlotsPerBase, options.SlotsPerBase);
            intent.PutExtra(CameraActivity.ExtraBaseIndex, options.InitialBaseIndex);
            intent.PutExtra(CameraActivity.ExtraSlotIndex, options.InitialSlotIndex);
            _activity.StartActivityForResult(intent, RequestCode);
            return _pending.Task;
        }
        catch (Exception ex)
        {
            _pending = null;
            return Task.FromException<CameraCaptureResult?>(ex);
        }
    }

    public void HandleActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestCode)
        {
            return;
        }

        var pending = _pending;
        _pending = null;

        if (pending is null)
        {
            ClearPendingBridge();
            return;
        }

        if (resultCode == Result.Ok)
        {
            var bytes = CameraCaptureBridge.PendingJpeg;
            var baseIndex = CameraCaptureBridge.PendingBaseIndex;
            var slotIndex = CameraCaptureBridge.PendingSlotIndex;
            ClearPendingBridge();

            if (bytes is null || bytes.Length == 0)
            {
                pending.TrySetResult(null);
                return;
            }

            pending.TrySetResult(new CameraCaptureResult(bytes, baseIndex, slotIndex));
        }
        else
        {
            ClearPendingBridge();
            pending.TrySetResult(null);
        }
    }

    private static void ClearPendingBridge()
    {
        CameraCaptureBridge.PendingJpeg = null;
        CameraCaptureBridge.PendingBaseIndex = 0;
        CameraCaptureBridge.PendingSlotIndex = 0;
    }
}
