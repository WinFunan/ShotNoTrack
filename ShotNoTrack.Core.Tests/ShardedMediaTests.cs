// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Security.Cryptography;
using System.Text;
using ShotNoTrack.Core;

namespace ShotNoTrack.Core.Tests;

public sealed class ShardedMediaTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        $"shotnotrack-shard-{Guid.NewGuid():N}");

    public ShardedMediaTests()
    {
        Directory.CreateDirectory(_directory);
    }

    private string NewPath(string fileName) => Path.Combine(_directory, fileName);

    [Fact]
    public void ShardedMedia_PhotoAndVideo_RoundTripAcrossShards()
    {
        var config = new VaultConfig(1, 10, 16 * 1024, VaultFlags.AutoMtimeObfuscation);
        var path = NewPath("sharded.vault");
        var random = new Random(20261220);
        var video = new byte[config.SlotBodySize * 2 + 1234];
        random.NextBytes(video);
        var photo = new byte[config.SlotBodySize * 2];
        random.NextBytes(photo);
        var recoveryCode = string.Empty;

        using (var vault = Vault.Create(path, "pw", 0, config))
        {
            recoveryCode = vault.TakeRecoveryCode();
            var videoResult = vault.SaveShardedMedia(0, 1, SlotMediaType.Video, video);
            Assert.Equal(1, videoResult.IndexSlot);
            Assert.Equal(SlotMediaType.Video, videoResult.MediaType);
            Assert.Equal(video.Length, videoResult.TotalLength);
            Assert.Equal(new[] { 2, 3, 4 }, videoResult.ShardSlots);

            var photoResult = vault.SaveShardedMedia(0, 5, SlotMediaType.Photo, photo);
            Assert.Equal(5, photoResult.IndexSlot);
            Assert.Equal(SlotMediaType.Photo, photoResult.MediaType);
            Assert.Equal(photo.Length, photoResult.TotalLength);
            Assert.Equal(new[] { 6, 7 }, photoResult.ShardSlots);
        }

        using (var vault = Vault.Open(path, recoveryCode))
        using (var session = vault.UnlockBase(0, "pw"))
        {
            var slots = session.ScanSlots();
            Assert.Equal(7, slots.Count);
            Assert.Equal(
                new[]
                {
                    new SlotInfo(1, SlotMediaType.Index, ShardedMediaFormat.HeaderSize + 3 * sizeof(int)),
                    new SlotInfo(2, SlotMediaType.Shard, config.SlotBodySize),
                    new SlotInfo(3, SlotMediaType.Shard, config.SlotBodySize),
                    new SlotInfo(4, SlotMediaType.Shard, 1234),
                    new SlotInfo(5, SlotMediaType.Index, ShardedMediaFormat.HeaderSize + 2 * sizeof(int)),
                    new SlotInfo(6, SlotMediaType.Shard, config.SlotBodySize),
                    new SlotInfo(7, SlotMediaType.Shard, config.SlotBodySize),
                },
                slots);

            var readVideo = session.ReadShardedMedia(1);
            Assert.Equal(1, readVideo.IndexSlot);
            Assert.Equal(SlotMediaType.Video, readVideo.MediaType);
            Assert.Equal(video.Length, readVideo.TotalLength);
            Assert.Equal(new[] { 2, 3, 4 }, readVideo.ShardSlots);
            Assert.Equal(video, readVideo.Data);
            CryptographicOperations.ZeroMemory(readVideo.Data);

            var readPhoto = session.ReadShardedMedia(5);
            Assert.Equal(SlotMediaType.Photo, readPhoto.MediaType);
            Assert.Equal(photo.Length, readPhoto.TotalLength);
            Assert.Equal(new[] { 6, 7 }, readPhoto.ShardSlots);
            Assert.Equal(photo, readPhoto.Data);
            CryptographicOperations.ZeroMemory(readPhoto.Data);

            Assert.Equal(SlotMediaType.Shard, session.ReadSlotWithInfo(2).Info.Type);
            Assert.Equal(SlotMediaType.Index, session.TryGetSlotInfo(1)?.Type);
            Assert.Equal(SlotMediaType.Shard, session.TryGetSlotInfo(2)?.Type);
            Assert.Null(session.TryGetSlotInfo(0));
            Assert.Null(session.TryGetSlotInfo(8));
            Assert.Throws<ArgumentOutOfRangeException>(() => session.TryGetSlotInfo(10));
            Assert.Throws<InvalidDataException>(() => session.ReadShardedMedia(2));
            Assert.Throws<InvalidDataException>(() => session.ReadShardedMedia(4));
            Assert.Throws<ArgumentOutOfRangeException>(() => session.ReadShardedMedia(10));

            // Replacing one shard breaks reassembly cleanly instead of returning
            // corrupted media.
            vault.SaveSlot(0, 3, Encoding.UTF8.GetBytes("broken"), SlotMediaType.Text);
            Assert.Throws<InvalidDataException>(() => session.ReadShardedMedia(1));

            // The unmodified photo remains independently readable.
            var stillGood = session.ReadShardedMedia(5);
            Assert.Equal(photo, stillGood.Data);
            CryptographicOperations.ZeroMemory(stillGood.Data);
        }
    }

    [Fact]
    public void ShardedMedia_ExplicitNonContiguousShardSlots_RoundTrip()
    {
        var config = new VaultConfig(1, 8, 16 * 1024, VaultFlags.AutoMtimeObfuscation);
        var path = NewPath("noncontiguous.vault");
        var data = new byte[config.SlotBodySize * 2 + 1234];
        RandomNumberGenerator.Fill(data);
        var shardSlots = new[] { 7, 0, 5 };
        var recoveryCode = string.Empty;

        using (var vault = Vault.Create(path, "pw", 0, config))
        {
            recoveryCode = vault.TakeRecoveryCode();
            var result = vault.SaveShardedMedia(0, 3, SlotMediaType.Video, data, shardSlots);
            Assert.Equal(3, result.IndexSlot);
            Assert.Equal(shardSlots, result.ShardSlots);
            Assert.Equal(data.Length, result.TotalLength);
        }

        using (var vault = Vault.Open(path, recoveryCode))
        using (var session = vault.UnlockBase(0, "pw"))
        {
            var slots = session.ScanSlots();
            Assert.Equal(4, slots.Count);
            Assert.Contains(slots, s => s.Index == 3 && s.Type == SlotMediaType.Index);
            foreach (var shardSlot in shardSlots)
            {
                Assert.Contains(slots, s => s.Index == shardSlot && s.Type == SlotMediaType.Shard);
            }

            var read = session.ReadShardedMedia(3);
            Assert.Equal(SlotMediaType.Video, read.MediaType);
            Assert.Equal(shardSlots, read.ShardSlots);
            Assert.Equal(data, read.Data);
            CryptographicOperations.ZeroMemory(read.Data);
        }
    }

    [Fact]
    public void SaveShardedMedia_ExplicitSlotList_Validation()
    {
        var config = new VaultConfig(1, 4, 16 * 1024, VaultFlags.AutoMtimeObfuscation);
        var path = NewPath("explicit-invalid.vault");
        var data = new byte[config.SlotBodySize + 1];
        using var vault = Vault.Create(path, "pw", 0, config);

        Assert.Throws<ArgumentException>(
            () => vault.SaveShardedMedia(0, 0, SlotMediaType.Photo, data, new[] { 2 }));
        Assert.Throws<ArgumentException>(
            () => vault.SaveShardedMedia(0, 0, SlotMediaType.Photo, data, new[] { 0, 2 }));
        Assert.Throws<ArgumentException>(
            () => vault.SaveShardedMedia(0, 0, SlotMediaType.Photo, data, new[] { 2, 2 }));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => vault.SaveShardedMedia(0, 0, SlotMediaType.Photo, data, new[] { 2, 4 }));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => vault.SaveShardedMedia(0, 0, SlotMediaType.Photo, data, new[] { 2, -1 }));
        Assert.Throws<ArgumentNullException>(
            () => vault.SaveShardedMedia(0, 0, SlotMediaType.Photo, data, null!));

        using var session = vault.UnlockBase(0, "pw");
        Assert.Empty(session.ScanSlots());
    }

    [Fact]
    public void SaveShardedMedia_InsufficientSlots_DoesNotPartiallyWrite()
    {
        var config = new VaultConfig(1, 4, 16 * 1024, VaultFlags.AutoMtimeObfuscation);
        var path = NewPath("insufficient.vault");
        using var vault = Vault.Create(path, "pw", 0, config);

        // 4 shards + 1 index = 5 slots needed, but slots 1..3 are available.
        var exception = Assert.Throws<InsufficientSlotsException>(
            () => vault.SaveShardedMedia(
                0,
                1,
                SlotMediaType.Video,
                new byte[config.SlotBodySize * 4]));
        Assert.Equal(5, exception.RequiredSlots);
        Assert.Equal(3, exception.AvailableSlots);
        Assert.Equal(1, exception.StartSlotIndex);

        using var session = vault.UnlockBase(0, "pw");
        Assert.Empty(session.ScanSlots());

        // A payload that fits (index + 2 shards) still writes normally.
        var fits = new byte[config.SlotBodySize + 1];
        RandomNumberGenerator.Fill(fits);
        var result = vault.SaveShardedMedia(0, 1, SlotMediaType.Photo, fits);
        Assert.Equal(new[] { 2, 3 }, result.ShardSlots);
        var read = session.ReadShardedMedia(1);
        Assert.Equal(fits, read.Data);
        CryptographicOperations.ZeroMemory(read.Data);
    }

    [Fact]
    public void ShardedMedia_InvalidArguments_AreRejected()
    {
        var config = new VaultConfig(1, 4, 16 * 1024, VaultFlags.AutoMtimeObfuscation);
        var path = NewPath("invalid.vault");
        using var vault = Vault.Create(path, "pw", 0, config);

        Assert.Throws<ArgumentException>(
            () => vault.SaveShardedMedia(0, 0, SlotMediaType.Text, new byte[1]));
        Assert.Throws<ArgumentException>(
            () => vault.SaveShardedMedia(0, 0, SlotMediaType.Index, new byte[1]));
        Assert.Throws<ArgumentException>(
            () => vault.SaveShardedMedia(0, 0, SlotMediaType.Shard, new byte[1]));
        Assert.Throws<ArgumentException>(
            () => vault.SaveShardedMedia(0, 0, SlotMediaType.Photo, ReadOnlySpan<byte>.Empty));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => vault.SaveShardedMedia(1, 0, SlotMediaType.Photo, new byte[1]));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => vault.SaveShardedMedia(0, -1, SlotMediaType.Photo, new byte[1]));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => vault.SaveShardedMedia(0, 4, SlotMediaType.Photo, new byte[1]));

        using var session = vault.UnlockBase(0, "pw");
        Assert.Empty(session.ScanSlots());
    }

    [Fact]
    public void MediaSlotSizing_MatchesSingleAndShardedLayoutBoundaries()
    {
        const int slotSize = 16 * 1024;
        Assert.Equal(1, MediaSlotSizing.GetRequiredSlots(1, slotSize));
        Assert.Equal(1, MediaSlotSizing.GetRequiredSlots(slotSize, slotSize));
        Assert.Equal(3, MediaSlotSizing.GetRequiredSlots(slotSize + 1, slotSize));
        Assert.Equal(3, MediaSlotSizing.GetRequiredSlots(slotSize * 2, slotSize));
        Assert.Equal(4, MediaSlotSizing.GetRequiredSlots(slotSize * 2 + 1, slotSize));

        Assert.Equal(slotSize, MediaSlotSizing.GetMaxMediaBytes(1, slotSize));
        Assert.Equal(slotSize, MediaSlotSizing.GetMaxMediaBytes(2, slotSize));
        Assert.Equal(slotSize * 2L, MediaSlotSizing.GetMaxMediaBytes(3, slotSize));
        Assert.Equal(slotSize * 9L, MediaSlotSizing.GetMaxMediaBytes(10, slotSize));

        for (var maxSlots = 1; maxSlots <= 10; maxSlots++)
        {
            var maxBytes = (int)MediaSlotSizing.GetMaxMediaBytes(maxSlots, slotSize);
            Assert.True(MediaSlotSizing.GetRequiredSlots(maxBytes, slotSize) <= maxSlots);
            Assert.True(MediaSlotSizing.GetRequiredSlots(maxBytes + 1, slotSize) > maxSlots);
        }

        Assert.Throws<ArgumentOutOfRangeException>(
            () => MediaSlotSizing.GetRequiredSlots(0, slotSize));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => MediaSlotSizing.GetRequiredSlots(1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => MediaSlotSizing.GetMaxMediaBytes(0, slotSize));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => MediaSlotSizing.GetMaxMediaBytes(1, 0));

        Assert.Equal(4_000_000, MediaSlotSizing.DefaultVideoEncodingBitRate);
        Assert.Equal(500_000, MediaSlotSizing.DefaultVideoBytesPerSecond);
        Assert.Equal(0, MediaSlotSizing.EstimateVideoSeconds(0, 600));
        Assert.Equal(1, MediaSlotSizing.EstimateVideoSeconds(1, 600));
        Assert.Equal(4, MediaSlotSizing.EstimateVideoSeconds(2 * 1024 * 1024, 600));
        Assert.Equal(20, MediaSlotSizing.EstimateVideoSeconds(10 * 1024 * 1024, 600));
        Assert.Equal(30, MediaSlotSizing.EstimateVideoSeconds(60L * 500_000, 30));
        Assert.Equal(536, MediaSlotSizing.EstimateVideoSeconds(256L * 1024 * 1024, 600));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => MediaSlotSizing.EstimateVideoSeconds(1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => MediaSlotSizing.EstimateVideoSeconds(1, 60, 0));
    }

    [Fact]
    public void ShardedMediaFormat_MalformedPayloads_NeverThrowUnexpected()
    {
        var random = new Random(0x51A2D);
        var validShards = new[] { 2, 3, 4 };
        var valid = ShardedMediaFormat.Build(
            SlotMediaType.Video,
            16 * 1024 * 2 + 1234,
            16 * 1024,
            1,
            validShards);

        for (var i = 0; i < 500; i++)
        {
            var payload = ShardedMediaFormat.Build(
                (i & 1) == 0 ? SlotMediaType.Photo : SlotMediaType.Video,
                16 * 1024 + i,
                16 * 1024,
                1,
                new[] { 2, 3 });
            // Mutate one random byte and ensure Parse either succeeds with a
            // consistent result or throws InvalidDataException only.
            var mutated = (byte[])payload.Clone();
            mutated[random.Next(mutated.Length)] ^= (byte)random.Next(1, 256);
            var thrown = Record.Exception(
                () => ShardedMediaFormat.Parse(mutated, 8, 16 * 1024, 1));
            if (thrown is not null)
            {
                Assert.IsType<InvalidDataException>(thrown);
            }
        }

        for (var i = 0; i < 300; i++)
        {
            var garbage = new byte[random.Next(0, 160)];
            random.NextBytes(garbage);
            var thrown = Record.Exception(
                () => ShardedMediaFormat.Parse(garbage, 8, 16 * 1024, 1));
            if (thrown is not null)
            {
                Assert.IsType<InvalidDataException>(thrown);
            }
        }

        // Hostile valid-looking headers are rejected cleanly.
        var duplicate = (byte[])ShardedMediaFormat.Build(
            SlotMediaType.Video,
            16 * 1024 * 2 + 1,
            16 * 1024,
            1,
            new[] { 2, 3 }).Clone();
        // Change second shard slot to duplicate the first shard slot.
        var secondShardOffset = ShardedMediaFormat.HeaderSize + sizeof(int);
        duplicate[secondShardOffset] = 2;
        duplicate[secondShardOffset + 1] = 0;
        duplicate[secondShardOffset + 2] = 0;
        duplicate[secondShardOffset + 3] = 0;
        Assert.Throws<InvalidDataException>(
            () => ShardedMediaFormat.Parse(duplicate, 8, 16 * 1024, 1));

        Assert.Throws<InvalidDataException>(
            () => ShardedMediaFormat.Parse(valid, 8, 16 * 1024, 2));
        Assert.Throws<InvalidDataException>(
            () => ShardedMediaFormat.Parse(valid, 8, 32 * 1024, 1));
        Assert.Throws<InvalidDataException>(
            () => ShardedMediaFormat.Parse(valid.AsSpan(0, valid.Length - 1), 8, 16 * 1024, 1));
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
