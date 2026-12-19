# Shot No Track

[简体中文](README.md#zh-cn) | **English** | [Bilingual main README](README.md)

> A camera app dedicated to leaving no trace of the photos you take — currently an **Android prototype**.

This is a plausible-deniability storage prototype built with **.NET 10 + Avalonia**.
It is not a finished product for real sensitive data, and it has not been security-audited.
The current goal is to get the core data model and crypto pipeline working and to produce
installable Android Debug APKs with GitHub Actions.

---

## Current implementation

| Item | Status |
|---|---|
| .NET 10 | ✅ |
| Avalonia 12 | ✅ |
| UI languages | ✅ Simplified Chinese / English (follows system; switchable in Settings) |
| Screen shown on launch | ✅ Configurable in Settings: main screen or camera; takes effect on next launch |
| Danger mode | ✅ Session-only (not persisted); clears sensitive UI and locks the unlocked session after capture; revokes the 15-minute auth-session cache as frequently as possible without affecting the current open screen; exits the app on screen-off |
| Danger enhanced sub-option | ✅ Optional: strong shaking triggers the same stress exit as screen-off; on the slot page, one finger must continuously hold a fixed bottom enable area outside the ScrollViewer (multi-touch; operate with another finger); releasing triggers stress exit |
| Secure keyboard & password strength | ✅ Optional in-app secure keyboard (no system IME); lightweight password strength indicator |
| Post-unlock operations screen | ✅ Unlocking opens a child Activity; the main Activity resets before navigation and reloads a locked vault state on return |
| Decrypted viewing/export | ✅ Photo slots (including reassembled sharded photos) show an in-app preview and full-screen viewer; in-app video playback is not implemented yet; export requires a second confirmation; Android 10+ saves to Pictures/ShotNoTrack via MediaStore (videos to Movies/ShotNoTrack, text/other to Download/ShotNoTrack); JPEG photos are sanitized again before export |
| Crash-safe transactions (WAL) | ✅ Fixed write-ahead journal; slot writes / base activation survive power loss; vault creation uses temp file + atomic rename |
| Android APK | ✅ Built with GitHub Actions, with GitHub Artifact Attestation build provenance |
| Single container file (randomly prefilled) | ✅ |
| Configurable base count / slots per base / slot capacity (UI defaults are randomized: 8–20 bases, 16 slots/base, 2 MiB–10 MiB per slot) | ✅ Layout inputs are collapsed by default once a vault exists; creation confirmation warns about fingerprinting/leak risk when parameters are outside the randomized range; UI notes that adding bases later is unsupported and recommends choosing a larger base count now; v4 encrypted header envelope + encrypted WAL/BaseHeader + mtime obfuscation (bit 0 enabled by default) |
| Hardware-bound vault header | ✅ Optional Android Keystore biometric/lockscreen strict binding (off by default in Settings; OOBE has a checked-by-default recommended option that prompts for authentication and enables it after the first vault is created and its recovery key is confirmed; cancel/failure falls back to the recovery key); Android 10→11+ upgrade detects legacy time-bound keys and re-authenticates to upgrade them to per-use binding after the next Keystore unlock; activity-resume waits time out after 5 seconds and cancel on destroy; 15-minute in-process auth grace; falls back to recovery key |
| Accessibility hardening | ✅ App UI is hidden from accessibility services by default (`View.importantForAccessibility=noHideDescendants`, covering the main UI, Base screens, camera screen and camera confirmation/overflow dialogs); OOBE always remains accessible so blocking can be turned off there; it can also be disabled in Settings (restoring accessibility access). Best-effort: system IME, system permission/installer/export surfaces, Toasts and root/privileged tools are outside the app's control (see limitation 19) |
| External recovery key | ✅ 256-bit recovery key shown once at creation; restores only the header key; never stored in plaintext; no copy button and never written to the system clipboard (manual transcription/print only); unlock input is masked |
| Convenient auto-unlock (own risk) | ✅ Off by default; user must enable it in Settings and confirm a risk checkbox; uses an app-private local key to auto-open the header when Keystore is disabled and the user does not want to enter the recovery key; local key file uses user-only permissions and atomic temp-file replacement, and is best-effort zero-overwritten before deletion; explicitly warns of the security trade-off and user responsibility |
| OOBE & screen-off maintenance | ✅ Privacy policy checkbox required before continuing; a prominent legal-use warning (do not use for matters violating local laws/regulations) appears at the top; automatic cover traffic and screen-off mtime-bit flip are both asked in OOBE and enabled by default; OOBE also recommends Android Keystore (checked by default where available) and enables accessibility blocking by default (while OOBE itself stays accessible) |
| New-vault confirmation | ✅ Shows estimated disk usage before creation |
| Argon2id unlocks the base private key | ✅ |
| ML-KEM-768 encapsulates each slot's AES key | ✅ Managed BouncyCastle 2.7.0 |
| AES-256-GCM encrypts slot header and body | ✅ |
| Writing requires no password (writing to an unactivated base silently loses data) | ✅ |
| Activation = regenerate keys and clear the base | ✅ |
| Post-quantum KEM | ✅ ML-KEM-768 |
| Camera capture | ✅ CameraX single JPEG (metadata-sanitized before storage: EXIF/XMP/ICC/IPTC/COM and trailing data removed, only a minimal orientation tag kept; re-sanitized on export) + silent video (photo/video mode switch); base/slot selectors and tap-to-focus in the camera screen |
| Video & slot sharding | ✅ Photos/videos larger than one slot are automatically sharded: the starting slot stores an encrypted index and the following consecutive slots store shards; the Base screen reassembles by index for reading/preview/export. Before video recording a dialog requires confirming the starting Base/slot and explicitly entering the max slots (including index), live-displays an estimated recording time, and refuses over-limit results; near size/time limits the UI warns and recommends stopping; an off-by-default Settings option can pause at the confirmed slot limit and let the user check extra slots (no contiguity required); after saving a video a long Toast reports the exact occupied slot number(s)/list; the Base screen blocks text writes to index/shard slots and shows a hint. Multi-slot writes are not one WAL transaction; video temp files are swept synchronously on startup, overwritten/deleted only after CameraX Finalize closes the Recorder, and Danger Mode exit waits (bounded) for cleanup before killing the process; camera confirm/overflow dialogs also set `FLAG_SECURE` (see limitation 3) |
| Full metadata resistance (ctime, block-level write patterns) | ⏳ Design phase |

> Note: .NET 10's built-in `MLKem` is **not supported** on Android/iOS/macOS
> (only Windows CNG and Linux OpenSSL 3.5+ are supported), so this project uses the
> **fully managed ML-KEM-768** implementation from BouncyCastle 2.7.0 to keep
> Android and CI behavior consistent.

---

## Repository layout

```
ShotNoTrack.Core/          Core container, crypto, sessions
  VaultLayout.cs           Container constants and default layout
  VaultConfig.cs           Per-vault layout manifest (bases / slots / capacity)
  VaultCrypto.cs           Argon2id + AES-GCM
  MlKem.cs                 BouncyCastle ML-KEM-768
  Vault.cs                 Container create / activate / write / unlock
  VaultSession.cs          Scan and read from an unlocked base
ShotNoTrack/               Shared Avalonia UI
  Services/                Platform camera interfaces
ShotNoTrack.Android/       Android host
  CameraActivity.cs        CameraX photo/silent-video capture
  AndroidCameraCaptureLauncher.cs
  CameraCaptureBridge.cs   In-process photo/video byte handoff
ShotNoTrack.Core.Tests/    xUnit tests
.github/workflows/         Android CI
```

---

## Building

Requires the .NET 10 SDK. Android builds additionally require the Android workload
and the Android SDK.

```powershell
# Core tests
dotnet test ShotNoTrack.Core.Tests/ShotNoTrack.Core.Tests.csproj

# Deterministic fuzz stress run (optional scale 1-100; CI uses 1)
$env:SHOTNOTRACK_FUZZ_SCALE='20'
dotnet test ShotNoTrack.Core.Tests/ShotNoTrack.Core.Tests.csproj --filter "FullyQualifiedName~Fuzz"

# Android APK
dotnet workload install android
dotnet build ShotNoTrack.Android/ShotNoTrack.Android.csproj -c Debug -f net10.0-android -p:EmbedAssembliesIntoApk=true
```

The APK is written to `ShotNoTrack.Android/bin/Debug/net10.0-android/`.

> Debug builds set `EmbedAssembliesIntoApk=true`, so APKs produced by CI can be
> sideloaded with `adb install`. Do not sideload a Fast Deployment Debug APK
> directly: it expects the IDE to push assemblies into `files/.__override__/`,
> otherwise the app crashes at startup with
> `No assemblies found ... Assuming this is part of Fast Deployment` and `SIGABRT`.

Pushing to `main` or manually triggering the workflow makes the APK available in
the `ShotNoTrack-android-debug` CI artifact.

### Build provenance (GitHub Artifact Attestation)

The workflow generates **GitHub Artifact Attestations** (SLSA build provenance) for
Debug APKs on pushes to `main` and manual non-release runs, and for signed Release
APKs on manual release runs. `pull_request` runs (including fork PRs) are not
attested, so they cannot fail for lacking OIDC/attestation write access. The workflow is
split into `build` (`contents: read` only), `attest` (`id-token/attestations: write`), and
`release` (`contents: write` only on manual release runs) jobs to keep permissions scoped by
event. Third-party actions are pinned to full commit SHAs with version comments, and
`.github/dependabot.yml` checks GitHub Actions (including pinned-SHA updates) and NuGet
dependencies weekly. See [SECURITY.md](SECURITY.md) for vulnerability reporting and security
boundaries. Attestations are signed with short-lived Sigstore certificates and bind the APK
digest to this repository, workflow, commit, and run; signing secrets are never part of them.

Verification requires the GitHub CLI (this repository is public and uses the
public-good Sigstore instance):

```bash
# APK extracted from the debug artifact zip
gh attestation verify com.shotnotrack.app-Signed.apk -R WinFunan/ShotNoTrack

# Or the signed APK downloaded from a Release
gh attestation verify ShotNoTrack-<tag>-signed.apk -R WinFunan/ShotNoTrack
```

> Attestation proves origin and build chain, not the Android signing identity; still
> compare the APK SHA-256 and signing certificate SHA-256 before installing. Artifact
> Attestations are not available for private repositories on Free/Pro/Team plans
> (Enterprise Cloud is required).

### Scheduled Android emulator smoke test

`.github/workflows/android-emulator.yml` runs weekly on Monday at 03:00 UTC and can also
be started manually via `workflow_dispatch`:

- The workflow has only `contents: read` permission, reads no secrets, and uploads no
  APK/artifact/assets;
- It runs the Core unit tests and 10x deterministic fuzzing on the host
  (`SHOTNOTRACK_FUZZ_SCALE=10`; no need to run fuzzing inside the emulator) and builds the Debug APK;
- It starts an API 29 x86_64 emulator with `reactivecircus/android-emulator-runner@v2`;
- Inside the emulator it installs and launches the app, then runs
  `.github/scripts/android_emulator_smoke.py` using `uiautomator` and key events to check
  the OOBE legal-use warning, privacy gate, default-expanded new-vault layout inputs, and
  collapse/expand toggling.

### Manually building a signed release APK

The "release" checkbox only appears when the workflow is started manually via
**Actions → Android CI → Run workflow** (`workflow_dispatch`); `push` and
`pull_request` runs always build only the Debug APK and never read signing secrets.

When "release" is checked, the workflow reads the following repository secrets,
builds a Release APK, and signs it:

| Secret | Contents |
|---|---|
| `ANDROID_KEYSTORE_BASE64` | Base64-encoded signing keystore (`.jks`) |
| `ANDROID_KEYSTORE_PASSWORD` | Keystore password |
| `ANDROID_KEY_ALIAS` | Key alias |
| `ANDROID_KEY_PASSWORD` | Key password |

The signed APK is uploaded as the `ShotNoTrack-android-release-signed` artifact
and verified with `apksigner verify --print-certs`. A missing secret, signing
failure, or missing output file fails the step.

The workflow then creates a **GitHub Draft Release** containing the signed APK,
the APK SHA-256, the signing certificate SHA-256, and links to the commit and CI
run. The release is not published automatically: review it on the repository's
**Releases** page and click **Publish release** when ready. The optional
`release_tag` dispatch input sets the tag (for example `v0.1.0`; letters, digits,
`.`, `_`, and `-` only). Leave it empty to auto-generate
`v<ApplicationDisplayVersion>-run<run_number>` (for example `v0.1.0-run123`).
Creating the draft requires the workflow to have `contents: write` permission.

Example keystore generation (never commit the keystore to the repository):

```bash
keytool -genkeypair -v -keystore shotnotrack-release.jks -alias shotnotrack \
  -keyalg RSA -keysize 4096 -validity 10000
base64 -w0 shotnotrack-release.jks > shotnotrack-release.b64
```

Put the contents of the `.b64` file into `ANDROID_KEYSTORE_BASE64`, and the
password/alias into the corresponding secrets.

> If your local NuGet is configured with a broken proxy, clear
> `HTTPS_PROXY`/`HTTP_PROXY` first or make sure the proxy is reachable.

---

## Core design

### Container

The entire vault is a **pre-allocated, randomly filled** single file. Each base is a
logical region in the file, and each slot is a fixed-size record. Unused slots keep
random bytes; there is no "used/unused" marker.

The file no longer starts with a plaintext magic, version, layout, offsets, or flags.
A v4 vault begins with a fixed 512-byte **header envelope** padded with random bytes;
without the header key the entire prefix is indistinguishable from random data:

```
HeaderEnvelope (512 B, random-looking)
  ├─ Recovery wrap (76 B): salt + nonce + AES-256-GCM(HK) + tag
  ├─ Keystore wrap slot (60 B): HK wrapped by Android Keystore, or random bytes when disabled
  ├─ Encrypted manifest (12 + 64 + 16 B): v4 manifest encrypted with HK (magic/version/baseCount/slotsPerBase/slotBodySize/flags)
  ├─ Optional Auto-unlock wrap (76 B, in former random padding): HK wrapped by an app-private local key; random bytes unless convenience mode is enabled
  └─ random padding
```

- **Header key (HK)** is a random 256-bit key generated per vault, kept only in process
  memory and zeroed on lock/dispose.
- **Recovery key** is a 256-bit external key generated at vault creation and shown exactly
  once (16 groups of 4 hex digits). It wraps only HK, does not directly encrypt base
  private keys, and is never stored in plaintext on the device. The app has no copy button
  and never writes this key to the system clipboard; transcribe or print it manually and
  store it safely. The recovery-code unlock input is masked. If the key is lost and the
  device Keystore is unavailable, the vault header cannot be recovered.
- **Strict Keystore binding** is an opt-in setting that is off by default and must be
  explicitly enabled by the user in Settings. When enabled, Android Keystore generates a
  non-exportable AES-256-GCM device key that requires biometric/lockscreen authentication
  for use; it wraps the current HK and stores the 60-byte result in the Keystore wrap slot.
  Android 11+ uses per-use auth keys (biometric strong or device credential); Android 10
  uses a 30-second auth-validity key with BiometricPrompt. A key created on Android 10 and
  carried across an OS upgrade is detected as legacy on Android 11+; after it unlocks the
  vault, the app re-authenticates and upgrades the binding to a fresh per-use key. After
  successful auth, the app skips re-authentication for 15 minutes within the same process
  (in-memory cache only; process restart clears it).
- **Convenient auto-unlock** is another opt-in, off-by-default setting for users who do not
  want Keystore and do not want to enter the recovery key on every launch: the app stores a
  random local key in its private directory and wraps HK with it in the Auto-unlock wrap. Stale
  `.tmp` key files are synchronously wiped on startup; the local key file uses user-only
  permissions and atomic replacement. It
  requires an explicit risk-confirmation dialog (convenience trade-off, consequences borne by
  the user); anyone who can read the app's private data can bypass the recovery-key
  protection. Enabling Keystore automatically disables and clears convenience mode; if app
  data is cleared/uninstalled and the local key is lost, the external recovery key remains
  the fallback.
- On launch there is no structured marker at the start of the file: if a vault file exists
  and a matching Keystore entry is detected, the app prompts for authentication before
  entering the main UI. Cancellation, failure, or an invalidated key falls back. With
  Keystore disabled, convenience auto-unlock (if enabled) opens the header automatically;
  otherwise the recovery key unlocks the header directly.
- **Danger Mode** revokes the 15-minute header-key auth-session cache as frequently as
  possible (on enabling, background/pause, entering child screens, clearing sensitive UI,
  operation completion, and exit). The currently open Vault instance keeps using its
  in-memory HK, so current use is unaffected, but subsequent Activity recreation/relaunch
  requires fresh authentication (if convenience auto-unlock is enabled, the local key still
  auto-opens the header, which is one of the risks the user accepted in that mode).
- **Danger Mode exit and recent-tasks entry**: on screen-off, strong shake, or release of the
  slot hold switch, the app marks all of its app tasks with `SetExcludeFromRecents(true)`,
  calls `FinishAndRemoveTask()` + `FinishAffinity()`, and briefly delays process termination so
  task removal can settle. This is best-effort: some OEM launchers/recents implementations cache
  old cards until a refresh or reboot and the app cannot clear another process's UI cache;
  `FLAG_SECURE` still keeps sensitive content out of recents thumbnails.
- **Danger enhanced sub-option** (off by default, shown only while Danger Mode is enabled;
  preference persists but only takes effect in Danger Mode):
  - The local accelerometer detects strong shaking (about 18 m/s² deviation from gravity
    with a 1.5-second cooldown; data is never stored or uploaded) and triggers the same
    stress exit as screen-off (clear auth cache/UI and terminate the process);
  - On the Base/slot child page the scrollable content starts disabled; a fixed enable area
    outside the ScrollViewer sits at the bottom. One finger must hold it continuously to
    operate the list/read/write/export while another finger can use multi-touch normally;
    releasing, cancellation, or losing that touch also immediately triggers stress exit.
    Using the normal "Lock & back" button disposes the decrypted slot memory first and does
    not falsely trigger an exit.
- The manifest, WAL metadata, and every BaseHeader are encrypted with HK (or HKDF-derived
  subkeys); without HK, the base count, slot counts, slot capacity, base public keys, and
  transaction targets are unreadable.
- Total container size is capped at 4 GiB. The UI lets you configure base count, slots per
  base, and slot capacity; an unlocked existing vault uses its own encrypted manifest.
  For a new vault the UI randomizes defaults (8–20 bases and 2 MiB–10 MiB per slot) and
  shows a confirmation dialog with estimated disk usage before creating it.
- **v4 is incompatible with all old development vaults (v1/v2/v3); delete and recreate
  them.** File size, write timing, and before/after block changes remain side channels that
  encryption alone cannot hide.

Bit 0 of `flags` is still the **mtime obfuscation bit**
(`VaultFlags.AutoMtimeObfuscation`) and is set by default on new vaults. When
enabled, after every slot write, base activation, WAL recovery, and screen-off
cover traffic the app sets the file mtime (best-effort via the open file handle)
to a random time 2–365 days in the past to reduce write-time traces.
If "flip the mtime obfuscation bit when the screen turns off" is enabled (asked
in OOBE and selected by default), screen-off while the app runs (including in
the background) flips this encrypted manifest bit (1↔0) through a WAL transaction
and re-randomizes mtime.

### Layout example

```
Vault = [HeaderEnvelope 512 B][Journal: encrypted header 128 B + payload][Base 00]...[Base N-1]
Base  = [EncryptedBaseHeader 8220 B = nonce 12 + ciphertext 8192 + tag 16][Slot 0]...[Slot M-1]
Slot  = [SlotHeader 1280 B][SlotBody: slotBodySize]
```

The journal payload area is `max(slotRecordSize, baseHeaderRecordSize, 4)` bytes; the whole
journal region is randomly filled when the vault is created.

### Transactions and write-ahead journal (WAL)

- Journal metadata (version, type, base/slot, payload length, SHA-256) is encrypted with an
  AES-GCM journal key derived from HK. The 128-byte journal header holds only the nonce,
  ciphertext, tag, and random padding; there is no fixed magic.
- Before writing or overwriting a slot, the journal header is randomized and flushed, the
  complete slot record (header + body ciphertext) is written to the payload and flushed,
  and finally the encrypted journal header is written and flushed again; a valid AEAD tag is
  the commit marker. After commit the payload is written to the target slot and the whole
  journal region is randomized.
- `Vault.Open` decrypts the journal header with HK; only committed transactions that pass
  authentication are replayed. Uncommitted, torn, or idle random journals fail AEAD
  verification and are ignored without touching target data.
- Base activation (re-key) is also transactional: the new encrypted BaseHeader record is
  committed to the journal first, then written to the base and all its slots are overwritten
  with random bytes. Power loss before commit leaves the old base intact; after commit,
  recovery completes the new header and slot wipe.
- BaseHeaders themselves are AES-GCM encrypted with a per-base subkey derived from HK;
  copying a record to another base index fails authentication.
- New vault creation writes to a temporary file in the same directory, flushes it with
  `Flush(true)`, and atomically renames it into place; failures clean up the temporary file.
- The journal is a fixed single-record area with no history, timestamps, sequence numbers,
  or operation counters; when idle it is indistinguishable from random bytes.

### Key hierarchy

```
Recovery key (stored externally) or Android Keystore (opt-in in Settings, strictly device-bound)
  └─ unwrap ──> HK (random 256-bit header key, memory only)
                 ├─ AES-256-GCM ──> v4 encrypted manifest (layout/flags)
                 ├─ HKDF ──> journal key ──> encrypted WAL metadata
                 └─ HKDF(baseIndex) ──> encrypted BaseHeader (ML-KEM public key + encrypted private key)

User password
  └─ Argon2id(salt, m=32MiB, t=3, p=4)
       └─ KEK ──AES-256-GCM──> base private key (ML-KEM-768)
                                   └─ ML-KEM encapsulation ──> slot shared key (AES-256)
                                                                 └─ AES-256-GCM ──> slot meta + body
```

- Every base gets a valid ML-KEM-768 key pair when it is created.
- An activated base's private key is encrypted with a KEK derived from the user password.
- An unactivated base's private key is encrypted with a 32-byte key generated by a
  **CSPRNG and immediately discarded**. Therefore no password can unlock it, but its
  public key is still valid.
- Writing only needs the base public key, so data can be written to an unactivated base;
  such data is permanently unrecoverable, and the app will not notice.

### Why activation is a re-key

If the private key has been encrypted with a random key that was discarded, it is
impossible to re-encrypt that same private key with a user password. Therefore
activation in this prototype means: **generate a new key pair, overwrite the public
key, and refill all slots of that base with random bytes**. Anything written before
activation is permanently invalidated. This matches the "write it wrong and lose it"
rule, but the UI must warn about it clearly.

### Slot record

```
[0..1088)   ML-KEM-768 encapsulation (ciphertext)
[1088..1100) meta nonce
[1100..1148) AES-GCM(meta) + tag
[1148..1160) body nonce
[1160..1176) body tag
[1176..1280) random padding
[1280..)     AES-GCM(body), fixed to slot capacity (configurable)
```

The entire record of an unused slot is random bytes. To an observer without the
base private key, used and unused slots are indistinguishable at the byte level.
ML-KEM decapsulation uses implicit rejection: a random encapsulation ciphertext
yields a pseudorandom key, after which the AES-GCM authentication tag fails, so
empty slots are not mistaken for used slots.

**Logical vs physical slots:** each BaseHeader's encrypted body contains a
logical-to-physical mapping (`SlotMapVersion = 1`, a full one-byte-per-slot permutation in
the reserved random area). The UI, shard index, camera confirmation/overflow picker,
Base operations screen, and all public Core APIs use stable logical slot numbers
`0..N-1`; Vault and VaultSession resolve the actual physical record offset through the
mapping. The mapping is AEAD-encrypted/authenticated with the HK-derived BaseHeader key
and is unreadable without HK. Creating or reactivating a base generates a fresh random
permutation, and journal replay of `SlotWrite` also resolves the physical location
through the current BaseHeader mapping. Unused logical slots still correspond to random
physical bytes. The mapping is a static permutation for the lifetime of a base today;
log-structured random placement/relocation later needs mutable mappings and an
additional mapping-update transaction.

### Camera capture

The Android side uses CameraX `ImageCapture` for JPEG and `Recorder`/`VideoCapture`
for silent video. The camera screen can switch photo/video mode, choose the starting
base/slot, and focus by tapping the preview or pressing the focus button:

1. Photo: `CameraActivity` receives an `ImageProxy` through
   `ImageCapture.OnImageCapturedCallback` and copies JPEG bytes out of
   `PlaneProxy.Buffer`. `JpegSanitizer` (Core) then rebuilds the JPEG before it
   crosses the in-process bridge: all APPn/COM segments (EXIF, XMP, ICC,
   IPTC/Photoshop, maker notes, embedded thumbnails, comments) and bytes after EOI
   are dropped, canonical JFIF is written, and only a minimal EXIF segment with the
   orientation tag (2–8) is re-emitted so display rotation stays correct. The
   original EXIF-bearing buffer is zeroed; if sanitation fails, the photo is
   rejected and never stored unsanitized. The sanitized bytes and selected
   base/slot are handed to the Avalonia activity through the static bridge (no
   temporary files on the photo path).
2. Video: tapping Record first opens a confirmation dialog showing the selected
   Base/start slot. The user must reconfirm the start slot and explicitly enter the
   maximum slots this video may use (including the index slot, 1 through the remaining
   consecutive slots after the start slot); the dialog warns that existing data in
   those consecutive slots may be overwritten and live-displays an estimated maximum
   recording time (Recorder target bitrate is set to ~4 Mbps; actual time varies with
   scene content and device encoder). The recording byte limit is derived from that
   confirmed max (a 1-slot budget allows a single-slot video; 3+ slots allow the
   "1 index + shards" layout), capped by 10 minutes and `min(256 MiB, …)`.
   At 85% of the byte limit or 30 seconds remaining, the camera UI warns that the
   limit is near / recommends stopping, changes the button to "Stop now", and shows a
   one-time toast. `CameraActivity` records a silent MP4 into an app-private cache
   temp file, then reads it into memory on a background thread, best-effort overwrites
   and deletes the temp file, and hands the bytes over through the same in-process
   bridge. `MainViewModel` rechecks that the actual required slot count does not
   exceed the user-confirmed max and writes nothing if it does. An off-by-default
   Settings option ("pause at the confirmed video slot limit and let me pick extra
   slots") pauses recording when the current confirmed slot budget is exceeded
   (`Recording.Pause` best-effort; if pause is unsupported recording continues briefly
   and retries on the next timer tick), shows checkboxes for the Base's unconfirmed
   slots, and lets the user pick extra slots without requiring contiguity (slots before
   or after the start slot are allowed). Confirmed picks are appended to the media's
   shard-slot list and recording resumes; unchecked slots are never written. If all
   slots are exhausted the recording can only be stopped/discarded; the 10-minute /
   256 MiB hard limits still end recording. The shard index supports arbitrary-order,
   non-contiguous shard slot lists; the multi-slot set is still not one WAL transaction.
3. `MainViewModel` calls `Vault.SaveSlot` if the media fits in one slot; otherwise it
   calls `Vault.SaveShardedMedia`: consecutive slots after the chosen start slot store
   shards (`SlotMediaType.Shard`), and the start slot receives an encrypted index
   (`SlotMediaType.Index`) last. The index payload itself is protected by the slot's
   AEAD encryption. If not enough consecutive slots remain, nothing is written.
4. After writing, `CryptographicOperations.ZeroMemory` clears the JPEG/MP4 buffer.
5. The Base screen hides shard rows; reading an index slot reassembles the full media
   from the encrypted index for preview/export. Text writes to index/shard slots are
   blocked and a hint is shown below the payload field, preventing accidental
   overwrites of sharded media. After a video is saved, a long Toast reports the exact
   occupied slot number(s) (single slot, contiguous range, or non-contiguous slot list).
6. Exporting a JPEG photo runs `JpegSanitizer` again before writing to MediaStore or
   app-specific external storage, so even previously stored or externally injected
   photos cannot leak EXIF/XMP/IPTC/COM metadata on export.

The camera activity also sets `FLAG_SECURE`, keeping the preview and screenshots out
of recent-apps thumbnails.

---

## Known limitations (important)

1. **This is not forensic-level "leaving no trace."** A single file removes inode-level
   signals about "which base was written," but ctime still records "when it was
   written"; before/after block-level snapshots can still locate changed regions;
   APFS/Btrfs/ZFS snapshots, NTFS USN, and flash FTL may retain old data.
2. **Secure deletion on flash storage is not possible.** Overwriting a slot only
   logically deletes the old data; physical old blocks may remain.
3. **The camera supports single JPEGs and silent video, with temporary-file and
   multi-slot boundary caveats.** Photos use CameraX `ImageCapture` directly into
   memory; videos use CameraX `Recorder` to write a temporary MP4 in the app-private
   cache directory, then a background read into memory, best-effort zero-overwrite and
   delete, sharded/encrypted vault write, and zeroing of the memory buffer. If the
   process is forcefully killed, cleanup fails, or flash FTL/filesystem logs retain old
   blocks, temporary plaintext video may remain. Video has no audio. In-app video
   playback, burst capture, thumbnail caches, and clearing the screen on
   background/foreground transitions are still TODO. Each shard/index slot write is
   WAL-protected, but "index + shards" is not one transaction; power loss mid-way can
   leave partial shards or overwrite an old index (the index is written last, so the
   new media is not treated as complete before commit). The pre-record dialog and max
   slot limit bound the consecutive slots a single recording may overwrite, but
   without unlocking the base the app cannot check whether those slots already contain
   data, so the user still confirms the range is acceptable. On app startup
   (`Application.OnCreate`) leftover `snt-rec-*.mp4` files are synchronously enumerated and
   best-effort overwritten/deleted. Normal stop/discard waits for CameraX Finalize, closes
   the Recorder, and only then reads/overwrites/deletes the temp file; `OnDestroy` no longer
   drops Finalize events and includes a 2-second fallback cleanup. Danger Mode stress exit
   stops recording and treats temp-file cleanup completion as a precondition for killing
   the process, with only a 30-second safety valve for stuck storage/Recorder. If the safety
   valve fires, the process is force-killed, or cleanup fails, the file is swept on next
   launch; flash FTL/filesystem logs may still retain old blocks. CameraX and
   the system camera stack may still leave temporary buffers/logs and need further auditing.
   JPEG metadata is sanitized at capture and export, but MP4 container metadata
   (for example `moov`/`mvhd`/`udta` creation time or encoder tags) is not yet
   sanitized and remains a follow-up.
4. **Cover traffic is still basic.** By default, screen-off randomly rewrites the
   random padding in slot headers and the journal area, and obfuscates mtime; it does
   not write fake slot records and cannot hide real slot-body changes in before/after
   block-level snapshots. Real-world use still needs full cover writes, excluding
   backups/indexes/snapshots, and avoiding logs and temporary files.
5. **Power-loss recovery depends on `fsync` and storage-device behavior.** Slot writes
   and base activation are journaled through encrypted metadata and replayed after a
   committed transaction, and vault creation uses a temp file + atomic rename; however,
   the journal is not a replicated/checksummed filesystem and cannot defend against flash
   firmware ignoring flushes, media corruption, filesystem corruption, or malicious
   tampering. After a normal commit or recovery the whole journal region is randomized,
   and an idle journal is indistinguishable from random bytes.
6. **ML-KEM uses BouncyCastle's managed implementation.** This is for Android
   availability; its implementation, constant-time properties, and performance need
   to be audited before production use.
7. **Argon2id parameters are public.** This is deliberate: treating iteration counts
   as secrets brings timing leaks, parameter brute-force attempts, and the risk of
   users forgetting them. Use a separate keyfile/pepper when an additional factor is
   needed.
8. **Application-layer threat model.** It mainly defends against an adversary who has
   the device but no password / can only inspect files; it does not promise protection
   against an adversary who can image the storage, record the screen, keylog, or force
   disclosure of all passwords.
9. **v4 hides fixed structure and layout, but side channels remain.** File size, write
   timing, mtime/ctime, filesystem journals, snapshots, and block-level before/after
   changes can still reveal activity patterns; hash/length/layout values themselves no
   longer appear in plaintext. Weak base passwords can still be attacked offline once an
   adversary obtains the header key (for example via the recovery key or Keystore auth).
10. **v4 is incompatible with old development vaults.** v1/v2/v3 files, as well as v4
    development files created before logical slot mapping existed, cannot be opened and
    must be deleted and recreated (older files lack the new encrypted mapping field).
11. **The recovery key must be stored externally by the user.** The app does not store
    the recovery key in plaintext; if the device Keystore is unusable and the user loses
    the recovery key, the vault header (and the location of all bases) is unrecoverable.
    With Keystore disabled, every new process launch requires the recovery key; once
    enabled, successful auth grants a 15-minute in-process grace period.
12. **Automatic mtime obfuscation only changes mtime.** With bit 0 of `flags` enabled
    by default, slot writes, base activation, recovery, and cover traffic set mtime to a
    random time 2–365 days in the past. This is best-effort (some filesystems may reject
    handle-based timestamps) and cannot hide ctime/atime, filesystem journals, snapshots,
    or block-level changes.
13. **Secure memory reduces exposure; it is not memory-forensic safe.** Long-lived keys,
    passwords, and recovery material prefer pinned buffers (`PinnedByteBuffer` /
    `PinnedCharBuffer`) and are zeroed on Clear/Dispose: the Vault header/journal keys,
    recovery key, `VaultHeaderSession` cache, `LocalAutoUnlockStore` local key, and
    `VaultSession` private-key material are wiped. Passwords and recovery input are no
    longer retained as immutable `string`s in the ViewModel or Core; Core exposes
    `ReadOnlySpan<char>` / `ReadOnlySpan<byte>` password overloads and recovery parsing
    without temporary character arrays, and the secure keyboard writes directly into a
    pinned character buffer. **Remaining limits:**
    - With the secure keyboard disabled, the system IME/TextBox control itself still
      temporarily holds a framework `string`; showing the one-time recovery key also
      necessarily creates a `string` (the clipboard copy was removed and the app never
      places the recovery key on the system clipboard). Managed strings are immutable and
      cannot be reliably zeroed. `Vault.TakeRecoveryCode()` returns the code once and
      zeros/discards the vault's pinned recovery buffer, and the UI clears the display
      after confirmation; this only shortens exposure. The Base screen clears decrypted
      preview/details and text payload on clear/dispose, but managed strings may remain in
      the GC heap until collected.
    - Argon2id/Konscious and BouncyCastle ML-KEM internal workspaces, JNI/Keystore
      bridging, GC dumps, swap, or root memory access may still retain copies.
      `VaultSession.Dispose` reflectively wipes `m_seed`/`m_encoding` on the pinned
      BouncyCastle 2.7.0 private-key object, but cannot guarantee every library-internal
      temporary array.
    - Pinned buffers avoid GC movement and extra copies, but they are not an `mlock` /
      non-swappable guarantee and do not defend against a root or memory-forensic
      adversary.
    - Password input capacity is 1024 characters and recovery-code input is 512
      characters; excess is not stored (passwords truncate to the first 1024 characters;
      recovery codes may then be rejected as malformed).
14. **The 15-minute cache and the Android 10 auth window are not per-operation auth.**
    After authentication, the in-memory header-key cache is reused for 15 minutes in the
    same process. Android 10 uses a 30-second auth-validity Keystore key used immediately
    after authentication, unlike Android 11+ per-use CryptoObject binding. This is an
    availability trade-off; a compromised unlocked process or device within the window
    does not get per-operation re-authentication.
15. **Keystore wrap-slot updates are not WAL transactions.** Enabling/disabling Keystore
    directly overwrites the 60-byte Keystore wrap slot and calls `Flush(true)`. A torn
    write after power loss can make Keystore unwrap fail and fall back to the recovery key
    (the recovery wrap is untouched by this operation). If the recovery key is also lost,
    the vault header cannot be recovered.
16. **The current design is single-vault.** It uses one `vault.snt` and one fixed
    Keystore alias `shotnotrack_vault_header_v4`. Supporting multiple vaults later requires
    deriving independent aliases per vault and matching delete/detection logic; otherwise
    a shared key can be deleted incorrectly or cannot be attributed to a vault.
17. **Android Keystore platform glue lacks instrumentation tests.** StrongBox fallback,
    Android 10/11+ branches, authentication cancel/failure, invalidated-key deletion,
    Android 10→11+ legacy time-bound key detection and automatic upgrade/fallback, destroy/
    timeout cancellation of resume waits, and blocking Back on the recovery-key dialog
    currently rely on compile checks and manual device verification; Android instrumentation
    tests or software doubles for the platform service should be added.
18. **Convenient auto-unlock is an explicit security trade-off.** When enabled, the
    `auto_unlock.key` file in the app's private directory plus the vault's Auto-unlock wrap
    can bypass the recovery key to unlock the header key; any adversary who can read app
    private data or control the device effectively gains header access. It does not replace
    base passwords; if app data is cleared/uninstalled and the local key is lost, only the
    external recovery key can restore the header. Danger Mode's cache revocation cannot stop
    convenience auto-unlock (a risk the user explicitly accepts in the confirmation dialog).
    The mode is mutually exclusive with Keystore: enabling Keystore clears convenience mode,
    and enabling convenience mode requires Keystore to be disabled.
19. **Accessibility blocking is best-effort hardening on standard Android APIs, not a hard
    isolation boundary.** When enabled, the app sets
    `View.importantForAccessibility = NoHideDescendants` so TalkBack and similar services ignore
    the app's windows and descendants; OOBE always remains accessible so a screen-reader user can
    turn blocking off there. While blocking is on, Settings is also hidden from accessibility
    services and can only be toggled visually by a sighted user; screen-reader users must disable
    blocking in OOBE. The system IME, system permission/installer/document-export surfaces, Toast
    notifications, and root/privileged or screen-capture tools are outside the app's control and
    may still observe some UI or input; enabling the in-app secure keyboard is recommended for
    sensitive input.

---

## Roadmap

- [x] Replace RSA with fully managed ML-KEM-768 (BouncyCastle)
- [x] Android camera capture: CameraX → memory → immediate encryption → wipe
- [x] Configurable base count / slots per base / slot capacity (v4 encrypted manifest)
- [x] v4 random-looking header envelope: recovery key + optional Android Keystore biometric/lockscreen binding; encrypted manifest/WAL/BaseHeader
- [x] OOBE-recommended Keystore auto-enable after first vault creation + accessibility-service UI blocking by default (OOBE stays accessible; toggle in OOBE/Settings)
- [x] Logical vs physical slot separation: encrypted per-base permutation mapping; UI, shard index, camera confirmation/overflow picker and Core APIs all use logical IDs (currently a static permutation; dynamic relocation awaits log-structured layout)
- [ ] KeySlot redesign (8 independent key slots all unlock the same master key) and slot-level steganography (no reserved area)
- [x] JPEG metadata sanitization (drop EXIF/XMP/ICC/IPTC/COM and trailing data, keep only minimal orientation tag; re-sanitized on export)
- [x] Video capture and multi-slot sharding (CameraX Recorder silent MP4; temporary cache file, see limitation 3)
- [x] Shard photos/videos across multiple slots with an encrypted index (automatic consecutive shards when larger than one slot; index committed last; Base screen reassembles by index for read/export)
- [ ] Log-structured random placement inside the single container + encrypted index to reduce block-level localization
- [x] Screen-off automatic cover traffic (padding/journal randomization) and automatic mtime obfuscation (enabled by default on new vaults)
- [ ] Full cover traffic (fake slot writes / log-structured layout), backup and index exclusion
- [ ] Screen mask, clear screen on backgrounding, block screenshots (`FLAG_SECURE` already added)
- [x] Secure memory: pinned buffers, `ZeroMemory`, avoid storing passwords in `string` (Core/UI/ViewModel/secure keyboard; system IME/TextBox and library-copy limits noted in limitation 13)
- [x] Core integration tests and deterministic fuzzing (CI: multi-base lifecycle, random/truncated/mutated containers, malformed manifest/recovery code/slot header, sharded media index and JPEG sanitizer; supports `SHOTNOTRACK_FUZZ_SCALE` stress multiplier)
- [ ] Android instrumentation tests (Keystore/BiometricPrompt, Activity/UI, and multi-touch hold-to-enable)

### Floating-window capture (foreground service)

- [ ] Use a foreground service with `foregroundServiceType="camera"` to host CameraX, with a floating window for preview/shutter
- [ ] Permissions and compliance: `FOREGROUND_SERVICE_CAMERA`, `POST_NOTIFICATIONS`, `SYSTEM_ALERT_WINDOW`; start only from a visible Activity
- [ ] After the Activity ends, a Service keeps holding the camera and vault; remove the floating window and notification when stopped/closed
- [ ] Verify Android 15/16 background start restrictions, FGS notifications, camera green dot/Privacy Dashboard, and OEM background policies
- [ ] Position it as "quick capture without leaving the current app"; it does not promise to bypass screen time or hide camera usage traces

### KeySlot and slot-level steganography (replacing the reserved-area approach)

> The following are design goals, not yet implemented. The current implementation is
> still a single Base key + v4 encrypted header envelope + slot record format.

#### KeySlot

- [ ] Each base has exactly 8 independent KeySlots, always present, equal-length, and randomly filled; used/unused status and type are indistinguishable at the byte level
- [ ] Each KeySlot unlocks the **same base master key** through its own independent factor (passphrase / KDF, etc.); Basic delivers only the master key, while Credential additionally delivers extra data (which may be decoy data)
- [ ] Basic / Credential types and flags live inside the AEAD ciphertext; there is no plaintext type bit, and unused slots and wrong factors follow the same failure path
- [ ] Migrate the base-key logic from the original design into Basic KeySlot; this version is unreleased, so no compatibility migration is needed
- [ ] The KeySlot capacity is explicitly chosen by the user from **8 MiB / 16 MiB / 32 MiB**, with **no default value** (to avoid an attacker guessing the configuration intent); evaluate the storage and initialization cost of 8 × capacity × base count
- [ ] Credential slots may carry: steganographic slot metadata (index / length / type / derived seed, excluding keys), nested encrypted slot keys, and other extra information; oversized extra data goes into nested slots
- [ ] Decoy Credential slots: self-consistent content that unlocks to decoy nested content; size/structure must not reveal differences between real and decoy slots

#### Slot-level steganography

- [ ] Drop the 32 MiB per-base reserved hidden area; steganographic content lives only in ordinary Data Slots and does not occupy a dedicated reserved area
- [ ] Steganographic slots **do not use Base public-key encapsulation**; they use an independent key for whole-slot AEAD, with no plaintext magic / header / length; empty slots and stego slots are indistinguishable at the byte level
- [ ] The steganographic factor comes directly from outside (user input, external key, image steganography, etc.), and is not derived from the base master key
- [ ] Optional: the user may encrypt the factor to be steganographically embedded with the Base master key as well (adding a layer, but not as the sole factor)
- [ ] **Steganography must be manually designated by the user after capture**, not selected/pre-allocated before capture; this avoids leaking intent through the capture UI and write path
- [ ] Unlocking Credential reveals only steganographic slot metadata (index / length, etc., excluding keys); the stego slot key is derived from the external factor + Credential metadata via HKDF or similar (two factors)
- [ ] Nested encrypted slots: Credential carries nested slot keys; limit maximum depth, disallow cycles, use an independent AEAD key / nonce per layer, and keep fixed sizes
- [ ] Images / external carriers only carry factors, not content; evaluate carrier recompression/loss, backups, and optional Shamir sharding
- [ ] Evaluate before/after block-level snapshots, ctime, flash residue, metadata exposure after Credential unlock, and coercion scenarios; do not treat steganography as the core deniability boundary

---

## Privacy policy

See [PRIVACY.en.md](PRIVACY.en.md) (English) or [PRIVACY.md](PRIVACY.md) (Chinese).

---

## License

This project uses **split licensing**; see [LICENSING.md](LICENSING.md) for details:

| Part | License |
|---|---|
| `ShotNoTrack.Core/` and `ShotNoTrack.Core.Tests/` | **GPL-3.0-or-later**, full text in [COPYING](COPYING) |
| `ShotNoTrack/` (Avalonia UI), `ShotNoTrack.Android/` (Android host and platform glue) | **WinFunan Partial Licence v1.1**, full text in [LICENSE](LICENSE) |
| Documentation, build/CI configuration | WinFunan Partial Licence v1.1 unless otherwise stated |
| "Shot No Track", "WinFunan", icons, trademarks, and trade dress | Trademark rights reserved by WinFunan; no trademark license granted |
| Third-party components | Their respective licenses; see [NOTICE](NOTICE) |

- **The core is GPL-3.0-or-later**: you may freely use, modify, and redistribute it, but distributions must comply with GPL source-availability and license-notice obligations.
- **GPLv3 section 7 additional permission for Google Play**: distribution of the GPL-covered core, or a combined package containing it (APK/AAB), through Google Play is permitted while complying with GPL source/notice and other obligations; it does not apply to third-party GPL code and does not alter WFPL shell or trademark terms. Full text: [GPL-ADDITIONAL-PERMISSIONS.md](GPL-ADDITIONAL-PERMISSIONS.md).
- **The shell/UI is not under an open-source license**: commercial use, modification, and distribution of modified versions require prior explicit written permission; v1.1 adds disclaimers, limitation of liability, governing law, termination, and other terms.
- **GPL copyleft note**: the UI references the GPL core, so distribution of the combined work must comply with the GPL for the core. As the core copyright holder, WinFunan may separately license official APP builds; that license does not automatically apply to third parties. See [LICENSING.md](LICENSING.md) for details.
- **Core contribution CLA**: contributions to the GPL core require agreeing to [CLA.md](CLA.md). Contributors retain copyright while granting WinFunan the right to use contributions in the GPL core, in WFPL-licensed non-core parts, and to relicense under another license type after prior notice.
- Third-party components are not covered by either license above and remain bound by their own licenses; see [NOTICE](NOTICE) for details.
