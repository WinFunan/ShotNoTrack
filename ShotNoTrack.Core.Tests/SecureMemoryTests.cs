// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using ShotNoTrack.Core;

namespace ShotNoTrack.Core.Tests;

public sealed class SecureMemoryTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        $"shotnotrack-secure-{Guid.NewGuid():N}");

    public SecureMemoryTests()
    {
        Directory.CreateDirectory(_directory);
    }

    private string NewPath(string fileName) => Path.Combine(_directory, fileName);

    [Fact]
    public void PinnedByteBuffer_ClearAndDisposeZeroMemory_AndRejectUseAfterDispose()
    {
        var buffer = new PinnedByteBuffer(32);
        var raw = buffer.PinnedArray;
        buffer.AsSpan().Fill(0x5A);
        Assert.All(raw, b => Assert.Equal(0x5A, b));

        using var clone = buffer.Clone();
        var cloneRaw = clone.PinnedArray;

        buffer.Clear();
        Assert.All(raw, b => Assert.Equal(0, b));
        Assert.All(cloneRaw, b => Assert.Equal(0x5A, b));

        clone.Clear();
        Assert.All(cloneRaw, b => Assert.Equal(0, b));

        buffer.AsSpan().Fill(0x33);
        buffer.Dispose();
        Assert.All(raw, b => Assert.Equal(0, b));
        Assert.True(buffer.IsDisposed);
        Assert.Equal(0, buffer.Length);
        Assert.Throws<ObjectDisposedException>(() => buffer.AsSpan());
        Assert.Throws<ObjectDisposedException>(() => buffer.AsReadOnlySpan());

        clone.AsSpan().Fill(0x11);
        clone.Dispose();
        Assert.All(cloneRaw, b => Assert.Equal(0, b));
        Assert.True(clone.IsDisposed);

        using var empty = new PinnedByteBuffer(0);
        Assert.Empty(empty.AsSpan().ToArray());
        Assert.Throws<ArgumentOutOfRangeException>(() => new PinnedByteBuffer(-1));
    }

    [Fact]
    public void PinnedCharBuffer_AppendEditSetClearAndDisposeZeroBackingMemory()
    {
        var buffer = new PinnedCharBuffer(8);
        var raw = buffer.PinnedArray;
        Assert.True(buffer.TryAppend('a'));
        Assert.True(buffer.TryAppend('b'));
        Assert.True(buffer.TryAppend('c'));
        Assert.Equal("abc", buffer.AsReadOnlySpan().ToString());

        buffer.Backspace();
        Assert.Equal("ab", buffer.AsReadOnlySpan().ToString());
        Assert.Equal('\0', raw[2]);

        buffer.Set("xyz");
        Assert.Equal("xyz", buffer.AsReadOnlySpan().ToString());
        buffer.Set("xy");
        Assert.Equal("xy", buffer.AsReadOnlySpan().ToString());
        Assert.Equal('\0', raw[2]);

        var clone = buffer.Clone();
        var cloneRaw = clone.PinnedArray;
        Assert.Equal("xy", clone.AsReadOnlySpan().ToString());
        buffer.Clear();
        Assert.All(raw, c => Assert.Equal('\0', c));
        Assert.Equal(0, buffer.Length);
        Assert.Equal("xy", clone.AsReadOnlySpan().ToString());

        buffer.Set("12345678");
        Assert.False(buffer.TryAppend('9'));
        Assert.Equal("12345678", buffer.AsReadOnlySpan().ToString());
        Assert.Throws<ArgumentException>(() => buffer.Set("123456789"));

        buffer.Set("secret");
        buffer.Dispose();
        Assert.All(raw, c => Assert.Equal('\0', c));
        Assert.True(buffer.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => buffer.AsReadOnlySpan());

        clone.Dispose();
        Assert.All(cloneRaw, c => Assert.Equal('\0', c));
        Assert.True(clone.IsDisposed);
        Assert.Throws<ArgumentOutOfRangeException>(() => new PinnedCharBuffer(0));
    }

    [Fact]
    public void Vault_PasswordSpanAndUtf8Overloads_AreConsistentForNonAsciiPasswords()
    {
        var path = NewPath("span-passwords.vault");
        var config = new VaultConfig(1, 2, 16 * 1024, VaultFlags.AutoMtimeObfuscation);
        const string password = "pässwörd-你好";
        const string newPassword = "nëw-密码-2";
        var passwordUtf8 = Encoding.UTF8.GetBytes(password);
        var newPasswordUtf8 = Encoding.UTF8.GetBytes(newPassword);
        var recoveryCode = string.Empty;
        try
        {
            using (var vault = Vault.Create(path, password.AsSpan(), 0, config))
            {
                recoveryCode = vault.TakeRecoveryCode();
                vault.SaveSlot(0, 1, Encoding.UTF8.GetBytes("payload"), SlotMediaType.Text);
            }

            using (var vault = Vault.Open(path, recoveryCode.AsSpan()))
            {
                using (var session = vault.UnlockBase(0, password.AsSpan()))
                {
                    Assert.Equal("payload", Encoding.UTF8.GetString(session.ReadSlot(1)));
                }

                using (var session = vault.UnlockBase(0, passwordUtf8))
                {
                    Assert.Equal("payload", Encoding.UTF8.GetString(session.ReadSlot(1)));
                }

                Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(0, "wrong".AsSpan()));

                vault.ActivateBase(0, newPasswordUtf8);
                Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(0, password.AsSpan()));
                using (var session = vault.UnlockBase(0, newPassword.AsSpan()))
                {
                    Assert.Empty(session.ScanSlots());
                }

                Assert.Throws<ArgumentException>(() => vault.ActivateBase(0, ReadOnlySpan<char>.Empty));
                Assert.Throws<ArgumentException>(() => vault.ActivateBase(0, ReadOnlySpan<byte>.Empty));
            }

            using (var vault = Vault.Open(path, recoveryCode))
            using (var session = vault.UnlockBase(0, newPassword.AsSpan()))
            {
                Assert.Empty(session.ScanSlots());
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordUtf8);
            CryptographicOperations.ZeroMemory(newPasswordUtf8);
        }
    }

    [Fact]
    public void VaultRecoveryKey_TryParseSpan_WritesOnlyOnSuccess()
    {
        var key = new byte[VaultRecoveryKey.KeySize];
        RandomNumberGenerator.Fill(key);
        var code = VaultRecoveryKey.Format(key);

        var destination = new byte[VaultRecoveryKey.KeySize];
        Array.Fill(destination, (byte)0xAA);
        var spaced = (" \t" + code.Replace("-", " - ") + "\r\n").AsSpan();
        Assert.True(VaultRecoveryKey.TryParse(spaced, destination));
        Assert.Equal(key, destination);

        var unchanged = new byte[VaultRecoveryKey.KeySize];
        Array.Fill(unchanged, (byte)0xAA);
        Assert.False(VaultRecoveryKey.TryParse("not-a-recovery-key".AsSpan(), unchanged));
        Assert.All(unchanged, b => Assert.Equal((byte)0xAA, b));
        Assert.False(VaultRecoveryKey.TryParse(ReadOnlySpan<char>.Empty, unchanged));
        Assert.All(unchanged, b => Assert.Equal((byte)0xAA, b));

        Assert.Throws<ArgumentException>(
            () => VaultRecoveryKey.TryParse(code.AsSpan(), new byte[VaultRecoveryKey.KeySize - 1]));

        CryptographicOperations.ZeroMemory(key);
        CryptographicOperations.ZeroMemory(destination);
    }

    [Fact]
    public void VaultHeaderSession_TryCopy_UsesCallerSpanAndExpires()
    {
        var originalClock = VaultHeaderSession.Clock;
        try
        {
            var now = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
            VaultHeaderSession.Clock = () => now;
            VaultHeaderSession.Clear();

            var key = new byte[VaultLayout.HeaderKeySize];
            RandomNumberGenerator.Fill(key);
            var destination = new PinnedByteBuffer(VaultLayout.HeaderKeySize);
            try
            {
                VaultHeaderSession.Store("vault-a", key);
                Assert.True(VaultHeaderSession.TryCopy("vault-a", destination.AsSpan()));
                Assert.Equal(key, destination.AsReadOnlySpan().ToArray());

                var tooSmall = new byte[VaultLayout.HeaderKeySize - 1];
                Assert.Throws<ArgumentException>(
                    () => VaultHeaderSession.TryCopy("vault-a", tooSmall));

                // A path mismatch clears the cache (existing security behavior).
                Assert.False(VaultHeaderSession.TryCopy("vault-b", destination.AsSpan()));
                VaultHeaderSession.Store("vault-a", key);
                now += VaultHeaderSession.GracePeriod + TimeSpan.FromSeconds(1);
                destination.AsSpan().Fill(0xCC);
                Assert.False(VaultHeaderSession.TryCopy("vault-a", destination.AsSpan()));
                Assert.All(destination.AsSpan().ToArray(), b => Assert.Equal((byte)0xCC, b));
            }
            finally
            {
                destination.Dispose();
                VaultHeaderSession.Clear();
            }
        }
        finally
        {
            VaultHeaderSession.Clock = originalClock;
            VaultHeaderSession.Clear();
        }
    }

    [Fact]
    public void Vault_DisposeAndTakeRecoveryCode_ZeroPinnedKeyBuffers()
    {
        var path = NewPath("pinned-keys.vault");
        var config = new VaultConfig(1, 1, 16 * 1024, VaultFlags.AutoMtimeObfuscation);
        var vault = Vault.Create(path, "pw", 0, config);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var headerField = typeof(Vault).GetField("_headerKey", flags)!;
        var journalField = typeof(Vault).GetField("_journalKey", flags)!;
        var recoveryField = typeof(Vault).GetField("_recoveryKey", flags)!;

        var headerBuffer = (PinnedByteBuffer)headerField.GetValue(vault)!;
        var journalBuffer = (PinnedByteBuffer)journalField.GetValue(vault)!;
        var recoveryBuffer = (PinnedByteBuffer)recoveryField.GetValue(vault)!;
        var headerRaw = headerBuffer.PinnedArray;
        var journalRaw = journalBuffer.PinnedArray;
        var recoveryRaw = recoveryBuffer.PinnedArray;
        Assert.Contains(headerRaw, b => b != 0);
        Assert.Contains(journalRaw, b => b != 0);
        Assert.Contains(recoveryRaw, b => b != 0);

        var code = vault.TakeRecoveryCode();
        Assert.NotEmpty(code);
        Assert.Null(recoveryField.GetValue(vault));
        Assert.All(recoveryRaw, b => Assert.Equal(0, b));
        Assert.Equal(string.Empty, vault.TakeRecoveryCode());

        vault.Dispose();
        Assert.All(headerRaw, b => Assert.Equal(0, b));
        Assert.All(journalRaw, b => Assert.Equal(0, b));
        Assert.True(headerBuffer.IsDisposed);
        Assert.True(journalBuffer.IsDisposed);
    }

    [Fact]
    public void VaultSession_Dispose_WipesBouncyCastlePrivateKeyMaterial()
    {
        var path = NewPath("session-key.vault");
        var config = new VaultConfig(1, 1, 16 * 1024, VaultFlags.AutoMtimeObfuscation);
        string recoveryCode;
        using (var vault = Vault.Create(path, "pw", 0, config))
        {
            recoveryCode = vault.TakeRecoveryCode();
            vault.SaveSlot(0, 0, Encoding.UTF8.GetBytes("secret"), SlotMediaType.Text);
        }

        using var reopened = Vault.Open(path, recoveryCode);
        var session = reopened.UnlockBase(0, "pw");
        var field = typeof(VaultSession).GetField("_privateKey", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var keyParameters = field.GetValue(session)!;
        var encodingField = keyParameters.GetType().GetField(
            "m_encoding",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var encoding = (byte[])encodingField.GetValue(keyParameters)!;
        Assert.Contains(encoding, b => b != 0);

        session.Dispose();
        Assert.All(encoding, b => Assert.Equal(0, b));
        Assert.Throws<ObjectDisposedException>(() => session.ScanSlots());
    }

    public void Dispose()
    {
        Vault.FaultHook = null;
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup of test temp files.
        }
    }
}
