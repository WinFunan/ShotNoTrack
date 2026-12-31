// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace ShotNoTrack.Core;

public sealed partial class Vault
{
    private const int PortableBaseHeaderFixedSize = 4 + 16 + 12 + 12 + 4 + 16 + 4; // 68 bytes without key blobs
    private const int PortablePaddingChunkSize = 64 * 1024;

    internal void ExportSntexCore(string outputPath, ReadOnlySpan<byte> exchangeKey)
    {
        ThrowIfDisposed();
        if (exchangeKey.Length != SntexKey.KeySize)
        {
            throw new ArgumentException("Exchange key must be 32 bytes.", nameof(exchangeKey));
        }

        var fullPath = System.IO.Path.GetFullPath(outputPath);
        if (string.Equals(
                fullPath,
                System.IO.Path.GetFullPath(Path),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "Exchange output path must differ from the vault path.",
                nameof(outputPath));
        }

        var directory = System.IO.Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = fullPath + ".tmp-" + RandomNumberGenerator.GetHexString(16);
        var originalPosition = _stream.Position;
        List<BaseHeader>? baseHeaders = null;
        byte[]? salt = null;
        byte[]? nonce = null;
        byte[]? outerHeader = null;
        byte[]? innerHeader = null;
        byte[]? outerKey = null;
        byte[]? slotBuffer = null;
        var committed = false;
        try
        {
            baseHeaders = new List<BaseHeader>(Config.BaseCount);
            for (var baseIndex = 0; baseIndex < Config.BaseCount; baseIndex++)
            {
                baseHeaders.Add(ReadBaseHeader(baseIndex));
            }

            var innerLength = ComputePortableInnerLength(baseHeaders);
            var paddedLength = SntexFormat.PadPlaintextLength(innerLength);
            salt = RandomNumberGenerator.GetBytes(SntexFormat.SaltSize);
            nonce = RandomNumberGenerator.GetBytes(SntexFormat.NonceSize);
            outerHeader = SntexFormat.BuildOuterHeader(salt, nonce, paddedLength);
            outerKey = SntexFormat.DeriveOuterKey(exchangeKey, salt);
            innerHeader = BuildPortableInnerHeader(innerLength);
            slotBuffer = new byte[Config.SlotRecordSize];

            using (var output = new FileStream(
                       tempPath,
                       FileMode.CreateNew,
                       FileAccess.ReadWrite,
                       FileShare.None,
                       1 << 16))
            {
                output.Write(outerHeader);
                using (var writer = new SntexEncryptWriter(output, outerKey, nonce, outerHeader))
                {
                    writer.Write(innerHeader);
                    for (var baseIndex = 0; baseIndex < Config.BaseCount; baseIndex++)
                    {
                        var header = baseHeaders[baseIndex];
                        WritePortableBaseHeader(writer, header);
                        for (var logicalSlot = 0; logicalSlot < Config.SlotsPerBase; logicalSlot++)
                        {
                            var physicalSlot = header.SlotMapping[logicalSlot];
                            ReadExactly(slotBuffer, Config.SlotOffset(baseIndex, physicalSlot));
                            writer.Write(slotBuffer);
                        }
                    }

                    WritePortablePadding(writer, paddedLength - innerLength);
                    writer.Finish();
                }

                VaultFileTimestampObfuscator.ObfuscateAllTimestamps(output.SafeFileHandle);
                output.Flush(true);
            }

            File.Move(tempPath, fullPath, overwrite: true);
            committed = true;
        }
        finally
        {
            if (baseHeaders is not null)
            {
                foreach (var header in baseHeaders)
                {
                    ZeroPortableBaseHeader(header);
                }
            }

            ZeroMemoryIfPresent(salt);
            ZeroMemoryIfPresent(nonce);
            ZeroMemoryIfPresent(outerHeader);
            ZeroMemoryIfPresent(innerHeader);
            ZeroMemoryIfPresent(outerKey);
            ZeroMemoryIfPresent(slotBuffer);
            try
            {
                _stream.Position = originalPosition;
            }
            catch
            {
                // Best-effort stream position restore.
            }

            if (!committed)
            {
                TryDeleteFile(tempPath);
            }
        }
    }

