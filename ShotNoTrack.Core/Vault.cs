// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Text;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Parameters;

namespace ShotNoTrack.Core;

/// <summary>
/// A single pre-allocated, random-filled container.
///
/// Version 4 removes the plaintext manifest and encrypts the header envelope,
/// journal metadata and base headers. Without the header key (unwrapped via
/// Android Keystore authentication or the external recovery key) the file looks
/// like random bytes.
/// </summary>
public sealed class Vault : IDisposable
{
    private static readonly byte[] SlotMagic = "SNTSLOT1"u8.ToArray();
    private static readonly byte[] RecoveryKdfInfo = "ShotNoTrack/recovery-key/v4"u8.ToArray();
    private static readonly byte[] HeaderAad = "ShotNoTrack/header/v4"u8.ToArray();
    private static readonly byte[] RecoveryAad = "ShotNoTrack/recovery-wrap/v4"u8.ToArray();
    private static readonly byte[] JournalKeyInfo = "ShotNoTrack/journal/v4"u8.ToArray();
    private static readonly byte[] JournalAad = "ShotNoTrack/journal-meta/v4"u8.ToArray();
    private static readonly byte[] BaseHeaderKeyInfo = "ShotNoTrack/base-header/v4"u8.ToArray();
    private static readonly byte[] BaseHeaderAad = "ShotNoTrack/base-header-record/v4"u8.ToArray();

    private readonly FileStream _stream;
    private readonly byte[] _headerKey;
    private readonly byte[] _journalKey;
    private bool _disposed;

    public string Path { get; }

    public VaultConfig Config { get; private set; }

    public string RecoveryCode { get; private set; } = string.Empty;

