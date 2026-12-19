// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Buffers.Binary;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Parameters;

namespace ShotNoTrack.Core;

/// <summary>
/// An unlocked view of one base. The ML-KEM private key lives only in this
/// object's memory and is released on Dispose.
/// </summary>
public sealed class VaultSession : IDisposable
{
    private static readonly byte[] SlotMagic = "SNTSLOT1"u8.ToArray();

    private readonly Vault _vault;
    private readonly MLKemPrivateKeyParameters _privateKey;
    private readonly int[] _physicalSlots;
    private readonly int _slotCount;
    private readonly int _slotSize;
    private bool _disposed;

    internal VaultSession(
        Vault vault,
        int baseIndex,
        MLKemPrivateKeyParameters privateKey,
        int slotCount,
        int slotSize,
        byte[] slotMapping)
    {
        _vault = vault;
        BaseIndex = baseIndex;
        _privateKey = privateKey;
        _slotCount = slotCount;
        _slotSize = slotSize;
        if (slotMapping.Length != slotCount)
        {
            throw new ArgumentException("Slot mapping length does not match the base layout.", nameof(slotMapping));
        }

        _physicalSlots = new int[slotCount];
        var seen = new bool[slotCount];
        for (var logical = 0; logical < slotCount; logical++)
        {
            var physical = slotMapping[logical];
            if (physical >= slotCount || seen[physical])
            {
                throw new ArgumentException("Slot mapping is not a valid permutation.", nameof(slotMapping));
            }

            seen[physical] = true;
            _physicalSlots[logical] = physical;
        }
    }

    public int BaseIndex { get; }

    public IReadOnlyList<SlotInfo> ScanSlots()
    {
        ThrowIfDisposed();
        var result = new List<SlotInfo>();
        var header = new byte[VaultLayout.SlotHeaderSize];
        for (var slot = 0; slot < _slotCount; slot++)
        {
            _vault.ReadSlotHeaderAtPhysical(BaseIndex, _physicalSlots[slot], header);
            if (TryReadMeta(header, out var meta, out var slotKey))
            {
                CryptographicOperations.ZeroMemory(slotKey);
                result.Add(new SlotInfo(slot, (SlotMediaType)meta.Type, (int)meta.Length));
            }
        }

        return result;
    }

    public byte[] ReadSlot(int slotIndex) => ReadSlotWithInfo(slotIndex).Data;

    public SlotReadResult ReadSlotWithInfo(int slotIndex)
    {
        ThrowIfDisposed();
        if (slotIndex < 0 || slotIndex >= _slotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(slotIndex));
        }

        var physicalSlot = _physicalSlots[slotIndex];
        var header = new byte[VaultLayout.SlotHeaderSize];
        _vault.ReadSlotHeaderAtPhysical(BaseIndex, physicalSlot, header);
        if (!TryReadMeta(header, out var meta, out var slotKey))
        {
            throw new InvalidOperationException("Slot is empty or unreadable.");
        }

        var body = new byte[_slotSize];
        byte[]? plaintext = null;
        try
        {
            _vault.ReadSlotBodyAtPhysical(BaseIndex, physicalSlot, body);
            plaintext = VaultCrypto.Decrypt(
                slotKey,
                header.AsSpan(VaultLayout.S_BodyNonce, VaultLayout.AesNonceSize),
                body,
                header.AsSpan(VaultLayout.S_BodyTag, VaultLayout.AesTagSize));

            if (plaintext.Length < meta.Length)
            {
                throw new InvalidDataException("Slot metadata is larger than the slot body.");
            }

            var data = plaintext.AsSpan(0, (int)meta.Length).ToArray();
            var info = new SlotInfo(slotIndex, (SlotMediaType)meta.Type, (int)meta.Length);
            return new SlotReadResult(info, data);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(slotKey);
            CryptographicOperations.ZeroMemory(body);
            if (plaintext is not null)
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
    }

    /// <summary>
    /// Reads only the encrypted metadata of one slot without decrypting its
    /// body. Returns null for an empty/unreadable slot.
    /// </summary>
    public SlotInfo? TryGetSlotInfo(int slotIndex)
    {
        ThrowIfDisposed();
        if (slotIndex < 0 || slotIndex >= _slotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(slotIndex));
        }

