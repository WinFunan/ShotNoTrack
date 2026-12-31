// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
namespace ShotNoTrack.Core;

/// <summary>
/// Header-envelope field layout. Both profiles use the same 512-byte
/// random-looking outer envelope and the same manifest/journal/Base geometry;
/// only the field positions inside the envelope differ so that the Windows
/// profile can carry a full inline CNG wrap slot without an external sidecar
/// file. Standard is the Android/tests v4 layout (.snt); Windows is the
/// desktop layout (.sntw).
/// </summary>
public enum VaultEnvelopeProfile
{
    Standard = 0,
    Windows = 1,
}

/// <summary>
/// Host-selected file timestamp obfuscation policy for an open vault.
/// ManifestDefault preserves the v4 manifest bit behavior (mtime only when
/// AutoMtimeObfuscation is set). Disabled skips timestamp changes after
/// container operations. AllTimestamps randomizes creation, last-access,
/// last-write and (on Windows, best-effort) change timestamps to varied past
/// values after container operations.
/// </summary>
public enum VaultFileTimestampObfuscation
{
    ManifestDefault = 0,
    Disabled = 1,
    AllTimestamps = 2,
}

/// <summary>
/// Resolved byte offsets for one header-envelope layout profile
/// (<c>.snt</c> standard or <c>.sntw</c> Windows).
/// </summary>
public readonly record struct VaultEnvelopeLayout(
    VaultEnvelopeProfile Profile,
    int ManifestNonceOffset,
    int ManifestCiphertextOffset,
    int ManifestTagOffset,
    int KeystoreWrapOffset,
    int KeystoreWrapSize,
    int AutoUnlockSaltOffset,
    int AutoUnlockNonceOffset,
    int AutoUnlockCiphertextOffset,
    int AutoUnlockTagOffset)
{
    public static VaultEnvelopeLayout Standard { get; } = new(
        VaultEnvelopeProfile.Standard,
        VaultLayout.EnvelopeHeaderNonceOffset,
        VaultLayout.EnvelopeHeaderCiphertextOffset,
        VaultLayout.EnvelopeHeaderTagOffset,
        VaultLayout.EnvelopeKeystoreWrapOffset,
        VaultLayout.EnvelopeKeystoreWrapSize,
        VaultLayout.EnvelopeAutoUnlockSaltOffset,
        VaultLayout.EnvelopeAutoUnlockNonceOffset,
        VaultLayout.EnvelopeAutoUnlockCiphertextOffset,
        VaultLayout.EnvelopeAutoUnlockTagOffset);

    public static VaultEnvelopeLayout Windows { get; } = new(
        VaultEnvelopeProfile.Windows,
        VaultLayout.WindowsEnvelopeManifestNonceOffset,
        VaultLayout.WindowsEnvelopeManifestCiphertextOffset,
        VaultLayout.WindowsEnvelopeManifestTagOffset,
        VaultLayout.WindowsEnvelopeCngWrapOffset,
        VaultLayout.WindowsEnvelopeCngWrapSize,
        VaultLayout.WindowsEnvelopeAutoUnlockSaltOffset,
        VaultLayout.WindowsEnvelopeAutoUnlockNonceOffset,
        VaultLayout.WindowsEnvelopeAutoUnlockCiphertextOffset,
        VaultLayout.WindowsEnvelopeAutoUnlockTagOffset);

    public static VaultEnvelopeLayout For(VaultEnvelopeProfile profile) => profile switch
    {
        VaultEnvelopeProfile.Standard => Standard,
        VaultEnvelopeProfile.Windows => Windows,
        _ => throw new ArgumentOutOfRangeException(nameof(profile), profile, "Unknown vault envelope profile."),
    };
}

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
    public const int MaxSlotBodySize = 10 * 1024 * 1024;
    // Big enough for the UI's randomized defaults (up to 20 bases x 16 slots x 10 MiB).
    public const long MaxTotalSize = 4L * 1024 * 1024 * 1024;

    // v4 encrypted manifest payload (64 bytes) stored inside the fixed outer
    // header envelope. No plaintext magic, version, layout fields, or flags are
    // visible at the start of the file.
    public const int ManifestSize = 64;
    public const int ManifestVersionOffset = 8;
    public const int ManifestBaseCountOffset = 12;
    public const int ManifestSlotsPerBaseOffset = 16;
    public const int ManifestSlotBodySizeOffset = 20;
    public const int ManifestFlagsOffset = 24;
    // Present only when VaultFlags.Argon2Custom is set; otherwise these
    // reserved manifest bytes stay random for compatibility/indistinguishability.
    public const int ManifestArgonMemoryOffset = 28;
    public const int ManifestArgonIterationsOffset = 32;
    public const int ManifestArgonParallelismOffset = 36;
    public const int ManifestVersion = 4;
    public static ReadOnlySpan<byte> ManifestMagic => "SNTVAULT"u8;

    // Random-looking outer header envelope at offset 0. All fields look like
    // random bytes without the corresponding key.
    public const int HeaderEnvelopeSize = 512;
    public const int HeaderKeySize = 32;
    public const int RecoveryKeySize = 32;
    public const int RecoverySaltSize = 16;
    public const int EnvelopeRecoverySaltOffset = 0;
    public const int EnvelopeRecoveryNonceOffset = 16;
    public const int EnvelopeRecoveryCiphertextOffset = 28;
    public const int EnvelopeRecoveryTagOffset = 60;
    public const int EnvelopeKeystoreWrapOffset = 76;
    public const int EnvelopeKeystoreWrapSize = 60;
    public const int EnvelopeHeaderNonceOffset = 136;
    public const int EnvelopeHeaderCiphertextOffset = 148;
    public const int EnvelopeHeaderTagOffset = 212;
    // Optional convenience auto-unlock wrap (opt-in, app-private local key).
    public const int EnvelopeAutoUnlockSaltOffset = 228;
    public const int EnvelopeAutoUnlockNonceOffset = 244;
    public const int EnvelopeAutoUnlockCiphertextOffset = 256;
    public const int EnvelopeAutoUnlockTagOffset = 288;
    public const int EnvelopeAutoUnlockWrapSize = 16 + 12 + 32 + 16;

    // Windows profile (.sntw) envelope re-layout (also 512 bytes total):
    // [Recovery 76][Manifest 92][AutoUnlock 76][CNG wrap 268]
    // Manifest: nonce 12 + ciphertext 64 + tag 16 = 92.
    // Auto-unlock: salt 16 + nonce 12 + ciphertext 32 + tag 16 = 76.
    // CNG wrap slot: version 1 + provider 1 + token 10 + RSA-2048 OAEP
    // ciphertext 256 = 268 bytes. The TPM/CNG private key itself stays
    // non-exportable in the platform key store; only the wrapped header key
    // and metadata live inside the container.
    public const int WindowsEnvelopeManifestNonceOffset = EnvelopeKeystoreWrapOffset;
    public const int WindowsEnvelopeManifestCiphertextOffset = WindowsEnvelopeManifestNonceOffset + AesNonceSize;
    public const int WindowsEnvelopeManifestTagOffset = WindowsEnvelopeManifestCiphertextOffset + ManifestSize;
    public const int WindowsEnvelopeAutoUnlockSaltOffset = WindowsEnvelopeManifestTagOffset + AesTagSize;
    public const int WindowsEnvelopeAutoUnlockNonceOffset = WindowsEnvelopeAutoUnlockSaltOffset + RecoverySaltSize;
    public const int WindowsEnvelopeAutoUnlockCiphertextOffset = WindowsEnvelopeAutoUnlockNonceOffset + AesNonceSize;
    public const int WindowsEnvelopeAutoUnlockTagOffset = WindowsEnvelopeAutoUnlockCiphertextOffset + HeaderKeySize;
    public const int WindowsEnvelopeCngWrapOffset = WindowsEnvelopeAutoUnlockTagOffset + AesTagSize;
    public const int WindowsEnvelopeCngWrapSize = HeaderEnvelopeSize - WindowsEnvelopeCngWrapOffset;
    public const int WindowsCngWrapVersionOffset = 0;
    public const int WindowsCngWrapProviderOffset = 1;
    public const int WindowsCngWrapTokenOffset = 2;
    public const int WindowsCngWrapTokenSize = 10;
    public const int WindowsCngWrapCiphertextOffset = WindowsCngWrapTokenOffset + WindowsCngWrapTokenSize;
    public const int WindowsCngWrapCiphertextSize = 256;
    public const byte WindowsCngWrapVersion = 1;

    public const string StandardFileExtension = ".snt";
    public const string WindowsFileExtension = ".sntw";

    // Fixed write-ahead journal immediately after the header envelope. The
    // journal metadata is encrypted with the header key; idle journal bytes are
    // indistinguishable from random.
    public const int JournalHeaderSize = 128;
    public const int JournalVersion = 2;
    public const int JournalOffset = HeaderEnvelopeSize;
    public const int JournalMetadataSize = 64;
    public const int JournalNonceOffset = 0;
    public const int JournalCiphertextOffset = 12;
    public const int JournalTagOffset = 76;
    public const int JournalMetaVersionOffset = 0;
    public const int JournalMetaTypeOffset = 4;
    public const int JournalMetaBaseIndexOffset = 8;
    public const int JournalMetaSlotIndexOffset = 12;
    public const int JournalMetaPayloadLengthOffset = 16;
    public const int JournalMetaPayloadHashOffset = 20;
    public const int JournalHashSize = 32;

    // ML-KEM-768: 1184-byte public key, 2400-byte private key encoding,
    // 1088-byte ciphertext, 32-byte secret. ML-KEM-1024: 1568-byte public key,
    // 3168-byte private key encoding, 1568-byte ciphertext. Both fit in the
    // fixed Base header. On disk each base header is AEAD-encrypted with a key
    // derived from the vault header key.
    public const int BaseHeaderSize = 8192;
    public const int BaseHeaderRecordSize = BaseHeaderSize + AesNonceSize + AesTagSize;

    public const int MlKem768PublicKeySize = 1184;
    public const int MlKem768PrivateKeySize = 2400;
    public const int MlKem768EncapsulationSize = 1088;
    public const int MlKem1024PublicKeySize = 1568;
    public const int MlKem1024PrivateKeySize = 3168;
    public const int MlKem1024EncapsulationSize = 1568;

    // Fixed Slot header overhead beyond the KEM encapsulation: meta nonce 12 +
    // encrypted meta 32 + meta tag 16 + body nonce 12 + body tag 16 + random
    // padding 104 = 192 bytes. The 768 default yields 1280; 1024 yields 1760.
    public const int SlotHeaderOverhead = 192;
    public const int SlotHeaderSize = MlKem768EncapsulationSize + SlotHeaderOverhead;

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
    // Encrypted logical-to-physical slot permutation stored in the base header.
    // mapping[logicalSlot] = physicalSlot; one byte per slot (max 128).
    public const int B_SlotMapVersion = 6204;
    public const int B_SlotMapping = 6208;
    public const int SlotMapVersion = 1;

    // Slot header offsets for the default ML-KEM-768 layout. For ML-KEM-1024
    // vaults use the corresponding VaultConfig slot layout properties.
    public const int S_Encapsulation = 0;
    public const int S_MetaNonce = MlKem768EncapsulationSize;
    public const int S_MetaCiphertext = S_MetaNonce + AesNonceSize;
    public const int S_BodyNonce = S_MetaCiphertext + SlotMetaSize + AesTagSize;
    public const int S_BodyTag = S_BodyNonce + AesNonceSize;

    public const int EncapsulationSize = MlKem768EncapsulationSize;
    public const int SlotMetaSize = 32;
    public const int MaxPublicKeySize = 2048;
    public const int MaxPrivateKeySize = 4096;
    public const int AesKeySize = 32;
    public const int AesNonceSize = 12;
    public const int AesTagSize = 16;

    public const int MinArgonMemoryKib = 8 * 1024;
    public const int MaxArgonMemoryKib = 256 * 1024;
    public const int MinArgonIterations = 1;
    public const int MaxArgonIterations = 10;
    public const int MinArgonParallelism = 1;
    public const int MaxArgonParallelism = 16;

    public const int DefaultArgonMemoryKib = 32 * 1024;
    public const int DefaultArgonIterations = 3;
    public const int DefaultArgonParallelism = 4;
}

/// <summary>
/// Type of encrypted write-ahead journal transaction.
/// </summary>
public enum JournalTransactionType : uint
{
    SlotWrite = 1,
    BaseActivation = 2,
    ManifestFlags = 3,
}
