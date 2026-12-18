// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Content;
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

public sealed class AndroidBrowserLauncher : IExternalBrowserLauncher
{
    private readonly Activity _activity;

    public AndroidBrowserLauncher(Activity activity)
    {
        _activity = activity;
    }

    public bool IsSupported => true;

    public void Open(string url)
    {
        var intent = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(url));
        intent.AddFlags(ActivityFlags.NewTask);
        _activity.StartActivity(intent);

        // Avalonia 12.2.1 can leave the GPL/EGL surface black after it was
        // destroyed while the external browser was in the foreground (notably
        // on Android 10). Recreate this activity once when it resumes.
        if (_activity is MainActivity mainActivity)
        {
            mainActivity.RelaunchOnNextResume = true;
        }
    }
}
