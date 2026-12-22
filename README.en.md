<p align="center">
  <img src="ShotNoTrack/Assets/Icon.png" width="128" alt="Shot No Track logo" />
</p>

# Shot No Track

[简体中文](README.md#zh-cn) | **English** | [Bilingual README](README.md)

<p align="center">
  <a href="THREAT_MODEL.en.md">Threat Model</a> ·
  <a href="THREAT_MODEL.md">威胁模型 (ZH)</a> ·
  <a href="SECURITY.md">Security</a> ·
  <a href="LICENSING.md">License</a>
</p>

> **A local-first, plausible-deniability storage camera dedicated to leaving no trace of the photos you take — currently an Android prototype plus a Windows desktop/MSIX preview.**

Shot No Track is a privacy-camera and local encrypted-storage prototype built with **.NET 10 + Avalonia + Android / Windows**. Photos and videos go directly into a single-file encrypted container with multiple password-protected Bases and Slots. The container is designed to look like random data and to hide layout, keys, and write locations as much as possible. The Windows desktop build provides vault creation/unlock, Base operations, file import/export, USB camera photo capture and silent MJPEG AVI recording via MIT UsbCamera/MotionJPEGWriter, Windows Hello-gated Windows CNG/TPM header-key protection and MSIX packaging (Windows H.264/MP4 recording is not yet included).

> **Important:** Shot No Track has undergone multiple rounds of code self-review and fuzzing, but it is still an Android prototype and Windows desktop preview that has not yet undergone an independent security audit. The project's current high-level goal is to reach a stage where it has sufficient resources to obtain an independent security audit. **You may experimentally store some moderately sensitive material, but it is not recommended as your sole archive location at this stage.** It is not a forensic-level "leave no trace" tool. Use it only in compliance with the laws and regulations of your country or region; do not use it for unlawful purposes.

## Positioning and goals

- **Local-first**: no servers, accounts, cloud sync, or network upload; encryption and storage happen on-device.
- **Plausible deniability**: the vault does not rely on hidden files or plaintext structure; without keys it is indistinguishable from random data, and write locations (which Base/Slot) are hidden where possible.
- **A usable Android prototype**: capture, encrypted storage, sharding, unlock, preview/export, Keystore binding, and Danger Mode emergency flows are implemented, not just a cryptography demo.
- **Windows desktop/MSIX preview**: shares the same Core and Avalonia UI, provides vault creation/unlock, Base operations, file import/export, recovery-key and optional convenience auto-unlock, Windows Hello-gated TPM CNG header-key protection, USB camera capture, desktop Danger Mode emergency exit, and builds MSIX packages through Windows Desktop CI.
- **Verification-driven engineering**: integration tests, fault injection, deterministic fuzzing, weekly emulator smoke tests, Artifact Attestation for Android APKs, and least-privilege CI.

Current status: CameraX photo/silent-video capture, JPEG metadata sanitization, multi-Slot sharding, encrypted indexes, Keystore/recovery-key unlock, Danger Mode, OOBE/Settings, and CI are implemented on Android. The Windows desktop MVP implements vault/Base operations, file import/export, MSIX building, Windows Hello-gated Windows CNG/TPM header-key protection (TPM-only via `Microsoft Platform Crypto Provider`, no silent software-KSP fallback, via `IVaultHeaderKeyProtector`), desktop Danger Mode emergency exit, and USB camera photo capture/silent MJPEG AVI recording via MIT UsbCamera/MotionJPEGWriter with per-frame JPEG sanitization; H.264/MP4 recording on Windows remains planned. See the feature overview below, the [Threat Model & Mitigations](THREAT_MODEL.en.md), and the [Windows desktop/MSIX guide](WINDOWS.md) for details.

## Core innovations

- **Random-looking single-file vault (v4)**: the whole container is preallocated and randomly filled; it starts with a 512-byte random-looking `HeaderEnvelope` with no plaintext magic/version/layout/offsets, and the manifest, WAL, and BaseHeaders are all encrypted. Android uses `vault.snt` with the standard v4 envelope profile; Windows uses `vault.sntw` with a re-laid 512-byte envelope whose 268-byte inline CNG slot holds Windows CNG wrap data (a future "ShotNoTrack unified exchange format" is planned to reconcile the two).
- **Layered post-quantum crypto pipeline**: HK uses HKDF domain separation; Base passwords derive a KEK with Argon2id to protect ML-KEM-768 private keys; each Slot uses ML-KEM-768 to encapsulate its own AES-256-GCM key.
- **Hidden write locations**: each Base has an encrypted random "logical Slot → physical Slot" permutation; UI, shard indexes, and APIs use stable logical Slot numbers, while unused Slots stay random bytes.
- **Crash-safe storage**: the encrypted WAL uses the AEAD tag as the commit marker and supports power-loss recovery for Slot writes/Base activation; vault creation uses a temp file + atomic rename.
- **Privacy before capture/storage**: JPEG photos are stripped of EXIF/XMP/ICC/IPTC/COM and post-EOI data before storage and again before export, keeping only a minimal orientation tag. Oversized media is sharded with an encrypted index; video recording has confirmation, Slot budgets, overflow selection, and temp-file cleanup.
- **Protections for real device threats**: optional strict Android Keystore binding (with Android 10→11+ legacy-key upgrade), external recovery key, secure keyboard, `FLAG_SECURE`, accessibility blocking, tapjacking protection (`SetFilterTouchesWhenObscured`) enabled by default, Danger Mode stress exit, and a recovery-key flow that never writes to the clipboard.

## Feature overview

| Area | Capability |
|---|---|
| Encrypted container | v4 single vault (`vault.snt` standard on Android, `vault.sntw` Windows envelope profile with inline 268-byte CNG slot), random prefill, encrypted manifest/WAL/BaseHeaders, logical→physical Slot mapping |
| Cryptography | ML-KEM-768 + AES-256-GCM + Argon2id; recovery key, Keystore per-use/time-bound auth, optional convenience auto-unlock (own risk) |
| Deniability & metadata | randomized defaults (8–20 Bases, 16 Slots/Base, 2–10 MiB/Slot) with out-of-range warning; basic screen-off cover traffic and mtime obfuscation; Windows desktop randomizes container creation/modification/access/change timestamps after container operations by default (configurable in Settings) |
| Camera & media | CameraX single JPEG + silent video; JPEG metadata sanitization; sharding/non-contiguous shards; video confirmation/Slot budget/overflow picker/near-limit warnings |
| Unlock & viewing | independent Base passwords; separate child Activity after unlock; single-Slot file import (JPEG sanitized automatically, other files encrypted as-is), Slot clearing (index Slots clear their shards too via random overwrite), only-write-empty-Slot protection; Photo/Video capture automatically uses free Slots in the current Base; photo preview/full-screen viewer; controlled export with JPEG re-sanitization |
| Danger Mode | session-only; clears sensitive UI/revokes caches; screen-off, strong shake, or releasing hold-to-enable triggers stress exit and removes app tasks |
| Privacy & accessibility | OOBE legal-use warning, privacy policy gate, Keystore recommendation, accessibility blocking by default (OOBE accessible), tapjacking protection by default (configurable in OOBE/Settings), secure keyboard, `FLAG_SECURE` |
| Windows desktop/MSIX | `ShotNoTrack.Desktop` Windows host; vault creation/unlock, Base operations, file import/export (JPEG sanitized automatically), USB camera photo (sanitized JPEG) and silent MJPEG AVI video capture via MIT UsbCamera/MotionJPEGWriter (per-frame JPEG sanitization, in-memory, no temp file, 64 MiB desktop cap; no H.264/MP4/audio), recovery key, Windows Hello-gated Windows CNG/TPM header-key protection (TPM-only, fail-closed with no silent software-KSP fallback; Windows containers are `.sntw` with CNG wrap data inline in the header's 268-byte CNG slot and no external `vault_header.cngwrap` file), convenience auto-unlock, single-instance mutex, custom container location and non-persistent location mode (in-app folder browser, no Shell MRU; manual selection each launch), window capture exclusion, Danger Mode emergency exit in the main/Base windows (cleanup then forced process exit), and an optional Danger Mode hold-F8 dead-man's switch while operating Base (release/focus loss/closing without hold triggers forced exit); declares only `runFullTrust` via XML allowlist, with no network capability declarations (not a sandbox or OS firewall); see [WINDOWS.md](WINDOWS.md) |
| Build & verification | GitHub Actions APK (Artifact Attestation applies to APKs only) / Windows MSIX (signtool-signed; no SLSA attestation yet), weekly emulator smoke, Dependabot, 76 Core tests and deterministic fuzzing |

## Building and APK

Requires the .NET 10 SDK; Android builds additionally require the Android workload and Android SDK.

```powershell
# Core tests
dotnet test ShotNoTrack.Core.Tests/ShotNoTrack.Core.Tests.csproj

# Deterministic fuzz stress run (optional scale 1-100; CI uses 1)
$env:SHOTNOTRACK_FUZZ_SCALE='20'
dotnet test ShotNoTrack.Core.Tests/ShotNoTrack.Core.Tests.csproj --filter "FullyQualifiedName~Fuzz"

# Debug APK
dotnet workload install android
dotnet build ShotNoTrack.Android/ShotNoTrack.Android.csproj -c Debug -f net10.0-android -p:EmbedAssembliesIntoApk=true
```

The Debug APK is written to `ShotNoTrack.Android/bin/Debug/net10.0-android/` (CI builds set `EmbedAssembliesIntoApk=true` and can be sideloaded with `adb install`; do not sideload Fast Deployment builds). Pushing to `main` or manually triggering **Android CI** publishes the APK in the `ShotNoTrack-android-debug` artifact.

- **Manual signed release**: only when **Actions → Android CI → Run workflow** has "release" checked; secrets (`ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS`, `ANDROID_KEY_PASSWORD`) are read only for that run. The workflow creates a signed APK, SHA-256, signing-certificate fingerprint, and a **GitHub Draft Release**; normal builds never read signing secrets.
- **Build provenance (APK only)**: Debug/Release APKs get **GitHub Artifact Attestation (SLSA build provenance)**; verify with `gh attestation verify <apk> -R WinFunan/ShotNoTrack`. Attestation does not replace APK signature verification. Windows MSIX currently has no SLSA Artifact Attestation; rely on the release SHA-256, signtool signature, and protected main/release-environment records.
- **Scheduled emulator smoke**: `.github/workflows/android-emulator.yml` runs weekly on Monday at 03:00 UTC on an API 29 emulator to verify the OOBE legal warning/privacy gate/layout collapse-expand and runs 10x fuzzing on the host; read-only permissions and no uploaded assets.
- **Supply chain**: workflows split permissions by event, pin third-party actions to full commit SHAs, and Dependabot checks Actions/NuGet weekly. See [SECURITY.md](SECURITY.md).

### Building the Windows desktop app / MSIX

The Windows desktop host does not need the Android workload; it needs the .NET 10 SDK, and packaging needs the Windows SDK `makeappx`/`signtool`:

```powershell
# Run/build the desktop host
dotnet run --project ShotNoTrack.Desktop/ShotNoTrack.Desktop.csproj -c Debug

# Build an MSIX (unsigned; pass a code-signing certificate for release)
powershell -NoProfile -ExecutionPolicy Bypass -File .github\scripts\build_windows_msix.ps1 -Runtime win-x64
```

- Regular CI uploads the unsigned `ShotNoTrack-windows-msix-unsigned` artifact; the same archive/folder includes `SelfSignAndInstallMsix.bat`, which (after allowing administrator elevation) self-signs the `.msix` in that folder, adds the certificate to the local machine trusted root and installs the package (see [WINDOWS.md](WINDOWS.md)). Signed release dispatch is accepted only from `refs/heads/main` and requires approval through a protected `release` GitHub Environment; only then are `WINDOWS_MSIX_CERTIFICATE_BASE64`, `WINDOWS_MSIX_CERTIFICATE_PASSWORD` and `WINDOWS_MSIX_PUBLISHER` read. The PFX is imported to a temporary user certificate store via SecureString, the PFX is deleted immediately, signing uses the certificate thumbprint (no password on the command line), the certificate is removed afterwards, and the workflow creates a draft Release directly without uploading a signed artifact.
- The Windows MSIX declares `runFullTrust` and no network capabilities, but it is **not an AppContainer sandbox**; the absence of network capabilities is a manifest declaration, not an enforced network-isolation boundary. The Windows workflow does not produce SLSA Artifact Attestation for MSIX, and the package includes `licenses/SOURCE-OFFER.txt` with the corresponding-source notice.
- See [WINDOWS.md](WINDOWS.md) for the desktop MVP scope, limitations, Publisher/Identity configuration, signing and installation instructions.

## Documentation

- [Threat Model & Mitigations](THREAT_MODEL.en.md) — assets/threat actors, threat matrix, detailed container/WAL/key/camera design, and known limitations (technical details moved from README)
- [SECURITY.md](SECURITY.md) — vulnerability reporting, supported versions, and security boundaries
- [PRIVACY.en.md](PRIVACY.en.md) / [PRIVACY.md](PRIVACY.md) — privacy policy
- [LICENSING.md](LICENSING.md), [LICENSE](LICENSE), [COPYING.LESSER](COPYING.LESSER), [COPYING](COPYING), [NOTICE](NOTICE) — split licensing and third-party components
- [GPL-ADDITIONAL-PERMISSIONS.md](GPL-ADDITIONAL-PERMISSIONS.md) — LGPL/GPLv3 section 7 additional permission for Google Play distribution
- [CLA.md](CLA.md) — contributor license agreement for the LGPL core
- [Windows desktop & MSIX](WINDOWS.md) — desktop MVP scope, limitations, build/sign/install, Windows Hello-gated CNG/TPM key protection and residual risks
- [Roadmap and future design](THREAT_MODEL.en.md#6-future-work-and-technical-design) — KeySlot, slot-level steganography, floating-window capture, etc.

## License

This project uses **split licensing**; see [LICENSING.md](LICENSING.md) for details:

| Part | License |
|---|---|
| `ShotNoTrack.Core/` and `ShotNoTrack.Core.Tests/` | **LGPL-3.0-or-later**, full text in [COPYING.LESSER](COPYING.LESSER) (incorporating GPLv3 terms in [COPYING](COPYING)) |
| `ShotNoTrack/` (Avalonia UI), `ShotNoTrack.Android/` (Android host/platform glue), `ShotNoTrack.Desktop/` (Windows host and MSIX packaging assets) | **WinFunan Partial Licence v1.1**, full text in [LICENSE](LICENSE) |
| Documentation, build/CI configuration | WinFunan Partial Licence v1.1 unless otherwise stated |
| "Shot No Track", "WinFunan", icons, trademarks, trade dress | Trademark rights reserved by WinFunan; no trademark license granted |
| Third-party components | Their respective licenses; see [NOTICE](NOTICE) |

- **The core is LGPL-3.0-or-later**: new versions use LGPL from 2026-12-19 (previously distributed versions remain GPL-3.0-or-later). You may freely use, modify, and redistribute it; proprietary apps may link it under LGPL conditions (source/license notices, replace/relink ability, reverse engineering for debugging, etc.), and distributions must comply with LGPL/GPLv3 obligations.
- **Additional permission for Google Play**: under GPLv3 section 7 (as incorporated by LGPLv3), distribution of the core or a combined package containing it (APK/AAB) through Google Play is permitted while complying with LGPL/GPL source, notice, relinking and other obligations; it does not apply to third-party GPL/LGPL code and does not alter WFPL shell or trademark terms. Full text: [GPL-ADDITIONAL-PERMISSIONS.md](GPL-ADDITIONAL-PERMISSIONS.md).
- **The shell/UI is not under an open-source license**: commercial use, modification, and distribution of modified versions require prior explicit written permission.
- **LGPL copyleft note**: the UI references the LGPL core, so combined distribution must comply with the LGPL for the core (verify source/license notice and relinking obligations when embedding/trimming/single-file publishing Android APKs or self-contained Windows MSIX packages); separate authorization for WinFunan's official builds does not automatically apply to third parties.
- Third-party components remain under their own licenses.
