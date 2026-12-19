// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using ShotNoTrack.Core;

namespace ShotNoTrack.Core.Tests;

/// <summary>
/// End-to-end container lifecycle tests plus deterministic malformed-input
/// fuzzing. These tests intentionally avoid relying on external fuzzing tools
/// so they can run on every CI build.
/// </summary>
public sealed class IntegrationAndFuzzTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        $"shotnotrack-int-{Guid.NewGuid():N}");

    public IntegrationAndFuzzTests()
    {
        Directory.CreateDirectory(_directory);
    }

    private string NewPath(string fileName) => Path.Combine(_directory, fileName);

    private static byte[] RandomBytes(Random random, int length)
    {
        var data = new byte[length];
        random.NextBytes(data);
        return data;
    }

    private static void AssertFailureIsExpected(Action action, params Type[] allowed)
    {
        var thrown = Record.Exception(action);
        Assert.NotNull(thrown);
        Assert.True(
            allowed.Any(type => type.IsInstanceOfType(thrown)),
            $"Unexpected exception {thrown.GetType().FullName}: {thrown.Message}");
    }

    private static void AssertOnlyExpectedFailureOrSuccess(Action action, params Type[] allowed)
    {
        var thrown = Record.Exception(action);
        if (thrown is not null)
        {
            Assert.True(
                allowed.Any(type => type.IsInstanceOfType(thrown)),
                $"Unexpected exception {thrown.GetType().FullName}: {thrown.Message}");
        }
    }

    [Fact]
    public void Integration_MultiBaseLifecycle_RecoveryAutoUnlockHeaderKeyAndActivation()
    {
        var config = new VaultConfig(
            BaseCount: 2,
            SlotsPerBase: 3,
            SlotBodySize: 16 * 1024,
            Flags: VaultFlags.AutoMtimeObfuscation);
        var path = NewPath("lifecycle.vault");
        var random = new Random(20261219);
        var photo = RandomBytes(random, 777);
        var recoveryCode = string.Empty;
        var headerKeyCopy = Array.Empty<byte>();
        var autoUnlockKey = RandomNumberGenerator.GetBytes(VaultLayout.HeaderKeySize);
        var keystoreWrap = RandomNumberGenerator.GetBytes(VaultLayout.EnvelopeKeystoreWrapSize);

        try
        {
            using (var vault = Vault.Create(path, "base0-pass", 0, config))
            {
                recoveryCode = vault.TakeRecoveryCode();
                vault.ActivateBase(1, "base1-pass");
                vault.SaveSlot(0, 0, Encoding.UTF8.GetBytes("zero"), SlotMediaType.Text);
                vault.SaveSlot(0, 2, photo, SlotMediaType.Photo);
                vault.SaveSlot(1, 1, Encoding.UTF8.GetBytes("base one video"), SlotMediaType.Video);
                headerKeyCopy = vault.GetHeaderKeyCopy();
            }

            // Recovery key opens the header, each base has its own password, and
            // every slot round-trips with the right index/type/length.
            using (var vault = Vault.Open(path, recoveryCode))
            {
                using (var session0 = vault.UnlockBase(0, "base0-pass"))
                {
                    var slots0 = session0.ScanSlots();
                    Assert.Equal(2, slots0.Count);
                    Assert.Equal(new SlotInfo(0, SlotMediaType.Text, 4), slots0[0]);
                    Assert.Equal(new SlotInfo(2, SlotMediaType.Photo, photo.Length), slots0[1]);
                    Assert.Equal("zero", Encoding.UTF8.GetString(session0.ReadSlot(0)));
                    Assert.Equal(photo, session0.ReadSlot(2));
                }

                using (var session1 = vault.UnlockBase(1, "base1-pass"))
                {
                    var slots1 = session1.ScanSlots();
                    Assert.Single(slots1);
                    Assert.Equal(new SlotInfo(1, SlotMediaType.Video, 14), slots1[0]);
                    Assert.Equal("base one video", Encoding.UTF8.GetString(session1.ReadSlot(1)));
                }

                Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(0, "base1-pass"));
                vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("updated after reopen"), SlotMediaType.Text);
            }

            // Opening with the header key directly must skip base passwords only
            // for the header; cover traffic, mtime flag, Keystore and auto-unlock
            // wraps must all survive without touching base 1's payload.
            using (var vault = Vault.OpenWithHeaderKey(path, headerKeyCopy))
            {
                vault.SetAutoUnlockWrap(autoUnlockKey);
                vault.SetKeystoreWrap(keystoreWrap);
                vault.FlipMtimeObfuscationFlag();
                vault.ApplyCoverTraffic();
                Assert.False(vault.Config.AutoMtimeObfuscation);
                Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(1, "wrong"));
                using var session1 = vault.UnlockBase(1, "base1-pass");
                Assert.Equal("base one video", Encoding.UTF8.GetString(session1.ReadSlot(1)));
            }

            Assert.Equal(keystoreWrap, Vault.ReadKeystoreWrap(path));

            // Optional convenience wrap works independently, and activating base 0
            // re-keys/wipes only that base while base 1 stays readable.
            Assert.True(Vault.TryUnwrapAutoUnlockHeaderKey(path, autoUnlockKey, out var autoHeaderKey));
            try
            {
                using (var vault = Vault.OpenWithHeaderKey(path, autoHeaderKey))
                {
                    Assert.False(vault.Config.AutoMtimeObfuscation);
                    using (var session0 = vault.UnlockBase(0, "base0-pass"))
                    {
                        Assert.Equal("updated after reopen", Encoding.UTF8.GetString(session0.ReadSlot(1)));
                    }

                    vault.ActivateBase(0, "base0-new");
                    using (var session0 = vault.UnlockBase(0, "base0-new"))
                    {
                        Assert.Empty(session0.ScanSlots());
                    }

                    Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(0, "base0-pass"));
                    using (var session1 = vault.UnlockBase(1, "base1-pass"))
                    {
                        Assert.Equal("base one video", Encoding.UTF8.GetString(session1.ReadSlot(1)));
                    }
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(autoHeaderKey);
            }

            // The external recovery key remains the fallback after all wraps/flags.
            using (var vault = Vault.Open(path, recoveryCode))
            {
                Assert.False(vault.Config.AutoMtimeObfuscation);
                using (var session0 = vault.UnlockBase(0, "base0-new"))
                {
                    Assert.Empty(session0.ScanSlots());
                }

                Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(0, "base0-pass"));
                using (var session1 = vault.UnlockBase(1, "base1-pass"))
                {
                    Assert.Equal("base one video", Encoding.UTF8.GetString(session1.ReadSlot(1)));
                }

                vault.ActivateBase(1, "base1-new");
                using (var session1 = vault.UnlockBase(1, "base1-new"))
                {
                    Assert.Empty(session1.ScanSlots());
                }

                Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(1, "base1-pass"));
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(headerKeyCopy);
            CryptographicOperations.ZeroMemory(autoUnlockKey);
        }
    }

    [Fact]
    public void Fuzz_VaultConfigParse_RandomAndAdversarialManifests_OnlyThrowExpectedExceptions()
    {
        var random = new Random(0x5A17C0DE);
        var iterations = FuzzSettings.Iterations(800);
        for (var i = 0; i < iterations; i++)
        {
            byte[] manifest;
            if (i < iterations * 5 / 8)
            {
                manifest = RandomBytes(random, random.Next(0, 100));
            }
            else
            {
                manifest = RandomBytes(random, VaultLayout.ManifestSize);
                VaultLayout.ManifestMagic.CopyTo(manifest);
                BinaryPrimitives.WriteInt32LittleEndian(
                    manifest.AsSpan(VaultLayout.ManifestVersionOffset),
                    VaultLayout.ManifestVersion);
                if (i % 3 == 0)
                {
                    // Force hostile geometry/flags combinations while keeping the
                    // magic/version valid so Parse reaches Validate().
                    var offsets = new[]
                    {
                        VaultLayout.ManifestBaseCountOffset,
                        VaultLayout.ManifestSlotsPerBaseOffset,
                        VaultLayout.ManifestSlotBodySizeOffset,
                        VaultLayout.ManifestFlagsOffset,
                    };
                    foreach (var offset in offsets)
                    {
                        BinaryPrimitives.WriteInt32LittleEndian(
                            manifest.AsSpan(offset),
                            random.Next(2) == 0 ? int.MinValue : int.MaxValue);
                    }
                }
            }

            AssertOnlyExpectedFailureOrSuccess(
                () =>
                {
                    var config = VaultConfig.Parse(manifest);
                    config.Validate();
                },
                typeof(InvalidDataException),
                typeof(ArgumentOutOfRangeException));
        }

        // Valid configurations still round-trip through the encrypted manifest payload.
        var validIterations = FuzzSettings.Iterations(40);
        for (var i = 0; i < validIterations; i++)
        {
            var config = new VaultConfig(
                BaseCount: random.Next(VaultLayout.MinBaseCount, 5),
                SlotsPerBase: random.Next(VaultLayout.MinSlotsPerBase, 9),
                SlotBodySize: random.Next(VaultLayout.MinSlotBodySize, 64 * 1024 + 1),
                Flags: random.Next(2) == 0 ? VaultFlags.None : VaultFlags.AutoMtimeObfuscation);
            config.Validate();
            var manifest = config.ToManifest();
            try
            {
                Assert.Equal(config, VaultConfig.Parse(manifest));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(manifest);
            }
        }
    }

    [Fact]
    public void Fuzz_RecoveryKeyTryParse_NeverThrowsAndRoundTripsValidKeys()
    {
        var random = new Random(0x60B6364E);
        const string alphabet = "0123456789abcdefABCDEF-ghijklmnopqrstuvwxyzGHIJKLMNOPQRSTUVWXYZ \t\r\n\0中文";
        var iterations = FuzzSettings.Iterations(1500);
        for (var i = 0; i < iterations; i++)
        {
            var length = random.Next(0, 160);
            var builder = new StringBuilder(length);
            for (var j = 0; j < length; j++)
            {
                builder.Append(alphabet[random.Next(alphabet.Length)]);
            }

            var text = builder.ToString();
            var ok = VaultRecoveryKey.TryParse(text, out var key);
            if (ok)
            {
                Assert.Equal(VaultRecoveryKey.KeySize, key.Length);
                Assert.True(VaultRecoveryKey.TryParse(VaultRecoveryKey.Format(key), out var roundTripped));
                Assert.Equal(key, roundTripped);
            }
            else
            {
                Assert.Empty(key);
            }
        }

        var validIterations = FuzzSettings.Iterations(100);
        for (var i = 0; i < validIterations; i++)
        {
            var key = RandomNumberGenerator.GetBytes(32);
            try
            {
                var formatted = VaultRecoveryKey.Format(key);
                Assert.True(VaultRecoveryKey.TryParse(formatted, out var parsed));
                Assert.Equal(key, parsed);

                var withWhitespace = " \t" + formatted.Replace("-", " - \r\n") + " \n";
                Assert.True(VaultRecoveryKey.TryParse(withWhitespace, out var parsedWhitespace));
                Assert.Equal(key, parsedWhitespace);

                var lowerWithoutHyphens = formatted.Replace("-", string.Empty).ToLowerInvariant();
                Assert.True(VaultRecoveryKey.TryParse(lowerWithoutHyphens, out var parsedLower));
                Assert.Equal(key, parsedLower);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }

        Assert.False(VaultRecoveryKey.TryParse("ABCD-EF01", out _));
        Assert.False(VaultRecoveryKey.TryParse(new string('0', 63), out _));
        Assert.False(VaultRecoveryKey.TryParse(new string('0', 64) + "0", out _));
        Assert.Throws<ArgumentException>(() => VaultRecoveryKey.Format(new byte[31]));
        Assert.Throws<ArgumentException>(() => VaultRecoveryKey.Format(new byte[33]));
    }

    [Fact]
    public void Fuzz_RandomAndMalformedFiles_OpenAndHeaderHelpersFailSafely()
    {
        var random = new Random(0xBAD5EED);
        var recoveryCode = VaultRecoveryKey.Generate();
        var headerKey = RandomNumberGenerator.GetBytes(VaultLayout.HeaderKeySize);
        var localKey = RandomNumberGenerator.GetBytes(VaultLayout.HeaderKeySize);
        try
        {
            var iterations = FuzzSettings.Iterations(60);
            for (var i = 0; i < iterations; i++)
            {
                var path = NewPath($"random-{i}.vault");
                var length = i switch
                {
                    0 => 0,
                    1 => 1,
                    2 => VaultLayout.HeaderEnvelopeSize - 1,
                    3 => VaultLayout.HeaderEnvelopeSize,
                    4 => VaultLayout.HeaderEnvelopeSize + 1,
                    _ => random.Next(0, 8192),
                };
                var bytes = RandomBytes(random, length);
                File.WriteAllBytes(path, bytes);

                AssertFailureIsExpected(
                    () =>
                    {
                        using var vault = Vault.Open(path, recoveryCode);
                    },
                    typeof(InvalidDataException),
                    typeof(CryptographicException));

                AssertFailureIsExpected(
                    () =>
                    {
                        using var vault = Vault.OpenWithHeaderKey(path, headerKey);
                    },
                    typeof(InvalidDataException),
                    typeof(CryptographicException));

                Assert.False(Vault.TryUnwrapAutoUnlockHeaderKey(path, localKey, out var unwrapped));
                Assert.Empty(unwrapped);
                var wrap = Vault.ReadKeystoreWrap(path);
                if (length < VaultLayout.HeaderEnvelopeSize)
                {
                    Assert.Null(wrap);
                }
                else
                {
                    Assert.NotNull(wrap);
                    Assert.Equal(VaultLayout.EnvelopeKeystoreWrapSize, wrap.Length);
                }

                File.Delete(path);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(headerKey);
            CryptographicOperations.ZeroMemory(localKey);
        }
    }

    [Fact]
    public void Fuzz_MutatedAndTruncatedValidVault_OpenNeverThrowsUnexpected()
    {
        var config = new VaultConfig(
            BaseCount: 1,
            SlotsPerBase: 1,
            SlotBodySize: 16 * 1024,
            Flags: VaultFlags.AutoMtimeObfuscation);
        var sourcePath = NewPath("source.vault");
        var recoveryCode = string.Empty;
        var headerKeyCopy = Array.Empty<byte>();
        using (var vault = Vault.Create(sourcePath, activatedPassword: null, 0, config))
        {
            recoveryCode = vault.TakeRecoveryCode();
            headerKeyCopy = vault.GetHeaderKeyCopy();
        }

        var original = File.ReadAllBytes(sourcePath);
        try
        {
            var random = new Random(0xC0FFEE);
            var iterations = FuzzSettings.Iterations(80);
            for (var i = 0; i < iterations; i++)
            {
                var path = NewPath($"mutated-{i}.vault");
                byte[] mutated;
                if (i % 6 == 0)
                {
                    // Truncate anywhere, including inside the header envelope.
                    mutated = original.AsSpan(0, random.Next(0, original.Length)).ToArray();
                }
                else if (i % 6 == 1)
                {
                    // Replace the whole random-looking outer header.
                    mutated = (byte[])original.Clone();
                    random.NextBytes(mutated.AsSpan(0, VaultLayout.HeaderEnvelopeSize));
                }
                else
                {
                    // Flip one to four bytes anywhere in the container: header,
                    // padding, journal, base header, or slot area.
                    mutated = (byte[])original.Clone();
                    var flips = random.Next(1, 5);
                    for (var j = 0; j < flips; j++)
                    {
                        var offset = random.Next(mutated.Length);
                        mutated[offset] ^= (byte)random.Next(1, 256);
                    }
                }

                File.WriteAllBytes(path, mutated);
                AssertOnlyExpectedFailureOrSuccess(
                    () =>
                    {
                        using var vault = Vault.Open(path, recoveryCode);
                    },
                    typeof(InvalidDataException),
                    typeof(CryptographicException));
                AssertOnlyExpectedFailureOrSuccess(
                    () =>
                    {
                        using var vault = Vault.OpenWithHeaderKey(path, headerKeyCopy);
                    },
                    typeof(InvalidDataException),
                    typeof(CryptographicException));
                File.Delete(path);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(headerKeyCopy);
        }
    }

    [Fact]
    public void Fuzz_CorruptedSlotHeaders_ScanSkipsThemAndVaultRemainsWritable()
    {
        var config = new VaultConfig(
            BaseCount: 1,
            SlotsPerBase: 8,
            SlotBodySize: 16 * 1024,
            Flags: VaultFlags.AutoMtimeObfuscation);
        var path = NewPath("corrupt-slots.vault");
        var recoveryCode = string.Empty;
        var headerKeyCopy = Array.Empty<byte>();
        using (var vault = Vault.Create(path, "pw", 0, config))
        {
            recoveryCode = vault.TakeRecoveryCode();
            headerKeyCopy = vault.GetHeaderKeyCopy();
        }

        try
        {
            var random = new Random(0x51075);
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var garbage = new byte[VaultLayout.SlotHeaderSize];
                for (var slot = 0; slot < config.SlotsPerBase; slot++)
                {
                    random.NextBytes(garbage);
                    stream.Position = config.SlotOffset(0, slot);
                    stream.Write(garbage);
                }
            }

            using (var vault = Vault.OpenWithHeaderKey(path, headerKeyCopy))
            using (var session = vault.UnlockBase(0, "pw"))
            {
                Assert.Empty(session.ScanSlots());
                for (var slot = 0; slot < config.SlotsPerBase; slot++)
                {
                    Assert.Throws<InvalidOperationException>(() => session.ReadSlotWithInfo(slot));
                }

                var payload = Encoding.UTF8.GetBytes("written after corruption");
                vault.SaveSlot(0, 3, payload, SlotMediaType.Text);
                var slots = session.ScanSlots();
                Assert.Single(slots);
                Assert.Equal(new SlotInfo(3, SlotMediaType.Text, payload.Length), slots[0]);
                Assert.Equal(payload, session.ReadSlot(3));
            }

            // The same recovery key still opens the recovered/updated container.
            using (var vault = Vault.Open(path, recoveryCode))
            using (var session = vault.UnlockBase(0, "pw"))
            {
                Assert.Equal("written after corruption", Encoding.UTF8.GetString(session.ReadSlot(3)));
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(headerKeyCopy);
        }
    }

    [Fact]
    public void Fuzz_ShardedMediaIndex_RandomAndMutatedPayloads_OnlyThrowExpected()
    {
        var random = new Random(0x5A4D1D8);
        const int slotCount = 16;
        const int slotSize = 1024;
        const int indexSlot = 1;
        var valid = ShardedMediaFormat.Build(
            SlotMediaType.Video,
            totalLength: 5 * slotSize,
            chunkSize: slotSize,
            indexSlot: indexSlot,
            shardSlots: new[] { 0, 2, 3, 4, 5 });
        var iterations = FuzzSettings.Iterations(2000);
        for (var i = 0; i < iterations; i++)
        {
            byte[] payload;
            switch (i % 5)
            {
                case 0:
                    payload = RandomBytes(random, random.Next(0, 128));
                    break;
                case 1:
                    payload = RandomBytes(random, ShardedMediaFormat.HeaderSize + random.Next(0, 32));
                    break;
                case 2:
                {
                    payload = (byte[])valid.Clone();
                    for (var j = 0; j < random.Next(1, 5); j++)
                    {
                        payload[random.Next(payload.Length)] ^= (byte)random.Next(1, 256);
                    }

                    break;
                }
                case 3:
                    payload = valid.AsSpan(0, random.Next(0, valid.Length)).ToArray();
                    break;
                default:
                {
                    payload = (byte[])valid.Clone();
                    // Hostile geometry / count values while keeping the magic.
                    var offsets = new[] { 8, 12, 16, 24, 28, 32 };
                    var offset = offsets[random.Next(offsets.Length)];
                    BinaryPrimitives.WriteInt32LittleEndian(
                        payload.AsSpan(offset),
                        random.Next(2) == 0 ? int.MinValue : int.MaxValue);
                    break;
                }
            }

            AssertOnlyExpectedFailureOrSuccess(
                () =>
                {
                    var parsed = ShardedMediaFormat.Parse(payload, slotCount, slotSize, indexSlot);
                    Assert.InRange(parsed.ShardSlots.Length, 1, slotCount - 1);
                    Assert.Equal(parsed.ShardSlots.Length, parsed.ShardSlots.Distinct().Count());
                    Assert.DoesNotContain(indexSlot, parsed.ShardSlots);
                    Assert.All(parsed.ShardSlots, slot => Assert.InRange(slot, 0, slotCount - 1));
                },
                typeof(InvalidDataException));
        }

        var roundTrip = ShardedMediaFormat.Parse(valid, slotCount, slotSize, indexSlot);
        Assert.Equal(SlotMediaType.Video, roundTrip.MediaType);
        Assert.Equal(new[] { 0, 2, 3, 4, 5 }, roundTrip.ShardSlots);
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
