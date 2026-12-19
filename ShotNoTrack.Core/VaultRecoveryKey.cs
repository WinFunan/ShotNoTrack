// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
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

    /// <summary>
    /// Parses a recovery code directly from the caller's character span into
    /// <paramref name="key"/> without creating an intermediate immutable string
    /// or temporary character array. <paramref name="key"/> is only written on
    /// success; the temporary stack buffer is zeroed in all cases.
    /// </summary>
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
