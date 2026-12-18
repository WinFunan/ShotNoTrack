// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Content;
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

public sealed class AndroidCameraCaptureLauncher : ICameraCaptureLauncher
{
    private const int RequestCode = 0x534E54; // "SNT"

    private readonly Activity _activity;
    private TaskCompletionSource<byte[]?>? _pending;

    public AndroidCameraCaptureLauncher(Activity activity)
    {
        _activity = activity;
    }

    public bool IsSupported => true;

    public Task<byte[]?> CaptureAsync()
    {
        if (_pending is not null)
        {
            return Task.FromResult<byte[]?>(null);
        }

        _pending = new TaskCompletionSource<byte[]?>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        try
        {
            var intent = new Intent(_activity, typeof(CameraActivity));
            _activity.StartActivityForResult(intent, RequestCode);
            return _pending.Task;
        }
        catch (Exception ex)
        {
            _pending = null;
            return Task.FromException<byte[]?>(ex);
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
            return;
        }

        if (resultCode == Result.Ok)
        {
            var bytes = CameraCaptureBridge.PendingJpeg;
            CameraCaptureBridge.PendingJpeg = null;
            pending.TrySetResult(bytes);
        }
        else
        {
            pending.TrySetResult(null);
        }
    }
}
