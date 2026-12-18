// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Text;
using ShotNoTrack.Core;

namespace ShotNoTrack.Core.Tests;

public sealed class VaultTests : IDisposable
{
    private readonly string _path = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(),
        $"shotnotrack-{Guid.NewGuid():N}.vault");

    [Fact]
    public void SaveAndRead_RoundTrips()
    {
        using (var vault = Vault.Create(_path, "correct horse", activatedBaseIndex: 0))
        {
            var payload = Encoding.UTF8.GetBytes("hello from shot no track");
            vault.SaveSlot(0, 3, payload, SlotMediaType.Text);
            vault.SaveSlot(0, 7, Encoding.UTF8.GetBytes("second payload"), SlotMediaType.Text);
        }

        using (var vault = Vault.Open(_path))
        using (var session = vault.UnlockBase(0, "correct horse"))
        {
            var slots = session.ScanSlots();
            Assert.Equal(2, slots.Count);
            Assert.Contains(slots, s => s.Index == 3 && s.Type == SlotMediaType.Text);
            Assert.Contains(slots, s => s.Index == 7 && s.Type == SlotMediaType.Text);

            var read = session.ReadSlot(3);
            Assert.Equal("hello from shot no track", Encoding.UTF8.GetString(read));

            var withInfo = session.ReadSlotWithInfo(3);
            Assert.Equal(3, withInfo.Info.Index);
            Assert.Equal(SlotMediaType.Text, withInfo.Info.Type);
            Assert.Equal("hello from shot no track".Length, withInfo.Info.Length);
            Assert.Equal(read, withInfo.Data);
        }
    }

    [Fact]
    public void WrongPassword_Fails()
    {
        using var vault = Vault.Create(_path, "correct horse", activatedBaseIndex: 0);
        Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(0, "wrong horse"));
    }

    [Fact]
    public void UnactivatedBase_CannotBeUnlocked()
    {
        using var vault = Vault.Create(_path, "correct horse", activatedBaseIndex: 0);
        Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(1, "correct horse"));
        Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(1, "anything else"));
    }

    [Fact]
    public void SaveToUnactivatedBase_IsSilentlyLost()
    {
        using var vault = Vault.Create(_path, "correct horse", activatedBaseIndex: 0);
        vault.SaveSlot(1, 0, Encoding.UTF8.GetBytes("this should be lost"), SlotMediaType.Text);

        Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(1, "correct horse"));
        Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(1, "anything else"));
    }

    [Fact]
    public void ActivateBase_ReKeysAndWipesSlots()
    {
        using var vault = Vault.Create(_path, "correct horse", activatedBaseIndex: 0);
        vault.SaveSlot(1, 2, Encoding.UTF8.GetBytes("old content"), SlotMediaType.Text);

        vault.ActivateBase(1, "new password");

        using var session = vault.UnlockBase(1, "new password");
        Assert.Empty(session.ScanSlots());
    }

    [Fact]
    public void UnusedBase_ScansEmpty()
    {
        using var vault = Vault.Create(_path, "correct horse", activatedBaseIndex: 0);
        using var session = vault.UnlockBase(0, "correct horse");
        Assert.Empty(session.ScanSlots());
    }

    [Fact]
    public void CustomLayout_RoundTripsAndPersists()
    {
        var config = new VaultConfig(
            BaseCount: 3,
            SlotsPerBase: 4,
            SlotBodySize: 32 * 1024,
            Flags: VaultFlags.AutoMtimeObfuscation);
        var payload = new byte[config.SlotBodySize];
        Random.Shared.NextBytes(payload);

        using (var vault = Vault.Create(_path, "pw", activatedBaseIndex: 2, config))
        {
            Assert.Equal(3, vault.Config.BaseCount);
            Assert.Equal(4, vault.Config.SlotsPerBase);
            Assert.Equal(32 * 1024, vault.Config.SlotBodySize);
            Assert.True(vault.Config.AutoMtimeObfuscation);
            vault.SaveSlot(2, 3, payload, SlotMediaType.Photo);
        }

        var manifest = new byte[VaultLayout.ManifestSize];
        using (var stream = File.OpenRead(_path))
        {
            stream.ReadExactly(manifest);
        }

        Assert.Equal(
            1u,
            BinaryPrimitives.ReadUInt32LittleEndian(manifest.AsSpan(VaultLayout.ManifestFlagsOffset)));

        using (var vault = Vault.Open(_path))
        {
            Assert.Equal(config, vault.Config);
            using var session = vault.UnlockBase(2, "pw");
            var slots = session.ScanSlots();
            Assert.Single(slots);
            Assert.Equal(3, slots[0].Index);
            Assert.Equal(SlotMediaType.Photo, slots[0].Type);
            Assert.Equal(payload, session.ReadSlot(3));
        }
    }

    [Theory]
    [InlineData(0, 16, 512 * 1024)]
    [InlineData(8, 0, 512 * 1024)]
    [InlineData(8, 16, 8 * 1024)]
    [InlineData(32, 128, 8 * 1024 * 1024)]
    public void InvalidLayout_IsRejected(int baseCount, int slotsPerBase, int slotBodySize)
    {
        var config = new VaultConfig(baseCount, slotsPerBase, slotBodySize);
        Assert.Throws<ArgumentOutOfRangeException>(() => config.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => Vault.Create(_path, "pw", 0, config));
    }

    [Fact]
    public void RandomizedDefaultUpperBounds_AreValid()
    {
        var config = new VaultConfig(
            BaseCount: 20,
            SlotsPerBase: VaultLayout.DefaultSlotsPerBase,
            SlotBodySize: 4 * 1024 * 1024);
        config.Validate();
        Assert.True(config.TotalSize <= VaultLayout.MaxTotalSize);
    }

    [Fact]
    public void UnknownVaultFlags_AreRejected()
    {
        var config = new VaultConfig(8, 16, 512 * 1024, (VaultFlags)(1u << 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => config.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => Vault.Create(_path, "pw", 0, config));
    }

    [Fact]
    public void SaveSlot_CrashBeforeJournalCommit_PreservesOldSlot()
    {
        using (var vault = Vault.Create(_path, "pw", activatedBaseIndex: 0))
        {
            vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("old content"), SlotMediaType.Text);
        }

        Vault.FaultHook = point =>
        {
            if (point == "BeforeJournalCommit")
            {
                throw new IOException("simulated power loss before commit");
            }
        };

        var crashed = Vault.Open(_path);
        try
        {
            Assert.Throws<IOException>(() =>
                crashed.SaveSlot(0, 1, Encoding.UTF8.GetBytes("new content"), SlotMediaType.Text));
        }
        finally
        {
            crashed.Dispose();
            Vault.FaultHook = null;
        }

        using var reopened = Vault.Open(_path);
        using var session = reopened.UnlockBase(0, "pw");
        Assert.Equal("old content", Encoding.UTF8.GetString(session.ReadSlot(1)));
    }

    [Fact]
    public void SaveSlot_CrashDuringApply_RecoversCommittedSlot()
    {
        using (var vault = Vault.Create(_path, "pw", activatedBaseIndex: 0))
        {
            vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("old content"), SlotMediaType.Text);
        }

        Vault.FaultHook = point =>
        {
            if (point == "BetweenSlotWrites")
            {
                throw new IOException("simulated power loss during apply");
            }
        };

        var crashed = Vault.Open(_path);
        try
        {
            Assert.Throws<IOException>(() =>
                crashed.SaveSlot(0, 1, Encoding.UTF8.GetBytes("new content"), SlotMediaType.Text));
        }
        finally
        {
            crashed.Dispose();
            Vault.FaultHook = null;
        }

        using (var reopened = Vault.Open(_path))
        using (var session = reopened.UnlockBase(0, "pw"))
        {
            Assert.Equal("new content", Encoding.UTF8.GetString(session.ReadSlot(1)));
            reopened.SaveSlot(0, 2, Encoding.UTF8.GetBytes("after recovery"), SlotMediaType.Text);
        }

        using (var reopened = Vault.Open(_path))
        using (var session = reopened.UnlockBase(0, "pw"))
        {
            Assert.Equal("after recovery", Encoding.UTF8.GetString(session.ReadSlot(2)));
        }
    }

    [Fact]
    public void ActivateBase_CrashBeforeJournalCommit_PreservesOldBase()
    {
        using (var vault = Vault.Create(_path, "oldpw", activatedBaseIndex: 0))
        {
            vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("keep me"), SlotMediaType.Text);
        }

        Vault.FaultHook = point =>
        {
            if (point == "BeforeJournalCommit")
            {
                throw new IOException("simulated power loss before activation commit");
            }
        };

        var crashed = Vault.Open(_path);
        try
        {
            Assert.Throws<IOException>(() => crashed.ActivateBase(0, "newpw"));
        }
        finally
        {
            crashed.Dispose();
            Vault.FaultHook = null;
        }

        using var reopened = Vault.Open(_path);
        using var session = reopened.UnlockBase(0, "oldpw");
        Assert.Equal("keep me", Encoding.UTF8.GetString(session.ReadSlot(1)));
        Assert.Throws<InvalidPasswordException>(() => reopened.UnlockBase(0, "newpw"));
    }

    [Fact]
    public void ActivateBase_CrashAfterJournalCommit_RecoversNewBase()
    {
        using (var vault = Vault.Create(_path, "oldpw", activatedBaseIndex: 0))
        {
            vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("wipe me"), SlotMediaType.Text);
        }

        Vault.FaultHook = point =>
        {
            if (point == "BeforeBaseWipe")
            {
                throw new IOException("simulated power loss before slot wipe");
            }
        };

        var crashed = Vault.Open(_path);
        try
        {
            Assert.Throws<IOException>(() => crashed.ActivateBase(0, "newpw"));
        }
        finally
        {
            crashed.Dispose();
            Vault.FaultHook = null;
        }

        using var reopened = Vault.Open(_path);
        using var session = reopened.UnlockBase(0, "newpw");
        Assert.Empty(session.ScanSlots());
        Assert.Throws<InvalidPasswordException>(() => reopened.UnlockBase(0, "oldpw"));
    }

    [Fact]
    public void TornJournalHeader_IsIgnoredAndCleared()
    {
        using (var vault = Vault.Create(_path, "pw", activatedBaseIndex: 0))
        {
            vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("old content"), SlotMediaType.Text);
        }

        using (var stream = new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            stream.Position = VaultLayout.JournalOffset;
            stream.Write(VaultLayout.JournalMagic);
            stream.Write(new byte[VaultLayout.JournalHeaderSize - VaultLayout.JournalMagicLength]);
        }

        using (var reopened = Vault.Open(_path))
        using (var session = reopened.UnlockBase(0, "pw"))
        {
            Assert.Equal("old content", Encoding.UTF8.GetString(session.ReadSlot(1)));
        }

        using var check = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var header = new byte[VaultLayout.JournalMagicLength];
        check.Position = VaultLayout.JournalOffset;
        check.ReadExactly(header);
        Assert.NotEqual(VaultLayout.JournalMagic.ToArray(), header);
    }

    [Fact]
    public void IdleJournalRegion_DoesNotRetainCommittedRecords()
    {
        using (var vault = Vault.Create(_path, "pw", activatedBaseIndex: 0))
        {
            vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("slot content"), SlotMediaType.Text);
        }

        using (var stream = File.OpenRead(_path))
        {
            var header = new byte[VaultLayout.ManifestSize];
            stream.Position = 0;
            stream.ReadExactly(header);
            var config = VaultConfig.Parse(header);

            var slotRecord = new byte[config.SlotRecordSize];
            stream.Position = config.SlotOffset(0, 1);
            stream.ReadExactly(slotRecord);

            var journalMagic = new byte[VaultLayout.JournalMagicLength];
            stream.Position = VaultLayout.JournalOffset;
            stream.ReadExactly(journalMagic);
            Assert.False(journalMagic.AsSpan().SequenceEqual(VaultLayout.JournalMagic));

            var journalPayload = new byte[config.JournalPayloadSize];
            stream.Position = VaultLayout.JournalOffset + VaultLayout.JournalHeaderSize;
            stream.ReadExactly(journalPayload);
            Assert.False(journalPayload.AsSpan(0, slotRecord.Length).SequenceEqual(slotRecord));
        }

        using (var vault = Vault.Open(_path))
        {
            vault.ActivateBase(1, "newpw");
        }

        using (var stream = File.OpenRead(_path))
        {
            var header = new byte[VaultLayout.ManifestSize];
            stream.Position = 0;
            stream.ReadExactly(header);
            var config = VaultConfig.Parse(header);

            var baseHeader = new byte[VaultLayout.BaseHeaderSize];
            stream.Position = config.BaseOffset(1);
            stream.ReadExactly(baseHeader);

            var journalPayload = new byte[config.JournalPayloadSize];
            stream.Position = VaultLayout.JournalOffset + VaultLayout.JournalHeaderSize;
            stream.ReadExactly(journalPayload);
            Assert.False(journalPayload.AsSpan(0, baseHeader.Length).SequenceEqual(baseHeader));
        }
    }

    [Fact]
    public void DefaultVault_EnablesAutoMtimeObfuscationAndObfuscatesMtime()
    {
        using (var vault = Vault.Create(_path, "pw", activatedBaseIndex: 0))
        {
            Assert.True(vault.Config.AutoMtimeObfuscation);
            vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("x"), SlotMediaType.Text);
        }

        File.SetLastWriteTimeUtc(_path, DateTime.UtcNow);

        using (var vault = Vault.Open(_path))
        {
            vault.SaveSlot(0, 2, Encoding.UTF8.GetBytes("y"), SlotMediaType.Text);
        }

        var lastWrite = File.GetLastWriteTimeUtc(_path);
        Assert.True((DateTime.UtcNow - lastWrite).TotalDays >= 1.0);
    }

    [Fact]
    public void CoverTraffic_PreservesSlotsAndRandomizesPadding()
    {
        using (var vault = Vault.Create(_path, "pw", activatedBaseIndex: 0))
        {
            vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("keep me"), SlotMediaType.Text);
        }

        var config = VaultConfig.Default;
        var slotPaddingOffset = config.SlotOffset(0, 1)
            + VaultLayout.S_BodyTag
            + VaultLayout.AesTagSize;
        var slotPaddingLength = VaultLayout.SlotHeaderSize
            - (VaultLayout.S_BodyTag + VaultLayout.AesTagSize);
        var basePaddingOffset = config.BaseOffset(0)
            + VaultLayout.B_SlotSize
            + sizeof(int);
        var basePaddingLength = VaultLayout.BaseHeaderSize
            - (VaultLayout.B_SlotSize + sizeof(int));

        byte[] ReadRegion(long offset, int length)
        {
            using var stream = File.OpenRead(_path);
            stream.Position = offset;
            var buffer = new byte[length];
            stream.ReadExactly(buffer);
            return buffer;
        }

        var slotBefore = ReadRegion(slotPaddingOffset, slotPaddingLength);
        var baseBefore = ReadRegion(basePaddingOffset, basePaddingLength);

        using (var vault = Vault.Open(_path))
        {
            vault.ApplyCoverTraffic();
        }

        var slotAfter = ReadRegion(slotPaddingOffset, slotPaddingLength);
        var baseAfter = ReadRegion(basePaddingOffset, basePaddingLength);
        Assert.False(slotBefore.AsSpan().SequenceEqual(slotAfter));
        Assert.False(baseBefore.AsSpan().SequenceEqual(baseAfter));

        using (var vault = Vault.Open(_path))
        using (var session = vault.UnlockBase(0, "pw"))
        {
            Assert.Equal("keep me", Encoding.UTF8.GetString(session.ReadSlot(1)));
        }
    }

    [Fact]
    public void FlipMtimeFlag_TogglesManifestBitAndObfuscatesMtime()
    {
        using (var vault = Vault.Create(_path, "pw", activatedBaseIndex: 0))
        {
            Assert.True(vault.Config.AutoMtimeObfuscation);
        }

        File.SetLastWriteTimeUtc(_path, DateTime.UtcNow);

        using (var vault = Vault.Open(_path))
        {
            vault.FlipMtimeObfuscationFlag();
            Assert.False(vault.Config.AutoMtimeObfuscation);
        }

        var manifest = new byte[VaultLayout.ManifestSize];
        using (var stream = File.OpenRead(_path))
        {
            stream.ReadExactly(manifest);
        }

        Assert.Equal(
            0u,
            BinaryPrimitives.ReadUInt32LittleEndian(manifest.AsSpan(VaultLayout.ManifestFlagsOffset)));
        Assert.True((DateTime.UtcNow - File.GetLastWriteTimeUtc(_path)).TotalDays >= 1.0);

        using (var vault = Vault.Open(_path))
        {
            vault.FlipMtimeObfuscationFlag();
            Assert.True(vault.Config.AutoMtimeObfuscation);
        }
    }

    [Fact]
    public void FlipMtimeFlag_CrashAfterCommit_RecoversToggledBit()
    {
        using (var vault = Vault.Create(_path, "pw", activatedBaseIndex: 0))
        {
            Assert.True(vault.Config.AutoMtimeObfuscation);
        }

        Vault.FaultHook = point =>
        {
            if (point == "AfterJournalCommit")
            {
                throw new IOException("simulated power loss after flag commit");
            }
        };

        var crashed = Vault.Open(_path);
        try
        {
            Assert.Throws<IOException>(() => crashed.FlipMtimeObfuscationFlag());
        }
        finally
        {
            crashed.Dispose();
            Vault.FaultHook = null;
        }

        using var reopened = Vault.Open(_path);
        Assert.False(reopened.Config.AutoMtimeObfuscation);
    }

    public void Dispose()
    {
        Vault.FaultHook = null;
        if (File.Exists(_path))
        {
            File.Delete(_path);
        }
    }
}
