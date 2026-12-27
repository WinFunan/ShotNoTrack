# Threat Model & Mitigations

[简体中文](THREAT_MODEL.md) | [README](README.en.md) | [Security Policy](SECURITY.md) | [Privacy Policy](PRIVACY.en.md)

This document is the technical companion to the [README](README.en.md). It centralizes Shot No Track's threat model, core cryptography/storage design, implemented mitigations, residual risks, and future technical design. See [SECURITY.md](SECURITY.md) for vulnerability reporting and supported versions.

> **Important:** Shot No Track has undergone multiple rounds of code self-review and fuzzing, but it is still a prototype (Android and Windows desktop) that has not been independently security-audited. The project's current high-level goal is to reach a stage where it has sufficient resources to obtain an independent security audit. You may experimentally store some moderately sensitive material, but it is not recommended as your sole archive location at this stage. It is not a forensic-level "leaving no trace" tool and does not claim to resist adversaries with root, physical imaging, memory-forensics access, or the ability to compel passwords.

---

## 1. Positioning and Security Goals

Shot No Track is a local-first, **plausible-deniability** encrypted camera prototype: captured photos/videos go directly into a single-file encrypted container with multiple Bases (each with its own password) and Slots. The container is designed to look like random data and avoid plaintext structure that reveals layout or write locations.

### Security goals

- **Confidentiality at rest**: without the recovery key/Keystore authentication and Base passwords, the vault manifest, Base layout, Slot types, and media content cannot be read.
- **Deniable appearance**: the container is preallocated and randomly filled, with no plaintext magic, version, layout, offsets, or used/unused markers; unused Slots are indistinguishable from random bytes.
- **Write-location hiding**: logical Slot numbers are separated from physical Slot positions by an encrypted per-Base permutation; UI and APIs expose only logical Slots.
- **Crash consistency**: Slot writes and Base activation use an encrypted write-ahead journal (WAL) that can be deterministically replayed after power loss.
- **Capture privacy**: photos are sanitized before storage (EXIF/XMP/ICC/IPTC/COM and post-EOI data removed); oversized photos/videos are sharded with an encrypted index; plaintext temporary files have a defined lifecycle.
- **Key-availability boundaries**: external recovery key, optional Android Keystore biometric/lockscreen binding, and an explicitly risky optional convenience auto-unlock.
- **Device-side privacy and emergency controls**: screenshot protection enabled by default (Android `FLAG_SECURE` / Windows display-affinity capture exclusion), changeable only in Settings after a randomized-position click challenge (not in OOBE), accessibility blocking by default (with OOBE accessible), optional secure keyboard, and Danger Mode with enhanced stress options.
- **Supply-chain verifiability**: least-privilege CI, full-SHA pinned actions, Dependabot, Android APK Artifact Attestation, tests, and emulator smoke tests.

### Non-goals / not guaranteed

- Resisting root/privileged access, physical imaging, memory forensics, keyloggers, screen recorders, or full device compromise;
- Hiding write traces from flash FTL, filesystem journals, snapshots, backups, ctime, or before/after block-level imaging;
- Resisting coercion to surrender passwords or recovery keys;
- Guaranteeing that third-party dependencies, BouncyCastle's managed implementation, or the Android camera/IME/OEM stack have no vulnerabilities;
- Bypassing OS permissions, notifications, privacy indicators, or enterprise device-management policies on all devices.

---

## 2. Assets, Threat Actors, and Trust Boundaries

### Protected assets

| Asset | Description |
|---|---|
| Vault file | Single container file (default `vault.snt` v4 on Android, `vault.sntw` on Windows) containing the encrypted header envelope, WAL, BaseHeaders, and Slot records |
| Header key HK | Random 256-bit key per vault, kept only in process memory and zeroed on lock/dispose where possible |
| Recovery key | 256-bit external key shown once at creation; wraps only HK and is never stored in plaintext |
| Base passwords and private keys | Password derives a KEK via Argon2id to encrypt the Base private key; that key decapsulates the Base's Slot keys |
| Slot plaintext | Photos, videos, text, and shard indexes; decrypted into memory only after unlocking a Base |
| Keystore wrap / local key | HK wrapped by Android Keystore, or the convenience auto-unlock key file |
| UI and transient state | Passwords, recovery code, decrypted previews/text, media buffers, temporary MP4, `auto_unlock.key(.tmp)` |
| Build and release chain | Source code, CI permissions, signing secrets, APK/MSIX assets, Android APK Attestation, release notes |

### Threat actors

- **Device finder / curious local user**: has the device but lacks the vault recovery key, Base password, or lockscreen authentication;
- **Offline file analyst**: copies the vault file and performs structural analysis, brute force, or before/after imaging;
- **Forensic/physical attacker**: root, device imaging, memory dumps, chip-off, or storage-firmware access;
- **Shoulder surfer / accessibility service / screenshot tool**: observes UI through the screen, TalkBack, system IME, permission/installer/export surfaces, etc.;
- **Malicious dependency or supply-chain attacker**: tampers with build tools, NuGet packages, GitHub Actions, or release artifacts;
- **Coercion/legal compulsion**: demands that the user unlock the app or surrender recovery keys/passwords;
- **System/OEM components**: CameraX, system camera stack, system IME, notifications, vendor recents caches, etc.

### Trust boundaries

- App-private storage and the Android application sandbox;
- Android Keystore, TEE/StrongBox, and lockscreen/biometric credentials;
- CameraX/Android camera stack;
- GitHub Actions, Sigstore/Rekor, and full-SHA-pinned third-party actions;
- Third-party libraries (BouncyCastle, Konscious Argon2, Avalonia, AndroidX, etc.).

---

## 3. Threat & Mitigation Matrix

