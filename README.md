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

> **“致力于让您拍摄的照片无迹可寻”的本地优先、可否认存储相机。**

Shot No Track 是一个基于 **.NET 10 + Avalonia** 的隐私相机与本地加密存储原型：照片/视频直接进入单文件加密容器，支持多个独立密码的 Base 与 Slot，容器外观接近随机数据，并尽量隐藏布局、密钥与写入位置。应用支持 Android 与 Windows 桌面端，共享 `ShotNoTrack.Core` 与 Avalonia UI；平台特定实现、构建与限制见 [WINDOWS.md](WINDOWS.md)。

> **重要提示：** 本项目已进行多轮代码自我审查和模糊测试，但目前仍处于早期原型阶段，尚未经过独立安全审计。项目当前的宏观目标是发展到拥有足够资源以获得独立安全审计的程度。**您可以实验性存储一些中等敏感度的资料，但目前不建议将其作为唯一存档位置。** 它不是取证级“无迹可寻”工具。请在遵守所在国家或地区法律法规的前提下使用，不得用于任何违法事项。

### 项目定位与目标

- **本地优先**：无服务器、无账号、无云同步、无网络上传；所有加密与存储都在设备本地完成。
- **合理推诿（plausible deniability）**：不依赖隐藏文件或明文结构，而是让 Vault 文件在没有密钥时与随机数据不可区分，并尽量隐藏“哪个 Base / Slot 被写过”。
- **真实可用的隐私相机**：Android 与 Windows 桌面端均提供拍摄/导入、加密入库、分片、解锁、预览/导出、平台密钥保护与 Danger Mode 应急流程，而不是只有密码学演示。
- **验证驱动的工程化**：集成测试、故障注入、确定性模糊测试、每周模拟器冒烟、Android APK Artifact Attestation 与最小权限 CI。

当前状态：照片/无声视频采集、JPEG 元数据清洗、多媒体分片、加密索引、平台密钥保护（Android Keystore / Windows CNG-TPM）与恢复密钥解锁、Danger Mode、OOBE/设置与 CI 已在 Android 与 Windows 桌面端实现；平台差异、Windows 构建/MSIX/InnoSetup 与验证状态见 [WINDOWS.md](WINDOWS.md)。详细能力见下方“功能概览”与[威胁模型与应对](THREAT_MODEL.md)。

### 核心创新点

- **随机外观的单文件 Vault（v4）**：整个容器预分配并随机填充；开头是 512 字节随机外观 `HeaderEnvelope`，没有明文 magic/版本/布局/偏移；清单、WAL 与 BaseHeader 全部加密。容器封装按平台选择：Android 使用标准 v4 封装配置的 `vault.snt`，Windows 桌面端使用 `.sntw` 容器配置（详见 [WINDOWS.md](WINDOWS.md)）。
- **分层后量子密码管线**：HK 通过 HKDF 做域分离；Base 密码经 Argon2id 派生 KEK 保护 ML-KEM 私钥；每个 Slot 用 ML-KEM 封装独立 AES-256-GCM 密钥。默认使用 ML-KEM-768 与标准 Argon2id（32 MiB、3 次）；新建 Vault 时可选全局 ML-KEM-1024 与增强 Argon2id（64 MiB、4 次），二者创建后不可切换且切换前会明确提示性能开销。
- **隐藏写入位置**：每个 Base 拥有加密的“逻辑 Slot → 物理 Slot”随机排列映射；UI、分片索引和 API 只使用稳定逻辑 Slot 编号，未使用 Slot 保持随机字节。
- **崩溃安全存储**：加密 WAL 以 AEAD tag 作为提交标记，支持 Slot 写入/Base 激活断电恢复；Vault 创建使用临时文件 + 原子重命名。
- **拍摄前隐私处理**：JPEG 入库前与导出前移除 EXIF/XMP/ICC/IPTC/COM 及 EOI 后附加数据，仅保留最小方向标签；大媒体自动分片并写入加密索引；视频有确认、Slot 上限、溢出选择与临时文件清理流程。
- **面向真实设备威胁的防护**：可选 Android Keystore 严格绑定（含 Android 10→11+ 旧密钥自动升级）、Windows CNG/TPM 头密钥保护（仅 TPM，默认 Windows Hello 门控，可在设置中启用带风险提示的无用户在场兼容选项）、外部恢复密钥、安全键盘、默认开启的防截图保护（Android `FLAG_SECURE` / Windows 窗口捕获排除，仅可在设置中通过随机位置点击验证关闭，挑战失败 5 次冻结 10 秒、达到 100 次后每 5 次失败冻结 1 小时，OOBE 不提供开关）、无障碍屏蔽、默认开启的防点击劫持（`SetFilterTouchesWhenObscured`）、Danger Mode 应激退出，以及不写入剪贴板的恢复密钥流程。

