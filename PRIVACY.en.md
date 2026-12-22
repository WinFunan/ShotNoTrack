# Shot No Track Privacy Policy

[简体中文](PRIVACY.md) | **English**

Effective date: December 20, 2026

This policy applies to the Shot No Track Android app, the Windows desktop app (distributed as MSIX), and their source code repository (the "App"). Features and permissions differ between platforms as described below.

## 1. What We Collect

The current version is a local-first prototype. It does not create accounts and does not collect, upload, sell, or share your personal information. It contains no advertising or analytics SDKs.

## 2. Camera and Photos

On Android, the App requests and uses the camera permission only when you actively initiate capture. Captured JPEGs are encrypted in memory and written to a vault in the App's private directory; the App does not upload photos to any server and does not automatically write them to the system gallery. Only when you explicitly tap "Export" on the unlocked base operations screen is decrypted content written to the system gallery (`Pictures/ShotNoTrack`) or downloads (`Download/ShotNoTrack`); exported files are no longer protected by the vault. When you actively open the camera window in the Windows desktop build, it accesses the camera through the Windows DirectShow/UVC interface (MIT UsbCamera) to show a local preview. Photos are JPEG-encoded in the app, metadata-sanitized and encrypted into the vault; video frames are also sanitized and recorded as silent MJPEG AVI kept only in memory (no plaintext temporary video file) and stops automatically at the Slot budget or 64 MiB cap. You may also pick a file through the system file picker, which is read into memory (JPEGs are metadata-sanitized first) and encrypted into the vault. Export uses a system Save dialog to choose the destination; exported files are likewise no longer protected by the vault.

## 3. Local Storage

