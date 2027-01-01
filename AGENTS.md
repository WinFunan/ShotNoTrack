# AGENTS.md — Shot No Track 开发指引

本文件供 AI 编码代理和自动化工具快速理解仓库。开始修改前请先阅读本文件，再按任务查阅
`README.md`、`WINDOWS.md`、`THREAT_MODEL.md` / `THREAT_MODEL.en.md`、`SNTEX.md`、
`SECURITY.md`、`PRIVACY.md` / `PRIVACY.en.md` 与 `LICENSING.md`。

本文件位于 `main` 分支根目录。架构、命令、安全边界、平台约定或发布流程变化时，请同步更新本文件；
保持内容简洁、可执行，不要复制大段代码或完整文档。

## 本地环境备忘（`agents.local.md`）

- 根目录的 `agents.local.md` 是仅供当前本机开发环境/沙箱使用的本地备忘，已加入 `.gitignore`，
  **不要提交或推送**。开始任务时若该文件存在，先阅读它并确认本机缺失的 workload/SDK/签名工具、
  不可用的硬件、路径或编码限制。
- 发现只适用于当前个人开发机、沙箱或本次会话的限制、路径、工具缺失或验证状态时，写入
  `agents.local.md`，不要写入主 `AGENTS.md`，避免污染跨环境的通用指引。
- `agents.local.md` 只补充本机差异，不覆盖本文件的安全、许可、隐私和仓库约定；如果某条限制其实
  是跨环境通用的长期事实，应同步到主 `AGENTS.md` 或对应文档。
- 当前机器没有该文件时可按需创建；不要把密钥、令牌、密码、个人隐私或未脱敏日志写入其中——
  即使被 Git 忽略，它仍保存在本地磁盘上。

## 项目概览

- **产品名**：Shot No Track（保留空格与大小写）。WinFunan 拥有名称、图标与商标权。
- **定位**：本地优先、可否认存储（plausible deniability）的隐私相机与单文件加密容器。
  照片/视频与任意文件直接加密进入单文件 Vault，支持多个独立密码的 Base 与 Slot。
- **技术栈**：.NET 10（`global.json` 要求 SDK `10.0.100`，`rollForward: latestFeature`）
  + Avalonia `12.2.2` + CommunityToolkit.Mvvm，依赖版本集中管理在 `Directory.Packages.props`。
- **平台**：Android 与 Windows 桌面端共享 `ShotNoTrack.Core` 与 Avalonia UI。
  文档中应自然地把二者表述为同一产品的不同平台，避免“Android 原型 vs Windows 桌面预览/MVP”
  式割裂说法，也不要用“单一产品、共享核心”这类刻意表述。
- **状态**：早期原型。已进行多轮代码自我审查与模糊测试，但尚未经过独立安全审计；
  不要在文档或提交信息中暗示已完成独立审计或达到取证级安全。

## 仓库结构

| 路径 | 作用 | 许可 |
|---|---|---|
| `ShotNoTrack.Core/` | 纯 .NET 10 核心库：Vault/密码学/布局/WAL/分片/JPEG 清洗/`.sntex` 交换格式 | `LGPL-3.0-or-later` |
| `ShotNoTrack.Core.Tests/` | xUnit 集成、故障注入、确定性模糊测试 | `LGPL-3.0-or-later` |
| `docs/` | GitHub Pages 产品网站：产品首页 `index.html`、隐私政策 `privacy.html`/`privacy.en.html`、Core API 文档 `core-api/`、截图与样式 `assets/`、`.nojekyll` | WFPL，除非另有说明 |
| `ShotNoTrack/` | 共享 Avalonia UI：`Views/`、`ViewModels/`、`Services/`、本地化与偏好 | `LicenseRef-WinFunan-Partial-1.1` |
| `ShotNoTrack.Android/` | Android 宿主：CameraX、纯录音（MediaRecorder）、Keystore/BiometricPrompt、`FLAG_SECURE`、Danger Mode | WFPL |
| `ShotNoTrack.Desktop/` | Windows 宿主：CNG/TPM + Windows Hello、DirectShow 相机、窗口捕获排除、危险模式、MSIX 资源 | WFPL |
| `ShotNoTrack.Desktop/Packaging/` | MSIX/InnoSetup 打包资源与 `SelfSignAndInstallMsix.bat` | WFPL，第三方除外 |
| `ShotNoTrack.Desktop/ThirdParty/secile/` | vendored MIT `UsbCamera` / `MotionJPEGWriter`；保留上游许可与本地补丁说明 | MIT |
| `.github/workflows/` | Android、Windows、模拟器冒烟、CodeQL、NuGet、Pages CI | 项目配置许可 |
| `.github/scripts/CoreApiDocs/` | 从 Core 程序集与 XML 注释生成 `docs/core-api/`，并从 `PRIVACY*.md` 生成 GitHub Pages 隐私政策页的小工具 | WFPL |
| 根目录文档与 `LICENSING.md` | 产品、安全、威胁模型、交换格式、许可与政策 | WFPL，除非另有说明 |

关键 Core 文件：