### 功能概览

| 模块 | 能力 |
|---|---|
| 加密容器 | v4 单容器、随机预填充、加密清单/WAL/BaseHeader、逻辑→物理 Slot 映射；Android 使用 `vault.snt`，Windows 桌面端使用 `.sntw` 容器（默认文件名 `vault.sntw`，可自定义） |
| 密码学 | ML-KEM-768（默认）或创建时可选、全局生效的 ML-KEM-1024 + AES-256-GCM + Argon2id（默认标准 32 MiB、3 次；创建时可选全局增强 64 MiB、4 次）；支持恢复密钥、Android Keystore 按次/时间绑定、Windows CNG/TPM 头密钥保护（仅 TPM，Windows Hello 门控，含设置页无用户在场兼容选项与风险提示）、可选便捷自动解锁（自担风险） |
| 防否认与元数据 | 随机默认布局（8–20 Base、16 Slot/Base、2–10 MiB/Slot）与越界警告；基础息屏封面流量与时间戳混淆（平台差异见文档） |
| 相机与媒体 | 单张 JPEG + 无声视频（Android CameraX；Windows 使用 DirectShow USB 摄像头）；Android 相机预览支持双指缩放并作用于照片/视频拍摄；Android 纯录音（单声道 AAC `.m4a`，临时文件覆写删除与启动清扫，可导出）；JPEG 元数据清洗；分片/非连续分片；视频确认/Slot 预算/溢出选择/接近上限提示 |
| 解锁与查看 | Base 独立密码与操作界面；单 Slot 文件导入（JPEG 自动清洗，其他按原样加密）、清空 Slot（索引槽连同分片一起随机覆写）、仅写入空 Slot；拍摄自动使用当前 Base 空闲 Slot；照片预览/全屏查看；照片手动人脸/区域模糊（可导出模糊照片或另存模糊加密副本，原图不变）；受控导出并再次清洗 JPEG |
| Vault 迁移 | `.sntex` 整 Vault 导入/导出（一次性交换密钥）；导出需解锁当前 Vault，导入创建新的 Vault 并保留 Base 密码、ML-KEM 模式与 Argon2id 参数（标准 768+v1 仍导出 v1；v2 Inner 携带 KEM 与 Argon2id 配置） |
| Danger Mode | 仅本次运行；清空敏感 UI/吊销缓存；支持息屏、强晃动或松开使能区触发应激退出并移出最近任务；Windows 桌面端提供应急退出与“操作 Base 时必须按住 F8”断联子选项 |
| 隐私与无障碍 | OOBE 合法使用警告、隐私政策门禁、平台密钥保护推荐、默认无障碍屏蔽（OOBE 可访问）、默认防点击劫持（可在 OOBE/设置关闭）、默认防截图保护（仅设置中通过随机位置点击验证修改；失败 5 次冻结 10 秒，达到 100 次后每 5 次失败冻结 1 小时）、安全键盘、`FLAG_SECURE`/Windows 窗口捕获排除 |
| 界面与导航 | 四步首次启动（隐私与使用条款、选择 Vault 参数、初始化 Base 00、附加选项）；Vault 与主相机同级入口，Android 左半屏滑动抽屉、Windows 横向窗口与可展开图标栏；现代快门/对焦/选择器控件 |
| 简易模式 | 仅 OOBE 可选择：4 个等容量相册（随机角色）、3 个总空间预设；拍摄先进入由平台密钥托管的拍摄缓冲，主相机强制写入缓冲并在空间不足时提醒/阻止；支持跨相册转存与安全删除；两个附加相册仅能通过密码探测识别，未启用状态不写入元数据；“重置或设置相册密码”始终固定列出主相册与两个附加相册位置，不显示是否启用，选择未启用的附加相册会直接创建，已启用的会被清空，其他相册与缓冲不受影响 |
| 构建与验证 | GitHub Actions APK（Artifact Attestation 仅适用于 APK）与 Windows 桌面/MSIX/InnoSetup 构建、每周模拟器冒烟、Dependabot、92 项 Core 测试与确定性模糊测试 |

