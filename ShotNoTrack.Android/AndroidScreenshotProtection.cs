// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Views;
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

/// <summary>
/// Applies Android's FLAG_SECURE screenshot/screen-recording protection
/// according to the persisted preference. The preference can only be changed
/// from Settings after the randomized-position verification challenge.
/// </summary>
internal static class AndroidScreenshotProtection
{
    public static void Apply(Activity? activity, bool enabled)
    {
        try
        {
            if (activity is null || activity.IsFinishing || activity.IsDestroyed)
            {
                return;
            }

            var window = activity.Window;
            if (window is null)
            {
                return;
            }

            if (enabled)
            {
                window.SetFlags(WindowManagerFlags.Secure, WindowManagerFlags.Secure);
            }
            else
            {
                window.ClearFlags(WindowManagerFlags.Secure);
            }
        }
        catch (Exception ex)
        {
            // Screenshot protection must never crash the app.
#if DEBUG
            global::Android.Util.Log.Error(
                "ShotNoTrack",
                "Failed to apply screenshot protection: " + ex.Message);
#else
            _ = ex;
#endif
        }
    }

    public static void ApplyCurrentPreference(Activity? activity)
        => Apply(activity, AppPreferences.ScreenshotProtectionEnabled);

    public static void ApplyToDialog(Dialog? dialog)
    {
        try
        {
            var window = dialog?.Window;
            if (window is null)
            {
                return;
            }

            if (AppPreferences.ScreenshotProtectionEnabled)
            {
                // AlertDialog windows do not inherit the Activity's FLAG_SECURE.
                window.SetFlags(WindowManagerFlags.Secure, WindowManagerFlags.Secure);
            }
            else
            {
                window.ClearFlags(WindowManagerFlags.Secure);
            }
        }
        catch
        {
            // Best-effort screenshot protection for the dialog window.
        }
    }
}

public sealed class AndroidScreenshotProtectionController : IScreenshotProtectionController
{
    private readonly Activity _activity;

    public AndroidScreenshotProtectionController(Activity activity)
    {
        _activity = activity;
    }

    public bool IsSupported => true;

    public void Apply(bool enabled)
    {
        _activity.RunOnUiThread(() =>
            AndroidScreenshotProtection.Apply(_activity, enabled));
    }
}
