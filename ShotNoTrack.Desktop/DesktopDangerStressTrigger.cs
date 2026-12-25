// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using ShotNoTrack.Services;

namespace ShotNoTrack.Desktop;

internal sealed class DesktopDangerStressTrigger : IDangerStressTrigger
{
    private readonly Action _trigger;

    public DesktopDangerStressTrigger(Action trigger)
    {
        _trigger = trigger;
    }

    public bool IsSupported => true;

    public void Trigger() => _trigger();
}
