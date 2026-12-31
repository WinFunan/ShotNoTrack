// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Reflection;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Kems;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;

namespace ShotNoTrack.Core;

/// <summary>
/// Managed ML-KEM-768 (default) or ML-KEM-1024 (vault-wide creation-time
/// option). BouncyCastle is used because .NET 10's built-in MLKem is only
/// available on Windows CNG and OpenSSL 3.5+; Android/iOS/macOS are not
/// supported by the framework implementation.
/// </summary>
internal static class MlKem
{
    private static readonly FieldInfo? PrivateSeedField = typeof(MLKemPrivateKeyParameters)
        .GetField("m_seed", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? PrivateEncodingField = typeof(MLKemPrivateKeyParameters)
        .GetField("m_encoding", BindingFlags.Instance | BindingFlags.NonPublic);

    public static MLKemParameters GetParameters(bool useMlKem1024)
        => useMlKem1024 ? MLKemParameters.ml_kem_1024 : MLKemParameters.ml_kem_768;

    public static (byte[] PublicKey, byte[] PrivateKey) GenerateKeyPair(bool useMlKem1024)
    {
        var parameters = GetParameters(useMlKem1024);
        var generator = new MLKemKeyPairGenerator();
        generator.Init(new MLKemKeyGenerationParameters(new SecureRandom(), parameters));
        var pair = generator.GenerateKeyPair();
        return (
            ((MLKemPublicKeyParameters)pair.Public).GetEncoded(),
            ((MLKemPrivateKeyParameters)pair.Private).GetEncoded());
    }

    public static MLKemPrivateKeyParameters ImportPrivateKey(byte[] encodedPrivateKey, bool useMlKem1024)
        => MLKemPrivateKeyParameters.FromEncoding(GetParameters(useMlKem1024), encodedPrivateKey);

    public static (byte[] Encapsulation, byte[] Secret) Encapsulate(
        byte[] encodedPublicKey,
        bool useMlKem1024)
    {
        var parameters = GetParameters(useMlKem1024);
        var publicKey = MLKemPublicKeyParameters.FromEncoding(parameters, encodedPublicKey);
        var encapsulator = new MLKemEncapsulator(parameters);
        encapsulator.Init(publicKey);

        var encapsulation = new byte[encapsulator.EncapsulationLength];
        var secret = new byte[encapsulator.SecretLength];
        encapsulator.Encapsulate(encapsulation, secret);
        return (encapsulation, secret);
    }

    public static byte[] Decapsulate(
        MLKemPrivateKeyParameters privateKey,
        ReadOnlySpan<byte> encapsulation,
        bool useMlKem1024)
    {
        var decapsulator = new MLKemDecapsulator(GetParameters(useMlKem1024));
        decapsulator.Init(privateKey);

        var secret = new byte[decapsulator.SecretLength];
        decapsulator.Decapsulate(encapsulation, secret);
        return secret;
    }

    /// <summary>
    /// Best-effort wipe of the private key material held by the pinned
    /// BouncyCastle 2.7.0 key object (m_seed / m_encoding). The package version
    /// is centrally pinned; if its internals change, the reflection lookup
    /// simply finds no fields and the object is still released with the session.
    /// </summary>
    public static void DestroyPrivateKeyMaterial(MLKemPrivateKeyParameters privateKey)
    {
        if (PrivateSeedField?.GetValue(privateKey) is byte[] seed)
        {
            CryptographicOperations.ZeroMemory(seed);
        }

        if (PrivateEncodingField?.GetValue(privateKey) is byte[] encoding)
        {
            CryptographicOperations.ZeroMemory(encoding);
        }
    }
}