    private Vault(string path, FileStream stream, VaultConfig config, ReadOnlySpan<byte> headerKey)
    {
        Path = path;
        _stream = stream;
        Config = config;
        _headerKey = headerKey.ToArray();
        _journalKey = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            _headerKey,
            VaultLayout.AesKeySize,
            salt: null,
            info: JournalKeyInfo);
    }

    public static Vault Create(
        string path,
        string? activatedPassword = null,
        int activatedBaseIndex = 0,
        VaultConfig? config = null)
    {
        var vaultConfig = config ?? VaultConfig.Default;
        vaultConfig.Validate();
        if (activatedPassword is not null &&
            (activatedBaseIndex < 0 || activatedBaseIndex >= vaultConfig.BaseCount))
        {
            throw new ArgumentOutOfRangeException(nameof(activatedBaseIndex));
        }

        var fullPath = System.IO.Path.GetFullPath(path);
        var directory = System.IO.Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var headerKey = RandomNumberGenerator.GetBytes(VaultLayout.HeaderKeySize);
        var recoveryKey = RandomNumberGenerator.GetBytes(VaultLayout.RecoveryKeySize);
        var recoveryCode = VaultRecoveryKey.Format(recoveryKey);
        var tempPath = fullPath + ".tmp-" + RandomNumberGenerator.GetHexString(16);
        FileStream? stream = null;
        try
        {
            stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16);
            var totalSize = vaultConfig.TotalSize;
            stream.SetLength(totalSize);
            FillRandom(stream, totalSize);

            WriteNewEnvelope(stream, headerKey, recoveryKey, vaultConfig.ToManifest());
            stream.Flush(true);

            var tempVault = new Vault(tempPath, stream, vaultConfig, headerKey);
            try
            {
                for (var i = 0; i < vaultConfig.BaseCount; i++)
                {
                    var activate = activatedPassword is not null && i == activatedBaseIndex;
                    tempVault.InitializeBase(i, activate ? activatedPassword : null);
                }

                stream.Flush(true);
            }
            finally
            {
                tempVault.Dispose();
                stream = null;
            }

            File.Move(tempPath, fullPath, overwrite: true);
            var created = OpenWithHeaderKey(fullPath, headerKey);
            created.RecoveryCode = recoveryCode;
            created.ApplyMtimeObfuscationIfEnabled();
            return created;
        }
        catch
        {
            stream?.Dispose();
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // Best-effort cleanup of the abandoned temporary container.
            }

            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(headerKey);
            CryptographicOperations.ZeroMemory(recoveryKey);
        }
    }

    public static Vault OpenWithHeaderKey(string path, ReadOnlySpan<byte> headerKey)
    {
        if (headerKey.Length != VaultLayout.HeaderKeySize)
        {
            throw new ArgumentException("Header key must be 32 bytes.", nameof(headerKey));
        }

        var fullPath = System.IO.Path.GetFullPath(path);
        var stream = new FileStream(fullPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        try
        {
            var envelope = new byte[VaultLayout.HeaderEnvelopeSize];
            stream.Position = 0;
            stream.ReadExactly(envelope);
            var manifest = DecryptManifest(envelope, headerKey);
            try
            {
                var config = VaultConfig.Parse(manifest);
                if (stream.Length < config.TotalSize)
                {
                    throw new InvalidDataException(
                        $"Vault is too small: expected at least {config.TotalSize} bytes, found {stream.Length}.");
                }

                var vault = new Vault(fullPath, stream, config, headerKey);
                if (vault.RecoverJournal())
                {
                    vault.ApplyMtimeObfuscation();
                }

                return vault;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(manifest);
            }
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    public static Vault Open(string path, string recoveryCode)
    {
        if (!VaultRecoveryKey.TryParse(recoveryCode, out var recoveryKey))
        {
            throw new ArgumentException("Invalid recovery key format.", nameof(recoveryCode));
        }

        try
        {
            var fullPath = System.IO.Path.GetFullPath(path);
            byte[] headerKey;
            using (var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length < VaultLayout.HeaderEnvelopeSize)
                {
                    throw new InvalidDataException("Vault header is missing or truncated.");
                }

                var envelope = new byte[VaultLayout.HeaderEnvelopeSize];
                stream.Position = 0;
                stream.ReadExactly(envelope);
                headerKey = UnwrapRecoveryKey(envelope, recoveryKey);
            }

            try
            {
                return OpenWithHeaderKey(fullPath, headerKey);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(headerKey);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(recoveryKey);
        }
    }

    public static byte[]? ReadKeystoreWrap(string path)
    {
        try
        {
            using var stream = new FileStream(
                System.IO.Path.GetFullPath(path),
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read);
            if (stream.Length < VaultLayout.HeaderEnvelopeSize)
            {
                return null;
            }

            var blob = new byte[VaultLayout.EnvelopeKeystoreWrapSize];
            stream.Position = VaultLayout.EnvelopeKeystoreWrapOffset;
            stream.ReadExactly(blob);
            return blob;
        }
        catch
        {
            return null;
        }
    }

    public byte[] GetHeaderKeyCopy() => _headerKey.ToArray();

    public void SetKeystoreWrap(ReadOnlySpan<byte> wrappedHeaderKey)
    {
        ThrowIfDisposed();
        if (wrappedHeaderKey.Length != VaultLayout.EnvelopeKeystoreWrapSize)
        {
            throw new ArgumentException("Invalid Keystore wrap length.", nameof(wrappedHeaderKey));
        }

        WriteAt(wrappedHeaderKey, VaultLayout.EnvelopeKeystoreWrapOffset);
        _stream.Flush(true);
    }

    public void ClearKeystoreWrap()
    {
        ThrowIfDisposed();
        var random = new byte[VaultLayout.EnvelopeKeystoreWrapSize];
        RandomNumberGenerator.Fill(random);
        WriteAt(random, VaultLayout.EnvelopeKeystoreWrapOffset);
        _stream.Flush(true);
    }

    /// <summary>
    /// Activation is a re-key operation. The old private key is discarded and
    /// every slot in the base is overwritten with random bytes. Any content
    /// written to this base before activation becomes unrecoverable.
    /// </summary>
    public void ActivateBase(int baseIndex, string password)
    {
        ThrowIfDisposed();
        ValidateBaseIndex(baseIndex);
        ArgumentException.ThrowIfNullOrEmpty(password);

        var plaintextHeader = CreateBaseHeader(password);
        try
        {
            var encryptedRecord = EncryptBaseHeaderRecord(baseIndex, plaintextHeader);
            try
            {
                CommitJournalTransaction(
                    JournalTransactionType.BaseActivation,
                    baseIndex,
                    slotIndex: -1,
                    encryptedRecord);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(encryptedRecord);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintextHeader);
        }
    }

    /// <summary>
    /// Writes a payload to a slot using only the base public key. No password is
    /// required. If the base was never activated, the payload is permanently
    /// unrecoverable, and the app cannot tell.
    /// </summary>
    public void SaveSlot(int baseIndex, int slotIndex, byte[] plaintext, SlotMediaType type)
    {
        ThrowIfDisposed();
        ValidateBaseIndex(baseIndex);
        ValidateSlotIndex(slotIndex);
        ArgumentNullException.ThrowIfNull(plaintext);
        if (plaintext.Length > Config.SlotBodySize)
        {
            throw new ArgumentException(
                $"Payload is {plaintext.Length} bytes; maximum is {Config.SlotBodySize}.",
                nameof(plaintext));
        }

        var baseHeader = ReadBaseHeader(baseIndex);
        var (encapsulation, slotKey) = MlKem.Encapsulate(baseHeader.PublicKey);
        if (encapsulation.Length != VaultLayout.EncapsulationSize)
        {
            throw new CryptographicException($"Unexpected ML-KEM ciphertext size: {encapsulation.Length}.");
        }

        var meta = new byte[VaultLayout.SlotMetaSize];
        var body = new byte[Config.SlotBodySize];
        var slotRecord = new byte[Config.SlotRecordSize];
        try
        {
            RandomNumberGenerator.Fill(meta);
            SlotMagic.CopyTo(meta.AsSpan(0, 8));
            BinaryPrimitives.WriteUInt32LittleEndian(meta.AsSpan(8), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(meta.AsSpan(12), (uint)plaintext.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(meta.AsSpan(16), (uint)type);

            var metaNonce = RandomNumberGenerator.GetBytes(VaultLayout.AesNonceSize);
            var metaCiphertext = new byte[meta.Length];
            var metaTag = new byte[VaultLayout.AesTagSize];
            VaultCrypto.Encrypt(slotKey, metaNonce, meta, metaCiphertext, metaTag);

            RandomNumberGenerator.Fill(body);
            plaintext.AsSpan().CopyTo(body);

            var bodyNonce = RandomNumberGenerator.GetBytes(VaultLayout.AesNonceSize);
            var bodyCiphertext = new byte[Config.SlotBodySize];
            var bodyTag = new byte[VaultLayout.AesTagSize];
            VaultCrypto.Encrypt(slotKey, bodyNonce, body, bodyCiphertext, bodyTag);

            var slotHeader = slotRecord.AsSpan(0, VaultLayout.SlotHeaderSize);
            RandomNumberGenerator.Fill(slotHeader);
            encapsulation.CopyTo(slotHeader[VaultLayout.S_Encapsulation..]);
            metaNonce.CopyTo(slotHeader[VaultLayout.S_MetaNonce..]);
            metaCiphertext.CopyTo(slotHeader[VaultLayout.S_MetaCiphertext..]);
            metaTag.CopyTo(slotHeader[(VaultLayout.S_MetaCiphertext + metaCiphertext.Length)..]);
            bodyNonce.CopyTo(slotHeader[VaultLayout.S_BodyNonce..]);
            bodyTag.CopyTo(slotHeader[VaultLayout.S_BodyTag..]);
            bodyCiphertext.CopyTo(slotRecord.AsSpan(VaultLayout.SlotHeaderSize));

            CommitJournalTransaction(
                JournalTransactionType.SlotWrite,
                baseIndex,
                slotIndex,
                slotRecord);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(slotKey);
            CryptographicOperations.ZeroMemory(meta);
            CryptographicOperations.ZeroMemory(body);
            CryptographicOperations.ZeroMemory(slotRecord);
        }
    }

    public VaultSession UnlockBase(int baseIndex, string password)
    {
        ThrowIfDisposed();
        ValidateBaseIndex(baseIndex);
        ArgumentNullException.ThrowIfNull(password);

        var header = ReadBaseHeader(baseIndex);
        var key = VaultCrypto.DeriveKey(
            password,
            header.Salt,
            header.ArgonMemoryKib,
            header.ArgonIterations,
            header.ArgonParallelism);

        byte[]? privateKey = null;
        try
        {
            try
            {
                privateKey = VaultCrypto.Decrypt(
                    key,
                    header.PrivateNonce,
                    header.PrivateCiphertext,
                    header.PrivateTag);
            }
            catch (CryptographicException)
            {
                throw new InvalidPasswordException("The password does not unlock this base.");
            }

            MLKemPrivateKeyParameters privateKeyParameters;
            try
            {
                privateKeyParameters = MlKem.ImportPrivateKey(privateKey);
            }
            catch (Exception ex) when (ex is CryptographicException or ArgumentException or InvalidOperationException)
            {
                throw new InvalidPasswordException("The base key material is invalid.");
            }

            return new VaultSession(
                this,
                baseIndex,
                privateKeyParameters,
                header.SlotCount,
                header.SlotSize);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            if (privateKey is not null)
            {
                CryptographicOperations.ZeroMemory(privateKey);
            }
        }
    }

    internal void ReadSlotHeader(int baseIndex, int slotIndex, Span<byte> buffer)
        => ReadExactly(buffer, Config.SlotOffset(baseIndex, slotIndex));

    internal void ReadSlotBody(int baseIndex, int slotIndex, Span<byte> buffer)
        => ReadExactly(buffer, Config.SlotOffset(baseIndex, slotIndex) + VaultLayout.SlotHeaderSize);

    private static void WriteNewEnvelope(
        FileStream stream,
        ReadOnlySpan<byte> headerKey,
        ReadOnlySpan<byte> recoveryKey,
        ReadOnlySpan<byte> manifest)
    {
        var envelope = new byte[VaultLayout.HeaderEnvelopeSize];
        RandomNumberGenerator.Fill(envelope);

        var salt = RandomNumberGenerator.GetBytes(VaultLayout.RecoverySaltSize);
        salt.CopyTo(envelope.AsSpan(VaultLayout.EnvelopeRecoverySaltOffset));
        var recoveryKek = DeriveRecoveryKek(recoveryKey, salt);
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(VaultLayout.AesNonceSize);
            nonce.CopyTo(envelope.AsSpan(VaultLayout.EnvelopeRecoveryNonceOffset));
            var ciphertext = new byte[VaultLayout.HeaderKeySize];
            var tag = new byte[VaultLayout.AesTagSize];
            VaultCrypto.Encrypt(recoveryKek, nonce, headerKey, ciphertext, tag, RecoveryAad);
            ciphertext.CopyTo(envelope.AsSpan(VaultLayout.EnvelopeRecoveryCiphertextOffset));
            tag.CopyTo(envelope.AsSpan(VaultLayout.EnvelopeRecoveryTagOffset));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(recoveryKek);
        }

        var headerNonce = RandomNumberGenerator.GetBytes(VaultLayout.AesNonceSize);
        headerNonce.CopyTo(envelope.AsSpan(VaultLayout.EnvelopeHeaderNonceOffset));
        var headerCiphertext = new byte[VaultLayout.ManifestSize];
        var headerTag = new byte[VaultLayout.AesTagSize];
        VaultCrypto.Encrypt(
            headerKey.ToArray(),
            headerNonce,
            manifest,
            headerCiphertext,
            headerTag,
            HeaderAad);
        headerCiphertext.CopyTo(envelope.AsSpan(VaultLayout.EnvelopeHeaderCiphertextOffset));
        headerTag.CopyTo(envelope.AsSpan(VaultLayout.EnvelopeHeaderTagOffset));

        stream.Position = 0;
        stream.Write(envelope);
    }

    private static byte[] UnwrapRecoveryKey(ReadOnlySpan<byte> envelope, ReadOnlySpan<byte> recoveryKey)
    {
        var salt = envelope
            .Slice(VaultLayout.EnvelopeRecoverySaltOffset, VaultLayout.RecoverySaltSize)
            .ToArray();
        var nonce = envelope.Slice(
            VaultLayout.EnvelopeRecoveryNonceOffset,
            VaultLayout.AesNonceSize);
        var ciphertext = envelope.Slice(
            VaultLayout.EnvelopeRecoveryCiphertextOffset,
            VaultLayout.HeaderKeySize);
        var tag = envelope.Slice(VaultLayout.EnvelopeRecoveryTagOffset, VaultLayout.AesTagSize);
        var kek = DeriveRecoveryKek(recoveryKey, salt);
        try
        {
            return VaultCrypto.Decrypt(kek, nonce, ciphertext, tag, RecoveryAad);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    private static byte[] DeriveRecoveryKek(ReadOnlySpan<byte> recoveryKey, ReadOnlySpan<byte> salt)
    {
        return HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            recoveryKey.ToArray(),
            VaultLayout.AesKeySize,
            salt.ToArray(),
            RecoveryKdfInfo);
    }

    private static byte[] DecryptManifest(ReadOnlySpan<byte> envelope, ReadOnlySpan<byte> headerKey)
    {
        var nonce = envelope.Slice(VaultLayout.EnvelopeHeaderNonceOffset, VaultLayout.AesNonceSize);
        var ciphertext = envelope.Slice(
            VaultLayout.EnvelopeHeaderCiphertextOffset,
            VaultLayout.ManifestSize);
        var tag = envelope.Slice(VaultLayout.EnvelopeHeaderTagOffset, VaultLayout.AesTagSize);
        var key = headerKey.ToArray();
        try
        {
            return VaultCrypto.Decrypt(key, nonce, ciphertext, tag, HeaderAad);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private void WriteManifestEnvelope(VaultConfig config)
    {
        var manifest = config.ToManifest();
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(VaultLayout.AesNonceSize);
            var ciphertext = new byte[VaultLayout.ManifestSize];
            var tag = new byte[VaultLayout.AesTagSize];
            VaultCrypto.Encrypt(_headerKey, nonce, manifest, ciphertext, tag, HeaderAad);
            var record = new byte[VaultLayout.AesNonceSize + VaultLayout.ManifestSize + VaultLayout.AesTagSize];
            nonce.CopyTo(record.AsSpan(0));
            ciphertext.CopyTo(record.AsSpan(VaultLayout.AesNonceSize));
            tag.CopyTo(record.AsSpan(VaultLayout.AesNonceSize + VaultLayout.ManifestSize));
            WriteAt(record, VaultLayout.EnvelopeHeaderNonceOffset);
            _stream.Flush(true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(manifest);
        }
    }

    private byte[] DeriveBaseHeaderKey(int baseIndex)
    {
        var info = new byte[BaseHeaderKeyInfo.Length + sizeof(int)];
        BaseHeaderKeyInfo.CopyTo(info, 0);
        BinaryPrimitives.WriteInt32LittleEndian(info.AsSpan(BaseHeaderKeyInfo.Length), baseIndex);
        return HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            _headerKey,
            VaultLayout.AesKeySize,
            salt: null,
            info: info);
    }

    private byte[] EncryptBaseHeaderRecord(int baseIndex, ReadOnlySpan<byte> plaintextHeader)
    {
        if (plaintextHeader.Length != VaultLayout.BaseHeaderSize)
        {
            throw new ArgumentException("Invalid base header length.", nameof(plaintextHeader));
        }

        var key = DeriveBaseHeaderKey(baseIndex);
        try
        {
            var record = new byte[VaultLayout.BaseHeaderRecordSize];
            var nonce = record.AsSpan(0, VaultLayout.AesNonceSize);
            RandomNumberGenerator.Fill(nonce);
            VaultCrypto.Encrypt(
                key,
                nonce,
                plaintextHeader,
                record.AsSpan(VaultLayout.AesNonceSize, VaultLayout.BaseHeaderSize),
                record.AsSpan(VaultLayout.AesNonceSize + VaultLayout.BaseHeaderSize, VaultLayout.AesTagSize),
                BaseHeaderAad);
            return record;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private void InitializeBase(int baseIndex, string? password)
    {
        var headerBytes = CreateBaseHeader(password);
        try
        {
            var record = EncryptBaseHeaderRecord(baseIndex, headerBytes);
            try
            {
                WriteAt(record, Config.BaseOffset(baseIndex));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(record);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(headerBytes);
        }
    }

    private byte[] CreateBaseHeader(string? password)
    {
        var (publicKey, privateKey) = MlKem.GenerateKeyPair();
        if (publicKey.Length > VaultLayout.MaxPublicKeySize)
        {
            throw new CryptographicException("Public key does not fit in the base header.");
        }

        if (privateKey.Length + VaultLayout.AesTagSize > VaultLayout.MaxPrivateKeySize)
        {
            throw new CryptographicException("Private key does not fit in the base header.");
        }

        var salt = RandomNumberGenerator.GetBytes(16);
        byte[] key;
        if (password is not null)
        {
            key = VaultCrypto.DeriveKey(
                password,
                salt,
                VaultLayout.DefaultArgonMemoryKib,
                VaultLayout.DefaultArgonIterations,
                VaultLayout.DefaultArgonParallelism);
        }
        else
        {
            // A discarded CSPRNG key. This is the "not activated" state: the
            // private key exists and is well-formed, but nobody holds the key.
            key = RandomNumberGenerator.GetBytes(VaultLayout.AesKeySize);
        }

        try
        {
            var nonce = RandomNumberGenerator.GetBytes(VaultLayout.AesNonceSize);
            var ciphertext = new byte[privateKey.Length];
            var tag = new byte[VaultLayout.AesTagSize];
            VaultCrypto.Encrypt(key, nonce, privateKey, ciphertext, tag);

            var header = new BaseHeader
            {
                PublicKey = publicKey,
                Salt = salt,
                ArgonMemoryKib = VaultLayout.DefaultArgonMemoryKib,
                ArgonIterations = VaultLayout.DefaultArgonIterations,
                ArgonParallelism = VaultLayout.DefaultArgonParallelism,
                PrivateNonce = nonce,
                PrivateCiphertext = ciphertext,
                PrivateTag = tag,
                Flags = 0,
                SlotCount = Config.SlotsPerBase,
                SlotSize = Config.SlotBodySize,
            };

            return SerializeBaseHeader(header);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(privateKey);
        }
    }

    private BaseHeader ReadBaseHeader(int baseIndex)
    {
        var record = new byte[VaultLayout.BaseHeaderRecordSize];
        ReadExactly(record, Config.BaseOffset(baseIndex));
        var key = DeriveBaseHeaderKey(baseIndex);
        byte[]? plaintext = null;
        try
        {
            plaintext = VaultCrypto.Decrypt(
                key,
                record.AsSpan(0, VaultLayout.AesNonceSize),
                record.AsSpan(VaultLayout.AesNonceSize, VaultLayout.BaseHeaderSize),
                record.AsSpan(VaultLayout.AesNonceSize + VaultLayout.BaseHeaderSize, VaultLayout.AesTagSize),
                BaseHeaderAad);
            return ParseBaseHeader(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(record);
            if (plaintext is not null)
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
    }

    private BaseHeader ParseBaseHeader(byte[] buffer)
    {
        var publicKeyLength = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(VaultLayout.B_PublicKeyLength));
        var privateKeyLength = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(VaultLayout.B_PrivateLength));
        if (publicKeyLength <= 0 || publicKeyLength > VaultLayout.MaxPublicKeySize)
        {
            throw new InvalidDataException("Invalid public key length in base header.");
        }

        if (privateKeyLength <= 0 ||
            privateKeyLength + VaultLayout.AesTagSize > VaultLayout.MaxPrivateKeySize)
        {
            throw new InvalidDataException("Invalid private key length in base header.");
        }

        var slotCount = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(VaultLayout.B_SlotCount));
        var slotSize = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(VaultLayout.B_SlotSize));
        if (slotCount != Config.SlotsPerBase || slotSize != Config.SlotBodySize)
        {
            throw new InvalidDataException("Unsupported base layout.");
        }

        var argonMemory = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(VaultLayout.B_ArgonMemory));
        var argonIterations = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(VaultLayout.B_ArgonIterations));
        var argonParallelism = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(VaultLayout.B_ArgonParallelism));
        if (argonMemory is < 8 * 1024 or > 256 * 1024 ||
            argonIterations is < 1 or > 10 ||
            argonParallelism is < 1 or > 16)
        {
            throw new InvalidDataException("Unsupported Argon2 parameters.");
        }

        return new BaseHeader
        {
            PublicKey = buffer.AsSpan(VaultLayout.B_PublicKey, publicKeyLength).ToArray(),
            Salt = buffer.AsSpan(VaultLayout.B_Salt, 16).ToArray(),
            ArgonMemoryKib = argonMemory,
            ArgonIterations = argonIterations,
            ArgonParallelism = argonParallelism,
            PrivateNonce = buffer.AsSpan(VaultLayout.B_PrivateNonce, VaultLayout.AesNonceSize).ToArray(),
            PrivateCiphertext = buffer
                .AsSpan(VaultLayout.B_PrivateCiphertext, privateKeyLength)
                .ToArray(),
            PrivateTag = buffer
                .AsSpan(VaultLayout.B_PrivateCiphertext + privateKeyLength, VaultLayout.AesTagSize)
                .ToArray(),
            Flags = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(VaultLayout.B_Flags)),
            SlotCount = slotCount,
            SlotSize = slotSize,
        };
    }

    private static byte[] SerializeBaseHeader(BaseHeader header)
    {
        var buffer = new byte[VaultLayout.BaseHeaderSize];
        RandomNumberGenerator.Fill(buffer);
        BinaryPrimitives.WriteInt32LittleEndian(
            buffer.AsSpan(VaultLayout.B_PublicKeyLength),
            header.PublicKey.Length);
        header.PublicKey.CopyTo(buffer.AsSpan(VaultLayout.B_PublicKey));
        header.Salt.CopyTo(buffer.AsSpan(VaultLayout.B_Salt));
        BinaryPrimitives.WriteInt32LittleEndian(
            buffer.AsSpan(VaultLayout.B_ArgonMemory),
            header.ArgonMemoryKib);
        BinaryPrimitives.WriteInt32LittleEndian(
            buffer.AsSpan(VaultLayout.B_ArgonIterations),
            header.ArgonIterations);
        BinaryPrimitives.WriteInt32LittleEndian(
            buffer.AsSpan(VaultLayout.B_ArgonParallelism),
            header.ArgonParallelism);
        header.PrivateNonce.CopyTo(buffer.AsSpan(VaultLayout.B_PrivateNonce));
        BinaryPrimitives.WriteInt32LittleEndian(
            buffer.AsSpan(VaultLayout.B_PrivateLength),
            header.PrivateCiphertext.Length);
        header.PrivateCiphertext.CopyTo(buffer.AsSpan(VaultLayout.B_PrivateCiphertext));
        header.PrivateTag.CopyTo(
            buffer.AsSpan(VaultLayout.B_PrivateCiphertext + header.PrivateCiphertext.Length));
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(VaultLayout.B_Flags), header.Flags);
        BinaryPrimitives.WriteInt32LittleEndian(
            buffer.AsSpan(VaultLayout.B_SlotCount),
            header.SlotCount);
        BinaryPrimitives.WriteInt32LittleEndian(
            buffer.AsSpan(VaultLayout.B_SlotSize),
            header.SlotSize);
        return buffer;
    }

    internal static Action<string>? FaultHook { get; set; }

    private void CommitJournalTransaction(
        JournalTransactionType type,
        int baseIndex,
        int slotIndex,
        ReadOnlySpan<byte> payload)
    {
        if (payload.Length <= 0 || payload.Length > Config.JournalPayloadSize)
        {
            throw new ArgumentOutOfRangeException(nameof(payload));
        }

        RecoverJournal();

        var metadata = new byte[VaultLayout.JournalMetadataSize];
        byte[]? encryptedHeader = null;
        try
        {
            // 1. Invalidate the journal header and persist the payload.
            var randomHeader = new byte[VaultLayout.JournalHeaderSize];
            RandomNumberGenerator.Fill(randomHeader);
            WriteAt(randomHeader, VaultLayout.JournalOffset);
            _stream.Flush(true);

            WriteAt(payload, VaultLayout.JournalOffset + VaultLayout.JournalHeaderSize);
            _stream.Flush(true);

            // 2. Build + encrypt metadata; the AEAD tag is the commit marker.
            RandomNumberGenerator.Fill(metadata);
            BinaryPrimitives.WriteUInt32LittleEndian(
                metadata.AsSpan(VaultLayout.JournalMetaVersionOffset),
                VaultLayout.JournalVersion);
            BinaryPrimitives.WriteUInt32LittleEndian(
                metadata.AsSpan(VaultLayout.JournalMetaTypeOffset),
                (uint)type);
            BinaryPrimitives.WriteInt32LittleEndian(
                metadata.AsSpan(VaultLayout.JournalMetaBaseIndexOffset),
                baseIndex);
            BinaryPrimitives.WriteInt32LittleEndian(
                metadata.AsSpan(VaultLayout.JournalMetaSlotIndexOffset),
                slotIndex);
            BinaryPrimitives.WriteInt32LittleEndian(
                metadata.AsSpan(VaultLayout.JournalMetaPayloadLengthOffset),
                payload.Length);
            SHA256.HashData(payload).CopyTo(
                metadata.AsSpan(VaultLayout.JournalMetaPayloadHashOffset, VaultLayout.JournalHashSize));

            encryptedHeader = EncryptJournalHeader(metadata);
            FaultHook?.Invoke("BeforeJournalCommit");
            WriteAt(encryptedHeader, VaultLayout.JournalOffset);
            _stream.Flush(true);

            FaultHook?.Invoke("AfterJournalCommit");

            ApplyJournalPayload(type, baseIndex, slotIndex, payload);
            ClearJournal();
            ApplyMtimeObfuscationIfEnabled();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(metadata);
            if (encryptedHeader is not null)
            {
                CryptographicOperations.ZeroMemory(encryptedHeader);
            }
        }
    }

    private byte[] EncryptJournalHeader(ReadOnlySpan<byte> metadata)
    {
        var header = new byte[VaultLayout.JournalHeaderSize];
        RandomNumberGenerator.Fill(header);
        var nonce = header.AsSpan(VaultLayout.JournalNonceOffset, VaultLayout.AesNonceSize);
        RandomNumberGenerator.Fill(nonce);
        VaultCrypto.Encrypt(
            _journalKey,
            nonce,
            metadata,
            header.AsSpan(VaultLayout.JournalCiphertextOffset, VaultLayout.JournalMetadataSize),
            header.AsSpan(VaultLayout.JournalTagOffset, VaultLayout.AesTagSize),
            JournalAad);
        return header;
    }

    private bool RecoverJournal()
    {
        var header = new byte[VaultLayout.JournalHeaderSize];
        ReadExactly(header, VaultLayout.JournalOffset);
        byte[]? metadata = null;
        try
        {
            try
            {
                metadata = VaultCrypto.Decrypt(
                    _journalKey,
                    header.AsSpan(VaultLayout.JournalNonceOffset, VaultLayout.AesNonceSize),
                    header.AsSpan(VaultLayout.JournalCiphertextOffset, VaultLayout.JournalMetadataSize),
                    header.AsSpan(VaultLayout.JournalTagOffset, VaultLayout.AesTagSize),
                    JournalAad);
            }
            catch (CryptographicException)
            {
                return false;
            }
            catch (ArgumentException)
            {
                return false;
            }

            var version = BinaryPrimitives.ReadUInt32LittleEndian(
                metadata.AsSpan(VaultLayout.JournalMetaVersionOffset));
            var typeRaw = BinaryPrimitives.ReadUInt32LittleEndian(
                metadata.AsSpan(VaultLayout.JournalMetaTypeOffset));
            var baseIndex = BinaryPrimitives.ReadInt32LittleEndian(
                metadata.AsSpan(VaultLayout.JournalMetaBaseIndexOffset));
            var slotIndex = BinaryPrimitives.ReadInt32LittleEndian(
                metadata.AsSpan(VaultLayout.JournalMetaSlotIndexOffset));
            var payloadLength = BinaryPrimitives.ReadInt32LittleEndian(
                metadata.AsSpan(VaultLayout.JournalMetaPayloadLengthOffset));

            if (version != VaultLayout.JournalVersion ||
                payloadLength <= 0 ||
                payloadLength > Config.JournalPayloadSize ||
                !Enum.IsDefined(typeof(JournalTransactionType), typeRaw))
            {
                ClearJournal();
                return true;
            }

            var type = (JournalTransactionType)typeRaw;
            var expectedLength = type switch
            {
                JournalTransactionType.SlotWrite => Config.SlotRecordSize,
                JournalTransactionType.BaseActivation => VaultLayout.BaseHeaderRecordSize,
                JournalTransactionType.ManifestFlags => sizeof(uint),
                _ => -1,
            };
            if (payloadLength != expectedLength)
            {
                ClearJournal();
                return true;
            }

            var payload = new byte[payloadLength];
            try
            {
                ReadExactly(payload, VaultLayout.JournalOffset + VaultLayout.JournalHeaderSize);
                var expectedHash = SHA256.HashData(payload);
                if (!CryptographicOperations.FixedTimeEquals(
                        expectedHash,
                        metadata.AsSpan(VaultLayout.JournalMetaPayloadHashOffset, VaultLayout.JournalHashSize)))
                {
                    ClearJournal();
                    return true;
                }

                if (type == JournalTransactionType.SlotWrite)
                {
                    if (baseIndex < 0 || baseIndex >= Config.BaseCount ||
                        slotIndex < 0 || slotIndex >= Config.SlotsPerBase)
                    {
                        ClearJournal();
                        return true;
                    }
                }
                else if (type == JournalTransactionType.BaseActivation)
                {
                    if (baseIndex < 0 || baseIndex >= Config.BaseCount)
                    {
                        ClearJournal();
                        return true;
                    }
                }
                else
                {
                    var newFlags = (VaultFlags)BinaryPrimitives.ReadUInt32LittleEndian(payload);
                    if ((newFlags & ~VaultFlags.AutoMtimeObfuscation) != 0)
                    {
                        ClearJournal();
                        return true;
                    }
                }

                ApplyJournalPayload(type, baseIndex, slotIndex, payload);
                ClearJournal();
                return true;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(payload);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(header);
            if (metadata is not null)
            {
                CryptographicOperations.ZeroMemory(metadata);
            }
        }
    }

    private void ApplyJournalPayload(
        JournalTransactionType type,
        int baseIndex,
        int slotIndex,
        ReadOnlySpan<byte> payload)
    {
        switch (type)
        {
            case JournalTransactionType.SlotWrite:
            {
                ValidateBaseIndex(baseIndex);
                ValidateSlotIndex(slotIndex);
                if (payload.Length != Config.SlotRecordSize)
                {
                    throw new InvalidDataException("Unexpected slot transaction payload size.");
                }

                var offset = Config.SlotOffset(baseIndex, slotIndex);
                WriteAt(payload[VaultLayout.SlotHeaderSize..], offset + VaultLayout.SlotHeaderSize);
                FaultHook?.Invoke("BetweenSlotWrites");
                WriteAt(payload[..VaultLayout.SlotHeaderSize], offset);
                _stream.Flush(true);
                break;
            }

            case JournalTransactionType.BaseActivation:
            {
                ValidateBaseIndex(baseIndex);
                if (payload.Length != VaultLayout.BaseHeaderRecordSize)
                {
                    throw new InvalidDataException("Unexpected base activation payload size.");
                }

                WriteAt(payload, Config.BaseOffset(baseIndex));
                _stream.Flush(true);
                FaultHook?.Invoke("BeforeBaseWipe");
                WipeBaseSlots(baseIndex);
                break;
            }

            case JournalTransactionType.ManifestFlags:
            {
                if (payload.Length != sizeof(uint))
                {
                    throw new InvalidDataException("Unexpected manifest flags payload size.");
                }

                var newFlags = (VaultFlags)BinaryPrimitives.ReadUInt32LittleEndian(payload);
                if ((newFlags & ~VaultFlags.AutoMtimeObfuscation) != 0)
                {
                    throw new InvalidDataException("Unknown vault flags in journal.");
                }

                var newConfig = Config with { Flags = newFlags };
                WriteManifestEnvelope(newConfig);
                Config = newConfig;
                break;
            }

            default:
                throw new InvalidDataException("Unknown journal transaction type.");
        }
    }

    private void WipeBaseSlots(int baseIndex)
    {
        var random = new byte[Config.SlotRecordSize];
        for (var slot = 0; slot < Config.SlotsPerBase; slot++)
        {
            RandomNumberGenerator.Fill(random);
            WriteAt(random, Config.SlotOffset(baseIndex, slot));
        }

        _stream.Flush(true);
    }

    private void ClearJournal()
    {
        var randomHeader = new byte[VaultLayout.JournalHeaderSize];
        RandomNumberGenerator.Fill(randomHeader);
        WriteAt(randomHeader, VaultLayout.JournalOffset);
        _stream.Flush(true);

        var payloadSize = Config.JournalPayloadSize;
        if (payloadSize <= 0)
        {
            return;
        }

        const int maxChunkSize = 1 << 20;
        var buffer = new byte[Math.Min(payloadSize, maxChunkSize)];
        var payloadOffset = VaultLayout.JournalOffset + VaultLayout.JournalHeaderSize;
        var written = 0;
        while (written < payloadSize)
        {
            var count = Math.Min(buffer.Length, payloadSize - written);
            RandomNumberGenerator.Fill(buffer.AsSpan(0, count));
            WriteAt(buffer.AsSpan(0, count), payloadOffset + written);
            written += count;
        }

        _stream.Flush(true);
    }

    public void ApplyCoverTraffic()
    {
        ThrowIfDisposed();

        var slotPaddingOffset = VaultLayout.S_BodyTag + VaultLayout.AesTagSize;
        var slotPaddingLength = VaultLayout.SlotHeaderSize - slotPaddingOffset;
        var slotPadding = new byte[slotPaddingLength];
        for (var baseIndex = 0; baseIndex < Config.BaseCount; baseIndex++)
        {
            var firstSlotOffset = Config.SlotOffset(baseIndex, 0);
            for (var slotIndex = 0; slotIndex < Config.SlotsPerBase; slotIndex++)
            {
                RandomNumberGenerator.Fill(slotPadding);
                WriteAt(
                    slotPadding,
                    firstSlotOffset + (long)slotIndex * Config.SlotRecordSize + slotPaddingOffset);
            }
        }

        var journalChunkLength = VaultLayout.JournalHeaderSize + Math.Min(Config.JournalPayloadSize, 4096);
        var journalChunk = new byte[journalChunkLength];
        RandomNumberGenerator.Fill(journalChunk);
        WriteAt(journalChunk, VaultLayout.JournalOffset);

        _stream.Flush(true);
        ApplyMtimeObfuscationIfEnabled();
    }

    /// <summary>
    /// Flips bit 0 (AutoMtimeObfuscation) in the encrypted manifest flags via
    /// the journal, re-encrypts the header, and randomizes mtime.
    /// </summary>
    public void FlipMtimeObfuscationFlag()
    {
        ThrowIfDisposed();

        var newFlags = Config.Flags ^ VaultFlags.AutoMtimeObfuscation;
        Span<byte> payload = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, (uint)newFlags);
        CommitJournalTransaction(JournalTransactionType.ManifestFlags, -1, -1, payload);
        ApplyMtimeObfuscation();
    }

    private void ApplyMtimeObfuscationIfEnabled()
    {
        if (!Config.AutoMtimeObfuscation)
        {
            return;
        }

        ApplyMtimeObfuscation();
    }

    private void ApplyMtimeObfuscation()
    {
        var daysBack = RandomNumberGenerator.GetInt32(2, 366);
        var extraSeconds = RandomNumberGenerator.GetInt32(0, 86400);
        var obscured = DateTime.UtcNow - TimeSpan.FromDays(daysBack) - TimeSpan.FromSeconds(extraSeconds);
        try
        {
            File.SetLastWriteTimeUtc(_stream.SafeFileHandle, obscured);
        }
        catch
        {
            // mtime obfuscation is best-effort; storage providers may reject handle-based timestamps.
        }
    }

    private void ReadExactly(Span<byte> buffer, long offset)
    {
        _stream.Position = offset;
        var read = 0;
        while (read < buffer.Length)
        {
            var count = _stream.Read(buffer[read..]);
            if (count <= 0)
            {
                throw new EndOfStreamException("Unexpected end of vault container.");
            }

            read += count;
        }
    }

    private void WriteAt(ReadOnlySpan<byte> data, long offset)
    {
        _stream.Position = offset;
        _stream.Write(data);
    }

    private static void FillRandom(FileStream stream, long length)
    {
        const int chunkSize = 1 << 20;
        var buffer = new byte[chunkSize];
        long offset = 0;
        while (offset < length)
        {
            var count = (int)Math.Min(chunkSize, length - offset);
            RandomNumberGenerator.Fill(buffer.AsSpan(0, count));
            stream.Position = offset;
            stream.Write(buffer, 0, count);
            offset += count;
        }
    }

    private void ValidateBaseIndex(int baseIndex)
    {
        if (baseIndex < 0 || baseIndex >= Config.BaseCount)
        {
            throw new ArgumentOutOfRangeException(nameof(baseIndex));
        }
    }

    private void ValidateSlotIndex(int slotIndex)
    {
        if (slotIndex < 0 || slotIndex >= Config.SlotsPerBase)
        {
            throw new ArgumentOutOfRangeException(nameof(slotIndex));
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
        CryptographicOperations.ZeroMemory(_headerKey);
        CryptographicOperations.ZeroMemory(_journalKey);
        _stream.Dispose();
    }

    private sealed class BaseHeader
    {
        public required byte[] PublicKey { get; init; }
        public required byte[] Salt { get; init; }
        public required int ArgonMemoryKib { get; init; }
        public required int ArgonIterations { get; init; }
        public required int ArgonParallelism { get; init; }
        public required byte[] PrivateNonce { get; init; }
        public required byte[] PrivateCiphertext { get; init; }
        public required byte[] PrivateTag { get; init; }
        public required int Flags { get; init; }
        public required int SlotCount { get; init; }
        public required int SlotSize { get; init; }
    }
}
