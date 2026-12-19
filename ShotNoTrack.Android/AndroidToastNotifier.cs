// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Widget;
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

/// <summary>
/// Minimal Android Toast wrapper for user-visible confirmations such as the
/// slot range occupied by a newly saved video.
/// </summary>
public sealed class AndroidToastNotifier : IToastNotifier
{
    private readonly Activity _activity;

    public AndroidToastNotifier(Activity activity)
    {
        _activity = activity;
    }

    public bool IsSupported => true;

    public void Show(string message)
    {
        if (string.IsNullOrWhiteSpace(message) ||
            _activity.IsFinishing ||
            _activity.IsDestroyed)
        {
            return;
        }

        _activity.RunOnUiThread(() =>
        {
            if (_activity.IsFinishing || _activity.IsDestroyed)
            {
                return;
            }

            Toast.MakeText(_activity, message, ToastLength.Long)?.Show();
        });
    }
}
