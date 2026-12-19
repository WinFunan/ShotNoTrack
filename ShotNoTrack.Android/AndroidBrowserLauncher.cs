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
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) ||
            !uri.AbsolutePath.StartsWith("/WinFunan/ShotNoTrack/", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Blocked external URL.");
        }

        var intent = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(uri.AbsoluteUri));
        intent.AddFlags(ActivityFlags.NewTask);
        if (intent.ResolveActivity(_activity.PackageManager) is null)
        {
            throw new InvalidOperationException("No browser is available.");
        }

        _activity.StartActivity(intent);
    }
}
