// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Buffers.Binary;
using System.Text;
using ShotNoTrack.Core;

namespace ShotNoTrack.Core.Tests;

public sealed class JpegSanitizerTests
{
    private static readonly byte[] CanonicalApp0 =
    [
        0xFF, 0xE0, 0x00, 0x10,
        (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00,
        0x01, 0x01, 0x00,
        0x00, 0x01, 0x00, 0x01, 0x00, 0x00,
    ];

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(6, false)]
    [InlineData(8, true)]
    public void Sanitize_DropsMetadata_AndKeepsOnlyOrientation(int orientation, bool bigEndian)
    {
        var original = BuildJpeg(orientation, bigEndian);
        var sanitized = JpegSanitizer.Sanitize(original);

        Assert.Equal(0xFF, sanitized[0]);
        Assert.Equal(0xD8, sanitized[1]);
        Assert.Equal(CanonicalApp0, sanitized[2..20]);

        // Canonical JFIF is followed by our 36-byte minimal EXIF APP1.
        Assert.Equal(new byte[] { 0xFF, 0xE1, 0x00, 0x22 }, sanitized[20..24]);
        Assert.Equal(
            new byte[] { (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0x00, 0x00 },
            sanitized[24..30]);
        // Minimal EXIF segment is 36 bytes; structural data resumes after it.
        Assert.Equal((byte)orientation, sanitized[20 + 28]);
        Assert.Equal(0xFF, sanitized[20 + 36]);
        Assert.Equal(0xDB, sanitized[20 + 36 + 1]);

        var text = Encoding.ASCII.GetString(sanitized);
        Assert.DoesNotContain("LEAK_MAKE", text);
        Assert.DoesNotContain("LEAK_MODEL", text);
        Assert.DoesNotContain("2026:12:19", text);
        Assert.DoesNotContain("XMP_SECRET", text);
        Assert.DoesNotContain("SECRET_ICC", text);
        Assert.DoesNotContain("SECRET_IPTC", text);
        Assert.DoesNotContain("SECRET_COMMENT", text);
        Assert.DoesNotContain("OLDTHUMB", text);
        Assert.DoesNotContain("TRAILING_SECRET", text);

        // SOS header + entropy scan + EOI must be byte-identical; trailing data
        // after EOI is intentionally dropped.
        var originalSos = IndexOfMarker(original, 0xDA);
        var originalEoi = IndexOfMarker(original, 0xD9);
        var sanitizedSos = IndexOfMarker(sanitized, 0xDA);
        Assert.Equal(
            original[originalSos..(originalEoi + 2)],
            sanitized[sanitizedSos..]);

        // Sanitizing an already-sanitized JPEG is a fixed point.
        Assert.Equal(sanitized, JpegSanitizer.Sanitize(sanitized));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(null)]
    public void Sanitize_OmitsExif_WhenOrientationIsDefaultOrMissing(int? orientation)
    {
        var sanitized = JpegSanitizer.Sanitize(BuildJpeg(orientation));

        Assert.Equal(CanonicalApp0, sanitized[2..20]);
        // First structural segment after our canonical JFIF is the DQT (FF DB).
        Assert.Equal(0xFF, sanitized[20]);
        Assert.Equal(0xDB, sanitized[21]);
        Assert.DoesNotContain("Exif", Encoding.ASCII.GetString(sanitized));
        Assert.Equal(sanitized, JpegSanitizer.Sanitize(sanitized));
    }

    [Fact]
    public void Sanitize_WithoutExif_StillDropsXmpAndOtherMetadata()
    {
        var sanitized = JpegSanitizer.Sanitize(BuildJpeg(includeExif: false));
        var text = Encoding.ASCII.GetString(sanitized);

        Assert.Equal(CanonicalApp0, sanitized[2..20]);
        Assert.Equal(0xDB, sanitized[21]);
        Assert.DoesNotContain("XMP_SECRET", text);
        Assert.DoesNotContain("SECRET_ICC", text);
        Assert.DoesNotContain("SECRET_IPTC", text);
        Assert.DoesNotContain("SECRET_COMMENT", text);
    }

    [Fact]
    public void Sanitize_PreservesMultipleProgressiveScans()
    {
        var original = BuildProgressiveJpeg();
        var sanitized = JpegSanitizer.Sanitize(original);
        var text = Encoding.ASCII.GetString(sanitized);

        Assert.DoesNotContain("LEAK_MAKE", text);
        Assert.DoesNotContain("TRAILING_PROGRESSIVE", text);
        var originalSos = IndexOfMarker(original, 0xDA);
        var originalEoi = IndexOfMarker(original, 0xD9);
        var sanitizedSos = IndexOfMarker(sanitized, 0xDA);
        Assert.Equal(
            original[originalSos..(originalEoi + 2)],
            sanitized[sanitizedSos..]);
        Assert.Contains((byte)0xD1, sanitized); // RST1 in second scan preserved
    }

    [Fact]
    public void Sanitize_RejectsMalformedInput()
    {
        Assert.Throws<InvalidDataException>(() =>
        {
            _ = JpegSanitizer.Sanitize(Array.Empty<byte>());
        });
        Assert.Throws<InvalidDataException>(() =>
        {
            _ = JpegSanitizer.Sanitize(new byte[] { 0x89, 0x50, 0x4E, 0x47 });
        });
        Assert.Throws<InvalidDataException>(() =>
        {
            _ = JpegSanitizer.Sanitize(new byte[]
            {
                0xFF, 0xD8, 0xFF, 0xE1, 0x00, 0x10, 0x45,
            });
        });
        Assert.Throws<InvalidDataException>(() =>
        {
            _ = JpegSanitizer.Sanitize(new byte[]
            {
                0xFF, 0xD8, 0xFF, 0xDB, 0x00, 0x01, 0x00,
            });
        });
        Assert.Throws<InvalidDataException>(() =>
        {
            _ = JpegSanitizer.Sanitize(new byte[]
            {
                0xFF, 0xD8,
                0xFF, 0xDA, 0x00, 0x08, 0x00, 0x01, 0x02, 0x03, 0x04, 0x05,
                0x11, 0x22,
            });
        });
        Assert.Throws<InvalidDataException>(() =>
        {
            _ = JpegSanitizer.Sanitize(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 });
        });
    }

