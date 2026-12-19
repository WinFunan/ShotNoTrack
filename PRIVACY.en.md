# Shot No Track Privacy Policy

[简体中文](PRIVACY.md) | **English**

Effective date: December 19, 2026

This policy applies to the Shot No Track Android app and its source code repository (the "App").

## 1. What We Collect

The current version is a local-first prototype. It does not create accounts and does not collect, upload, sell, or share your personal information. It contains no advertising or analytics SDKs.

## 2. Camera and Photos

The App requests and uses the camera permission only when you actively initiate capture. Captured JPEGs are encrypted in memory and written to a vault in the App's private directory; the App does not upload photos to any server and does not automatically write them to the system gallery. Only when you explicitly tap "Export" on the unlocked base operations screen is decrypted content written to the system gallery (`Pictures/ShotNoTrack`) or downloads (`Download/ShotNoTrack`); exported files are no longer protected by the vault.

## 3. Local Storage

The vault, configuration, and key derivation data are stored in the App's private storage. When a vault is created, a 256-bit recovery key is generated and shown once in the UI; the App never stores that recovery key in plaintext, so you must save it yourself in a safe external location. If you explicitly enable "Use Android Keystore biometric/lockscreen unlock for the vault header" in Settings, the App creates a non-exportable device key in Android Keystore (requiring biometric or lockscreen authentication for each use) to wrap the vault header key; disabling that setting deletes the corresponding Keystore key. If you explicitly enable "Convenient auto-unlock", the App stores a random local key in its private directory to wrap the vault header key so the vault can open automatically without Keystore; this is a convenience trade-off, and disabling it deletes the local key. While recording video, the App briefly writes a silent temporary MP4 file in its private cache directory. When recording stops, it reads the file into memory in the background, best-effort overwrites and deletes the temporary file, then shards/encrypts the video into the vault and zeroes the in-memory buffer. If the process is forcefully killed, cleanup fails, or underlying flash/filesystem logs retain old blocks, the temporary video may briefly exist or remain. When you uninstall the App, Android deletes the App's private data (except for system backup/migration behavior; the App declares `allowBackup=false`).

## 4. Network

The business logic of the current version does not include any functionality to upload photos, keys, or usage data. The installed package may contain `INTERNET` / `ACCESS_NETWORK_STATE` permission declarations merged in by third-party frameworks, but the App does not use these permissions to transmit your photos or keys.

When you tap "Privacy policy" and confirm, the App opens this file's language version on GitHub in the system browser. That page is provided by GitHub and is subject to GitHub's own privacy policy. If future versions add network functionality, we will update this policy.

## 5. Permissions

- Camera (`CAMERA`): used only for capture that you actively initiate.
- Biometrics (`USE_BIOMETRIC`): used only when you explicitly enable Keystore header protection unlock in Settings, to invoke system biometric/lockscreen authentication; no biometric data is collected or uploaded.
- Accelerometer: read locally in memory only while Danger Mode and its enhanced sub-option are enabled to detect strong shaking; sensor data is never stored, shared, or uploaded.
- Network-related permissions: may be declared by frameworks; see Section 4.

The current version does not request location, contacts, SMS, microphone, or other permissions.

## 6. Third-Party Components

The App uses open-source components such as Avalonia, .NET, BouncyCastle, Argon2, and CameraX. They are not used to collect your personal information for the developer. See [NOTICE](NOTICE) for the relevant licenses.

## 7. Security and Prototype Disclaimer

The App has undergone multiple rounds of code self-review and fuzzing, but it is still a prototype that has not yet undergone an independent security audit. The project's current high-level goal is to reach a stage where it has sufficient resources to obtain an independent security audit. You may experimentally store some moderately sensitive material, but it is not recommended as your sole archive location at this stage; the vault's plausible-deniability design does not equal absolute security.

## 8. Policy Updates

Updates to this policy will be published in `PRIVACY.md` and `PRIVACY.en.md` in the repository, with the effective date updated.

## 9. Contact

If you have questions, please contact us through GitHub Issues: <https://github.com/WinFunan/ShotNoTrack/issues>
