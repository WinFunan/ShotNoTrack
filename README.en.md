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

> **A local-first, plausible-deniability storage camera dedicated to leaving no trace of the photos you take.**

Shot No Track is a privacy-camera and local encrypted-storage prototype built with **.NET 10 + Avalonia**. Photos and videos go directly into a single-file encrypted container with multiple password-protected Bases and Slots. The container is designed to look like random data and to hide layout, keys, and write locations as much as possible. The app supports Android and Windows desktop, sharing `ShotNoTrack.Core` and the Avalonia UI; platform-specific implementation, builds and limitations are described in [WINDOWS.md](WINDOWS.md).

> **Important:** Shot No Track has undergone multiple rounds of code self-review and fuzzing, but it is still an early prototype and has not yet undergone an independent security audit. The project's current high-level goal is to reach a stage where it has sufficient resources to obtain an independent security audit. **You may experimentally store some moderately sensitive material, but it is not recommended as your sole archive location at this stage.** It is not a forensic-level "leave no trace" tool. Use it only in compliance with the laws and regulations of your country or region; do not use it for unlawful purposes.

## Positioning and goals

- **Local-first**: no servers, accounts, cloud sync, or network upload; encryption and storage happen on-device.
- **Plausible deniability**: the vault does not rely on hidden files or plaintext structure; without keys it is indistinguishable from random data, and write locations (which Base/Slot) are hidden where possible.
- **A usable privacy camera**: Android and Windows desktop both provide capture/import, encrypted storage, sharding, unlock, preview/export, platform key protection, and Danger Mode emergency flows, not just a cryptography demo.
- **Verification-driven engineering**: integration tests, fault injection, deterministic fuzzing, weekly emulator smoke tests, Artifact Attestation for Android APKs, and least-privilege CI.

Current status: photo/silent-video capture, JPEG metadata sanitization, multi-Slot sharding, encrypted indexes, platform key protection (Android Keystore / Windows CNG-TPM), recovery-key unlock, Danger Mode, OOBE/Settings, and CI are implemented on Android and Windows desktop; see [WINDOWS.md](WINDOWS.md) for platform differences, Windows build/MSIX/InnoSetup and validation status. See the feature overview below and the [Threat Model & Mitigations](THREAT_MODEL.en.md) for details.

## Core innovations

- **Random-looking single-file vault (v4)**: the whole container is preallocated and randomly filled; it starts with a 512-byte random-looking `HeaderEnvelope` with no plaintext magic/version/layout/offsets, and the manifest, WAL, and BaseHeaders are all encrypted. The container envelope is selected per platform: Android uses `vault.snt` with the standard v4 envelope profile; Windows desktop uses the `.sntw` container profile (see [WINDOWS.md](WINDOWS.md)).
- **Layered post-quantum crypto pipeline**: HK uses HKDF domain separation; Base passwords derive a KEK with Argon2id to protect ML-KEM private keys; each Slot uses ML-KEM to encapsulate its own AES-256-GCM key. ML-KEM-768 and standard Argon2id (32 MiB, 3 iterations) are the defaults; a new vault may optionally select vault-wide ML-KEM-1024 and enhanced Argon2id (64 MiB, 4 iterations), both creation-only with explicit performance warnings before switching.
- **Hidden write locations**: each Base has an encrypted random "logical Slot → physical Slot" permutation; UI, shard indexes, and APIs use stable logical Slot numbers, while unused Slots stay random bytes.
- **Crash-safe storage**: the encrypted WAL uses the AEAD tag as the commit marker and supports power-loss recovery for Slot writes/Base activation; vault creation uses a temp file + atomic rename.
- **Privacy before capture/storage**: JPEG photos are stripped of EXIF/XMP/ICC/IPTC/COM and post-EOI data before storage and again before export, keeping only a minimal orientation tag. Oversized media is sharded with an encrypted index; video recording has confirmation, Slot budgets, overflow selection, and temp-file cleanup.
- **Protections for real device threats**: optional strict Android Keystore binding (with Android 10→11+ legacy-key upgrade), Windows CNG/TPM header-key protection (TPM-only, Windows Hello-gated by default, with a Settings compatibility option for no-user-presence unwrap carrying an explicit risk warning), external recovery key, secure keyboard, screenshot protection enabled by default (Android `FLAG_SECURE` / Windows window capture exclusion, configurable only in Settings after a randomized-position click challenge, not in OOBE; 5 failed attempts freeze the challenge for 10 seconds, and after 100 failures every 5 failures freeze it for 1 hour), accessibility blocking, tapjacking protection (`SetFilterTouchesWhenObscured`) enabled by default, Danger Mode stress exit, and a recovery-key flow that never writes to the clipboard.

## Feature overview

