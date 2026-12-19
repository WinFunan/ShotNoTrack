// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using ShotNoTrack.Core;

namespace ShotNoTrack.Core.Tests;

public sealed class VaultHeaderSessionTests : IDisposable
{
    private readonly Func<DateTimeOffset> _originalClock = VaultHeaderSession.Clock;

    [Fact]
    public void StoreAndGet_RoundTripsWithinGracePeriod()
    {
        var now = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        VaultHeaderSession.Clock = () => now;
        VaultHeaderSession.Clear();

        var key = new byte[32];
        Random.Shared.NextBytes(key);
        VaultHeaderSession.Store("vault-a", key);

        Assert.True(VaultHeaderSession.TryGet("vault-a", out var restored));
        Assert.Equal(key, restored);
        Assert.False(VaultHeaderSession.TryGet("vault-b", out _));

        VaultHeaderSession.Clear();
        Assert.False(VaultHeaderSession.TryGet("vault-a", out _));
    }

    [Fact]
    public void Get_ExpiresAfterGracePeriod()
    {
        var now = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        VaultHeaderSession.Clock = () => now;
        VaultHeaderSession.Clear();

        var key = new byte[32];
        Random.Shared.NextBytes(key);
        VaultHeaderSession.Store("vault-a", key);

        now += VaultHeaderSession.GracePeriod - TimeSpan.FromSeconds(1);
        Assert.True(VaultHeaderSession.TryGet("vault-a", out var stillValid));
        Assert.Equal(key, stillValid);

        now += TimeSpan.FromSeconds(2);
        Assert.False(VaultHeaderSession.TryGet("vault-a", out _));
        Assert.False(VaultHeaderSession.TryGet("vault-a", out _));
    }

    public void Dispose()
    {
        VaultHeaderSession.Clock = _originalClock;
        VaultHeaderSession.Clear();
    }
}
