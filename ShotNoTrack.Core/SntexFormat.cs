// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Buffers.Binary;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Parameters;

namespace ShotNoTrack.Core;

internal readonly record struct SntexHeader(byte[] Salt, byte[] Nonce, long PaddedPlaintextLength);

internal static class SntexFormat
{
    public static ReadOnlySpan<byte> OuterMagic => "SNTEX001"u8;
    public static ReadOnlySpan<byte> InnerMagic => "SNTEXPV1"u8;
    public static ReadOnlySpan<byte> InnerMagicV2 => "SNTEXPV2"u8;
    public static ReadOnlySpan<byte> KeyDerivationInfo => "ShotNoTrack/sntex/key/v1"u8;

    public const byte OuterFormatVersion = 1;
    public const byte OuterAlgorithmSuite = 1; // HKDF-SHA256 + AES-256-GCM
    public const ushort InnerFormatVersion = 1;
    public const ushort InnerFormatVersionV2 = 2;

    // Inner v1 reserved both bytes 10..11; v2 uses byte 10 for the vault-wide
    // KEM mode (0 = ML-KEM-768, 1 = ML-KEM-1024) and keeps byte 11 zero.
    public const int InnerKemModeOffset = 10;
    public const int InnerReservedOffset = 11;
    public const byte InnerKemModeMlKem768 = 0;
    public const byte InnerKemModeMlKem1024 = 1;

    public const int OuterHeaderSize = 64;
    public const int SaltSize = 16;
    public const int NonceSize = 12;
    public const int TagSize = 16;
    public const int InnerHeaderSize = 32;
    public const int InnerHeaderSizeV2 = 48;
    public const long PaddingBucketSize = 64L * 1024;
    public const long MaxPaddedPlaintextLength = VaultLayout.MaxTotalSize + (64L * 1024 * 1024);

    public const int OuterMagicOffset = 0;
    public const int OuterVersionOffset = 8;
    public const int OuterSuiteOffset = 9;
    public const int OuterSaltOffset = 12;
    public const int OuterNonceOffset = 28;
    public const int OuterPaddedLengthOffset = 40;

    public const int InnerMagicOffset = 0;
    public const int InnerVersionOffset = 8;
    public const int InnerBaseCountOffset = 12;
    public const int InnerSlotsPerBaseOffset = 16;
    public const int InnerSlotBodySizeOffset = 20;
    public const int InnerLengthOffset = 24;
    public const int InnerArgonMemoryOffset = 32;
    public const int InnerArgonIterationsOffset = 36;
    public const int InnerArgonParallelismOffset = 40;
    public const int InnerV2ReservedOffset = 44;
    public const int InnerV2ReservedSize = 4;

    public static byte[] BuildOuterHeader(byte[] salt, byte[] nonce, long paddedLength)
    {
        if (salt.Length != SaltSize || nonce.Length != NonceSize)
        {
            throw new ArgumentException("Invalid outer header parameter length.");
        }

        if (paddedLength <= 0 || paddedLength > MaxPaddedPlaintextLength)
        {
            throw new ArgumentOutOfRangeException(nameof(paddedLength));
        }

        var header = new byte[OuterHeaderSize];
        OuterMagic.CopyTo(header.AsSpan(OuterMagicOffset));
        header[OuterVersionOffset] = OuterFormatVersion;
        header[OuterSuiteOffset] = OuterAlgorithmSuite;
        salt.CopyTo(header.AsSpan(OuterSaltOffset, SaltSize));
        nonce.CopyTo(header.AsSpan(OuterNonceOffset, NonceSize));
        BinaryPrimitives.WriteUInt64LittleEndian(
            header.AsSpan(OuterPaddedLengthOffset, sizeof(ulong)),
            (ulong)paddedLength);
        return header;
    }

