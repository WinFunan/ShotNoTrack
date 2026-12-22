<p align="center">
  <img src="ShotNoTrack/Assets/Icon.png" width="128" alt="Shot No Track logo" />
</p>

# Shot No Track

**简体中文** | [English](#en) | [English only](README.en.md)

<p align="center">
  <a href="THREAT_MODEL.md">威胁模型与应对</a> ·
  <a href="THREAT_MODEL.en.md">Threat Model (EN)</a> ·
  <a href="SECURITY.md">Security</a> ·
  <a href="LICENSING.md">License</a>
</p>

<a id="zh-cn"></a>

## 简体中文

> **“致力于让您拍摄的照片无迹可寻”的本地优先、可否认存储相机 —— 当前为 Android 原型 + Windows 桌面/MSIX 预览。**

Shot No Track 是一个基于 **.NET 10 + Avalonia + Android / Windows** 的隐私相机与本地加密存储原型：照片/视频直接进入单文件加密容器，支持多个独立密码的 Base 与 Slot，容器外观接近随机数据，并尽量隐藏布局、密钥与写入位置。Windows 桌面版提供 Vault、Base 操作、文件导入/导出、基于 MIT UsbCamera 的 USB 摄像头拍照/无声 MJPEG AVI 录像、Windows Hello 门控的 Windows CNG/TPM 头密钥保护与 MSIX 打包（桌面版暂不含 Windows H.264/MP4 录像）。

> **重要提示：** 本项目已进行多轮代码自我审查和模糊测试，但目前仍是 Android 原型与 Windows 桌面预览，尚未经过独立安全审计。项目当前的宏观目标是发展到拥有足够资源以获得独立安全审计的程度。**您可以实验性存储一些中等敏感度的资料，但目前不建议将其作为唯一存档位置。** 它不是取证级“无迹可寻”工具。请在遵守所在国家或地区法律法规的前提下使用，不得用于任何违法事项。

### 项目定位与目标

- **本地优先**：无服务器、无账号、无云同步、无网络上传；所有加密与存储都在设备本地完成。
- **合理推诿（plausible deniability）**：不依赖隐藏文件或明文结构，而是让 Vault 文件在没有密钥时与随机数据不可区分，并尽量隐藏“哪个 Base / Slot 被写过”。
- **真实可用的 Android 原型**：在 Android 上完成拍摄、加密入库、分片、解锁、预览/导出、Keystore 绑定与 Danger Mode 应急流程，而不是只有密码学演示。
- **Windows 桌面/MSIX 预览**：共享同一 Core 与 Avalonia UI，支持 Vault 创建/解锁、Base 操作、文件导入/导出、恢复密钥、可选便捷自动解锁、Windows Hello 门控的 TPM CNG 头密钥保护、USB 摄像头拍照/录像与危险模式应急退出，并通过 Windows Desktop CI 生成 MSIX。
- **验证驱动的工程化**：集成测试、故障注入、确定性模糊测试、每周模拟器冒烟、Android APK Artifact Attestation 与最小权限 CI。

当前状态：Android 端的照片/无声视频采集、JPEG 元数据清洗、多媒体分片、加密索引、Keystore/恢复密钥解锁、Danger Mode、OOBE/设置与 CI 均已实现；Windows 桌面端的 Vault/Base 操作、文件导入/导出、MSIX 构建、Windows Hello 门控的 Windows CNG/TPM 头密钥保护（仅 TPM Platform Crypto Provider，不静默回退软件 KSP，基于 `IVaultHeaderKeyProtector`）、基于 MIT UsbCamera/MotionJPEGWriter 的 USB 摄像头拍照/无声 MJPEG AVI 录像（视频帧入库/包装前同样经 `JpegSanitizer` 清洗）以及桌面危险模式应急退出已实现；Windows H.264/MP4 录像待后续接入。详细能力见下方“功能概览”、[威胁模型与应对](THREAT_MODEL.md) 与 [Windows 桌面版说明](WINDOWS.md)。

### 核心创新点

- **随机外观的单文件 Vault（v4）**：整个容器预分配并随机填充；开头是 512 字节随机外观 `HeaderEnvelope`，没有明文 magic/版本/布局/偏移；清单、WAL 与 BaseHeader 全部加密。Android 使用标准 v4 封装配置的 `vault.snt`；Windows 使用 `vault.sntw`，在同样的 512 字节头内重新排布出 268 字节内联 CNG 槽保存 Windows CNG 包装数据（后续计划通过“ShotNoTrack 统一交换格式”统一二者）。
- **分层后量子密码管线**：HK 通过 HKDF 做域分离；Base 密码经 Argon2id 派生 KEK 保护 ML-KEM-768 私钥；每个 Slot 用 ML-KEM-768 封装独立 AES-256-GCM 密钥。
- **隐藏写入位置**：每个 Base 拥有加密的“逻辑 Slot → 物理 Slot”随机排列映射；UI、分片索引和 API 只使用稳定逻辑 Slot 编号，未使用 Slot 保持随机字节。
- **崩溃安全存储**：加密 WAL 以 AEAD tag 作为提交标记，支持 Slot 写入/Base 激活断电恢复；Vault 创建使用临时文件 + 原子重命名。
- **拍摄前隐私处理**：JPEG 入库前与导出前移除 EXIF/XMP/ICC/IPTC/COM 及 EOI 后附加数据，仅保留最小方向标签；大媒体自动分片并写入加密索引；视频有确认、Slot 上限、溢出选择与临时文件清理流程。
- **面向真实设备威胁的防护**：可选 Android Keystore 严格绑定（含 Android 10→11+ 旧密钥自动升级）、外部恢复密钥、安全键盘、`FLAG_SECURE`、无障碍屏蔽、默认开启的防点击劫持（`SetFilterTouchesWhenObscured`）、Danger Mode 应激退出，以及不写入剪贴板的恢复密钥流程。

### 功能概览

| 模块 | 能力 |
|---|---|
| 加密容器 | v4 单容器、随机预填充、加密清单/WAL/BaseHeader、逻辑→物理 Slot 映射 |
| 密码学 | ML-KEM-768 + AES-256-GCM + Argon2id；支持恢复密钥、Keystore 按次/时间绑定、可选便捷自动解锁（自担风险） |
| 防否认与元数据 | 随机默认布局（8–20 Base、16 Slot/Base、2–10 MiB/Slot）与越界警告；基础息屏封面流量与 mtime 混淆；Windows 桌面版默认在容器操作后随机化容器文件创建/修改/访问/变更时间（可在设置关闭） |
| 相机与媒体 | CameraX 单张 JPEG + 无声视频；JPEG 元数据清洗；分片/非连续分片；视频确认/Slot 预算/溢出选择/接近上限提示 |
| 解锁与查看 | Base 独立密码；解密后进入独立操作 Activity；单 Slot 文件导入（JPEG 自动清洗，其他按原样加密）、清空 Slot（索引槽连同分片一起随机覆写）、仅写入空 Slot；Photo/Video 拍摄自动使用当前 Base 空闲 Slot；照片预览/全屏查看；受控导出并再次清洗 JPEG |
| Danger Mode | 仅本次运行；清空敏感 UI/吊销缓存；息屏、强晃动或松开按住使能区触发应激退出并移出最近任务 |
| 隐私与无障碍 | OOBE 合法使用警告、隐私政策门禁、Keystore 推荐、默认无障碍屏蔽（OOBE 可访问）、默认防点击劫持（可在 OOBE/设置关闭）、安全键盘、`FLAG_SECURE` |
| Windows 桌面/MSIX | `ShotNoTrack.Desktop` Windows 宿主；Vault 创建/解锁、Base 操作、文件导入/导出（JPEG 自动清洗）、USB 摄像头拍照（JPEG 清洗）/无声 MJPEG AVI 录像（MIT UsbCamera/MotionJPEGWriter；逐帧清洗、内存录制、无临时文件、桌面上限 64 MiB；无 H.264/MP4/音频）、恢复密钥、Windows Hello 门控的 Windows CNG/TPM 头密钥保护（仅 TPM，不静默回退软件 KSP；取消/失败回退恢复密钥；Windows 容器为 `.sntw`，CNG 包装数据内联保存在容器头的 268 字节 CNG 槽中，无外部 `vault_header.cngwrap` 文件）、便捷自动解锁、单实例互斥锁、自定义容器位置与“不在本机持久化记录位置”（应用内文件夹浏览器，不写 Shell MRU；每次启动手动选择）、窗口捕获排除、主界面/Base 中的危险模式应急退出（清理后强制退出进程）、危险模式可选“操作 Base 时必须按住 F8”断联子选项（松开/失焦/未按住关闭窗口触发强制退出）；仅声明 `runFullTrust`（XML allowlist 校验），不含网络能力声明（不是 OS 网络隔离或沙箱）；详见 [WINDOWS.md](WINDOWS.md) |
| 构建与验证 | GitHub Actions APK（Artifact Attestation 仅适用于 APK）/ Windows MSIX（signtool 签名，暂无 SLSA attestation）、每周模拟器冒烟、Dependabot、76 项 Core 测试与确定性模糊测试 |

### 构建与获取 APK

需要 .NET 10 SDK；Android 构建还需要 Android workload 与 Android SDK。

```powershell
# Core 测试
dotnet test ShotNoTrack.Core.Tests/ShotNoTrack.Core.Tests.csproj

# 确定性模糊测试压力运行（可选倍率 1-100，CI 默认 1）
$env:SHOTNOTRACK_FUZZ_SCALE='20'
dotnet test ShotNoTrack.Core.Tests/ShotNoTrack.Core.Tests.csproj --filter "FullyQualifiedName~Fuzz"

# Debug APK
dotnet workload install android
dotnet build ShotNoTrack.Android/ShotNoTrack.Android.csproj -c Debug -f net10.0-android -p:EmbedAssembliesIntoApk=true
```

Debug APK 输出在 `ShotNoTrack.Android/bin/Debug/net10.0-android/`（CI 产物 `EmbedAssembliesIntoApk=true`，可直接 `adb install`；不要侧载 Fast Deployment 构建）。推送到 `main` 或手动触发 **Android CI** 后，可从 `ShotNoTrack-android-debug` artifact 下载。

- **手动发布签名 APK**：仅在 Actions → Android CI → Run workflow 勾选“发布版本”时读取 Secrets（`ANDROID_KEYSTORE_BASE64`、`ANDROID_KEYSTORE_PASSWORD`、`ANDROID_KEY_ALIAS`、`ANDROID_KEY_PASSWORD`），生成签名 APK、SHA-256、签名证书指纹和 **GitHub Draft Release**；Secrets 不会进入普通构建。
- **构建来源证明（仅 APK）**：Debug/Release APK 附 **GitHub Artifact Attestation（SLSA build provenance）**，可运行 `gh attestation verify <apk> -R WinFunan/ShotNoTrack` 验证；Attestation 不替代 APK 签名校验。Windows MSIX 当前不生成 SLSA Artifact Attestation，请以发布说明中的 SHA-256、signtool 签名和受保护的 main/release 环境记录为准。
- **定时模拟器冒烟**：`.github/workflows/android-emulator.yml` 每周一 03:00 UTC 在 API 29 模拟器验证 OOBE 合法警告/隐私门禁/布局折叠展开，并在宿主机运行 10 倍模糊测试；仅 `contents: read` 权限，不上传资产。
- **供应链**：工作流按事件拆分最小权限；第三方 Action 按完整 commit SHA 固定；Dependabot 每周检查 Actions/NuGet；详情与漏洞报告见 [SECURITY.md](SECURITY.md)。

### 构建 Windows 桌面版 / MSIX

Windows 桌面宿主不需要 Android workload，需要 .NET 10 SDK；打包需要 Windows SDK 的 `makeappx`/`signtool`：

```powershell
# 运行/构建桌面版
dotnet run --project ShotNoTrack.Desktop/ShotNoTrack.Desktop.csproj -c Debug

# 生成 MSIX（未签名；正式发布请传入代码签名证书）
powershell -NoProfile -ExecutionPolicy Bypass -File .github\scripts\build_windows_msix.ps1 -Runtime win-x64
```

- 普通 CI 生成未签名的 `ShotNoTrack-windows-msix-unsigned` artifact（同一压缩包/目录内附带 `SelfSignAndInstallMsix.bat`，允许管理员权限后可对同目录 `.msix` 自签名、导入本机受信任根并安装；详见 [WINDOWS.md](WINDOWS.md)）；只有从 `main` 手动触发 **Windows Desktop CI** 并勾选发布签名、且通过受保护的 `release` GitHub Environment 审批后，才读取 `WINDOWS_MSIX_CERTIFICATE_BASE64`、`WINDOWS_MSIX_CERTIFICATE_PASSWORD`、`WINDOWS_MSIX_PUBLISHER`：证书通过 SecureString 导入临时用户证书存储，PFX 立即删除，使用证书 thumbprint 签名（不在命令行传密码），签名后移除证书并直接创建草稿 Release（不上传已签名 artifact）。其他分支/手动派发会被拒绝。
- Windows MSIX 声明 `runFullTrust` 且无网络能力，但**不是 AppContainer 沙箱**，无网络 capability 只是清单声明而非强制网络隔离边界；当前工作流不生成 MSIX Artifact Attestation；MSIX 内附带 `licenses/SOURCE-OFFER.txt` 对应源码提供说明。
- 当前桌面 MVP 的范围、限制、Publisher/Identity 配置、证书与安装说明见 [WINDOWS.md](WINDOWS.md)。

### 文档

- [威胁模型与应对](THREAT_MODEL.md) — 资产/威胁主体、威胁矩阵、容器/WAL/密钥/相机等详细设计与已知限制（从 README 迁移的技术细节）
- [SECURITY.md](SECURITY.md) — 漏洞报告、支持版本与安全边界
- [PRIVACY.md](PRIVACY.md)（中文）/ [PRIVACY.en.md](PRIVACY.en.md)（English） — 隐私政策
- [LICENSING.md](LICENSING.md)、[LICENSE](LICENSE)、[COPYING.LESSER](COPYING.LESSER)、[COPYING](COPYING)、[NOTICE](NOTICE) — 分层许可与第三方组件
- [GPL-ADDITIONAL-PERMISSIONS.md](GPL-ADDITIONAL-PERMISSIONS.md) — LGPL/GPLv3 第 7 条 Google Play 分发附加许可
- [CLA.md](CLA.md) — 核心贡献者许可协议
- [Windows 桌面版与 MSIX](WINDOWS.md) — Windows MVP 范围、限制、构建/签名/安装、Windows Hello 门控的 CNG/TPM 密钥保护与残余风险
- [路线图与后续设计](THREAT_MODEL.md#6-后续路线与技术设计) — KeySlot、槽级隐写、悬浮窗拍摄等设计目标

### 许可

本项目采用**分层许可**，详见 [LICENSING.md](LICENSING.md)：

| 部分 | 许可证 |
|---|---|
| `ShotNoTrack.Core/` 与 `ShotNoTrack.Core.Tests/` | **LGPL-3.0-or-later**，全文见 [COPYING.LESSER](COPYING.LESSER)（并入 [COPYING](COPYING) 的 GPLv3 条款） |
| `ShotNoTrack/`（Avalonia UI）、`ShotNoTrack.Android/`（Android 宿主与平台胶水）、`ShotNoTrack.Desktop/`（Windows 宿主与 MSIX 打包资源） | **WinFunan Partial Licence v1.1**，全文见 [LICENSE](LICENSE) |
| 文档、构建/CI 配置 | WinFunan Partial Licence v1.1，除非另有说明 |
| “Shot No Track”“WinFunan”、图标、商标与商业外观 | WinFunan 保留商标权，不授予商标许可 |
| 第三方组件 | 各自许可证，见 [NOTICE](NOTICE) |

- **核心是 LGPL-3.0-or-later**：新版本自 2026-12-19 起改为 LGPL（此前已分发版本仍为 GPL-3.0-or-later）；可自由使用、修改、再分发，允许闭源应用在履行 LGPL 条件（源码/许可声明、可替换/重新链接、调试反向工程等）的前提下链接，但分发时须遵守 LGPL/GPLv3 义务。
- **附加许可：Google Play 分发**：依据 GPLv3 第 7 条（经 LGPLv3 并入），允许在满足 LGPL/GPL 源码、声明与可重新链接等义务的前提下通过 Google Play 分发核心或包含它的组合软件包（APK/AAB）；不适用于第三方 GPL/LGPL 代码，也不改变 WFPL 外壳或商标条款。全文见 [GPL-ADDITIONAL-PERMISSIONS.md](GPL-ADDITIONAL-PERMISSIONS.md)。
- **外壳/UI 不是开源许可证**：商业性使用、修改以及修改版本的分发需要事先取得书面明确许可。
- **LGPL copyleft 注意**：UI 引用了 LGPL 核心，组合分发须对核心遵守 LGPL（Android APK 内嵌、裁剪、单文件发布或 Windows MSIX 自包含发布时请确认提供核心源码/许可声明及可重新链接等义务）；WinFunan 官方构建的单独授权不自动适用于第三方。
- 第三方组件不适用上述许可证，仍受各自许可证约束。

---

<a id="en"></a>

## English

> **A local-first, plausible-deniability storage camera dedicated to leaving no trace of the photos you take — currently an Android prototype plus a Windows desktop/MSIX preview.**

Shot No Track is a privacy-camera prototype built with **.NET 10 + Avalonia + Android / Windows**. Photos and videos go directly into a single-file encrypted container with multiple password-protected Bases and Slots. The container is designed to look like random data and to hide layout, keys, and write locations as much as possible. The Windows desktop build adds vault/Base operations, import/export, USB camera photo and silent MJPEG AVI capture via MIT UsbCamera/MotionJPEGWriter, Windows Hello-gated TPM CNG header-key protection and MSIX packaging (Windows H.264/MP4 recording is not yet included).

> **Important:** Shot No Track has undergone multiple rounds of code self-review and fuzzing, but it is still an Android prototype and has not yet undergone an independent security audit. The project's current high-level goal is to reach a stage where it has sufficient resources to obtain an independent security audit. **You may experimentally store some moderately sensitive material, but it is not recommended as your sole archive location at this stage.** It is not a forensic-level "leave no trace" tool. Use it only in compliance with the laws and regulations of your country or region; do not use it for unlawful purposes.

### Positioning and goals

- **Local-first**: no servers, accounts, cloud sync, or network upload; encryption and storage happen on-device.
- **Plausible deniability**: the vault does not rely on hidden files or plaintext structure; without keys it is indistinguishable from random data, and write locations (which Base/Slot) are hidden where possible.
- **A usable Android prototype**: capture, encrypted storage, sharding, unlock, preview/export, Keystore binding, and Danger Mode emergency flows are implemented, not just a cryptography demo.
- **Windows desktop/MSIX preview**: reuses the same Core and Avalonia UI, with vault creation/unlock, Base operations, import/export, recovery key, convenience auto-unlock, Windows Hello-gated TPM CNG key protection, USB camera capture and desktop Danger Mode emergency exit.
- **Verification-driven engineering**: integration tests, fault injection, deterministic fuzzing, weekly emulator smoke tests, Artifact Attestation for Android APKs, and least-privilege CI.

Current status: CameraX photo/silent-video capture, JPEG metadata sanitization, multi-Slot sharding, encrypted indexes, Keystore/recovery-key unlock, Danger Mode, OOBE/Settings, and CI are implemented on Android. The Windows desktop MVP also includes Windows Hello-gated TPM-only CNG/TPM header-key protection (no silent software-KSP fallback) and USB camera photo / silent MJPEG AVI capture with per-frame JPEG sanitization; Windows H.264/MP4 recording is not yet included. See the feature overview below, the [Threat Model & Mitigations](THREAT_MODEL.en.md), and the [Windows desktop/MSIX guide](WINDOWS.md) for details.

### Core innovations

- **Random-looking single-file vault (v4)**: the whole container is preallocated and randomly filled; it starts with a 512-byte random-looking `HeaderEnvelope` with no plaintext magic/version/layout/offsets, and the manifest, WAL, and BaseHeaders are all encrypted. Android uses `vault.snt` with the standard v4 envelope profile; Windows uses `vault.sntw` with a re-laid 512-byte envelope whose 268-byte inline CNG slot holds Windows CNG wrap data (a future "ShotNoTrack unified exchange format" is planned to reconcile the two).
- **Layered post-quantum crypto pipeline**: HK uses HKDF domain separation; Base passwords derive a KEK with Argon2id to protect ML-KEM-768 private keys; each Slot uses ML-KEM-768 to encapsulate its own AES-256-GCM key.
- **Hidden write locations**: each Base has an encrypted random "logical Slot → physical Slot" permutation; UI, shard indexes, and APIs use stable logical Slot numbers, while unused Slots stay random bytes.
- **Crash-safe storage**: the encrypted WAL uses the AEAD tag as the commit marker and supports power-loss recovery for Slot writes/Base activation; vault creation uses a temp file + atomic rename.
- **Privacy before capture/storage**: JPEG photos are stripped of EXIF/XMP/ICC/IPTC/COM and post-EOI data before storage and again before export, keeping only a minimal orientation tag. Oversized media is sharded with an encrypted index; video recording has confirmation, Slot budgets, overflow selection, and temp-file cleanup.
- **Protections for real device threats**: optional strict Android Keystore binding (with Android 10→11+ legacy-key upgrade), external recovery key, secure keyboard, `FLAG_SECURE`, accessibility blocking, tapjacking protection (`SetFilterTouchesWhenObscured`) enabled by default, Danger Mode stress exit, and a recovery-key flow that never writes to the clipboard.

### Feature overview

| Area | Capability |
|---|---|
| Encrypted container | v4 single vault (`vault.snt` standard on Android, `vault.sntw` Windows envelope profile with inline 268-byte CNG slot), random prefill, encrypted manifest/WAL/BaseHeaders, logical→physical Slot mapping |
| Cryptography | ML-KEM-768 + AES-256-GCM + Argon2id; recovery key, Keystore per-use/time-bound auth, optional convenience auto-unlock (own risk) |
| Deniability & metadata | randomized defaults (8–20 Bases, 16 Slots/Base, 2–10 MiB/Slot) with out-of-range warning; basic screen-off cover traffic and mtime obfuscation; Windows desktop randomizes container creation/modification/access/change timestamps after container operations by default (configurable in Settings) |
| Camera & media | CameraX single JPEG + silent video; JPEG metadata sanitization; sharding/non-contiguous shards; video confirmation/Slot budget/overflow picker/near-limit warnings |
| Unlock & viewing | independent Base passwords; separate child Activity after unlock; single-Slot file import (JPEG sanitized automatically, other files encrypted as-is), Slot clearing (index Slots clear their shards too via random overwrite), only-write-empty-Slot protection; Photo/Video capture automatically uses free Slots in the current Base; photo preview/full-screen viewer; controlled export with JPEG re-sanitization |
| Danger Mode | session-only; clears sensitive UI/revokes caches; screen-off, strong shake, or releasing hold-to-enable triggers stress exit and removes app tasks |
| Privacy & accessibility | OOBE legal-use warning, privacy policy gate, Keystore recommendation, accessibility blocking by default (OOBE accessible), tapjacking protection by default (configurable in OOBE/Settings), secure keyboard, `FLAG_SECURE` |
| Windows desktop/MSIX | `ShotNoTrack.Desktop` Windows host; vault/Base operations, import/export, USB camera photo (sanitized JPEG) and silent MJPEG AVI (per-frame sanitization, in-memory, 64 MiB cap; no H.264/MP4/audio), recovery key, Windows Hello-gated TPM-only CNG/TPM key protection (fail-closed, `.sntw` inline CNG slot), convenience auto-unlock, single-instance mutex, custom container location and non-persistent location mode (in-app folder browser, no Shell MRU; manual selection each launch), window capture exclusion, Danger Mode emergency exit with forced process exit, optional Danger Mode hold-F8 dead-man's switch while operating Base (release/focus loss/closing without hold triggers forced exit), `runFullTrust` only with XML allowlist checks and no network capability declarations (not a sandbox); see [WINDOWS.md](WINDOWS.md) |
| Build & verification | GitHub Actions APK (Artifact Attestation applies to APKs only) / Windows MSIX (signtool-signed; no SLSA attestation yet), weekly emulator smoke, Dependabot, 76 Core tests and deterministic fuzzing |

### Build and APK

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

### Documentation

- [Threat Model & Mitigations](THREAT_MODEL.en.md) — assets/threat actors, threat matrix, detailed container/WAL/key/camera design, and known limitations (technical details moved from README)
- [SECURITY.md](SECURITY.md) — vulnerability reporting, supported versions, and security boundaries
- [PRIVACY.en.md](PRIVACY.en.md) / [PRIVACY.md](PRIVACY.md) — privacy policy
- [LICENSING.md](LICENSING.md), [LICENSE](LICENSE), [COPYING.LESSER](COPYING.LESSER), [COPYING](COPYING), [NOTICE](NOTICE) — split licensing and third-party components
- [GPL-ADDITIONAL-PERMISSIONS.md](GPL-ADDITIONAL-PERMISSIONS.md) — LGPL/GPLv3 section 7 additional permission for Google Play distribution
- [CLA.md](CLA.md) — contributor license agreement for the LGPL core
- [Roadmap and future design](THREAT_MODEL.en.md#6-future-work-and-technical-design) — KeySlot, slot-level steganography, floating-window capture, etc.

### License

This project uses **split licensing**; see [LICENSING.md](LICENSING.md) for details:

| Part | License |
|---|---|
| `ShotNoTrack.Core/` and `ShotNoTrack.Core.Tests/` | **LGPL-3.0-or-later**, full text in [COPYING.LESSER](COPYING.LESSER) (incorporating GPLv3 terms in [COPYING](COPYING)) |
| `ShotNoTrack/` (Avalonia UI), `ShotNoTrack.Android/` (Android host/platform glue), `ShotNoTrack.Desktop/` (Windows host and MSIX assets) | **WinFunan Partial Licence v1.1**, full text in [LICENSE](LICENSE) |
| Documentation, build/CI configuration | WinFunan Partial Licence v1.1 unless otherwise stated |
| "Shot No Track", "WinFunan", icons, trademarks, trade dress | Trademark rights reserved by WinFunan; no trademark license granted |
| Third-party components | Their respective licenses; see [NOTICE](NOTICE) |

- **The core is LGPL-3.0-or-later**: new versions use LGPL from 2026-12-19 (previously distributed versions remain GPL-3.0-or-later). You may freely use, modify, and redistribute it; proprietary apps may link it under LGPL conditions (source/license notices, replace/relink ability, reverse engineering for debugging, etc.), and distributions must comply with LGPL/GPLv3 obligations.
- **Additional permission for Google Play**: under GPLv3 section 7 (as incorporated by LGPLv3), distribution of the core or a combined package containing it (APK/AAB) through Google Play is permitted while complying with LGPL/GPL source, notice, relinking and other obligations; it does not apply to third-party GPL/LGPL code and does not alter WFPL shell or trademark terms. Full text: [GPL-ADDITIONAL-PERMISSIONS.md](GPL-ADDITIONAL-PERMISSIONS.md).
- **The shell/UI is not under an open-source license**: commercial use, modification, and distribution of modified versions require prior explicit written permission.
- **LGPL copyleft note**: the UI references the LGPL core, so combined distribution must comply with the LGPL for the core (verify relinking obligations when embedding/trimming/single-file publishing Android APKs); separate authorization for WinFunan's official builds does not automatically apply to third parties.
- Third-party components remain under their own licenses.
