// SPDX-License-Identifier: GPL-3.0-or-later
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Kems;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;

namespace ShotNoTrack.Core;

/// <summary>
/// Managed ML-KEM-768. BouncyCastle is used because .NET 10's built-in MLKem
/// is only available on Windows CNG and OpenSSL 3.5+; Android/iOS/macOS are
/// not supported by the framework implementation.
/// </summary>
internal static class MlKem
{
    public static MLKemParameters Parameters => MLKemParameters.ml_kem_768;

    public static (byte[] PublicKey, byte[] PrivateKey) GenerateKeyPair()
    {
        var generator = new MLKemKeyPairGenerator();
        generator.Init(new MLKemKeyGenerationParameters(new SecureRandom(), Parameters));
        var pair = generator.GenerateKeyPair();
        return (
            ((MLKemPublicKeyParameters)pair.Public).GetEncoded(),
            ((MLKemPrivateKeyParameters)pair.Private).GetEncoded());
    }

    public static MLKemPrivateKeyParameters ImportPrivateKey(byte[] encodedPrivateKey)
        => MLKemPrivateKeyParameters.FromEncoding(Parameters, encodedPrivateKey);

    public static (byte[] Encapsulation, byte[] Secret) Encapsulate(byte[] encodedPublicKey)
    {
        var publicKey = MLKemPublicKeyParameters.FromEncoding(Parameters, encodedPublicKey);
        var encapsulator = new MLKemEncapsulator(Parameters);
        encapsulator.Init(publicKey);

        var encapsulation = new byte[encapsulator.EncapsulationLength];
        var secret = new byte[encapsulator.SecretLength];
        encapsulator.Encapsulate(encapsulation, secret);
        return (encapsulation, secret);
    }

    public static byte[] Decapsulate(MLKemPrivateKeyParameters privateKey, ReadOnlySpan<byte> encapsulation)
    {
        var decapsulator = new MLKemDecapsulator(Parameters);
        decapsulator.Init(privateKey);

        var secret = new byte[decapsulator.SecretLength];
        decapsulator.Decapsulate(encapsulation, secret);
        return secret;
    }
}