    public static SntexHeader ParseOuterHeader(ReadOnlySpan<byte> header, long fileLength)
    {
        if (header.Length != OuterHeaderSize)
        {
            throw new InvalidDataException("Exchange file header is truncated.");
        }

        if (!header.Slice(OuterMagicOffset, OuterMagic.Length).SequenceEqual(OuterMagic) ||
            header[OuterVersionOffset] != OuterFormatVersion ||
            header[OuterSuiteOffset] != OuterAlgorithmSuite ||
            header[10] != 0 ||
            header[11] != 0)
        {
            throw new InvalidDataException("Unsupported or invalid Shot No Track exchange file header.");
        }

        if (header[48..OuterHeaderSize].IndexOfAnyExcept((byte)0) >= 0)
        {
            throw new InvalidDataException("Exchange file header reserved fields must be zero.");
        }

        var paddedLengthRaw = BinaryPrimitives.ReadUInt64LittleEndian(
            header.Slice(OuterPaddedLengthOffset, sizeof(ulong)));
        if (paddedLengthRaw == 0 ||
            paddedLengthRaw > (ulong)MaxPaddedPlaintextLength ||
            paddedLengthRaw > long.MaxValue - OuterHeaderSize - TagSize)
        {
            throw new InvalidDataException("Exchange file padded plaintext length is invalid.");
        }

        var paddedLength = (long)paddedLengthRaw;
        var expectedFileLength = checked((long)OuterHeaderSize + paddedLength + TagSize);
        if (fileLength != expectedFileLength)
        {
            throw new InvalidDataException("Exchange file length does not match its header.");
        }

        var salt = header.Slice(OuterSaltOffset, SaltSize).ToArray();
        var nonce = header.Slice(OuterNonceOffset, NonceSize).ToArray();
        return new SntexHeader(salt, nonce, paddedLength);
    }

    public static long PadPlaintextLength(long innerLength)
    {
        if (innerLength <= 0 || innerLength > MaxPaddedPlaintextLength)
        {
            throw new InvalidDataException("Portable vault payload is too large.");
        }

        var padded = checked(
            ((innerLength + PaddingBucketSize - 1) / PaddingBucketSize) * PaddingBucketSize);
        if (padded > MaxPaddedPlaintextLength)
        {
            throw new InvalidDataException("Padded portable vault payload is too large.");
        }

        return padded;
    }

    public static byte[] DeriveOuterKey(ReadOnlySpan<byte> exchangeKey, ReadOnlySpan<byte> salt)
    {
        if (exchangeKey.Length != SntexKey.KeySize)
        {
            throw new ArgumentException("Exchange key must be 32 bytes.", nameof(exchangeKey));
        }

        if (salt.Length != SaltSize)
        {
            throw new ArgumentException("Salt must be 16 bytes.", nameof(salt));
        }

        var key = new byte[VaultLayout.AesKeySize];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, exchangeKey, key, salt, KeyDerivationInfo);
        return key;
    }
}

internal sealed class SntexEncryptWriter : IDisposable
{
    private const int BufferSize = 64 * 1024;
    private readonly Stream _output;
    private readonly GcmBlockCipher _cipher;
    private readonly byte[] _plainBuffer = new byte[BufferSize];
    private readonly byte[] _cipherBuffer = new byte[BufferSize + 64];
    private int _plainCount;
    private bool _finished;
    private bool _disposed;

    public SntexEncryptWriter(Stream output, byte[] key, byte[] nonce, byte[] associatedData)
    {
        _output = output;
        _cipher = new GcmBlockCipher(new AesEngine());
        _cipher.Init(
            forEncryption: true,
            new AeadParameters(new KeyParameter(key), 128, nonce, associatedData));
    }