| Area | Capability |
|---|---|
| Encrypted container | v4 single vault, random prefill, encrypted manifest/WAL/BaseHeaders, logical→physical Slot mapping; Android uses `vault.snt`, Windows desktop uses `.sntw` containers (default file name `vault.sntw`, customizable) |
| Cryptography | ML-KEM-768 (default) or a creation-time, vault-wide ML-KEM-1024 option + AES-256-GCM + Argon2id (standard 32 MiB / 3 iterations by default, or a creation-time vault-wide enhanced 64 MiB / 4 iterations option); recovery key, Android Keystore per-use/time-bound auth, Windows CNG/TPM header-key protection (TPM-only, Windows Hello-gated, with a Settings no-user-presence compatibility option and risk warning), optional convenience auto-unlock (own risk) |
| Deniability & metadata | randomized defaults (8–20 Bases, 16 Slots/Base, 2–10 MiB/Slot) with out-of-range warning; basic screen-off cover traffic and timestamp obfuscation (see platform docs) |
| Camera & media | single JPEG + silent video (Android CameraX; Windows uses DirectShow USB cameras); Android camera preview supports pinch zoom applied to photo/video capture; Android audio-only recording (mono AAC `.m4a`, temporary file overwrite/delete and startup sweep, exportable); JPEG metadata sanitization; sharding/non-contiguous shards; video confirmation/Slot budget/overflow picker/near-limit warnings |
| Unlock & viewing | independent Base passwords and operations UI; single-Slot file import (JPEG sanitized automatically, other files encrypted as-is), Slot clearing (index Slots clear their shards too via random overwrite), only-write-empty-Slot protection; capture automatically uses free Slots in the current Base; photo preview/full-screen viewer; manual face/region blur for photos (export the blurred photo or save a blurred encrypted copy while keeping the original unchanged); controlled export with JPEG re-sanitization |
| Vault transfer | `.sntex` whole-vault import/export with one-time exchange keys; export requires an unlocked vault, and import creates a new vault while keeping Base passwords, the ML-KEM mode, and Argon2id parameters (standard 768 continues to export as v1; v2 Inner carries KEM and Argon2id configuration) |
| Danger Mode | session-only; clears sensitive UI/revokes caches; supports screen-off, strong shake, or releasing hold-to-enable to trigger stress exit and remove app tasks; Windows desktop provides emergency exit and the "hold F8 while operating Base" dead-man's-switch sub-option |
| Privacy & accessibility | OOBE legal-use warning, privacy policy gate, platform key-protection recommendation, accessibility blocking by default (OOBE accessible), tapjacking protection by default (configurable in OOBE/Settings), screenshot protection by default (configurable only in Settings after randomized-position click verification; 5 failures freeze for 10 seconds, and after 100 failures every 5 failures freeze for 1 hour), secure keyboard, `FLAG_SECURE`/Windows capture exclusion |
| Interface & navigation | Four-step first-run setup (privacy and terms, Vault layout, initialize Base 00, additional options); Vault and main camera as sibling destinations, Android left-half swipe drawer, Windows landscape window with expandable icon rail; modern shutter, focus, and selector controls |
| Simple mode | OOBE-only option: 4 equal-sized albums with randomized roles and 3 total-space presets; captures first enter a platform-protected capture buffer, the main camera writes to the buffer and reminds/blocks when space runs low; cross-album transfer and secure deletion are supported, while the two additional albums require a password to detect and open and their enabled state is never stored in metadata; "Reset or set album password" always lists the main album and both additional positions without showing which are enabled; choosing an unenabled additional position creates it with the new password, while an enabled one is cleared, leaving other albums and the buffer unchanged |
| Build & verification | GitHub Actions APK (Artifact Attestation applies to APKs only) and Windows desktop/MSIX/InnoSetup builds, weekly emulator smoke, Dependabot, 92 Core tests and deterministic fuzzing |

## Screenshots

| Windows | Android |
| --- | --- |
| ![Windows onboarding](assets/screenshots/windows-onboarding.png) | ![Android onboarding](assets/screenshots/android-onboarding.png) |
| ![Windows Vault](assets/screenshots/windows-vault.png) | ![Android Vault](assets/screenshots/android-vault.png) |
| ![Windows settings](assets/screenshots/windows-settings.png) | ![Android navigation drawer](assets/screenshots/android-drawer.png) |
|  | ![Android camera](assets/screenshots/android-camera.png) |

## Building and artifacts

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

- **Unified Android + Windows release**: trigger **Actions → Release → Run workflow** manually with one unique `release_tag` from `main` (for example `v0.1.0-preview.3`). The workflow builds the signed Android APK (reading `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS` and `ANDROID_KEY_PASSWORD` only for that run) with an Attestation, and builds the Windows InnoSetup installer. After protected `release` environment approval, it creates one draft Release and attaches the APK, Windows installer and `SHA256SUMS` together in a single upload (no per-platform tags or separate releases, compatible with immutable releases). Normal CI workflows never read signing secrets.
- **Build-time display version override (no version commit needed)**: manual `workflow_dispatch` runs of Android CI, Windows Desktop CI and Release provide `override_display_version` + `display_version` inputs. When enabled, `-p:ShotNoTrackDisplayVersion` overrides the version shown in the app UI for that build only, without changing repository files; in Release, an empty `display_version` falls back to `release_tag` without the leading `v`. This only affects UI display, not the Core NuGet version or release asset names.
- **Build provenance (APK only)**: Debug/Release APKs get **GitHub Artifact Attestation (SLSA build provenance)**; verify with `gh attestation verify <apk> -R WinFunan/ShotNoTrack`. Attestation does not replace APK signature verification. The Windows InnoSetup installer currently has no SLSA Attestation.
- **Scheduled emulator smoke**: `.github/workflows/android-emulator.yml` runs weekly on Monday at 03:00 UTC on an API 29 emulator to verify the OOBE legal warning/privacy gate/layout collapse-expand and runs 10x fuzzing on the host; read-only permissions and no uploaded assets.
- **Supply chain**: workflows split permissions by event, pin third-party actions to full commit SHAs, and Dependabot checks Actions/NuGet weekly. See [SECURITY.md](SECURITY.md).

