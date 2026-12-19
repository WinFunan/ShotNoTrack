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

        const string HexAlphabet = "0123456789ABCDEF";
        var builder = new StringBuilder(KeySize * 2 + (KeySize * 2 / 4) - 1);
        for (var i = 0; i < key.Length; i++)
        {
            if (i > 0 && i % 2 == 0)
            {
                builder.Append('-');
            }

            builder.Append(HexAlphabet[key[i] >> 4]);
            builder.Append(HexAlphabet[key[i] & 0x0F]);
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

            if (length >= cleaned.Length || !TryParseHexNibble(c, out _))
            {
                return false;
            }

            cleaned[length++] = c;
        }

        if (length != cleaned.Length)
        {
            return false;
        }

        var parsed = new byte[KeySize];
        for (var i = 0; i < parsed.Length; i++)
        {
            if (!TryParseHexNibble(cleaned[i * 2], out var high) ||
                !TryParseHexNibble(cleaned[i * 2 + 1], out var low))
            {
                return false;
            }

            parsed[i] = (byte)((high << 4) | low);
        }

        key = parsed;
        return true;
    }

    private static bool TryParseHexNibble(char c, out int value)
    {
        if (c is >= '0' and <= '9')
        {
            value = c - '0';
            return true;
        }

        if (c is >= 'A' and <= 'F')
        {
            value = c - 'A' + 10;
            return true;
        }

        if (c is >= 'a' and <= 'f')
        {
            value = c - 'a' + 10;
            return true;
        }

        value = 0;
        return false;
    }
}
