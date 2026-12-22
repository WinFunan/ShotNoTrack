// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Security.Cryptography;
using System.Text;
using ShotNoTrack.Core;

namespace ShotNoTrack.Core.Tests;

public sealed class VaultWindowsEnvelopeTests : IDisposable
{
    private readonly string _tempDirectory =
        Path.Combine(Path.GetTempPath(), "snt-windows-envelope-" + Guid.NewGuid().ToString("N"));

    public VaultWindowsEnvelopeTests()
    {
        Directory.CreateDirectory(_tempDirectory);
    }

    [Fact]
    public void WindowsEnvelopeLayout_FitsInlineCngSlotInHeader()
    {
        Assert.Equal(
            VaultLayout.HeaderEnvelopeSize,
            VaultLayout.WindowsEnvelopeCngWrapOffset + VaultLayout.WindowsEnvelopeCngWrapSize);
        Assert.Equal(268, VaultLayout.WindowsEnvelopeCngWrapSize);
        Assert.Equal(
            VaultLayout.WindowsEnvelopeCngWrapSize,
            VaultLayout.WindowsCngWrapCiphertextOffset + VaultLayout.WindowsCngWrapCiphertextSize);
        Assert.Equal(60, VaultEnvelopeLayout.Standard.KeystoreWrapSize);
        Assert.Equal(268, VaultEnvelopeLayout.Windows.KeystoreWrapSize);
    }

    [Fact]
    public void WindowsProfile_CreateInlineWrapAndRecovery_RoundTrips()
    {
        var path = Path.Combine(_tempDirectory, "vault.sntw");
        var config = new VaultConfig(1, 1, VaultLayout.MinSlotBodySize);
        var wrap = RandomNumberGenerator.GetBytes(VaultLayout.WindowsEnvelopeCngWrapSize);
        byte[] originalHeaderKey = Array.Empty<byte>();
        string recovery = string.Empty;
        try
        {
            using (var vault = Vault.Create(path, "base-password", 0, config, VaultEnvelopeProfile.Windows))
            {
                recovery = vault.TakeRecoveryCode();
                originalHeaderKey = vault.GetHeaderKeyCopy();
                Assert.Equal(VaultEnvelopeProfile.Windows, vault.EnvelopeProfile);
                Assert.Equal(VaultLayout.WindowsEnvelopeCngWrapSize, vault.KeystoreWrapSize);
                vault.SetKeystoreWrap(wrap);
                vault.SaveSlot(0, 0, Encoding.UTF8.GetBytes("hello"), SlotMediaType.Text);
            }

            var read = Vault.ReadKeystoreWrap(path, VaultEnvelopeProfile.Windows);
            Assert.NotNull(read);
            Assert.Equal(wrap, read);

            using (var reopened = Vault.Open(path, recovery))
            {
                Assert.Equal(VaultEnvelopeProfile.Windows, reopened.EnvelopeProfile);
                Assert.Equal(originalHeaderKey, reopened.GetHeaderKeyCopy());
                using var session = reopened.UnlockBase(0, "base-password");
                Assert.Equal("hello", Encoding.UTF8.GetString(session.ReadSlot(0)));
            }

            using (var viaHeaderKey = Vault.OpenWithHeaderKey(
                       path,
                       originalHeaderKey,
                       VaultEnvelopeProfile.Windows))
            {
                viaHeaderKey.ClearKeystoreWrap();
            }

            var cleared = Vault.ReadKeystoreWrap(path, VaultEnvelopeProfile.Windows);
            Assert.NotNull(cleared);
            Assert.NotEqual(wrap, cleared);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(originalHeaderKey);
            CryptographicOperations.ZeroMemory(wrap);
            File.Delete(path);
        }
    }