- `Vault.cs`：Vault 创建/打开/解锁/关闭、Base 生命周期、Slot 读写与 WAL 恢复。
- `VaultLayout.cs`：`VaultEnvelopeProfile`（Standard/Windows）、512 字节头封装布局、CNG 槽常量、
  `VaultFileTimestampObfuscation`。
- `VaultCrypto.cs` / `MlKem.cs` / `Argon2Parameters.cs` / `SecureMemory.cs`：HKDF、Argon2id 参数配置、ML-KEM-768（默认）/ ML-KEM-1024（仅创建时全局可选）、AES-256-GCM、
  固定缓冲与清零。
- `VaultHeaderSession.cs`：头密钥 HK 的驻留、认证缓存与平台密钥保护协作。
- `JpegSanitizer.cs` / `ShardedMediaFormat.cs` / `MediaSlotSizing.cs`：JPEG 元数据清洗与大媒体分片。
- `SntexFormat.cs` / `SntexExchange.cs` / `SntexKey.cs` / `Vault.Sntex.cs`：`.sntex` 整 Vault 交换格式。
- `VaultTransfer.cs`：角色无关的跨 Base Slot 复制/移动（含分片媒体先写目标校验再清源）。
- `VaultFileTimestampObfuscator.cs`：Windows 容器时间戳随机化与回退逻辑。

共享 UI 注意：

- `PlatformServices` / `VaultHeaderServices.cs` / `CameraServices.cs` / `AudioCaptureServices.cs` /
  `FileImportServices.cs` / `SlotExportServices.cs` 等定义平台能力边界。Android/Windows 专属实现应留在对应宿主工程；
  共享 UI 通过能力接口与标记适配，不要直接引用平台专用 API。
- `MainViewModel.cs` 集中管理 OOBE、Vault、锁定、设置、CNG/Keystore、防截图挑战、偏好同步等状态。
- 偏好与设置大多由 `AppPreferences.cs` 读写；敏感操作前需要确认的流程参考现有模态/挑战控件。
- 本地化在 `Localization.cs`：新增或修改用户可见文案时，必须同时更新中文与英文字符串。
- 视觉规范集中在 `App.axaml` 的颜色/图标资源与控件样式类（`.card`、`.card-compact`、`.dialog`、
  `.primary`、`.nav-item` 等），代码构建的桌面界面使用 `Services/UiTheme.cs` 中的同一组 token。
  新页面保持中性深色底、8px 间距节奏、克制圆角、单一品牌蓝强调色，不要堆叠高饱和描边/渐变/Emoji；
  可复用的空状态、卡片、设置分组和模态框优先复用这些样式与 `UiTheme`。
- 首次启动 OOBE 分为四页：隐私与使用条款（隐私同意门禁）→ 选择 Vault 参数 → 初始化 Base 00 →
  附加选项；最终页调用 `CreateVaultCommand` 并保留创建确认与恢复密钥确认。`OobeContinueCommand`/
  `OobeBackCommand` 管理页间切换；Android 模拟器冒烟脚本按此流程验证。法律警告、隐私同意与
  恢复密钥确认不得跳过或弱化。
- 主导航把 Vault 与主相机作为同级入口：Windows `MainWindow` 为横向布局，左侧是默认折叠的常驻
  图标栏（`NavigationRailWidth`/`IsNavigationRailExpanded`，点击控件展开）；Android 在
  `MainView.axaml.cs` 中实现默认隐藏的左侧半屏滑动抽屉（右侧半透明遮罩，非交互区域右滑唤出），
  Android 相机页在 `CameraActivity.cs` 中使用同样左半屏抽屉与遮罩。新增顶层页面/入口时同步两侧
  导航与无障碍标签。
- 照片手动模糊：`Views/ManualBlurEditorControl.cs` + `Services/ImageBlurServices.cs`（共享 UI 使用 SkiaSharp）
  提供照片解密后的框选模糊，支持导出模糊照片或另存模糊加密副本；原 Slot 保持不变，模糊 JPEG 重新经过
  `JpegSanitizer`。预览与模糊都先用 `ManualImageBlur.DecodeUpright` 按 EXIF Orientation 把像素旋正，避免
  横竖颠倒并使归一化框选坐标一致。模糊区域为归一化矩形，必须限制在内存中处理并清零中间缓冲；不要把人工
  框选宣传为自动人脸检测或绝对匿名。
- 相机控件：共享 `Views/ShutterButton.cs` 与 Android `CameraCaptureButtonView` 绘制“外圈 + 内圆”
  快门（照片白色、视频红色，按下变暗并回弹）；Windows/Android 相机界面使用现代圆形对焦按钮与
  圆角选择器，不再使用默认裸 Spinner/方框按钮。Android CameraActivity 的 Base/Slot 选择器、
  抽屉与模式切换必须保持可点击、禁用和录制状态同步。Android 预览支持双指缩放，通过
  `CameraControl.SetLinearZoom` 同步作用于预览、拍照和录像，并在照片/视频模式重新绑定后保留缩放；
  单指轻点才触发对焦，双指手势不得误触发对焦或抽屉。
