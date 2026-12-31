// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Security.Cryptography;
using System.Text;
using ShotNoTrack.Core;

namespace ShotNoTrack.Core.Tests;

public sealed class MlKemModeTests : IDisposable
{
    private readonly string _tempDirectory =
        Path.Combine(Path.GetTempPath(), "snt-mlkem-" + Guid.NewGuid().ToString("N"));

    public MlKemModeTests()
    {
        Directory.CreateDirectory(_tempDirectory);
    }

    [Fact]
    public void VaultConfig_DefaultsToMlKem768_AndMlKem1024UsesLargerSlotGeometry()
    {
        var defaultConfig = new VaultConfig(2, 3, VaultLayout.MinSlotBodySize);
        Assert.False(defaultConfig.UsesMlKem1024);
        Assert.Equal(1184, defaultConfig.PublicKeySize);
        Assert.Equal(2400, defaultConfig.PrivateKeySize);
        Assert.Equal(1088, defaultConfig.EncapsulationSize);
        Assert.Equal(1280, defaultConfig.SlotHeaderSize);
        Assert.Equal(104, defaultConfig.SlotHeaderPaddingLength);

        var mlKem1024Config = defaultConfig with
        {
            Flags = defaultConfig.Flags | VaultFlags.MlKem1024,
        };
        mlKem1024Config.Validate();
        Assert.True(mlKem1024Config.UsesMlKem1024);
        Assert.Equal(1568, mlKem1024Config.PublicKeySize);
        Assert.Equal(3168, mlKem1024Config.PrivateKeySize);
        Assert.Equal(1568, mlKem1024Config.EncapsulationSize);
        Assert.Equal(1760, mlKem1024Config.SlotHeaderSize);
        Assert.Equal(104, mlKem1024Config.SlotHeaderPaddingLength);
        Assert.True(mlKem1024Config.TotalSize > defaultConfig.TotalSize);
    }

    [Fact]
    public void VaultConfig_Argon2DefaultsToStandardAndSupportsHardenedCustomManifest()
    {
        Assert.True(Argon2Parameters.Standard.IsStandard);
        Assert.Equal(32 * 1024, Argon2Parameters.Standard.MemoryKib);
        Assert.Equal(3, Argon2Parameters.Standard.Iterations);
        Assert.Equal(4, Argon2Parameters.Standard.Parallelism);
        Assert.False(Argon2Parameters.Hardened.IsStandard);
        Assert.Equal(64 * 1024, Argon2Parameters.Hardened.MemoryKib);
        Assert.Equal(4, Argon2Parameters.Hardened.Iterations);
        Assert.Equal(4, Argon2Parameters.Hardened.Parallelism);

        var defaultConfig = new VaultConfig(2, 3, VaultLayout.MinSlotBodySize);
        Assert.False(defaultConfig.UsesCustomArgon2);
        Assert.Equal(Argon2Parameters.Standard, defaultConfig.Argon2);

        var custom = new Argon2Parameters(8 * 1024, 1, 1);
        var customConfig = new VaultConfig(
            2,
            3,
            VaultLayout.MinSlotBodySize,
            VaultFlags.AutoMtimeObfuscation | VaultFlags.Argon2Custom)
        {
            Argon2 = custom,
        };
        customConfig.Validate();
        var parsed = VaultConfig.Parse(customConfig.ToManifest());
        Assert.True(parsed.UsesCustomArgon2);
        Assert.Equal(custom, parsed.Argon2);

        var incomplete = new VaultConfig(2, 3, VaultLayout.MinSlotBodySize)
        {
            Argon2 = custom,
        };
        Assert.Throws<ArgumentOutOfRangeException>(() => incomplete.Validate());

        var redundantFlag = new VaultConfig(
            2,
            3,
            VaultLayout.MinSlotBodySize,
            VaultFlags.AutoMtimeObfuscation | VaultFlags.Argon2Custom);
        Assert.Throws<ArgumentOutOfRangeException>(() => redundantFlag.Validate());

        var legacyManifest = defaultConfig.ToManifest();
        var legacyParsed = VaultConfig.Parse(legacyManifest);
        Assert.False(legacyParsed.UsesCustomArgon2);
        Assert.Equal(Argon2Parameters.Standard, legacyParsed.Argon2);
    }

    [Fact]
    public void Vault_CustomArgon2PersistsAndAppliesToActivation()
    {
        var path = Path.Combine(_tempDirectory, "vault-argon2.snt");
        var custom = new Argon2Parameters(8 * 1024, 1, 1);
        var config = new VaultConfig(
            2,
            2,
            VaultLayout.MinSlotBodySize,
            VaultFlags.AutoMtimeObfuscation | VaultFlags.Argon2Custom)
        {
            Argon2 = custom,
        };
        string recoveryCode;
        using (var vault = Vault.Create(path, "base0-pass", 0, config))
        {
            recoveryCode = vault.TakeRecoveryCode();
            Assert.True(vault.Config.UsesCustomArgon2);
            Assert.Equal(custom, vault.Config.Argon2);
            vault.SaveSlot(0, 0, Encoding.UTF8.GetBytes("argon-secret"), SlotMediaType.Text);
            vault.ActivateBase(1, "base1-pass");
            vault.SaveSlot(1, 0, Encoding.UTF8.GetBytes("base1-argon"), SlotMediaType.Text);
        }

        using (var reopened = Vault.Open(path, recoveryCode))
        {
            Assert.True(reopened.Config.UsesCustomArgon2);
            Assert.Equal(custom, reopened.Config.Argon2);
            using var base0 = reopened.UnlockBase(0, "base0-pass");
            Assert.Equal("argon-secret", Encoding.UTF8.GetString(base0.ReadSlot(0)));
            using var base1 = reopened.UnlockBase(1, "base1-pass");
            Assert.Equal("base1-argon", Encoding.UTF8.GetString(base1.ReadSlot(0)));
        }
    }

