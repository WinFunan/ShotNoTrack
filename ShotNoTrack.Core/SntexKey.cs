// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Security.Cryptography;

namespace ShotNoTrack.Core;

/// <summary>
/// One-time 256-bit exchange key for <c>.sntex</c> files. The key is generated
/// per export, shown to the user as grouped uppercase hex, and must be passed
/// out-of-band to the importer. It is never stored inside the exchange file.
/// </summary>
public static class SntexKey
{
    public const int KeySize = VaultLayout.AesKeySize;

    public static string Generate()
    {
        var key = new PinnedByteBuffer(KeySize);
        try
        {
            RandomNumberGenerator.Fill(key.AsSpan());
            return Format(key.AsReadOnlySpan());
        }
        finally
        {
            key.Dispose();
        }
    }

    public static string Format(ReadOnlySpan<byte> key)
    {
        if (key.Length != KeySize)
        {
            throw new ArgumentException("Exchange key must be 32 bytes.", nameof(key));
        }

        const string HexAlphabet = "0123456789ABCDEF";
        var builder = new System.Text.StringBuilder(KeySize * 2 + (KeySize * 2 / 4) - 1);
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

    public static bool TryParse(ReadOnlySpan<char> text, Span<byte> key)
    {
        if (key.Length < KeySize)
        {
            throw new ArgumentException("Destination buffer must be at least 32 bytes.", nameof(key));
        }

        Span<byte> parsed = stackalloc byte[KeySize];
        try
        {
            var nibbleIndex = 0;
            var high = 0;
            foreach (var c in text)
            {
                if (c == '-' || char.IsWhiteSpace(c))
                {
                    continue;
                }

                if (nibbleIndex >= KeySize * 2 || !TryParseHexNibble(c, out var value))
                {
                    return false;
                }

                if ((nibbleIndex & 1) == 0)
                {
                    high = value;
                }
                else
                {
                    parsed[nibbleIndex / 2] = (byte)((high << 4) | value);
                }

                nibbleIndex++;
            }

            if (nibbleIndex != KeySize * 2)
            {
                return false;
            }

            parsed.CopyTo(key);
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(parsed);
        }
    }

    public static bool TryParse(string? text, out byte[] key)
    {
        key = Array.Empty<byte>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        Span<byte> parsed = stackalloc byte[KeySize];
        try
        {
            if (!TryParse(text.AsSpan(), parsed))
            {
                return false;
            }

            key = parsed.ToArray();
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(parsed);
        }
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
