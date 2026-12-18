// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
namespace ShotNoTrack.Services;

/// <summary>
/// In-memory only state for Danger Mode. It is intentionally never persisted
/// to disk, so every fresh app start begins with Danger Mode disabled.
/// </summary>
public static class DangerModeState
{
    public static bool IsEnabled { get; set; }
}
