// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Security.Cryptography;
using System.Text;
using ShotNoTrack.Core;

namespace ShotNoTrack.Services;

/// <summary>
/// One of the three total-space presets offered when creating a simple-mode
/// vault. All four Bases share the same geometry because VaultConfig does not
/// support per-Base capacities.
/// </summary>
public sealed record SimpleModePreset(int Index, int SlotsPerBase, int SlotBodySize)
{
    public VaultConfig CreateConfig()
        => new(SimpleModeConstants.BaseCount, SlotsPerBase, SlotBodySize);

    public long TotalSpaceBytes => CreateConfig().TotalSize;
}

public static class SimpleModeConstants
{
    public const int BaseCount = 4;
    public const int SchemaVersion = 2;

    public static IReadOnlyList<SimpleModePreset> Presets { get; } = new[]
    {
        new SimpleModePreset(0, 32, 8 * 1024 * 1024),
        new SimpleModePreset(1, 64, 8 * 1024 * 1024),
        new SimpleModePreset(2, 96, 10 * 1024 * 1024),
    };

    public static VaultConfig CreateConfig(int presetIndex)
    {
        if (presetIndex < 0 || presetIndex >= Presets.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(presetIndex));
        }

        var config = Presets[presetIndex].CreateConfig();
        config.Validate();
        return config;
    }
}

/// <summary>
/// Role metadata for simple mode. This object is encrypted with a key derived
/// from the platform-protected buffer password and is never written into the
/// vault container itself.
/// </summary>
public sealed class SimpleModeState
{
    public const int Version = SimpleModeConstants.SchemaVersion;

    public int PresetIndex { get; init; }

    public int BufferBaseIndex { get; init; }

    public int MainAlbumBaseIndex { get; init; }

    public int AdditionalBaseIndex1 { get; init; }

    public int AdditionalBaseIndex2 { get; init; }

    /// <summary>
    /// Whether the corresponding additional Base has already been activated.
    /// Stored only inside the encrypted role metadata (schema v2) so the
    /// post-creation add flow never re-activates an occupied Base by mistake
    /// (ActivateBase re-keys and destroys existing content). Schema v1 state
    /// conservatively treats both positions as occupied.
    /// </summary>
    public bool AdditionalBaseActivated1 { get; init; }

    public bool AdditionalBaseActivated2 { get; init; }

    public required byte[] VaultPathHash { get; init; }

    public IReadOnlyList<int> AdditionalBaseIndices =>
        new[] { AdditionalBaseIndex1, AdditionalBaseIndex2 };

    public bool HasFreeAdditionalBase =>
        !AdditionalBaseActivated1 || !AdditionalBaseActivated2;

    public static SimpleModeState CreateRandom(
        int presetIndex,
        string vaultPath,
        bool additional1Activated = false,
        bool additional2Activated = false)
    {
        if (presetIndex < 0 || presetIndex >= SimpleModeConstants.Presets.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(presetIndex));
        }

