// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace ShotNoTrack.Core;

/// <summary>
/// Fixed-size pinned managed byte buffer for short-lived secrets (keys,
/// encoded passwords, recovery material). Pinning avoids extra GC compaction
/// copies; Dispose/clear overwrite the bytes with zeros. Managed memory cannot
/// be guaranteed to resist a privileged memory dump or swap, so this reduces
/// exposure rather than making it forensically impossible.
/// </summary>
public sealed class PinnedByteBuffer : IDisposable
{
    private byte[]? _buffer;

    public PinnedByteBuffer(int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        _buffer = GC.AllocateArray<byte>(length, pinned: true);
    }

    ~PinnedByteBuffer()
    {
        ClearAndRelease();
    }

    public int Length => _buffer?.Length ?? 0;

    public bool IsDisposed => _buffer is null;

    internal byte[] PinnedArray => _buffer ?? throw new ObjectDisposedException(nameof(PinnedByteBuffer));

    public Span<byte> AsSpan() => GetBuffer();

    public ReadOnlySpan<byte> AsReadOnlySpan() => GetBuffer();

    public void Clear() => CryptographicOperations.ZeroMemory(GetBuffer());

    public PinnedByteBuffer Clone()
    {
        var source = GetBuffer();
        var copy = new PinnedByteBuffer(source.Length);
        source.CopyTo(copy.AsSpan());
        return copy;
    }

    private byte[] GetBuffer()
        => _buffer ?? throw new ObjectDisposedException(nameof(PinnedByteBuffer));

    private void ClearAndRelease()
    {
        var buffer = Interlocked.Exchange(ref _buffer, null);
        if (buffer is not null)
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    public void Dispose()
    {
        ClearAndRelease();
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// Fixed-capacity pinned UTF-16 buffer used by the UI for password / recovery
/// input so typed secrets are not accumulated in immutable managed strings.
/// </summary>
public sealed class PinnedCharBuffer : IDisposable
{
    private char[]? _buffer;
    private int _length;

    public PinnedCharBuffer(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _buffer = GC.AllocateArray<char>(capacity, pinned: true);
    }

    ~PinnedCharBuffer()
    {
        ClearAndRelease();
    }

    public int Capacity => _buffer?.Length ?? 0;

    public int Length => _length;

    public bool IsEmpty => _length == 0;

    public bool IsDisposed => _buffer is null;

    internal char[] PinnedArray => _buffer ?? throw new ObjectDisposedException(nameof(PinnedCharBuffer));

    public ReadOnlySpan<char> AsReadOnlySpan()
        => GetBuffer().AsSpan(0, _length);

    public void Set(ReadOnlySpan<char> text)
    {
        var buffer = GetBuffer();
        if (text.Length > buffer.Length)
        {
            throw new ArgumentException("Text exceeds the secure buffer capacity.", nameof(text));
        }

        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer.AsSpan()));
        text.CopyTo(buffer);
        _length = text.Length;
    }

    public bool TryAppend(char value)
    {
        var buffer = GetBuffer();
        if (_length >= buffer.Length)
        {
            return false;
        }

        buffer[_length++] = value;
        return true;
    }

    public void Backspace()
    {
        if (_length == 0)
        {
            return;
        }

        var buffer = GetBuffer();
        _length--;
        buffer[_length] = '\0';
    }

    public void Clear()
    {
        var buffer = GetBuffer();
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer.AsSpan()));
        _length = 0;
    }

    public PinnedCharBuffer Clone()
    {
        var source = GetBuffer();
        var copy = new PinnedCharBuffer(Math.Max(1, _length));
        source.AsSpan(0, _length).CopyTo(copy.GetBuffer());
        copy._length = _length;
        return copy;
    }

    private char[] GetBuffer()
        => _buffer ?? throw new ObjectDisposedException(nameof(PinnedCharBuffer));

    private void ClearAndRelease()
    {
        var buffer = Interlocked.Exchange(ref _buffer, null);
        if (buffer is not null)
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer.AsSpan()));
        }

        _length = 0;
    }

    public void Dispose()
    {
        ClearAndRelease();
        GC.SuppressFinalize(this);
    }
}

internal static class SecureEncoding
{
    public static PinnedByteBuffer EncodeUtf8(ReadOnlySpan<char> text)
    {
        var byteCount = Encoding.UTF8.GetByteCount(text);
        var buffer = new PinnedByteBuffer(byteCount);
        if (byteCount > 0)
        {
            Encoding.UTF8.GetBytes(text, buffer.AsSpan());
        }

        return buffer;
    }
}
