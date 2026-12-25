// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using System.Security.Cryptography;

namespace ShotNoTrack.Core;

/// <summary>
/// Result of exporting a whole vault to a <c>.sntex</c> file. The exchange key
/// is a one-time 256-bit secret that the caller must show/transfer out-of-band;
/// it is not stored in the file.
/// </summary>
public sealed record SntexExportResult(string FilePath, string ExchangeKey);

/// <summary>
/// Result of importing a <c>.sntex</c> file into a newly created native vault.
/// The recovery code belongs to the new vault and must be saved by the user.
/// </summary>
public sealed record SntexImportResult(Vault Vault, string RecoveryCode) : IDisposable
{
    public void Dispose() => Vault.Dispose();
}

/// <summary>
/// Whole-vault Shot No Track Exchange (<c>.sntex</c>) export/import.
///
/// The exchange file carries portable, platform-neutral vault cryptography
/// (Base password-protected ML-KEM private keys and opaque fixed-size logical
/// Slot records) and never platform envelopes such as .snt/.sntw headers,
/// Keystore/CNG wraps, auto-unlock keys, timestamps, paths or settings.
///
/// The whole portable payload is encrypted with one AES-256-GCM invocation
/// using a fresh random salt, nonce and key derived from a one-time exchange
/// key for every export. Import creates a fresh native vault (new header key,
/// new recovery code, new Slot mapping) while preserving Base passwords.
/// </summary>
public static class SntexExchange
{
    public static SntexExportResult ExportVault(Vault vault, string outputPath)
    {
        ArgumentNullException.ThrowIfNull(vault);
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new ArgumentException("Output path is required.", nameof(outputPath));
        }

        using var key = new PinnedByteBuffer(SntexKey.KeySize);
        RandomNumberGenerator.Fill(key.AsSpan());
        var exchangeKey = SntexKey.Format(key.AsReadOnlySpan());
        vault.ExportSntexCore(outputPath, key.AsReadOnlySpan());
        return new SntexExportResult(Path.GetFullPath(outputPath), exchangeKey);
    }

    public static SntexImportResult ImportVault(
        string inputPath,
        string outputPath,
        string exchangeKey,
        VaultEnvelopeProfile envelopeProfile = VaultEnvelopeProfile.Standard,
        VaultFileTimestampObfuscation fileTimestampObfuscation = VaultFileTimestampObfuscation.ManifestDefault)
    {
        if (string.IsNullOrWhiteSpace(inputPath))
        {
            throw new ArgumentException("Exchange file path is required.", nameof(inputPath));
        }

        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new ArgumentException("Output vault path is required.", nameof(outputPath));
        }

        ArgumentNullException.ThrowIfNull(exchangeKey);
        using var key = new PinnedByteBuffer(SntexKey.KeySize);
        if (!SntexKey.TryParse(exchangeKey.AsSpan(), key.AsSpan()))
        {
            throw new ArgumentException("Invalid .sntex exchange key.", nameof(exchangeKey));
        }

        return Vault.ImportSntexCore(
            inputPath,
            outputPath,
            key.AsReadOnlySpan(),
            envelopeProfile,
            fileTimestampObfuscation);
    }
}
