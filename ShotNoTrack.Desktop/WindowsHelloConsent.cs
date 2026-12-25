// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Diagnostics;
using Windows.Security.Credentials.UI;

namespace ShotNoTrack.Desktop;

/// <summary>
/// Windows Hello user-presence gate for the CNG header-key wrap/unwrap path.
/// Uses the WinRT UserConsentVerifierInterop API with the active Avalonia
/// window handle so the prompt is correctly parented in a desktop process.
/// Returns false for every non-verified result (cancelled, unavailable,
/// not configured, failed); callers must fail closed to recovery-key entry.
/// </summary>
internal static class WindowsHelloConsent
{
    public static async Task<bool> VerifyAsync(IntPtr windowHandle, string message)
    {
        if (!OperatingSystem.IsWindows() || windowHandle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var availability = await UserConsentVerifier.CheckAvailabilityAsync();
            if (availability != UserConsentVerifierAvailability.Available)
            {
                Debug.WriteLine($"Windows Hello unavailable: {availability}");
                return false;
            }

            var result = await UserConsentVerifierInterop.RequestVerificationForWindowAsync(
                windowHandle,
                message);
            return result == UserConsentVerificationResult.Verified;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Windows Hello consent failed: {ex.Message}");
            return false;
        }
    }
}
