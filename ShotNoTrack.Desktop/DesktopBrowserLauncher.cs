// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Diagnostics;
using ShotNoTrack.Services;

namespace ShotNoTrack.Desktop;

/// <summary>
/// Opens only the project's allow-listed GitHub pages in the default browser.
/// </summary>
public sealed class DesktopBrowserLauncher : IExternalBrowserLauncher
{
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

        Process.Start(new ProcessStartInfo(uri.AbsoluteUri)
        {
            UseShellExecute = true,
        });
    }
}
