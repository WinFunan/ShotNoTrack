namespace ShotNoTrack.Core;

/// <summary>
/// Fixed, pre-allocated container layout.
///
/// The whole container is filled with CSPRNG bytes at creation. A base is a
/// logical region inside the container. Its header contains the base public
/// key and an encrypted private key. Slots are fixed-size records; unused
/// slots are left as random bytes, so there is no on-disk "used" bitmap.
/// </summary>
public static class VaultLayout
{
    public const int BaseCount = 8;
    public const int SlotsPerBase = 16;
    public const int SlotBodySize = 64 * 1024;

    public const int BaseHeaderSize = 2048;
    public const int SlotHeaderSize = 384;
    public const int SlotRecordSize = SlotHeaderSize + SlotBodySize;
    public const int BaseStride = BaseHeaderSize + SlotsPerBase * SlotRecordSize;
    public const long TotalSize = (long)BaseCount * BaseStride;

    // Base header offsets.
    public const int B_PublicKeyLength = 0;
    public const int B_PublicKey = 4;
    public const int B_Salt = 516;
    public const int B_ArgonMemory = 532;
    public const int B_ArgonIterations = 536;
    public const int B_ArgonParallelism = 540;
    public const int B_PrivateNonce = 544;
    public const int B_PrivateLength = 556;
    public const int B_PrivateCiphertext = 560;
    public const int B_Flags = 1840;
    public const int B_SlotCount = 1844;
    public const int B_SlotSize = 1848;

    // Slot header offsets.
    public const int S_WrappedKey = 0;
    public const int S_MetaNonce = 256;
    public const int S_MetaCiphertext = 268;
    public const int S_BodyNonce = 316;
    public const int S_BodyTag = 328;

    public const int SlotMetaSize = 32;
    public const int WrappedKeySize = 256;
    public const int MaxPublicKeySize = 512;
    public const int MaxPrivateKeySize = 1280;
    public const int AesKeySize = 32;
    public const int AesNonceSize = 12;
    public const int AesTagSize = 16;

    public const int DefaultArgonMemoryKib = 32 * 1024;
    public const int DefaultArgonIterations = 3;
    public const int DefaultArgonParallelism = 4;

    public static long BaseOffset(int baseIndex) => (long)baseIndex * BaseStride;

    public static long SlotOffset(int baseIndex, int slotIndex)
        => BaseOffset(baseIndex) + BaseHeaderSize + (long)slotIndex * SlotRecordSize;
}