    [Fact]
    public void Fuzz_Sanitize_RandomAndMutatedInputs_OnlyThrowsInvalidData_AndIsIdempotent()
    {
        var random = new Random(0x4A504547);
        var seed = BuildJpeg(6);
        var progressive = BuildProgressiveJpeg();
        var iterations = FuzzSettings.Iterations(3000);
        for (var i = 0; i < iterations; i++)
        {
            byte[] input;
            switch (i % 5)
            {
                case 0:
                    input = new byte[random.Next(0, 256)];
                    random.NextBytes(input);
                    break;
                case 1:
                    input = Mutate(seed, random);
                    break;
                case 2:
                    input = seed.AsSpan(0, random.Next(0, seed.Length)).ToArray();
                    break;
                case 3:
                    input = Mutate(progressive, random);
                    break;
                default:
                {
                    var body = new byte[random.Next(0, 128)];
                    random.NextBytes(body);
                    input = new byte[body.Length + 2];
                    input[0] = 0xFF;
                    input[1] = 0xD8;
                    body.CopyTo(input, 2);
                    break;
                }
            }

            try
            {
                var sanitized = JpegSanitizer.Sanitize(input);
                Assert.True(sanitized.Length >= 2 + CanonicalApp0.Length);
                Assert.Equal(0xFF, sanitized[0]);
                Assert.Equal(0xD8, sanitized[1]);
                Assert.Equal(CanonicalApp0, sanitized[2..(2 + CanonicalApp0.Length)]);
                Assert.Equal(0xFF, sanitized[^2]);
                Assert.Equal(0xD9, sanitized[^1]);
                Assert.Equal(sanitized, JpegSanitizer.Sanitize(sanitized));
            }
            catch (InvalidDataException)
            {
                // Expected for malformed/truncated/random inputs.
            }
        }
    }