- 简易模式首版由共享 UI 上层封装（`Services/SimpleModeServices.cs` + `MainViewModel`）：仅 OOBE
  可选；固定 4 个等容量 Base、3 个总空间预设；角色随机分配，角色元数据用缓冲密码派生的
  HKDF/AES-GCM 加密保存，不写入 Vault 容器；拍摄缓冲密码使用独立 `PlatformServices.SimpleModeKeyProtector`
  （Android 独立 Keystore 别名 / Windows 独立 TPM-only CNG 密钥名）包装，息屏维护/退出/切换相册/Danger
  Mode 释放已解锁会话。主相机在简易模式下强制写入缓冲并隐藏 Base/Slot 选择器；跨 Base 转存使用
  Core `VaultTransfer`；附加相册仅输入密码后才能探测识别，使用统一失败提示。角色元数据只保存随机角色映射
  与路径哈希（当前 schema v3），不得记录附加相册的启用/占用状态；读取旧 v1/v2 元数据时忽略旧占用字节，
  并在简易模式可用前强制迁移重写并校验为 v3；迁移或校验失败必须 fail-closed、不进入简易模式且允许重试。
  不得提供“按密码查找空闲位置后新建”或任何依赖占用状态增删选项、显示状态、分支行为或
  成功/失败提示的流程，否则会泄露附加相册存在性。简易模式主页的“重置或设置相册密码”弹窗始终固定列出主相册、
  附加相册 1、附加相册 2，绝不按元数据增删选项或显示启用状态；必须显式选择目标、两次输入新密码并确认
  原有内容会被清空，且新密码不得解锁其他相册；对所选目标只调用 `ActivateBase`，无论该位置此前是否启用都走
  相同流程（未启用则创建，已启用则旧内容永久不可读），不读取/保存占用标记，原内容不可恢复，拍摄缓冲和其他相册
  不受影响。简易模式 Vault 仍禁止通过高级模式激活额外 Base，避免绕过上层流程。移动端简易模式与标准页头部提供菜单和设置入口；左缘及按钮/列表等非文字控件上的右滑均可唤出侧边抽屉，
  但模态对话框、安全键盘或设置打开时必须禁用抽屉手势。相关限制与剩余验证项见 `THREAT_MODEL.md` 简易模式章节；
  不要把角色或缓冲密码写入 Vault 容器或明文偏好。

## 构建、运行与测试

所有命令在仓库根目录执行。

```powershell
# Core 测试（当前基线 92 项；修改 Core 时必须通过）
dotnet test ShotNoTrack.Core.Tests/ShotNoTrack.Core.Tests.csproj -c Release

# 确定性模糊测试压力运行（倍率 1–100；CI 默认 1）
$env:SHOTNOTRACK_FUZZ_SCALE = '20'
dotnet test ShotNoTrack.Core.Tests/ShotNoTrack.Core.Tests.csproj -c Release --filter "FullyQualifiedName~Fuzz"
```

Windows 桌面端（需要 Windows x64 与 .NET 10 SDK；不需要 Android workload）：

```powershell
dotnet build ShotNoTrack.Desktop/ShotNoTrack.Desktop.csproj -c Debug
dotnet run --project ShotNoTrack.Desktop/ShotNoTrack.Desktop.csproj -c Debug

# 自检需 Release 可执行文件；输出 TFM 为 net10.0-windows10.0.19041.0
dotnet build ShotNoTrack.Desktop/ShotNoTrack.Desktop.csproj -c Release
ShotNoTrack.Desktop\bin\Release\net10.0-windows10.0.19041.0\ShotNoTrack.Desktop.exe --self-test-cng
ShotNoTrack.Desktop\bin\Release\net10.0-windows10.0.19041.0\ShotNoTrack.Desktop.exe --self-test-camera
```

- `--self-test-cng` 在无可用 CNG KSP 的机器上返回 `2`（跳过），不代表生产路径使用软件 KSP；
  软件 provider 只存在于这个隔离自检构造中。
- `--self-test-camera` 验证合成帧 → SkiaSharp JPEG → `JpegSanitizer` → MJPEG AVI，不需要真实摄像头。
- 真实 TPM/Windows Hello、物理 DirectShow 摄像头、截图捕获排除与已签名 MSIX 仍依赖真实 Windows
  硬件/签名环境验证；不要在没有验证的情况下声称它们已通过真机测试。
- MSIX 打包脚本：`.github/scripts/build_windows_msix.ps1`。本地需要 Windows SDK 的
  `makeappx.exe` / `signtool.exe`；具体签名与自签名安装流程见 `WINDOWS.md`。不要把私钥、PFX、
  密码或签名证书提交到仓库。