| Threat | Primary mitigations | Residual risk |
|---|---|---|
| Copy vault file and read structure/media | v4 random-looking HeaderEnvelope; encrypted manifest/WAL/BaseHeaders; full Slot AEAD; random unused Slots | File size, ctime/atime, write timing, snapshots, and block-level diffs still leak activity patterns; weak Base passwords can be tested offline after HK is obtained |
| Determine which Base/Slot was written | Encrypted random logical→physical Slot permutation per Base; no used markers; random unused records | Mapping is static for a Base's lifetime today; before/after block-level imaging can still locate changed regions |
| Power loss during write/activation | Encrypted WAL with AEAD tag commit marker; ordered `Flush(true)`; idempotent replay; vault creation via temp file + atomic rename | Multi-Slot media write is not one transaction; relies on `fsync` and storage firmware honoring flushes; WAL is not replicated |
| Offline Base-password guessing | Argon2id (m=32 MiB, t=3, p=4) with per-Base salt/KEK; unactivated Base key encrypted with a discarded random key | Parameters are public and conservative; consider raising Argon2 memory for high-value data; weak passwords remain guessable offline, especially after HK compromise |
| Post-quantum risk | Per-Slot ML-KEM-768 encapsulation of the shared AES key; AES-256-GCM record encryption | ML-KEM uses BouncyCastle's managed implementation without an independent implementation/side-channel audit; HK/recovery key remain symmetric 256-bit secrets |
| Photo metadata (device/time/GPS etc.) | `JpegSanitizer` rebuilds JPEG before the in-process bridge: drops APPn/COM (EXIF/XMP/ICC/IPTC/comments/thumbnails) and post-EOI data, keeps only a minimal orientation tag (2–8); re-sanitizes on export | Export filenames include timestamps and Slot numbers; MP4 container metadata (`moov/mvhd/udta` creation time/encoder tags) is not yet sanitized; CameraX/system camera stack may keep temporary buffers |
| Plaintext temporary video remnants | Startup synchronous sweep of `snt-rec-*.mp4`; wait for Finalize, close Recorder, then read/overwrite/delete; `OnDestroy` still handles Finalize with a 2-second fallback; Danger exit waits for cleanup completion with only a 30-second safety valve | Safety-valve/force-kill/failed cleanup relies on next-launch sweep; flash FTL/filesystem logs may retain old blocks |
| Auto-unlock local key remnants | Off by default with risk confirmation; user-only file permissions, atomic temp replacement, overwrite before delete; startup/read cleanup of `.tmp` | Anyone who can read app-private files can bypass the recovery key; Danger Mode cache revocation cannot stop convenience auto-unlock (user-accepted risk) |
| Recovery-key leakage | Shown once; clipboard copy button removed and app never writes it to system clipboard; display cleared after confirm; recovery-code input masked | User transcription/screenshot may leak it; managed `string` cannot be reliably zeroed; losing the recovery key with an invalid Keystore makes HK unrecoverable |
| Keystore binding degradation/invalidation | Non-exportable AES-256-GCM, StrongBox preferred; Android 11+ per-use auth, Android 10 time-bound; Android 10→11+ detects legacy keys and re-authenticates to upgrade; invalidation detection/deletion; 5s resume-wait timeout and destroy cancellation; fallback to recovery key | Keystore wrap update is not a WAL transaction; Android 10 has a 30-second auth window; 15-minute in-process cache is not per-operation auth; instrumentation tests are missing |
| Shoulder surfing, screenshots, recents residue | Screenshot protection enabled by default (`FLAG_SECURE` on Android Activities/camera dialogs; Windows `SetWindowDisplayAffinity` capture exclusion on app windows), changeable only in Settings after clicking four randomly placed numbered targets in order with full reset on any wrong click; Danger Mode clears UI, revokes cache, removes app tasks, and terminates the process; enhanced strong-shake/hold-to-enable stress exit | User can disable protection via Settings challenge, after which system screenshots/recording/recents may capture content; some OEM recents/launchers cache old cards; OS/capture drivers, remote desktop, VMs, external cameras or privileged event injection can bypass in-app protection; best-effort |
| Accessibility service scraping | Default `importantForAccessibility=NoHideDescendants` on DecorView/content covering main UI, Base, camera, and dialogs; OOBE remains accessible for disabling; can be turned off in Settings | Best-effort standard API; system IME, system permission/installer/export surfaces, Toasts, root/privileged tools, and screen capture are outside the app's control |
| Tapjacking / overlay-obscured touches | Android `filterTouchesWhenObscured` enabled by default on DecorView/content of the main, Base, camera and OOBE windows plus camera dialogs, discarding touches obscured by another app's overlay; can be turned off in OOBE or Settings | Best-effort standard touch filtering; does not hide or block other apps from drawing overlays; platform-trusted windows such as the system IME and trusted accessibility overlays are still subject to Android's own trust rules; no protection when disabled |
| Leakage via errors, logs, or external links | UI uses fixed localized error messages without raw exception text; detailed logs only in Debug; Release logs generic messages; browser only allows `https://github.com/WinFunan/ShotNoTrack/...` and checks resolvable Activity; recovery key never enters clipboard | Debug logs may still contain diagnostics and should not be distributed in sensitive environments; external browser/system web behavior is outside app control |
| Supply-chain/build tampering | Workflows split `build` (`contents: read`), `attest`, and `release`; Windows signed releases are allowed only from main with protected `release` environment approval, using temporary certificate-store thumbprint signing and cleanup; full-SHA pinned actions; weekly Dependabot for Actions/NuGet; signing secrets only read on manual release, keystore `chmod 600` and deleted afterwards; Android APK Artifact Attestation | Third-party dependencies/runners/base images may be compromised; Attestation proves Android APK origin/build chain but does not replace APK signature verification; Windows MSIX currently has no Attestation; Dependabot updates need human review |
| Coercion/compelled unlock | Danger Mode stress exit reduces plaintext exposure during inspection; external recovery key and deniable container design | Does not guarantee resistance to compelled password/device disclosure; screen-off/shake exit may be blocked or observed by an adversary |
| Lawful-use abuse | Prominent legal-use warning at the top of OOBE stating the app must not be used for matters violating local laws/regulations | Currently a display-only notice rather than a required confirmation checkbox, and not a legal-compliance guarantee |

---

## 4. Core Design and Implementation

### 4.1 Container and header envelope

The entire vault is a **preallocated, randomly filled** single file. Each Base is a logical region, and each Slot is a fixed-size record. Unused Slots keep random bytes, with no "used/unused" marker.

The file no longer starts with a plaintext magic, version, layout, offsets, or flags. A v4 vault starts with a fixed 512-byte randomly padded **Header Envelope**; without HK, the entire prefix is indistinguishable from random data:

```text
HeaderEnvelope (512 B, looks random)
  ├─ Recovery wrap (76 B): salt + nonce + AES-256-GCM(HK) + tag
  ├─ Keystore wrap slot (60 B): HK wrapped by Android Keystore, or random bytes when disabled
  ├─ Encrypted manifest (12 + 64 + 16 B): v4 manifest encrypted with HK
  ├─ Optional Auto-unlock wrap (76 B, in former random padding): HK wrapped by a local key; random unless enabled
  └─ random padding
```

- **Header key HK**: random 256-bit key generated per vault, kept only in process memory and zeroed on lock/dispose.
- **Recovery key**: random 256-bit external key generated at creation and shown exactly once (16 groups of 4 hex digits); wraps only HK; never stored in plaintext; no copy button and never written to the system clipboard; unlock input is masked.
- **Strict Keystore binding**: off by default; can be kept as an OOBE recommendation (enabled after the first vault is created and its recovery key is confirmed) or enabled manually in Settings. Android 11+ uses per-use auth keys (biometric or device credential); Android 10 uses a 30-second auth-validity key with BiometricPrompt. On Android 10→11+ upgrade, legacy time-bound keys are detected and upgraded to per-use keys after re-authentication at the next Keystore unlock; failure clears the wrap and falls back to the recovery key. After successful auth, the app reuses the in-memory header-key cache for 15 minutes within the same process.
- **Convenience auto-unlock**: off by default and requires a risk-confirmation dialog; local key file uses user-only permissions, atomic replacement, stale `.tmp` cleanup, and best-effort overwrite before deletion. It is mutually exclusive with Keystore, and anyone who can read app-private data can bypass the recovery key.
- **Danger Mode**: session-only, not persisted; revokes the 15-minute session cache as frequently as possible on enabling, pause/background, child screens, clearing UI, operation completion, and exit. The enhanced sub-option adds strong-shake detection and a fixed hold-to-enable area on the Slot page; release/cancel/lost touch triggers stress exit. Stress exit calls `SetExcludeFromRecents(true)` on app tasks, `FinishAndRemoveTask()` + `FinishAffinity()`, waits for temporary-video cleanup (30-second safety valve), then terminates the process.
- Manifest, WAL metadata, and BaseHeaders are encrypted with HK or HKDF-derived subkeys using AES-GCM; total container cap is 4 GiB. New-vault defaults are randomized (8–20 Bases, 16 Slots/Base, 2–10 MiB/Slot); creation warns about fingerprinting/leak risk when parameters are outside the randomized range.
- v4 is incompatible with old development vaults (v1/v2/v3 or pre-mapping v4); delete and recreate them.