On Android, the vault, configuration, and key derivation data are stored in the App's private storage. On the Windows desktop build, preferences, key derivation data and the optional `auto_unlock.key` live under `%LOCALAPPDATA%\ShotNoTrack\`; the vault container defaults there too and can be placed in any folder chosen by the user in OOBE, the locked screen or Settings (file name fixed as `vault.sntw`). The Windows build supports "Do not persist the container location": only that boolean switch is stored, the previously saved container path file `vault_location.txt` is overwritten and deleted, and the container folder must be chosen manually on every launch. Folder selection uses the in-app folder browser rather than the Windows Shell folder dialog, so it does not write the container location to Shell `ComDlg32` recent-location/MRU history or a last-opened-folder record. When a vault is created, a 256-bit recovery key is generated and shown once in the UI; the App never stores that recovery key in plaintext, so you must save it yourself in a safe external location. On Android, if you explicitly enable "Use Android Keystore biometric/lockscreen unlock for the vault header" in Settings, the App creates a non-exportable device key in Android Keystore (requiring biometric or lockscreen authentication for each use) to wrap the vault header key; disabling that setting deletes the corresponding Keystore key. The Windows desktop build offers optional Windows Hello-gated CNG/TPM header-key protection: the App uses the Windows CNG TPM Platform Crypto Provider (Microsoft Platform Crypto Provider) to create a non-exportable persisted RSA-2048 key and wraps the random vault header key with RSA-OAEP-SHA256; enabling or unwrapping first requires Windows Hello verification, and if Hello is unconfigured, unavailable, cancelled or fails, the App fails closed to the recovery key without silently falling back to a software KSP. The 44-byte authenticated plaintext (payload version, provider, 10-byte random token and 32-byte vault header key) is wrapped into a 256-byte RSA ciphertext, and the metadata, token and ciphertext are stored inline in the 268-byte CNG slot of the `.sntw` container header, so no external `vault_header.cngwrap` file is created and the CNG wrap data moves with the container; the non-exportable CNG private key itself stays in the TPM/CNG key store. Disabling the setting overwrites the inline CNG slot with random bytes and best-effort deletes the CNG key. The Windows Hello gate is an application-level user-presence check; a malicious process running as the same user that directly invokes the CNG key could bypass the prompt. The Windows desktop build also offers optional "Convenient auto-unlock": the App stores a random local key in the local app data directory to wrap the vault header key so the vault can open automatically; this is a convenience trade-off, and disabling it best-effort deletes the local key. On Android, while recording video, the App briefly writes a silent temporary MP4 file in its private cache directory. When recording stops, it reads the file into memory in the background, best-effort overwrites and deletes the temporary file, then shards/encrypts the video into the vault and zeroes the in-memory buffer. If the process is forcefully killed, cleanup fails, or underlying flash/filesystem logs retain old blocks, the temporary video may briefly exist or remain. When you uninstall the App, Android deletes the App's private data (except for system backup/migration behavior; the App declares `allowBackup=false`). On Windows, configuration and the optional local key live under `%LOCALAPPDATA%\ShotNoTrack\`, and the default `vault.sntw` lives there too; CNG wrap data is inline in `vault.sntw`. Uninstalling the MSIX does not guarantee deleting that directory, so back it up or clean it yourself. A custom-location `vault.sntw` lives in the folder you selected and must likewise be backed up or cleaned up by you. The Windows desktop build enables "Randomize container file dates after container operations" by default (configurable in Settings; preference file `pc_randomize_container_dates.txt`): after container operations the App best-effort randomizes the `vault.sntw` creation, last-write, last-access and (where Windows supports it) change timestamps to varied times 2–365 days in the past to mask real operation times; this only changes the container file's timestamps and does not clear directory timestamps, filesystem logs/snapshots, cloud sync or backups. Windows desktop windows best-effort enable system capture exclusion (`SetWindowDisplayAffinity`), but this depends on OS version, capture drivers and remote-desktop environments and does not guarantee prevention of screenshots.

## 4. Network

The business logic of the current version does not include any functionality to upload photos, keys, or usage data. On Android, the build explicitly strips `INTERNET` / `ACCESS_NETWORK_STATE` permissions merged by third-party frameworks, and the installed package declares no network permissions. The Windows MSIX manifest is validated by XML allowlist to declare only `runFullTrust` and no network capabilities. The Windows desktop app runs with the current user's privileges; the absence of network capability declarations is not equivalent to an OS-level network firewall or sandbox.

When you tap "Privacy policy" and confirm, the App opens this file's language version on GitHub in the system browser. That page is provided by GitHub and is subject to GitHub's own privacy policy. If future versions add network functionality, we will update this policy.

## 5. Permissions

- Camera (Android `CAMERA`): used only for capture that you actively initiate; the Windows desktop build accesses the camera through the system DirectShow/UVC interface only while you have the camera window open, subject to the Windows "Let desktop apps access your camera" privacy setting.
- Biometrics (Android `USE_BIOMETRIC`): used only when you explicitly enable Keystore header protection unlock in Settings, to invoke system biometric/lockscreen authentication; no biometric data is collected or uploaded. The Windows build currently requests no Windows Hello/biometrics.
- Accelerometer (Android): read locally in memory only while Danger Mode and its enhanced sub-option are enabled to detect strong shaking; sensor data is never stored, shared, or uploaded, and the Windows desktop build reads no sensors.
- Network-related permissions: Android strips network permissions; Windows MSIX declares no network capabilities; see Section 4.
- File picker/Save dialog: only when you explicitly choose "Import file" or "Export" does the system UI let you choose a file or destination; the App does not upload files.

The current version does not request location, contacts, SMS, microphone, or other permissions.

## 6. Third-Party Components

The App uses open-source components such as Avalonia, .NET, BouncyCastle, Argon2, and CameraX. They are not used to collect your personal information for the developer. See [NOTICE](NOTICE) for the relevant licenses. The Windows desktop build uses Avalonia.Desktop/Win32 and the .NET desktop runtime and likewise contains no developer data-collection components.

## 7. Security and Prototype Disclaimer

The App has undergone multiple rounds of code self-review and fuzzing, but it is still a prototype that has not yet undergone an independent security audit. The project's current high-level goal is to reach a stage where it has sufficient resources to obtain an independent security audit. You may experimentally store some moderately sensitive material, but it is not recommended as your sole archive location at this stage; the vault's plausible-deniability design does not equal absolute security.

## 8. Policy Updates

Updates to this policy will be published in `PRIVACY.md` and `PRIVACY.en.md` in the repository, with the effective date updated.

## 9. Contact

If you have questions, please contact us through GitHub Issues: <https://github.com/WinFunan/ShotNoTrack/issues>
