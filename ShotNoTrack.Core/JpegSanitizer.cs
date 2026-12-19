// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
namespace ShotNoTrack.Core;

/// <summary>
/// Rebuilds a JPEG while dropping metadata segments that can identify the
/// device, capture time, or location. All APPn and COM segments are removed
/// (EXIF, XMP, ICC, IPTC/Photoshop, maker notes, embedded thumbnails, etc.),
/// trailing bytes after EOI are discarded, and a minimal EXIF segment carrying
/// only the orientation tag is re-emitted when needed for correct display.
/// </summary>
public static class JpegSanitizer
{
    // SOI + canonical JFIF APP0 (version 1.1, 1x1 density, no thumbnail).
    private static readonly byte[] JfifApp0 =
    [
        0xFF, 0xE0, 0x00, 0x10,
        (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00,
        0x01, 0x01, 0x00,
        0x00, 0x01, 0x00, 0x01, 0x00, 0x00,
    ];

    /// <summary>
    /// Returns a sanitized copy of <paramref name="jpeg"/>. The input buffer is
    /// not modified. Throws <see cref="InvalidDataException"/> when the input
    /// is not a structurally valid JPEG; callers must not fall back to storing
    /// an unsanitized original on failure.
    /// </summary>
    public static byte[] Sanitize(ReadOnlySpan<byte> jpeg)
    {
        if (jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8)
        {
            throw new InvalidDataException("Input is not a JPEG.");
        }

        var orientation = FindExifOrientation(jpeg);
        using var output = new MemoryStream(jpeg.Length + 64);
        output.WriteByte(0xFF);
        output.WriteByte(0xD8);
        output.Write(JfifApp0);
        if (orientation is >= 2 and <= 8)
        {
            output.Write(BuildOrientationExifSegment(orientation));
        }

        var position = 2;
        var sawSos = false;
        var sawEoi = false;
        while (position < jpeg.Length)
        {
            if (jpeg[position] != 0xFF)
            {
                throw new InvalidDataException("Expected a JPEG marker.");
            }

            while (position < jpeg.Length && jpeg[position] == 0xFF)
            {
                position++;
            }

            if (position >= jpeg.Length)
            {
                throw new InvalidDataException("Truncated JPEG marker.");
            }

            var marker = jpeg[position++];
            if (marker == 0x00)
            {
                throw new InvalidDataException("Unexpected stuffed byte outside JPEG scan data.");
            }

            if (marker == 0xD9)
            {
                output.WriteByte(0xFF);
                output.WriteByte(0xD9);
                sawEoi = true;
                // Deliberately drop anything appended after EOI (for example
                // motion-photo video, XMP, or extra metadata).
                break;
            }

            if (marker == 0xD8)
            {
                throw new InvalidDataException("Duplicate JPEG SOI marker.");
            }

            if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
            {
                if (marker == 0x01)
                {
                    output.WriteByte(0xFF);
                    output.WriteByte(marker);
                }

                continue;
            }

            if (position + 2 > jpeg.Length)
            {
                throw new InvalidDataException("Truncated JPEG segment length.");
            }

            var segmentLength = (jpeg[position] << 8) | jpeg[position + 1];
            if (segmentLength < 2 || position + segmentLength > jpeg.Length)
            {
                throw new InvalidDataException("Invalid JPEG segment length.");
            }

            var next = position + segmentLength;
            var payload = jpeg.Slice(position + 2, segmentLength - 2);
            if ((marker >= 0xE0 && marker <= 0xEF) || marker == 0xFE)
            {
                // Drop APPn (EXIF/XMP/ICC/IPTC/etc.) and COM comments.
                position = next;
                continue;
            }

            output.WriteByte(0xFF);
            output.WriteByte(marker);
            output.WriteByte((byte)(segmentLength >> 8));
            output.WriteByte((byte)segmentLength);
            output.Write(payload);
            position = next;

            if (marker == 0xDA)
            {
                sawSos = true;
                // Copy entropy-coded scan data byte-for-byte, including byte
                // stuffing (FF 00) and restart markers (FF D0..D7), stopping
                // before the next non-stuffed marker.
                while (position < jpeg.Length)
                {
                    var current = jpeg[position];
                    if (current != 0xFF)
                    {
                        output.WriteByte(current);
                        position++;
                        continue;
                    }

                    if (position + 1 >= jpeg.Length)
                    {
                        throw new InvalidDataException("Truncated JPEG scan data.");
                    }

                    var nextByte = jpeg[position + 1];
                    if (nextByte == 0x00 || (nextByte >= 0xD0 && nextByte <= 0xD7))
                    {
                        output.WriteByte(0xFF);
                        output.WriteByte(nextByte);
                        position += 2;
                        continue;
                    }

                    break;
                }
            }
        }

        if (!sawSos || !sawEoi)
        {
            throw new InvalidDataException("JPEG is missing scan data or EOI.");
        }

        return output.ToArray();
    }

    private static byte[] BuildOrientationExifSegment(int orientation)
    {
        // APP1 length 34: "Exif\0\0" + little-endian TIFF with one IFD0 entry
        // (Orientation tag 0x0112, type SHORT, count 1) and no thumbnail/IFD1.
        return
        [
            0xFF, 0xE1, 0x00, 0x22,
            (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0x00, 0x00,
            0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00,
            0x01, 0x00,
            0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00,
            (byte)orientation, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
        ];
    }

    private static int FindExifOrientation(ReadOnlySpan<byte> jpeg)
    {
        var position = 2;
        while (position + 1 < jpeg.Length)
        {
            if (jpeg[position] != 0xFF)
            {
                return 0;
            }

            while (position < jpeg.Length && jpeg[position] == 0xFF)
            {
                position++;
            }

            if (position >= jpeg.Length)
            {
                return 0;
            }

            var marker = jpeg[position++];
            if (marker == 0xD9 || marker == 0xDA || marker == 0xD8)
            {
                return 0;
            }

            if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
            {
                continue;
            }

            if (position + 2 > jpeg.Length)
            {
                return 0;
            }

            var segmentLength = (jpeg[position] << 8) | jpeg[position + 1];
            if (segmentLength < 2 || position + segmentLength > jpeg.Length)
            {
                return 0;
            }

            if (marker == 0xE1)
            {
                var orientation = TryReadExifOrientation(jpeg.Slice(position + 2, segmentLength - 2));
                if (orientation != 0)
                {
                    return orientation;
                }
            }

            position += segmentLength;
        }

        return 0;
    }

    private static int TryReadExifOrientation(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 14 ||
            payload[0] != (byte)'E' || payload[1] != (byte)'x' ||
            payload[2] != (byte)'i' || payload[3] != (byte)'f' ||
            payload[4] != 0 || payload[5] != 0)
        {
            return 0;
        }

        var tiff = payload[6..];
        if (tiff.Length < 8)
        {
            return 0;
        }

        bool littleEndian;
        if (tiff[0] == 0x49 && tiff[1] == 0x49)
        {
            littleEndian = true;
        }
        else if (tiff[0] == 0x4D && tiff[1] == 0x4D)
        {
            littleEndian = false;
        }
        else
        {
            return 0;
        }

        if (ReadUInt16(tiff, 2, littleEndian) != 42)
        {
            return 0;
        }

        var ifdOffset = ReadUInt32(tiff, 4, littleEndian);
        if (ifdOffset < 8 || ifdOffset > (uint)tiff.Length - 2)
        {
            return 0;
        }

        var ifd = (int)ifdOffset;
        var entryCount = ReadUInt16(tiff, ifd, littleEndian);
        if (entryCount == 0 || entryCount > 512)
        {
            return 0;
        }

        for (var i = 0; i < entryCount; i++)
        {
            var entryLong = (long)ifd + 2 + (long)i * 12;
            if (entryLong + 12 > tiff.Length)
            {
                return 0;
            }

            var entry = (int)entryLong;
            if (ReadUInt16(tiff, entry, littleEndian) != 0x0112)
            {
                continue;
            }

            var type = ReadUInt16(tiff, entry + 2, littleEndian);
            var count = ReadUInt32(tiff, entry + 4, littleEndian);
            if (type != 3 || count == 0)
            {
                return 0;
            }

            int value;
            if (count == 1)
            {
                value = ReadUInt16(tiff, entry + 8, littleEndian);
            }
            else
            {
                var valueOffset = ReadUInt32(tiff, entry + 8, littleEndian);
                if (valueOffset > (uint)tiff.Length - 2)
                {
                    return 0;
                }

                value = ReadUInt16(tiff, (int)valueOffset, littleEndian);
            }

            return value is >= 1 and <= 8 ? value : 0;
        }

        return 0;
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> data, int offset, bool littleEndian)
        => littleEndian
            ? (ushort)(data[offset] | (data[offset + 1] << 8))
            : (ushort)((data[offset] << 8) | data[offset + 1]);

    private static uint ReadUInt32(ReadOnlySpan<byte> data, int offset, bool littleEndian)
        => littleEndian
            ? (uint)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24))
            : (uint)((data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3]);
}