### 界面截图

| Windows | Android |
| --- | --- |
| ![Windows 首次启动](assets/screenshots/windows-onboarding.png) | ![Android 首次启动](assets/screenshots/android-onboarding.png) |
| ![Windows Vault 主界面](assets/screenshots/windows-vault.png) | ![Android Vault 主界面](assets/screenshots/android-vault.png) |
| ![Windows 设置](assets/screenshots/windows-settings.png) | ![Android 导航抽屉](assets/screenshots/android-drawer.png) |
|  | ![Android 相机](assets/screenshots/android-camera.png) |

### 构建与产物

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

- **统一版本发布（Android + Windows）**：仅在 Actions → **Release** → Run workflow 手动触发并填写唯一的 `release_tag`（必须从 `main` 触发，例如 `v0.1.0-preview.3`）。工作流同时构建 Android 签名 APK（读取 `ANDROID_KEYSTORE_BASE64`、`ANDROID_KEYSTORE_PASSWORD`、`ANDROID_KEY_ALIAS`、`ANDROID_KEY_PASSWORD`）并生成 Attestation，以及 Windows InnoSetup 安装包；经 `release` 环境保护审批后，在一个草稿 Release 中**一次性附加** APK、Windows 安装包与 `SHA256SUMS`（不再按平台分配两个 tag 或发布两个 release，兼容不可变发布）。普通 CI 工作流从不读取签名 Secrets。
- **构建时显示版本覆盖（无需提交改版本）**：Android CI、Windows Desktop CI 与 Release 的 `workflow_dispatch` 均提供 `override_display_version` + `display_version` 选项；勾选后通过 `-p:ShotNoTrackDisplayVersion` 仅在本次构建覆盖软件内 UI 显示的版本号，不修改仓库文件；Release 的 `display_version` 留空时自动使用 `release_tag` 去掉前导 `v`。只影响 UI 版本显示，不改变 Core NuGet 版本与发布资产命名。
- **构建来源证明（仅 APK）**：Debug/Release APK 附 **GitHub Artifact Attestation（SLSA build provenance）**，可运行 `gh attestation verify <apk> -R WinFunan/ShotNoTrack` 验证；Attestation 不替代 APK 签名校验。Windows InnoSetup 当前不生成 SLSA Attestation。
- **定时模拟器冒烟**：`.github/workflows/android-emulator.yml` 每周一 03:00 UTC 在 API 29 模拟器验证 OOBE 合法警告/隐私门禁/布局折叠展开，并在宿主机运行 10 倍模糊测试；仅 `contents: read` 权限，不上传资产。
- **供应链**：工作流按事件拆分最小权限；第三方 Action 按完整 commit SHA 固定；Dependabot 每周检查 Actions/NuGet；详情与漏洞报告见 [SECURITY.md](SECURITY.md)。

Windows 桌面端的构建、MSIX/InnoSetup 打包、签名/自签名安装与限制见 [WINDOWS.md](WINDOWS.md)。

### 文档