### 4.2 Layout example

```text
Vault = [HeaderEnvelope 512 B][Journal: encrypted header 128 B + payload][Base 00]...[Base N-1]
Base  = [EncryptedBaseHeader 8220 B = nonce 12 + ciphertext 8192 + tag 16][Slot 0]...[Slot M-1]
Slot  = [SlotHeader 1280 B][SlotBody: slotBodySize]
```

Journal payload size is `max(slotRecordSize, baseHeaderRecordSize, 4)`; the whole journal region is randomly filled at creation.

### 4.3 Transactions and write-ahead journal (WAL)

- Journal metadata (version, type, base/slot, payload length, SHA-256) is AES-GCM encrypted with an HK-derived journal key; the 128-byte journal header holds only nonce, ciphertext, tag, and random padding, with no fixed magic.
- Before writing/overwriting a Slot, randomize the journal header and flush it, write the complete Slot record to payload and flush it, then write the encrypted journal header (valid AEAD tag = commit) and flush again; after commit, write payload to the target Slot and randomize the whole region.
- `Vault.Open` decrypts the journal header with HK; only committed transactions that pass authentication are replayed. Uncommitted/torn/idle random journals fail AEAD and are ignored without touching target data.
- Base activation (re-key) uses the same transaction: the new BaseHeader record is committed to the journal, then written to the target Base and all its Slots are overwritten with random bytes. Power loss before commit leaves the old Base; after commit, recovery completes the operation.
- BaseHeaders are AES-GCM encrypted with an HK-derived per-Base-index subkey; copying a record to another Base fails authentication.
- New-vault creation writes a temp file in the same directory, calls `Flush(true)`, and atomically renames it; failures clean up the temp file.
- The journal is a fixed single-record area with no history, timestamps, sequence numbers, or operation counters; when idle it is indistinguishable from random bytes.

### 4.4 Key hierarchy and activation

```text
Recovery key (stored externally) or Android Keystore (per-use auth / Android 10 time-bound)
  └─ unwrap ──> HK (random 256-bit header key, memory only)
                  ├─ AES-256-GCM ──> v4 encrypted manifest (layout/flags)
                  ├─ HKDF ──> journal key ──> encrypted WAL metadata
                  └─ HKDF(baseIndex) ──> encrypted BaseHeader (ML-KEM public key / encrypted private key)

User password
  └─ Argon2id(salt, m=32 MiB, t=3, p=4)
       └─ KEK ──AES-256-GCM──> Base private key (ML-KEM-768)
                                  └─ ML-KEM encapsulation ──> Slot shared key (AES-256)
                                                               └─ AES-256-GCM ──> Slot meta + body
```

- Every Base gets a valid ML-KEM-768 key pair at creation; an activated Base private key is encrypted with the password-derived KEK.
- An unactivated Base private key is encrypted with a 32-byte CSPRNG key immediately discarded; no password can unlock it, but its public key is valid. Writing needs only the public key, so writing to an unactivated Base silently and permanently loses the data.
- **Activation = re-key**: because the discarded random key cannot be recovered, activation generates a new key pair, overwrites the public key, and refills every Slot in that Base with random bytes; pre-activation content becomes permanently unrecoverable. The UI must warn clearly.

### 4.5 Slot record and logical/physical mapping

```text
[0..1088)   ML-KEM-768 encapsulation (ciphertext)
[1088..1100) meta nonce
[1100..1148) AES-GCM(meta) + tag
[1148..1160) body nonce
[1160..1176) body tag
[1176..1280) random padding
[1280..)     AES-GCM(body), fixed to slot capacity (configurable)
```

An unused Slot's entire record is random bytes; without the Base private key, used and unused Slots are byte-level indistinguishable. ML-KEM decapsulation uses implicit rejection: random encapsulation yields a pseudorandom key, then AES-GCM authentication fails, so empty Slots are not mistaken for used ones.

**Logical vs physical Slots:** each BaseHeader's encrypted body contains a logical-to-physical mapping (`SlotMapVersion = 1`, a full one-byte-per-Slot permutation in the reserved random area). The UI, shard index, camera confirm/overflow picker, and all public Core APIs use stable logical Slot numbers `0..N-1`; Vault and VaultSession resolve physical offsets through the mapping. The mapping is AEAD-encrypted/authenticated with the HK-derived BaseHeader key and is unreadable without HK. The mapping is a static permutation for a Base's lifetime today; log-structured random placement/relocation later needs mutable mappings and a mapping-update transaction.

**Clearing Slots:** `Vault.ClearSlot` fills a complete Slot record with CSPRNG random bytes and overwrites the target logical slot through the existing `SlotWrite` WAL transaction (old data is preserved before commit; after commit replay yields the random record); `ScanSlots` no longer recognizes the cleared slot. `VaultSession.ClearSlot` rejects direct clearing of a `Shard`, and for an `Index` clears all shards referenced by the index first and the index last; the UI shows a confirmation dialog (including shard count/list for an index) before executing. `VaultSession.GetFreeSlots` / `IsSlotFree` report empty slots excluding all readable Slots (including Index/Shard), and `SaveSlotIfFree` only writes empty slots and rejects Index/Shard types. Clearing is not physical flash erasure; index+shard clearing is not one WAL transaction, and if interrupted the index remains until all shards are cleared, so retrying the index clear converges.

### 4.6 Camera capture, media sharding, and temporary files

