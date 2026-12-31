// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace ShotNoTrack.Core;

/// <summary>
/// Manifest flags at offset 24. Bits other than the ones listed here are
/// reserved and must be zero. Bit 0 enables automatic mtime obfuscation after
/// writes and cover traffic; new vaults enable it by default. Bit 1 selects
/// ML-KEM-1024 for every Base and Slot in the vault. Bit 2 marks custom
/// vault-wide Argon2id parameters stored in the encrypted manifest. Both are
/// creation-only and cannot be changed afterwards.
/// </summary>
[Flags]
public enum VaultFlags : uint
{
    None = 0,
    AutoMtimeObfuscation = 1u << 0,
    MlKem1024 = 1u << 1,
    Argon2Custom = 1u << 2,
}

/// <summary>
/// Per-vault geometry. Stored in the plaintext manifest at offset 0.
/// </summary>
public sealed record VaultConfig(
    int BaseCount,
    int SlotsPerBase,
    int SlotBodySize,
    VaultFlags Flags = VaultFlags.AutoMtimeObfuscation)
{
    public static VaultConfig Default { get; } = new(
        VaultLayout.DefaultBaseCount,
        VaultLayout.DefaultSlotsPerBase,
        VaultLayout.DefaultSlotBodySize);

    /// <summary>
    /// Vault-wide Argon2id parameters used for newly created or re-keyed Base
    /// headers. Defaults to the original Standard parameters. Non-default
    /// values require <see cref="VaultFlags.Argon2Custom"/> and are persisted
    /// in the encrypted manifest.
    /// </summary>
    public Argon2Parameters Argon2 { get; init; } = Argon2Parameters.Standard;

    public bool AutoMtimeObfuscation
        => (Flags & VaultFlags.AutoMtimeObfuscation) != 0;

    public bool UsesCustomArgon2
        => (Flags & VaultFlags.Argon2Custom) != 0;

    /// <summary>
    /// True when this vault uses the optional global ML-KEM-1024 mode instead
    /// of the default ML-KEM-768. Chosen only at vault creation via
    /// <see cref="VaultFlags.MlKem1024"/>.
    /// </summary>
    public bool UsesMlKem1024
        => (Flags & VaultFlags.MlKem1024) != 0;

    /// <summary>ML-KEM public key size for this vault's Base headers.</summary>
    public int PublicKeySize => UsesMlKem1024
        ? VaultLayout.MlKem1024PublicKeySize
        : VaultLayout.MlKem768PublicKeySize;

    /// <summary>ML-KEM private key encoding size for this vault's Base headers.</summary>
    public int PrivateKeySize => UsesMlKem1024
        ? VaultLayout.MlKem1024PrivateKeySize
        : VaultLayout.MlKem768PrivateKeySize;

    /// <summary>ML-KEM encapsulation (ciphertext) size stored per Slot header.</summary>
    public int EncapsulationSize => UsesMlKem1024
        ? VaultLayout.MlKem1024EncapsulationSize
        : VaultLayout.MlKem768EncapsulationSize;

    /// <summary>On-disk Slot record header size for this vault's KEM mode.</summary>
    public int SlotHeaderSize => checked(EncapsulationSize + VaultLayout.SlotHeaderOverhead);

    public int SlotMetaNonceOffset => EncapsulationSize;

    public int SlotMetaCiphertextOffset => checked(SlotMetaNonceOffset + VaultLayout.AesNonceSize);

    public int SlotBodyNonceOffset => checked(
        SlotMetaCiphertextOffset + VaultLayout.SlotMetaSize + VaultLayout.AesTagSize);

    public int SlotBodyTagOffset => checked(SlotBodyNonceOffset + VaultLayout.AesNonceSize);

    public int SlotHeaderPaddingOffset => checked(SlotBodyTagOffset + VaultLayout.AesTagSize);

    public int SlotHeaderPaddingLength => checked(SlotHeaderSize - SlotHeaderPaddingOffset);

    public int SlotRecordSize => checked(SlotHeaderSize + SlotBodySize);

    public int JournalPayloadSize => Math.Max(SlotRecordSize, Math.Max(VaultLayout.BaseHeaderRecordSize, sizeof(uint)));

    public long JournalSize => checked(VaultLayout.JournalHeaderSize + (long)JournalPayloadSize);

    public long BasesOffset => checked((long)VaultLayout.HeaderEnvelopeSize + JournalSize);

    public long BaseStride => checked((long)VaultLayout.BaseHeaderRecordSize + (long)SlotsPerBase * SlotRecordSize);

    public long TotalSize => checked(BasesOffset + (long)BaseCount * BaseStride);

    public long BaseOffset(int baseIndex)
        => checked(BasesOffset + (long)baseIndex * BaseStride);

    public long SlotOffset(int baseIndex, int slotIndex)
        => checked(BaseOffset(baseIndex) + VaultLayout.BaseHeaderRecordSize + (long)slotIndex * SlotRecordSize);

    public void Validate()
    {
        if (BaseCount < VaultLayout.MinBaseCount || BaseCount > VaultLayout.MaxBaseCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(BaseCount),
                $"BaseCount must be between {VaultLayout.MinBaseCount} and {VaultLayout.MaxBaseCount}.");
        }

        if (SlotsPerBase < VaultLayout.MinSlotsPerBase || SlotsPerBase > VaultLayout.MaxSlotsPerBase)
        {
            throw new ArgumentOutOfRangeException(
                nameof(SlotsPerBase),
                $"SlotsPerBase must be between {VaultLayout.MinSlotsPerBase} and {VaultLayout.MaxSlotsPerBase}.");
        }

        if (SlotBodySize < VaultLayout.MinSlotBodySize || SlotBodySize > VaultLayout.MaxSlotBodySize)
        {
            throw new ArgumentOutOfRangeException(
                nameof(SlotBodySize),
                $"SlotBodySize must be between {VaultLayout.MinSlotBodySize} and {VaultLayout.MaxSlotBodySize} bytes.");
        }

        if (TotalSize > VaultLayout.MaxTotalSize)
        {
            throw new ArgumentOutOfRangeException(
                nameof(BaseCount),
                $"Vault would be {TotalSize} bytes; the maximum is {VaultLayout.MaxTotalSize} bytes.");
        }

        const VaultFlags knownFlags =
            VaultFlags.AutoMtimeObfuscation |
            VaultFlags.MlKem1024 |
            VaultFlags.Argon2Custom;
        if ((Flags & ~knownFlags) != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(Flags),
                $"Unknown vault flag bits: 0x{(uint)(Flags & ~knownFlags):X8}.");
        }

        if (Argon2 is null)
        {
            throw new ArgumentOutOfRangeException(nameof(Argon2), "Argon2 parameters are required.");
        }

        Argon2.Validate();
        if (UsesCustomArgon2 != !Argon2.IsStandard)
        {
            throw new ArgumentOutOfRangeException(
                nameof(Argon2),
                "Non-standard Argon2 parameters require VaultFlags.Argon2Custom, and that flag requires non-standard parameters.");
        }
    }

    public byte[] ToManifest()
    {
        var manifest = new byte[VaultLayout.ManifestSize];
        RandomNumberGenerator.Fill(manifest);
        VaultLayout.ManifestMagic.CopyTo(manifest.AsSpan());
        BinaryPrimitives.WriteInt32LittleEndian(
            manifest.AsSpan(VaultLayout.ManifestVersionOffset),
            VaultLayout.ManifestVersion);
        BinaryPrimitives.WriteInt32LittleEndian(
            manifest.AsSpan(VaultLayout.ManifestBaseCountOffset),
            BaseCount);
        BinaryPrimitives.WriteInt32LittleEndian(
            manifest.AsSpan(VaultLayout.ManifestSlotsPerBaseOffset),
            SlotsPerBase);
        BinaryPrimitives.WriteInt32LittleEndian(
            manifest.AsSpan(VaultLayout.ManifestSlotBodySizeOffset),
            SlotBodySize);
        BinaryPrimitives.WriteUInt32LittleEndian(
            manifest.AsSpan(VaultLayout.ManifestFlagsOffset),
            (uint)Flags);
        if (UsesCustomArgon2)
        {
            BinaryPrimitives.WriteInt32LittleEndian(
                manifest.AsSpan(VaultLayout.ManifestArgonMemoryOffset),
                Argon2.MemoryKib);
            BinaryPrimitives.WriteInt32LittleEndian(
                manifest.AsSpan(VaultLayout.ManifestArgonIterationsOffset),
                Argon2.Iterations);
            BinaryPrimitives.WriteInt32LittleEndian(
                manifest.AsSpan(VaultLayout.ManifestArgonParallelismOffset),
                Argon2.Parallelism);
        }

        return manifest;
    }

    public static VaultConfig Parse(ReadOnlySpan<byte> manifest)
    {
        if (manifest.Length < VaultLayout.ManifestSize)
        {
            throw new InvalidDataException("Vault manifest is too small.");
        }

        if (!manifest[..8].SequenceEqual(VaultLayout.ManifestMagic))
        {
            throw new InvalidDataException(
                "Not a supported Shot No Track vault (missing v4 manifest).");
        }

        var version = BinaryPrimitives.ReadInt32LittleEndian(
            manifest[VaultLayout.ManifestVersionOffset..]);
        if (version != VaultLayout.ManifestVersion)
        {
            throw new InvalidDataException($"Unsupported vault format version: {version}.");
        }

        var flags = (VaultFlags)BinaryPrimitives.ReadUInt32LittleEndian(
            manifest[VaultLayout.ManifestFlagsOffset..]);
        var argon2 = Argon2Parameters.Standard;
        if ((flags & VaultFlags.Argon2Custom) != 0)
        {
            argon2 = new Argon2Parameters(
                BinaryPrimitives.ReadInt32LittleEndian(
                    manifest[VaultLayout.ManifestArgonMemoryOffset..]),
                BinaryPrimitives.ReadInt32LittleEndian(
                    manifest[VaultLayout.ManifestArgonIterationsOffset..]),
                BinaryPrimitives.ReadInt32LittleEndian(
                    manifest[VaultLayout.ManifestArgonParallelismOffset..]));
        }

        var config = new VaultConfig(
            BinaryPrimitives.ReadInt32LittleEndian(manifest[VaultLayout.ManifestBaseCountOffset..]),
            BinaryPrimitives.ReadInt32LittleEndian(manifest[VaultLayout.ManifestSlotsPerBaseOffset..]),
            BinaryPrimitives.ReadInt32LittleEndian(manifest[VaultLayout.ManifestSlotBodySizeOffset..]),
            flags)
        {
            Argon2 = argon2,
        };
        config.Validate();
        return config;
    }
}
