// SPDX-License-Identifier: GPL-3.0-or-later
namespace ShotNoTrack.Core;

/// <summary>
/// Container layout constants. Per-vault values (base count, slots per base,
/// slot body size) live in <see cref="VaultConfig"/> and in the 64-byte
/// manifest at the start of the container.
///
/// The remainder of the container is filled with CSPRNG bytes at creation.
/// A base is a logical region inside the container. Its header contains the
/// base ML-KEM public key and an encrypted ML-KEM private key. Slots are
/// fixed-size records; unused slots are left as random bytes, so there is no
/// on-disk "used" bitmap.
/// </summary>
public static class VaultLayout
{
    public const int DefaultBaseCount = 8;
    public const int DefaultSlotsPerBase = 16;
    public const int DefaultSlotBodySize = 512 * 1024;

    public const int MinBaseCount = 1;
    public const int MaxBaseCount = 32;
    public const int MinSlotsPerBase = 1;
    public const int MaxSlotsPerBase = 128;
    public const int MinSlotBodySize = 16 * 1024;
    public const int MaxSlotBodySize = 8 * 1024 * 1024;
    // Big enough for the UI's randomized defaults (up to 20 bases x 16 slots x 4 MiB).
    public const long MaxTotalSize = 2L * 1024 * 1024 * 1024;

    // v3 manifest at offset 0. The manifest is plaintext so the app can locate
    // bases before any password is entered; this is a deliberate prototype
    // trade-off (the layout is observable metadata).
    public const int ManifestSize = 64;
    public const int ManifestVersionOffset = 8;
    public const int ManifestBaseCountOffset = 12;
    public const int ManifestSlotsPerBaseOffset = 16;
    public const int ManifestSlotBodySizeOffset = 20;
    public const int ManifestFlagsOffset = 24;
    public const int ManifestVersion = 3;
    public static ReadOnlySpan<byte> ManifestMagic => "SNTVAULT"u8;

    // Fixed write-ahead journal immediately after the manifest. Only one
    // transaction is in flight at a time; the payload area is sized for the
    // largest record (slot record or base header).
    public const int JournalHeaderSize = 64;
    public const int JournalVersion = 1;
    public const int JournalOffset = ManifestSize;
    public const int JournalMagicLength = 8;
    public const int JournalVersionOffset = 8;
    public const int JournalTypeOffset = 12;
    public const int JournalBaseIndexOffset = 16;
    public const int JournalSlotIndexOffset = 20;
    public const int JournalPayloadLengthOffset = 24;
    public const int JournalHashOffset = 32;
    public const int JournalHashSize = 32;
    public const int JournalFieldsOffset = 8;
    public const int JournalFieldsSize = 24;
    public static ReadOnlySpan<byte> JournalMagic => "SNTWAL01"u8;

    // ML-KEM-768: 1184-byte public key, 1088-byte ciphertext, 32-byte secret.
    // The base header leaves room for ML-KEM-1024 as well.
    public const int BaseHeaderSize = 8192;
    public const int SlotHeaderSize = 1280;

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
}

public enum JournalTransactionType : uint
{
    SlotWrite = 1,
    BaseActivation = 2,
    ManifestFlags = 3,
}
