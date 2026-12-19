// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace ShotNoTrack.Core;

/// <summary>
/// Manifest flags at offset 24. Bits other than the ones listed here are
/// reserved and must be zero. Bit 0 enables automatic mtime obfuscation after
/// writes and cover traffic; new vaults enable it by default.
/// </summary>
[Flags]
public enum VaultFlags : uint
{
    None = 0,
    AutoMtimeObfuscation = 1u << 0,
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

    public bool AutoMtimeObfuscation
        => (Flags & VaultFlags.AutoMtimeObfuscation) != 0;

    public int SlotRecordSize => checked(VaultLayout.SlotHeaderSize + SlotBodySize);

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

        const VaultFlags knownFlags = VaultFlags.AutoMtimeObfuscation;
        if ((Flags & ~knownFlags) != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(Flags),
                $"Unknown vault flag bits: 0x{(uint)(Flags & ~knownFlags):X8}.");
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

        var config = new VaultConfig(
            BinaryPrimitives.ReadInt32LittleEndian(manifest[VaultLayout.ManifestBaseCountOffset..]),
            BinaryPrimitives.ReadInt32LittleEndian(manifest[VaultLayout.ManifestSlotsPerBaseOffset..]),
            BinaryPrimitives.ReadInt32LittleEndian(manifest[VaultLayout.ManifestSlotBodySizeOffset..]),
            (VaultFlags)BinaryPrimitives.ReadUInt32LittleEndian(
                manifest[VaultLayout.ManifestFlagsOffset..]));
        config.Validate();
        return config;
    }
}