        var indices = new[] { 0, 1, 2, 3 };
        RandomNumberGenerator.Shuffle(indices);
        var state = new SimpleModeState
        {
            PresetIndex = presetIndex,
            BufferBaseIndex = indices[0],
            MainAlbumBaseIndex = indices[1],
            AdditionalBaseIndex1 = indices[2],
            AdditionalBaseIndex2 = indices[3],
            AdditionalBaseActivated1 = additional1Activated,
            AdditionalBaseActivated2 = additional2Activated,
            VaultPathHash = ComputeVaultPathHash(vaultPath),
        };
        state.Validate();
        return state;
    }

    public SimpleModeState WithAdditionalActivated(int baseIndex)
    {
        if (baseIndex != AdditionalBaseIndex1 && baseIndex != AdditionalBaseIndex2)
        {
            throw new ArgumentException(
                "Base index is not one of the simple-mode additional positions.",
                nameof(baseIndex));
        }

        var next = new SimpleModeState
        {
            PresetIndex = PresetIndex,
            BufferBaseIndex = BufferBaseIndex,
            MainAlbumBaseIndex = MainAlbumBaseIndex,
            AdditionalBaseIndex1 = AdditionalBaseIndex1,
            AdditionalBaseIndex2 = AdditionalBaseIndex2,
            AdditionalBaseActivated1 = AdditionalBaseActivated1 || baseIndex == AdditionalBaseIndex1,
            AdditionalBaseActivated2 = AdditionalBaseActivated2 || baseIndex == AdditionalBaseIndex2,
            VaultPathHash = (byte[])VaultPathHash.Clone(),
        };
        next.Validate();
        return next;
    }

    public void Validate()
    {
        if (PresetIndex < 0 || PresetIndex >= SimpleModeConstants.Presets.Count)
        {
            throw new InvalidDataException("Invalid simple mode preset.");
        }

        var indices = new[]
        {
            BufferBaseIndex,
            MainAlbumBaseIndex,
            AdditionalBaseIndex1,
            AdditionalBaseIndex2,
        };
        var seen = new bool[SimpleModeConstants.BaseCount];
        foreach (var index in indices)
        {
            if (index < 0 || index >= SimpleModeConstants.BaseCount || seen[index])
            {
                throw new InvalidDataException("Simple mode Base roles are not a permutation of 0..3.");
            }

            seen[index] = true;
        }

        if (VaultPathHash.Length != 32)
        {
            throw new InvalidDataException("Invalid simple mode vault path hash.");
        }
    }

    public static byte[] ComputeVaultPathHash(string vaultPath)
    {
        var fullPath = Path.GetFullPath(vaultPath);
        if (OperatingSystem.IsWindows())
        {
            fullPath = fullPath.ToUpperInvariant();
        }

        return SHA256.HashData(Encoding.UTF8.GetBytes(fullPath));
    }
}

/// <summary>
/// App-private storage for simple-mode state and the platform-wrapped buffer
/// password. The role metadata is encrypted with a subkey derived from the
/// buffer password; the wrapped password is managed by the dedicated platform
/// Keystore/CNG protector and is never stored in plaintext.
/// </summary>
public static class SimpleModeStore
{
    private const string MetadataFileName = "simple_mode_meta.bin";
    private const string BufferWrapFileName = "simple_buffer_wrap.bin";
    private const string PathMarkerFileName = "simple_mode_path.bin";
    private const byte MetadataFileVersion = 1;
    private static readonly byte[] MetadataInfo = "ShotNoTrack/simple-mode/meta/v1"u8.ToArray();
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    public static bool HasStateFiles()
    {
        try
        {
            var directory = VaultPaths.DefaultVaultDirectory;
            return !string.IsNullOrWhiteSpace(directory) &&
                File.Exists(Path.Combine(directory, MetadataFileName)) &&
                File.Exists(Path.Combine(directory, BufferWrapFileName)) &&
                File.Exists(Path.Combine(directory, PathMarkerFileName));
        }
        catch
        {
            return false;
        }
    }

    public static bool IsSimpleModeForVault(string vaultPath)
    {
        try
        {
            var directory = VaultPaths.DefaultVaultDirectory;
            if (string.IsNullOrWhiteSpace(directory) ||
                string.IsNullOrWhiteSpace(vaultPath) ||
                !HasStateFiles())
            {
                return false;
            }

            var marker = File.ReadAllBytes(Path.Combine(directory, PathMarkerFileName));
            var expected = SimpleModeState.ComputeVaultPathHash(vaultPath);
            try
            {
                return marker.Length == expected.Length &&
                    CryptographicOperations.FixedTimeEquals(marker, expected);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(expected);
            }
        }
        catch
        {
            return false;
        }
    }

    public static void Save(
        SimpleModeState state,
        ReadOnlySpan<byte> bufferPassword,
        byte[] wrappedBufferPassword)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(wrappedBufferPassword);
        state.Validate();
        if (bufferPassword.Length != 32)
        {
            throw new ArgumentException("Simple mode buffer password must be 32 bytes.", nameof(bufferPassword));
        }