For building the Windows desktop app, MSIX/InnoSetup packaging, signing, the self-sign/install helper and limitations, see [WINDOWS.md](WINDOWS.md).

## Documentation

- [Threat Model & Mitigations](THREAT_MODEL.en.md) — assets/threat actors, threat matrix, detailed container/WAL/key/camera design, and known limitations (technical details moved from README)
- [SECURITY.md](SECURITY.md) — vulnerability reporting, supported versions, and security boundaries
- [PRIVACY.en.md](PRIVACY.en.md) / [PRIVACY.md](PRIVACY.md) — privacy policy
- [LICENSING.md](LICENSING.md), [LICENSE](LICENSE), [COPYING.LESSER](COPYING.LESSER), [COPYING](COPYING), [NOTICE](NOTICE) — split licensing and third-party components
- [GPL-ADDITIONAL-PERMISSIONS.md](GPL-ADDITIONAL-PERMISSIONS.md) — LGPL/GPLv3 section 7 additional permission for Google Play distribution
- [CLA.md](CLA.md) — contributor license agreement for the LGPL core
- [SNTEX.md](SNTEX.md) — `.sntex` whole-vault exchange format, one-time key and anti-differential design
- [Product website (GitHub Pages)](https://winfunan.github.io/ShotNoTrack/) — product overview, dual-platform screenshots, downloads, and [privacy policy](https://winfunan.github.io/ShotNoTrack/privacy.en.html)
- [Core API reference (GitHub Pages)](https://winfunan.github.io/ShotNoTrack/core-api/) — `ShotNoTrack.Core` public API reference published from `docs/`
- [Windows desktop, MSIX & InnoSetup](WINDOWS.md) — Windows desktop capabilities, limitations, build/sign/install and validation status
- [Roadmap and future design](THREAT_MODEL.en.md#6-future-work-and-technical-design) — simple mode, KeySlot, slot-level steganography, floating-window capture, etc.

## License

This project uses **split licensing**; see [LICENSING.md](LICENSING.md) for details:

| Part | License |
|---|---|
| `ShotNoTrack.Core/` and `ShotNoTrack.Core.Tests/` | **LGPL-3.0-or-later**, full text in [COPYING.LESSER](COPYING.LESSER) (incorporating GPLv3 terms in [COPYING](COPYING)) |
| `ShotNoTrack/` (Avalonia UI), `ShotNoTrack.Android/` (Android host/platform glue), `ShotNoTrack.Desktop/` (Windows host and MSIX/InnoSetup assets) | **WinFunan Partial Licence v1.1**, full text in [LICENSE](LICENSE) |
| Documentation, build/CI configuration | WinFunan Partial Licence v1.1 unless otherwise stated |
| "Shot No Track", "WinFunan", icons, trademarks, trade dress | Trademark rights reserved by WinFunan; no trademark license granted |
| Third-party components | Their respective licenses; see [NOTICE](NOTICE) |

- **The core is LGPL-3.0-or-later**: new versions use LGPL from 2026-12-19 (previously distributed versions remain GPL-3.0-or-later). You may freely use, modify, and redistribute it; proprietary apps may link it under LGPL conditions (source/license notices, replace/relink ability, reverse engineering for debugging, etc.), and distributions must comply with LGPL/GPLv3 obligations.
- **Additional permission for Google Play**: under GPLv3 section 7 (as incorporated by LGPLv3), distribution of the core or a combined package containing it (APK/AAB) through Google Play is permitted while complying with LGPL/GPL source, notice, relinking and other obligations; it does not apply to third-party GPL/LGPL code and does not alter WFPL shell or trademark terms. Full text: [GPL-ADDITIONAL-PERMISSIONS.md](GPL-ADDITIONAL-PERMISSIONS.md).
- **The shell/UI is not under an open-source license**: commercial use, modification, and distribution of modified versions require prior explicit written permission.
- **LGPL copyleft note**: the UI references the LGPL core, so combined distribution must comply with the LGPL for the core (verify source/license notice and relinking obligations when embedding/trimming/single-file publishing Android APKs or self-contained Windows desktop packaging); separate authorization for WinFunan's official builds does not automatically apply to third parties.
- Third-party components remain under their own licenses.
