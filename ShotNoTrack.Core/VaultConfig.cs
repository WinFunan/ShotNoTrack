using System.Buffers.Binary;
using System.Security.Cryptography;

namespace ShotNoTrack.Core;

/// <summary>
/// Per-vault geometry. Stored in the plaintext manifest at offset 0.
/// </summary>
public sealed record VaultConfig(int BaseCount, int SlotsPerBase, int SlotBodySize)
{
    public static VaultConfig Default { get; } = new(
        VaultLayout.DefaultBaseCount,
        VaultLayout.DefaultSlotsPerBase,
        VaultLayout.DefaultSlotBodySize);

    public int SlotRecordSize => checked(VaultLayout.SlotHeaderSize + SlotBodySize);

    public long BaseStride => checked((long)VaultLayout.BaseHeaderSize + (long)SlotsPerBase * SlotRecordSize);

    public long TotalSize => checked((long)VaultLayout.ManifestSize + (long)BaseCount * BaseStride);

    public long BaseOffset(int baseIndex)
        => checked((long)VaultLayout.ManifestSize + (long)baseIndex * BaseStride);

    public long SlotOffset(int baseIndex, int slotIndex)
        => checked(BaseOffset(baseIndex) + VaultLayout.BaseHeaderSize + (long)slotIndex * SlotRecordSize);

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
                "Not a supported Shot No Track vault (missing v2 manifest).");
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
            BinaryPrimitives.ReadInt32LittleEndian(manifest[VaultLayout.ManifestSlotBodySizeOffset..]));
        config.Validate();
        return config;
    }
}
