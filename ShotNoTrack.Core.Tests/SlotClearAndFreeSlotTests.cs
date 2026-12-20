// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Security.Cryptography;
using System.Text;
using ShotNoTrack.Core;

namespace ShotNoTrack.Core.Tests;

public sealed class SlotClearAndFreeSlotTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        $"shotnotrack-clear-{Guid.NewGuid():N}");

    public SlotClearAndFreeSlotTests()
    {
        Directory.CreateDirectory(_directory);
    }

    private string NewPath(string fileName) => Path.Combine(_directory, fileName);

    [Fact]
    public void ClearSlot_StandaloneSlot_BecomesEmptyAndReusable()
    {
        var config = new VaultConfig(1, 4, 16 * 1024, VaultFlags.AutoMtimeObfuscation);
        var path = NewPath("standalone.vault");
        var recoveryCode = string.Empty;

        using (var vault = Vault.Create(path, "pw", 0, config))
        {
            recoveryCode = vault.TakeRecoveryCode();
            vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("old content"), SlotMediaType.Text);
        }

        using (var vault = Vault.Open(path, recoveryCode))
        using (var session = vault.UnlockBase(0, "pw"))
        {
            var plan = session.GetSlotClearPlan(1);
            Assert.NotNull(plan);
            Assert.Equal(1, plan!.SlotIndex);
            Assert.Equal(SlotMediaType.Text, plan.Type);
            Assert.Empty(plan.ShardSlots);
            Assert.Equal(1, plan.TotalSlotCount);

            var result = session.ClearSlot(1);
            Assert.NotNull(result);
            Assert.Equal(1, result!.SlotIndex);
            Assert.Equal(SlotMediaType.Text, result.Type);
            Assert.Equal(new[] { 1 }, result.ClearedSlots);
            Assert.Null(session.TryGetSlotInfo(1));
            Assert.Null(session.GetSlotClearPlan(1));
            Assert.Null(session.ClearSlot(1));
            Assert.Empty(session.ScanSlots());
            Assert.Equal(new[] { 0, 1, 2, 3 }, session.GetFreeSlots());

            session.SaveSlotIfFree(1, Encoding.UTF8.GetBytes("new content"), SlotMediaType.Text);
            Assert.Equal("new content", Encoding.UTF8.GetString(session.ReadSlot(1)));
        }

        using (var vault = Vault.Open(path, recoveryCode))
        using (var session = vault.UnlockBase(0, "pw"))
        {
            Assert.Equal("new content", Encoding.UTF8.GetString(session.ReadSlot(1)));
            Assert.Null(session.TryGetSlotInfo(0));
        }
    }

    [Fact]
    public void ClearSlot_IndexSlot_ClearsIndexAndAllNonContiguousShards()
    {
        var config = new VaultConfig(1, 8, 16 * 1024, VaultFlags.AutoMtimeObfuscation);
        var path = NewPath("index-group.vault");
        var data = new byte[config.SlotBodySize * 2 + 1234];
        RandomNumberGenerator.Fill(data);
        var shardSlots = new[] { 5, 0, 3 };
        var recoveryCode = string.Empty;

        using (var vault = Vault.Create(path, "pw", 0, config))
        {
            recoveryCode = vault.TakeRecoveryCode();
            vault.SaveShardedMedia(0, 2, SlotMediaType.Video, data, shardSlots);
            vault.SaveSlot(0, 6, Encoding.UTF8.GetBytes("keep me"), SlotMediaType.Text);
        }

        using (var vault = Vault.Open(path, recoveryCode))
        using (var session = vault.UnlockBase(0, "pw"))
        {
            var plan = session.GetSlotClearPlan(2);
            Assert.NotNull(plan);
            Assert.Equal(2, plan!.SlotIndex);
            Assert.Equal(SlotMediaType.Index, plan.Type);
            Assert.Equal(shardSlots, plan.ShardSlots);
            Assert.Equal(4, plan.TotalSlotCount);

            var result = session.ClearSlot(2);
            Assert.NotNull(result);
            Assert.Equal(2, result!.SlotIndex);
            Assert.Equal(SlotMediaType.Index, result.Type);
            Assert.Equal(4, result.ClearedSlots.Count);
            Assert.Contains(2, result.ClearedSlots);
            foreach (var shardSlot in shardSlots)
            {
                Assert.Contains(shardSlot, result.ClearedSlots);
                Assert.Null(session.TryGetSlotInfo(shardSlot));
            }

            Assert.Null(session.TryGetSlotInfo(2));
            var remaining = session.ScanSlots();
            Assert.Single(remaining);
            Assert.Equal(new SlotInfo(6, SlotMediaType.Text, 7), remaining[0]);
            Assert.Equal("keep me", Encoding.UTF8.GetString(session.ReadSlot(6)));
            Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 7 }, session.GetFreeSlots());
            Assert.Null(session.GetSlotClearPlan(2));
            Assert.Null(session.ClearSlot(2));
        }
    }

    [Fact]
    public void ClearSlot_ShardSlot_IsRejectedWithoutModifyingMedia()
    {
        var config = new VaultConfig(1, 4, 16 * 1024, VaultFlags.AutoMtimeObfuscation);
        var path = NewPath("shard-reject.vault");
        var data = new byte[config.SlotBodySize + 1];
        RandomNumberGenerator.Fill(data);

        using var vault = Vault.Create(path, "pw", 0, config);
        vault.SaveShardedMedia(0, 1, SlotMediaType.Photo, data);

        using var session = vault.UnlockBase(0, "pw");
        var plan = session.GetSlotClearPlan(2);
        Assert.NotNull(plan);
        Assert.Equal(SlotMediaType.Shard, plan!.Type);
        Assert.Empty(plan.ShardSlots);

        Assert.Throws<InvalidOperationException>(() => session.ClearSlot(2));
        var read = session.ReadShardedMedia(1);
        try
        {
            Assert.Equal(data, read.Data);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(read.Data);
        }

        Assert.Null(session.TryGetSlotInfo(0));
    }

    [Fact]
    public void ClearSlot_CrashBeforeJournalCommit_PreservesOldSlot()
    {
        var config = new VaultConfig(1, 4, 16 * 1024, VaultFlags.AutoMtimeObfuscation);
        var path = NewPath("clear-before-commit.vault");
        var recoveryCode = string.Empty;

        using (var vault = Vault.Create(path, "pw", 0, config))
        {
            recoveryCode = vault.TakeRecoveryCode();
            vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("old content"), SlotMediaType.Text);
        }

        Vault.FaultHook = point =>
        {
            if (point == "BeforeJournalCommit")
            {
                throw new IOException("simulated power loss before clear commit");
            }
        };

        var crashed = Vault.Open(path, recoveryCode);
        try
        {
            Assert.Throws<IOException>(() => crashed.ClearSlot(0, 1));
        }
        finally
        {
            crashed.Dispose();
            Vault.FaultHook = null;
        }

        using var reopened = Vault.Open(path, recoveryCode);
        using var session = reopened.UnlockBase(0, "pw");
        Assert.Equal("old content", Encoding.UTF8.GetString(session.ReadSlot(1)));
    }

    [Fact]
    public void ClearSlot_CrashDuringApply_RecoversClearedSlot()
    {
        var config = new VaultConfig(1, 4, 16 * 1024, VaultFlags.AutoMtimeObfuscation);
        var path = NewPath("clear-during-apply.vault");
        var recoveryCode = string.Empty;

        using (var vault = Vault.Create(path, "pw", 0, config))
        {
            recoveryCode = vault.TakeRecoveryCode();
            vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("old content"), SlotMediaType.Text);
        }

        Vault.FaultHook = point =>
        {
            if (point == "BetweenSlotWrites")
            {
                throw new IOException("simulated power loss during clear apply");
            }
        };

        var crashed = Vault.Open(path, recoveryCode);
        try
        {
            Assert.Throws<IOException>(() => crashed.ClearSlot(0, 1));
        }
        finally
        {
            crashed.Dispose();
            Vault.FaultHook = null;
        }

        using (var reopened = Vault.Open(path, recoveryCode))
        using (var session = reopened.UnlockBase(0, "pw"))
        {
            reopened.SaveSlot(0, 2, Encoding.UTF8.GetBytes("after recovery"), SlotMediaType.Text);
        }

        using (var reopened = Vault.Open(path, recoveryCode))
        using (var session = reopened.UnlockBase(0, "pw"))
        {
            Assert.Null(session.TryGetSlotInfo(1));
            Assert.Equal("after recovery", Encoding.UTF8.GetString(session.ReadSlot(2)));
        }
    }

    [Fact]
    public void FreeSlots_ExcludeAllOccupiedSlotsIncludingShards()
    {
        var config = new VaultConfig(1, 6, 16 * 1024, VaultFlags.AutoMtimeObfuscation);
        var path = NewPath("free-slots.vault");
        var data = new byte[config.SlotBodySize + 1];
        RandomNumberGenerator.Fill(data);

        using var vault = Vault.Create(path, "pw", 0, config);
        vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("text"), SlotMediaType.Text);
        vault.SaveShardedMedia(0, 2, SlotMediaType.Photo, data);

        using var session = vault.UnlockBase(0, "pw");
        Assert.Equal(new[] { 0, 5 }, session.GetFreeSlots());
        Assert.True(session.IsSlotFree(0));
        Assert.False(session.IsSlotFree(1));
        Assert.False(session.IsSlotFree(2));
        Assert.False(session.IsSlotFree(3));
        Assert.False(session.IsSlotFree(4));
        Assert.True(session.IsSlotFree(5));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.IsSlotFree(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.IsSlotFree(6));
    }

    [Fact]
    public void SaveSlotIfFree_WritesOnlyEmptyStandaloneSlots()
    {
        var config = new VaultConfig(1, 5, 16 * 1024, VaultFlags.AutoMtimeObfuscation);
        var path = NewPath("save-if-free.vault");

        using var vault = Vault.Create(path, "pw", 0, config);
        vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("old"), SlotMediaType.Text);
        vault.SaveShardedMedia(0, 2, SlotMediaType.Photo, new byte[config.SlotBodySize + 1]);

        using var session = vault.UnlockBase(0, "pw");
        session.SaveSlotIfFree(0, Encoding.UTF8.GetBytes("new"), SlotMediaType.Text);
        Assert.Equal("new", Encoding.UTF8.GetString(session.ReadSlot(0)));

        var occupied = Assert.Throws<InvalidOperationException>(
            () => session.SaveSlotIfFree(0, Encoding.UTF8.GetBytes("overwrite"), SlotMediaType.Text));
        Assert.Contains("occupied", occupied.Message);
        Assert.Equal("new", Encoding.UTF8.GetString(session.ReadSlot(0)));

        Assert.Throws<InvalidOperationException>(
            () => session.SaveSlotIfFree(1, Encoding.UTF8.GetBytes("overwrite"), SlotMediaType.Text));
        Assert.Throws<InvalidOperationException>(
            () => session.SaveSlotIfFree(3, Encoding.UTF8.GetBytes("overwrite"), SlotMediaType.Text));
        Assert.Throws<ArgumentException>(
            () => session.SaveSlotIfFree(4, Encoding.UTF8.GetBytes("x"), SlotMediaType.Index));
        Assert.Throws<ArgumentException>(
            () => session.SaveSlotIfFree(3, Encoding.UTF8.GetBytes("x"), SlotMediaType.Shard));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => session.SaveSlotIfFree(5, Encoding.UTF8.GetBytes("x"), SlotMediaType.Text));
        Assert.Throws<ArgumentException>(
            () => session.SaveSlotIfFree(0, Encoding.UTF8.GetBytes("x"), SlotMediaType.Index));
        Assert.Equal("old", Encoding.UTF8.GetString(session.ReadSlot(1)));
    }

    public void Dispose()
    {
        Vault.FaultHook = null;
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup of test temp files.
        }
    }
}