    [Fact]
    public void WindowsProfile_AutoUnlockWrapAndAutoDetection_RoundTrip()
    {
        var path = Path.Combine(_tempDirectory, "autounlock.sntw");
        var config = new VaultConfig(1, 1, VaultLayout.MinSlotBodySize);
        var localKey = RandomNumberGenerator.GetBytes(VaultLayout.HeaderKeySize);
        var headerKey = Array.Empty<byte>();
        try
        {
            using (var vault = Vault.Create(path, "base-password", 0, config, VaultEnvelopeProfile.Windows))
            {
                headerKey = vault.GetHeaderKeyCopy();
                vault.SetAutoUnlockWrap(localKey);
            }

            Assert.True(Vault.TryUnwrapAutoUnlockHeaderKey(path, localKey, out var autoKey));
            try
            {
                Assert.Equal(headerKey, autoKey);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(autoKey);
            }

            using (var reopened = Vault.OpenWithHeaderKey(path, headerKey))
            {
                Assert.Equal(VaultEnvelopeProfile.Windows, reopened.EnvelopeProfile);
            }

            Assert.ThrowsAny<CryptographicException>(() =>
                Vault.OpenWithHeaderKey(path, headerKey, VaultEnvelopeProfile.Standard));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(localKey);
            CryptographicOperations.ZeroMemory(headerKey);
            File.Delete(path);
        }
    }

    [Fact]
    public void StandardProfile_RemainsReadableAndAutoDetected()
    {
        var path = Path.Combine(_tempDirectory, "standard.snt");
        var config = new VaultConfig(1, 1, VaultLayout.MinSlotBodySize);
        var wrap = RandomNumberGenerator.GetBytes(VaultLayout.EnvelopeKeystoreWrapSize);
        var headerKey = Array.Empty<byte>();
        try
        {
            using (var vault = Vault.Create(path, "base-password", 0, config))
            {
                Assert.Equal(VaultEnvelopeProfile.Standard, vault.EnvelopeProfile);
                headerKey = vault.GetHeaderKeyCopy();
                vault.SetKeystoreWrap(wrap);
            }

            var read = Vault.ReadKeystoreWrap(path);
            Assert.NotNull(read);
            Assert.Equal(wrap, read);

            using (var reopened = Vault.OpenWithHeaderKey(path, headerKey))
            {
                Assert.Equal(VaultEnvelopeProfile.Standard, reopened.EnvelopeProfile);
                Assert.Equal(VaultLayout.EnvelopeKeystoreWrapSize, reopened.KeystoreWrapSize);
            }

            Assert.ThrowsAny<CryptographicException>(() =>
                Vault.OpenWithHeaderKey(path, headerKey, VaultEnvelopeProfile.Windows));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(headerKey);
            CryptographicOperations.ZeroMemory(wrap);
            File.Delete(path);
        }
    }

