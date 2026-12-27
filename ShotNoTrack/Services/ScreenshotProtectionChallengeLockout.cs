// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
namespace ShotNoTrack.Services;

/// <summary>
/// Failure lockout policy for the screenshot-protection challenge.
/// Every fifth failure freezes the challenge for 10 seconds. Once the
/// cumulative failure count reaches 100, every subsequent fifth failure
/// freezes it for 1 hour instead; completing the challenge resets the count.
/// </summary>
public static class ScreenshotProtectionChallengeLockout
{
    public const int FailuresPerLockout = 5;
    public const int LongLockoutFailureCount = 100;
    public const int ShortLockoutSeconds = 10;
    public const int LongLockoutHours = 1;

    public static readonly TimeSpan ShortLockout = TimeSpan.FromSeconds(ShortLockoutSeconds);
    public static readonly TimeSpan LongLockout = TimeSpan.FromHours(LongLockoutHours);

    public static TimeSpan GetLockoutDuration(int failureCount)
    {
        if (failureCount <= 0 || failureCount % FailuresPerLockout != 0)
        {
            return TimeSpan.Zero;
        }

        return failureCount >= LongLockoutFailureCount ? LongLockout : ShortLockout;
    }
}
