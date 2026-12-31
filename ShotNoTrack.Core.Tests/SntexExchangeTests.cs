// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Security.Cryptography;
using System.Text;
using ShotNoTrack.Core;

namespace ShotNoTrack.Core.Tests;

public sealed class SntexExchangeTests : IDisposable
{
    private readonly string _tempDirectory =
        Path.Combine(Path.GetTempPath(), "snt-sntex-" + Guid.NewGuid().ToString("N"));

    public SntexExchangeTests()
    {
        Directory.CreateDirectory(_tempDirectory);
    }

    [Fact]
    public void ExportImport_WholeVault_RoundTripsAcrossProfilesAndPreservesBasePasswords()
    {
        var sourcePath = Path.Combine(_tempDirectory, "source.sntw");
        var exchangePath = Path.Combine(_tempDirectory, "vault.sntex");
        var targetPath = Path.Combine(_tempDirectory, "target.snt");
        var config = new VaultConfig(3, 8, VaultLayout.MinSlotBodySize);
        var shardedPayload = RandomNumberGenerator.GetBytes(config.SlotBodySize * 2 + 123);
        byte[] exported;
        string exchangeKey;
        string oldRecoveryCode;

        using (var source = Vault.Create(
                   sourcePath,
                   "base0-password",
                   activatedBaseIndex: 0,
                   config,
                   VaultEnvelopeProfile.Windows))
        {
            oldRecoveryCode = source.TakeRecoveryCode();
            source.SaveSlot(0, 0, Encoding.UTF8.GetBytes("alpha-secret"), SlotMediaType.Text);
            source.SaveSlot(0, 1, new byte[] { 1, 2, 3, 4, 5 }, SlotMediaType.File);
            source.SaveShardedMedia(0, 2, SlotMediaType.Video, shardedPayload);
            source.ActivateBase(1, "base1-password");
            source.SaveSlot(1, 0, Encoding.UTF8.GetBytes("beta-secret"), SlotMediaType.Text);

            var export = SntexExchange.ExportVault(source, exchangePath);
            exchangeKey = export.ExchangeKey;
            exported = File.ReadAllBytes(export.FilePath);
        }

        Assert.True(exported.Length > SntexFormat.OuterHeaderSize + SntexFormat.TagSize);
        Assert.Equal("SNTEX001"u8.ToArray(), exported.Take(8).ToArray());
        Assert.True(SntexKey.TryParse(exchangeKey, out var parsedKey));
        Assert.Equal(SntexKey.KeySize, parsedKey.Length);
        CryptographicOperations.ZeroMemory(parsedKey);
        Assert.False(ContainsBytes(exported, Encoding.UTF8.GetBytes("alpha-secret")));
        Assert.False(ContainsBytes(exported, Encoding.UTF8.GetBytes("base0-password")));

        string importedRecoveryCode;
        using (var imported = SntexExchange.ImportVault(
                   exchangePath,
                   targetPath,
                   exchangeKey,
                   VaultEnvelopeProfile.Standard))
        {
            var vault = imported.Vault;
            importedRecoveryCode = imported.RecoveryCode;
            Assert.NotEqual(oldRecoveryCode, importedRecoveryCode);
            Assert.Equal(VaultEnvelopeProfile.Standard, vault.EnvelopeProfile);
            Assert.Equal(config.BaseCount, vault.Config.BaseCount);
            Assert.Equal(config.SlotsPerBase, vault.Config.SlotsPerBase);
            Assert.Equal(config.SlotBodySize, vault.Config.SlotBodySize);
            Assert.False(vault.Config.UsesMlKem1024);
            Assert.False(vault.Config.UsesCustomArgon2);
            Assert.Equal(Argon2Parameters.Standard, vault.Config.Argon2);
            Assert.Equal(1280, vault.Config.SlotHeaderSize);

            using (var base0 = vault.UnlockBase(0, "base0-password"))
            {
                Assert.Equal("alpha-secret", Encoding.UTF8.GetString(base0.ReadSlot(0)));
                Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, base0.ReadSlot(1));
                var video = base0.ReadShardedMedia(2);
                Assert.Equal(SlotMediaType.Video, video.MediaType);
                Assert.Equal(shardedPayload, video.Data);
                Assert.NotEmpty(video.ShardSlots);
            }

            using (var base1 = vault.UnlockBase(1, "base1-password"))
            {
                Assert.Equal("beta-secret", Encoding.UTF8.GetString(base1.ReadSlot(0)));
            }

            Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(2, "anything"));
            vault.SaveSlot(0, 7, Encoding.UTF8.GetBytes("new-slot"), SlotMediaType.Text);
            using var afterWrite = vault.UnlockBase(0, "base0-password");
            Assert.Equal("new-slot", Encoding.UTF8.GetString(afterWrite.ReadSlot(7)));
        }

        Assert.ThrowsAny<CryptographicException>(() => Vault.Open(targetPath, oldRecoveryCode));
        using (var reopened = Vault.Open(targetPath, importedRecoveryCode))
        using (var base0 = reopened.UnlockBase(0, "base0-password"))
        {
            Assert.Equal("alpha-secret", Encoding.UTF8.GetString(base0.ReadSlot(0)));
        }
    }

    [Fact]
    public void ExportImport_MlKem1024Vault_PreservesModeSlotsAndReexport()
    {
        var sourcePath = Path.Combine(_tempDirectory, "source-1024.snt");
        var firstExchange = Path.Combine(_tempDirectory, "first-1024.sntex");
        var importedPath = Path.Combine(_tempDirectory, "imported-1024.sntw");
        var secondExchange = Path.Combine(_tempDirectory, "second-1024.sntex");
        var finalPath = Path.Combine(_tempDirectory, "final-1024.snt");
        var customArgon = new Argon2Parameters(8 * 1024, 1, 1);
        var config = new VaultConfig(
            2,
            5,
            VaultLayout.MinSlotBodySize,
            VaultFlags.AutoMtimeObfuscation | VaultFlags.MlKem1024 | VaultFlags.Argon2Custom)
        {
            Argon2 = customArgon,
        };
        var shardedPayload = RandomNumberGenerator.GetBytes(config.SlotBodySize * 2 + 11);
        string secondKey;

        using (var source = Vault.Create(
                   sourcePath,
                   "base0-password",
                   activatedBaseIndex: 0,
                   config))
        {
            source.SaveSlot(0, 0, Encoding.UTF8.GetBytes("v2-secret"), SlotMediaType.Text);
            source.SaveShardedMedia(0, 1, SlotMediaType.Video, shardedPayload);
            source.ActivateBase(1, "base1-password");
            source.SaveSlot(1, 0, Encoding.UTF8.GetBytes("base1-v2"), SlotMediaType.Text);

            var first = SntexExchange.ExportVault(source, firstExchange);
            using var imported = SntexExchange.ImportVault(
                firstExchange,
                importedPath,
                first.ExchangeKey,
                VaultEnvelopeProfile.Windows);
            Assert.True(imported.Vault.Config.UsesMlKem1024);
            Assert.True(imported.Vault.Config.UsesCustomArgon2);
            Assert.Equal(customArgon, imported.Vault.Config.Argon2);
            Assert.Equal(1760, imported.Vault.Config.SlotHeaderSize);
            Assert.Equal(1568, imported.Vault.Config.EncapsulationSize);
            using (var base0 = imported.Vault.UnlockBase(0, "base0-password"))
            {
                Assert.Equal("v2-secret", Encoding.UTF8.GetString(base0.ReadSlot(0)));
                var media = base0.ReadShardedMedia(1);
                Assert.Equal(SlotMediaType.Video, media.MediaType);
                Assert.Equal(shardedPayload, media.Data);
            }

            using (var base1 = imported.Vault.UnlockBase(1, "base1-password"))
            {
                Assert.Equal("base1-v2", Encoding.UTF8.GetString(base1.ReadSlot(0)));
            }

            var second = SntexExchange.ExportVault(imported.Vault, secondExchange);
            secondKey = second.ExchangeKey;
        }

        using var final = SntexExchange.ImportVault(
            secondExchange,
            finalPath,
            secondKey,
            VaultEnvelopeProfile.Standard);
        Assert.True(final.Vault.Config.UsesMlKem1024);
        Assert.True(final.Vault.Config.UsesCustomArgon2);
        Assert.Equal(customArgon, final.Vault.Config.Argon2);
        Assert.Equal(1760, final.Vault.Config.SlotHeaderSize);
        using var finalBase0 = final.Vault.UnlockBase(0, "base0-password");
        Assert.Equal("v2-secret", Encoding.UTF8.GetString(finalBase0.ReadSlot(0)));
        var finalMedia = finalBase0.ReadShardedMedia(1);
        Assert.Equal(SlotMediaType.Video, finalMedia.MediaType);
        Assert.Equal(shardedPayload, finalMedia.Data);
    }

    [Fact]
    public void ExportImport_MlKem768CustomArgon2_UsesV2AndPreservesSettings()
    {
        var sourcePath = Path.Combine(_tempDirectory, "argon-source.snt");
        var exchangePath = Path.Combine(_tempDirectory, "argon.sntex");
        var targetPath = Path.Combine(_tempDirectory, "argon-target.sntw");
        var customArgon = new Argon2Parameters(8 * 1024, 1, 1);
        var config = new VaultConfig(
            1,
            2,
            VaultLayout.MinSlotBodySize,
            VaultFlags.AutoMtimeObfuscation | VaultFlags.Argon2Custom)
        {
            Argon2 = customArgon,
        };

        using var source = Vault.Create(sourcePath, "argon-password", 0, config);
        source.SaveSlot(0, 0, Encoding.UTF8.GetBytes("argon-v2"), SlotMediaType.Text);
        var export = SntexExchange.ExportVault(source, exchangePath);
        using var imported = SntexExchange.ImportVault(
            exchangePath,
            targetPath,
            export.ExchangeKey,
            VaultEnvelopeProfile.Windows);
        Assert.False(imported.Vault.Config.UsesMlKem1024);
        Assert.True(imported.Vault.Config.UsesCustomArgon2);
        Assert.Equal(customArgon, imported.Vault.Config.Argon2);
        using var base0 = imported.Vault.UnlockBase(0, "argon-password");
        Assert.Equal("argon-v2", Encoding.UTF8.GetString(base0.ReadSlot(0)));
    }

    [Fact]
    public void ExportTwice_SameVault_ProducesSameLengthButUnrelatedCiphertext()
    {
        var sourcePath = Path.Combine(_tempDirectory, "repeat-source.snt");
        var firstPath = Path.Combine(_tempDirectory, "first.sntex");
        var secondPath = Path.Combine(_tempDirectory, "second.sntex");
        var config = new VaultConfig(1, 2, VaultLayout.MinSlotBodySize);

        using var source = Vault.Create(
            sourcePath,
            "base-password",
            activatedBaseIndex: 0,
            config);
        source.SaveSlot(0, 0, Encoding.UTF8.GetBytes("same content"), SlotMediaType.Text);

        var first = SntexExchange.ExportVault(source, firstPath);
        source.SaveSlot(0, 1, Encoding.UTF8.GetBytes("changed content"), SlotMediaType.Text);
        var second = SntexExchange.ExportVault(source, secondPath);
        var firstBytes = File.ReadAllBytes(first.FilePath);
        var secondBytes = File.ReadAllBytes(second.FilePath);

        Assert.NotEqual(first.ExchangeKey, second.ExchangeKey);
        Assert.Equal(firstBytes.Length, secondBytes.Length);
        Assert.Equal(firstBytes.Take(8).ToArray(), secondBytes.Take(8).ToArray());
        Assert.False(firstBytes.AsSpan(12, 28).SequenceEqual(secondBytes.AsSpan(12, 28)));
        Assert.False(firstBytes.AsSpan(SntexFormat.OuterHeaderSize).SequenceEqual(
            secondBytes.AsSpan(SntexFormat.OuterHeaderSize)));
    }

    [Fact]
    public void ReExport_AfterImport_ReencryptsWholeFile()
    {
        var sourcePath = Path.Combine(_tempDirectory, "reexport-source.snt");
        var firstExchange = Path.Combine(_tempDirectory, "first.sntex");
        var importedPath = Path.Combine(_tempDirectory, "imported.sntw");
        var secondExchange = Path.Combine(_tempDirectory, "second.sntex");
        var finalPath = Path.Combine(_tempDirectory, "final.snt");
        var config = new VaultConfig(1, 2, VaultLayout.MinSlotBodySize);
        string secondKey;
        byte[] firstBytes;

        using (var source = Vault.Create(
                   sourcePath,
                   "base-password",
                   activatedBaseIndex: 0,
                   config))
        {
            source.SaveSlot(0, 0, Encoding.UTF8.GetBytes("portable"), SlotMediaType.Text);
            var first = SntexExchange.ExportVault(source, firstExchange);
            firstBytes = File.ReadAllBytes(first.FilePath);
            using var imported = SntexExchange.ImportVault(
                firstExchange,
                importedPath,
                first.ExchangeKey,
                VaultEnvelopeProfile.Windows);
            var second = SntexExchange.ExportVault(imported.Vault, secondExchange);
            secondKey = second.ExchangeKey;
            Assert.NotEqual(first.ExchangeKey, secondKey);
            using (var base0 = imported.Vault.UnlockBase(0, "base-password"))
            {
                Assert.Equal("portable", Encoding.UTF8.GetString(base0.ReadSlot(0)));
            }
        }

        var secondBytes = File.ReadAllBytes(secondExchange);
        Assert.Equal(firstBytes.Length, secondBytes.Length);
        Assert.False(firstBytes.AsSpan(SntexFormat.OuterHeaderSize).SequenceEqual(
            secondBytes.AsSpan(SntexFormat.OuterHeaderSize)));

        using var final = SntexExchange.ImportVault(
            secondExchange,
            finalPath,
            secondKey,
            VaultEnvelopeProfile.Standard);
        using var finalBase = final.Vault.UnlockBase(0, "base-password");
        Assert.Equal("portable", Encoding.UTF8.GetString(finalBase.ReadSlot(0)));
    }

    [Fact]
    public void Import_RejectsWrongKeyTamperAndTruncation_WithoutCreatingOutput()
    {
        var sourcePath = Path.Combine(_tempDirectory, "reject-source.snt");
        var exchangePath = Path.Combine(_tempDirectory, "reject.sntex");
        var config = new VaultConfig(1, 1, VaultLayout.MinSlotBodySize);
        string exchangeKey;
        using (var source = Vault.Create(
                   sourcePath,
                   "base-password",
                   activatedBaseIndex: 0,
                   config))
        {
            source.SaveSlot(0, 0, Encoding.UTF8.GetBytes("protected"), SlotMediaType.Text);
            exchangeKey = SntexExchange.ExportVault(source, exchangePath).ExchangeKey;
        }

        var wrongKey = SntexKey.Generate();
        var outputPath = Path.Combine(_tempDirectory, "reject-output.snt");
        Assert.ThrowsAny<Exception>(() =>
            SntexExchange.ImportVault(exchangePath, outputPath, wrongKey));
        Assert.False(File.Exists(outputPath));

        var tamperedPath = Path.Combine(_tempDirectory, "tampered.sntex");
        var bytes = File.ReadAllBytes(exchangePath);
        bytes[^1] ^= 0x01;
        File.WriteAllBytes(tamperedPath, bytes);
        Assert.ThrowsAny<CryptographicException>(() =>
            SntexExchange.ImportVault(tamperedPath, outputPath, exchangeKey));
        Assert.False(File.Exists(outputPath));

        var truncatedPath = Path.Combine(_tempDirectory, "truncated.sntex");
        File.WriteAllBytes(truncatedPath, bytes.AsSpan(0, bytes.Length - 1).ToArray());
        Assert.Throws<InvalidDataException>(() =>
            SntexExchange.ImportVault(truncatedPath, outputPath, exchangeKey));
        Assert.False(File.Exists(outputPath));

        Assert.Throws<ArgumentException>(() =>
            SntexExchange.ImportVault(exchangePath, outputPath, "not-a-valid-exchange-key"));
    }

    private static bool ContainsBytes(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle)
        => haystack.IndexOf(needle) >= 0;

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