- [威胁模型与应对](THREAT_MODEL.md) — 资产/威胁主体、威胁矩阵、容器/WAL/密钥/相机等详细设计与已知限制（从 README 迁移的技术细节）
- [SECURITY.md](SECURITY.md) — 漏洞报告、支持版本与安全边界
- [PRIVACY.md](PRIVACY.md)（中文）/ [PRIVACY.en.md](PRIVACY.en.md)（English） — 隐私政策
- [LICENSING.md](LICENSING.md)、[LICENSE](LICENSE)、[COPYING.LESSER](COPYING.LESSER)、[COPYING](COPYING)、[NOTICE](NOTICE) — 分层许可与第三方组件
- [GPL-ADDITIONAL-PERMISSIONS.md](GPL-ADDITIONAL-PERMISSIONS.md) — LGPL/GPLv3 第 7 条 Google Play 分发附加许可
- [CLA.md](CLA.md) — 核心贡献者许可协议
- [SNTEX.md](SNTEX.md) — `.sntex` 整 Vault 交换格式、一次性密钥与抗差分设计
- [产品网站（GitHub Pages）](https://winfunan.github.io/ShotNoTrack/) — 产品介绍、双端截图、下载入口与 [隐私政策](https://winfunan.github.io/ShotNoTrack/privacy.html)
- [Core API 文档（GitHub Pages）](https://winfunan.github.io/ShotNoTrack/core-api/) — `ShotNoTrack.Core` 公开 API 参考（由 `docs/` 发布）
- [Windows 桌面端、MSIX 与 InnoSetup](WINDOWS.md) — Windows 桌面端能力、限制、构建/签名/安装与验证状态
- [路线图与后续设计](THREAT_MODEL.md#6-后续路线与技术设计) — 简易模式、KeySlot、槽级隐写、悬浮窗拍摄等设计目标

### 许可

本项目采用**分层许可**，详见 [LICENSING.md](LICENSING.md)：

| 部分 | 许可证 |
|---|---|
| `ShotNoTrack.Core/` 与 `ShotNoTrack.Core.Tests/` | **LGPL-3.0-or-later**，全文见 [COPYING.LESSER](COPYING.LESSER)（并入 [COPYING](COPYING) 的 GPLv3 条款） |
| `ShotNoTrack/`（Avalonia UI）、`ShotNoTrack.Android/`（Android 宿主与平台胶水）、`ShotNoTrack.Desktop/`（Windows 宿主与 MSIX/InnoSetup 打包资源） | **WinFunan Partial Licence v1.1**，全文见 [LICENSE](LICENSE) |
| 文档、构建/CI 配置 | WinFunan Partial Licence v1.1，除非另有说明 |
| “Shot No Track”“WinFunan”、图标、商标与商业外观 | WinFunan 保留商标权，不授予商标许可 |
| 第三方组件 | 各自许可证，见 [NOTICE](NOTICE) |

- **核心是 LGPL-3.0-or-later**：新版本自 2026-12-19 起改为 LGPL（此前已分发版本仍为 GPL-3.0-or-later）；可自由使用、修改、再分发，允许闭源应用在履行 LGPL 条件（源码/许可声明、可替换/重新链接、调试反向工程等）的前提下链接，但分发时须遵守 LGPL/GPLv3 义务。
- **附加许可：Google Play 分发**：依据 GPLv3 第 7 条（经 LGPLv3 并入），允许在满足 LGPL/GPL 源码、声明与可重新链接等义务的前提下通过 Google Play 分发核心或包含它的组合软件包（APK/AAB）；不适用于第三方 GPL/LGPL 代码，也不改变 WFPL 外壳或商标条款。全文见 [GPL-ADDITIONAL-PERMISSIONS.md](GPL-ADDITIONAL-PERMISSIONS.md)。
- **外壳/UI 不是开源许可证**：商业性使用、修改以及修改版本的分发需要事先取得书面明确许可。
- **LGPL copyleft 注意**：UI 引用了 LGPL 核心，组合分发须对核心遵守 LGPL（Android APK 内嵌、裁剪、单文件发布或 Windows 桌面端自包含打包时请确认提供核心源码/许可声明及可重新链接等义务）；WinFunan 官方构建的单独授权不自动适用于第三方。
- 第三方组件不适用上述许可证，仍受各自许可证约束。

---

<a id="en"></a>

## English

> **A local-first, plausible-deniability storage camera dedicated to leaving no trace of the photos you take.**

Shot No Track is a privacy-camera and local encrypted-storage prototype built with **.NET 10 + Avalonia**. Photos and videos go directly into a single-file encrypted container with multiple password-protected Bases and Slots. The container is designed to look like random data and to hide layout, keys, and write locations as much as possible. The app supports Android and Windows desktop, sharing `ShotNoTrack.Core` and the Avalonia UI; platform-specific implementation, builds and limitations are described in [WINDOWS.md](WINDOWS.md).

> **Important:** Shot No Track has undergone multiple rounds of code self-review and fuzzing, but it is still an early prototype and has not yet undergone an independent security audit. The project's current high-level goal is to reach a stage where it has sufficient resources to obtain an independent security audit. **You may experimentally store some moderately sensitive material, but it is not recommended as your sole archive location at this stage.** It is not a forensic-level "leave no trace" tool. Use it only in compliance with the laws and regulations of your country or region; do not use it for unlawful purposes.

### Positioning and goals

- **Local-first**: no servers, accounts, cloud sync, or network upload; encryption and storage happen on-device.
- **Plausible deniability**: the vault does not rely on hidden files or plaintext structure; without keys it is indistinguishable from random data, and write locations (which Base/Slot) are hidden where possible.
- **A usable privacy camera**: Android and Windows desktop both provide capture/import, encrypted storage, sharding, unlock, preview/export, platform key protection, and Danger Mode emergency flows, not just a cryptography demo.
- **Verification-driven engineering**: integration tests, fault injection, deterministic fuzzing, weekly emulator smoke tests, Artifact Attestation for Android APKs, and least-privilege CI.

Current status: photo/silent-video capture, JPEG metadata sanitization, multi-Slot sharding, encrypted indexes, platform key protection (Android Keystore / Windows CNG-TPM), recovery-key unlock, Danger Mode, OOBE/Settings, and CI are implemented on Android and Windows desktop; see [WINDOWS.md](WINDOWS.md) for platform differences, Windows build/MSIX/InnoSetup and validation status. See the feature overview below and the [Threat Model & Mitigations](THREAT_MODEL.en.md) for details.

### Core innovations

- **Random-looking single-file vault (v4)**: the whole container is preallocated and randomly filled; it starts with a 512-byte random-looking `HeaderEnvelope` with no plaintext magic/version/layout/offsets, and the manifest, WAL, and BaseHeaders are all encrypted. The container envelope is selected per platform: Android uses `vault.snt` with the standard v4 envelope profile; Windows desktop uses the `.sntw` container profile (see [WINDOWS.md](WINDOWS.md)).
- **Layered post-quantum crypto pipeline**: HK uses HKDF domain separation; Base passwords derive a KEK with Argon2id to protect ML-KEM private keys; each Slot uses ML-KEM to encapsulate its own AES-256-GCM key. ML-KEM-768 is the default; a new vault may optionally select vault-wide ML-KEM-1024 (creation-only, with an explicit performance warning before switching).
- **Hidden write locations**: each Base has an encrypted random "logical Slot → physical Slot" permutation; UI, shard indexes, and APIs use stable logical Slot numbers, while unused Slots stay random bytes.
- **Crash-safe storage**: the encrypted WAL uses the AEAD tag as the commit marker and supports power-loss recovery for Slot writes/Base activation; vault creation uses a temp file + atomic rename.
- **Privacy before capture/storage**: JPEG photos are stripped of EXIF/XMP/ICC/IPTC/COM and post-EOI data before storage and again before export, keeping only a minimal orientation tag. Oversized media is sharded with an encrypted index; video recording has confirmation, Slot budgets, overflow selection, and temp-file cleanup.
- **Protections for real device threats**: optional strict Android Keystore binding (with Android 10→11+ legacy-key upgrade), Windows CNG/TPM header-key protection (TPM-only, Windows Hello-gated by default, with a Settings compatibility option for no-user-presence unwrap carrying an explicit risk warning), external recovery key, secure keyboard, screenshot protection enabled by default (Android `FLAG_SECURE` / Windows window capture exclusion, configurable only in Settings after a randomized-position click challenge, not in OOBE), accessibility blocking, tapjacking protection (`SetFilterTouchesWhenObscured`) enabled by default, Danger Mode stress exit, and a recovery-key flow that never writes to the clipboard.

### Feature overview

| Area | Capability |
|---|---|
| Encrypted container | v4 single vault, random prefill, encrypted manifest/WAL/BaseHeaders, logical→physical Slot mapping; Android uses `vault.snt`, Windows desktop uses `.sntw` containers (default file name `vault.sntw`, customizable) |
| Cryptography | ML-KEM-768 + AES-256-GCM + Argon2id; recovery key, Android Keystore per-use/time-bound auth, Windows CNG/TPM header-key protection (TPM-only, Windows Hello-gated, with a Settings no-user-presence compatibility option and risk warning), optional convenience auto-unlock (own risk) |
| Deniability & metadata | randomized defaults (8–20 Bases, 16 Slots/Base, 2–10 MiB/Slot) with out-of-range warning; basic screen-off cover traffic and timestamp obfuscation (see platform docs) |
| Camera & media | single JPEG + silent video (Android CameraX; Windows uses DirectShow USB cameras); JPEG metadata sanitization; sharding/non-contiguous shards; video confirmation/Slot budget/overflow picker/near-limit warnings |
| Unlock & viewing | independent Base passwords and operations UI; single-Slot file import (JPEG sanitized automatically, other files encrypted as-is), Slot clearing (index Slots clear their shards too via random overwrite), only-write-empty-Slot protection; capture automatically uses free Slots in the current Base; photo preview/full-screen viewer; controlled export with JPEG re-sanitization |
| Vault transfer | `.sntex` whole-vault import/export with one-time exchange keys; export requires an unlocked vault, and import creates a new vault while keeping Base passwords |
| Danger Mode | session-only; clears sensitive UI/revokes caches; supports screen-off, strong shake, or releasing hold-to-enable to trigger stress exit and remove app tasks; Windows desktop provides emergency exit and the "hold F8 while operating Base" dead-man's-switch sub-option |
| Privacy & accessibility | OOBE legal-use warning, privacy policy gate, platform key-protection recommendation, accessibility blocking by default (OOBE accessible), tapjacking protection by default (configurable in OOBE/Settings), screenshot protection by default (configurable only in Settings after randomized-position click verification), secure keyboard, `FLAG_SECURE`/Windows capture exclusion |
| Build & verification | GitHub Actions APK (Artifact Attestation applies to APKs only) and Windows desktop/MSIX/InnoSetup builds, weekly emulator smoke, Dependabot, 80 Core tests and deterministic fuzzing |

### Screenshots

| Windows | Android |
| --- | --- |
| ![Windows onboarding](assets/screenshots/windows-onboarding.png) | ![Android onboarding](assets/screenshots/android-onboarding.png) |
| ![Windows Vault](assets/screenshots/windows-vault.png) | ![Android Vault](assets/screenshots/android-vault.png) |
| ![Windows settings](assets/screenshots/windows-settings.png) | ![Android navigation drawer](assets/screenshots/android-drawer.png) |
|  | ![Android camera](assets/screenshots/android-camera.png) |

### Building and artifacts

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
- **Build provenance (APK only)**: Debug/Release APKs get **GitHub Artifact Attestation (SLSA build provenance)**; verify with `gh attestation verify <apk> -R WinFunan/ShotNoTrack`. Attestation does not replace APK signature verification. The Windows InnoSetup installer currently has no SLSA Attestation.
- **Scheduled emulator smoke**: `.github/workflows/android-emulator.yml` runs weekly on Monday at 03:00 UTC on an API 29 emulator to verify the OOBE legal warning/privacy gate/layout collapse-expand and runs 10x fuzzing on the host; read-only permissions and no uploaded assets.
- **Supply chain**: workflows split permissions by event, pin third-party actions to full commit SHAs, and Dependabot checks Actions/NuGet weekly. See [SECURITY.md](SECURITY.md).

For building the Windows desktop app, MSIX/InnoSetup packaging, signing, the self-sign/install helper and limitations, see [WINDOWS.md](WINDOWS.md).

### Documentation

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

### License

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
