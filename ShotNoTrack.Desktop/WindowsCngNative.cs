// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Runtime.InteropServices;

namespace ShotNoTrack.Desktop;

/// <summary>
/// Minimal CNG (bcrypt/ncrypt) interop used by the Windows header-key protector.
/// Only persisted RSA keys and RSA-OAEP-SHA256 encrypt/decrypt are needed; the
/// provider handles all private-key operations without exporting key material.
/// </summary>
internal static class WindowsCngNative
{
    internal const string RsaAlgorithm = "RSA";
    internal const string SoftwareProvider = "Microsoft Software Key Storage Provider";
    internal const string PlatformProvider = "Microsoft Platform Crypto Provider";

    internal const uint NcryptSilentFlag = 0x00000040;
    internal const uint NcryptPadOaepFlag = 0x00000004;
    internal const uint NcryptAllowDecryptFlag = 0x00000001;
    internal const uint NcryptPcpEncryptionKey = 0x00000002;

    internal const string LengthProperty = "Length";
    internal const string ExportPolicyProperty = "Export Policy";
    internal const string KeyUsageProperty = "Key Usage";
    internal const string PcpKeyUsagePolicyProperty = "PCP_KEY_USAGE_POLICY";

    [StructLayout(LayoutKind.Sequential)]
    internal struct BcryptOaepPaddingInfo
    {
        public IntPtr pszAlgId;
        public IntPtr pbLabel;
        public uint cbLabel;
    }

    [DllImport("ncrypt.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int NCryptOpenStorageProvider(
        out IntPtr phProvider,
        string pszProviderName,
        uint dwFlags);

    [DllImport("ncrypt.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int NCryptIsAlgSupported(
        IntPtr hProvider,
        string pszAlgId,
        uint dwFlags);

    [DllImport("ncrypt.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int NCryptCreatePersistedKey(
        IntPtr hProvider,
        out IntPtr phKey,
        string pszAlgId,
        string? pszKeyName,
        uint dwLegacyKeySpec,
        uint dwFlags);

    [DllImport("ncrypt.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int NCryptOpenKey(
        IntPtr hProvider,
        out IntPtr phKey,
        string pszKeyName,
        uint dwLegacyKeySpec,
        uint dwFlags);

    [DllImport("ncrypt.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int NCryptSetProperty(
        IntPtr hObject,
        string pszProperty,
        [In] byte[] pbInput,
        uint cbInput,
        uint dwFlags);

    [DllImport("ncrypt.dll", ExactSpelling = true)]
    internal static extern int NCryptFinalizeKey(IntPtr hKey, uint dwFlags);

    [DllImport("ncrypt.dll", ExactSpelling = true)]
    internal static extern int NCryptEncrypt(
        IntPtr hKey,
        [In] byte[] pbInput,
        uint cbInput,
        ref BcryptOaepPaddingInfo pPaddingInfo,
        [Out] byte[]? pbOutput,
        uint cbOutput,
        out uint pcbResult,
        uint dwFlags);

    [DllImport("ncrypt.dll", ExactSpelling = true)]
    internal static extern int NCryptDecrypt(
        IntPtr hKey,
        [In] byte[] pbInput,
        uint cbInput,
        ref BcryptOaepPaddingInfo pPaddingInfo,
        [Out] byte[]? pbOutput,
        uint cbOutput,
        out uint pcbResult,
        uint dwFlags);

    [DllImport("ncrypt.dll", ExactSpelling = true)]
    internal static extern int NCryptDeleteKey(IntPtr hKey, uint dwFlags);

    [DllImport("ncrypt.dll", ExactSpelling = true)]
    internal static extern int NCryptFreeObject(IntPtr hObject);

    // SECURITY_STATUS/NTSTATUS success is any non-negative value; using >= 0
    // avoids unnecessary fallback when a provider returns an informational
    // success status instead of STATUS_SUCCESS.
    internal static bool IsSuccess(int status) => status >= 0;

    internal static byte[] DwordBytes(uint value)
    {
        var bytes = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }
}
