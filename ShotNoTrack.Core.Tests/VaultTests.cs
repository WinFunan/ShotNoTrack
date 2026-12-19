// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using ShotNoTrack.Core;

namespace ShotNoTrack.Core.Tests;

public sealed class VaultTests : IDisposable
{
    private readonly string _path = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(),
        $"shotnotrack-{Guid.NewGuid():N}.vault");

    private string _recoveryCode = string.Empty;

    private Vault CreateVault(
        string? password = "pw",
        int activatedBaseIndex = 0,
        VaultConfig? config = null)
    {
        var vault = Vault.Create(_path, password, activatedBaseIndex, config);
        _recoveryCode = vault.TakeRecoveryCode();
        Assert.False(string.IsNullOrWhiteSpace(_recoveryCode));
        Assert.Equal(string.Empty, vault.TakeRecoveryCode());
        return vault;
    }

    private Vault OpenVault() => Vault.Open(_path, _recoveryCode);

    [Fact]
    public void SaveAndRead_RoundTrips()
    {
        using (var vault = CreateVault("correct horse", activatedBaseIndex: 0))
        {
            var payload = Encoding.UTF8.GetBytes("hello from shot no track");
            vault.SaveSlot(0, 3, payload, SlotMediaType.Text);
            vault.SaveSlot(0, 7, Encoding.UTF8.GetBytes("second payload"), SlotMediaType.Text);
        }

        using (var vault = OpenVault())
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
        using var vault = CreateVault("correct horse", activatedBaseIndex: 0);
        Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(0, "wrong horse"));
    }

    [Fact]
    public void UnactivatedBase_CannotBeUnlocked()
    {
        using var vault = CreateVault("correct horse", activatedBaseIndex: 0);
        Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(1, "correct horse"));
        Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(1, "anything else"));
    }

    [Fact]
    public void SaveToUnactivatedBase_IsSilentlyLost()
    {
        using var vault = CreateVault("correct horse", activatedBaseIndex: 0);
        vault.SaveSlot(1, 0, Encoding.UTF8.GetBytes("this should be lost"), SlotMediaType.Text);

        Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(1, "correct horse"));
        Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(1, "anything else"));
    }

    [Fact]
    public void ActivateBase_ReKeysAndWipesSlots()
    {
        using var vault = CreateVault("correct horse", activatedBaseIndex: 0);
        vault.SaveSlot(1, 2, Encoding.UTF8.GetBytes("old content"), SlotMediaType.Text);

        vault.ActivateBase(1, "new password");

        using var session = vault.UnlockBase(1, "new password");
        Assert.Empty(session.ScanSlots());
    }

    [Fact]
    public void UnusedBase_ScansEmpty()
    {
        using var vault = CreateVault("correct horse", activatedBaseIndex: 0);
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

        using (var vault = CreateVault("pw", activatedBaseIndex: 2, config))
        {
            Assert.Equal(3, vault.Config.BaseCount);
            Assert.Equal(4, vault.Config.SlotsPerBase);
            Assert.Equal(32 * 1024, vault.Config.SlotBodySize);
            Assert.True(vault.Config.AutoMtimeObfuscation);
            vault.SaveSlot(2, 3, payload, SlotMediaType.Photo);
        }

        using (var stream = File.OpenRead(_path))
        {
            var prefix = new byte[16];
            stream.ReadExactly(prefix);
            Assert.False(prefix.AsSpan().SequenceEqual(VaultLayout.ManifestMagic));
        }

        using (var vault = OpenVault())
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

    [Fact]
    public void RecoveryCode_RejectsWrongAndMalformedKeys()
    {
        using (var vault = CreateVault("pw", activatedBaseIndex: 0))
        {
            vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("keep"), SlotMediaType.Text);
        }

        Assert.ThrowsAny<CryptographicException>(() => Vault.Open(_path, VaultRecoveryKey.Generate()));
        Assert.Throws<ArgumentException>(() => Vault.Open(_path, "not-a-recovery-key"));
    }

    [Fact]
    public void RecoveryKeyCodec_RoundTripsAndNormalizesSeparators()
    {
        var code = VaultRecoveryKey.Generate();
        Assert.True(VaultRecoveryKey.TryParse(code, out var key));
        Assert.Equal(VaultRecoveryKey.KeySize, key.Length);
        Assert.Equal(code, VaultRecoveryKey.Format(key));

        var compact = code.Replace("-", string.Empty).ToLowerInvariant();
        Assert.True(VaultRecoveryKey.TryParse(compact, out var compactKey));
        Assert.Equal(key, compactKey);

        Assert.False(VaultRecoveryKey.TryParse("", out _));
        Assert.False(VaultRecoveryKey.TryParse("ABCD-EF01", out _));
        Assert.False(VaultRecoveryKey.TryParse(new string('G', 64), out _));
    }

    [Fact]
    public void AutoUnlockWrap_RoundTripsAndRejectsWrongKey()
    {
        var localKey = RandomNumberGenerator.GetBytes(VaultLayout.HeaderKeySize);
        using (var vault = CreateVault("pw", activatedBaseIndex: 0))
        {
            vault.SetAutoUnlockWrap(localKey);
            vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("keep"), SlotMediaType.Text);
        }

        Assert.True(Vault.TryUnwrapAutoUnlockHeaderKey(_path, localKey, out var headerKey));
        try
        {
            using (var vault = Vault.OpenWithHeaderKey(_path, headerKey))
            using (var session = vault.UnlockBase(0, "pw"))
            {
                Assert.Equal("keep", Encoding.UTF8.GetString(session.ReadSlot(1)));
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(headerKey);
        }

        // The recovery wrap remains an independent fallback while convenience mode is enabled.
        using (var vault = OpenVault())
        {
            vault.SaveSlot(0, 2, Encoding.UTF8.GetBytes("recovery still works"), SlotMediaType.Text);
        }

        var wrongKey = new byte[VaultLayout.HeaderKeySize];
        RandomNumberGenerator.Fill(wrongKey);
        Assert.False(Vault.TryUnwrapAutoUnlockHeaderKey(_path, wrongKey, out _));

        using (var vault = OpenVault())
        {
            vault.ClearAutoUnlockWrap();
        }

        Assert.False(Vault.TryUnwrapAutoUnlockHeaderKey(_path, localKey, out _));
    }

    [Fact]
    public void HeaderEnvelope_HasNoPlaintextManifestMagic_AndKeystoreSlotRoundTrips()
    {
        var wrap = new byte[VaultLayout.EnvelopeKeystoreWrapSize];
        Random.Shared.NextBytes(wrap);
        using (var vault = CreateVault("pw", activatedBaseIndex: 0))
        {
            vault.SetKeystoreWrap(wrap);
        }

        var read = Vault.ReadKeystoreWrap(_path);
        Assert.NotNull(read);
        Assert.Equal(wrap, read);

        using (var vault = OpenVault())
        {
            vault.ClearKeystoreWrap();
        }

        var cleared = Vault.ReadKeystoreWrap(_path);
        Assert.NotNull(cleared);
        Assert.False(wrap.AsSpan().SequenceEqual(cleared));

        var prefix = new byte[VaultLayout.HeaderEnvelopeSize];
        using (var stream = File.OpenRead(_path))
        {
            stream.ReadExactly(prefix);
        }

        var marker = Encoding.ASCII.GetBytes("SNTVAULT");
        Assert.Equal(-1, prefix.AsSpan().IndexOf(marker));
        Assert.Equal(-1, Encoding.Latin1.GetString(prefix).IndexOf("SNTSLOT", StringComparison.Ordinal));
        Assert.Equal(-1, Encoding.Latin1.GetString(prefix).IndexOf("SNTWAL", StringComparison.Ordinal));
    }

    [Fact]
    public void LogicalSlotMapping_IsEncryptedPermutationAndPersists()
    {
        var config = new VaultConfig(
            BaseCount: 1,
            SlotsPerBase: 16,
            SlotBodySize: 16 * 1024,
            Flags: VaultFlags.AutoMtimeObfuscation);
        int[] firstMapping;
        string recoveryCode;
        int physical7;
        using (var vault = CreateVault("pw", activatedBaseIndex: 0, config))
        {
            recoveryCode = _recoveryCode;
            firstMapping = vault.GetSlotMappingSnapshot(0);
            Assert.Equal(16, firstMapping.Length);
            Assert.Equal(
                Enumerable.Range(0, 16).ToArray(),
                firstMapping.OrderBy(x => x).ToArray());
            Assert.False(firstMapping.SequenceEqual(Enumerable.Range(0, 16)));

            var payload = Encoding.UTF8.GetBytes("logical slot content");
            vault.SaveSlot(0, 7, payload, SlotMediaType.Text);
            physical7 = vault.GetPhysicalSlotIndex(0, 7);
            Assert.Equal(firstMapping[7], physical7);
        }

        // The logical content must be stored at the mapped physical record.
        var physicalSlotSize = config.SlotRecordSize;
        var physicalAtMapped = new byte[physicalSlotSize];
        var physicalAtOther = new byte[physicalSlotSize];
        var otherPhysical = (physical7 + 1) % config.SlotsPerBase;
        using (var stream = File.OpenRead(_path))
        {
            stream.Position = config.SlotOffset(0, physical7);
            stream.ReadExactly(physicalAtMapped);
            stream.Position = config.SlotOffset(0, otherPhysical);
            stream.ReadExactly(physicalAtOther);
        }

        Assert.False(physicalAtMapped.AsSpan().SequenceEqual(physicalAtOther));

        using var reopened = Vault.Open(_path, recoveryCode);
        Assert.Equal(firstMapping, reopened.GetSlotMappingSnapshot(0));
        using var session = reopened.UnlockBase(0, "pw");
        Assert.Equal(
            "logical slot content",
            Encoding.UTF8.GetString(session.ReadSlot(7)));
        Assert.DoesNotContain(session.ScanSlots(), slot => slot.Index != 7);
    }

    [Theory]
    [InlineData(0, 16, 512 * 1024)]
    [InlineData(8, 0, 512 * 1024)]
    [InlineData(8, 16, 8 * 1024)]
    [InlineData(1, 1, 10 * 1024 * 1024 + 1)]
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
            SlotBodySize: 10 * 1024 * 1024);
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
        using (var vault = CreateVault("pw", activatedBaseIndex: 0))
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

        var crashed = OpenVault();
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

        using var reopened = OpenVault();
        using var session = reopened.UnlockBase(0, "pw");
        Assert.Equal("old content", Encoding.UTF8.GetString(session.ReadSlot(1)));
    }

    [Fact]
    public void SaveSlot_CrashDuringApply_RecoversCommittedSlot()
    {
        using (var vault = CreateVault("pw", activatedBaseIndex: 0))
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

        var crashed = OpenVault();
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

        using (var reopened = OpenVault())
        using (var session = reopened.UnlockBase(0, "pw"))
        {
            Assert.Equal("new content", Encoding.UTF8.GetString(session.ReadSlot(1)));
            reopened.SaveSlot(0, 2, Encoding.UTF8.GetBytes("after recovery"), SlotMediaType.Text);
        }

        using (var reopened = OpenVault())
        using (var session = reopened.UnlockBase(0, "pw"))
        {
            Assert.Equal("after recovery", Encoding.UTF8.GetString(session.ReadSlot(2)));
        }
    }

    [Fact]
    public void ActivateBase_CrashBeforeJournalCommit_PreservesOldBase()
    {
        using (var vault = CreateVault("oldpw", activatedBaseIndex: 0))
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

        var crashed = OpenVault();
        try
        {
            Assert.Throws<IOException>(() => crashed.ActivateBase(0, "newpw"));
        }
        finally
        {
            crashed.Dispose();
            Vault.FaultHook = null;
        }

        using var reopened = OpenVault();
        using var session = reopened.UnlockBase(0, "oldpw");
        Assert.Equal("keep me", Encoding.UTF8.GetString(session.ReadSlot(1)));
        Assert.Throws<InvalidPasswordException>(() => reopened.UnlockBase(0, "newpw"));
    }

    [Fact]
    public void ActivateBase_CrashAfterJournalCommit_RecoversNewBase()
    {
        using (var vault = CreateVault("oldpw", activatedBaseIndex: 0))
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

        var crashed = OpenVault();
        try
        {
            Assert.Throws<IOException>(() => crashed.ActivateBase(0, "newpw"));
        }
        finally
        {
            crashed.Dispose();
            Vault.FaultHook = null;
        }

        using var reopened = OpenVault();
        using var session = reopened.UnlockBase(0, "newpw");
        Assert.Empty(session.ScanSlots());
        Assert.Throws<InvalidPasswordException>(() => reopened.UnlockBase(0, "oldpw"));
    }

    [Fact]
    public void TornJournalHeader_IsIgnored()
    {
        using (var vault = CreateVault("pw", activatedBaseIndex: 0))
        {
            vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("old content"), SlotMediaType.Text);
        }

        using (var stream = new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var garbage = new byte[VaultLayout.JournalHeaderSize];
            RandomNumberGenerator.Fill(garbage);
            stream.Position = VaultLayout.JournalOffset;
            stream.Write(garbage);
        }

        using var reopened = OpenVault();
        using var session = reopened.UnlockBase(0, "pw");
        Assert.Equal("old content", Encoding.UTF8.GetString(session.ReadSlot(1)));
    }

    [Fact]
    public void IdleJournalRegion_DoesNotRetainCommittedRecords()
    {
        int physicalSlot1;
        using (var vault = CreateVault("pw", activatedBaseIndex: 0))
        {
            physicalSlot1 = vault.GetPhysicalSlotIndex(0, 1);
            vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("slot content"), SlotMediaType.Text);
        }

        var config = VaultConfig.Default;
        using (var stream = File.OpenRead(_path))
        {
            var slotRecord = new byte[config.SlotRecordSize];
            stream.Position = config.SlotOffset(0, physicalSlot1);
            stream.ReadExactly(slotRecord);

            var journalPayload = new byte[config.JournalPayloadSize];
            stream.Position = VaultLayout.JournalOffset + VaultLayout.JournalHeaderSize;
            stream.ReadExactly(journalPayload);
            Assert.False(journalPayload.AsSpan(0, slotRecord.Length).SequenceEqual(slotRecord));
        }

        using (var vault = OpenVault())
        {
            vault.ActivateBase(1, "newpw");
        }

        using (var stream = File.OpenRead(_path))
        {
            var baseRecord = new byte[VaultLayout.BaseHeaderRecordSize];
            stream.Position = config.BaseOffset(1);
            stream.ReadExactly(baseRecord);

            var journalPayload = new byte[config.JournalPayloadSize];
            stream.Position = VaultLayout.JournalOffset + VaultLayout.JournalHeaderSize;
            stream.ReadExactly(journalPayload);
            Assert.False(journalPayload.AsSpan(0, baseRecord.Length).SequenceEqual(baseRecord));
        }
    }

    [Fact]
    public void DefaultVault_EnablesAutoMtimeObfuscationAndObfuscatesMtime()
    {
        using (var vault = CreateVault("pw", activatedBaseIndex: 0))
        {
            Assert.True(vault.Config.AutoMtimeObfuscation);
            vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("x"), SlotMediaType.Text);
        }

        File.SetLastWriteTimeUtc(_path, DateTime.UtcNow);

        using (var vault = OpenVault())
        {
            vault.SaveSlot(0, 2, Encoding.UTF8.GetBytes("y"), SlotMediaType.Text);
        }

        var lastWrite = File.GetLastWriteTimeUtc(_path);
        Assert.True((DateTime.UtcNow - lastWrite).TotalDays >= 1.0);
    }

    [Fact]
    public void CoverTraffic_PreservesSlotsAndRandomizesPadding()
    {
        int physicalSlot1;
        using (var vault = CreateVault("pw", activatedBaseIndex: 0))
        {
            physicalSlot1 = vault.GetPhysicalSlotIndex(0, 1);
            vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("keep me"), SlotMediaType.Text);
        }

        var config = VaultConfig.Default;
        var slotPaddingOffset = config.SlotOffset(0, physicalSlot1)
            + VaultLayout.S_BodyTag
            + VaultLayout.AesTagSize;
        var slotPaddingLength = VaultLayout.SlotHeaderSize
            - (VaultLayout.S_BodyTag + VaultLayout.AesTagSize);

        byte[] ReadRegion(long offset, int length)
        {
            using var stream = File.OpenRead(_path);
            stream.Position = offset;
            var buffer = new byte[length];
            stream.ReadExactly(buffer);
            return buffer;
        }

        var slotBefore = ReadRegion(slotPaddingOffset, slotPaddingLength);

        using (var vault = OpenVault())
        {
            vault.ApplyCoverTraffic();
        }

        var slotAfter = ReadRegion(slotPaddingOffset, slotPaddingLength);
        Assert.False(slotBefore.AsSpan().SequenceEqual(slotAfter));

        using (var vault = OpenVault())
        using (var session = vault.UnlockBase(0, "pw"))
        {
            Assert.Equal("keep me", Encoding.UTF8.GetString(session.ReadSlot(1)));
        }
    }

    [Fact]
    public void FlipMtimeFlag_TogglesManifestBitAndObfuscatesMtime()
    {
        using (var vault = CreateVault("pw", activatedBaseIndex: 0))
        {
            Assert.True(vault.Config.AutoMtimeObfuscation);
        }

        File.SetLastWriteTimeUtc(_path, DateTime.UtcNow);

        using (var vault = OpenVault())
        {
            vault.FlipMtimeObfuscationFlag();
            Assert.False(vault.Config.AutoMtimeObfuscation);
        }

        Assert.True((DateTime.UtcNow - File.GetLastWriteTimeUtc(_path)).TotalDays >= 1.0);

        using (var vault = OpenVault())
        {
            Assert.False(vault.Config.AutoMtimeObfuscation);
            vault.FlipMtimeObfuscationFlag();
            Assert.True(vault.Config.AutoMtimeObfuscation);
        }
    }

    [Fact]
    public void FlipMtimeFlag_CrashAfterCommit_RecoversToggledBit()
    {
        using (var vault = CreateVault("pw", activatedBaseIndex: 0))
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

        var crashed = OpenVault();
        try
        {
            Assert.Throws<IOException>(() => crashed.FlipMtimeObfuscationFlag());
        }
        finally
        {
            crashed.Dispose();
            Vault.FaultHook = null;
        }

        using var reopened = OpenVault();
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