    internal static SntexImportResult ImportSntexCore(
        string inputPath,
        string outputPath,
        ReadOnlySpan<byte> exchangeKey,
        VaultEnvelopeProfile envelopeProfile,
        VaultFileTimestampObfuscation fileTimestampObfuscation)
    {
        _ = VaultEnvelopeLayout.For(envelopeProfile);
        if (!Enum.IsDefined(fileTimestampObfuscation))
        {
            throw new ArgumentOutOfRangeException(nameof(fileTimestampObfuscation));
        }

        if (exchangeKey.Length != SntexKey.KeySize)
        {
            throw new ArgumentException("Exchange key must be 32 bytes.", nameof(exchangeKey));
        }

        var fullInputPath = System.IO.Path.GetFullPath(inputPath);
        var fullOutputPath = System.IO.Path.GetFullPath(outputPath);
        if (string.Equals(fullInputPath, fullOutputPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "Output vault path must differ from the exchange file path.",
                nameof(outputPath));
        }

        var directory = System.IO.Path.GetDirectoryName(fullOutputPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = fullOutputPath + ".tmp-" + RandomNumberGenerator.GetHexString(16);
        PinnedByteBuffer? headerKey = null;
        PinnedByteBuffer? recoveryKey = null;
        FileStream? targetStream = null;
        Vault? stagingVault = null;
        byte[]? outerHeader = null;
        byte[]? outerKey = null;
        byte[]? innerHeader = null;
        byte[]? slotBuffer = null;
        var recoveryTransferred = false;
        var movedToOutput = false;
        try
        {
            if (!File.Exists(fullInputPath))
            {
                throw new FileNotFoundException("Exchange file not found.", fullInputPath);
            }

            using (var input = new FileStream(
                       fullInputPath,
                       FileMode.Open,
                       FileAccess.Read,
                       FileShare.Read,
                       1 << 16))
            {
                var fileLength = input.Length;
                if (fileLength < SntexFormat.OuterHeaderSize + SntexFormat.TagSize)
                {
                    throw new InvalidDataException("Exchange file is truncated.");
                }

                outerHeader = new byte[SntexFormat.OuterHeaderSize];
                input.ReadExactly(outerHeader);
                var outer = SntexFormat.ParseOuterHeader(outerHeader, fileLength);
                try
                {
                    outerKey = SntexFormat.DeriveOuterKey(exchangeKey, outer.Salt);
                    using (var reader = new SntexDecryptReader(
                               input,
                               outerKey,
                               outer.Nonce,
                               outerHeader,
                               outer.PaddedPlaintextLength))
                    {
                        innerHeader = ReadPortableInnerHeader(reader, out var innerHeaderSize);
                        var vaultConfig = ParsePortableInnerHeader(innerHeader, out var innerLength);
                        var slotRecordSize = vaultConfig.SlotRecordSize;
                        ValidatePortableInnerLength(
                            vaultConfig,
                            slotRecordSize,
                            innerLength,
                            innerHeaderSize);
                        if (innerLength > outer.PaddedPlaintextLength)
                        {
                            throw new InvalidDataException("Portable vault payload length exceeds outer length.");
                        }

                        headerKey = new PinnedByteBuffer(VaultLayout.HeaderKeySize);
                        RandomNumberGenerator.Fill(headerKey.AsSpan());
                        recoveryKey = new PinnedByteBuffer(VaultLayout.RecoveryKeySize);
                        RandomNumberGenerator.Fill(recoveryKey.AsSpan());

                        targetStream = new FileStream(
                            tempPath,
                            FileMode.CreateNew,
                            FileAccess.ReadWrite,
                            FileShare.None,
                            1 << 16);
                        targetStream.SetLength(vaultConfig.TotalSize);
                        FillRandom(targetStream, vaultConfig.TotalSize);
                        WriteNewEnvelope(
                            targetStream,
                            headerKey.AsReadOnlySpan(),
                            recoveryKey.AsReadOnlySpan(),
                            vaultConfig.ToManifest(),
                            envelopeProfile);
                        targetStream.Flush(true);

                        stagingVault = new Vault(
                            tempPath,
                            targetStream,
                            vaultConfig,
                            headerKey.AsReadOnlySpan(),
                            envelopeProfile,
                            fileTimestampObfuscation);
                        targetStream = null; // Owned by stagingVault.

                        slotBuffer = new byte[slotRecordSize];
                        long consumedInner = innerHeaderSize;
                        for (var baseIndex = 0; baseIndex < vaultConfig.BaseCount; baseIndex++)
                        {
                            var baseHeader = ReadPortableBaseHeader(
                                reader,
                                vaultConfig,
                                ref consumedInner,
                                innerLength);
                            try
                            {
                                var plaintextHeader = SerializeBaseHeader(baseHeader);
                                try
                                {
                                    var record = stagingVault.EncryptBaseHeaderRecord(
                                        baseIndex,
                                        plaintextHeader);
                                    try
                                    {
                                        stagingVault.WriteAt(
                                            record,
                                            vaultConfig.BaseOffset(baseIndex));
                                    }
                                    finally
                                    {
                                        CryptographicOperations.ZeroMemory(record);
                                    }
                                }
                                finally
                                {
                                    CryptographicOperations.ZeroMemory(plaintextHeader);
                                }

                                for (var logicalSlot = 0;
                                     logicalSlot < vaultConfig.SlotsPerBase;
                                     logicalSlot++)
                                {
                                    EnsurePortableRemaining(consumedInner, slotRecordSize, innerLength);
                                    reader.ReadExactly(slotBuffer);
                                    consumedInner += slotRecordSize;
                                    stagingVault.WriteAt(
                                        slotBuffer,
                                        vaultConfig.SlotOffset(
                                            baseIndex,
                                            baseHeader.SlotMapping[logicalSlot]));
                                }
                            }
                            finally
                            {
                                ZeroPortableBaseHeader(baseHeader);
                            }
                        }

                        if (consumedInner != innerLength)
                        {
                            throw new InvalidDataException("Portable vault payload length mismatch.");
                        }

                        long paddingRemaining = outer.PaddedPlaintextLength - innerLength;
                        while (paddingRemaining > 0)
                        {
                            var take = (int)Math.Min(slotBuffer.Length, paddingRemaining);
                            reader.ReadExactly(slotBuffer.AsSpan(0, take));
                            paddingRemaining -= take;
                        }

                        reader.VerifyCompleted();
                        stagingVault._stream.Flush(true);
                        stagingVault.Dispose();
                        stagingVault = null;
                    }
                }
                finally
                {
                    ZeroMemoryIfPresent(outer.Salt);
                    ZeroMemoryIfPresent(outer.Nonce);
                }
            }

            File.Move(tempPath, fullOutputPath, overwrite: true);
            movedToOutput = true;

            var created = OpenWithHeaderKey(
                fullOutputPath,
                headerKey.AsReadOnlySpan(),
                envelopeProfile,
                fileTimestampObfuscation);
            created._recoveryKey = recoveryKey;
            recoveryTransferred = true;
            recoveryKey = null;
            created.ApplyMtimeObfuscationIfEnabled();
            var recoveryCode = created.TakeRecoveryCode();
            return new SntexImportResult(created, recoveryCode);
        }
        catch
        {
            stagingVault?.Dispose();
            stagingVault = null;
            targetStream?.Dispose();
            targetStream = null;
            if (movedToOutput)
            {
                TryDeleteFile(fullOutputPath);
            }

            throw;
        }
        finally
        {
            stagingVault?.Dispose();
            targetStream?.Dispose();
            headerKey?.Dispose();
            if (!recoveryTransferred)
            {
                recoveryKey?.Dispose();
            }

            ZeroMemoryIfPresent(outerHeader);
            ZeroMemoryIfPresent(outerKey);
            ZeroMemoryIfPresent(innerHeader);
            ZeroMemoryIfPresent(slotBuffer);
            if (!movedToOutput)
            {
                TryDeleteFile(tempPath);
            }
        }
    }

    private static byte[] ReadPortableInnerHeader(SntexDecryptReader reader, out int headerSize)
    {
        var prefix = new byte[8];
        reader.ReadExactly(prefix);
        var magic = prefix.AsSpan(SntexFormat.InnerMagicOffset, SntexFormat.InnerMagic.Length);
        if (magic.SequenceEqual(SntexFormat.InnerMagic))
        {
            headerSize = SntexFormat.InnerHeaderSize;
        }
        else if (magic.SequenceEqual(SntexFormat.InnerMagicV2))
        {
            headerSize = SntexFormat.InnerHeaderSizeV2;
        }
        else
        {
            CryptographicOperations.ZeroMemory(prefix);
            throw new InvalidDataException("Unsupported or invalid portable vault payload header.");
        }

        var header = new byte[headerSize];
        prefix.CopyTo(header, 0);
        CryptographicOperations.ZeroMemory(prefix);
        reader.ReadExactly(header.AsSpan(8));
        return header;
    }

    private static VaultConfig ParsePortableInnerHeader(byte[] innerHeader, out long innerLength)
    {
        if (innerHeader.Length < SntexFormat.InnerHeaderSize)
        {
            throw new InvalidDataException("Unsupported or invalid portable vault payload header.");
        }

        var magic = innerHeader.AsSpan(SntexFormat.InnerMagicOffset, SntexFormat.InnerMagic.Length);
        var version = BinaryPrimitives.ReadUInt16LittleEndian(
            innerHeader.AsSpan(SntexFormat.InnerVersionOffset));
        byte kemMode;
        var flags = VaultFlags.AutoMtimeObfuscation;
        var argon2 = Argon2Parameters.Standard;
        if (magic.SequenceEqual(SntexFormat.InnerMagic))
        {
            if (innerHeader.Length != SntexFormat.InnerHeaderSize ||
                version != SntexFormat.InnerFormatVersion)
            {
                throw new InvalidDataException("Unsupported or invalid portable v1 header.");
            }

            // Legacy inner v1 reserved bytes 10..11; ML-KEM-768 and default
            // Argon2id are implied.
            if (innerHeader[SntexFormat.InnerKemModeOffset] != 0 ||
                innerHeader[SntexFormat.InnerReservedOffset] != 0)
            {
                throw new InvalidDataException("Portable v1 header reserved fields must be zero.");
            }

            kemMode = SntexFormat.InnerKemModeMlKem768;
        }
        else if (magic.SequenceEqual(SntexFormat.InnerMagicV2))
        {
            if (innerHeader.Length != SntexFormat.InnerHeaderSizeV2 ||
                version != SntexFormat.InnerFormatVersionV2)
            {
                throw new InvalidDataException("Unsupported or invalid portable v2 header.");
            }

            kemMode = innerHeader[SntexFormat.InnerKemModeOffset];
            if (kemMode is not (SntexFormat.InnerKemModeMlKem768 or SntexFormat.InnerKemModeMlKem1024) ||
                innerHeader[SntexFormat.InnerReservedOffset] != 0 ||
                innerHeader.AsSpan(SntexFormat.InnerV2ReservedOffset, SntexFormat.InnerV2ReservedSize)
                    .IndexOfAnyExcept((byte)0) >= 0)
            {
                throw new InvalidDataException("Portable v2 header has an unsupported KEM mode or reserved field.");
            }

            argon2 = new Argon2Parameters(
                BinaryPrimitives.ReadInt32LittleEndian(
                    innerHeader.AsSpan(SntexFormat.InnerArgonMemoryOffset)),
                BinaryPrimitives.ReadInt32LittleEndian(
                    innerHeader.AsSpan(SntexFormat.InnerArgonIterationsOffset)),
                BinaryPrimitives.ReadInt32LittleEndian(
                    innerHeader.AsSpan(SntexFormat.InnerArgonParallelismOffset)));
            if (!argon2.IsStandard)
            {
                flags |= VaultFlags.Argon2Custom;
            }
        }
        else
        {
            throw new InvalidDataException("Unsupported or invalid portable vault payload header.");
        }

        var baseCountRaw = BinaryPrimitives.ReadUInt32LittleEndian(
            innerHeader.AsSpan(SntexFormat.InnerBaseCountOffset));
        var slotsPerBaseRaw = BinaryPrimitives.ReadUInt32LittleEndian(
            innerHeader.AsSpan(SntexFormat.InnerSlotsPerBaseOffset));
        var slotBodySizeRaw = BinaryPrimitives.ReadUInt32LittleEndian(
            innerHeader.AsSpan(SntexFormat.InnerSlotBodySizeOffset));
        var innerLengthRaw = BinaryPrimitives.ReadUInt64LittleEndian(
            innerHeader.AsSpan(SntexFormat.InnerLengthOffset));
        if (baseCountRaw == 0 || baseCountRaw > int.MaxValue ||
            slotsPerBaseRaw == 0 || slotsPerBaseRaw > int.MaxValue ||
            slotBodySizeRaw == 0 || slotBodySizeRaw > int.MaxValue ||
            innerLengthRaw == 0 || innerLengthRaw > long.MaxValue)
        {
            throw new InvalidDataException("Portable vault geometry or length is invalid.");
        }

        if (kemMode == SntexFormat.InnerKemModeMlKem1024)
        {
            flags |= VaultFlags.MlKem1024;
        }

        var config = new VaultConfig(
            (int)baseCountRaw,
            (int)slotsPerBaseRaw,
            (int)slotBodySizeRaw,
            flags)
        {
            Argon2 = argon2,
        };
        try
        {
            config.Validate();
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new InvalidDataException("Portable vault geometry or Argon2 parameters are invalid.", ex);
        }

        innerLength = (long)innerLengthRaw;
        return config;
    }

    private static void ValidatePortableInnerLength(
        VaultConfig config,
        int slotRecordSize,
        long innerLength,
        int innerHeaderSize)
    {
        if (innerLength < innerHeaderSize ||
            innerLength > SntexFormat.MaxPaddedPlaintextLength)
        {
            throw new InvalidDataException("Portable vault payload length is invalid.");
        }

        long slotBytes;
        try
        {
            slotBytes = checked((long)config.BaseCount * config.SlotsPerBase * slotRecordSize);
        }
        catch (OverflowException ex)
        {
            throw new InvalidDataException("Portable vault payload size overflows.", ex);
        }

        long expectedLength;
        try
        {
            var baseHeaderBytes = checked(
                PortableBaseHeaderFixedSize +
                config.PublicKeySize +
                config.PrivateKeySize);
            expectedLength = checked(
                innerHeaderSize +
                slotBytes +
                (long)config.BaseCount * baseHeaderBytes);
        }
        catch (OverflowException ex)
        {
            throw new InvalidDataException("Portable vault payload size overflows.", ex);
        }

        if (innerLength != expectedLength)
        {
            throw new InvalidDataException("Portable vault payload length does not match its geometry.");
        }
    }

    private static BaseHeader ReadPortableBaseHeader(
        SntexDecryptReader reader,
        VaultConfig config,
        ref long consumed,
        long innerLength)
    {
        var publicKeyLength = ReadPortableUInt32(reader, ref consumed, innerLength);
        if (publicKeyLength != config.PublicKeySize)
        {
            throw new InvalidDataException("Portable Base public key length does not match the vault KEM mode.");
        }

        var publicKey = ReadPortableBytes(reader, (int)publicKeyLength, ref consumed, innerLength);
        byte[]? salt = null;
        byte[]? privateNonce = null;
        byte[]? privateCiphertext = null;
        byte[]? privateTag = null;
        try
        {
            salt = ReadPortableBytes(reader, VaultLayout.RecoverySaltSize, ref consumed, innerLength);
            var argonMemory = ReadPortableUInt32(reader, ref consumed, innerLength);
            var argonIterations = ReadPortableUInt32(reader, ref consumed, innerLength);
            var argonParallelism = ReadPortableUInt32(reader, ref consumed, innerLength);
            if (argonMemory is < VaultLayout.MinArgonMemoryKib or > VaultLayout.MaxArgonMemoryKib ||
                argonIterations is < VaultLayout.MinArgonIterations or > VaultLayout.MaxArgonIterations ||
                argonParallelism is < VaultLayout.MinArgonParallelism or > VaultLayout.MaxArgonParallelism)
            {
                throw new InvalidDataException("Portable Base Argon2 parameters are unsupported.");
            }

            privateNonce = ReadPortableBytes(reader, VaultLayout.AesNonceSize, ref consumed, innerLength);
            var privateCiphertextLength = ReadPortableUInt32(reader, ref consumed, innerLength);
            if (privateCiphertextLength != config.PrivateKeySize)
            {
                throw new InvalidDataException("Portable Base private key length does not match the vault KEM mode.");
            }

            privateCiphertext = ReadPortableBytes(
                reader,
                (int)privateCiphertextLength,
                ref consumed,
                innerLength);
            privateTag = ReadPortableBytes(reader, VaultLayout.AesTagSize, ref consumed, innerLength);
            var flags = ReadPortableUInt32(reader, ref consumed, innerLength);
            var header = new BaseHeader
            {
                PublicKey = publicKey,
                Salt = salt,
                ArgonMemoryKib = (int)argonMemory,
                ArgonIterations = (int)argonIterations,
                ArgonParallelism = (int)argonParallelism,
                PrivateNonce = privateNonce,
                PrivateCiphertext = privateCiphertext,
                PrivateTag = privateTag,
                Flags = unchecked((int)flags),
                SlotCount = config.SlotsPerBase,
                SlotSize = config.SlotBodySize,
                SlotMapping = GenerateSlotMapping(config.SlotsPerBase),
            };
            publicKey = Array.Empty<byte>();
            salt = null;
            privateNonce = null;
            privateCiphertext = null;
            privateTag = null;
            return header;
        }
        finally
        {
            ZeroMemoryIfPresent(publicKey);
            ZeroMemoryIfPresent(salt);
            ZeroMemoryIfPresent(privateNonce);
            ZeroMemoryIfPresent(privateCiphertext);
            ZeroMemoryIfPresent(privateTag);
        }
    }

    private static uint ReadPortableUInt32(
        SntexDecryptReader reader,
        ref long consumed,
        long innerLength)
    {
        EnsurePortableRemaining(consumed, sizeof(uint), innerLength);
        Span<byte> buffer = stackalloc byte[sizeof(uint)];
        reader.ReadExactly(buffer);
        consumed += sizeof(uint);
        return BinaryPrimitives.ReadUInt32LittleEndian(buffer);
    }

    private static byte[] ReadPortableBytes(
        SntexDecryptReader reader,
        int length,
        ref long consumed,
        long innerLength)
    {
        EnsurePortableRemaining(consumed, length, innerLength);
        var buffer = new byte[length];
        try
        {
            reader.ReadExactly(buffer);
            consumed += length;
            return buffer;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(buffer);
            throw;
        }
    }

    private static void EnsurePortableRemaining(long consumed, long needed, long innerLength)
    {
        if (needed < 0 || consumed < 0 || consumed > innerLength - needed)
        {
            throw new InvalidDataException("Portable vault payload is truncated or malformed.");
        }
    }

    private bool UsePortableInnerV2 => Config.UsesMlKem1024 || Config.UsesCustomArgon2;

    private long ComputePortableInnerLength(IReadOnlyList<BaseHeader> baseHeaders)
    {
        var innerHeaderSize = UsePortableInnerV2
            ? SntexFormat.InnerHeaderSizeV2
            : SntexFormat.InnerHeaderSize;
        long length = innerHeaderSize;
        var slotsPerBaseBytes = checked((long)Config.SlotsPerBase * Config.SlotRecordSize);
        for (var i = 0; i < baseHeaders.Count; i++)
        {
            var header = baseHeaders[i];
            if (header.PublicKey.Length != Config.PublicKeySize ||
                header.PrivateCiphertext.Length != Config.PrivateKeySize)
            {
                throw new InvalidDataException("Vault Base header does not match the vault KEM mode and cannot be exported.");
            }

            length = checked(
                length +
                PortableBaseHeaderFixedSize +
                header.PublicKey.Length +
                header.PrivateCiphertext.Length +
                slotsPerBaseBytes);
        }

        if (length > SntexFormat.MaxPaddedPlaintextLength)
        {
            throw new InvalidDataException("Portable vault payload is too large.");
        }

        return length;
    }

    private byte[] BuildPortableInnerHeader(long innerLength)
    {
        var useV2 = UsePortableInnerV2;
        var header = new byte[useV2 ? SntexFormat.InnerHeaderSizeV2 : SntexFormat.InnerHeaderSize];
        var useMlKem1024 = Config.UsesMlKem1024;
        var magic = useV2 ? SntexFormat.InnerMagicV2 : SntexFormat.InnerMagic;
        magic.CopyTo(header.AsSpan(SntexFormat.InnerMagicOffset));
        BinaryPrimitives.WriteUInt16LittleEndian(
            header.AsSpan(SntexFormat.InnerVersionOffset),
            useV2 ? SntexFormat.InnerFormatVersionV2 : SntexFormat.InnerFormatVersion);
        header[SntexFormat.InnerKemModeOffset] = useMlKem1024
            ? SntexFormat.InnerKemModeMlKem1024
            : SntexFormat.InnerKemModeMlKem768;
        header[SntexFormat.InnerReservedOffset] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(
            header.AsSpan(SntexFormat.InnerBaseCountOffset),
            (uint)Config.BaseCount);
        BinaryPrimitives.WriteUInt32LittleEndian(
            header.AsSpan(SntexFormat.InnerSlotsPerBaseOffset),
            (uint)Config.SlotsPerBase);
        BinaryPrimitives.WriteUInt32LittleEndian(
            header.AsSpan(SntexFormat.InnerSlotBodySizeOffset),
            (uint)Config.SlotBodySize);
        BinaryPrimitives.WriteUInt64LittleEndian(
            header.AsSpan(SntexFormat.InnerLengthOffset),
            (ulong)innerLength);
        if (useV2)
        {
            BinaryPrimitives.WriteInt32LittleEndian(
                header.AsSpan(SntexFormat.InnerArgonMemoryOffset),
                Config.Argon2.MemoryKib);
            BinaryPrimitives.WriteInt32LittleEndian(
                header.AsSpan(SntexFormat.InnerArgonIterationsOffset),
                Config.Argon2.Iterations);
            BinaryPrimitives.WriteInt32LittleEndian(
                header.AsSpan(SntexFormat.InnerArgonParallelismOffset),
                Config.Argon2.Parallelism);
        }

        return header;
    }

    private static void WritePortableBaseHeader(SntexEncryptWriter writer, BaseHeader header)
    {
        WritePortableUInt32(writer, (uint)header.PublicKey.Length);
        writer.Write(header.PublicKey);
        writer.Write(header.Salt);
        WritePortableUInt32(writer, (uint)header.ArgonMemoryKib);
        WritePortableUInt32(writer, (uint)header.ArgonIterations);
        WritePortableUInt32(writer, (uint)header.ArgonParallelism);
        writer.Write(header.PrivateNonce);
        WritePortableUInt32(writer, (uint)header.PrivateCiphertext.Length);
        writer.Write(header.PrivateCiphertext);
        writer.Write(header.PrivateTag);
        WritePortableUInt32(writer, unchecked((uint)header.Flags));
    }

    private static void WritePortableUInt32(SntexEncryptWriter writer, uint value)
    {
        Span<byte> buffer = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, value);
        writer.Write(buffer);
    }

