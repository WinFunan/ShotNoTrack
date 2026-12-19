// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Security.Cryptography;
using Konscious.Security.Cryptography;

namespace ShotNoTrack.Core;

internal static class VaultCrypto
{
    public static byte[] DeriveKey(
        ReadOnlySpan<byte> passwordUtf8,
        byte[] salt,
        int memoryKib,
        int iterations,
        int parallelism)
    {
        using var passwordBuffer = new PinnedByteBuffer(passwordUtf8.Length);
        passwordUtf8.CopyTo(passwordBuffer.AsSpan());
        return DeriveKey(passwordBuffer, salt, memoryKib, iterations, parallelism);
    }

    public static byte[] DeriveKey(
        ReadOnlySpan<char> password,
        byte[] salt,
        int memoryKib,
        int iterations,
        int parallelism)
    {
        using var passwordBuffer = SecureEncoding.EncodeUtf8(password);
        return DeriveKey(passwordBuffer, salt, memoryKib, iterations, parallelism);
    }

    private static byte[] DeriveKey(
        PinnedByteBuffer passwordBuffer,
        byte[] salt,
        int memoryKib,
        int iterations,
        int parallelism)
    {
        // Konscious takes byte[]; the pinned buffer avoids an extra ordinary
        // heap allocation and is zeroed when disposed by the caller's using.
        using var argon2 = new Argon2id(passwordBuffer.PinnedArray)
        {
            Salt = salt,
            MemorySize = memoryKib,
            Iterations = iterations,
            DegreeOfParallelism = parallelism,
        };
        return argon2.GetBytes(VaultLayout.AesKeySize);
    }

    public static void Encrypt(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> plaintext,
        Span<byte> ciphertext,
        Span<byte> tag,
        ReadOnlySpan<byte> associatedData = default)
    {
        using var aes = new AesGcm(key, VaultLayout.AesTagSize);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, associatedData);
    }

    public static void Decrypt(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> ciphertext,
        ReadOnlySpan<byte> tag,
        Span<byte> plaintext,
        ReadOnlySpan<byte> associatedData = default)
    {
        if (plaintext.Length != ciphertext.Length)
        {
            throw new ArgumentException("Plaintext length must match ciphertext length.", nameof(plaintext));
        }

        using var aes = new AesGcm(key, VaultLayout.AesTagSize);
        aes.Decrypt(nonce, ciphertext, tag, plaintext, associatedData);
    }

    public static byte[] Decrypt(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> ciphertext,
        ReadOnlySpan<byte> tag,
        ReadOnlySpan<byte> associatedData = default)
    {
        var plaintext = new byte[ciphertext.Length];
        try
        {
            Decrypt(key, nonce, ciphertext, tag, plaintext, associatedData);
            return plaintext;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw;
        }
    }
}
