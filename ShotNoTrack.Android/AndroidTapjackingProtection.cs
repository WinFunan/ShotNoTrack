// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Views;
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

/// <summary>
/// Applies Android's View.setFilterTouchesWhenObscured policy to sensitive
/// windows so touches that pass through another app's overlay are discarded.
/// This is a best-effort defense against tapjacking; the option is enabled by
/// default and can be turned off in OOBE or Settings.
/// </summary>
internal static class AndroidTapjackingProtection
{
    public static void ApplyToWindow(Activity? activity, bool enabled)
    {
        try
        {
            if (activity is null || activity.IsFinishing || activity.IsDestroyed)
            {
                return;
            }

            var decor = activity.Window?.DecorView;
            if (decor is null)
            {
                return;
            }

            ApplyToDecorAndContent(decor, enabled);
#if DEBUG
            global::Android.Util.Log.Error(
                "ShotNoTrack",
                $"Tapjacking protection enabled={enabled} decor={decor.FilterTouchesWhenObscured}");
#endif
        }
        catch (Exception ex)
        {
            // Tapjacking hardening must never crash the app.
#if DEBUG
            global::Android.Util.Log.Error(
                "ShotNoTrack",
                "Failed to apply tapjacking protection: " + ex.Message);
#else
            _ = ex;
#endif
        }
    }

    public static void ApplyCurrentPreferenceToActivity(Activity? activity)
        => ApplyToWindow(activity, AppPreferences.TapjackingProtectionEnabled);

    public static void ApplyCurrentPreferenceToDialog(Dialog? dialog)
    {
        try
        {
            var decor = dialog?.Window?.DecorView;
            if (decor is null)
            {
                return;
            }

            ApplyToDecorAndContent(decor, AppPreferences.TapjackingProtectionEnabled);
        }
        catch
        {
            // Dialog may already be dismissing.
        }
    }

    private static void ApplyToDecorAndContent(View decor, bool enabled)
    {
        // The .NET Android binding exposes Java's setFilterTouchesWhenObscured
        // as the FilterTouchesWhenObscured property.
        decor.FilterTouchesWhenObscured = enabled;
        var content = decor.FindViewById(global::Android.Resource.Id.Content);
        if (content is not null)
        {
            content.FilterTouchesWhenObscured = enabled;
        }
    }
}

public sealed class AndroidTapjackingProtectionController : ITapjackingProtectionController
{
    private readonly Activity _activity;

    public AndroidTapjackingProtectionController(Activity activity)
    {
        _activity = activity;
    }

    public bool IsSupported => true;

    public void Apply(bool enabled)
    {
        _activity.RunOnUiThread(() =>
            AndroidTapjackingProtection.ApplyToWindow(_activity, enabled));
    }
}
