# Windows 桌面版与 MSIX / Windows Desktop & MSIX

**简体中文** | [English](#english)

> 当前 Windows 桌面版是 Android 原型之外的桌面 MVP，尚未经过独立安全审计。已进行多轮代码自我审查和模糊测试；项目当前宏观目标是发展到拥有足够资源以获得独立安全审计的程度。您可以实验性存储一些中等敏感度的资料，但目前不建议将其作为唯一存档位置。

## 当前能力（Windows 桌面 MVP）

Windows 桌面宿主位于 `ShotNoTrack.Desktop/`，复用 `ShotNoTrack.Core` 的 Vault/密码学/JPEG 清洗逻辑和 `ShotNoTrack` 的 Avalonia UI：

- 首次启动 OOBE：AS IS 免责声明、合法使用警告、隐私政策门禁；
- Vault 创建、布局参数、恢复密钥显示确认；
- 恢复密钥解锁 Vault 头；
- Base 解锁与操作独立窗口：扫描、读取、写入空 Slot、清空 Slot、导入文件、导出文件、图片预览、全屏查看；
- 导入文件：系统文件选择器 → 内存读取（不写明文临时文件、不保存原文件名/路径）→ JPEG 自动清洗后存为 Photo，其他文件加密存为 File；
- 导出文件：系统保存对话框；JPEG 导出前再次清洗；
- 可选便捷自动解锁（本地密钥，自担风险）、安全键盘、语言切换、语言/关于/隐私政策外链确认；
- 窗口捕获排除：主窗口和 Base 操作窗口在 Windows 10 2004+ 使用 `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`，旧版本回退 `WDA_MONITOR`（尽力而为，部分采集驱动/远程桌面/虚拟机可能忽略）；
- Danger Mode 基础清理与会话吊销；当前桌面版不监听息屏或强晃动；
- `AppxManifest.xml` 只声明 `runFullTrust`，**不声明网络能力**。

### 与 Android 版的差异 / 当前限制

- **相机拍摄**：桌面 MVP 暂未接入摄像头；主界面和 Base 操作页的拍摄按钮在不支持时隐藏，照片/视频/其他文件可通过“导入文件”写入 Base（受单 Slot 容量限制）。
- **平台密钥保护**：暂未实现 Windows 密钥保护；桌面端当前使用恢复密钥或可选的便捷自动解锁。`IVaultHeaderKeyProtector` 已预留接口，后续计划用 **Windows CNG / TPM + Windows Hello** 实现 Android Keystore 的平替，并保留恢复密钥回退。
- **Danger Mode**：暂不支持屏幕锁定/系统挂起自动退出或强晃动；按住使能区/强晃动选项在桌面端隐藏。关闭应用时会释放 Vault 并清理界面与会话缓存。
- **Android 专属隐私选项**：无障碍屏蔽、防点击劫持、息屏封面流量/mtime 混淆、Android Keystore 在桌面设置和 OOBE 中隐藏。
- **数据位置**：Vault、偏好设置和可选的 `auto_unlock.key` 默认保存在 `%LOCALAPPDATA%\ShotNoTrack\`（界面会显示实际 `vault.snt` 路径）。MSIX 卸载不保证删除该目录；卸载前请自行备份或清理，恢复密钥仍必须离线保存。
- **MSIX 不是沙箱隔离**：`runFullTrust` 桌面应用拥有当前用户权限；无网络能力声明表示应用不使用网络功能，不等价于操作系统级网络防火墙。
- **JPEG/其他文件**：JPEG 会在导入时清洗元数据；其他文件按原样加密，不保证清除文件自身内嵌元数据。

## 本地构建与运行

需要 .NET 10 SDK（Windows x64）。桌面工程不依赖 Android workload。

```powershell
# Core 测试
dotnet test ShotNoTrack.Core.Tests/ShotNoTrack.Core.Tests.csproj -c Release

# 直接构建/运行桌面宿主
dotnet build ShotNoTrack.Desktop/ShotNoTrack.Desktop.csproj -c Debug
dotnet run --project ShotNoTrack.Desktop/ShotNoTrack.Desktop.csproj -c Debug
```

## 构建 MSIX

MSIX 打包脚本：`.github/scripts/build_windows_msix.ps1`。在 Windows 上需要 Windows SDK 的 `makeappx.exe`（签名还需要 `signtool.exe`）。

```powershell
# 生成未签名 MSIX（用于检查布局/manifest；无法直接安装）
powershell -NoProfile -ExecutionPolicy Bypass -File .github\scripts\build_windows_msix.ps1 `
  -Runtime win-x64

# 签名 MSIX（Publisher 必须与证书 Subject 精确一致）
powershell -NoProfile -ExecutionPolicy Bypass -File .github\scripts\build_windows_msix.ps1 `
  -Runtime win-x64 `
  -Publisher "CN=Your Publisher" `
  -CertificatePath "C:\path\to\codesign.pfx" `
  -CertificatePassword "<password>" `
  -VerifySignature
```

可选参数：

- `-Version 0.1.0`：覆盖版本；MSIX 版本会补足为四段式 `0.1.0.0`；
- `-PackageName WinFunan.ShotNoTrack`：MSIX Identity Name（上架 Microsoft Store 时需使用 Partner Center 分配的 Identity）；
- `-PublisherDisplayName` / `-DisplayName` / `-ShortName` / `-Description`：显示信息；
- `-Runtime win-x64` 或 `win-arm64`：当前主要验证 `win-x64`；
- `-OutputDirectory`：输出目录（默认 `artifacts/windows`）；
- `-SkipPublish`：复用已有发布目录重新打包；
- `-TimestampUrl`：签名时间戳服务（默认 `http://timestamp.digicert.com`）。

输出位置：`artifacts/windows/packages/ShotNoTrack-<version>-<runtime>.msix`。

### 安装测试

签名证书必须被 Windows 信任（公开分发请使用受信任的代码签名证书，例如 EV 代码签名证书或云签名服务；自签名证书仅用于本机测试，需要先手动导入受信任存储）。

```powershell
Add-AppxPackage -Path .\artifacts\windows\packages\ShotNoTrack-0.1.0-win-x64.msix
```

如果使用 Microsoft Store，Identity/Publisher 需改为 Partner Center 分配的值，并使用对应的签名/提交流程；当前模板默认值是开发占位值。

## GitHub Actions

`.github/workflows/windows.yml`：

- 普通 push 到 `main` / pull request：运行 Core 测试、构建桌面宿主、生成**未签名** MSIX、验证包内 manifest/资产/无网络能力，并上传 `ShotNoTrack-windows-msix-unsigned` artifact；
- 手动触发 `Windows Desktop CI` 并勾选“发布签名 MSIX”：需要仓库 Secrets：
  - `WINDOWS_MSIX_CERTIFICATE_BASE64`：PFX 的 Base64；
  - `WINDOWS_MSIX_CERTIFICATE_PASSWORD`：PFX 密码；
  - `WINDOWS_MSIX_PUBLISHER`：证书 Subject，例如 `CN=Your Company`；
  - 构建签名 MSIX、用 `signtool verify /pa /v` 校验，并创建带 SHA-256 和证书信息的 **GitHub Draft Release**；
- Secrets 不会进入普通构建；自签名证书不能满足公开发布的可信度要求。

## 后续桌面路线

1. **Windows CNG / Windows Hello 头密钥保护**：实现 `IVaultHeaderKeyProtector` 的 Windows 适配器（优先 TPM-backed KSP + Windows Hello 用户确认，失败/取消/TPM 重置时回退恢复密钥），并补齐桌面本地化文案；需要评估 60 字节包装槽格式兼容性，必要时升级 Vault 包装格式。
2. **摄像头拍摄**：评估 Windows 相机采集与 JPEG 清洗/分片流程，或保持“导入文件”路径。
3. **桌面 Danger Mode**：评估 Windows 会话锁定/挂起事件、窗口失焦/关闭策略与应激退出。
4. **MSIX 多架构与商店**：补充 `win-arm64` bundle、Microsoft Store 打包/提审流程、受信任代码签名与自动更新策略。

---

<a id="english"></a>

## English

> The current Windows desktop build is a desktop MVP alongside the Android prototype and has not yet undergone an independent security audit. It has undergone multiple rounds of code self-review and fuzzing; the project's current high-level goal is to reach a stage where it has sufficient resources to obtain an independent security audit. You may experimentally store some moderately sensitive material, but it is not recommended as your sole archive location at this stage.

### Current scope (Windows desktop MVP)

The Windows host lives in `ShotNoTrack.Desktop/` and reuses `ShotNoTrack.Core` (vault, crypto, JPEG sanitization) and the shared `ShotNoTrack` Avalonia UI:

- First-run OOBE: AS IS disclaimer, legal-use warning, privacy-policy gate;
- Vault creation/layout parameters and one-time recovery-key confirmation;
- Recovery-key unlock of the vault header;
- Base unlock and a modal Base operations window: scan, read, write empty slots, clear slots, import files, export files, photo preview and full-screen viewer;
- File import: system file picker → read into memory only (no plaintext temp file, no original name/path retained) → JPEG sanitized and stored as Photo, other files encrypted as File;
- File export: system Save dialog; JPEGs are sanitized again before writing;
- Optional convenience auto-unlock (local key, at your own risk), secure keyboard, language switching, About/privacy-policy external link confirmation;
- Window capture exclusion: the main and Base windows use `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` on Windows 10 2004+ and fall back to `WDA_MONITOR` on older builds (best-effort; some capture drivers, remote-desktop stacks or VMs may ignore it);
- Basic Danger Mode cleanup/session revocation; the desktop build does not yet watch for screen-off or shaking;
- `AppxManifest.xml` declares only `runFullTrust` and **no network capabilities**.

### Differences / current limitations

- **Camera capture**: not yet wired on desktop. Capture buttons are hidden when unsupported; photos/videos/other files can be imported into a Base (limited to one Slot).
- **Platform key protection**: no Windows key protector yet. Use the recovery key or optional convenience auto-unlock. `IVaultHeaderKeyProtector` is ready for a future **Windows CNG / TPM + Windows Hello** adapter to replace Android Keystore, with recovery-key fallback.
- **Danger Mode**: no screen-lock/suspend auto-exit or shake trigger yet; enhanced hold/shake options are hidden on desktop. Closing the app disposes the vault and clears UI/session caches.
- **Android-only privacy options**: accessibility blocking, anti-tapjacking, screen-off cover traffic/mtime obfuscation and Android Keystore are hidden in desktop OOBE/Settings.
- **Data location**: the vault, preferences and optional `auto_unlock.key` default to `%LOCALAPPDATA%\ShotNoTrack\` (the UI shows the actual `vault.snt` path). Uninstalling the MSIX does not guarantee deleting this directory; back up/clean it yourself and keep the recovery key offline.
- **MSIX is not a sandbox**: a `runFullTrust` desktop app runs with the current user's privileges; the absence of network capability declarations means the app does not use network features, not that the OS enforces a network firewall.
- **File metadata**: JPEGs are sanitized on import; other files are encrypted as-is and their embedded metadata is not guaranteed to be removed.

### Build and run locally

Requires the .NET 10 SDK (Windows x64); no Android workload is needed.

```powershell
dotnet test ShotNoTrack.Core.Tests/ShotNoTrack.Core.Tests.csproj -c Release
dotnet build ShotNoTrack.Desktop/ShotNoTrack.Desktop.csproj -c Debug
dotnet run --project ShotNoTrack.Desktop/ShotNoTrack.Desktop.csproj -c Debug
```

### Build MSIX

Packaging script: `.github/scripts/build_windows_msix.ps1`; requires Windows SDK `makeappx.exe` (and `signtool.exe` for signing).

```powershell
# Unsigned MSIX (layout/manifest validation; cannot be installed as-is)
powershell -NoProfile -ExecutionPolicy Bypass -File .github\scripts\build_windows_msix.ps1 -Runtime win-x64

# Signed MSIX (Publisher must exactly match the certificate Subject)
powershell -NoProfile -ExecutionPolicy Bypass -File .github\scripts\build_windows_msix.ps1 `
  -Runtime win-x64 `
  -Publisher "CN=Your Publisher" `
  -CertificatePath "C:\path\to\codesign.pfx" `
  -CertificatePassword "<password>" `
  -VerifySignature
```

Output: `artifacts/windows/packages/ShotNoTrack-<version>-<runtime>.msix`.

Use `Add-AppxPackage -Path .\artifacts\windows\packages\ShotNoTrack-0.1.0-win-x64.msix` only after the signing certificate is trusted. For Microsoft Store distribution, replace the Identity/Publisher placeholders with values assigned by Partner Center and follow its signing/submission flow.

### GitHub Actions

`.github/workflows/windows.yml` runs Core tests, builds the desktop host, creates an **unsigned** MSIX for regular pushes/PRs and validates the manifest/payload/asset content and absence of network capabilities. Manual `Windows Desktop CI` dispatch with "release" checked uses `WINDOWS_MSIX_CERTIFICATE_BASE64`, `WINDOWS_MSIX_CERTIFICATE_PASSWORD` and `WINDOWS_MSIX_PUBLISHER` to build/verify a signed MSIX and create a **GitHub Draft Release**; normal builds never read signing secrets.

### Desktop roadmap

1. **Windows CNG / Windows Hello header-key protection** via `IVaultHeaderKeyProtector` (prefer TPM-backed KSP + Windows Hello user confirmation, fall back to recovery key; evaluate 60-byte wrap-slot compatibility or upgrade the wrap format), with desktop-specific UI strings.
2. **Camera capture** on Windows (or keep import-only as the supported path).
3. **Desktop Danger Mode** session-lock/suspend/shutdown hardening.
4. **MSIX multi-architecture/store**: `win-arm64` bundling, Microsoft Store packaging, trusted code signing and update policy.
