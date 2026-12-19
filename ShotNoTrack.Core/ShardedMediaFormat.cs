// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Buffers.Binary;

namespace ShotNoTrack.Core;

/// <summary>
/// Plaintext layout of the media index payload. The payload itself is stored
/// in an ordinary AES-GCM encrypted slot (SlotMediaType.Index), so the index
/// and shard mapping are encrypted at rest.
/// </summary>
internal static class ShardedMediaFormat
{
    private static ReadOnlySpan<byte> Magic => "SNTSIDX1"u8;
    public const int Version = 1;

    // magic(8) + version(4) + mediaType(4) + totalLength(8) + chunkSize(4)
    // + shardCount(4) + indexSlot(4)
    public const int HeaderSize = 8 + 4 + 4 + 8 + 4 + 4 + 4;

    public static byte[] Build(
        SlotMediaType mediaType,
        long totalLength,
        int chunkSize,
        int indexSlot,
        IReadOnlyList<int> shardSlots)
    {
        var payload = new byte[checked(HeaderSize + shardSlots.Count * sizeof(int))];
        Magic.CopyTo(payload);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(8), Version);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(12), (uint)mediaType);
        BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(16), totalLength);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(24), chunkSize);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(28), shardSlots.Count);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(32), indexSlot);
        for (var i = 0; i < shardSlots.Count; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(
                payload.AsSpan(HeaderSize + i * sizeof(int)),
                shardSlots[i]);
        }

        return payload;
    }

    public static ParsedIndex Parse(
        ReadOnlySpan<byte> payload,
        int slotCount,
        int slotSize,
        int expectedIndexSlot)
    {
        if (payload.Length < HeaderSize)
        {
            throw new InvalidDataException("Media index is truncated.");
        }

        if (!payload[..Magic.Length].SequenceEqual(Magic))
        {
            throw new InvalidDataException("Slot does not contain a supported media index.");
        }

        var version = BinaryPrimitives.ReadInt32LittleEndian(payload[8..]);
        if (version != Version)
        {
            throw new InvalidDataException($"Unsupported media index version: {version}.");
        }

        var mediaType = (SlotMediaType)BinaryPrimitives.ReadUInt32LittleEndian(payload[12..]);
        if (mediaType is not (SlotMediaType.Photo or SlotMediaType.Video))
        {
            throw new InvalidDataException("Media index contains an unsupported media type.");
        }

        var totalLength = BinaryPrimitives.ReadInt64LittleEndian(payload[16..]);
        if (totalLength <= 0 ||
            totalLength > int.MaxValue ||
            totalLength > (long)slotCount * slotSize)
        {
            throw new InvalidDataException("Media index total length is invalid.");
        }

        var chunkSize = BinaryPrimitives.ReadInt32LittleEndian(payload[24..]);
        if (chunkSize != slotSize)
        {
            throw new InvalidDataException("Media index chunk size does not match this vault's slot size.");
        }

        var shardCount = BinaryPrimitives.ReadInt32LittleEndian(payload[28..]);
        if (shardCount <= 0 || shardCount > slotCount)
        {
            throw new InvalidDataException("Media index shard count is invalid.");
        }

        var indexSlot = BinaryPrimitives.ReadInt32LittleEndian(payload[32..]);
        if (indexSlot != expectedIndexSlot)
        {
            throw new InvalidDataException("Media index is stored in an unexpected slot.");
        }

        var expectedPayloadLength = HeaderSize + shardCount * sizeof(int);
        if (payload.Length != expectedPayloadLength)
        {
            throw new InvalidDataException("Media index length is invalid.");
        }

        var expectedShardCount = (int)((totalLength + slotSize - 1) / slotSize);
        if (shardCount != expectedShardCount)
        {
            throw new InvalidDataException("Media index shard count does not match total length.");
        }

        var shards = new int[shardCount];
        var seen = new bool[slotCount];
        for (var i = 0; i < shardCount; i++)
        {
            var slot = BinaryPrimitives.ReadInt32LittleEndian(
                payload.Slice(HeaderSize + i * sizeof(int), sizeof(int)));
            if (slot < 0 || slot >= slotCount || slot == expectedIndexSlot || seen[slot])
            {
                throw new InvalidDataException("Media index contains an invalid or duplicate shard slot.");
            }

            seen[slot] = true;
            shards[i] = slot;
        }

        var parsed = new ParsedIndex(mediaType, totalLength, shards);
        return parsed;
    }

    public readonly record struct ParsedIndex(
        SlotMediaType MediaType,
        long TotalLength,
        int[] ShardSlots);
}