    private static void WritePortablePadding(SntexEncryptWriter writer, long paddingLength)
    {
        if (paddingLength <= 0)
        {
            return;
        }

        var buffer = new byte[PortablePaddingChunkSize];
        try
        {
            while (paddingLength > 0)
            {
                var count = (int)Math.Min(buffer.Length, paddingLength);
                RandomNumberGenerator.Fill(buffer.AsSpan(0, count));
                writer.Write(buffer.AsSpan(0, count));
                paddingLength -= count;
            }
        }
        finally
        {
            ZeroMemoryIfPresent(buffer);
        }
    }

    private static void ZeroPortableBaseHeader(BaseHeader header)
    {
        ZeroMemoryIfPresent(header.PublicKey);
        ZeroMemoryIfPresent(header.Salt);
        ZeroMemoryIfPresent(header.PrivateNonce);
        ZeroMemoryIfPresent(header.PrivateCiphertext);
        ZeroMemoryIfPresent(header.PrivateTag);
        ZeroMemoryIfPresent(header.SlotMapping);
    }

    private static void ZeroMemoryIfPresent(byte[]? buffer)
    {
        if (buffer is not null)
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    private static void TryDeleteFile(string path)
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
            // Best-effort cleanup of an aborted exchange operation.
        }
    }
}
