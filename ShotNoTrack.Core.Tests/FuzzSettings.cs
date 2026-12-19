// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
namespace ShotNoTrack.Core.Tests;

/// <summary>
/// Optional local fuzz stress multiplier. CI runs with the default scale (1);
/// developers can run extended deterministic fuzzing without changing tests:
/// SHOTNOTRACK_FUZZ_SCALE=20 dotnet test ... --filter "FullyQualifiedName~Fuzz"
/// </summary>
internal static class FuzzSettings
{
    public const int MaxScale = 100;

    public static int Scale { get; } = ReadScale();

    public static int Iterations(int baseline) => checked(baseline * Scale);

    private static int ReadScale()
    {
        var value = Environment.GetEnvironmentVariable("SHOTNOTRACK_FUZZ_SCALE");
        if (int.TryParse(value, out var scale))
        {
            return Math.Clamp(scale, 1, MaxScale);
        }

        return 1;
    }
}