- **Photo**: CameraX `ImageCapture.OnImageCapturedCallback` provides an `ImageProxy`; JPEG bytes are copied out. Core `JpegSanitizer` rebuilds the JPEG before the in-process bridge: drops all APPn/COM segments (EXIF/XMP/ICC/IPTC/maker notes/embedded thumbnails/comments) and bytes after EOI, writes canonical JFIF, and re-emits only a minimal orientation tag (2–8) when needed. The original EXIF-bearing buffer is zeroed; failed sanitation rejects the photo and never stores unsanitized data. No temp file on the photo path.
- **Video**: before recording, a dialog confirms starting Base/Slot, requires explicit max Slots (including index), warns that consecutive Slots may be overwritten, and live-estimates recording time (target ~4 Mbps, varying by scene/encoder). Limits: confirmed max Slots, 10 minutes, and `min(256 MiB, …)`; at 85% capacity or 30 seconds remaining it warns and recommends stopping. `CameraActivity` records silent MP4 to an app-private cache temp file; it waits for CameraX `Finalize`, closes the Recorder, then reads bytes into memory. On normal stop/discard it overwrites and deletes the temp file. `Application.OnCreate` synchronously cleans leftover `snt-rec-*.mp4` on startup; `OnDestroy` still handles Finalize and has a 2-second fallback; Danger Mode exit stops recording and waits for cleanup completion, with only a 30-second safety valve.
- Optional off-by-default setting pauses at the confirmed Slot budget and lets the user check extra Slots (contiguity not required); unchecked Slots are never written; if no Slots remain, only stop/discard is possible.
- Oversized photos/videos are sharded: consecutive Shard Slots store ciphertext pieces and the starting Slot receives the encrypted index last (index content itself is protected by Slot AEAD); the index supports non-contiguous/arbitrary-order Shard Slots. Multi-Slot sets are not one WAL transaction; power loss mid-way can leave partial shards or overwrite an old index (written last, so not treated as complete before commit).
- After writing, JPEG/MP4 memory buffers are zeroed. The Base screen hides shard rows, reads an index Slot to reassemble full media for preview/export, shows the free Slot count, allows text writes only to empty Slots and blocks overwriting index/shard/occupied Slots; clearing a standalone Slot requires confirmation, while clearing an index Slot explains in the confirmation dialog and overwrites the index together with all of its shard Slots (shards cannot be cleared directly); a long Toast reports exact used Slot numbers after video save.
- The Base screen supports importing files that fit in one Slot and automatically writes them to a free Slot: JPEG files (magic `FF D8 FF`) are sanitized by `JpegSanitizer` and stored as Photo; other content is stored as File (encrypted as-is, without a guarantee that embedded metadata is removed). Original filenames/paths are not stored and no plaintext temp file is written; the read stream is capped at `SlotBodySize` bytes and oversized files are rejected. The original imported file remains in its source location and is outside the app's control.
- After unlocking a Base, capture can run inside that Base: the current Base is locked and only currently free Slots are passed to CameraActivity; photos can pick a free starting Slot, videos are limited to the contiguous free range from the starting Slot, and the overflow picker lists only free Slots; before saving, the free set is rechecked, single-Slot captures use `SaveSlotIfFree`, and sharded media only uses Slots that are still empty; if space is insufficient or a target is no longer free, saving is refused. Occupied Slots (including Index/Shard) are never overwritten by automatic capture.
- Export re-runs `JpegSanitizer` for JPEG photos; video/text/other export is confirmed and written via MediaStore (`Pictures/ShotNoTrack`, `Movies/ShotNoTrack`, `Download/ShotNoTrack`). In-app video playback is not implemented yet.

### 4.7 Android platform and UI privacy controls

- **Permissions/components**: only camera and biometric permissions; `INTERNET` / `ACCESS_NETWORK_STATE` permissions merged by third-party frameworks are explicitly stripped with Manifest Merger `tools:node="remove"`, and CI verifies via `aapt2 dump permissions` that APKs contain no network permissions; `allowBackup=false`, `usesCleartextTraffic=false`, unexported activities; no storage/FGS permissions.
- **Screenshot protection (`FLAG_SECURE`)**: enabled by default; when enabled, main UI, Base screen, camera screen, and camera confirm/overflow dialogs set Secure to keep screenshots/recent-task thumbnails from exposing plaintext; camera preview/video Activity is covered too. Activities and dialogs reapply the persisted preference on create/resume. The setting may only be changed from Settings (not OOBE) after a randomized-position click challenge: four numbered circles are drawn at fresh CSPRNG positions, must be clicked 1→4 in order, and any wrong/empty click regenerates all positions and resets progress; every fifth failure freezes the challenge for 10 seconds, and once cumulative failures reach 100, every subsequent fifth failure freezes it for 1 hour. Frozen challenges ignore clicks, show the remaining wait, and reopen with the remaining freeze time; the failure count and freeze deadline are persisted locally and reset only after the challenge succeeds. A same-user or privileged attacker who can modify/delete local app data or change the system clock can bypass the freeze; this mechanism only raises the cost of repeated blind guessing. Disabling clears `FLAG_SECURE` on current and future Activities/dialogs.
- **Accessibility blocking**: default `NoHideDescendants` on DecorView/content covering main UI, Base screen, camera screen, and camera dialogs; OOBE remains accessible so screen-reader users can turn it off; configurable in Settings. This is best-effort on a standard Android API; system IME, system permission/installer/export surfaces, Toasts, root/privileged tools, and screen capture remain outside app control.
- **Tapjacking protection**: enabled by default (`tapjacking_protection.txt`, default true). Sets `FilterTouchesWhenObscured = true` (Java `setFilterTouchesWhenObscured(true)`) on DecorView/content of the main UI, Base screen, camera screen, OOBE, and camera confirm/overflow dialogs so touches are discarded while another app's overlay obscures the window; configurable in OOBE or Settings, where disabling sets it to `false` to restore the system default. This is best-effort touch filtering; it does not hide other apps' overlays and does not change Android's own trust handling for the system IME or trusted accessibility windows.
- **Recovery key and passwords**: recovery key shown once, no clipboard copy button, never written to the system clipboard, recovery-code input masked; password cleared after create/activate; explicit lock disposes the in-memory header key; Base screen clears decrypted preview/text/status on clear/dispose; optional secure keyboard writes into pinned buffers with `ZeroMemory` support.
- **Errors and logs**: UI failure messages use fixed localized text without raw exception details; detailed exception/event/path logs are Debug-only, Release logs generic messages.
- **External links**: browser restricted to HTTPS, `github.com`, path prefix `/WinFunan/ShotNoTrack/`, with resolvable Activity check.
- **Screen-off receiver**: Android 13+ uses `NotExported`; Android <13 relies on the protected system broadcast `ACTION_SCREEN_OFF`, which normal third-party apps cannot forge; state transitions are idempotent.
- **OOBE**: privacy policy must be read and checked; prominent legal-use warning at the top; Android Keystore recommended option (where available), accessibility blocking, and tapjacking protection enabled by default; start button disabled until privacy is accepted.

### 4.8 Windows desktop and MSIX