    private static byte[] Mutate(byte[] source, Random random)
    {
        var mutated = (byte[])source.Clone();
        var flips = random.Next(1, 8);
        for (var j = 0; j < flips; j++)
        {
            mutated[random.Next(mutated.Length)] ^= (byte)random.Next(1, 256);
        }

        if (random.Next(4) == 0)
        {
            Array.Resize(ref mutated, random.Next(0, mutated.Length));
        }

        return mutated;
    }

    private static byte[] BuildJpeg(
        int? orientation = 6,
        bool bigEndian = false,
        bool includeExif = true)
    {
        var bytes = new List<byte> { 0xFF, 0xD8 };

        // Old APP0 with a thumbnail that must be replaced by canonical JFIF.
        var oldApp0 = Encoding.ASCII.GetBytes("JFIF\0\u0001\u0001\u0000\u0000\u0001\u0000\u0001\u0001\u0001OLDTHUMB");
        bytes.AddRange(Segment(0xE0, oldApp0));
        if (includeExif)
        {
            bytes.AddRange(Segment(0xE1, BuildExifPayload(orientation, bigEndian)));
        }

        var xmp = Encoding.ASCII.GetBytes(
            "http://ns.adobe.com/xap/1.0/\0<x:xmpmeta>XMP_SECRET_LOCATION</x:xmpmeta>");
        bytes.AddRange(Segment(0xE1, xmp));
        bytes.AddRange(Segment(0xE2, Encoding.ASCII.GetBytes("ICC_PROFILE\0SECRET_ICC")));
        bytes.AddRange(Segment(0xED, Encoding.ASCII.GetBytes("Photoshop 3.0\0SECRET_IPTC")));
        bytes.AddRange(Segment(0xFE, Encoding.ASCII.GetBytes("SECRET_COMMENT make=LEAK")));

        bytes.AddRange(Segment(0xDB, BuildQuantizationTable()));
        bytes.AddRange(Segment(0xC0, new byte[]
        {
            0x08, 0x00, 0x48, 0x00, 0x80,
            0x01, 0x01, 0x11, 0x00,
            0x02, 0x11, 0x01,
            0x03, 0x11, 0x01,
        }));
        bytes.AddRange(Segment(0xC4, new byte[] { 0x00, 0x01, 0x02, 0x03 }));
        bytes.AddRange(Segment(0xDA, new byte[]
        {
            0x03, 0x01, 0x00, 0x02, 0x11, 0x03, 0x11, 0x00, 0x3F, 0x00,
        }));

        // Entropy data with byte stuffing (FF 00) and a restart marker (FF D0).
        bytes.AddRange(new byte[]
        {
            0x11, 0x22, 0xFF, 0x00, 0x33, 0xFF, 0xD0, 0x44, 0x55,
        });
        bytes.AddRange(new byte[] { 0xFF, 0xD9 });
        bytes.AddRange(Encoding.ASCII.GetBytes("TRAILING_SECRET_DATA"));
        return bytes.ToArray();
    }

    private static byte[] BuildProgressiveJpeg()
    {
        var bytes = new List<byte> { 0xFF, 0xD8 };
        bytes.AddRange(Segment(0xE1, BuildExifPayload(3, bigEndian: false)));
        bytes.AddRange(Segment(0xDB, BuildQuantizationTable()));
        bytes.AddRange(Segment(0xC2, new byte[]
        {
            0x08, 0x00, 0x48, 0x00, 0x80,
            0x01, 0x01, 0x11, 0x00,
        }));
        var sosPayload = new byte[]
        {
            0x01, 0x01, 0x00, 0x02, 0x11, 0x00, 0x3F, 0x00,
        };
        bytes.AddRange(Segment(0xDA, sosPayload));
        bytes.AddRange(new byte[] { 0x11, 0xFF, 0x00, 0x22 });
        bytes.AddRange(Segment(0xC4, new byte[] { 0x00, 0x01, 0x02, 0x03 }));
        bytes.AddRange(Segment(0xDA, sosPayload));
        bytes.AddRange(new byte[] { 0x33, 0xFF, 0xD1, 0x44 });
        bytes.AddRange(new byte[] { 0xFF, 0xD9 });
        bytes.AddRange(Encoding.ASCII.GetBytes("TRAILING_PROGRESSIVE"));
        return bytes.ToArray();
    }

