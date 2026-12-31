<!-- SPDX-License-Identifier: LGPL-3.0-or-later -->

# ShotNoTrack.Core

Core library for **Shot No Track**, a local-first, plausible-deniability encrypted
container and media-storage prototype. Photos, videos, and arbitrary payloads
are stored in a single preallocated, randomly filled file with encrypted
metadata and multiple independent password-protected Bases and Slots.

This package contains **only `ShotNoTrack.Core/`**. It does not include the
Android host or Avalonia UI projects, which are separately licensed under the
WinFunan Partial Licence.

> **Important:** Shot No Track has undergone multiple rounds of code self-review
> and fuzzing, but it is still an early prototype and this library has not
> undergone an independent security audit. The project's current high-level goal
> is to reach a stage where it has sufficient resources to obtain an independent
> security audit. You may experimentally store some moderately sensitive
> material, but it is not recommended as your sole archive location at this
> stage. It is not a forensic-level "leave no trace" tool. Use it only in
> compliance with the laws and regulations of your country or region.

## Current release

- Package version: `0.2.0`
- Primary registry: [NuGet.org](https://www.nuget.org/packages/ShotNoTrack.Core)
- Secondary registry: [GitHub Packages](https://github.com/WinFunan/ShotNoTrack/pkgs/nuget/ShotNoTrack.Core)
- Source repository: [WinFunan/ShotNoTrack](https://github.com/WinFunan/ShotNoTrack)

Version 0.2.0 includes creation-time vault-wide ML-KEM-1024 (default remains
ML-KEM-768) and configurable Standard/Hardened Argon2id parameters, the
`.sntex` whole-vault exchange format with Inner v2 carrying those settings
(v1 import and standard ML-KEM-768 export remain compatible), the Windows
`.sntw` envelope profile with an inline CNG wrap slot, file timestamp
obfuscation modes, slot clearing with free-slot guards, and the
LGPL-3.0-or-later split license. Public APIs and the vault format may still
change before `1.0.0`; this package has not undergone an independent security
audit.

## Target framework

- `net10.0` (.NET 10)

## Install

### NuGet.org (recommended)

```bash
dotnet add package ShotNoTrack.Core
```

or pin the version explicitly:

```bash
dotnet add package ShotNoTrack.Core --version 0.2.0
```

### GitHub Packages (optional secondary registry)

GitHub Packages mirrors the NuGet.org package. GitHub Packages requires GitHub
authentication even for public packages, so configure a classic personal
access token with `read:packages` (or `GITHUB_TOKEN` in GitHub Actions) before
restoring:

```bash
dotnet nuget add source "https://nuget.pkg.github.com/WinFunan/index.json" \
  --name github-shotnotrack \
  --username <github-username> \
  --password <github-token-with-read-packages> \
  --store-password-in-clear-text

dotnet add package ShotNoTrack.Core --version 0.2.0 --source github-shotnotrack
```

NuGet.org remains the primary public registry and also hosts the symbol
package (`.snupkg`); GitHub Packages is provided as a secondary source.

## Quick start

```csharp
using System.Text;
using ShotNoTrack.Core;

var vaultPath = Path.Combine(Path.GetTempPath(), "shotnotrack-demo.snt");
File.Delete(vaultPath);

var config = VaultConfig.Default with
{
    BaseCount = 2,
    SlotsPerBase = 4,
    SlotBodySize = 64 * 1024,
};
const string basePassword = "replace-with-a-strong-password";

string recoveryCode;
using (var vault = Vault.Create(
    vaultPath,
    activatedPassword: basePassword,
    activatedBaseIndex: 0,
    config: config))
{
    // Display this once and store it somewhere safe. It is not saved in plaintext.
    recoveryCode = vault.TakeRecoveryCode();

    vault.SaveSlot(
        baseIndex: 0,
        slotIndex: 0,
        Encoding.UTF8.GetBytes("hello"),
        SlotMediaType.Text);

    using var session = vault.UnlockBase(0, basePassword);
    var slot = session.ReadSlotWithInfo(0);
    Console.WriteLine($"Slot 0: {slot.Info.Type}, {slot.Info.Length} bytes");
}

// A later process can reopen the vault with the recovery code and Base password.
using (var reopened = Vault.Open(vaultPath, recoveryCode))
using (var session = reopened.UnlockBase(0, basePassword))
{
    var data = session.ReadSlot(0);
    Console.WriteLine(Encoding.UTF8.GetString(data));
}
```

`Vault.Create` produces the one-time recovery code; the Base password protects
the Base's ML-KEM private key. Writing to a Base that has never been activated
is possible with only its public key, but that data is permanently unrecoverable.

### `.sntex` whole-vault exchange

`SntexExchange.ExportVault(vault, outputPath)` exports a whole vault into a
platform-neutral `.sntex` file and returns a one-time 256-bit exchange key.
`SntexExchange.ImportVault(...)` imports it into a newly created native vault
on the target platform, preserving Base passwords while generating a new header
key, recovery code and random Slot mapping. `.sntex` uses one streaming
AES-256-GCM encryption per export with a fresh random salt/nonce and HKDF key
derived from the one-time exchange key; it strips `.snt`/`.sntw` envelopes,
Keystore/CNG/auto-unlock wraps, timestamps, paths and platform metadata. See
[SNTEX.md](https://github.com/WinFunan/ShotNoTrack/blob/main/SNTEX.md) for the
wire format and security notes.

### File timestamp obfuscation

`Vault.FileTimestampObfuscation` lets a host choose the post-operation file
timestamp policy: `ManifestDefault` (existing v4 manifest-driven mtime
randomization only), `Disabled` (no timestamp changes), or `AllTimestamps`
(best-effort randomization of creation, last-access, last-write and, on
Windows, change timestamps to varied times 2–365 days in the past). The same
value can be passed to `Vault.Create`, `Vault.Open` and
`Vault.OpenWithHeaderKey`; `Vault.ApplyFileTimestampObfuscation()` applies it
immediately. Timestamp changes are best-effort and filesystem, sync, backup or
filesystem-log behavior may still retain real activity metadata.

### Envelope profiles (`.snt` / `.sntw`)

`Vault.Create(..., envelopeProfile: VaultEnvelopeProfile.Windows)` creates a
Windows-profile container (conventionally `vault.sntw`) that keeps the same
512-byte random-looking header and file geometry as the standard `.snt` v4
layout, but re-lays the header envelope to include a 268-byte inline CNG wrap
slot (recovery 76 + manifest 92 + auto-unlock 76 + CNG 268 = 512 bytes). The
non-exportable CNG private key remains in the platform key store; only its
RSA-2048 OAEP-SHA256 wrapped vault header key, metadata and a 10-byte token are
stored in the inline slot. `Vault.Open`/`Vault.OpenWithHeaderKey` auto-detect
the envelope profile from authenticated manifest decryption, and
`Vault.ReadKeystoreWrap(path, VaultEnvelopeProfile.Windows)` or the instance
`ReadKeystoreWrap()` reads the profile-appropriate keystore wrap slot. Standard
`.snt` Android/test behavior is unchanged. Cross-platform whole-vault exchange
is provided by `.sntex` (`SntexExchange`, see `SNTEX.md`); the shared Android
and Windows desktop UI exposes `.sntex` import/export entry points.

## Documentation

- [NuGet.org package](https://www.nuget.org/packages/ShotNoTrack.Core)
- [GitHub Packages feed](https://github.com/WinFunan/ShotNoTrack/pkgs/nuget/ShotNoTrack.Core)
- [Core API reference (GitHub Pages)](https://winfunan.github.io/ShotNoTrack/core-api/)
- [Project README](https://github.com/WinFunan/ShotNoTrack/blob/main/README.en.md)
- [Threat model and technical design](https://github.com/WinFunan/ShotNoTrack/blob/main/THREAT_MODEL.en.md)
- [Security policy](https://github.com/WinFunan/ShotNoTrack/blob/main/SECURITY.md)
- [Licensing](https://github.com/WinFunan/ShotNoTrack/blob/main/LICENSING.md)

## Versioning

This package is currently a `0.x` preview. The public API and vault format may
change without backward-compatibility guarantees until a `1.0` release. Each
published package version corresponds to a Git tag and source commit; see the
package's SourceLink metadata and the repository tags.

## License

`ShotNoTrack.Core` is licensed under the **GNU Lesser General Public License
v3.0 or later** (`LGPL-3.0-or-later`). The package bundles the full licence
texts and notices in `licenses/`:

- `COPYING.LESSER` — GNU LGPL v3.0
- `COPYING` — GNU GPL v3.0 (incorporated by LGPLv3)
- `NOTICE` — project and third-party notices
- `LICENSING.md` — repository-level licensing scope
- `GPL-ADDITIONAL-PERMISSIONS.md` — Google Play additional permission (only
  relevant when distributing through Google Play; not required for NuGet use)

Corresponding source is available in the
[ShotNoTrack repository](https://github.com/WinFunan/ShotNoTrack). Direct
dependencies BouncyCastle.Cryptography and
Konscious.Security.Cryptography.Argon2 are MIT-licensed and remain under their
own terms. No trademark rights are granted.