    public void Write(ReadOnlySpan<byte> data)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_finished)
        {
            throw new InvalidOperationException("Exchange encryption stream is already finished.");
        }

        while (!data.IsEmpty)
        {
            var space = _plainBuffer.Length - _plainCount;
            var take = Math.Min(space, data.Length);
            data[..take].CopyTo(_plainBuffer.AsSpan(_plainCount));
            _plainCount += take;
            data = data[take..];
            if (_plainCount == _plainBuffer.Length)
            {
                FlushBuffer();
            }
        }
    }

    public void Finish()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_finished)
        {
            return;
        }

        FlushBuffer();
        var finalLength = _cipher.DoFinal(_cipherBuffer, 0);
        if (finalLength > 0)
        {
            _output.Write(_cipherBuffer, 0, finalLength);
        }
        _output.Flush();
        _finished = true;
    }

    private void FlushBuffer()
    {
        if (_plainCount == 0)
        {
            return;
        }

        var outputLength = _cipher.ProcessBytes(_plainBuffer, 0, _plainCount, _cipherBuffer, 0);
        if (outputLength > 0)
        {
            _output.Write(_cipherBuffer, 0, outputLength);
        }
        _plainCount = 0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CryptographicOperations.ZeroMemory(_plainBuffer);
        CryptographicOperations.ZeroMemory(_cipherBuffer);
    }
}

internal sealed class SntexDecryptReader : IDisposable
{
    private const int BufferSize = 64 * 1024;
    private readonly Stream _input;
    private readonly GcmBlockCipher _cipher;
    private readonly byte[] _inBuffer = new byte[BufferSize];
    private readonly byte[] _outBuffer = new byte[BufferSize + 64];
    private long _remainingCiphertextWithTag;
    private int _outPos;
    private int _outLen;
    private bool _finalized;
    private bool _disposed;

    public SntexDecryptReader(
        Stream input,
        byte[] key,
        byte[] nonce,
        byte[] associatedData,
        long paddedLength)
    {
        _input = input;
        _remainingCiphertextWithTag = checked(paddedLength + SntexFormat.TagSize);
        _cipher = new GcmBlockCipher(new AesEngine());
        _cipher.Init(
            forEncryption: false,
            new AeadParameters(new KeyParameter(key), 128, nonce, associatedData));
    }

    public int Read(Span<byte> destination)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (destination.IsEmpty)
        {
            return 0;
        }

        while (_outPos >= _outLen)
        {
            if (!FillBuffer())
            {
                return 0;
            }
        }

        var count = Math.Min(destination.Length, _outLen - _outPos);
        _outBuffer.AsSpan(_outPos, count).CopyTo(destination);
        _outPos += count;
        return count;
    }

    public void ReadExactly(Span<byte> destination)
    {
        var offset = 0;
        while (offset < destination.Length)
        {
            var read = Read(destination[offset..]);
            if (read <= 0)
            {
                throw new InvalidDataException("Exchange file is truncated.");
            }

            offset += read;
        }
    }

    public void VerifyCompleted()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_outPos != _outLen)
        {
            throw new InvalidDataException("Exchange file contains trailing plaintext.");
        }

        _outPos = 0;
        _outLen = 0;
        if (FillBuffer())
        {
            throw new InvalidDataException("Exchange file contains trailing plaintext.");
        }

        if (_remainingCiphertextWithTag != 0 ||
            !_finalized ||
            _input.Position != _input.Length)
        {
            throw new InvalidDataException("Exchange file is truncated or has trailing data.");
        }
    }

    private bool FillBuffer()
    {
        while (true)
        {
            if (_remainingCiphertextWithTag > 0)
            {
                var toRead = (int)Math.Min(_inBuffer.Length, _remainingCiphertextWithTag);
                _input.ReadExactly(_inBuffer.AsSpan(0, toRead));
                _remainingCiphertextWithTag -= toRead;
                var outputLength = _cipher.ProcessBytes(_inBuffer, 0, toRead, _outBuffer, 0);
                if (outputLength > 0)
                {
                    _outPos = 0;
                    _outLen = outputLength;
                    return true;
                }

                continue;
            }

            if (!_finalized)
            {
                _finalized = true;
                int outputLength;
                try
                {
                    outputLength = _cipher.DoFinal(_outBuffer, 0);
                }
                catch (InvalidCipherTextException ex)
                {
                    throw new CryptographicException("Exchange file authentication failed.", ex);
                }

                if (outputLength > 0)
                {
                    _outPos = 0;
                    _outLen = outputLength;
                    return true;
                }

                return false;
            }

            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CryptographicOperations.ZeroMemory(_inBuffer);
        CryptographicOperations.ZeroMemory(_outBuffer);
    }
}