    private static byte[] BuildExifPayload(int? orientation, bool bigEndian)
    {
        var littleEndian = !bigEndian;
        var make = Encoding.ASCII.GetBytes("LEAK_MAKE\0");
        var model = Encoding.ASCII.GetBytes("LEAK_MODEL\0");
        var dateTime = Encoding.ASCII.GetBytes("2026:12:19 12:34:56\0");
        var entryCount = orientation.HasValue ? 4 : 3;
        var ifdSize = 2 + entryCount * 12 + 4;
        var dataOffset = 8 + ifdSize;

        using var stream = new MemoryStream();
        stream.WriteByte(littleEndian ? (byte)'I' : (byte)'M');
        stream.WriteByte(littleEndian ? (byte)'I' : (byte)'M');
        WriteUInt16(stream, 42, littleEndian);
        WriteUInt32(stream, 8, littleEndian);
        WriteUInt16(stream, (ushort)entryCount, littleEndian);

        WriteAsciiEntry(stream, 0x010F, make.Length, dataOffset, littleEndian);
        dataOffset += make.Length;
        WriteAsciiEntry(stream, 0x0110, model.Length, dataOffset, littleEndian);
        dataOffset += model.Length;
        if (orientation.HasValue)
        {
            WriteUInt16(stream, 0x0112, littleEndian);
            WriteUInt16(stream, 3, littleEndian); // SHORT
            WriteUInt32(stream, 1, littleEndian);
            WriteUInt16(stream, (ushort)orientation.Value, littleEndian);
            stream.WriteByte(0);
            stream.WriteByte(0);
        }

        WriteAsciiEntry(stream, 0x0132, dateTime.Length, dataOffset, littleEndian);
        WriteUInt32(stream, 0, littleEndian); // next IFD offset
        stream.Write(make);
        stream.Write(model);
        stream.Write(dateTime);

        using var payload = new MemoryStream();
        payload.Write(new byte[] { (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0 });
        stream.Position = 0;
        stream.CopyTo(payload);
        return payload.ToArray();
    }

    private static void WriteAsciiEntry(
        Stream stream,
        ushort tag,
        int count,
        int dataOffset,
        bool littleEndian)
    {
        WriteUInt16(stream, tag, littleEndian);
        WriteUInt16(stream, 2, littleEndian); // ASCII
        WriteUInt32(stream, (uint)count, littleEndian);
        WriteUInt32(stream, (uint)dataOffset, littleEndian);
    }

    private static void WriteUInt16(Stream stream, int value, bool littleEndian)
    {
        Span<byte> buffer = stackalloc byte[2];
        if (littleEndian)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(buffer, (ushort)value);
        }
        else
        {
            BinaryPrimitives.WriteUInt16BigEndian(buffer, (ushort)value);
        }

        stream.Write(buffer);
    }

    private static void WriteUInt32(Stream stream, uint value, bool littleEndian)
    {
        Span<byte> buffer = stackalloc byte[4];
        if (littleEndian)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(buffer, value);
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(buffer, value);
        }

        stream.Write(buffer);
    }

    private static byte[] Segment(byte marker, byte[] payload)
    {
        var length = payload.Length + 2;
        if (length > ushort.MaxValue)
        {
            throw new InvalidOperationException("Test JPEG segment too large.");
        }

        var segment = new byte[payload.Length + 4];
        segment[0] = 0xFF;
        segment[1] = marker;
        segment[2] = (byte)(length >> 8);
        segment[3] = (byte)length;
        payload.CopyTo(segment, 4);
        return segment;
    }

    private static byte[] BuildQuantizationTable()
    {
        var table = new byte[65];
        table[0] = 0x00;
        for (var i = 1; i < table.Length; i++)
        {
            table[i] = (byte)i;
        }

        return table;
    }

    private static int IndexOfMarker(byte[] data, byte marker)
    {
        for (var i = 0; i + 1 < data.Length; i++)
        {
            if (data[i] == 0xFF && data[i + 1] == marker)
            {
                return i;
            }
        }

        throw new InvalidOperationException($"Marker FF {marker:X2} not found.");
    }
}
