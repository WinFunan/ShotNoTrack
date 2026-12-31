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
            intent.PutExtra(CameraActivity.ExtraSlotBodySize, options.SlotBodySize);
            intent.PutExtra(CameraActivity.ExtraBaseIndex, options.InitialBaseIndex);
            intent.PutExtra(CameraActivity.ExtraSlotIndex, options.InitialSlotIndex);
            intent.PutExtra(
                CameraActivity.ExtraInitialVideoMode,
                options.InitialMode == CameraCaptureMode.Video);
            intent.PutExtra(CameraActivity.ExtraLockBase, options.LockBase);
            intent.PutExtra(CameraActivity.ExtraHideTargetSelectors, options.HideTargetSelectors);
            if (options.AllowedSlotIndices is not null)
            {
                intent.PutExtra(
                    CameraActivity.ExtraAllowedSlots,
                    options.AllowedSlotIndices.ToArray());
            }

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
            CameraCaptureBridge.Clear();
            return;
        }

        if (resultCode == Result.Ok)
        {
            var bytes = CameraCaptureBridge.PendingData;
            var mode = CameraCaptureBridge.PendingMode;
            var baseIndex = CameraCaptureBridge.PendingBaseIndex;
            var slotIndex = CameraCaptureBridge.PendingSlotIndex;
            var maxSlots = CameraCaptureBridge.PendingMaxSlots;
            var shardSlots = CameraCaptureBridge.PendingShardSlots;
            CameraCaptureBridge.PendingData = null;
            CameraCaptureBridge.PendingMode = CameraCaptureMode.Photo;
            CameraCaptureBridge.PendingBaseIndex = 0;
            CameraCaptureBridge.PendingSlotIndex = 0;
            CameraCaptureBridge.PendingMaxSlots = 0;
            CameraCaptureBridge.PendingShardSlots = null;

            if (bytes is null || bytes.Length == 0)
            {
                if (bytes is not null)
                {
                    System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
                }

                pending.TrySetResult(null);
                return;
            }

            pending.TrySetResult(new CameraCaptureResult(
                bytes,
                mode,
                baseIndex,
                slotIndex,
                maxSlots,
                shardSlots));
        }
        else
        {
            CameraCaptureBridge.Clear();
            pending.TrySetResult(null);
        }
    }
}
