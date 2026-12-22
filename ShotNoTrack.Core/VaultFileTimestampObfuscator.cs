// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace ShotNoTrack.Core;

internal static class VaultFileTimestampObfuscator
{
    private const int FileBasicInfoClass = 0;

    public static void ObfuscateLastWriteTime(SafeFileHandle handle)
    {
        var value = RandomPastUtc(DateTime.UtcNow);
        try
        {
            File.SetLastWriteTimeUtc(handle, value);
        }
        catch
        {
            // Timestamp obfuscation is best-effort; storage providers may reject handle-based timestamps.
        }
    }

    public static void ObfuscateAllTimestamps(SafeFileHandle handle)
    {
        var now = DateTime.UtcNow;
        var creation = RandomPastUtc(now);
        var lastAccess = RandomPastUtc(now);
        var lastWrite = RandomPastUtc(now);
        var change = RandomPastUtc(now);

        if (OperatingSystem.IsWindows())
        {
            try
            {
                var basicInfo = new FileBasicInfo
                {
                    CreationTime = creation.ToFileTimeUtc(),
                    LastAccessTime = lastAccess.ToFileTimeUtc(),
                    LastWriteTime = lastWrite.ToFileTimeUtc(),
                    ChangeTime = change.ToFileTimeUtc(),
                    FileAttributes = 0, // FILE_BASIC_INFO: zero means leave attributes unchanged.
                };
                if (SetFileInformationByHandle(
                        handle,
                        FileBasicInfoClass,
                        ref basicInfo,
                        (uint)Marshal.SizeOf<FileBasicInfo>()))
                {
                    return;
                }
            }
            catch
            {
                // Fall through to per-field .NET handle APIs.
            }
        }

        // Best-effort per-field fallback (also covers non-Windows platforms).
        try
        {
            File.SetCreationTimeUtc(handle, creation);
        }
        catch
        {
            // Best-effort timestamp obfuscation.
        }

        try
        {
            File.SetLastWriteTimeUtc(handle, lastWrite);
        }
        catch
        {
            // Best-effort timestamp obfuscation.
        }

        try
        {
            File.SetLastAccessTimeUtc(handle, lastAccess);
        }
        catch
        {
            // Best-effort timestamp obfuscation.
        }
    }

    private static DateTime RandomPastUtc(DateTime now)
    {
        var daysBack = RandomNumberGenerator.GetInt32(2, 366);
        var extraSeconds = RandomNumberGenerator.GetInt32(0, 86400);
        return now - TimeSpan.FromDays(daysBack) - TimeSpan.FromSeconds(extraSeconds);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileBasicInfo
    {
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public long ChangeTime;
        public uint FileAttributes;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(
        SafeFileHandle hFile,
        int fileInformationClass,
        ref FileBasicInfo lpFileInformation,
        uint dwBufferSize);
}