    [Fact]
    public void AllTimestampsMode_RandomizesDatesAfterContainerOperation()
    {
        var path = Path.Combine(_tempDirectory, "all-dates.sntw");
        var config = new VaultConfig(1, 1, VaultLayout.MinSlotBodySize);
        try
        {
            using (var vault = Vault.Create(
                       path,
                       "base-password",
                       0,
                       config,
                       VaultEnvelopeProfile.Windows,
                       VaultFileTimestampObfuscation.AllTimestamps))
            {
                Assert.Equal(VaultFileTimestampObfuscation.AllTimestamps, vault.FileTimestampObfuscation);

                var afterCreate = DateTime.UtcNow;
                Assert.True((afterCreate - File.GetLastWriteTimeUtc(path)).TotalDays >= 1.0);
                if (OperatingSystem.IsWindows())
                {
                    Assert.True((afterCreate - File.GetCreationTimeUtc(path)).TotalDays >= 1.0);
                    Assert.True((afterCreate - File.GetLastAccessTimeUtc(path)).TotalDays >= 1.0);
                }

                var recent = DateTime.UtcNow;
                File.SetLastWriteTimeUtc(path, recent);
                File.SetLastAccessTimeUtc(path, recent);
                if (OperatingSystem.IsWindows())
                {
                    File.SetCreationTimeUtc(path, recent);
                }

                vault.SaveSlot(0, 0, Encoding.UTF8.GetBytes("hello"), SlotMediaType.Text);
            }

            var afterOperation = DateTime.UtcNow;
            Assert.True((afterOperation - File.GetLastWriteTimeUtc(path)).TotalDays >= 1.0);
            if (OperatingSystem.IsWindows())
            {
                Assert.True((afterOperation - File.GetCreationTimeUtc(path)).TotalDays >= 1.0);
                Assert.True((afterOperation - File.GetLastAccessTimeUtc(path)).TotalDays >= 1.0);
                Assert.True((afterOperation - ReadWindowsChangeTimeUtc(path)).TotalDays >= 1.0);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static DateTime ReadWindowsChangeTimeUtc(string path)
    {
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (!GetFileInformationByHandleEx(
                handle,
                0,
                out var info,
                (uint)System.Runtime.InteropServices.Marshal.SizeOf<Win32FileBasicInfo>()))
        {
            throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        }

        return DateTime.FromFileTimeUtc(info.ChangeTime);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Win32FileBasicInfo
    {
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public long ChangeTime;
        public uint FileAttributes;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
        Microsoft.Win32.SafeHandles.SafeFileHandle hFile,
        int fileInformationClass,
        out Win32FileBasicInfo lpFileInformation,
        uint dwBufferSize);

    [Fact]
    public void DisabledTimestampObfuscation_LeavesRecentDatesAfterOperation()
    {
        var path = Path.Combine(_tempDirectory, "dates-disabled.sntw");
        var config = new VaultConfig(1, 1, VaultLayout.MinSlotBodySize);
        try
        {
            using var vault = Vault.Create(
                path,
                "base-password",
                0,
                config,
                VaultEnvelopeProfile.Windows,
                VaultFileTimestampObfuscation.Disabled);
            Assert.Equal(VaultFileTimestampObfuscation.Disabled, vault.FileTimestampObfuscation);

            vault.SaveSlot(0, 0, Encoding.UTF8.GetBytes("hello"), SlotMediaType.Text);
            var now = DateTime.UtcNow;
            Assert.True((now - File.GetLastWriteTimeUtc(path)).TotalMinutes < 10.0);
            if (OperatingSystem.IsWindows())
            {
                Assert.True((now - File.GetCreationTimeUtc(path)).TotalMinutes < 10.0);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void FileTimestampObfuscationMode_CanBeChangedAtRuntime()
    {
        var path = Path.Combine(_tempDirectory, "dates-runtime.sntw");
        var config = new VaultConfig(1, 1, VaultLayout.MinSlotBodySize);
        try
        {
            using var vault = Vault.Create(
                path,
                "base-password",
                0,
                config,
                VaultEnvelopeProfile.Windows,
                VaultFileTimestampObfuscation.Disabled);
            var recent = DateTime.UtcNow;
            File.SetLastWriteTimeUtc(path, recent);
            File.SetLastAccessTimeUtc(path, recent);
            if (OperatingSystem.IsWindows())
            {
                File.SetCreationTimeUtc(path, recent);
            }

            vault.FileTimestampObfuscation = VaultFileTimestampObfuscation.AllTimestamps;
            vault.ApplyFileTimestampObfuscation();

            var now = DateTime.UtcNow;
            Assert.True((now - File.GetLastWriteTimeUtc(path)).TotalDays >= 1.0);
            if (OperatingSystem.IsWindows())
            {
                Assert.True((now - File.GetCreationTimeUtc(path)).TotalDays >= 1.0);
                Assert.True((now - File.GetLastAccessTimeUtc(path)).TotalDays >= 1.0);
            }

            vault.FileTimestampObfuscation = VaultFileTimestampObfuscation.Disabled;
            var restored = DateTime.UtcNow;
            File.SetLastWriteTimeUtc(path, restored);
            vault.SaveSlot(0, 0, Encoding.UTF8.GetBytes("hello"), SlotMediaType.Text);
            Assert.True((DateTime.UtcNow - File.GetLastWriteTimeUtc(path)).TotalMinutes < 10.0);
        }
        finally
        {
            File.Delete(path);
        }
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDirectory))
            {
                Directory.Delete(_tempDirectory, recursive: true);
            }
        }
        catch
        {
            // Best-effort test cleanup.
        }
    }
}
