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

    public VaultConfig Config { get; }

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

        var stream = new FileStream(fullPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16);
        try
        {
            var totalSize = vaultConfig.TotalSize;
            stream.SetLength(totalSize);
            FillRandom(stream, totalSize);

            var manifest = vaultConfig.ToManifest();
            stream.Position = 0;
            stream.Write(manifest, 0, manifest.Length);

            var vault = new Vault(fullPath, stream, vaultConfig);
            for (var i = 0; i < vaultConfig.BaseCount; i++)
            {
                var activate = activatedPassword is not null && i == activatedBaseIndex;
                vault.InitializeBase(i, activate ? activatedPassword : null);
            }

            stream.Flush(true);
            return vault;
        }
        catch
        {
            stream.Dispose();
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

            return new Vault(fullPath, stream, config);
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

        var random = new byte[Config.SlotRecordSize];
        for (var slot = 0; slot < Config.SlotsPerBase; slot++)
        {
            RandomNumberGenerator.Fill(random);
            WriteAt(random, Config.SlotOffset(baseIndex, slot));
        }

        _stream.Flush(true);
        InitializeBase(baseIndex, password);
        _stream.Flush(true);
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

            var slotHeader = new byte[VaultLayout.SlotHeaderSize];
            RandomNumberGenerator.Fill(slotHeader);
            encapsulation.CopyTo(slotHeader.AsSpan(VaultLayout.S_Encapsulation));
            metaNonce.CopyTo(slotHeader.AsSpan(VaultLayout.S_MetaNonce));
            metaCiphertext.CopyTo(slotHeader.AsSpan(VaultLayout.S_MetaCiphertext));
            metaTag.CopyTo(slotHeader.AsSpan(VaultLayout.S_MetaCiphertext + metaCiphertext.Length));
            bodyNonce.CopyTo(slotHeader.AsSpan(VaultLayout.S_BodyNonce));
            bodyTag.CopyTo(slotHeader.AsSpan(VaultLayout.S_BodyTag));

            var slotOffset = Config.SlotOffset(baseIndex, slotIndex);
            // Body first, then header. For a previously unused slot, a crash
            // between the two writes leaves a random header that reads as empty.
            // Overwriting an existing slot is not crash-atomic yet; a journal is
            // on the roadmap.
            WriteAt(bodyCiphertext, slotOffset + VaultLayout.SlotHeaderSize);
            _stream.Flush(true);
            WriteAt(slotHeader, slotOffset);
            _stream.Flush(true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(slotKey);
            CryptographicOperations.ZeroMemory(meta);
            CryptographicOperations.ZeroMemory(body);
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

            WriteBaseHeader(baseIndex, header);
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

    private void WriteBaseHeader(int baseIndex, BaseHeader header)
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

        WriteAt(buffer, Config.BaseOffset(baseIndex));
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