- **Reuse and isolation**: the Windows host `ShotNoTrack.Desktop/` reuses the same `ShotNoTrack.Core` and shared Avalonia UI; Android-only features are hidden on desktop via `PlatformServices` capability flags, and platform glue lives only in the desktop project.
- **No network capability**: the MSIX manifest is parsed as XML and validated with an allowlist: it must declare exactly one `runFullTrust` capability, and any other capability (including all network capabilities) is rejected. The packaging script and Windows CI check both manifest and package contents. Business code does not call the network (the privacy-policy link only opens an allow-listed GitHub URL in the default browser). A `runFullTrust` app runs with the current user's privileges; the absence of network capabilities is a manifest declaration, not an enforced network-isolation boundary, OS firewall, or AppContainer sandbox.
- **Window capture exclusion**: enabled by default; the main, Base and camera windows call `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` (Windows 10 2004+) before first presentation when the handle is available, falling back to `WDA_MONITOR`; if the handle is unavailable before showing, affinity is deferred until after the first frame presents, avoiding mid-first-composition affinity changes that delay pointer hit-testing until a window move or leave Windows 11 accent-border residue. On Windows 11 build 22000+, `DWMWA_BORDER_COLOR` is set to `DWMWA_COLOR_NONE` to suppress the system accent border; freshly opened windows are explicitly activated on the UI thread; fixed-size windows are fitted to the screen working area/DPI scaling so the title bar cannot move off-screen. The setting may only be changed from Settings (not OOBE) through the same four-target randomized-position click challenge; disabling applies `WDA_NONE` to tracked windows and future windows read the preference, allowing screenshots/recording. The shared random-position control is custom-drawn with CSPRNG positions, requires ordered 1→4 clicks, and resets all positions on any wrong/empty click to raise the cost of fixed-coordinate blind-input injection; every fifth failure freezes the challenge for 10 seconds, and once cumulative failures reach 100, every subsequent fifth failure freezes it for 1 hour. Frozen challenges ignore clicks, show the remaining wait, and reopen with the remaining freeze time; the failure count and freeze deadline are persisted locally and reset only after the challenge succeeds. OS version, capture drivers, remote desktop and VMs can affect capture exclusion; this is best-effort and does not guarantee blocking screenshots/recording.
- **File import/export**: import uses the system file picker and reads into memory only (capped at one Slot; temporary MemoryStream buffers are zeroed after use; original name/path are not retained and no plaintext temp file is written); JPEGs call `JpegSanitizer` on import and export; export uses a system Save dialog and plaintext exports are no longer protected by the vault. If writing/flushing an export fails, the target is deleted only when it was newly created (did not exist before); a failed overwrite of an existing user file is left in place rather than deleting the old file.
- **Container location and location persistence**: the Windows desktop build lets the user choose any folder and custom file name in OOBE, the locked screen and Settings (default file name `vault.sntw`; other file names and extensions are allowed, with non-`.sntw` extensions shown as not recommended); the default remains `%LOCALAPPDATA%\ShotNoTrack\vault.sntw`. In persistent mode the full container path (including any custom file name) is stored in `%LOCALAPPDATA%\ShotNoTrack\vault_location.txt` (the default path writes no override file). The user can enable "Do not persist the container location": only the boolean switch `vault_location_ephemeral.txt` is kept, `vault_location.txt` is overwritten with random bytes and deleted, and the container location must be chosen again on every launch; the current session's path lives in memory only. Container selection uses an in-app folder/file-name chooser, not the Windows Shell/Common Item Dialog, so it does not write `ComDlg32\LastVisitedPidlMRU`/`OpenSavePidlMRU` or other Shell recent-location history, and the picker itself stores no last location, logs, or temporary record. Preferences and the optional `auto_unlock.key` remain fixed under `%LOCALAPPDATA%\ShotNoTrack\` and do not move with the container or receive the custom path; CNG wrap data is inline in the `.sntw` container header and moves with the container. Changing locations releases any unlocked session; old-location files are not deleted, and the new location must be unlocked or created. Residual risks: the non-persistent boolean itself is still stored (without a path); path-file deletion/overwrite is best-effort and NTFS logs, snapshots or backups may retain the old path; the UI still shows the current container path (including any custom file name) during the session; Windows/Microsoft components (Defender, search indexing, backup, telemetry, etc.) may record file activity outside app control; existing recovery-key and single-vault fixed-key limitations still apply.
- **Windows camera (MIT third-party components)**: the desktop camera window uses vendored MIT `secile/UsbCamera.cs` (DirectShow capture, raw RGB24 frames) and MIT `secile/MotionJPEGWriter` `AviWriter/RiffFile`; JPEG encoding uses MIT SkiaSharp. Photos pass through `JpegSanitizer` before storage, and each video frame is PNG/JPEG-encoded then sanitized with `JpegSanitizer` before entering the AVI container. Video is silent MJPEG AVI kept entirely in memory (`NonClosingMemoryStream`, no plaintext temporary video file), bounded by the selected Slot budget and a 64 MiB cap, and stops automatically when the budget is reached; export detects `RIFF....AVI ` and uses `.avi`. In an unlocked Base the window lists only free Slots, and the shared ViewModel still re-validates free Slots before saving; the window uses capture exclusion and cancels/closes on deactivation in Danger Mode. Desktop does not capture audio and does not provide H.264/MP4 encoding (Media Foundation/Vortice could be added later); DirectShow/UVC visibility depends on device drivers and Windows camera privacy settings. App code bounds camera-reported dimensions/frame lengths (160×120 through 3840×2160 with checked/64-bit arithmetic) and rejects invalid `BufferLen`; vendored UsbCamera adds local hardening patches for frame-size/stride limits, `BufferCB` length validation, and `AM_MEDIA_TYPE`/capability-buffer try/finally cleanup with `cbFormat`-based freeing (still MIT-licensed, no longer byte-identical to upstream). Frame, Skia encoding and AVI buffers are zeroed after use, but the vendored UsbCamera's most recent managed frame buffer and DirectShow driver buffers cannot be fully wiped by the app.
- **Danger Mode / shutdown**: the desktop build adds "Emergency exit (Danger Mode)" buttons to the main and Base operations windows (visible only on desktop when Danger Mode is enabled), invoking `PlatformServices.DangerStressTrigger.Trigger()`. Cleanup clears the header-key cache, disposes the main/Base ViewModels (closing vault handles and zeroing pinned buffers), closes windows, requests Avalonia lifetime shutdown, and then calls `Environment.Exit(0)` after a short grace period so immutable recovery-key strings and frame/AVI buffers are not left to GC finalization. Normal main-window close disposes the vault/Base session and decrypted UI; deactivation clears the header-key auth cache while Danger Mode is enabled. The opt-in desktop "hold F8 while operating Base" sub-option (persisted `danger_pc_hold_key.txt`, default off) starts the Base window with content disabled; a tunnel KeyDown handler on the Base window enables operations while F8 is held, and KeyUp, window deactivation (for example Alt+Tab or system file/camera dialogs), or closing without an active F8 hold triggers the same `DangerStressTrigger` forced-exit path; closing while F8 is held performs normal cleanup. It is an application-level key/focus dead-man's switch, not physical key verification; input injection, event suppression or blocking process termination by a malicious same-user process is not covered, and F8 is fixed. Desktop still does not watch for screen lock/off or suspend, and Android-style strong-shake/multi-touch hold-to-enable options remain hidden. A named mutex `Local\ShotNoTrack_Desktop_Singleton` prevents concurrent same-session desktop instances from writing the current container file (default `vault.sntw`, whose header holds the inline CNG wrap slot); a second GUI instance shows a message and exits, while self-test modes do not hold the GUI lock.
- **Platform key protection (Windows CNG/TPM, Windows Hello-gated)**: `WindowsCngHeaderKeyProtector` implements `IVaultHeaderKeyProtector` and `IHeaderKeyProtectorInfo`. The production path allows **only** `Microsoft Platform Crypto Provider` (TPM): it creates a non-exportable RSA-2048 persisted key (`Key Usage=Decrypt`, `Export Policy=0`, fixed key name `ShotNoTrack_VaultHeader_v4`) and never silently falls back to `Microsoft Software Key Storage Provider`; if TPM is unavailable or TPM key creation fails, it fails closed and keeps using the recovery key. Every wrap/unwrap first requests Windows Hello on the UI thread through WinRT `UserConsentVerifierInterop.RequestVerificationForWindowAsync(activeHwnd, …)`; if Hello is unconfigured, unavailable, cancelled or fails, wrap throws `OperationCanceledException` and unwrap returns null, both falling back to the recovery key. Settings provides a default-off persisted compatibility option (`cng_no_presence_compat.txt`) that lets the user explicitly bypass the Windows Hello presence prompt for systems where Hello cannot be configured (for example accounts without a password); it keeps the TPM-only Platform Crypto Provider restriction and never enables a software KSP, but the UI shows a persistent risk warning because application-level user-presence gating then depends only on the user having opted in. OOBE does not expose or auto-enable this compatibility mode. Wrapping uses RSA-OAEP-SHA256 over a 44-byte plaintext (payload version + provider id + 10-byte random token + 32-byte vault header key). The 268-byte inline CNG slot in the `.sntw` header stores version (1) + provider id (1) + token (10) + RSA-2048 OAEP ciphertext (256); there is no external `vault_header.cngwrap` sidecar file and no separate wrap-file ACL. Unwrap requires the inline slot provider to be allowed, RSA-OAEP decryption success, and constant-time verification of the decrypted payload version, provider and token against the slot metadata before releasing the header key; tampering with provider/version/token/ciphertext is rejected. UI status shows the actual provider (hardware-backed/software fallback); software KSP is reserved for the isolated `--self-test-cng` diagnostic constructor (`requireUserPresence:false, allowSoftwareFallback:true`) and is not exposed in production UI. Failed key creation attempts to clean up unfinalized/orphan key objects with `NCryptDeleteKey`; disabling protection clears the inline CNG slot with random bytes and deletes the CNG key from both providers, and creating a new vault deletes old CNG keys while the new header starts with a random slot. **Residual limitation**: the Windows Hello gate is an application-level user-presence check, not provider-enforced fresh cross-process authorization on each TPM/KSP key operation; a malicious same-user process may still call the CNG key APIs directly. Inline CNG slot writes are still not a WAL transaction, and the CNG key name/slot remain single-vault fixed (copying `.sntw` to another machine still requires the recovery key because the TPM key is machine-bound). Optional convenience auto-unlock (local key) is mutually exclusive with CNG and remains an explicit security trade-off.
- **Windows container format (`.sntw`) and unified exchange format**: the desktop host creates `.sntw` containers with the default file name `vault.sntw` (custom file names and extensions are allowed, with non-`.sntw` extensions not recommended; Android keeps `vault.snt` v4). Both use the same 512-byte random-looking outer header envelope and identical journal/Base/Slot geometry, but `.sntw` re-lays out the envelope as recovery wrap (76) + encrypted manifest (92) + auto-unlock wrap (76) + inline CNG slot (268) = 512 bytes. The CNG private key is never stored in the container; only its RSA-OAEP wrapped header key and metadata are inline. Core auto-detects the envelope profile from successful manifest authentication, while `Vault.ReadKeystoreWrap(path, profile)` and instance `ReadKeystoreWrap()` are profile-aware. Standard `.snt` layout/tests remain unchanged. The cross-platform `.sntex` whole-vault exchange format has Core API and shared UI import/export support (see [SNTEX.md](SNTEX.md)); `.snt` and `.sntw` remain the native Android/Windows containers, while cross-platform exchange uses `.sntex`.