    [Fact]
    public void MlKem1024Vault_RoundTripsSlotsShardsActivationAndReopen()
    {
        var path = Path.Combine(_tempDirectory, "vault-1024.snt");
        var config = new VaultConfig(
            2,
            5,
            VaultLayout.MinSlotBodySize,
            VaultFlags.AutoMtimeObfuscation | VaultFlags.MlKem1024);
        var shardedPayload = RandomNumberGenerator.GetBytes(config.SlotBodySize * 2 + 77);
        string recoveryCode;

        using (var vault = Vault.Create(path, "base0-pass", 0, config))
        {
            recoveryCode = vault.TakeRecoveryCode();
            Assert.True(vault.Config.UsesMlKem1024);
            Assert.Equal(1760, vault.Config.SlotHeaderSize);
            Assert.Equal(config.TotalSize, new FileInfo(path).Length);

            vault.SaveSlot(0, 0, Encoding.UTF8.GetBytes("secret-1024"), SlotMediaType.Text);
            vault.SaveShardedMedia(0, 1, SlotMediaType.Video, shardedPayload);
            vault.ActivateBase(1, "base1-pass");
            vault.SaveSlot(1, 0, Encoding.UTF8.GetBytes("second-base-1024"), SlotMediaType.Text);

            // Toggling the mutable mtime flag must preserve the creation-only KEM flag.
            vault.FlipMtimeObfuscationFlag();
            Assert.True(vault.Config.UsesMlKem1024);
            Assert.False(vault.Config.AutoMtimeObfuscation);
        }

        using (var reopened = Vault.Open(path, recoveryCode))
        {
            Assert.True(reopened.Config.UsesMlKem1024);
            Assert.False(reopened.Config.AutoMtimeObfuscation);
            Assert.Equal(1760, reopened.Config.SlotHeaderSize);
            using (var base0 = reopened.UnlockBase(0, "base0-pass"))
            {
                Assert.Equal("secret-1024", Encoding.UTF8.GetString(base0.ReadSlot(0)));
                var media = base0.ReadShardedMedia(1);
                Assert.Equal(SlotMediaType.Video, media.MediaType);
                Assert.Equal(shardedPayload, media.Data);
            }

            using (var base1 = reopened.UnlockBase(1, "base1-pass"))
            {
                Assert.Equal("second-base-1024", Encoding.UTF8.GetString(base1.ReadSlot(0)));
            }
        }
    }

    [Fact]
    public void MlKem1024Vault_CrashRecoveryAfterFlipMtimePreservesKemFlag()
    {
        var path = Path.Combine(_tempDirectory, "vault-1024-crash.snt");
        var customArgon = new Argon2Parameters(8 * 1024, 1, 1);
        var config = new VaultConfig(
            1,
            2,
            VaultLayout.MinSlotBodySize,
            VaultFlags.AutoMtimeObfuscation | VaultFlags.MlKem1024 | VaultFlags.Argon2Custom)
        {
            Argon2 = customArgon,
        };
        string recoveryCode;
        using (var vault = Vault.Create(path, "pw", 0, config))
        {
            recoveryCode = vault.TakeRecoveryCode();
            vault.SaveSlot(0, 0, Encoding.UTF8.GetBytes("survives"), SlotMediaType.Text);
        }

        Vault.FaultHook = point =>
        {
            if (point == "AfterJournalCommit")
            {
                throw new IOException("simulated power loss after flag commit");
            }
        };

        try
        {
            using var crashed = Vault.Open(path, recoveryCode);
            Assert.Throws<IOException>(() => crashed.FlipMtimeObfuscationFlag());
        }
        finally
        {
            Vault.FaultHook = null;
        }

        using var reopened = Vault.Open(path, recoveryCode);
        Assert.True(reopened.Config.UsesMlKem1024);
        Assert.True(reopened.Config.UsesCustomArgon2);
        Assert.Equal(customArgon, reopened.Config.Argon2);
        Assert.False(reopened.Config.AutoMtimeObfuscation);
        using var base0 = reopened.UnlockBase(0, "pw");
        Assert.Equal("survives", Encoding.UTF8.GetString(base0.ReadSlot(0)));
    }

    [Fact]
    public void MlKem768Vault_RemainsReadableWithDefaultLayout()
    {
        var path = Path.Combine(_tempDirectory, "vault-768.snt");
        var config = new VaultConfig(1, 2, VaultLayout.MinSlotBodySize);
        string recoveryCode;
        using (var vault = Vault.Create(path, "pass", 0, config))
        {
            recoveryCode = vault.TakeRecoveryCode();
            vault.SaveSlot(0, 0, Encoding.UTF8.GetBytes("secret-768"), SlotMediaType.Text);
            Assert.False(vault.Config.UsesMlKem1024);
            Assert.Equal(1280, vault.Config.SlotHeaderSize);
        }

        using var reopened = Vault.Open(path, recoveryCode);
        Assert.False(reopened.Config.UsesMlKem1024);
        Assert.Equal(1280, reopened.Config.SlotHeaderSize);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDirectory))
            {
                Directory.Delete(_tempDirectory, recursive: true);
            }
        }
        catch
        {
            // Best-effort test cleanup.
        }
    }
}
