// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Views;
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

/// <summary>
/// Applies Android's View.importantForAccessibility policy to hide the
/// app's own windows from accessibility services. This is a best-effort
/// defense: it uses the standard NoHideDescendants mechanism, which stops
/// TalkBack and similar services from reading or operating app UI nodes.
/// </summary>
internal static class AndroidAccessibilityPrivacy
{
    public static void ApplyToWindow(Activity? activity, bool allowAccessibility)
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

            decor.ImportantForAccessibility = allowAccessibility
                ? ImportantForAccessibility.Auto
                : ImportantForAccessibility.NoHideDescendants;
        }
        catch
        {
            // Accessibility hardening must never crash the app.
        }
    }

    public static void ApplyCurrentPreferenceToNonOobeActivity(Activity? activity)
    {
        ApplyToWindow(activity, allowAccessibility: !AppPreferences.AccessibilityBlocked);
    }

    public static void ApplyCurrentPreferenceToDialog(Dialog? dialog)
    {
        try
        {
            var decor = dialog?.Window?.DecorView;
            if (decor is null)
            {
                return;
            }

            decor.ImportantForAccessibility = AppPreferences.AccessibilityBlocked
                ? ImportantForAccessibility.NoHideDescendants
                : ImportantForAccessibility.Auto;
        }
        catch
        {
            // Dialog may already be dismissing.
        }
    }
}

public sealed class AndroidAccessibilityPrivacyController : IAccessibilityPrivacyController
{
    private readonly Activity _activity;

    public AndroidAccessibilityPrivacyController(Activity activity)
    {
        _activity = activity;
    }

    public bool IsSupported => true;

    public void Apply(bool blockAccessibility, bool allowOobe)
    {
        _activity.RunOnUiThread(() =>
        {
            // OOBE remains accessible while blocking is on so that a screen
            // reader user can reach the option that turns blocking off.
            AndroidAccessibilityPrivacy.ApplyToWindow(
                _activity,
                allowAccessibility: !blockAccessibility || allowOobe);
        });
    }
}