### 4.9 Build, supply chain, and testing

- **Workflow permission split**: Android `build` has only `contents: read`; `attest` gets `id-token: write`/`attestations: write` and `actions: read` only on non-PR events; `release` gets `contents: write` and `actions: read` only on manual release. Windows `windows.yml` normal `build` has only `contents: read` and never reads signing secrets; the `release` job runs only for manual dispatch from `refs/heads/main` after approval through a protected `release` GitHub Environment, with `contents: write`; a release dispatch from any other ref fails at the start of build. All checkouts set `persist-credentials: false`.
- **Signing/release**: release signing secrets are read only on main's manual `workflow_dispatch` release after `release` environment approval (scope `WINDOWS_MSIX_*` secrets to that environment and require reviewers); the Android keystore is base64-decoded, `chmod 600`, and deleted at the end; signed APKs are verified with `apksigner verify --print-certs`. The Windows release job writes the PFX under `RUNNER_TEMP`, immediately imports it into a temporary current-user certificate store via `Import-PfxCertificate` + `SecureString`, deletes the PFX, signs with the certificate thumbprint via signtool `/sha1` (no password on the command line), verifies, and removes the certificate and any leftover PFX in an `always()` step. Signed MSIX packages are not uploaded as normal Actions artifacts; the same protected job creates a draft Release directly. Draft notes include artifact SHA-256, signing-cert SHA-256, commit/run links, and explicitly state that Windows MSIX has no SLSA Attestation. The MSIX license directory includes `licenses/SOURCE-OFFER.txt` with the corresponding-source notice.
- **Packaging and timestamp validation**: the MSIX packaging script and Windows CI parse `AppxManifest.xml` as XML with a capability allowlist requiring exactly one `runFullTrust`; the default timestamp URL is `https://timestamp.digicert.com`, and both packaging and standalone signing scripts reject any non-`https://` timestamp URL.
- **Supply chain**: third-party Actions are pinned to full commit SHAs with version comments; `.github/dependabot.yml` checks GitHub Actions (including pinned SHA updates) and NuGet weekly; Dependabot alerts and automated security fixes are enabled.
- **Attestation**: only Debug/Release **Android APKs** receive GitHub Artifact Attestation (SLSA build provenance), verifiable with `gh attestation verify <apk> -R WinFunan/ShotNoTrack`; it proves origin and build chain, not Android signing identity. **Windows MSIX currently produces no SLSA Artifact Attestation**; documentation and release notes must not imply that MSIX has attestation.
- **Testing**: Core xUnit integration/fault-injection/deterministic fuzzing (manifest, recovery code, random/mutated containers, sharded index, JPEG sanitizer; `SHOTNOTRACK_FUZZ_SCALE` stress multiplier); weekly emulator smoke on API 29 x86_64 verifies OOBE legal warning/privacy gate/layout collapse-expand and runs 10x fuzzing on the host; read-only, no uploaded assets.
- **Vulnerability reporting**: see [SECURITY.md](SECURITY.md); private vulnerability reporting is enabled.

---

## 5. Known Limitations and Residual Risks

