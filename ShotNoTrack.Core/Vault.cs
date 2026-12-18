// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Parameters;

namespace ShotNoTrack.Core;

/// <summary>
/// A single pre-allocated, random-filled container. Bases are logical regions
/// inside the different offsets. A base's public key is stored in the clear so
/// the app can write into it without knowing the password; the private key is
/// encrypted with Argon2id(password).
/// </summary>
public sealed class Vault : IDisposable
{
    private static readonly byte[] SlotMagic = "SNTSLOT1"u8.ToArray();

    private readonly FileStream _stream;
    private bool _disposed;

    public string Path { get; }

    public VaultConfig Config { get; private set; }

    private Vault(string path, FileStream stream, VaultConfig config)
    {
        Path = path;
        _stream = stream;
        Config = config;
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

        // Build the new container in a temporary file in the same directory and
        // atomically rename it into place once it is fully flushed. A power loss
        // during creation therefore leaves either the old vault or no vault.
        var tempPath = fullPath + ".tmp-" + RandomNumberGenerator.GetHexString(16);
        FileStream? stream = null;
        try
        {
            stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16);
            var totalSize = vaultConfig.TotalSize;
            stream.SetLength(totalSize);
            FillRandom(stream, totalSize);

            var manifest = vaultConfig.ToManifest();
            stream.Position = 0;
            stream.Write(manifest, 0, manifest.Length);

            var vault = new Vault(tempPath, stream, vaultConfig);
            for (var i = 0; i < vaultConfig.BaseCount; i++)
            {
                var activate = activatedPassword is not null && i == activatedBaseIndex;
                vault.InitializeBase(i, activate ? activatedPassword : null);
            }

            stream.Flush(true);
            stream.Dispose();
            stream = null;

            File.Move(tempPath, fullPath, overwrite: true);
            var created = Open(fullPath);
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
    }

