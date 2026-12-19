// SPDX-License-Identifier: GPL-3.0-or-later
using System.Security.Cryptography;
using System.Text;

namespace ShotNoTrack.Core;

/// <summary>
/// 256-bit external recovery key for the encrypted vault header. The code is
/// formatted as uppercase hex groups and must be stored outside the app.
/// </summary>
public static class VaultRecoveryKey
{
    public const int KeySize = VaultLayout.RecoveryKeySize;

    public static string Generate()
    {
        var key = RandomNumberGenerator.GetBytes(KeySize);
        try
        {
            return Format(key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public static string Format(ReadOnlySpan<byte> key)
    {
        if (key.Length != KeySize)
        {
            throw new ArgumentException("Recovery key must be 32 bytes.", nameof(key));
        }

        var hex = Convert.ToHexString(key);
        var builder = new StringBuilder(hex.Length + hex.Length / 4);
        for (var i = 0; i < hex.Length; i += 4)
        {
            if (i > 0)
            {
                builder.Append('-');
            }

            builder.Append(hex, i, 4);
        }

        return builder.ToString();
    }

    public static bool TryParse(string? text, out byte[] key)
    {
        key = Array.Empty<byte>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var cleaned = new char[KeySize * 2];
        var length = 0;
        foreach (var c in text)
        {
            if (c == '-' || char.IsWhiteSpace(c))
            {
                continue;
            }

            if (length >= cleaned.Length || !Uri.IsHexDigit(c))
            {
                return false;
            }

            cleaned[length++] = c;
        }

        if (length != cleaned.Length)
        {
            return false;
        }

        key = Convert.FromHexString(new string(cleaned));
        return true;
    }
}
