// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Security.Cryptography;
using System.Text;
using ShotNoTrack.Core;

namespace ShotNoTrack.Core.Tests;

public sealed class VaultTransferTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        $"shotnotrack-transfer-{Guid.NewGuid():N}");

    public VaultTransferTests()
    {
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch
        {
            // Best-effort test cleanup.
        }
    }

    [Fact]
    public void CopyAndMoveSlot_StandaloneSlot_PreservesDataAndClearsOnlySourceOnMove()
    {
        var config = new VaultConfig(2, 4, VaultLayout.MinSlotBodySize);
        var path = Path.Combine(_directory, "single.snt");
        var recoveryCode = string.Empty;
        var payload = Encoding.UTF8.GetBytes("buffer photo payload");

        using (var vault = Vault.Create(path, "base-zero", 0, config))
        {
            recoveryCode = vault.TakeRecoveryCode();
            vault.ActivateBase(1, "base-one");
            vault.SaveSlot(0, 2, payload, SlotMediaType.Text);

            using var source = vault.UnlockBase(0, "base-zero");
            using var destination = vault.UnlockBase(1, "base-one");

            Assert.Equal(1, VaultTransfer.GetRequiredDestinationSlots(source, 2));
            Assert.Equal(0, VaultTransfer.GetRequiredDestinationSlots(source, 0));

            var copied = VaultTransfer.CopySlot(source, 2, destination);
            Assert.False(copied.SourceCleared);
            Assert.Equal(0, copied.DestinationIndexSlot);
            Assert.Equal(SlotMediaType.Text, copied.MediaType);
            Assert.Equal(payload.Length, copied.Length);
            Assert.NotNull(source.TryGetSlotInfo(2));
            Assert.Equal(payload, destination.ReadSlot(copied.DestinationIndexSlot));

            var moved = VaultTransfer.MoveSlot(source, 2, destination);
            Assert.True(moved.SourceCleared);
            Assert.Equal(1, moved.DestinationIndexSlot);
            Assert.Null(source.TryGetSlotInfo(2));
            Assert.Equal(payload, destination.ReadSlot(moved.DestinationIndexSlot));
            Assert.Equal(payload, destination.ReadSlot(copied.DestinationIndexSlot));
        }

        using (var reopened = Vault.Open(path, recoveryCode))
        using (var source = reopened.UnlockBase(0, "base-zero"))
        using (var destination = reopened.UnlockBase(1, "base-one"))
        {
            Assert.Null(source.TryGetSlotInfo(2));
            Assert.Equal(payload, destination.ReadSlot(0));
            Assert.Equal(payload, destination.ReadSlot(1));
        }
    }

    [Fact]
    public void MoveSlot_ShardedVideo_CopiesAllShardsToFreeDestinationSlotsThenClearsSourceGroup()
    {
        var config = new VaultConfig(2, 8, VaultLayout.MinSlotBodySize);
        var path = Path.Combine(_directory, "sharded.snt");
        var recoveryCode = string.Empty;
        var data = new byte[config.SlotBodySize + 777];
        RandomNumberGenerator.Fill(data);

        using (var vault = Vault.Create(path, "base-zero", 0, config))
        {
            recoveryCode = vault.TakeRecoveryCode();
            vault.ActivateBase(1, "base-one");
            vault.SaveSlot(0, 0, Encoding.UTF8.GetBytes("occupied source start"), SlotMediaType.Text);
            vault.SaveShardedMedia(0, 3, SlotMediaType.Video, data, new[] { 6, 1 });

            using var source = vault.UnlockBase(0, "base-zero");
            using var destination = vault.UnlockBase(1, "base-one");

            Assert.Equal(3, VaultTransfer.GetRequiredDestinationSlots(source, 3));
            var moved = VaultTransfer.MoveSlot(source, 3, destination);
            Assert.True(moved.SourceCleared);
            Assert.Equal(SlotMediaType.Video, moved.MediaType);
            Assert.Equal(data.Length, moved.Length);
            Assert.Equal(new[] { 1, 2 }, moved.DestinationShardSlots);
            Assert.Equal(0, moved.DestinationIndexSlot);
            Assert.Null(source.TryGetSlotInfo(3));
            Assert.Null(source.TryGetSlotInfo(6));
            Assert.Null(source.TryGetSlotInfo(1));
            Assert.NotNull(source.TryGetSlotInfo(0));

            var read = destination.ReadShardedMedia(moved.DestinationIndexSlot);
            try
            {
                Assert.Equal(data, read.Data);
                Assert.Equal(new[] { 1, 2 }, read.ShardSlots);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(read.Data);
            }
        }

        using (var reopened = Vault.Open(path, recoveryCode))
        using (var source = reopened.UnlockBase(0, "base-zero"))
        using (var destination = reopened.UnlockBase(1, "base-one"))
        {
            Assert.Null(source.TryGetSlotInfo(3));
            var read = destination.ReadShardedMedia(0);
            try
            {
                Assert.Equal(data, read.Data);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(read.Data);
            }
        }
    }

    [Fact]
    public void MoveSlot_WhenDestinationFull_FailsWithoutClearingSource()
    {
        var config = new VaultConfig(2, 4, VaultLayout.MinSlotBodySize);
        var path = Path.Combine(_directory, "full.snt");
        var payload = Encoding.UTF8.GetBytes("keep source");

        using var vault = Vault.Create(path, "base-zero", 0, config);
        vault.ActivateBase(1, "base-one");
        vault.SaveSlot(0, 0, payload, SlotMediaType.Text);
        for (var slot = 0; slot < config.SlotsPerBase; slot++)
        {
            vault.SaveSlot(1, slot, Encoding.UTF8.GetBytes($"destination-{slot}"), SlotMediaType.Text);
        }

        using var source = vault.UnlockBase(0, "base-zero");
        using var destination = vault.UnlockBase(1, "base-one");

        var ex = Assert.Throws<InsufficientSlotsException>(() => VaultTransfer.MoveSlot(source, 0, destination));
        Assert.Equal(1, ex.RequiredSlots);
        Assert.Equal(0, ex.AvailableSlots);
        Assert.Equal(payload, source.ReadSlot(0));
    }

    [Fact]
    public void TransferSlot_RejectsDirectShardAndCrossVaultSessions()
    {
        var config = new VaultConfig(2, 4, VaultLayout.MinSlotBodySize);
        var pathA = Path.Combine(_directory, "a.snt");
        var pathB = Path.Combine(_directory, "b.snt");
        var data = new byte[config.SlotBodySize + 12];

        using var vaultA = Vault.Create(pathA, "a0", 0, config);
        vaultA.ActivateBase(1, "a1");
        vaultA.SaveShardedMedia(0, 0, SlotMediaType.Video, data, new[] { 2, 3 });
        using var vaultB = Vault.Create(pathB, "b0", 0, config);
        vaultB.ActivateBase(1, "b1");

        using var source = vaultA.UnlockBase(0, "a0");
        using var destination = vaultA.UnlockBase(1, "a1");
        using var otherDestination = vaultB.UnlockBase(1, "b1");

        Assert.Throws<InvalidOperationException>(() => VaultTransfer.CopySlot(source, 2, destination));
        Assert.Throws<ArgumentException>(() => VaultTransfer.CopySlot(source, 0, otherDestination));
    }
}