- InnoSetup 安装包脚本：`.github/scripts/build_windows_inno.ps1`，模板在
  `ShotNoTrack.Desktop/Packaging/InnoSetup/ShotNoTrack.iss`；本地需要 Inno Setup 6（`ISCC.exe`）
  与 .NET 10 SDK。它直接打包桌面 Win32 自包含发布输出，不依赖 MSIX 证书；默认每用户安装到
  `%LOCALAPPDATA%\Programs\ShotNoTrack`，打包 `licenses/`/`SOURCE-OFFER.txt`，卸载不删除
  `%LOCALAPPDATA%\ShotNoTrack` 中的用户 Vault/偏好；可选普通 Authenticode 证书签名：
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File .github\scripts\build_windows_inno.ps1 -Runtime win-x64
  ```
  产物在 `artifacts/windows/packages/ShotNoTrack-<version>-<runtime>-setup.exe` 及 `.sha256`。
  具体参数、与 MSIX 差异和未签名提示见 `WINDOWS.md`；不要把它描述为带 AppContainer 沙箱。

Android（需要 Android workload 与 Android SDK；本地环境可能未安装，可用 CI 验证编译）：

```powershell
dotnet workload install android
dotnet build ShotNoTrack.Android/ShotNoTrack.Android.csproj -c Debug -f net10.0-android -p:EmbedAssembliesIntoApk=true
```

- 目标框架 `net10.0-android`，最低 API 24，`ApplicationId` 为 `com.shotnotrack.app`。
- 不要侧载 Fast Deployment 构建；CI/手工安装使用 `EmbedAssembliesIntoApk=true` 的 APK。
- Android 完整构建在 Linux CI 上执行；本仓库当前没有 Android instrumentation tests，平台胶水依赖
  编译检查、模拟器冒烟与人工验证。

GitHub Pages 站点（输出/托管目录 `docs/`）：

```powershell
# 重新生成 Core API、隐私政策与威胁模型页面；不会覆盖产品首页 docs/index.html
dotnet run --project .github/scripts/CoreApiDocs/CoreApiDocs.csproj -- docs
```

- 生成器通过反射读取 `ShotNoTrack.Core` 的公开类型/成员，并合并 XML 文档注释，输出
  `docs/core-api/*.html`、更新 `docs/assets/site.css` / `docs/assets/icon.png` 与 `docs/.nojekyll`
  （清理旧的 `docs/core-api/`）；同时从 `PRIVACY.md`、`PRIVACY.en.md` 生成 `docs/privacy.html` 与
  `docs/privacy.en.html`，从 `THREAT_MODEL.md`、`THREAT_MODEL.en.md` 生成 `docs/threat-model.html` 与
  `docs/threat-model.en.html`，不写入 `docs/index.html`。
- `docs/index.html` 是静态产品首页，`docs/assets/product.css` 与 `docs/assets/screenshots/` 是产品
  页面资产，按需手工维护；`docs/core-api/*.html`、`docs/privacy*.html`、`docs/threat-model*.html`、
  `docs/assets/site.css`、`docs/assets/icon.png` 与 `.nojekyll` 是生成物，不要手工编辑。改 Core 公开
  API/XML 注释、PRIVACY 或 THREAT_MODEL 文档后重新运行生成器并提交。
- 页面结构必须保持：根 `/` 为 Shot No Track 产品首页，`/privacy.html` / `/privacy.en.html` 为双语
  隐私政策，`/threat-model.html` / `/threat-model.en.html` 为双语威胁模型，`/core-api/` 为 Core API；
  `docs/assets/screenshots/` 与根 `assets/screenshots/` 由 README 和产品页分别引用。自定义域名固定在
  `docs/CNAME`（当前 `shotnotrack.yeyixiao.com`），Pages workflow 通过 artifact 上传 `docs/` 时会一并
  发布；不要删除或让生成器覆盖。应用内隐私政策按钮（`AppInfo.PrivacyPolicyUrlZh/En`）指向 GitHub
  Pages 的 `privacy.html` / `privacy.en.html`，不要改回 GitHub blob 链接。
- Pages workflow（`.github/workflows/PagesUpload.yml`）在 `docs/**`、`PRIVACY*.md`、`THREAT_MODEL*.md`、
  `ShotNoTrack.Core/**`、CoreApiDocs 生成器或 workflow 变更时自动运行生成器并上传 `docs/`，也支持手动
  `workflow_dispatch`；Action 固定到完整 commit SHA。修改文档结构调整生成器、产品页资产和 workflow 的路径配置。

NuGet 只发布 `ShotNoTrack.Core`：

```powershell
dotnet pack ShotNoTrack.Core/ShotNoTrack.Core.csproj -c Release
```

- 版本在 `ShotNoTrack.Core/ShotNoTrack.Core.csproj`（当前 `0.2.0`）；
  发布 tag 必须是 `core-v<package-version>`，例如 `core-v0.2.0`。
- NuGet 包只包含 `ShotNoTrack.Core/` 及 `licenses/` 下的许可/声明与 icon/README，
  不要把 UI/Android/Desktop 代码或 WFPL 资源打入包中。
- `nuget` 环境审批后的发布 job 同时推送：nuget.org 为主仓库（`.nupkg` + `.snupkg`，
  OIDC Trusted Publishing），GitHub Packages 为次级镜像（仅 `.nupkg`，使用带
  `packages: write` 的 `GITHUB_TOKEN`）。GitHub Packages 即使公开包也需要 GitHub 认证
  （classic PAT 的 `read:packages` 或 Actions 中 `GITHUB_TOKEN`）才能还原；不要把它写成匿名源。

## 安全与密码学不变量（修改前必读）

这些是项目安全边界，除非有完整设计评审与测试，否则不要放宽：

1. **合规许可**：Core 与 Core.Tests 必须保持 `LGPL-3.0-or-later`；UI/Android/Desktop/文档保持
   WFPL 或各自第三方许可。保留源文件 SPDX 头；不要移动代码跨越许可边界而不更新 `LICENSING.md`。
2. **认证加密与失败关闭**：Vault 结构、密钥派生、WAL、Slot 映射和 `.sntex` 不得引入未认证的
   明文/密文修改路径；平台密钥保护失败、取消、不可用或数据不匹配时必须失败关闭并回退恢复密钥，
   不得静默降级到软件 KSP 或跳过认证。
3. **平台密钥保护基线**：
   - Android 使用 Android Keystore 中不可导出的 AES-GCM 密钥与 BiometricPrompt；严格绑定
     按次/时间认证，支持旧密钥升级；删除/重建时要清理对应 Keystore 条目。Vault 头密钥固定使用
     `shotnotrack_vault_header_v4`，简易模式拍摄缓冲密码使用独立别名
     `shotnotrack_simple_buffer_v1`，两者不得合并或互相替代。
   - Windows CNG 生产路径只允许 `Microsoft Platform Crypto Provider`（TPM）；Vault 头密钥固定
     使用 `ShotNoTrack_VaultHeader_v4`，简易模式拍摄缓冲密码固定使用独立密钥名
     `ShotNoTrack_SimpleBuffer_v1`，均为不可导出 RSA-2048 + RSA-OAEP-SHA256；默认每次 wrap/unwrap
     需要 Windows Hello，且简易模式缓冲密钥始终保留 TPM-only + Windows Hello（不跟随无在场兼容开关）。
     仅设置页可显式开启默认关闭的无用户在场兼容模式（`cng_no_presence_compat.txt`，持续橙色风险提示），
     该模式仍只允许 TPM；OOBE 不得自动开启。
   - 加密槽写入不是 WAL 事务；不要把它描述为原子事务，除非真正实现并测试。
4. **可否认性与元数据最小化**：
   - 不向 Vault 增加明文 magic/版本/偏移/布局、稳定 Vault ID、时间戳、来源平台标识等元数据。
   - 不为方便而固定写入位置、跳过随机预填充或缩短随机布局；未使用 Slot 必须保持随机字节。
   - `.sntex` 只能使用一次性交换密钥、整 Vault 交换与单次流式 AES-256-GCM；共享 UI 已在
     设置页和锁定页提供导入/导出入口，但仍不要擅自增加可复用密钥、口令模式或部分导出，
     除非任务明确要求并经过设计讨论。导出的一次性密钥只显示一次并要求确认已保存，导入前必须
     确认目标位置的覆盖风险。Inner v1（32 字节头）固定 ML-KEM-768 + 标准 Argon2id；Inner v2
     （`SNTEXPV2`，48 字节头）携带全局 KEM 模式与 Vault 级 Argon2id 参数，导入时必须恢复
     `VaultFlags.MlKem1024` / `VaultFlags.Argon2Custom` 与对应配置；导出标准 768+标准 Argon 继续写
     v1，1024 或非标准 Argon 必须写 v2。
   - ML-KEM 模式是 Vault 全局、仅创建时可选项：默认 `ML-KEM-768`，新建时可通过
     `VaultFlags.MlKem1024` 选择 `ML-KEM-1024`；清单 flags 位于加密 manifest 中，创建后不得在
     设置/高级模式/WAL `ManifestFlags` 中切换（仅 `AutoMtimeObfuscation` 可变）。Slot 几何必须
     通过 `VaultConfig` 的 KEM 相关属性计算：768 的 SlotHeader 为 1280 字节，1024 为 1760 字节；
     BaseHeader 固定大小已能容纳两者。
   - Argon2id 参数同样是 Vault 全局、仅创建时可配置：默认 `Argon2Parameters.Standard`（32 MiB、
     3 次、4 路）兼容旧 Vault；非默认参数必须设置 `VaultFlags.Argon2Custom` 并写入加密 manifest
     偏移 28–39（`VaultConfig.Argon2` 属性，非位置构造参数以保持二进制兼容）。每个 BaseHeader
     继续保存自己的实际 Argon2id 参数；WAL `ManifestFlags` 恢复与 `FlipMtimeObfuscationFlag`
     不得改变创建时 flag/参数。OOBE 选择 `ML-KEM-1024` 或 Argon2id 增强预设时都必须立即显示明确
     性能警告，创建确认框再次提示；创建后不得在设置中切换。
   - `ShotNoTrack.Core` NuGet 包必须保持向后兼容：不要删除/重命名既有公开类型、方法、构造函数、
     属性或改变既有 `VaultLayout` 常量数值；旧版 768 Vault（无新 flag，Argon2 默认参数）、旧
     `.snt`/`.sntw` 文件与 v1 `.sntex` 必须继续可读/可导入；新能力只通过新增成员与可选 flag 扩展，
     标准 768+标准 Argon 导出继续写 v1，其他新配置才写 v2。
   - 导出的 JPEG 在入库前与导出前都要经过 `JpegSanitizer`；大媒体分片和清零逻辑不能绕过。
5. **`sntex` 与容器格式**：
   - Android 使用标准 `.snt` v4；Windows 使用 `.sntw`，保持 512 字节随机外观头与相同文件几何，
     内部布局为 recovery 76 + manifest 92 + auto-unlock 76 + inline CNG slot 268。
   - Core 在 manifest 认证后自动识别封装 profile；新增/修改 envelope profile 时同步更新
     `VaultLayout.cs`、profile 相关 API、测试与文档。旧桌面 `vault.snt` 不自动迁移。
   - `.sntex` 外层 64 字节头 magic `SNTEX001`，HKDF info 为 `ShotNoTrack/sntex/key/v1`，
     64 KiB 长度分桶填充；导入在 staging 中完成完整 tag 校验后再原子替换目标 Vault。
6. **运行时隐私**：
   - 应用不请求网络权限/不联网/不收集遥测；Android 合并后的 manifest 中不得出现网络权限，
     Windows MSIX 清单不得声明网络 capability。
   - 恢复密钥只显示一次，不写剪贴板、不写明文文件；日志与错误 UI 不泄露原始异常路径、密钥、密码、
     明文媒体或 Vault 内容。Release 构建只输出通用错误信息。
   - 明文临时文件最小化：桌面相机视频在内存中组装 MJPEG AVI（64 MiB 上限）；Android 视频临时
     MP4 与纯录音临时 `.m4a` 文件用后覆写/删除并启动时清扫（`AndroidVideoTempCleanup`）；新增流程
     必须说明并清理临时数据。Android 纯录音仅申请 `RECORD_AUDIO`，离开/暂停录音页会取消并清理，
     录音无应用内播放且 M4A 元数据尚未清洗；Windows 桌面版暂未提供录音。
   - 防截图保护默认开启，只能在设置页通过随机位置点击挑战修改，OOBE 不提供开关；
     Windows `SetWindowDisplayAffinity` 为 best-effort，Android 使用 `FLAG_SECURE`。
     挑战每累计失败 5 次冻结 10 秒；累计失败达到 100 次后，此后每满 5 次失败冻结 1 小时；
     冻结期间忽略点击并显示剩余时间，重新打开挑战保留剩余冻结时间；失败计数与冻结截止时间
     持久化，仅在挑战成功后清零。
   - Windows Danger Mode 按住 F8 子选项默认关闭（`danger_pc_hold_key.txt`），松开/失焦/未按住关闭
     会触发强制退出；不要把它描述为物理按键证明。
   - Windows PC 容器日期随机化默认启用（`pc_randomize_container_dates.txt`），只承诺修改容器文件
     时间戳，不承诺清除 NTFS 日志、快照、云同步或目录时间。
7. **OOBE 与法律文案**：保留 AS IS 免责声明、合法使用警告、隐私政策阅读门禁、自我审查/模糊测试与
   独立审计尚未完成的表述，以及实验性存储警告。不要删除或弱化这些文案来“精简”UI 或 README。

## UI 文案原则（面向终端用户）

界面文字写给最终用户，不是写给开发者、验收者或审计员。修改 `Localization.cs`、XAML 或其他用户可见
文案时遵守以下原则：

1. **不要向用户汇报开发过程**：不写“已修复……”“实现了……”“当前版本暂不支持……”“原型说明……”、
   走过什么弯路或验收状态；用户从未见过的问题不要在界面解释，版本变更只放更新日志。
2. **不要堆技术实现细节**：不把算法、密钥派生、存储结构、内部字段、字节布局、provider/KSP、WAL、
   文件格式、攻击模型或异常处理细节写进 UI。用普通用户能理解的简短结果说明；用户不需要为了看懂
   提示而先成为开发者。例如危险模式说明只写“启用后，程序会清理界面上密码等信息，并尽量减少密钥
   暴露”，而不是罗列清理字段、缓存周期和应急流程实现。
3. **用户不是审计员**：只展示与用户当前任务直接相关的信息；算法原理、威胁模型、README 指引、
   内部限制或“为什么这么设计”留在源码注释、`docs/`、`THREAT_MODEL*.md` 等文档中。
4. **不要提前描述 fallback**：正常状态下不写“如果失败，软件会回退到……”这类预先诅咒式说明；
   只在故障真正发生时提示。唯一例外是用户不知情会导致不可逆灾难的后果（例如丢失恢复密钥或
   Vault），此时用简短结果说明必要性，而不是展开内部回退流程。
5. **不要写显而易见的话**：按钮旁不再解释“会弹出窗口选择目标位置”“不会覆盖原文件”等用户点下
   按钮自然会知道的流程；保留必要的破坏性操作确认即可。
6. **不要制造损失恐惧**：除非用户不知情会遭受严重损失，否则不要强调取舍或“另一个选择更好”；
   必须提示的安全取舍要简短、陈述事实和结果，不要恐吓、说教或重复强调“自担风险/后果自负”。
   需要用户明确接受的取舍（如便捷自动解锁、CNG 无验证兼容模式）保留清晰的风险确认，但只写
   关键后果与行动选项。
7. **例外与同步**：AS IS 免责声明、合法使用警告、隐私政策门禁、实验性/未独立审计提示等法律或
   合规必需文案必须保留，但同样尽量用用户语言；更详细的技术说明放在文档中。中英文文案必须同步
   更新，平台差异仅在必要处简短区分；不要在用户文案中出现 OOBE、TPM、Keystore、CNG、KSP、WAL、
   mtime 等内部术语，必要时改用“首次启动”“系统验证”“本机安全硬件”等用户能理解的说法。

## 平台偏好与数据位置

- Android：Vault 默认 `vault.snt`，位于应用私有存储；偏好、Keystore 绑定与恢复密钥保护均在应用内。
- Windows：默认容器 `%LOCALAPPDATA%\ShotNoTrack\vault.sntw`，可在 OOBE、锁定页或设置中选择
  任意文件夹和文件名（默认 `vault.sntw`，可包含自定义扩展名，非 `.sntw` 扩展名会提示不推荐）；
  偏好文件与可选 `auto_unlock.key` 固定在 `%LOCALAPPDATA%\ShotNoTrack\`。
  - `vault_location.txt`：持久化完整容器路径（含自定义文件名）；不持久化模式
    `vault_location_ephemeral.txt` 只保留布尔开关并删除路径文件，每次启动手动选择。
  - `auto_unlock.key`：可选便捷自动解锁（本地密钥，明确风险，与 CNG 互斥）。
  - `screenshot_protection.txt`：防截图偏好。
  - `screenshot_challenge_failures.txt` / `screenshot_challenge_lockout_until.txt`：防截图挑战失败计数与冻结截止时间（成功后清零）。
  - `cng_no_presence_compat.txt`：CNG 无用户在场兼容选项（默认关闭）。
  - `pc_randomize_container_dates.txt`：容器时间戳随机化（默认开启）。
  - `danger_pc_hold_key.txt`：Danger Mode 按住 F8 子选项（默认关闭）。
  - `simple_mode_meta.bin`：简易模式角色元数据（缓冲密码派生密钥的 AES-GCM 密文，不含明文角色）。
  - `simple_buffer_wrap.bin`：平台密钥包装后的简易模式拍摄缓冲密码（Android Keystore /
    Windows CNG `ShotNoTrack_SimpleBuffer_v1`）。
  - `simple_mode_path.bin`：当前简易模式元数据对应的 Vault 路径哈希标记。
- 这些文件是运行时用户数据，不是仓库资产；测试时不要提交任何生成的偏好、密钥、Vault 或临时 harness。

## 代码与文档约定

- 先搜索再修改，保持周围代码风格：文件级 SPDX 头、`Nullable`、`ImplicitUsings`、最新 C#
  语法、现有注释语言与命名。不要无理由大改格式化或重排无关代码。
- 共享 UI 的改动要同时考虑 Android 与 Windows：新平台分支通过 `PlatformServices` 能力暴露，
  不要在一个全局文件中混入另一个平台的 P/Invoke 或 manifest 逻辑。
- 修改 Core 的密码学/存储/格式逻辑时，在 `ShotNoTrack.Core.Tests` 增加或更新测试，覆盖正常路径
  以及错误密钥、篡改、截断、失败不留输出、跨 profile/跨平台往返等边界；保留并更新既有 fuzz 测试。
- 修改用户可见界面或本地化时遵循上方“UI 文案原则”，同时更新 `Localization.cs` 中英文；
  修改英文/中文文档时保持两种语言内容同步（`README.md` 内含中英双语，`README.en.md` 是独立
  英文版；`WINDOWS.md`、`THREAT_MODEL*.md`、`PRIVACY*.md`、`SECURITY.md` 也需同步）。
- 文档定位：Windows 作为与 Android 并列的支持平台表述；功能表合并描述，不单列“Windows 桌面预览”；
  不写“单一产品、共享核心”之类刻意文案。`.sntex` v1 的 Core API 与共享 UI 导入/导出入口均已接入
  （设置页导出/导入，锁定页导入），不要再写成“仅 Core 实现/UI 未接入”。
- 提交信息用简洁英文祈使句；一个提交聚焦一个主题。不要提交 `bin/`、`obj/`、构建产物、测试 Vault、
  本地偏好、签名密钥/证书、软件著作权草稿或任何隐私数据；软件著作权材料应留在仓库外。
- 代码注释与文档中不要宣称未经验证的结论；已知限制和残余风险应记录到 `THREAT_MODEL*.md`、
  `WINDOWS.md` 或 `SECURITY.md`，而不是隐藏在实现细节里。

## CI、发布与自动化

- `.github/workflows/android.yml`：普通 CI；Core 测试 + Android Debug 构建、网络权限剥离校验、
  debug APK artifact 与 Artifact Attestation；不再发布 Release 或读取签名 Secrets。
  `workflow_dispatch` 提供 `override_display_version` / `display_version`，通过
  `-p:ShotNoTrackDisplayVersion=...` 仅覆盖本次构建 UI 显示的版本号（`AppInfo.Version` 从共享程序集
  `AssemblyMetadata("ShotNoTrackDisplayVersion")` 读取，默认 `0.2.1`），不修改仓库文件；不要把它用于
  Core NuGet 版本、MSIX/Inno 数字版本或资产命名。
- `.github/workflows/windows.yml`：普通 CI；Core 测试、Desktop Release 构建、`--self-test-cng` 与
  `--self-test-camera`、未签名 MSIX 打包/manifest allowlist 校验、附带 `SelfSignAndInstallMsix.bat`；
  同时构建并静默安装验证未签名 InnoSetup 安装包（`ShotNoTrack-windows-inno-unsigned` artifact）。
  与该 workflow 的 `workflow_dispatch` 显示版本覆盖相同：`override_display_version` +
  `display_version` 会传给 Desktop 构建及 `build_windows_msix.ps1` / `build_windows_inno.ps1`
  的 `-DisplayVersion`，只影响 UI 显示。
  不发布 Release 或读取签名 Secrets。
- `.github/workflows/release.yml`：唯一的产品发布入口。仅允许从 `refs/heads/main` 手动
  `workflow_dispatch` 并提供唯一 `release_tag`（须为不存在的 `v...` tag）；`validate` 先拒绝重复
  tag/release。Release 的 `validate` 同时支持 `override_display_version` + `display_version`：
  勾选覆盖时优先使用 `display_version`（去掉前导 `v`），留空则使用 `release_tag` 去掉前导 `v`，
  并传给 Android/publication 与 Windows Inno 构建；不勾选则沿用仓库默认 `0.2.1`。`android` 构建并校验签名 APK（读取 Android 签名 Secrets），`android-attest` 生成
  APK Artifact Attestation，`windows` 构建并验证 InnoSetup 安装包；最终 `release` job 经过受保护的
  `release` GitHub Environment 审批后下载全部 artifact，并在一次 `gh release create <tag> <所有资产> --draft --target <SHA>`
  中创建**唯一** Draft Release，资产包含 Android APK、Windows InnoSetup 安装包与 `SHA256SUMS`；
  不要再为 Android/Windows 分配两个 tag、两个 release 或在发布后补传资产（仓库已开启不可变发布）。
  当前统一发布中 Windows InnoSetup 未做 Authenticode 签名且不生成 SLSA Artifact Attestation
  （Android APK 有 Attestation）；`WINDOWS_MSIX_*` 不参与统一发布。
- `.github/workflows/android-emulator.yml`：每周 API 29 模拟器 OOBE/隐私门禁冒烟 + 10x fuzz，
  只读权限，不上传资产。
- `.github/workflows/nuget.yml`：`core-v<version>` tag 触发 Core 测试、pack 与发布；
  `nuget` 环境保护/审批后同时发布到 nuget.org（主）与 GitHub Packages（次级镜像，仅 nupkg）。
- `.github/workflows/codeql.yml` 与 `.github/workflows/PagesUpload.yml`：分别做代码扫描与
  `docs/` 的 GitHub Pages 发布（产品首页、双语隐私政策与 Core API；部署前重新生成 Core API/隐私页；
  使用最小权限和固定 SHA 的 Actions）。
- 不要削弱工作流最小权限、去掉第三方 Action 的完整 commit SHA 固定或把签名 Secrets 暴露给普通
  构建。Windows MSIX 当前不生成 SLSA Artifact Attestation；Artifact Attestation 仅适用于
  Android APK，不要在文档或 release note 中混淆。

## 常见陷阱与验证清单

- **本地 CNG/Hello 不可用**：`--self-test-cng` 可能跳过；不要为了本地通过而把生产路径改成软件
  KSP，也不要删除 Windows Hello 默认门控。兼容选项必须保持默认关闭、设置页显式开启并显示风险警告。
- **本地缺少 Android workload**：先检查 `dotnet workload list`；无法本地构建时说明依赖 CI，不要通过
  修改目标框架/裁剪平台代码来绕过构建。
- **Windows 工作区/编码**：仓库使用 `.gitattributes` 管理 LF/CRLF；以 `read`/`edit` 工具的 UTF-8
  内容为准，不要用会破坏中文的终端管道重写文档。
- **`docs/` 站点内容**：不要手工编辑 `docs/core-api/*.html`、`docs/privacy*.html`、
  `docs/assets/site.css` 或 `docs/assets/icon.png`；修改 `PRIVACY*.md`/Core API 后运行
  `.github/scripts/CoreApiDocs` 重新生成并检查链接。`docs/index.html` 是手写产品首页，
  `docs/assets/product.css`/`screenshots/` 为其静态资产；不要把临时文件放进 `docs/`。
- **不要删除运行期保护来简化测试**：例如 Windows 捕获排除、Danger Mode 清理、随机位置挑战、
  Slot 空闲校验、`.sntex` staging 清理；测试应适配这些保护而非绕过它们。
- **提交前检查**：
  1. 受影响平台能编译（至少 Core 测试通过；Windows 改动构建 Desktop Release；Android 改动关注 CI）。
  2. 新增/修改的行为有测试或说明无法本地验证的原因。
  3. 安全、隐私、许可与双语文档已同步，且未引入新的网络、遥测、明文临时文件或日志泄露。
  4. 用户可见文案已按“UI 文案原则”精简，并在 `Localization.cs` 中同步中英文。
  5. `git status` 只包含本次任务的源文件与必要文档；没有本地偏好、Vault、密钥、证书或临时 harness。
  6. `AGENTS.md` 如与新的架构/流程不一致已同步更新。
