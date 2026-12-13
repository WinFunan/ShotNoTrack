namespace ShotNoTrack.Core;

/// <summary>
/// Fixed, pre-allocated container layout.
///
/// The whole container is filled with CSPRNG bytes at creation. A base is a
/// logical region inside the container. Its header contains the base ML-KEM
/// public key and an encrypted ML-KEM private key. Slots are fixed-size
/// records; unused slots are left as random bytes, so there is no on-disk
/// "used" bitmap.
/// </summary>
public static class VaultLayout
{
    public const int BaseCount = 8;
    public const int SlotsPerBase = 16;
    public const int SlotBodySize = 512 * 1024;

    // ML-KEM-768: 1184-byte public key, 1088-byte ciphertext, 32-byte secret.
    // The base header leaves room for ML-KEM-1024 as well.
    public const int BaseHeaderSize = 8192;
    public const int SlotHeaderSize = 1280;
    public const int SlotRecordSize = SlotHeaderSize + SlotBodySize;
    public const int BaseStride = BaseHeaderSize + SlotsPerBase * SlotRecordSize;
    public const long TotalSize = (long)BaseCount * BaseStride;

    // Base header offsets.
    public const int B_PublicKeyLength = 0;
    public const int B_PublicKey = 4;
    public const int B_Salt = 2052;
    public const int B_ArgonMemory = 2068;
    public const int B_ArgonIterations = 2072;
    public const int B_ArgonParallelism = 2076;
    public const int B_PrivateNonce = 2080;
    public const int B_PrivateLength = 2092;
    public const int B_PrivateCiphertext = 2096;
    public const int B_Flags = 6192;
    public const int B_SlotCount = 6196;
    public const int B_SlotSize = 6200;

    // Slot header offsets.
    public const int S_Encapsulation = 0;
    public const int S_MetaNonce = 1088;
    public const int S_MetaCiphertext = 1100;
    public const int S_BodyNonce = 1148;
    public const int S_BodyTag = 1160;

    public const int EncapsulationSize = 1088;
    public const int SlotMetaSize = 32;
    public const int MaxPublicKeySize = 2048;
    public const int MaxPrivateKeySize = 4096;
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
