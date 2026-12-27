# Windows 桌面端、MSIX 与 InnoSetup / Windows Desktop, MSIX & InnoSetup

**简体中文** | [English](#english)

> Shot No Track 目前提供 Android 与 Windows 桌面端构建，尚未经过独立安全审计。已进行多轮代码自我审查和模糊测试；项目当前宏观目标是发展到拥有足够资源以获得独立安全审计的程度。您可以实验性存储一些中等敏感度的资料，但目前不建议将其作为唯一存档位置。本文件说明 Windows 桌面端的平台实现、构建、MSIX/InnoSetup 打包/签名与平台特定限制。

## Windows 桌面端能力

Windows 桌面端由 `ShotNoTrack.Desktop/` 承载，复用 `ShotNoTrack.Core` 的 Vault/密码学/JPEG 清洗逻辑和共享的 `ShotNoTrack` Avalonia UI：

- 首次启动 OOBE：AS IS 免责声明、合法使用警告、隐私政策门禁；
- Vault 创建、布局参数、恢复密钥显示确认；
- 恢复密钥解锁 Vault 头；
- Base 解锁与操作独立窗口：扫描、读取、写入空 Slot、清空 Slot、导入文件、导出文件、图片预览、全屏查看；
- **USB 摄像头拍照/录像**：使用内置的 MIT 开源组件 `secile/UsbCamera`（DirectShow 捕获，原始 RGB24 帧，无外部原生库）与 `secile/MotionJPEGWriter`（MJPEG AVI 封装），JPEG 编码使用 MIT SkiaSharp；支持主界面与解锁 Base 内的空闲 Slot 自动避让、摄像头/格式选择、实时预览；照片编码后经 `JpegSanitizer` 清洗，视频每帧 JPEG 编码后同样经 `JpegSanitizer` 清洗再写入 AVI；应用层将摄像头尺寸限制在 160×120–3840×2160 并使用 checked/64 位长度计算，vendored UsbCamera 已做本地边界与释放加固；视频为无声 MJPEG AVI，全程保存在内存中（不写明文临时文件，桌面版上限 64 MiB），导出时自动识别 RIFF/AVI 并使用 `.avi` 扩展名；
- 导入文件：系统文件选择器 → 内存读取（不写明文临时文件、不保存原文件名/路径）→ JPEG 自动清洗后存为 Photo，其他文件加密存为 File；
- 导出文件：系统保存对话框；JPEG 导出前再次清洗；若覆盖已有文件时写入/flush 失败，不会删除原有旧文件（仅删除本次新建的未完成文件）；
- **Windows Hello 门控的 CNG/TPM 头密钥保护**：通过 `IVaultHeaderKeyProtector` 接入 `WindowsCngHeaderKeyProtector`；生产路径**仅使用** `Microsoft Platform Crypto Provider`（TPM）生成不可导出的 RSA-2048 持久密钥，以 RSA-OAEP-SHA256 包装 32 字节 Vault 头密钥（44 字节认证明文：载荷版本 + provider + 10 字节随机令牌 + 32 字节头密钥）；每次 wrap/unwrap 前通过 WinRT `UserConsentVerifierInterop.RequestVerificationForWindowAsync` 以当前窗口为父窗口请求 Windows Hello 验证；未配置/不可用/取消/失败时 fail-closed 回退恢复密钥，**不会静默回退软件 KSP**；版本、provider、令牌和 256 字节 RSA 密文内联保存在 `.sntw` 容器头的 268 字节 CNG 槽中，不生成外部 `vault_header.cngwrap` 文件；CNG 非导出私钥本身仍保存在 TPM/CNG 密钥存储中，不会写入容器。槽被篡改/替换为不匹配数据或密钥失效时回退恢复密钥；设置页显示实际 provider。设置页另提供默认关闭的“无用户在场确认兼容模式”（`cng_no_presence_compat.txt`），用于账户无密码、Windows Hello 未配置或无法弹出验证的环境：开启后 wrap/unwrap 不再要求 Windows Hello/PIN，并持续显示橙色风险警告；该模式仍仅允许 TPM Platform Crypto Provider，不会启用或回退软件 KSP，OOBE 自动推荐流程也不会自动开启它；风险是同一用户会话中的恶意进程/远程控制工具/无人值守环境可直接调用 CNG 密钥，应用级用户在场门控失效，强度明显弱于离线恢复密钥；
- **`.sntw` Windows 容器格式与内联 CNG 槽**：Windows 桌面版创建和打开的容器文件默认名为 `vault.sntw`（Android 保持 `vault.snt` v4）；Windows 用户可自定义容器文件名，也可包含自定义扩展名（非 `.sntw` 扩展名也可使用，但界面会提示不推荐），文件格式仍使用 `.sntw` v4 封装配置；`.sntw` 保持 512 字节随机外观头封装与相同文件几何，但重新排布头部内部字段：恢复密钥包装 76 字节 + 加密 manifest 92 字节 + 自动解锁包装 76 字节 + 内联 CNG 槽 268 字节（版本 1 + provider 1 + 10 字节令牌 + 256 字节 RSA-2048 OAEP 密文），总计正好 512 字节；CNG 包装数据随容器保存，无外部 sidecar 文件。旧版桌面 `vault.snt` 容器不自动迁移（标准 `.snt` v4 仍由 Core 支持 Android/测试）；跨平台的 `.sntex` 整 Vault 交换格式见 [SNTEX.md](SNTEX.md)（Core 与共享 UI 均支持；设置页导出/导入 `.sntex`，锁定页也提供导入入口）；
- 可选便捷自动解锁（本地密钥，自担风险）、安全键盘、语言切换、语言/关于/隐私政策外链确认；
- **单实例互斥锁**：启动 GUI 时获取命名互斥锁 `Local\ShotNoTrack_Desktop_Singleton`，已有桌面实例时提示并退出，避免并发写入当前容器文件（默认 `vault.sntw`，CNG 包装数据内联在其中）；
- **自定义容器位置与不持久化位置**：OOBE、锁定页和设置中可选择任意文件夹和自定义文件名作为容器位置（Windows 默认文件名为 `vault.sntw`；可使用其他文件名或扩展名，非 `.sntw` 扩展名可用但界面提示不推荐）；支持“不在本机持久化记录容器位置（每次启动手动选择）”。持久化时完整容器路径（含自定义文件名）保存在 `vault_location.txt`；不持久化时只保存一个布尔开关（`vault_location_ephemeral.txt`），本机路径文件 `vault_location.txt` 会被随机覆写并删除；每次启动先显示容器位置选择页。位置选择使用**应用内文件夹/文件名选择器**，不调用 Windows Shell/Common Item Dialog，因此不会写入 Shell 的 `ComDlg32` 最近位置/MRU 历史，也不保存上次打开的位置；偏好设置与可选 `auto_unlock.key` 仍固定在 `%LOCALAPPDATA%\ShotNoTrack\`，CNG 包装数据内联在容器头中并随容器移动。切换已有解锁会话的容器位置会先释放会话并需要在新位置重新解锁或创建 Vault；
- **PC 容器文件日期随机化（设置项，默认启用）**：设置页提供“操作容器后随机化容器文件日期”开关（偏好文件 `pc_randomize_container_dates.txt`，默认启用）。开启后，创建/恢复容器以及写入/清空 Slot、激活或更新 Base、cover traffic、更新 Keystore/CNG/自动解锁密钥包装等容器操作后，会尽力将当前容器文件（默认 `vault.sntw`）的创建时间、最后修改时间、最后访问时间以及（Windows 支持时）变更时间随机化为过去 2–365 天内的不同时间，以掩盖真实操作时间。关闭后操作容器不再修改容器文件日期；关闭期间打开/创建容器也不会执行随机化。该行为只作用于容器文件本身，不保证目录时间、NTFS 日志/快照、云同步或备份记录被清除；部分文件系统或同步盘可能拒绝/覆盖这些时间。Android 仍保持原有 manifest mtime 逻辑；
- 窗口捕获排除与桌面呈现修复：主窗口、Base 操作窗口和相机窗口在防截图保护开启时（默认开启）于首次显示前（句柄可用时）应用 `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`，旧版本回退 `WDA_MONITOR`；若句柄尚不可用，则延后到首帧呈现后应用，避免在首次合成中途修改 affinity 导致 Windows 11 输入命中延迟/需移动窗口才响应以及系统主题色边框残留。Windows 11 22000+ 通过 `DWMWA_BORDER_COLOR = DWMWA_COLOR_NONE` 抑制系统强调色窗口边框；窗口打开后主动激活以接收首次点击；固定尺寸窗口会按所属屏幕工作区（含 DPI 缩放）收敛高度/宽度，避免标题栏被推到屏幕外。防截图保护默认开启，仅可在设置中修改（OOBE 不提供开关）：每次开启/关闭前需在画布上依次点击随机生成的 1–4 号圆点，点错圆点或空白处会立即重新随机生成全部位置并从 1 重来，以降低固定坐标盲选/输入注入攻击风险；每累计失败 5 次冻结 10 秒，累计失败达到 100 次后每满 5 次失败冻结 1 小时，冻结期间忽略点击并显示剩余时间，重新打开挑战仍保留剩余时间，失败计数与冻结截止时间本地持久化且仅在成功后清零；关闭后窗口调用 `SetWindowDisplayAffinity(WDA_NONE)` 清除捕获排除，系统截图/录屏/最近任务缩略图可能捕获内容。捕获排除仍为尽力而为，部分采集驱动/远程桌面/虚拟机可能忽略；
- **桌面 Danger Mode 应急退出与“按住 F8 操作 Base”子选项**：开启危险模式后，主界面与 Base 操作窗口显示“应急退出（危险模式）”按钮；触发后清除头密钥认证缓存、Dispose 主/Base ViewModel（关闭 Vault 句柄、清零 pinned 缓冲）、关闭窗口、请求 Avalonia lifetime 关闭，并在短暂宽限后 `Environment.Exit(0)` 强制终止进程。失焦时仍吊销认证缓存；当前桌面版尚不监听息屏/锁屏/系统挂起或强晃动。危险模式下可另启用“操作 Base 时必须按住 F8”子选项（持久化偏好 `danger_pc_hold_key.txt`，默认关闭）：进入 Base 操作窗口后内容默认禁用，必须在窗口内持续按住 F8 才能操作；松开 F8、窗口失去焦点（Alt+Tab、打开系统文件对话框或 Base 相机窗口等）或未按住 F8 就关闭 Base 窗口，都会立即清理会话并触发与应急退出相同的强制退出流程；按住 F8 时正常关闭 Base 窗口则走普通清理流程。该保护是应用级键盘/窗口焦点门控，不是物理按键状态证明；恶意同用户进程注入输入或阻止进程退出不在防护范围内；
- `AppxManifest.xml` 通过 XML 解析与 allowlist 校验，必须且只能声明 `runFullTrust`，**不声明网络能力**；MSIX 不是沙箱/防火墙。

### 平台说明与当前限制

- **相机拍摄**：基于 MIT `secile/UsbCamera` 的 DirectShow 捕获，面向 UVC/DirectShow 摄像头；某些仅暴露 Media Foundation 的内置摄像头可能不会出现在设备列表。尺寸限制为 160×120–3840×2160，异常帧/尺寸被拒绝；照片为清洗后的 JPEG，视频每帧同样经 `JpegSanitizer` 清洗后写入无声 MotionJPEG AVI（不是 MP4/H.264，暂不支持音频），受所选 Slot 预算与 64 MiB 内存/文件上限限制；vendored UsbCamera 已本地修补帧/stride 上限、`BufferCB` 长度校验与 `AM_MEDIA_TYPE` 释放，但仍保留上游 MIT 许可且未经本环境物理摄像头验证；桌面相机窗口在打开时调用系统摄像头，实际设备访问还受 Windows“允许桌面应用访问相机”隐私设置约束。无摄像头时窗口会提示，可继续使用“导入文件”。
- **平台密钥保护**：Windows Hello 门控的 Windows CNG/TPM 保护已实现（仅 TPM Platform Crypto Provider，不静默回退软件 KSP），但仍有以下限制：① Windows Hello 门控是应用级用户存在认证，不是 TPM/KSP 对每次密钥操作的强制跨进程授权，同用户恶意进程仍可能直接调用 CNG 密钥接口；② TPM 不可用/key 创建失败/Windows Hello 未配置或取消时 fail-closed 回退恢复密钥（软件 KSP 仅用于隔离的 `--self-test-cng` 诊断构造）；若账户无密码或 Hello 无法配置，可在设置中显式开启默认关闭的“无用户在场确认兼容模式”绕过 Hello 提示，但必须接受橙色风险警告：同一用户会话内的恶意进程、远程控制工具或无人值守环境可直接调用 CNG 密钥，应用级在场门控失效；OOBE 不会自动开启该兼容模式；③ CNG 密文和 provider 元数据内联保存在 `.sntw` 容器头的 268 字节 CNG 槽中，不再依赖外部包装文件；但 TPM 密钥与本机绑定，复制 `.sntw` 到其他机器后仍只能使用恢复密钥；槽被篡改、版本/provider/令牌与 OAEP 明文不匹配时会被拒绝；槽写入不是 WAL 事务；④ 未经过独立安全审计。恢复密钥始终作为兜底。
- **Danger Mode**：桌面端主界面和 Base 操作窗口提供“应急退出（危险模式）”按钮，清理会话后强制退出进程；失焦吊销认证缓存；提供“操作 Base 时必须按住 F8”子选项（松开按键、窗口失焦或未按住就关闭 Base 窗口触发强制退出，系统文件对话框/相机窗口等导致失焦的操作也会触发；按住 F8 正常关闭窗口可用）。固定使用 F8，不提供自定义按键；保护依赖应用收到键盘与焦点事件，恶意同用户进程注入输入、屏蔽事件或阻止进程退出时不能保证生效。暂不支持屏幕锁定/系统挂起自动退出或强晃动；Android 式强晃动/多点触控按住使能选项在桌面端隐藏。强制退出不保证操作系统/固件缓存被物理擦除。
- **防截图保护限制**：Windows 捕获排除仅为 best-effort，系统版本、采集驱动、远程桌面、虚拟机、外部摄像头及系统漏洞都可能绕过；用户可在设置中完成随机位置点击验证后关闭，关闭期间应用窗口可能被截图/录屏/最近任务缩略图捕获；Android 端通过 `FLAG_SECURE` 实现并在同一设置/验证入口控制，切换 Activity/Dialog 时按偏好重新应用；随机位置验证与失败冻结（5 次失败冻结 10 秒；累计 100 次后每 5 次失败冻结 1 小时）用于提高固定坐标盲选/输入注入与反复盲试成本，不防御可读取/注入 UI 事件的高权限恶意软件或无障碍滥用；能修改/删除本机应用数据或调整系统时钟的同用户/高权限攻击者可绕过冻结。
- **容器文件日期随机化限制**：该设置只尽力修改容器文件的时间戳；文件系统拒绝句柄级时间修改、文件系统日志（如 NTFS USN）、卷影副本/快照、云同步/网盘版本历史、备份软件、杀毒/索引服务、目录时间以及文件大小/块级变化仍可能暴露真实操作时间或活动模式；Windows 的 ChangeTime 依赖 `SetFileInformationByHandle`，失败时回退到 .NET 逐字段设置；创建时间、访问时间、修改时间每次独立随机到过去 2–365 天，可能出现不符合常规顺序的组合；该功能不提供取证级时间隐藏，也不影响 Android 的 manifest mtime 行为。
- **Android 专属隐私选项**：无障碍屏蔽、防点击劫持、息屏封面流量/mtime 混淆、Android Keystore 在桌面设置和 OOBE 中隐藏。
- **数据位置**：偏好设置（包括 PC 容器日期随机化开关 `pc_randomize_container_dates.txt`、防截图开关 `screenshot_protection.txt`、防截图挑战失败计数/冻结截止时间 `screenshot_challenge_failures.txt` / `screenshot_challenge_lockout_until.txt` 与 CNG 无用户在场兼容开关 `cng_no_presence_compat.txt`）和可选的 `auto_unlock.key` 固定在 `%LOCALAPPDATA%\ShotNoTrack\`；Vault 默认也位于该目录（`vault.sntw`），但可通过 OOBE/锁定页/设置选择任意文件夹和文件名（可包含扩展名，非 `.sntw` 扩展名可用但不推荐）。启用 CNG 保护后，包装数据内联在容器文件头部的 CNG 槽中，随容器文件移动，没有单独的 `vault_header.cngwrap` 文件。持久化模式会在 `%LOCALAPPDATA%\ShotNoTrack\vault_location.txt` 保存所选完整容器路径（含自定义文件名；默认路径不写覆盖文件）；不持久化模式会删除该路径文件，仅保留布尔开关，每次启动需手动选择。MSIX 卸载不保证删除 `%LOCALAPPDATA%\ShotNoTrack\` 或自定义 Vault 位置的容器文件；卸载前请自行备份或清理，恢复密钥仍必须离线保存。
- **MSIX 不是沙箱隔离**：`runFullTrust` 桌面应用拥有当前用户权限；无网络能力声明是 XML allowlist 校验后的清单声明，表示应用不使用网络功能，不等价于操作系统级网络防火墙或 AppContainer 沙箱。当前 Windows MSIX 不生成 SLSA Artifact Attestation，发布时请依赖 SHA-256、signtool 签名与受保护的 main/`release` 环境记录。
- **JPEG/其他文件**：JPEG 会在导入时清洗元数据；视频逐帧 JPEG 在写入 AVI 前清洗；其他文件按原样加密，不保证清除文件自身内嵌元数据。

## 本地构建与运行

需要 .NET 10 SDK（Windows x64）。桌面工程不依赖 Android workload。

```powershell
# Core 测试
dotnet test ShotNoTrack.Core.Tests/ShotNoTrack.Core.Tests.csproj -c Release

# 直接构建/运行桌面宿主
dotnet build ShotNoTrack.Desktop/ShotNoTrack.Desktop.csproj -c Debug
dotnet run --project ShotNoTrack.Desktop/ShotNoTrack.Desktop.csproj -c Debug

# 自检需要 Release 可执行文件
dotnet build ShotNoTrack.Desktop/ShotNoTrack.Desktop.csproj -c Release

# CNG 集成自检（隔离测试密钥/临时 .sntw 容器；0=通过，2=本机无可用 CNG KSP）
ShotNoTrack.Desktop\bin\Release\net10.0-windows10.0.19041.0\ShotNoTrack.Desktop.exe --self-test-cng

# 相机编解码自检（合成帧 → SkiaSharp JPEG → JpegSanitizer → MJPEG AVI，无需真实摄像头）
ShotNoTrack.Desktop\bin\Release\net10.0-windows10.0.19041.0\ShotNoTrack.Desktop.exe --self-test-camera
```

> 桌面工程面向 `net10.0-windows10.0.19041.0` 以使用 WinRT `UserConsentVerifierInterop`；实际输出路径可能含 `net10.0-windows10.0.19041.0`，自动化脚本应递归查找 `ShotNoTrack.Desktop.exe`。当前开发/沙箱环境未提供可用的 CNG 密钥存储提供程序时，生产 UI 会隐藏/禁用桌面 CNG 设置并继续使用恢复密钥；`--self-test-cng` 使用隔离的 `requireUserPresence:false, allowSoftwareFallback:true` 诊断构造和临时 `.sntw` 容器验证 CNG 内联槽包装/解包/元数据篡改拒绝/清理流程（CI 运行），生产路径仍是 TPM-only + Windows Hello。硬件 TPM/Windows Hello 与物理摄像头采集仍需在真实 Windows 设备上人工验证；`--self-test-camera` 验证逐帧清洗和 AVI 容器。

## 构建 MSIX

MSIX 打包脚本：`.github/scripts/build_windows_msix.ps1`。在 Windows 上需要 Windows SDK 的 `makeappx.exe`（签名还需要 `signtool.exe`）。

```powershell
# 生成未签名 MSIX（用于检查布局/manifest；无法直接安装）
powershell -NoProfile -ExecutionPolicy Bypass -File .github\scripts\build_windows_msix.ps1 `
  -Runtime win-x64

# 签名 MSIX（推荐：证书已导入当前用户证书存储，使用 thumbprint 签名，不在命令行传密码）
powershell -NoProfile -ExecutionPolicy Bypass -File .github\scripts\build_windows_msix.ps1 `
  -Runtime win-x64 `
  -Publisher "CN=Your Publisher" `
  -CertificateThumbprint "0123456789ABCDEF0123456789ABCDEF01234567" `
  -VerifySignature

# 本地兼容模式：Publisher 必须与证书 Subject 精确一致
powershell -NoProfile -ExecutionPolicy Bypass -File .github\scripts\build_windows_msix.ps1 `
  -Runtime win-x64 `
  -Publisher "CN=Your Publisher" `
  -CertificatePath "C:\path\to\codesign.pfx" `
  -CertificatePassword "<password>" `
  -VerifySignature

# 对已有 MSIX 使用证书 thumbprint 签名（CI release job 使用此脚本）
powershell -NoProfile -ExecutionPolicy Bypass -File .github\scripts\sign_windows_msix.ps1 `
  -PackagePath "artifacts\windows\packages\ShotNoTrack-0.1.0-win-x64.msix" `
  -CertificateThumbprint "0123456789ABCDEF0123456789ABCDEF01234567" `
  -VerifySignature
```

可选参数：

- `-Version 0.1.0`：覆盖版本；MSIX 版本会补足为四段式 `0.1.0.0`；
- `-PackageName WinFunan.ShotNoTrack`：MSIX Identity Name（上架 Microsoft Store 时需使用 Partner Center 分配的 Identity）；
- `-PublisherDisplayName` / `-DisplayName` / `-ShortName` / `-Description`：显示信息；
- `-Runtime win-x64` 或 `win-arm64`：当前主要验证 `win-x64`；
- `-OutputDirectory`：输出目录（默认 `artifacts/windows`）；
- `-SkipPublish`：复用已有发布目录重新打包；
- `-CertificateThumbprint`：已在当前用户证书存储中的证书 SHA-1 thumbprint（推荐，避免密码出现在命令行）；`-CertificateThumbprint` 与 `-CertificatePath` 不能同时使用；
- `-TimestampUrl`：签名时间戳服务，必须为 HTTPS URL，默认 `https://timestamp.digicert.com`；任何非 `https://` 值会被拒绝。

打包脚本会生成并校验 `AppxManifest.xml`（XML allowlist 仅允许一个 `runFullTrust` 能力），并在 MSIX `licenses/` 目录附带许可证与 `licenses/SOURCE-OFFER.txt` 对应源码提供说明。

输出位置：`artifacts/windows/packages/ShotNoTrack-<version>-<runtime>.msix`。该目录同时包含 `SelfSignAndInstallMsix.bat`。

### 安装测试

签名证书必须被 Windows 信任（公开分发请使用受信任的代码签名证书，例如 EV 代码签名证书或云签名服务；自签名证书仅用于本机测试，需要先手动导入受信任存储）。

```powershell
Add-AppxPackage -Path .\artifacts\windows\packages\ShotNoTrack-0.1.0-win-x64.msix
```

#### 未签名 CI artifact 的一键自签名与安装

CI 上传的 `ShotNoTrack-windows-msix-unsigned` artifact 解压后，会在同一目录中包含 `.msix` 与 `SelfSignAndInstallMsix.bat`。双击或运行该 `.bat`，在 UAC 提示中允许管理员权限后，脚本会：

1. 在脚本所在目录查找唯一的 `.msix`，并从其 `AppxManifest.xml` 读取 `Publisher`；
2. 生成与 `Publisher` 匹配的临时 RSA-2048 代码签名证书（`CN=WinFunan` 等），将公钥证书导入 `Cert:\LocalMachine\Root`；
3. 使用本机 Windows SDK 的 `signtool.exe` 对同目录的 `.msix` 自签名并校验签名；
4. 调用 `Add-AppxPackage` 为当前用户安装，并清理当前用户证书存储中的临时私钥证书（保留受信任根中的公钥证书）。

注意事项：

- 需要 Windows 10 2004+，以及 Windows SDK 的 `signtool.exe`（PATH 或 `Windows Kits\10\bin` 下）；脚本不会自动下载或安装 SDK；
- 目录中必须恰好有一个 `.msix`；脚本不会修改其他文件；
- 若包已经带有有效且受信任的签名，脚本会跳过自签名，直接验证并安装；若已有无效/不受信任签名，则会拒绝并提示重新下载未签名 artifact；
- 自签名证书会保留在 `LocalMachine\Root` 中，脚本结束时会打印其 thumbprint。不再需要时，可用管理员 PowerShell 执行：
  ```powershell
  Remove-Item -LiteralPath 'Cert:\LocalMachine\Root\<thumbprint>' -Force
  ```
- 自签名仅适合本地测试，不能替代公开分发的可信代码签名；不要将自签名安装包作为公开受信任版本分发。

如果使用 Microsoft Store，Identity/Publisher 需改为 Partner Center 分配的值，并使用对应的签名/提交流程；当前模板默认值是开发占位值。

## 构建 InnoSetup 安装包

InnoSetup 安装包直接打包 `ShotNoTrack.Desktop` 的 Win32 发布输出，不依赖 MSIX 清单、包身份或 MSIX 证书；适合不希望处理 MSIX 证书链/受信任根的场景。脚本：`.github/scripts/build_windows_inno.ps1`，安装脚本模板：`ShotNoTrack.Desktop/Packaging/InnoSetup/ShotNoTrack.iss`。本地需要 .NET 10 SDK 和 Inno Setup 6（`ISCC.exe`，默认自动搜索 PATH/Program Files，或通过 `-IsccPath` 指定）。

```powershell
# 生成未签名 InnoSetup 安装包（自包含 win-x64 发布 + 许可证/源码说明）
powershell -NoProfile -ExecutionPolicy Bypass -File .github\scripts\build_windows_inno.ps1 `
  -Runtime win-x64

# 可选：使用普通 Authenticode 代码签名证书（不是 MSIX 证书）签名安装包
powershell -NoProfile -ExecutionPolicy Bypass -File .github\scripts\build_windows_inno.ps1 `
  -Runtime win-x64 `
  -CertificateThumbprint "0123456789ABCDEF0123456789ABCDEF01234567" `
  -VerifySignature
```

默认行为与 MSIX 的差异：

- 每个用户安装到 `%LOCALAPPDATA%\Programs\ShotNoTrack`，默认无需管理员权限；创建开始菜单快捷方式，桌面快捷方式为可选任务；
- 卸载器只删除安装目录和快捷方式，**不会删除 `%LOCALAPPDATA%\ShotNoTrack` 中的 Vault、偏好、`vault_location.txt` 或 `auto_unlock.key`**；
- 安装包内置 `licenses/`（许可证全文、`SOURCE-OFFER.txt` 与第三方许可）以及根目录 `NOTICE`/`LICENSE`；
- 传统 Win32 安装包不提供 AppContainer 沙箱；应用不请求或使用网络功能，且仍保持 Windows Hello 门控的 TPM-only CNG 生产路径；
- 默认产物是未签名可执行文件，Windows 可能显示未知发布者或 SmartScreen 提示。公开分发前应使用受信任的普通代码签名证书签名；这与 MSIX 打包证书无关；
- 输出：`artifacts/windows/packages/ShotNoTrack-<version>-<runtime>-setup.exe` 及同名 `.sha256`；`-Version`、`-OutputDirectory`、`-SkipPublish`、`-IsccPath`、`-CertificatePath`/`-CertificatePassword`、`-CertificateThumbprint`、`-TimestampUrl`（必须 HTTPS）和 `-VerifySignature` 可选。

## GitHub Actions

`.github/workflows/windows.yml`：

- 普通 push 到 `main` / pull request：运行 Core 测试、构建桌面宿主、运行 `--self-test-cng`（软件回退隔离诊断）与 `--self-test-camera`、生成**未签名** MSIX、通过 XML 解析/allowlist 验证包内 manifest 仅含 `runFullTrust`/资产/许可证/`SOURCE-OFFER.txt`，并上传 `ShotNoTrack-windows-msix-unsigned` artifact（包含 `.msix` 与同目录的 `SelfSignAndInstallMsix.bat` 自签名安装脚本）；同时构建并静默安装冒烟验证未签名 InnoSetup 安装包（检查安装文件、`licenses/`、卸载器，并在安装后的程序上运行 `--self-test-camera`），上传 `ShotNoTrack-windows-inno-unsigned` artifact（含 `.exe` 与 `.sha256`）；
- 签名发布仅允许从 `refs/heads/main` 手动触发 `Windows Desktop CI` 并勾选“发布签名 MSIX”，且必须通过名为 `release` 的受保护 GitHub Environment 审批。请在仓库 Settings → Environments 创建 `release`，配置 required reviewers 并把 deployment branches 限制为 `main`；建议将以下 Secrets 存在该环境中：
  - `WINDOWS_MSIX_CERTIFICATE_BASE64`：PFX 的 Base64；
  - `WINDOWS_MSIX_CERTIFICATE_PASSWORD`：PFX 密码；
  - `WINDOWS_MSIX_PUBLISHER`：证书 Subject，例如 `CN=Your Company`；
- 非 `main` 分支的 release 派发会被直接拒绝；普通 `build` job 从不读取签名 Secrets。`release` job 在审批后读取 Secrets，通过 SecureString 将 PFX 导入临时当前用户证书存储并立即删除 PFX，使用证书 thumbprint 调用 signtool（命令行不传密码），签名并 `signtool verify /pa /v` 校验后移除证书（`always()` 清理残留 PFX/证书），随后直接创建带 SHA-256、证书指纹、能力与来源说明的 **GitHub Draft Release**；不会上传已签名 MSIX artifact；
- 手动触发 `Windows Desktop CI` 并勾选“发布 InnoSetup 安装包草稿”（`inno_release`）时，`inno_release` job 同样只允许从 `refs/heads/main` 触发并经过 `release` 环境审批；它下载已构建并验证过的未签名 InnoSetup 安装包及 `.sha256`，创建带 SHA-256、未签名警告、安装/卸载行为、能力说明与双端截图的 **GitHub Draft Release**。当前不自动为 InnoSetup 安装包签名；如需签名，需使用普通 Authenticode 代码签名证书并配置相应 Secrets/步骤；
- MSIX 清单仅允许 `runFullTrust`（XML allowlist），无网络 capability 只是声明而非强制网络隔离或沙箱；时间戳 URL 强制 HTTPS；MSIX/InnoSetup 内均附带 LGPL 对应源码提供说明；
- **Windows MSIX 与当前 InnoSetup 工作流均不生成 SLSA Artifact Attestation**；Artifact Attestation 仅适用于 Android APK；自签名证书或未签名安装包不能满足公开发布的可信度要求。

## 后续桌面路线

1. **CNG/Windows Hello 强化**：Windows Hello 应用级门控与 TPM-only fail-closed 已接入，CNG 包装数据已内联进 `.sntw` 容器头（不再使用 `vault_header.cngwrap`）；后续评估提供更接近 TPM/KSP 强制跨进程授权的方案（如 Windows Hello 绑定密钥/凭据）、进一步改进 `.sntex` 导入导出体验（见 [SNTEX.md](SNTEX.md)）、TPM 重置/密钥失效的恢复提示，以及 CNG 槽写入的事务化。
2. **摄像头与媒体**：评估 Media Foundation 回退采集、H.264/MP4 录制、硬件摄像头回归测试与 ARM64 采集验证。
3. **桌面 Danger Mode**：评估 Windows 会话锁定/挂起/锁屏事件监听与更细粒度的应急手势。
4. **MSIX 多架构与商店**：补充 `win-arm64` bundle、Microsoft Store 打包/提审流程、受信任代码签名与自动更新策略；评估为 Windows MSIX 增加受保护的构建来源证明。

---

<a id="english"></a>

## English

> Shot No Track currently provides Android and Windows desktop builds and has not yet undergone an independent security audit. It has undergone multiple rounds of code self-review and fuzzing; the project's current high-level goal is to reach a stage where it has sufficient resources to obtain an independent security audit. You may experimentally store some moderately sensitive material, but it is not recommended as your sole archive location at this stage. This document covers the Windows desktop platform implementation, build, MSIX/InnoSetup packaging/signing and platform-specific limitations.

### Windows desktop capabilities

The Windows desktop app is hosted in `ShotNoTrack.Desktop/` and reuses `ShotNoTrack.Core` (vault, crypto, JPEG sanitization) and the shared `ShotNoTrack` Avalonia UI:

- First-run OOBE: AS IS disclaimer, legal-use warning, privacy-policy gate;
- Vault creation/layout parameters and one-time recovery-key confirmation;
- Recovery-key unlock of the vault header;
- Base unlock and a modal Base operations window: scan, read, write empty slots, clear slots, import files, export files, photo preview and full-screen viewer;
- **USB camera photo/video capture** using vendored MIT `secile/UsbCamera` (DirectShow capture, raw RGB24 frames, no native dependency) and MIT `secile/MotionJPEGWriter` (MJPEG AVI container), with MIT SkiaSharp for JPEG encoding. Supports camera/format selection, live preview, target Base/Slot selection and free-Slot avoidance in unlocked Bases. Photos pass through `JpegSanitizer`; each video frame is JPEG-encoded and also sanitized with `JpegSanitizer` before entering the AVI container. App code bounds camera dimensions to 160×120–3840×2160 with checked/64-bit length arithmetic, and vendored UsbCamera carries local bounds/cleanup hardening. Videos are silent MJPEG AVI kept entirely in memory (no plaintext temp file, desktop cap 64 MiB) and exported with `.avi` when the RIFF/AVI signature is detected;
- File import: system file picker → read into memory only (no plaintext temp file, no original name/path retained) → JPEG sanitized and stored as Photo, other files encrypted as File;
- File export: system Save dialog; JPEGs are sanitized again before writing; if writing/flushing an overwrite fails, a pre-existing target is preserved rather than deleted (only a newly created incomplete file is removed);
- **Windows Hello-gated CNG/TPM header-key protection** via `IVaultHeaderKeyProtector` (`WindowsCngHeaderKeyProtector`): the production path uses **only** `Microsoft Platform Crypto Provider` (TPM) to create a non-exportable persisted RSA-2048 key that wraps the 32-byte vault header key with RSA-OAEP-SHA256 over a 44-byte authenticated plaintext (payload version + provider id + 10-byte random token + 32-byte header key). Every wrap/unwrap first requires Windows Hello through WinRT `UserConsentVerifierInterop.RequestVerificationForWindowAsync` with the active window as parent; unconfigured/unavailable/cancelled/failed verification fails closed to recovery-key entry and **never silently falls back to a software KSP**. The version, provider, token and 256-byte RSA ciphertext are stored inline in the 268-byte CNG slot of the `.sntw` container header, with no external `vault_header.cngwrap` file; the non-exportable CNG private key itself stays in the TPM/CNG key store and is never written to the container. A tampered/mismatched slot or invalidated key falls back to the recovery key. UI status shows the actual provider. Settings also offers a default-off no-user-presence compatibility mode (`cng_no_presence_compat.txt`) for accounts without a password or systems where Windows Hello is unconfigured/unavailable: when enabled, wrap/unwrap no longer requests Windows Hello/PIN and an orange risk warning remains visible. It still allows only the TPM Platform Crypto Provider and never enables/falls back to a software KSP; the OOBE automatic recommendation flow never enables it automatically. Risk: malicious same-user processes, remote-control tooling, or unattended environments can invoke the CNG key directly, so application-level user-presence gating is lost and protection is clearly weaker than an offline recovery key;
- **`.sntw` Windows container format and inline CNG slot**: the Windows desktop build creates and opens containers whose default file name is `vault.sntw` (Android keeps `vault.snt` v4); Windows users can choose a custom file name and custom extension (extensions other than `.sntw` work, with a not-recommended hint in the UI), while the file still uses the `.sntw` v4 envelope profile. `.sntw` keeps the same 512-byte random-looking header envelope and file geometry, but re-lays out the envelope fields: recovery wrap 76 bytes + encrypted manifest 92 bytes + auto-unlock wrap 76 bytes + inline CNG slot 268 bytes (version 1 + provider 1 + 10-byte token + 256-byte RSA-2048 OAEP ciphertext), exactly 512 bytes. CNG wrap data therefore travels with the container with no external sidecar file. Legacy desktop `vault.snt` containers are not migrated automatically (standard `.snt` v4 remains supported by Core for Android/tests); the cross-platform `.sntex` whole-vault exchange format is documented in [SNTEX.md](SNTEX.md) (supported by Core and the shared UI; Settings provides `.sntex` export/import, and the locked screen also offers an import entry);
- Optional convenience auto-unlock (local key, at your own risk), secure keyboard, language switching, About/privacy-policy external link confirmation;
- **Single-instance mutex**: GUI startup acquires `Local\ShotNoTrack_Desktop_Singleton`; a second desktop instance shows a message and exits, preventing concurrent writes to the current container file (default `vault.sntw`, whose header contains the CNG wrap data);
- **Custom container location and non-persistent location**: OOBE, the locked screen and Settings allow choosing any folder and custom file name for the container (default file name `vault.sntw`; other file names and extensions are allowed, with non-`.sntw` extensions shown as not recommended), plus "Do not persist the container location (choose manually every launch)". In persistent mode the full selected container path (including a custom file name) is stored in `vault_location.txt`. In non-persistent mode only a boolean switch (`vault_location_ephemeral.txt`) is kept; the local path file `vault_location.txt` is overwritten with random bytes and deleted, and every launch starts with the container-location selection screen. Container selection uses an **in-app folder/file-name chooser**, not the Windows Shell/Common Item Dialog, so it does not write Shell `ComDlg32` recent-location/MRU history and does not remember the last opened location. Preferences and the optional `auto_unlock.key` remain fixed under `%LOCALAPPDATA%\ShotNoTrack\`; CNG wrap data is inline in the container header and moves with the container. Switching the container location from an unlocked session releases that session first and requires unlocking or creating a vault at the new location;
- **PC container file date randomization (Settings option, default enabled)**: Settings provides a "Randomize container file dates after container operations" switch (preference file `pc_randomize_container_dates.txt`, enabled by default). When on, after creating/opening-for-recovery containers and container operations such as writing/clearing Slots, activating/updating Bases, cover traffic or updating Keystore/CNG/auto-unlock key wraps, the app best-effort randomizes the current container file's (default `vault.sntw`) creation, last-write, last-access and (where Windows supports it) change timestamps to varied times 2–365 days in the past to mask real operation times. When off, container operations no longer change container file dates, and opening/creating containers while off does not randomize them. This affects only the container file; directory timestamps, NTFS logs/snapshots, cloud sync and backups are not guaranteed to be cleared, and some filesystems or sync clients may reject/overwrite these timestamps. Android keeps the existing manifest mtime behavior;
- Window capture exclusion and desktop presentation fixes: when screenshot protection is enabled (the default), the main, Base and camera windows apply `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` before first presentation when the native handle is available (falling back to `WDA_MONITOR` on older builds). If the handle is not yet available, affinity is deferred until after the first frame presents, avoiding mid-composition affinity changes that can delay pointer hit-testing until a window move or leave Windows 11 accent-border residue. On Windows 11 build 22000+, `DWMWA_BORDER_COLOR = DWMWA_COLOR_NONE` suppresses the system accent window border; freshly opened windows are explicitly activated so the first click is accepted; fixed-size windows are fitted to the owner screen's working area (including DPI scaling) so the title bar cannot be pushed off-screen. Screenshot protection is enabled by default and can only be changed in Settings (not OOBE): each enable/disable requires clicking freshly randomized numbered targets 1–4 in order on a canvas; a wrong target or empty-space click immediately regenerates all positions and restarts from 1 to reduce fixed-coordinate blind-input/injection attacks; every fifth failure freezes the challenge for 10 seconds, and once cumulative failures reach 100, every subsequent fifth failure freezes it for 1 hour. Frozen challenges ignore clicks, show the remaining wait, and reopen with the remaining freeze time; the failure count and freeze deadline are persisted locally and reset only after the challenge succeeds. Disabling calls `SetWindowDisplayAffinity(WDA_NONE)` to clear capture exclusion, allowing system screenshots/recording/recent-task thumbnails to capture app content. Capture exclusion remains best-effort (some capture drivers, remote-desktop stacks or VMs may ignore it);
- **Desktop Danger Mode emergency exit and the "hold F8 while operating Base" sub-option**: when Danger Mode is enabled, the main and Base operations windows show an "Emergency exit (Danger Mode)" button. Triggering it clears the header-key auth cache, disposes the main/Base ViewModels (closing vault handles and zeroing pinned buffers), closes windows, requests Avalonia lifetime shutdown, and force-terminates the process via `Environment.Exit(0)` after a short grace period. Deactivation still revokes the auth cache. Desktop still does not watch for screen lock/off/suspend or strong shaking. Danger Mode also offers an opt-in "hold F8 while operating Base" sub-option (persisted preference `danger_pc_hold_key.txt`, default off): the Base operations window starts with its content disabled and requires continuously holding F8 inside the window; releasing F8, losing window focus (for example Alt+Tab, a system file dialog or the Base camera window), or closing the Base window without holding F8 immediately clears the session and triggers the same forced-exit path as emergency exit; closing while holding F8 performs the normal cleanup path. This is an application-level keyboard/window-focus gate, not proof of physical key state; a malicious same-user process injecting input or blocking process termination is outside its protection;
- `AppxManifest.xml` is parsed as XML and validated with an allowlist requiring exactly one `runFullTrust` and **no network capabilities**; the MSIX is not a sandbox or firewall.

### Platform notes and current limitations

- **Camera capture**: DirectShow/UVC capture via vendored MIT `secile/UsbCamera`; some internal cameras that only expose Media Foundation may not appear in the device list. Dimensions are bounded to 160×120–3840×2160 and invalid sizes/frames are rejected; photos are sanitized JPEGs and video frames are also sanitized with `JpegSanitizer` before being written as silent MotionJPEG AVI (not MP4/H.264, no audio), bounded by the selected Slot budget and a 64 MiB in-memory cap. Vendored UsbCamera has local patches for frame/stride bounds, `BufferCB` length validation and `AM_MEDIA_TYPE` cleanup, remains MIT-licensed and has not been validated on physical camera hardware in this environment. Opening the desktop camera window accesses the system camera; device access also depends on the Windows "Let desktop apps access your camera" privacy setting. With no camera, the window explains this and file import remains available.
- **Platform key protection**: Windows Hello-gated Windows CNG/TPM protection is implemented (TPM-only Platform Crypto Provider, no silent software-KSP fallback), with these limitations: (1) the Windows Hello gate is an application-level user-presence check, not provider-enforced fresh cross-process authorization on every TPM/KSP operation, so a malicious same-user process may still call the CNG key APIs directly; (2) if TPM is unavailable, key creation fails, or Windows Hello is unconfigured/cancelled, the app fails closed to recovery-key entry (software KSP is only used by the isolated `--self-test-cng` diagnostic constructor); if the account has no password or Hello cannot be configured, users may explicitly enable the default-off no-presence compatibility mode in Settings to bypass Hello prompts, which shows a persistent orange risk warning and removes application-level presence gating—malicious same-user processes, remote-control tools or unattended environments can then invoke the CNG key directly; OOBE never enables this compatibility mode automatically; (3) the CNG ciphertext and provider metadata are inline in the 268-byte CNG slot of the `.sntw` container header, with no external wrap file; however the TPM key is machine-bound, so copying the `.sntw` to another machine still requires the recovery key; a tampered slot or version/provider/token mismatch against the OAEP plaintext is rejected; slot writes are not a WAL transaction; (4) it has not undergone an independent security audit. The recovery key always remains the fallback.
- **Danger Mode**: desktop main/Base windows provide emergency-exit buttons that clear sessions and force process termination; deactivation revokes the auth cache. The optional "hold F8 while operating Base" sub-option requires continuously holding F8 in the Base window; releasing the key, losing window focus, or closing the Base window without an active hold triggers forced exit, while closing with F8 held performs normal cleanup. F8 is fixed (not configurable), and the guard relies on application keyboard/focus events, so malicious same-user input injection, event suppression or blocking process termination is not covered. There is still no screen-lock/suspend auto-exit or shake trigger, and Android-style shake/multi-touch hold-to-enable options are hidden on desktop. Forced exit does not guarantee physical erasure of OS/firmware caches.
- **Screenshot protection limits**: Windows capture exclusion is best-effort only; OS versions, capture drivers, remote desktop, VMs, external cameras and OS flaws may bypass it. Users can disable it in Settings after the randomized-position click challenge, during which app windows may be captured by screenshots/recording/recent-task thumbnails; Android uses `FLAG_SECURE` with the same Settings-only challenge flow and reapplies the preference on Activity/Dialog creation or resume. The randomized-position challenge and failure freezes (5 failures freeze for 10 seconds; once cumulative failures reach 100, every 5 failures freeze for 1 hour) raise the cost of fixed-coordinate blind-input/injection and repeated guessing, but do not stop privileged malware or accessibility abuse that can read or inject UI events; a same-user or privileged attacker who can modify/delete local app data or change the system clock can bypass the freeze.
- **Container date randomization limits**: the setting only best-effort changes container file timestamps; filesystem refusal of handle-based timestamp changes, filesystem logs (for example NTFS USN), volume shadow copies/snapshots, cloud-sync/version history, backup tools, antivirus/indexing services, directory timestamps and file size/block-level changes may still reveal real operation timing or activity patterns. Windows change time uses `SetFileInformationByHandle` and falls back to per-field .NET setters if it fails; creation, access and write times are independently randomized to different times 2–365 days in the past, which may produce unusual ordering. This is not forensic-grade timestamp hiding and does not change Android's manifest mtime behavior.
- **Android-only privacy options**: accessibility blocking, anti-tapjacking, screen-off cover traffic/mtime obfuscation and Android Keystore are hidden in desktop OOBE/Settings.
- **Data location**: preferences (including the PC container date randomization switch `pc_randomize_container_dates.txt`, screenshot-protection switch `screenshot_protection.txt`, screenshot-challenge failure count/freeze deadline `screenshot_challenge_failures.txt` / `screenshot_challenge_lockout_until.txt`, and CNG no-presence compatibility switch `cng_no_presence_compat.txt`) and the optional `auto_unlock.key` stay under `%LOCALAPPDATA%\ShotNoTrack\`; the vault also defaults there (`vault.sntw`) but users can choose any folder and file name from OOBE/the locked screen/Settings (custom extensions are allowed, with non-`.sntw` extensions not recommended). With CNG protection enabled, wrap data is inline in the container header's CNG slot and moves with the container; there is no separate `vault_header.cngwrap` file. Persistent mode stores the chosen full container path (including any custom file name) in `%LOCALAPPDATA%\ShotNoTrack\vault_location.txt` (the default path writes no override file); non-persistent mode deletes that path file, keeps only the boolean switch, and asks for a container location on every launch. Uninstalling the MSIX does not guarantee deleting `%LOCALAPPDATA%\ShotNoTrack\` or a custom-location container file; back up/clean it yourself and keep the recovery key offline.
- **MSIX is not a sandbox**: a `runFullTrust` desktop app runs with the current user's privileges; after XML allowlist validation, the absence of network capability declarations means the app does not use network features, not that the OS enforces a network firewall or AppContainer sandbox. The Windows MSIX currently has no SLSA Artifact Attestation; rely on SHA-256, signtool signature, and protected main/`release` environment records.
- **File metadata**: JPEGs are sanitized on import, and video frames are sanitized per frame before AVI insertion; other files are encrypted as-is and their embedded metadata is not guaranteed to be removed.

### Build and run locally

Requires the .NET 10 SDK (Windows x64); no Android workload is needed.

```powershell
dotnet test ShotNoTrack.Core.Tests/ShotNoTrack.Core.Tests.csproj -c Release
dotnet build ShotNoTrack.Desktop/ShotNoTrack.Desktop.csproj -c Debug
dotnet run --project ShotNoTrack.Desktop/ShotNoTrack.Desktop.csproj -c Debug

# Self-tests use the Release executable
dotnet build ShotNoTrack.Desktop/ShotNoTrack.Desktop.csproj -c Release

# CNG integration self-test (isolated test key/temp .sntw container; 0=passed, 2=no usable CNG KSP)
ShotNoTrack.Desktop\bin\Release\net10.0-windows10.0.19041.0\ShotNoTrack.Desktop.exe --self-test-cng

# Camera codec self-test (synthetic frame → SkiaSharp JPEG → JpegSanitizer → MJPEG AVI; no physical camera needed)
ShotNoTrack.Desktop\bin\Release\net10.0-windows10.0.19041.0\ShotNoTrack.Desktop.exe --self-test-camera
```

> The desktop project targets `net10.0-windows10.0.19041.0` to use WinRT `UserConsentVerifierInterop`; the actual output path includes `net10.0-windows10.0.19041.0`, so automation should locate `ShotNoTrack.Desktop.exe` recursively. If the current development/sandbox environment has no usable CNG key storage provider, production UI hides/disables desktop CNG settings and continues with the recovery key; `--self-test-cng` uses an isolated diagnostic constructor (`requireUserPresence:false, allowSoftwareFallback:true`) and a temporary `.sntw` container for CI to verify inline-slot CNG wrap/unwrap/metadata-tamper rejection/cleanup, while production remains TPM-only + Windows Hello. Hardware TPM/Windows Hello and physical camera capture still need manual verification on a Windows device; `--self-test-camera` validates per-frame sanitization and the AVI container.

### Build MSIX

Packaging script: `.github/scripts/build_windows_msix.ps1`; requires Windows SDK `makeappx.exe` (and `signtool.exe` for signing).

```powershell
# Unsigned MSIX (layout/manifest validation; cannot be installed as-is)
powershell -NoProfile -ExecutionPolicy Bypass -File .github\scripts\build_windows_msix.ps1 -Runtime win-x64

# Signed MSIX (recommended: certificate already imported in the current-user store; thumbprint signing avoids a command-line password)
powershell -NoProfile -ExecutionPolicy Bypass -File .github\scripts\build_windows_msix.ps1 `
  -Runtime win-x64 `
  -Publisher "CN=Your Publisher" `
  -CertificateThumbprint "0123456789ABCDEF0123456789ABCDEF01234567" `
  -VerifySignature

# Local compatibility mode (Publisher must exactly match the certificate Subject)
powershell -NoProfile -ExecutionPolicy Bypass -File .github\scripts\build_windows_msix.ps1 `
  -Runtime win-x64 `
  -Publisher "CN=Your Publisher" `
  -CertificatePath "C:\path\to\codesign.pfx" `
  -CertificatePassword "<password>" `
  -VerifySignature

# Sign an existing MSIX using a certificate-store thumbprint (used by the CI release job)
powershell -NoProfile -ExecutionPolicy Bypass -File .github\scripts\sign_windows_msix.ps1 `
  -PackagePath "artifacts\windows\packages\ShotNoTrack-0.1.0-win-x64.msix" `
  -CertificateThumbprint "0123456789ABCDEF0123456789ABCDEF01234567" `
  -VerifySignature
```

Options:

- `-Version 0.1.0`: overrides the version; MSIX pads it to four numeric parts (`0.1.0.0`);
- `-PackageName WinFunan.ShotNoTrack`: MSIX Identity Name (use the Partner Center-assigned Identity for Microsoft Store);
- `-PublisherDisplayName` / `-DisplayName` / `-ShortName` / `-Description`: display metadata;
- `-Runtime win-x64` or `win-arm64`: currently validated mainly for `win-x64`;
- `-OutputDirectory`: output directory (default `artifacts/windows`);
- `-SkipPublish`: reuse an existing publish layout and repack;
- `-CertificateThumbprint`: SHA-1 thumbprint of a certificate already in the current-user store (recommended; avoids passing a password on the command line); cannot be combined with `-CertificatePath`;
- `-TimestampUrl`: timestamp service; must be an HTTPS URL, default `https://timestamp.digicert.com`; any non-`https://` value is rejected.

The packaging script generates and validates `AppxManifest.xml` (XML allowlist permits only one `runFullTrust` capability) and includes license notices plus `licenses/SOURCE-OFFER.txt` (corresponding-source notice) in the MSIX.

Output: `artifacts/windows/packages/ShotNoTrack-<version>-<runtime>.msix`. The same directory also contains `SelfSignAndInstallMsix.bat`.

Use `Add-AppxPackage -Path .\artifacts\windows\packages\ShotNoTrack-0.1.0-win-x64.msix` only after the signing certificate is trusted. For Microsoft Store distribution, replace the Identity/Publisher placeholders with values assigned by Partner Center and follow its signing/submission flow.

#### Self-sign and install the unsigned CI artifact

The `ShotNoTrack-windows-msix-unsigned` CI artifact contains the `.msix` and `SelfSignAndInstallMsix.bat` in the same extracted folder. Double-click or run the `.bat` and allow the User Account Control prompt; the script will:

1. find the single `.msix` next to itself and read `Publisher` from its `AppxManifest.xml`;
2. create a temporary RSA-2048 code-signing certificate matching that publisher (for example `CN=WinFunan`) and add the public certificate to `Cert:\LocalMachine\Root`;
3. sign the MSIX in that folder with the local Windows SDK `signtool.exe` and verify the signature;
4. install it for the current user with `Add-AppxPackage`, then remove the temporary private-key certificate from `Cert:\CurrentUser\My` while keeping the public certificate in the trusted root.

Notes:

- Requires Windows 10 2004+ and `signtool.exe` from the Windows SDK (on `PATH` or under `Windows Kits\10\bin`); the script does not download or install the SDK;
- Exactly one `.msix` must be next to the script; no other files are modified;
- If the package already has a valid, trusted signature, the script verifies it and skips self-signing; an existing invalid/untrusted signature is rejected and you should download a fresh unsigned artifact;
- The self-signed certificate remains in `LocalMachine\Root`; the script prints its thumbprint. To remove the trust later, run as administrator:
  ```powershell
  Remove-Item -LiteralPath 'Cert:\LocalMachine\Root\<thumbprint>' -Force
  ```
- Self-signing is for local testing only and does not replace a trusted code-signing certificate for public distribution; do not distribute the self-signed package as a publicly trusted release.

### Build the InnoSetup installer

The InnoSetup installer packages the Win32 publish output of `ShotNoTrack.Desktop` directly, without MSIX manifest/package identity or an MSIX certificate. Script: `.github/scripts/build_windows_inno.ps1`; installer template: `ShotNoTrack.Desktop/Packaging/InnoSetup/ShotNoTrack.iss`. Locally you need the .NET 10 SDK and Inno Setup 6 (`ISCC.exe`, searched on PATH/Program Files by default or supplied via `-IsccPath`).

```powershell
# Unsigned InnoSetup installer (self-contained win-x64 publish + licenses/source notice)
powershell -NoProfile -ExecutionPolicy Bypass -File .github\scripts\build_windows_inno.ps1 `
  -Runtime win-x64

# Optional: sign the installer with a standard Authenticode code-signing certificate (not an MSIX certificate)
powershell -NoProfile -ExecutionPolicy Bypass -File .github\scripts\build_windows_inno.ps1 `
  -Runtime win-x64 `
  -CertificateThumbprint "0123456789ABCDEF0123456789ABCDEF01234567" `
  -VerifySignature
```

Behavior and differences from MSIX:

- Per-user installation to `%LOCALAPPDATA%\Programs\ShotNoTrack` with no administrator rights by default; creates a Start Menu shortcut and offers an optional desktop shortcut;
- The uninstaller removes only installed files and shortcuts; it **does not delete Vaults, preferences, `vault_location.txt` or `auto_unlock.key` under `%LOCALAPPDATA%\ShotNoTrack`**;
- The installer includes `licenses/` (full license texts, `SOURCE-OFFER.txt` and third-party notices) plus root `NOTICE`/`LICENSE`;
- The traditional Win32 installer does not provide an AppContainer sandbox; the app does not request or use network features and keeps the Windows Hello-gated TPM-only CNG production path;
- The default artifact is unsigned and Windows may show an unknown publisher or SmartScreen warning. Sign it with a trusted standard code-signing certificate before public distribution; this does not involve an MSIX certificate;
- Output: `artifacts/windows/packages/ShotNoTrack-<version>-<runtime>-setup.exe` and matching `.sha256`. Optional parameters: `-Version`, `-OutputDirectory`, `-SkipPublish`, `-IsccPath`, `-CertificatePath`/`-CertificatePassword`, `-CertificateThumbprint`, `-TimestampUrl` (HTTPS only) and `-VerifySignature`.

### GitHub Actions

`.github/workflows/windows.yml` runs Core tests, builds the desktop host, runs the isolated CNG diagnostic self-test (`--self-test-cng`) and camera codec/AVI self-test (`--self-test-camera`), creates an **unsigned** MSIX for regular pushes/PRs, and validates the manifest via XML parse/allowlist (only `runFullTrust`), payload/assets/license/`SOURCE-OFFER.txt` content. The unsigned MSIX artifact includes the `.msix` and the companion `SelfSignAndInstallMsix.bat` in the same folder for local self-signing, trusted-root import and per-user installation. The same build also produces and smoke-validates an **unsigned InnoSetup installer** (silent install, required payload/license files, uninstaller, and `--self-test-camera` from the installed directory) and uploads `ShotNoTrack-windows-inno-unsigned` with the `.exe` and `.sha256`. Signed MSIX release dispatch is accepted only from `refs/heads/main` and requires approval through a protected GitHub Environment named `release`; configure required reviewers and restrict deployment branches to `main` in repository settings, and preferably store `WINDOWS_MSIX_*` secrets in that environment. After approval, the signed release job reads the secrets, imports the PFX into a temporary current-user certificate store using SecureString, deletes the PFX immediately, signs with the certificate thumbprint (no password on the command line), verifies with `signtool verify /pa /v`, removes the certificate and leftover PFX in `always()` cleanup, and creates a **GitHub Draft Release** directly without uploading a signed artifact. Normal builds never read signing secrets; timestamp URLs must be HTTPS; the Windows MSIX has no SLSA Artifact Attestation. Manual dispatch with `inno_release` enabled (main only, protected `release` environment approval) runs the separate `inno_release` job, which downloads the already built and validated unsigned InnoSetup installer plus `.sha256` and creates a **GitHub Draft Release** with SHA-256, unsigned warning, install/uninstall behavior, capability notes and dual-platform screenshots. The current InnoSetup path does not automatically Authenticode-sign the installer; signing requires a standard code-signing certificate and corresponding secrets/steps, and neither Windows MSIX nor the current InnoSetup workflow produces SLSA Artifact Attestation.

### Desktop roadmap

1. **CNG/Windows Hello hardening**: the application-level Windows Hello gate and TPM-only fail-closed behavior are implemented, and CNG wrap data is now inline in the `.sntw` container header (no `vault_header.cngwrap` sidecar); evaluate provider-enforced fresh cross-process authorization (for example Windows Hello-bound keys/credentials), further improve the `.sntex` import/export UI (see [SNTEX.md](SNTEX.md)), improve TPM-reset/invalidated-key recovery prompts, and make CNG slot writes transactional.
2. **Camera/media roadmap**: optionally add Media Foundation capture for cameras not exposed via DirectShow, H.264/MP4 recording, hardware-camera regression tests and ARM64 capture validation; keep the current MIT UsbCamera/MJPEG AVI path as the low-dependency baseline.
3. **Desktop Danger Mode**: the fixed hold-F8 Base dead-man's switch sub-option is implemented; evaluate Windows session-lock/suspend/lock-screen events and finer/configurable emergency gestures.
4. **MSIX multi-architecture/store**: `win-arm64` bundling, Microsoft Store packaging, trusted code signing and update policy; evaluate protected build provenance for Windows MSIX.
