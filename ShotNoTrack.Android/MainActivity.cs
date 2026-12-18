// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Avalonia.Android;
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

[Activity(
    Label = "Shot No Track",
    Theme = "@style/MyTheme.NoActionBar",
    Icon = "@drawable/icon",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public class MainActivity : AvaloniaMainActivity
{
    private const string LogTag = "ShotNoTrack";
    private AndroidCameraCaptureLauncher? _cameraLauncher;

    internal bool RelaunchOnNextResume { get; set; }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        global::Android.Util.Log.Info(LogTag, "MainActivity.OnCreate begin");
        base.OnCreate(savedInstanceState);
        global::Android.Util.Log.Info(LogTag, "MainActivity.OnCreate after base");

        // Keep decrypted media out of the recent-apps thumbnail and screenshots.
        Window?.SetFlags(WindowManagerFlags.Secure, WindowManagerFlags.Secure);

        _cameraLauncher = new AndroidCameraCaptureLauncher(this);
        PlatformServices.Camera = _cameraLauncher;
        PlatformServices.Browser = new AndroidBrowserLauncher(this);
        global::Android.Util.Log.Info(LogTag, "MainActivity.OnCreate end");
    }

    protected override void OnResume()
    {
        base.OnResume();
        global::Android.Util.Log.Info(LogTag, "MainActivity.OnResume");

        if (RelaunchOnNextResume)
        {
            RelaunchOnNextResume = false;
            global::Android.Util.Log.Info(LogTag, "MainActivity.OnResume: recreating after external browser");
            Recreate();
        }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        _cameraLauncher?.HandleActivityResult(requestCode, resultCode, data);
    }
}