1. **Not forensic-level "leaving no trace."** A single file removes inode-level "which Base was written" signals, but ctime still records when it was written; before/after block-level imaging can locate changed regions; APFS/Btrfs/ZFS snapshots, NTFS USN, and flash FTL may retain old data.
2. **Secure deletion on flash storage is impossible.** Overwriting a Slot only logically deletes old data; physical old blocks may remain. Clearing an index Slot clears shards first and the index last, each Slot using its own WAL transaction, so the group is not one transaction; after an interruption the index remains available to retry clearing the remaining shards.
3. **Camera supports single JPEGs and silent video with temporary-file and multi-Slot caveats.** Photos use CameraX directly into memory; videos write an MP4 to app-private cache. Startup synchronously sweeps leftover `snt-rec-*.mp4`; normal stop/discard waits for Finalize, closes the Recorder, then reads/overwrites/deletes; `OnDestroy` still handles Finalize with a 2-second fallback; Danger Mode waits for cleanup completion with only a 30-second safety valve. Safety-valve/force-kill/failure relies on next-launch sweep; flash FTL/filesystem logs may retain old blocks. Video has no audio; in-app playback, burst capture, thumbnail caches, and background screen clearing remain TODO. Each shard/index Slot write has WAL protection, but "index + shards" is not one transaction; the pre-record dialog and max-Slot limit bound only consecutive Slots and, without an unlocked Base, the user must confirm the range is acceptable. CameraX/system camera stack may still leave buffers/logs; MP4 metadata (`moov/mvhd/udta`, etc.) is not yet sanitized.
4. **Cover traffic is still basic.** Screen-off randomizes Slot header padding, the journal region, and areas outside encrypted BaseHeaders, and obfuscates mtime; it does not write fake Slot records or hide real Slot-body block changes. Full use still needs cover writes, excluding backups/indexes/snapshots, and avoiding logs/temp files.
5. **Power-loss recovery depends on `fsync` and storage behavior.** WAL is not a replicated/checksummed filesystem and cannot defend against flash firmware ignoring flushes, media/filesystem corruption, or malicious tampering; idle journal is indistinguishable from random bytes.
6. **ML-KEM uses BouncyCastle's managed implementation** for Android availability; implementation, constant-time properties, and performance need auditing before production.
7. **Argon2id parameters (m=32 MiB, t=3, p=4) are public and conservative.** Treating iteration counts as secret causes timing/brute-force/forgetting risks; high-value data should raise memory parameters and benchmark; use an independent keyfile/pepper if extra factors are needed.
8. **Application-layer threat model.** Primarily resists an adversary who has the device but no password/only file access; does not claim to resist device imaging, screen recording, keyloggers, or coercion to disclose all passwords.
9. **v4 hides fixed structure/layout but still has side channels.** File size, write timing, mtime/ctime, filesystem logs, snapshots, and block-level changes can leak activity patterns; hashes/lengths/layout values are no longer plaintext; weak Base passwords can be guessed offline after HK (recovery key/Keystore auth) is obtained.
10. **v4 is incompatible with old development vaults.** v1/v2/v3 and pre-mapping v4 files cannot be opened; delete and recreate them.
11. **The recovery key must be stored externally.** The app never stores it in plaintext; if Keystore is invalidated and the recovery key is lost, HK (and all Base location info) is unrecoverable. Without Keystore, every new process launch requires the recovery key; with Keystore, 15-minute in-process grace applies after auth.
12. **Timestamp obfuscation is best-effort and does not hide all metadata.** Android/manifest mode (flags bit 0, on by default) randomizes only mtime after writes/activation/recovery/cover traffic. The Windows desktop setting (default enabled, `pc_randomize_container_dates.txt`) uses `VaultFileTimestampObfuscation.AllTimestamps` to randomize creation, last-write, last-access and (via `SetFileInformationByHandle` where supported) change timestamps to varied times 2–365 days in the past after container operations; disabling it skips timestamp changes. Some filesystems, sync clients or backup tools may reject or overwrite these timestamps; directory timestamps, filesystem journal/USN logs, snapshots, backups, block-level changes and file size remain visible, randomized times may be non-monotonic/implausible, and timestamps are not guaranteed to precede the real timeline.
13. **Secure memory only shortens/reduces exposure, not memory-forensic resistant.** Long-lived keys, passwords, and recovery material prefer pinned buffers and `ZeroMemory` on Clear/Dispose; Core/UI avoid immutable `string` passwords, provide span overloads, and the secure keyboard writes to a pinned character buffer. Remaining limits:
    - With secure keyboard disabled, the system IME/TextBox still holds framework `string`s; displaying the one-time recovery key also creates a `string` (clipboard copy removed); Base screen clear drops decrypted preview/text but managed strings may remain in the GC heap;
    - Argon2id/Konscious, BouncyCastle ML-KEM internal workspaces, JNI/Keystore bridging, GC dumps, swap, or root memory reads may retain copies; `VaultSession.Dispose` reflectively wipes some fields of the pinned BouncyCastle 2.7.0 private-key object but cannot guarantee all temporary arrays;
    - Pinned buffers are not an `mlock`/non-swappable guarantee and do not defend against root/memory forensics;
    - Password buffer capacity is 1024 chars and recovery-code input 512 chars; excess is not stored (passwords truncate, recovery codes may become format-invalid).
14. **15-minute cache and Android 10 window are not per-operation auth.** Within the same process, the in-memory header-key cache is reused for 15 minutes after successful auth; Android 10 uses a 30-second Keystore auth-validity key, while Android 11+ uses per-use CryptoObject binding. A controlled unlocked process or time window does not get per-operation re-authentication.
15. **Keystore/CNG wrap-slot updates are not WAL transactions.** Enabling/disabling/upgrading Android Keystore overwrites the 60-byte wrap slot and calls `Flush(true)`; Windows CNG protection overwrites the 268-byte inline `.sntw` CNG slot and calls `Flush(true)`. Power loss during either write can tear the slot, causing platform-key unwrap to fail and fall back to the recovery key (recovery wrap is unaffected). If the recovery key is also lost, HK is unrecoverable.
16. **Fixed single-vault design.** Android uses one `vault.snt` with one fixed Keystore alias `shotnotrack_vault_header_v4`; Windows uses one container file (default `vault.sntw`, custom file name allowed) with one fixed CNG key name `ShotNoTrack_VaultHeader_v4`. Multi-vault support later needs per-vault aliases/key names and matching delete/detection logic; cross-platform whole-vault exchange is handled by `.sntex` (Core API and shared UI import/export implemented), while the native `.snt`/`.sntw` containers continue to coexist.
17. **Android Keystore platform glue lacks instrumentation tests.** StrongBox fallback, Android 10/11+ branches, auth cancel/failure, invalidated-key deletion, Android 10→11+ legacy time-bound key detection/upgrade/fallback, destroyed/timeout resume-wait cancellation, and Back interception on the recovery-key dialog rely on compile checks and manual verification; add Android instrumentation tests or platform service doubles.
18. **Convenience auto-unlock is an explicit security trade-off.** When enabled, `auto_unlock.key` plus the Auto-unlock wrap can bypass the recovery key to unlock HK; anyone able to read app-private data or control the device gains header access. It does not replace Base passwords; uninstalling/clearing data loses the local key and leaves the external recovery key as fallback; Danger Mode cache revocation cannot stop convenience auto-unlock (user-accepted risk); it is mutually exclusive with Keystore.
19. **Accessibility blocking is best-effort on standard Android APIs, not hard isolation.** With blocking on, Settings is also hidden from accessibility services and can only be turned off visually or in OOBE by a sighted user; system IME, system permission/installer/export surfaces, Toasts, root/privileged tools, and screen capture are outside app control; enabling the in-app secure keyboard is recommended for sensitive input.
20. **Legal-use warning is display-only.** The OOBE warning reminds users to comply with local laws/regulations; it is currently not a required confirmation checkbox and is not a legal-compliance guarantee.
21. **Current Windows desktop scope and limitations.** Windows Hello-gated TPM-only CNG header-key protection with an inline `.sntw` CNG slot, a single-instance mutex, main/Base Danger Mode emergency exit (cleanup then forced process exit), an opt-in desktop hold-F8 Base dead-man's switch sub-option (release/focus loss/closing without hold triggers forced exit; application-level key/focus gate only, fixed F8, not physical key verification or protection against malicious same-user input injection/event suppression/blocking exit), per-frame JPEG sanitization and camera dimension/frame-length bounds are implemented. Screen-lock/suspend auto-exit and strong-shake stress are still not implemented; window capture exclusion is best-effort; MSIX `runFullTrust` is not a sandbox, the absence of network capabilities is only a manifest declaration, and Windows MSIX has no SLSA Artifact Attestation. Windows camera capture uses vendored MIT DirectShow components (UVC/DirectShow devices; Media-Foundation-only internal cameras may not appear), records silent MJPEG AVI with a 64 MiB cap and has no H.264/MP4/audio; hardware capture, camera drivers/system camera stack and vendored frame buffers may still leave logs/buffer residue; camera access depends on Windows privacy settings; vendored UsbCamera has local bounds/cleanup hardening but physical-camera validation was not possible in this environment. Windows CNG/TPM protection still has residual risks: the Windows Hello gate is an application-level user-presence check, not provider-enforced fresh cross-process authorization on each key operation, so a malicious same-user process may still call the CNG key APIs directly; if TPM is unavailable or key creation fails the app fails closed to the recovery key (no silent software-KSP fallback; software fallback is only used by the isolated self-test constructor); the CNG wrap data is now inline in the `.sntw` header, but the TPM key is machine-bound, so copying the `.sntw` to another machine or invalidating the key still requires the recovery key; RSA-2048/OAEP-SHA256 and CNG interop have not undergone an independent audit; the fixed single-vault design uses one fixed CNG key name and the inline slot; writing the CNG slot is not a WAL transaction; forced Danger Mode exit only guarantees process termination, not physical erasure of OS/firmware caches. The default `vault.sntw`/config/optional `auto_unlock.key` live under `%LOCALAPPDATA%\ShotNoTrack\` (CNG wrap data is inside `vault.sntw`) and uninstalling the MSIX does not guarantee deleting them; convenience auto-unlock has the same local-key trade-off as Android (it can bypass the recovery key). See [WINDOWS.md](WINDOWS.md).