        var header = new byte[VaultLayout.SlotHeaderSize];
        _vault.ReadSlotHeaderAtPhysical(BaseIndex, _physicalSlots[slotIndex], header);
        if (!TryReadMeta(header, out var meta, out var slotKey))
        {
            return null;
        }

        CryptographicOperations.ZeroMemory(slotKey);
        return new SlotInfo(slotIndex, (SlotMediaType)meta.Type, (int)meta.Length);
    }

    /// <summary>
    /// Reads an encrypted media index from <paramref name="indexSlotIndex"/>,
    /// then reads and reassembles all referenced shard slots. The returned data
    /// buffer is the caller's responsibility to zero after use.
    /// </summary>
    public ShardedMediaReadResult ReadShardedMedia(int indexSlotIndex)
    {
        ThrowIfDisposed();
        if (indexSlotIndex < 0 || indexSlotIndex >= _slotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(indexSlotIndex));
        }

        var indexResult = ReadSlotWithInfo(indexSlotIndex);
        var indexBytes = indexResult.Data;
        try
        {
            if (indexResult.Info.Type != SlotMediaType.Index)
            {
                throw new InvalidDataException("Slot is not a sharded-media index.");
            }

            var index = ShardedMediaFormat.Parse(indexBytes, _slotCount, _slotSize, indexSlotIndex);
            var totalLength = index.TotalLength;
            if (totalLength <= 0 || totalLength > int.MaxValue)
            {
                throw new InvalidDataException("Sharded media is too large to read into memory.");
            }

            var data = new byte[(int)totalLength];
            try
            {
                var offset = 0;
                for (var i = 0; i < index.ShardSlots.Length; i++)
                {
                    var expectedLength = (int)Math.Min(_slotSize, totalLength - offset);
                    var shard = ReadSlotWithInfo(index.ShardSlots[i]);
                    try
                    {
                        if (shard.Info.Type != SlotMediaType.Shard ||
                            shard.Data.Length != expectedLength)
                        {
                            throw new InvalidDataException(
                                $"Shard slot {index.ShardSlots[i]} does not match the media index.");
                        }

                        shard.Data.AsSpan().CopyTo(data.AsSpan(offset, expectedLength));
                        offset += expectedLength;
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(shard.Data);
                    }
                }

                if (offset != totalLength)
                {
                    throw new InvalidDataException("Sharded media length mismatch.");
                }

                return new ShardedMediaReadResult(
                    indexSlotIndex,
                    index.MediaType,
                    totalLength,
                    index.ShardSlots,
                    data);
            }
            catch
            {
                CryptographicOperations.ZeroMemory(data);
                throw;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(indexBytes);
        }
    }

    private bool TryReadMeta(ReadOnlySpan<byte> slotHeader, out SlotMeta meta, out byte[] slotKey)
    {
        meta = default;
        slotKey = Array.Empty<byte>();

        byte[]? key = null;
        try
        {
            var encapsulation = slotHeader.Slice(
                VaultLayout.S_Encapsulation,
                VaultLayout.EncapsulationSize);
            key = MlKem.Decapsulate(_privateKey, encapsulation);

            var plaintext = VaultCrypto.Decrypt(
                key,
                slotHeader.Slice(VaultLayout.S_MetaNonce, VaultLayout.AesNonceSize),
                slotHeader.Slice(VaultLayout.S_MetaCiphertext, VaultLayout.SlotMetaSize),
                slotHeader.Slice(
                    VaultLayout.S_MetaCiphertext + VaultLayout.SlotMetaSize,
                    VaultLayout.AesTagSize));

            try
            {
                if (plaintext.Length != VaultLayout.SlotMetaSize)
                {
                    return false;
                }

                if (!plaintext.AsSpan(0, 8).SequenceEqual(SlotMagic))
                {
                    return false;
                }

                var version = BinaryPrimitives.ReadUInt32LittleEndian(plaintext.AsSpan(8));
                var length = BinaryPrimitives.ReadUInt32LittleEndian(plaintext.AsSpan(12));
                var type = BinaryPrimitives.ReadUInt32LittleEndian(plaintext.AsSpan(16));
                if (version != 1 || length > _slotSize)
                {
                    return false;
                }

                meta = new SlotMeta(length, type);
                slotKey = key;
                key = null;
                return true;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
        catch (CryptographicException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
        finally
        {
            if (key is not null)
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        MlKem.DestroyPrivateKeyMaterial(_privateKey);
    }

    private readonly record struct SlotMeta(uint Length, uint Type);
}