        var directory = VaultPaths.DefaultVaultDirectory;
        Directory.CreateDirectory(directory);
        var metadataPath = Path.Combine(directory, MetadataFileName);
        var wrapPath = Path.Combine(directory, BufferWrapFileName);
        var markerPath = Path.Combine(directory, PathMarkerFileName);
        var metadataTemp = metadataPath + ".tmp";
        var wrapTemp = wrapPath + ".tmp";
        var markerTemp = markerPath + ".tmp";
        try
        {
            var encrypted = EncryptState(state, bufferPassword);
            File.WriteAllBytes(metadataTemp, encrypted);
            File.WriteAllBytes(wrapTemp, wrappedBufferPassword);
            File.WriteAllBytes(markerTemp, state.VaultPathHash);
            File.Move(metadataTemp, metadataPath, overwrite: true);
            File.Move(wrapTemp, wrapPath, overwrite: true);
            File.Move(markerTemp, markerPath, overwrite: true);
        }
        catch
        {
            TryDelete(metadataTemp);
            TryDelete(wrapTemp);
            TryDelete(markerTemp);
            throw;
        }
    }

    public static bool TryReadWrappedBufferPassword(out byte[] wrapped)
    {
        wrapped = Array.Empty<byte>();
        try
        {
            var directory = VaultPaths.DefaultVaultDirectory;
            if (string.IsNullOrWhiteSpace(directory))
            {
                return false;
            }

            var path = Path.Combine(directory, BufferWrapFileName);
            if (!File.Exists(path))
            {
                return false;
            }

            var bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0)
            {
                return false;
            }

            wrapped = bytes;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryDecryptState(
        ReadOnlySpan<byte> bufferPassword,
        string vaultPath,
        out SimpleModeState? state)
    {
        state = null;
        if (bufferPassword.Length != 32)
        {
            return false;
        }

        try
        {
            var directory = VaultPaths.DefaultVaultDirectory;
            if (string.IsNullOrWhiteSpace(directory))
            {
                return false;
            }

            var path = Path.Combine(directory, MetadataFileName);
            if (!File.Exists(path))
            {
                return false;
            }

            var blob = File.ReadAllBytes(path);
            var minimumLength = 1 + SaltSize + NonceSize + TagSize + 6 + 32;
            if (blob.Length < minimumLength || blob[0] != MetadataFileVersion)
            {
                return false;
            }

            var salt = blob.AsSpan(1, SaltSize);
            var nonce = blob.AsSpan(1 + SaltSize, NonceSize);
            var tag = blob.AsSpan(1 + SaltSize + NonceSize, TagSize);
            var ciphertext = blob.AsSpan(1 + SaltSize + NonceSize + TagSize);
            var plaintext = new byte[ciphertext.Length];
            var key = new byte[32];
            try
            {
                DeriveKey(bufferPassword, salt, key);
                using var aes = new AesGcm(key, TagSize);
                aes.Decrypt(nonce, ciphertext, tag, plaintext);
                var parsed = ParseState(plaintext);
                if (parsed is null)
                {
                    return false;
                }

                var expectedHash = SimpleModeState.ComputeVaultPathHash(vaultPath);
                if (!CryptographicOperations.FixedTimeEquals(parsed.VaultPathHash, expectedHash))
                {
                    CryptographicOperations.ZeroMemory(expectedHash);
                    return false;
                }

                CryptographicOperations.ZeroMemory(expectedHash);
                state = parsed;
                return true;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
                CryptographicOperations.ZeroMemory(key);
            }
        }
        catch
        {
            state = null;
            return false;
        }
    }

    public static void Clear()
    {
        try
        {
            var directory = VaultPaths.DefaultVaultDirectory;
            if (string.IsNullOrWhiteSpace(directory))
            {
                return;
            }

            WipeAndDelete(Path.Combine(directory, MetadataFileName));
            WipeAndDelete(Path.Combine(directory, BufferWrapFileName));
            WipeAndDelete(Path.Combine(directory, PathMarkerFileName));
            WipeAndDelete(Path.Combine(directory, MetadataFileName + ".tmp"));
            WipeAndDelete(Path.Combine(directory, BufferWrapFileName + ".tmp"));
            WipeAndDelete(Path.Combine(directory, PathMarkerFileName + ".tmp"));
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    private static byte[] EncryptState(SimpleModeState state, ReadOnlySpan<byte> bufferPassword)
    {
        var plaintext = SerializeState(state);
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var tag = new byte[TagSize];
        var ciphertext = new byte[plaintext.Length];
        var key = new byte[32];
        try
        {
            DeriveKey(bufferPassword, salt, key);
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plaintext, ciphertext, tag);
            var output = new byte[1 + SaltSize + NonceSize + TagSize + ciphertext.Length];
            output[0] = MetadataFileVersion;
            salt.CopyTo(output.AsSpan(1, SaltSize));
            nonce.CopyTo(output.AsSpan(1 + SaltSize, NonceSize));
            tag.CopyTo(output.AsSpan(1 + SaltSize + NonceSize, TagSize));
            ciphertext.CopyTo(output.AsSpan(1 + SaltSize + NonceSize + TagSize));
            return output;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static void DeriveKey(
        ReadOnlySpan<byte> bufferPassword,
        ReadOnlySpan<byte> salt,
        Span<byte> key)
    {
        var ikm = bufferPassword.ToArray();
        try
        {
            HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, key, salt, MetadataInfo);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(ikm);
        }
    }

    private static byte[] SerializeState(SimpleModeState state)
    {
        var bytes = new byte[8 + 32];
        bytes[0] = (byte)SimpleModeState.Version;
        bytes[1] = checked((byte)state.PresetIndex);
        bytes[2] = checked((byte)state.BufferBaseIndex);
        bytes[3] = checked((byte)state.MainAlbumBaseIndex);
        bytes[4] = checked((byte)state.AdditionalBaseIndex1);
        bytes[5] = checked((byte)state.AdditionalBaseIndex2);
        bytes[6] = state.AdditionalBaseActivated1 ? (byte)1 : (byte)0;
        bytes[7] = state.AdditionalBaseActivated2 ? (byte)1 : (byte)0;
        state.VaultPathHash.CopyTo(bytes.AsSpan(8, 32));
        return bytes;
    }

    private static SimpleModeState? ParseState(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 6 + 32)
        {
            return null;
        }

        var version = bytes[0];
        if (version == 1)
        {
            if (bytes.Length != 6 + 32)
            {
                return null;
            }

            // Older metadata did not record activation flags. Treat both
            // additional positions as occupied so post-creation add can never
            // re-key an existing album with a different password.
            var legacy = new SimpleModeState
            {
                PresetIndex = bytes[1],
                BufferBaseIndex = bytes[2],
                MainAlbumBaseIndex = bytes[3],
                AdditionalBaseIndex1 = bytes[4],
                AdditionalBaseIndex2 = bytes[5],
                AdditionalBaseActivated1 = true,
                AdditionalBaseActivated2 = true,
                VaultPathHash = bytes.Slice(6, 32).ToArray(),
            };
            try
            {
                legacy.Validate();
                return legacy;
            }
            catch (InvalidDataException)
            {
                return null;
            }
        }

        if (version != SimpleModeState.Version || bytes.Length != 8 + 32)
        {
            return null;
        }

        if (bytes[6] > 1 || bytes[7] > 1)
        {
            return null;
        }

        var state = new SimpleModeState
        {
            PresetIndex = bytes[1],
            BufferBaseIndex = bytes[2],
            MainAlbumBaseIndex = bytes[3],
            AdditionalBaseIndex1 = bytes[4],
            AdditionalBaseIndex2 = bytes[5],
            AdditionalBaseActivated1 = bytes[6] == 1,
            AdditionalBaseActivated2 = bytes[7] == 1,
            VaultPathHash = bytes.Slice(8, 32).ToArray(),
        };
        try
        {
            state.Validate();
            return state;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static void WipeAndDelete(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            var length = new FileInfo(path).Length;
            if (length > 0)
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
                var zeros = new byte[(int)Math.Min(length, 4096)];
                long remaining = length;
                while (remaining > 0)
                {
                    var count = (int)Math.Min(zeros.Length, remaining);
                    stream.Write(zeros, 0, count);
                    remaining -= count;
                }

                stream.Flush(true);
            }
        }
        catch
        {
            // Best-effort overwrite; deletion below still runs.
        }

        TryDelete(path);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
    }
}