    public static Vault Open(string path)
    {
        var fullPath = System.IO.Path.GetFullPath(path);
        var stream = new FileStream(fullPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        try
        {
            var manifest = new byte[VaultLayout.ManifestSize];
            stream.Position = 0;
            stream.ReadExactly(manifest);

            var config = VaultConfig.Parse(manifest);
            if (stream.Length < config.TotalSize)
            {
                throw new InvalidDataException(
                    $"Vault is too small: expected at least {config.TotalSize} bytes, found {stream.Length}.");
            }

            var vault = new Vault(fullPath, stream, config);
            if (vault.RecoverJournal())
            {
                vault.ApplyMtimeObfuscation();
            }

            return vault;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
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

        // Build the new header first, then commit it through the journal. The old
        // base remains untouched until the journal commit marker is durable; once
        // committed, recovery finishes writing the new header and wiping slots.
        var newHeader = CreateBaseHeader(password);
        try
        {
            CommitJournalTransaction(
                JournalTransactionType.BaseActivation,
                baseIndex,
                slotIndex: -1,
                newHeader);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(newHeader);
        }
    }

    /// <summary>
    /// Writes a payload to a slot using only the base public key. No password
    /// is required. If the base was never activated, the payload is now
    /// permanently unrecoverable, and the app cannot tell.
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

    private void InitializeBase(int baseIndex, string? password)
    {
        var headerBytes = CreateBaseHeader(password);
        try
        {
            WriteAt(headerBytes, Config.BaseOffset(baseIndex));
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
        var buffer = new byte[VaultLayout.BaseHeaderSize];
        ReadExactly(buffer, Config.BaseOffset(baseIndex));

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
            // Do not let a tampered header turn unlock into a memory/CPU DoS.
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

        // Recover any previous committed transaction before touching the journal.
        RecoverJournal();

        var header = new byte[VaultLayout.JournalHeaderSize];
        try
        {
            // 1. Invalidate the journal header first, then persist the payload.
            RandomNumberGenerator.Fill(header);
            WriteAt(header, VaultLayout.JournalOffset);
            _stream.Flush(true);

            WriteAt(payload, VaultLayout.JournalOffset + VaultLayout.JournalHeaderSize);
            _stream.Flush(true);

            // 2. Write the descriptive header (without the commit magic).
            header.AsSpan().Clear();
            BinaryPrimitives.WriteUInt32LittleEndian(
                header.AsSpan(VaultLayout.JournalVersionOffset),
                VaultLayout.JournalVersion);
            BinaryPrimitives.WriteUInt32LittleEndian(
                header.AsSpan(VaultLayout.JournalTypeOffset),
                (uint)type);
            BinaryPrimitives.WriteInt32LittleEndian(
                header.AsSpan(VaultLayout.JournalBaseIndexOffset),
                baseIndex);
            BinaryPrimitives.WriteInt32LittleEndian(
                header.AsSpan(VaultLayout.JournalSlotIndexOffset),
                slotIndex);
            BinaryPrimitives.WriteInt32LittleEndian(
                header.AsSpan(VaultLayout.JournalPayloadLengthOffset),
                payload.Length);

            var hash = ComputeJournalHash(
                header.AsSpan(VaultLayout.JournalFieldsOffset, VaultLayout.JournalFieldsSize),
                payload);
            hash.CopyTo(header.AsSpan(VaultLayout.JournalHashOffset));
            WriteAt(header, VaultLayout.JournalOffset);
            _stream.Flush(true);

            FaultHook?.Invoke("BeforeJournalCommit");

            // 3. Commit point: write the magic last.
            WriteAt(VaultLayout.JournalMagic, VaultLayout.JournalOffset);
            _stream.Flush(true);

            FaultHook?.Invoke("AfterJournalCommit");

            // 4. Apply the transaction, then clear the journal header.
            ApplyJournalPayload(type, baseIndex, slotIndex, payload);
            ClearJournal();
            ApplyMtimeObfuscationIfEnabled();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(header);
        }
    }

    private bool RecoverJournal()
    {
        var header = new byte[VaultLayout.JournalHeaderSize];
        ReadExactly(header, VaultLayout.JournalOffset);
        if (!header.AsSpan(0, VaultLayout.JournalMagicLength).SequenceEqual(VaultLayout.JournalMagic))
        {
            return false;
        }

        var version = BinaryPrimitives.ReadUInt32LittleEndian(
            header.AsSpan(VaultLayout.JournalVersionOffset));
        var typeRaw = BinaryPrimitives.ReadUInt32LittleEndian(
            header.AsSpan(VaultLayout.JournalTypeOffset));
        var baseIndex = BinaryPrimitives.ReadInt32LittleEndian(
            header.AsSpan(VaultLayout.JournalBaseIndexOffset));
        var slotIndex = BinaryPrimitives.ReadInt32LittleEndian(
            header.AsSpan(VaultLayout.JournalSlotIndexOffset));
        var payloadLength = BinaryPrimitives.ReadInt32LittleEndian(
            header.AsSpan(VaultLayout.JournalPayloadLengthOffset));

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
            JournalTransactionType.BaseActivation => VaultLayout.BaseHeaderSize,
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
            var expectedHash = ComputeJournalHash(
                header.AsSpan(VaultLayout.JournalFieldsOffset, VaultLayout.JournalFieldsSize),
                payload);
            if (!CryptographicOperations.FixedTimeEquals(
                    expectedHash,
                    header.AsSpan(VaultLayout.JournalHashOffset, VaultLayout.JournalHashSize)))
            {
                // Torn or forged journal header: the transaction was never committed.
                ClearJournal();
                return true;
            }

            if (type == JournalTransactionType.SlotWrite)
            {
                ValidateBaseIndex(baseIndex);
                ValidateSlotIndex(slotIndex);
            }
            else if (type == JournalTransactionType.BaseActivation)
            {
                ValidateBaseIndex(baseIndex);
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

    /// <summary>
    /// Randomizes only bytes that are ignored by parsers (slot header padding,
    /// base header tail padding, and journal random area), then flushes and
    /// optionally obfuscates the file mtime. Real encrypted slot content is not
    /// modified, so this is safe to run without any base key/password.
    /// </summary>
    public void ApplyCoverTraffic()
    {
        ThrowIfDisposed();

        // Base header tail after B_SlotSize (6204..8192) is unused random padding.
        var basePaddingOffset = VaultLayout.B_SlotSize + sizeof(int);
        var basePaddingLength = VaultLayout.BaseHeaderSize - basePaddingOffset;
        var basePadding = new byte[basePaddingLength];
        for (var baseIndex = 0; baseIndex < Config.BaseCount; baseIndex++)
        {
            RandomNumberGenerator.Fill(basePadding);
            WriteAt(basePadding, Config.BaseOffset(baseIndex) + basePaddingOffset);
        }

        // Slot header random padding after body tag (1176..1280) is ignored on read.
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

        // Overwrite the idle journal header plus a small random chunk of its payload area.
        var journalChunkLength = VaultLayout.JournalHeaderSize + Math.Min(Config.JournalPayloadSize, 4096);
        var journalChunk = new byte[journalChunkLength];
        RandomNumberGenerator.Fill(journalChunk);
        WriteAt(journalChunk, VaultLayout.JournalOffset);

        _stream.Flush(true);
        ApplyMtimeObfuscationIfEnabled();
    }

    /// <summary>
    /// Flips bit 0 (AutoMtimeObfuscation) in the manifest flags via the journal,
    /// updates the in-memory config, and randomizes the file mtime. Used for
    /// screen-off mtime masking; the commit is crash-safe like slot writes.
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
                // Body first, then header; the committed journal makes this idempotent.
                WriteAt(payload[VaultLayout.SlotHeaderSize..], offset + VaultLayout.SlotHeaderSize);
                FaultHook?.Invoke("BetweenSlotWrites");
                WriteAt(payload[..VaultLayout.SlotHeaderSize], offset);
                _stream.Flush(true);
                break;
            }

            case JournalTransactionType.BaseActivation:
            {
                ValidateBaseIndex(baseIndex);
                if (payload.Length != VaultLayout.BaseHeaderSize)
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

                WriteAt(payload, VaultLayout.ManifestFlagsOffset);
                _stream.Flush(true);
                Config = Config with { Flags = newFlags };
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
        // Clear the commit marker first, flush, then scrub the entire payload area
        // too. Leaving the last committed slot record in the journal would let an
        // observer compare it with the target slot and learn which slot was written.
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

    private static byte[] ComputeJournalHash(
        ReadOnlySpan<byte> headerFields,
        ReadOnlySpan<byte> payload)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(headerFields);
        hash.AppendData(payload);
        return hash.GetHashAndReset();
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
