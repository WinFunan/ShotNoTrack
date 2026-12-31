// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Content;
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

public sealed class AndroidAudioCaptureLauncher : IAudioCaptureLauncher
{
    private const int RequestCode = 0x534E41; // "SNA"

    private readonly Activity _activity;
    private TaskCompletionSource<AudioCaptureResult?>? _pending;

    public AndroidAudioCaptureLauncher(Activity activity)
    {
        _activity = activity;
    }

    public bool IsSupported => true;

    public Task<AudioCaptureResult?> CaptureAsync(AudioCaptureOptions options)
    {
        if (_pending is not null)
        {
            return Task.FromResult<AudioCaptureResult?>(null);
        }

        _pending = new TaskCompletionSource<AudioCaptureResult?>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        try
        {
            var intent = new Intent(_activity, typeof(AudioRecordActivity));
            intent.PutExtra(AudioRecordActivity.ExtraBaseCount, options.BaseCount);
            intent.PutExtra(AudioRecordActivity.ExtraSlotsPerBase, options.SlotsPerBase);
            intent.PutExtra(AudioRecordActivity.ExtraSlotBodySize, options.SlotBodySize);
            intent.PutExtra(AudioRecordActivity.ExtraBaseIndex, options.InitialBaseIndex);
            intent.PutExtra(AudioRecordActivity.ExtraSlotIndex, options.InitialSlotIndex);
            intent.PutExtra(AudioRecordActivity.ExtraMaxSlots, options.MaxSlots);
            intent.PutExtra(AudioRecordActivity.ExtraHideTargetSelectors, options.HideTargetSelectors);
            _activity.StartActivityForResult(intent, RequestCode);
            return _pending.Task;
        }
        catch (Exception ex)
        {
            _pending = null;
            return Task.FromException<AudioCaptureResult?>(ex);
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
            AudioCaptureBridge.Clear();
            return;
        }

        if (resultCode == Result.Ok)
        {
            var bytes = AudioCaptureBridge.PendingData;
            var baseIndex = AudioCaptureBridge.PendingBaseIndex;
            var slotIndex = AudioCaptureBridge.PendingSlotIndex;
            var maxSlots = AudioCaptureBridge.PendingMaxSlots;
            // Detach the hand-off without zeroing the returned buffer; the
            // shared ViewModel owns and clears it after saving.
            AudioCaptureBridge.PendingData = null;
            AudioCaptureBridge.PendingBaseIndex = 0;
            AudioCaptureBridge.PendingSlotIndex = 0;
            AudioCaptureBridge.PendingMaxSlots = 0;

            if (bytes is null || bytes.Length == 0)
            {
                if (bytes is not null)
                {
                    System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
                }

                pending.TrySetResult(null);
                return;
            }

            pending.TrySetResult(new AudioCaptureResult(
                bytes,
                baseIndex,
                slotIndex,
                maxSlots));
        }
        else
        {
            AudioCaptureBridge.Clear();
            pending.TrySetResult(null);
        }
    }
}