---

## 6. Future Work and Technical Design

### Completed core milestones

- [x] Fully managed ML-KEM-768 (BouncyCastle) replacing RSA
- [x] Android CameraX photo/silent-video capture; JPEG metadata sanitization (capture + export)
- [x] Configurable Base count / Slots per Base / Slot capacity (v4 encrypted manifest, randomized defaults, out-of-range warning)
- [x] v4 random-looking header envelope: recovery key + optional Android Keystore binding with auto-upgrade; encrypted manifest/WAL/BaseHeaders
- [x] Logical vs physical Slot separation (encrypted per-Base permutation; static today)
- [x] Media sharding and encrypted index (non-contiguous shard Slots, overflow picker, export)
- [x] Encrypted WAL, atomic creation, fault-injection/integration/deterministic fuzzing
- [x] Basic screen-off cover traffic and automatic mtime obfuscation
- [x] Secure memory (pinned buffers, `ZeroMemory`, span APIs, secure keyboard)
- [x] OOBE legal-use warning/Keystore recommendation/accessibility blocking; Danger Mode stress exit and recents removal
- [x] Weekly emulator smoke tests, Android APK Artifact Attestation, pinned action SHAs, and Dependabot

### Next steps

- [ ] KeySlot redesign and slot-level steganography (below)
- [ ] Log-structured random placement inside the single container + encrypted index to reduce block-level localization
- [ ] Full cover traffic (fake Slot writes / log-structured layout), backup/index exclusion
- [ ] Screen mask, background screen clearing, further reducing system/app logs and temporary files
- [ ] Android instrumentation tests (Keystore/BiometricPrompt, Activity/UI, multi-touch hold-to-enable, temp-file lifecycle)
- [ ] Streaming AEAD for video (reduce plaintext temp-file lifetime) and MP4 metadata sanitization
- [ ] Argon2id parameter benchmarking and configurable hardening

#### Floating-window capture (foreground service)

- [ ] Use a foreground service with `foregroundServiceType="camera"` to host CameraX, with a floating window for preview/shutter
- [ ] Permissions/compliance: `FOREGROUND_SERVICE_CAMERA`, `POST_NOTIFICATIONS`, `SYSTEM_ALERT_WINDOW`; start only from a visible Activity
- [ ] After the Activity ends, a Service keeps holding the camera and vault; remove floating window/notification on stop/close
- [ ] Verify Android 15/16 background start restrictions, FGS notifications, camera green dot/Privacy Dashboard, OEM background policies
- [ ] Position as "quick capture without leaving the current app"; do not promise bypassing screen time or hiding camera-use traces

#### KeySlot and slot-level steganography (replacing the reserved-area approach)

> Design goals only, not yet implemented. The current implementation is still a single Base key + v4 encrypted header envelope + slot record format.

**KeySlot**

- [ ] Each Base has exactly 8 independent KeySlots, always present, equal-length, and randomly filled; used/unused status and type are indistinguishable at the byte level
- [ ] Each KeySlot unlocks the **same Base master key** through its own independent factor (passphrase/KDF, etc.); Basic delivers only the master key, while Credential additionally delivers extra data (which may be decoy data)
- [ ] Basic/Credential types and flags live inside AEAD ciphertext; no plaintext type bit; unused and wrong factors follow the same failure path
- [ ] Migrate the current Base-key logic to Basic KeySlot; unreleased version, no compatibility migration needed
- [ ] KeySlot capacity explicitly chosen by the user from **8 MiB / 16 MiB / 32 MiB** with **no default**; evaluate storage/initialization cost of 8 × capacity × Base count
- [ ] Credential Slots may carry steganographic Slot metadata (index/length/type/derived seed, excluding keys), nested encrypted Slot keys, and other extra data; oversized extra data goes into nested Slots
- [ ] Decoy Credential Slots are self-consistent and unlock to decoy nested content; size/structure does not reveal real-vs-decoy differences

**Slot-level steganography**

- [ ] Drop the 32 MiB per-Base reserved hidden area; steganographic content lives only in ordinary Data Slots
- [ ] Stego Slots do **not** use Base public-key encapsulation; use an independent whole-Slot AEAD key with no plaintext magic/header/length; empty and stego Slots are byte-level indistinguishable
- [ ] Stego factor comes directly from outside (user input, external key, image steganography, etc.), not derived from the Base master key; optionally encrypt the factor with the Base master key as an extra layer (not the sole factor)
- [ ] **Steganography must be manually designated by the user after capture**, not selected/preallocated before capture, to avoid leaking intent through UI/write paths
- [ ] After unlocking Credential, only stego Slot metadata (index/length, etc., excluding keys) is visible; stego Slot keys are derived from the external factor + Credential metadata via HKDF or similar (two factors)
- [ ] Nested encrypted Slots: Credential carries nested Slot keys; limit max depth, forbid cycles, independent AEAD key/nonce per layer, fixed size
- [ ] Image/external carrier only carries the factor, not content; evaluate carrier recompression/loss, backups, and optional Shamir shares
- [ ] Evaluate before/after block-level imaging, ctime, flash residue, metadata exposed after Credential unlock, and coercion scenarios; do not treat steganography as the core deniability boundary

---

## 7. Related Documents

- [README](README.en.md) — positioning, core innovations, build and usage entry points
- [SECURITY.md](SECURITY.md) — vulnerability reporting, supported versions, security boundaries
- [PRIVACY.en.md](PRIVACY.en.md) — privacy policy
- [WINDOWS.md](WINDOWS.md) — Windows desktop capabilities, MSIX packaging/signing, CNG/TPM key protection, and the Windows Hello roadmap
- [LICENSING.md](LICENSING.md) / [NOTICE](NOTICE) — split licensing, third-party components, LGPL/GPL Google Play additional permission
