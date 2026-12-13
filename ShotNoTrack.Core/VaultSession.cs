using System.Buffers.Binary;
using System.Security.Cryptography;

namespace ShotNoTrack.Core;

/// <summary>
/// An unlocked view of one base. The private key lives only in this object's
/// memory and is released on Dispose.
/// </summary>
public sealed class VaultSession : IDisposable
{
    private static readonly byte[] SlotMagic = "SNTSLOT1"u8.ToArray();

    private readonly Vault _vault;
    private readonly RSA _rsa;
    private readonly int _slotCount;
    private readonly int _slotSize;
    private bool _disposed;

    internal VaultSession(Vault vault, int baseIndex, RSA rsa, int slotCount, int slotSize)
    {
        _vault = vault;
        BaseIndex = baseIndex;
        _rsa = rsa;
        _slotCount = slotCount;
        _slotSize = slotSize;
    }

    public int BaseIndex { get; }

    public IReadOnlyList<SlotInfo> ScanSlots()
    {
        ThrowIfDisposed();
        var result = new List<SlotInfo>();
        var header = new byte[VaultLayout.SlotHeaderSize];
        for (var slot = 0; slot < _slotCount; slot++)
        {
            _vault.ReadSlotHeader(BaseIndex, slot, header);
            if (TryReadMeta(header, out var meta, out var slotKey))
            {
                CryptographicOperations.ZeroMemory(slotKey);
                result.Add(new SlotInfo(slot, (SlotMediaType)meta.Type, (int)meta.Length));
            }
        }

        return result;
    }

    public byte[] ReadSlot(int slotIndex)
    {
        ThrowIfDisposed();
        if (slotIndex < 0 || slotIndex >= _slotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(slotIndex));
        }

        var header = new byte[VaultLayout.SlotHeaderSize];
        _vault.ReadSlotHeader(BaseIndex, slotIndex, header);
        if (!TryReadMeta(header, out var meta, out var slotKey))
        {
            throw new InvalidOperationException("Slot is empty or unreadable.");
        }

        var body = new byte[_slotSize];
        byte[]? plaintext = null;
        try
        {
            _vault.ReadSlotBody(BaseIndex, slotIndex, body);
            plaintext = VaultCrypto.Decrypt(
                slotKey,
                header.AsSpan(VaultLayout.S_BodyNonce, VaultLayout.AesNonceSize),
                body,
                header.AsSpan(VaultLayout.S_BodyTag, VaultLayout.AesTagSize));

            if (plaintext.Length < meta.Length)
            {
                throw new InvalidDataException("Slot metadata is larger than the slot body.");
            }

            return plaintext.AsSpan(0, (int)meta.Length).ToArray();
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

    private bool TryReadMeta(ReadOnlySpan<byte> slotHeader, out SlotMeta meta, out byte[] slotKey)
    {
        meta = default;
        slotKey = Array.Empty<byte>();
        byte[]? key = null;
        try
        {
            key = _rsa.Decrypt(
                slotHeader.Slice(VaultLayout.S_WrappedKey, VaultLayout.WrappedKeySize).ToArray(),
                RSAEncryptionPadding.OaepSHA256);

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
                if (version != 1 || length > VaultLayout.SlotBodySize)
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
        _rsa.Dispose();
    }

    private readonly record struct SlotMeta(uint Length, uint Type);
}
