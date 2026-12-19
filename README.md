# Shot No Track

**简体中文** | [English](#en) | [English only](README.en.md)

<a id="zh-cn"></a>

## 简体中文

> “致力于让您拍摄的照片无迹可寻”的相机应用 —— 当前为 **Android 雏形**。

这是一个基于 **.NET 10 + Avalonia** 的合理推诿（plausible deniability）存储原型。
它不是可直接用于真实敏感数据的成品，也没有经过安全审计。当前目标是把核心数据模型
和加密管线跑通，并用 GitHub Actions 产出可安装的 Android Debug APK。

---

### 当前实现

| 项目 | 状态 |
|---|---|
| .NET 10 | ✅ |
| Avalonia 12 | ✅ |
| 界面语言 | ✅ 简体中文 / English（跟随系统，可在“设置”中切换） |
| 启动时进入的界面 | ✅ 可在“设置”中选择主界面或拍摄界面；下次启动生效 |
| 危险模式 | ✅ 仅本次运行（不持久化）；拍摄结束清空敏感界面并锁定已解锁会话；尽可能高频吊销 15 分钟认证会话缓存（不影响当前打开界面）；息屏直接退出应用 |
| Danger 增强子选项 | ✅ 可选：强烈晃动等同息屏触发应激退出；进入 Slot 页面后必须用一根手指持续按住页面底部固定使能区（不随 ScrollViewer 滚动，支持多点触控，另一指操作）；松开触发应激退出 |
| 安全键盘与密码强度 | ✅ 可选应用内安全键盘（不唤起系统输入法）；密码框带轻量强度指示 |
| 解密后操作子页面 | ✅ 解锁 Base 后进入独立子 Activity；主界面在跳转前重置，返回后重新锁定并刷新 Vault 状态 |
| 解密内容查看/导出 | ✅ 照片 Slot（含重组后的分片照片）提供应用内预览和全屏查看；视频暂不应用内播放；导出需二次确认；Android 10+ 通过 MediaStore 导出到 Pictures/ShotNoTrack（视频到 Movies/ShotNoTrack，文本/其他到 Download/ShotNoTrack）；JPEG 照片导出前会再次进行元数据清洗 |
| 崩溃安全事务（WAL） | ✅ 固定预写日志区；Slot 写入 / Base 激活断电可恢复；Vault 创建使用临时文件 + 原子重命名 |
| Android APK | ✅ GitHub Actions 构建，附 GitHub Artifact Attestation 构建来源证明 |
| 单容器文件（随机预填充） | ✅ |
| base 数量 / 每 base slot 数 / slot 容量可自定义（界面默认随机：8–20 个 base、每 base 16 个 slot、slot 2 MiB–10 MiB） | ✅ 已有 Vault 时参数区默认折叠；超出随机范围时创建确认框警告指纹/信息泄露风险；提示创建后暂不支持新增 Base，建议先把 Base 数量设大；v4 加密头封装 + 加密 WAL/BaseHeader + mtime 混淆（bit 0 默认开启） |
| 硬件绑定 Vault 头 | ✅ 可选 Android Keystore 生物识别/锁屏严格绑定（设置中默认关闭，需主动开启；OOBE 默认勾选“推荐启用”，首次创建 Vault 并确认恢复密钥后自动弹出系统认证并开启，取消/失败回退恢复密钥）；Android 10→11+ 升级后检测旧时间绑定密钥并在下次 Keystore 解锁后重新认证升级为按次绑定；等待 Activity 恢复有 5 秒超时并在销毁时取消；15 分钟进程内免认证；失败回退恢复密钥 |
| 无障碍防护 | ✅ 默认屏蔽无障碍服务读取/操作应用界面（`View.importantForAccessibility=noHideDescendants`，覆盖主界面、Base 页面、拍摄界面及相机确认/溢出对话框）；OOBE 始终保持无障碍可访问，便于在 OOBE 中取消屏蔽；也可在设置中关闭（关闭后恢复无障碍访问）。best-effort：系统 IME、系统权限/安装器/导出界面、Toast 等系统窗口以及 Root/特权工具不在屏蔽范围内（见已知限制 19） |
| 外部恢复密钥 | ✅ 创建时显示一次 256 位恢复密钥，仅用于恢复头密钥；不保存明文；不提供复制按钮、不写入系统剪贴板，需手动抄写/打印；解锁输入框以掩码显示 |
| 便捷自动解锁（自担风险） | ✅ 默认关闭、需进设置并勾选风险确认主动开启；不启用 Keystore 且不想输入恢复密钥时用应用私有本地密钥自动解包头密钥；本地密钥文件使用仅用户读写权限、临时文件 + 原子替换，删除前尽力覆写清零；明确提示安全妥协与后果自担 |
| OOBE 与息屏维护 | ✅ 必须勾选隐私政策才能进入；顶部显示醒目的合法使用警告（不得用于违反所在地区法律法规的事项）；息屏自动封面流量、息屏反转 mtime 混淆位均在 OOBE 询问并默认启用；OOBE 还默认勾选推荐启用 Android Keystore（可用设备上）并默认开启无障碍屏蔽（OOBE 本身可被无障碍访问） |
| 创建前空间确认 | ✅ 弹窗提示预计占用空间 |
| Argon2id 解锁 base 私钥 | ✅ |
| ML-KEM-768 封装每个 slot 的 AES 密钥 | ✅ 托管 BouncyCastle 2.7.0 |
| AES-256-GCM 加密 slot 头与 body | ✅ |
| 写入不需要密码（写入未激活 base 会静默丢失） | ✅ |
| 激活 = 重新生成密钥并清空该 base | ✅ |
| 后量子 KEM | ✅ ML-KEM-768 |
| 相机采集 | ✅ CameraX 单张 JPEG（入库前元数据脱敏：移除 EXIF/XMP/ICC/IPTC/COM 及 EOI 后附加数据，仅保留最小方向标签；导出时再次清洗）+ 无声视频（切换照片/视频模式）；拍摄界面可选 Base/Slot，支持点按预览对焦 |
| 视频与 Slot 分片 | ✅ 超过单 Slot 容量的照片/视频自动分片：起始 Slot 保存加密索引，后续连续 Slot 保存分片；Base 页面按索引重组读取/预览/导出。视频录制前弹窗二次确认起始 Base/Slot 并要求输入最大使用 Slot 数（含索引），实时显示预计可拍摄时间，超限不写入；接近容量/时长上限时提示并建议停止；默认关闭的设置可在达到已确认 Slot 上限时暂停并让用户勾选额外 Slot（可不连续）；保存成功后 Toast 告知实际占用的 Slot 编号/列表；Base 页面禁止向索引/分片 Slot 写入文本并显示提示。多 Slot 写入非单个 WAL 事务；视频临时文件在启动时同步清扫、CameraX Finalize 关闭 Recorder 后再覆写删除，Danger Mode 退出会等待清理（有上限）后杀进程；相机确认/溢出对话框同样设置 `FLAG_SECURE`（见已知限制 3） |
| 完整元数据对抗（ctime、块级写入模式） | ⏳ 设计阶段 |

> 说明：.NET 10 内置的 `MLKem` 在 Android/iOS/macOS 上**不受支持**
> （仅 Windows CNG 和 Linux OpenSSL 3.5+），因此这里使用 BouncyCastle
> 2.7.0 的**全托管 ML-KEM-768**，保证 Android 与 CI 行为一致。

---

### 目录结构

```
ShotNoTrack.Core/          核心容器、加密、会话
  VaultLayout.cs           容器常量与默认布局
  VaultConfig.cs           每 vault 布局清单（base / slot / 容量）
  VaultCrypto.cs           Argon2id + AES-GCM
  MlKem.cs                 BouncyCastle ML-KEM-768
  Vault.cs                 容器创建 / 激活 / 写入 / 解锁
  VaultSession.cs          已解锁 base 的扫描与读取
ShotNoTrack/               Avalonia 共享 UI
  Services/                平台相机接口
ShotNoTrack.Android/       Android 宿主
  CameraActivity.cs        CameraX 照片/无声视频采集
  AndroidCameraCaptureLauncher.cs
  CameraCaptureBridge.cs   进程内照片/视频字节交接
ShotNoTrack.Core.Tests/    xUnit 测试
.github/workflows/         Android CI
```

---

### 构建

需要 .NET 10 SDK。Android 构建还需要 Android workload 与 Android SDK。

```powershell
# 核心测试
dotnet test ShotNoTrack.Core.Tests/ShotNoTrack.Core.Tests.csproj

# 确定性模糊测试压力运行（可选倍率 1-100，CI 默认 1）
$env:SHOTNOTRACK_FUZZ_SCALE='20'
dotnet test ShotNoTrack.Core.Tests/ShotNoTrack.Core.Tests.csproj --filter "FullyQualifiedName~Fuzz"

# Android APK
dotnet workload install android
dotnet build ShotNoTrack.Android/ShotNoTrack.Android.csproj -c Debug -f net10.0-android -p:EmbedAssembliesIntoApk=true
```

APK 输出在 `ShotNoTrack.Android/bin/Debug/net10.0-android/`。

> Debug 构建已设置 `EmbedAssembliesIntoApk=true`，因此 CI 产出的 APK 可以直接
> `adb install`。不要用 Fast Deployment 的 Debug APK 直接侧载：它要求 IDE 把程序集
> 推送到 `files/.__override__/`，否则启动时会报
> `No assemblies found ... Assuming this is part of Fast Deployment` 并 SIGABRT。

推送到 `main` 或手动触发 Actions 后，可在 CI 的 `ShotNoTrack-android-debug`
artifact 中下载 APK。

#### 构建来源证明（GitHub Artifact Attestation）

工作流会为推送到 `main` 的 Debug APK、手动触发的非发布 Debug APK，以及手动发布构建的
签名 Release APK 生成 **GitHub Artifact Attestation**（SLSA build provenance）。
`pull_request` 构建（包括 fork PR）不生成 attestation，避免没有 OIDC / attestation
写入权限时失败。工作流拆分为 `build`（仅 `contents: read`）、`attest`（`id-token/attestations: write`）
与 `release`（仅发布时授予 `contents: write`）三个 job，按事件收紧权限；第三方 Action 均按完整 commit SHA 固定并保留版本注释，`.github/dependabot.yml` 每周检查 GitHub Actions（包括固定 SHA 的更新）与 NuGet 依赖。漏洞报告方式和安全边界见 [SECURITY.md](SECURITY.md)。attestation 使用 Sigstore
短期证书签名，绑定 APK 摘要与仓库、工作流、提交和运行；签名 Secrets 不会进入 attestation。

验证需要 GitHub CLI（当前仓库为公开仓库，使用 Sigstore 公共实例）：

```bash
# Debug artifact 解压后的 APK
gh attestation verify com.shotnotrack.app-Signed.apk -R WinFunan/ShotNoTrack

# 或从 Release 下载的签名 APK
gh attestation verify ShotNoTrack-<tag>-signed.apk -R WinFunan/ShotNoTrack
```

> Attestation 证明 APK 的来源与构建链，不替代 Android APK 签名校验；安装前仍应核对
> APK SHA-256 与签名证书 SHA-256。若仓库改为私有仓库，GitHub Free/Pro/Team 不支持
> Artifact Attestation（需要 Enterprise Cloud）。

#### 定时 Android 模拟器冒烟测试

`.github/workflows/android-emulator.yml` 会在每周一 03:00 UTC 定时运行（也支持手动
`workflow_dispatch`）：

- 工作流仅授予 `contents: read` 权限，不读取 Secrets，不上传 APK/artifact/asset；
- 在宿主机运行 Core 单元测试与 10 倍确定性模糊测试（`SHOTNOTRACK_FUZZ_SCALE=10`；无需在模拟器内运行），并构建 Debug APK；
- 使用 `reactivecircus/android-emulator-runner@v2` 启动 API 29 x86_64 模拟器；
- 在模拟器中安装并启动应用，通过 `uiautomator` 与键盘事件执行
  `.github/scripts/android_emulator_smoke.py`：检查 OOBE 合法使用警告、隐私勾选门禁、
  进入主界面后新建 Vault 布局参数默认展开，以及折叠/再展开切换。

#### 手动发布签名 APK

只有在 **Actions → Android CI → Run workflow** 手动触发（`workflow_dispatch`）时，
才会显示“发布版本”勾选框；`push` / `pull_request` 永远只构建 Debug APK，不读取签名 Secrets。

勾选“发布版本”后，工作流会从仓库 Secrets 读取以下值，构建 Release 并签发 APK：

| Secret | 内容 |
|---|---|
| `ANDROID_KEYSTORE_BASE64` | 签名 keystore（`.jks`）的 Base64 |
| `ANDROID_KEYSTORE_PASSWORD` | keystore 密码 |
| `ANDROID_KEY_ALIAS` | key alias |
| `ANDROID_KEY_PASSWORD` | key 密码 |

生成的签名 APK 作为 `ShotNoTrack-android-release-signed` artifact 上传，并用
`apksigner verify --print-certs` 校验。缺少任一 Secret、签名失败或产物缺失都会让步骤失败。

随后工作流会自动创建一个 **GitHub Draft Release（草稿发布）**，附带签名 APK、
APK SHA-256、签名证书 SHA-256、提交与 CI 运行链接。草稿不会自动公开，请到仓库
**Releases** 页面检查后再手动 **Publish release**。手动触发时可以填写可选输入
`release_tag` 指定 tag（例如 `v0.1.0`，只允许字母、数字、`.`、`_`、`-`）；
留空会按 `v<ApplicationDisplayVersion>-run<run_number>` 自动生成，例如
`v0.1.0-run123`。创建草稿需要工作流具备 `contents: write` 权限。

生成 keystore 示例（不要把 keystore 提交到仓库）：

```bash
keytool -genkeypair -v -keystore shotnotrack-release.jks -alias shotnotrack \
  -keyalg RSA -keysize 4096 -validity 10000
base64 -w0 shotnotrack-release.jks > shotnotrack-release.b64
```

把 `.b64` 内容填入 `ANDROID_KEYSTORE_BASE64`，密码/alias 填入对应 Secrets。

> 本机 NuGet 如果配置了失效代理，请先清除 `HTTPS_PROXY`/`HTTP_PROXY`，
> 或确保代理可用。

---

### 核心机制

#### 容器

整个 vault 是一个**预分配、随机填充**的单文件。每个 base 是文件中的一个逻辑区域，
每个 slot 是固定大小的记录。未使用的 slot 保持随机字节，没有“已用/未用”标记。

文件开头不再有明文 magic、版本、布局、偏移或 flags。v4 以一个固定 512 字节、填充随机
字节的 **头部封装（Header Envelope）** 开始，缺少头密钥时整个文件前缀与随机数据不可区分：

```
HeaderEnvelope (512 B，全部看似随机)
  ├─ Recovery wrap (76 B)：salt + nonce + AES-256-GCM(HK) + tag
  ├─ Keystore wrap slot (60 B)：Android Keystore 包装的 HK，或未启用时的随机字节
  ├─ Encrypted manifest (12 + 64 + 16 B)：用 HK 加密的 v4 清单（magic/version/baseCount/slotsPerBase/slotBodySize/flags）
  ├─ 可选 Auto-unlock wrap (76 B，原随机填充区)：应用私有本地密钥包装的 HK；未开启便捷模式时为随机字节
  └─ 其余为随机填充
```

- **头密钥 HK** 是每个 Vault 创建时生成的随机 256 位密钥，只保存在进程内存中，锁定/销毁时清零。
- **恢复密钥** 是创建 Vault 时生成并在创建后唯一一次显示的 256 位外部密钥（16 组 4 位十六进制）。
  它只包装 HK，不直接加密 Base 私钥，也不会以明文保存在设备中。应用不提供复制按钮，也不会把恢复密钥
  写入系统剪贴板；请手动抄写或打印并保存到外部安全位置。锁屏恢复码输入框以掩码显示。丢失恢复密钥且设备 Keystore
  不可用时，Vault 头无法恢复。
- **Keystore 严格绑定** 是默认关闭的设置项，必须由用户主动进入“设置”手动开启。启用后，
  Android Keystore 生成不可导出的 AES-256-GCM 设备密钥并要求每次使用进行生物识别/锁屏认证，
  用于包装当前 HK 并把 60 字节包装结果写入 Keystore wrap slot。Android 11+ 使用按次认证密钥
  （允许生物识别或锁屏凭据）；Android 10 使用 30 秒有效期密钥配合 BiometricPrompt。
  进程内认证成功后 15 分钟内免重复认证（仅内存缓存，进程重启即失效）。
- **便捷自动解锁** 的本地密钥文件在启动时同步清扫残留 `.tmp`；密钥文件使用仅用户读写权限与原子替换。
- **便捷自动解锁** 也是默认关闭、必须在设置中主动开启的选项，用于“不启用 Keystore，也不想每次
  输入恢复密钥”的场景：应用在私有目录保存一把随机本地密钥，并用它包装 HK 写入 Auto-unlock wrap。
  启用前必须确认明确的风险弹窗（便捷性妥协、后果自担）；能读取应用私有数据的人可绕过恢复密钥。
  启用 Keystore 会自动关闭并清除便捷模式；卸载/清数据丢失本地密钥后仍可用外部恢复密钥兜底。
- 启动时文件开头没有结构化标识：如果 Vault 文件存在且探测到匹配的 Keystore 条目，应用会在
  进入主界面前先弹出认证；取消、失败或条目失效时回退。未开启 Keystore 时，若开启了便捷自动
  解锁则自动解包头部，否则使用恢复密钥解锁头部。
- **Danger Mode** 下，应用会在开启危险模式、切后台/暂停、进入子页面、清空敏感 UI、操作完成与
  退出时尽可能高频地清空 15 分钟头密钥认证会话缓存；当前已打开的 Vault 实例继续使用内存中的
  HK，因此不影响当前正常使用，但之后的 Activity 重建/重启需要重新认证（若开启便捷自动解锁，
  仍由本地密钥自动解包，这是便捷模式自担的风险之一）。
- **Danger Mode 退出与多任务记录**：息屏、强烈晃动或松开 Slot 使能区触发退出时，会先对所有应用
  任务调用 `SetExcludeFromRecents(true)` 标记，再调用 `FinishAndRemoveTask()` + `FinishAffinity()`
  移除任务，短暂延迟后再终止进程，以降低多任务视图残留记录的概率。这是 best-effort：部分 OEM
  桌面/最近任务实现会缓存旧卡片直到刷新或重启，应用无法强制清除其他进程的 UI 缓存；`FLAG_SECURE`
  仍会避免最近任务缩略图显示敏感内容。
- **Danger 增强子选项**（默认关闭，仅在危险模式开启时显示；偏好持久化但只在危险模式生效）：
  - 本地加速度计检测强烈晃动（约超过重力偏差 18 m/s²，1.5 秒冷却；数据不存储/不上传），
    触发后等同息屏执行应激退出（清空认证缓存、清空界面并终止进程）；
  - 进入 Base/Slot 子页面后，滚动内容默认禁用；页面底部有一个位于 ScrollViewer 之外、不随
    滚动的固定使能区。必须用一根手指持续按住该区域才能操作列表/读取/写入/导出，另一根手指
    可进行多点触控操作；按住手指松开、被系统取消或失去触点时同样立即触发应激退出。正常点击
    “锁定并返回”会先释放已解密 Slot 内存，不会误触发退出。
- 清单、WAL 元数据和每个 BaseHeader 都用 HK（或其 HKDF 派生子密钥）加密；没有 HK 时无法读取
  base 数量、slot 数、slot 容量、Base 公钥或事务目标。
- 总容器大小上限为 4 GiB。界面里可设置 base 数量、每 base 的 slot 数以及 slot 容量；
  已有 vault 解锁头部后以自身加密清单为准。新建 vault 时界面会随机化默认值（8–20 个 base、
  每个 slot 容量 2 MiB–10 MiB），并在创建前弹窗提示预计占用空间。
- **v4 不兼容任何旧开发版 vault（v1/v2/v3 均无法打开），旧文件需删除后重建。** 文件大小、
  写入时机和块级前后变化仍属于无法仅靠加密隐藏的侧信道。

清单中 `flags` 的第 0 位仍是 **mtime 混淆位**（`VaultFlags.AutoMtimeObfuscation`），
新建 Vault 默认置位。启用后，每次 Slot 写入、Base 激活、WAL 恢复以及息屏封面流量后，
应用会通过打开的文件句柄把文件 mtime 随机设置为过去 2–365 天内的某个时间（best-effort），
以降低写入时间痕迹。如果启用“在息屏时反转 mtime 混淆位”（OOBE 默认询问并默认选中），
应用运行期间（包括后台）检测到息屏时会通过 WAL 事务翻转加密清单中的该位（1↔0），并重新
随机化 mtime。

#### 布局示例

```
Vault = [HeaderEnvelope 512 B][Journal: encrypted header 128 B + payload][Base 00]...[Base N-1]
Base  = [EncryptedBaseHeader 8220 B = nonce 12 + ciphertext 8192 + tag 16][Slot 0]...[Slot M-1]
Slot  = [SlotHeader 1280 B][SlotBody: slotBodySize]
```

Journal payload 大小为 `max(slotRecordSize, baseHeaderRecordSize, 4)` 字节；整个 Journal 区在创建时随机填充。

#### 事务与预写日志（WAL）

- Journal 元数据（版本、类型、base/slot、载荷长度、SHA-256）用从 HK 派生的 journal key 做
  AES-GCM 加密；128 字节 Journal header 中只保存 nonce、密文、tag 和随机填充，没有固定 magic。
- 写入或覆写 Slot 前，先随机化 Journal header 并 flush，将完整 Slot 记录（header + body 密文）
  写入 payload 并 flush，最后写入加密后的 Journal header（AEAD tag 校验成功即视为提交）并再次
  `Flush(true)`。提交后再把 payload 写入目标 Slot；完成后整区随机覆盖。
- `Vault.Open` 使用 HK 解密 Journal header；只有认证成功的已提交事务才会重放。未提交、
  撕裂或空闲的随机 Journal 无法通过 AEAD 验证，会被忽略且不会改动目标数据。
- Base 激活（re-key）也走事务：新的加密 BaseHeader 记录先提交到 Journal，然后写入目标 Base 并
  用随机字节覆写该 base 的全部 Slot。提交前断电保持旧 base 不变；提交后断电由恢复流程完成。
- BaseHeader 本身用 HK 按 base 索引派生的子密钥做 AES-GCM 加密；复制到其他 base 会认证失败。
- 新 Vault 创建会先写到同目录临时文件，完整 `Flush(true)` 后原子重命名到目标路径，失败时清理
  临时文件；避免创建过程中断电留下半截容器。
- Journal 是固定单条区域，不记录历史、时间戳、序列号或操作计数；空闲时与随机字节不可区分。

#### 密钥层级

```
恢复密钥（外部保存）或 Android Keystore（设置中主动开启，严格绑定设备）
  └─ 解包 ──> HK (随机 256 位头密钥，仅内存)
                 ├─ AES-256-GCM ──> v4 加密清单（布局/flags）
                 ├─ HKDF ──> journal key ──> 加密 WAL 元数据
                 └─ HKDF(baseIndex) ──> 加密 BaseHeader（含 ML-KEM 公钥/加密私钥）

用户密码
  └─ Argon2id(salt, m=32MiB, t=3, p=4)
       └─ KEK ──AES-256-GCM──> base 私钥 (ML-KEM-768)
                                   └─ ML-KEM 封装 ──> slot 共享密钥 (AES-256)
                                                        └─ AES-256-GCM ──> slot meta + body
```

- 每个 base 在创建时都生成合法的 ML-KEM-768 密钥对。
- 已激活 base 的私钥用用户密码派生的 KEK 加密。
- 未激活 base 的私钥用一个 **CSPRNG 生成后立即丢弃** 的 32 字节 key 加密。
  因此没有密码能解开它，但它的公钥仍然合法。
- 写入只需要 base 公钥，所以可以写入未激活 base；此时数据永久不可恢复，
  而应用不会察觉。

#### 为什么“激活”是 re-key

如果私钥已被丢弃的随机 key 加密，就不可能再用用户密码重新加密同一把私钥。
所以本原型的激活操作是：**生成新密钥对、覆盖公钥、把该 base 的所有 slot 重填随机**。
激活前写入的内容会永久作废。这与“写错就丢”的规则一致，但必须在 UI 中明确警告。

#### slot 记录

```
[0..1088)   ML-KEM-768 encapsulation (ciphertext)
[1088..1100) meta nonce
[1100..1148) AES-GCM(meta) + tag
[1148..1160) body nonce
[1160..1176) body tag
[1176..1280) random padding
[1280..)     AES-GCM(body), 固定为 slot 容量（可配置）
```

未使用 slot 的整个记录是随机字节。对于没有 base 私钥的观察者，
已用与未用 slot 在字节层面不可区分。ML-KEM 的解封装使用隐式拒绝：
对随机封装密文会返回一个伪随机密钥，随后 AES-GCM 的认证标签失败，
因此“空槽”不会被误判为“已用槽”。

**逻辑 Slot 与物理 Slot 分离：** 每个 BaseHeader 的加密体中包含逻辑→物理映射
（`SlotMapVersion = 1`，位于预留随机区的每槽 1 字节完整排列）。UI、分片索引、相机确认与
溢出选择、Base 操作页面以及 Core 公共 API 全部使用稳定的逻辑 Slot 编号 `0..N-1`；Vault 和
VaultSession 在读写时通过映射解析实际物理记录偏移。映射由 HK 派生的 BaseHeader 密钥做
AEAD 加密与认证，没有 HK 时不可读；创建 Base 或重新激活时生成新的随机排列，WAL 重放
`SlotWrite` 时也通过当前 BaseHeader 映射解析物理位置。未使用的逻辑 Slot 对应物理记录仍是
随机字节。当前映射在一次 Base 生命周期内是静态排列；后续 log-structured 随机放置/重定位
需要可变映射和额外的映射更新事务。

#### 相机采集

Android 端使用 CameraX 的 `ImageCapture` 采集 JPEG、`Recorder`/`VideoCapture` 录制无声视频。
拍摄界面可以切换照片/视频模式，直接选择目标起始 base 和 slot，并支持点按预览或点击按钮对焦：

1. 照片：`CameraActivity` 通过 `ImageCapture.OnImageCapturedCallback` 拿到 `ImageProxy`，从
   `PlaneProxy.Buffer` 复制出 JPEG 字节。随后 Core 的 `JpegSanitizer` 在字节进入进程内静态桥
   之前重建 JPEG：移除所有 APPn/COM 段（EXIF、XMP、ICC、IPTC/Photoshop、厂商注释、内嵌缩略图、
   注释等）以及 EOI 之后附加的数据（如 Motion Photo 视频/XMP），写入规范化 JFIF，并且仅在需要时
   重新生成只包含方向标签（2–8）的最小 EXIF 段，保证显示方向仍然正确。原始含 EXIF 的缓冲会被
   清零；如果清洗失败则拒绝该照片，绝不回退保存未清洗数据。清洗后的字节和所选 base/slot 通过
   进程内静态桥交给 Avalonia 活动（照片路径不写临时文件）。
2. 视频：点击录制前会弹出确认对话框，显示当前选择的 Base/起始 Slot，用户必须二次确认起始 Slot
   并显式输入本次视频最大使用的 Slot 数（含索引 Slot，1 到该起始 Slot 之后剩余的连续 Slot 数）；
   对话框明确警告这些连续 Slot 中的已有数据可能被覆盖，并随输入实时显示预计最长可拍摄时间
   （Recorder 目标码率设为约 4 Mbps，按此估算，实际受画面内容/设备编码影响）。录制大小上限按确认的最大 Slot 数计算
   （1 个 Slot 预算仅允许单 Slot 视频；3 个及以上预算允许“1 索引 + 分片”布局），并受 10 分钟与
   `min(256 MiB, …)` 总上限限制；接近大小 85% 或剩余时间 30 秒时，界面显示“即将达到限制，建议停止”
   并把按钮改为“立即停止”且弹出一次 Toast。`CameraActivity` 将无声 MP4 录制到应用私有 cache
   目录临时文件；停止后后台读取到内存，尽力覆写清零并删除临时文件，再通过进程内静态桥交接字节。
   `MainViewModel` 写入前再次校验实际所需 Slot 数不超过用户确认的最大值；超过则拒绝且不写入。
   设置中可开启（默认关闭）“视频达到已确认 Slot 上限时暂停并让我勾选额外 Slot”：达到当前已确认
   Slot 预算时自动暂停录制（`Recording.Pause` best-effort；若设备不支持暂停会继续短时间录制并在下一次
   检测重试），弹窗列出当前 Base 中未被确认的 Slot 复选框，由用户自行勾选额外位置（不要求连续，可位于
   起始 Slot 之前或之后），确认后把这些 Slot 追加到该视频的分片 Slot 列表并继续录制；未勾选的 Slot
   不会被写入。可用 Slot 用尽时只能停止并丢弃；10 分钟 / 256 MiB 硬上限仍会结束录制。分片索引支持
   任意顺序、非连续的 Shard Slot 列表；多 Slot 集合仍不是单个 WAL 事务。
3. `MainViewModel` 如果媒体不超过单 Slot 容量，调用 `Vault.SaveSlot` 写入所选 Slot；如果超过，
   调用 `Vault.SaveShardedMedia`：从所选起始 Slot 起，后续连续 Slot 保存分片（`SlotMediaType.Shard`），
   起始 Slot 最后写入加密索引（`SlotMediaType.Index`，索引内容本身也由 Slot AEAD 加密）。若剩余连续
   Slot 不足则拒绝且不写入任何部分。
4. 写入后 `CryptographicOperations.ZeroMemory` 清零 JPEG/MP4 缓冲。
5. Base 操作页面隐藏分片条目；读取索引 Slot 时按加密索引重组完整媒体，再用于预览/导出。
   索引 Slot 与分片 Slot 禁止通过页面写入文本，并在输入区下方显示防呆提示，避免误覆盖分片媒体；
   视频保存成功后通过长 Toast 告知实际占用的 Slot 编号（单 Slot、连续范围，或非连续 Slot 列表）。
6. 导出 JPEG 照片时会在写入 MediaStore 或应用专属外部目录前再次调用 `JpegSanitizer`，
   因此即使照片来自旧数据或其他写入路径，导出到共享存储时也不会携带 EXIF/XMP/IPTC/COM 元数据。

相机活动本身也设置了 `FLAG_SECURE`，避免预览与截图进入最近任务缩略图。

---

### 已知限制（重要）

1. **不是取证级“无迹可寻”。** 单文件能消除“哪个 base 被写过”的 inode 级信号，
   但 ctime 仍会记录“何时写过”；块级前后镜像仍可定位变化的区域；
   APFS/Btrfs/ZFS 快照、NTFS USN、闪存 FTL 都可能保留旧数据。
2. **闪存上无法安全删除。** 覆写 slot 只在逻辑上删除旧数据；物理旧块可能残留。
3. **相机支持单张 JPEG 与无声视频，视频临时文件与多 Slot 写入存在边界。** 照片经 CameraX
   `ImageCapture` 直接进入内存；视频经 CameraX `Recorder` 写入应用私有 cache 目录的临时 MP4。
   应用启动时会在 `Application.OnCreate` 同步枚举并尽力覆写/删除残留的 `snt-rec-*.mp4`。
   正常停止或丢弃时会等待 CameraX Finalize 后先关闭 Recorder，再读取到内存、覆写清零并删除临时文件；
   `OnDestroy` 不再提前丢弃 Finalize 事件，并带有 2 秒兜底清理；Danger Mode 应力退出会先停止录制并把
   临时文件清理完成作为杀进程的必要条件，仅保留 30 秒安全阀应对存储/Recorder 卡死；若触发安全阀或清理
   失败，残留文件会在下次启动时被清扫；闪存 FTL/文件系统日志仍可能保留旧数据块。视频无音频；应用内视频播放、连拍、缩略图
   缓存、前后台切换清屏仍是待办。分片媒体各 Slot 写入分别通过 WAL，
   但“索引 + 多个分片”不是单个事务；中途断电可能留下部分分片或被覆盖的旧索引（索引最后写入，
   提交前不会被当作已完成的媒体）。视频录制前的确认对话框与最大 Slot 数限制只能限定单次录制可覆盖的
   连续 Slot 范围；应用未解锁 Base 时无法提前判断这些 Slot 是否已有数据，仍需用户自行确认该范围可覆盖。
   CameraX 与系统相机栈本身仍可能留下临时缓冲/日志，需要进一步审计。JPEG 元数据已在拍摄与导出
   时脱敏，但 MP4 容器元数据（例如 `moov`/`mvhd`/`udta` 中的创建时间、编码器标签等）尚未清洗，
   仍需后续处理。
4. **封面流量仍是基础形态。** 默认在息屏时随机改写 Slot 元数据随机填充区、Journal 区域
   （以及加密 BaseHeader 之外的布局），并混淆 mtime；但不会写入新的假 Slot 记录，也无法
   掩盖真实 Slot body 在块级前后镜像中的变化。真实使用仍需要完整 cover write、排除备份/
   索引/快照，并避免日志与临时文件。
5. **断电恢复依赖底层 `fsync` 与存储设备行为。** Slot 写入和 Base 激活已通过加密元数据的
   固定 WAL 实现提交/重放恢复，新 vault 创建使用临时文件 + 原子重命名；但日志不是多副本/
   校验文件系统，无法防御闪存固件忽略 flush、存储介质损坏、文件系统损坏或恶意篡改。
   正常提交或恢复后整个 Journal 区会被随机化，空闲 Journal 与随机字节不可区分。
6. **ML-KEM 使用 BouncyCastle 托管实现。** 这是为了在 Android 上可用；
   生产前需要审计其实现、常量时间属性和性能。
7. **Argon2id 参数是公开的。** 这是刻意的：把迭代数当秘密会带来时序泄露、
   参数暴力尝试和用户遗忘风险。需要额外因子时，用独立 keyfile/pepper。
8. **应用层威胁模型。** 它主要对抗“拿到设备但没有密码/只能看文件”的对手；
   不承诺对抗能镜像存储、录屏、键盘记录或强制交出所有密码的对手。
9. **v4 隐藏固定结构与布局，但仍存在侧信道。** 文件大小、写入时机、mtime/ctime、文件系统
   日志、快照以及块级前后变化仍可能泄露活动模式；哈希/长度/布局值本身不再以明文出现。
   弱 Base 密码在攻击者已获得头密钥（例如恢复密钥或 Keystore 授权）后仍可能被离线尝试。
10. **v4 不兼容旧开发版 vault。** v1/v2/v3 以及引入逻辑 Slot 映射之前的旧 v4 开发版文件
    均无法打开，需要删除后重建（已解锁的旧文件不包含新的加密映射字段）。
11. **恢复密钥必须由用户外部保存。** 应用不以明文保存恢复密钥；若设备 Keystore 失效且用户
    丢失恢复密钥，Vault 头（以及其中所有 Base 的定位信息）无法恢复。未开启 Keystore 时每次
    新进程启动都需要输入恢复密钥；开启后同一进程内认证成功可享受 15 分钟免重复认证。
12. **自动 mtime 混淆只改变 mtime。** v4 加密清单 `flags` bit 0 默认开启后，Slots 写入、
    Base 激活、恢复及封面流量后会把 mtime 随机设为过去 2–365 天内的某个时间；
    但这是 best-effort（部分文件系统可能拒绝通过句柄改时间），且无法隐藏 ctime/atime、
    文件系统日志、快照或块级变化，也不能保证 mtime 一定早于实际时间线。
13. **安全内存只能缩短/减少暴露，不等于抗内存取证。** 长期密钥、密码与恢复密钥材料优先使用
    pinned buffer（`PinnedByteBuffer` / `PinnedCharBuffer`）并在 Clear/Dispose 时
    `ZeroMemory`：Vault 的 HK/Journal key、恢复密钥、`VaultHeaderSession` 缓存、
    `LocalAutoUnlockStore` 本地密钥、`VaultSession` 私钥材料等都会清零；密码与恢复码在
    ViewModel/Core 中不再保存为不可变 `string`，Core 提供 `ReadOnlySpan<char>` /
    `ReadOnlySpan<byte>` 密码重载和无临时字符数组的恢复码解析，安全键盘直接写入 pinned 字符缓冲。
    **仍存在的限制：**
    - 未开启安全键盘时，系统 IME/TextBox 控件自身仍会临时持有框架 `string`；恢复密钥一次性显示
      也必然产生 `string`（应用已移除剪贴板复制，不把恢复密钥写入系统剪贴板）。托管字符串不可变、
      无法可靠清零，`Vault.TakeRecoveryCode()` 会一次性取出并清零/丢弃 Vault 的 pinned 恢复密钥，
      UI 在用户确认保存后清空显示；这只能缩短生命周期。Base 页面清空/销毁时会清空解密预览和文本输入，
      但托管字符串仍可能留在 GC 堆中直到回收。
    - Argon2id/Konscious、BouncyCastle ML-KEM 内部工作区、JNI/Keystore 桥接、GC 转储、swap
      或 root 内存读取仍可能留下副本；`VaultSession.Dispose` 会用反射清零固定版本
      BouncyCastle 2.7.0 私钥对象的 `m_seed`/`m_encoding`，但无法保证库内部所有临时数组。
    - pinned buffer 避免 GC 移动和额外复制，但不是 `mlock`/不可换出保证；也不能防御拥有
      root/内存取证能力的对手。
    - 密码输入缓冲容量为 1024 字符、恢复码输入为 512 字符；超出部分不会进入缓冲区（密码会被
      截断到前 1024 字符，恢复码可能因此被判定为格式错误）。
14. **15 分钟缓存与 Android 10 认证窗口不是逐操作认证。** 同一进程内认证成功后 15 分钟内
    会复用内存中的头密钥缓存；Android 10 使用 30 秒有效期 Keystore 密钥并在认证后立即使用，
    不同于 Android 11+ 的按次 CryptoObject 绑定。这是可用性折中：已解锁进程或时间窗口内
    被控制的设备不提供“每一次应用内操作都重新认证”的保证。
15. **Keystore 包装槽更新不是 WAL 事务。** 启用/关闭 Keystore 时直接覆写 60 字节
    Keystore wrap slot 并 `Flush(true)`；若写入途中异常断电导致撕裂，Keystore 解包会失败并
    回退到恢复密钥（恢复密钥包装槽不受该操作影响）。若同时丢失恢复密钥，Vault 头将无法恢复。
16. **当前是固定单 Vault 设计。** 使用单个 `vault.snt` 和固定 Keystore alias
    `shotnotrack_vault_header_v4`；未来支持多 Vault 时必须按 Vault 派生独立 alias 和删除/检测
    逻辑，否则共享密钥会被错误删除或无法判断归属。
17. **Android Keystore 平台胶水仍缺少仪器测试。** StrongBox 回退、Android 10/11+ 分支、
    认证取消/失败、密钥失效删除、Android 10→11+ 旧时间绑定密钥检测与自动升级/取消回退、销毁/超时
    取消等待、Back 拦截恢复密钥对话框等目前依赖编译检查和人工设备验证；后续应补充 Android
    instrumentation tests / 平台服务软件 double。
18. **便捷自动解锁是明确的安全妥协。** 开启后应用私有目录的 `auto_unlock.key` 与 Vault 中的
    Auto-unlock wrap 可以绕过恢复密钥解锁头密钥；任何能读取应用私有数据或控制设备的对手等同
    获得头部访问权。它不替代 Base 密码；卸载/清除数据丢失本地密钥时只能用外部恢复密钥兜底；
    Danger Mode 的缓存吊销也无法阻止便捷自动解锁（这是用户勾选确认后自担的风险）。该模式与
    Keystore 互斥：启用 Keystore 会自动清除便捷模式，开启便捷模式前必须关闭 Keystore。
19. **无障碍屏蔽是 Android 标准机制上的 best-effort 防护，不是强制隔离。** 开启时应用通过
    `View.importantForAccessibility = NoHideDescendants` 让 TalkBack 等无障碍服务忽略应用窗口
    及其子节点；OOBE 始终允许无障碍访问，便于依赖屏幕阅读器的用户取消屏蔽。开启屏蔽后设置页
    对无障碍服务同样不可读，只能由视力正常的用户点击关闭，或在 OOBE 中取消。系统输入法、系统
    权限/安装器/文档导出界面、Toast 通知、以及拥有 Root/特权或屏幕录制能力的工具不属于应用可
    控制范围，可能仍可观察到部分界面或输入；应用内敏感输入建议同时启用安全键盘。

---

### 路线图

- [x] 全托管 ML-KEM-768（BouncyCastle）替换 RSA
- [x] Android 相机采集：CameraX → 内存 → 立即加密 → 擦除
- [x] base 数量 / 每 base slot 数 / slot 容量可自定义（v4 加密清单）
- [x] v4 随机外观头封装：恢复密钥 + 可选 Android Keystore 生物识别/锁屏绑定，加密清单/WAL/BaseHeader
- [x] OOBE 推荐 Keystore 首次创建后自动启用 + 默认屏蔽无障碍服务访问应用界面（OOBE 保持可访问，可在 OOBE/设置关闭）
- [x] 逻辑 Slot 与物理 Slot 分离：每 Base 加密排列映射；UI、分片索引、相机确认/溢出选择和 Core API 全部使用逻辑编号（当前为静态排列，动态重定位待日志结构布局）
- [ ] KeySlot 重构（8 个彼此独立的密钥槽解出同一个 master key）与槽级隐写（无保留区）
- [x] JPEG 元数据脱敏（移除 EXIF/XMP/ICC/IPTC/COM 及 EOI 后附加数据，仅保留最小方向标签；导出时再次清洗）
- [x] 视频采集与多 slot 分片（CameraX Recorder 无声 MP4；临时缓存文件，见已知限制 3）
- [x] 图片/视频分片到多个 slot，加密索引（超过单 Slot 容量自动从所选 Slot 起连续分片；索引最后提交；Base 页面按索引重组读取/导出）
- [ ] 单容器内的日志结构随机放置 + 加密索引，降低块级定位
- [x] 息屏自动封面流量（填充区/Journal 区随机化）与自动 mtime 混淆（新 Vault 默认开启）
- [ ] 完整 cover traffic（假 Slot 写入/日志结构布局）、备份与索引排除
- [ ] 屏幕遮罩、后台切换清屏、禁截图（已加 `FLAG_SECURE`）
- [x] 安全内存：pinned buffer、`ZeroMemory`、避免 `string` 保存密码（Core/UI/ViewModel/安全键盘；系统 IME/TextBox 与库内部副本的限制见已知限制 13）
- [x] 核心集成测试与确定性模糊测试（CI：多 Base 生命周期、随机/截断/变异容器、畸形清单/恢复码/Slot 头、分片索引与 JPEG 清洗器；支持 `SHOTNOTRACK_FUZZ_SCALE` 倍率压力运行）
- [ ] Android 仪器测试（Keystore/BiometricPrompt、Activity/UI 与多点触控按住使能）

#### 悬浮窗拍摄（前台服务）

- [ ] 使用 `foregroundServiceType="camera"` 的前台服务承载 CameraX，悬浮窗显示预览/快门
- [ ] 权限与合规：`FOREGROUND_SERVICE_CAMERA`、`POST_NOTIFICATIONS`、`SYSTEM_ALERT_WINDOW`；仅从可见 Activity 启动
- [ ] Activity 结束后由 Service 继续持有相机与 vault；停止/关闭时移除悬浮窗与通知
- [ ] 验证 Android 15/16 的后台启动限制、FGS 通知、相机绿点/Privacy Dashboard、OEM 后台策略
- [ ] 定位为“不离开当前 App 的快捷拍摄”；不承诺绕过屏幕时间或隐藏相机使用痕迹

#### KeySlot 与槽级隐写（替代保留区方案）

> 以下为设计目标，尚未实现。当前实现仍是单 Base 密钥 + v4 加密头封装 + 槽记录格式。

##### KeySlot

- [ ] 每个 base 固定 8 个彼此独立的 KeySlot，始终存在、等长、随机填充；使用与否/类型在字节层不可区分
- [ ] 每个 KeySlot 通过各自独立因子（口令 / KDF 等）解出**同一个 base master key**；Basic 只交付 master key，Credential 额外交付附加数据（可为诱饵）
- [ ] Basic / Credential 类型与标志放在 AEAD 密文内部，不设明文类型位；未使用与错误因子走同一失败路径
- [ ] 原设计中的 base 密钥逻辑迁移为 Basic KeySlot；当前未发布版本，无需兼容迁移
- [ ] KeySlot 容量由用户显式选择 **8 MiB / 16 MiB / 32 MiB**，**不提供默认值**（避免攻击者猜测配置意图）；评估 8 × 容量 × base 数的存储与初始化成本
- [ ] Credential 槽可携带：隐写槽元数据（索引 / 长度 / 类型 / 派生 seed，不含密钥）、嵌套加密槽密钥、其他附加信息；超长附加信息放进嵌套槽
- [ ] 诱饵 Credential 槽：内容自洽、可解锁到诱饵嵌套内容；不因大小 / 结构暴露真实与诱饵的差异

##### 槽级隐写

- [ ] 取消每 base 32 MiB 保留隐藏区；隐写内容只放在普通 Data Slot 中，不占用专门保留区
- [ ] 隐写槽**不使用 Base 公钥封装**；使用独立密钥做整槽 AEAD，无明文 magic / header / length；空槽与隐写槽在字节层不可区分
- [ ] 隐写因子直接来自外部（用户输入、外部密钥、图片隐写等），不从 base master key 派生
- [ ] 可选：用户可将要隐写进去的因子本身再用 Base master key 加密（增加一层，但不作为唯一因子）
- [ ] **隐写必须在拍摄完成后由用户手动指定**，不在拍摄前选择 / 预分配；避免拍摄 UI 与写入路径泄露意图
- [ ] 解锁 Credential 后只能识别隐写槽元数据（索引 / 长度等，不含密钥）；隐写槽密钥由外部因子 + Credential 元数据经 HKDF 等派生（双因子）
- [ ] 嵌套加密槽：Credential 携带嵌套槽密钥；限制最大深度、禁止循环、每层独立 AEAD key / nonce、固定大小
- [ ] 图片 / 外部载体只负责携带因子，不携带内容；评估载体重压缩 / 丢失、备份与可选 Shamir 分片
- [ ] 评估块级前后镜像、ctime、闪存残留、Credential 解锁后暴露元数据、胁迫场景；不把隐写当作核心推诿边界

---

### 隐私政策

见 [PRIVACY.md](PRIVACY.md)（中文）或 [PRIVACY.en.md](PRIVACY.en.md)（英文）。

---

### 许可

本项目采用**分层许可**，详见 [LICENSING.md](LICENSING.md)：

| 部分 | 许可证 |
|---|---|
| `ShotNoTrack.Core/` 与 `ShotNoTrack.Core.Tests/` | **GPL-3.0-or-later**，全文见 [COPYING](COPYING) |
| `ShotNoTrack/`（Avalonia UI）、`ShotNoTrack.Android/`（Android 宿主与平台胶水） | **WinFunan Partial Licence v1.1**，全文见 [LICENSE](LICENSE) |
| 文档、构建/CI 配置 | WinFunan Partial Licence v1.1，除非另有说明 |
| “Shot No Track”“WinFunan”、图标、商标与商业外观 | WinFunan 保留商标权，不授予商标许可 |
| 第三方组件 | 各自许可证，见 [NOTICE](NOTICE) |

- **核心是 GPL-3.0-or-later**：可自由使用、修改、再分发，但分发时须遵守 GPL 的源码提供与许可声明义务。
- **GPLv3 第 7 条 Google Play 附加许可**：允许在满足 GPL 源码/许可声明等义务的前提下，通过 Google Play 分发 GPL 核心或包含它的组合软件包（APK/AAB）；不适用于第三方 GPL 代码，也不改变 WFPL 外壳或商标条款。全文见 [GPL-ADDITIONAL-PERMISSIONS.md](GPL-ADDITIONAL-PERMISSIONS.md)。
- **外壳/UI 不是开源许可证**：商业性使用、修改以及修改版本的分发需要事先取得书面明确许可；v1.1 已补充无担保声明、责任限制、法律适用、终止等条款。
- **GPL 的 copyleft 注意事项**：UI 引用了 GPL 核心，二者的组合分发须对核心遵守 GPL。WinFunan 作为核心版权人，可另行授权官方 APP 构建；该授权不自动适用于第三方。详见 [LICENSING.md](LICENSING.md)。
- **核心贡献 CLA**：向 GPL 核心提交贡献须同意 [CLA.md](CLA.md)。贡献者保留著作权，同时授权 WinFunan 将贡献用于 GPL 核心、WFPL 许可的非核心部分，以及在事先公告后更换为其他许可证类型。
- 第三方组件不适用上述任一许可证，仍受其各自许可证约束；详见 [NOTICE](NOTICE)。

---

<a id="en"></a>

## English

> A camera app dedicated to leaving no trace of the photos you take — currently an **Android prototype**.

This is a plausible-deniability storage prototype built with **.NET 10 + Avalonia**.
It is not a finished product for real sensitive data, and it has not been security-audited.
The current goal is to get the core data model and crypto pipeline working and to produce
installable Android Debug APKs with GitHub Actions.

---

### Current implementation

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

### Repository layout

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

### Building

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

#### Build provenance (GitHub Artifact Attestation)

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

#### Scheduled Android emulator smoke test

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

#### Manually building a signed release APK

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

### Core design

#### Container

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

#### Layout example

```
Vault = [HeaderEnvelope 512 B][Journal: encrypted header 128 B + payload][Base 00]...[Base N-1]
Base  = [EncryptedBaseHeader 8220 B = nonce 12 + ciphertext 8192 + tag 16][Slot 0]...[Slot M-1]
Slot  = [SlotHeader 1280 B][SlotBody: slotBodySize]
```

The journal payload area is `max(slotRecordSize, baseHeaderRecordSize, 4)` bytes; the whole
journal region is randomly filled when the vault is created.

#### Transactions and write-ahead journal (WAL)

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

#### Key hierarchy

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

#### Why activation is a re-key

If the private key has been encrypted with a random key that was discarded, it is
impossible to re-encrypt that same private key with a user password. Therefore
activation in this prototype means: **generate a new key pair, overwrite the public
key, and refill all slots of that base with random bytes**. Anything written before
activation is permanently invalidated. This matches the "write it wrong and lose it"
rule, but the UI must warn about it clearly.

#### Slot record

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

#### Camera capture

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

### Known limitations (important)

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

### Roadmap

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

#### Floating-window capture (foreground service)

- [ ] Use a foreground service with `foregroundServiceType="camera"` to host CameraX, with a floating window for preview/shutter
- [ ] Permissions and compliance: `FOREGROUND_SERVICE_CAMERA`, `POST_NOTIFICATIONS`, `SYSTEM_ALERT_WINDOW`; start only from a visible Activity
- [ ] After the Activity ends, a Service keeps holding the camera and vault; remove the floating window and notification when stopped/closed
- [ ] Verify Android 15/16 background start restrictions, FGS notifications, camera green dot/Privacy Dashboard, and OEM background policies
- [ ] Position it as "quick capture without leaving the current app"; it does not promise to bypass screen time or hide camera usage traces

#### KeySlot and slot-level steganography (replacing the reserved-area approach)

> The following are design goals, not yet implemented. The current implementation is
> still a single Base key + v4 encrypted header envelope + slot record format.

##### KeySlot

- [ ] Each base has exactly 8 independent KeySlots, always present, equal-length, and randomly filled; used/unused status and type are indistinguishable at the byte level
- [ ] Each KeySlot unlocks the **same base master key** through its own independent factor (passphrase / KDF, etc.); Basic delivers only the master key, while Credential additionally delivers extra data (which may be decoy data)
- [ ] Basic / Credential types and flags live inside the AEAD ciphertext; there is no plaintext type bit, and unused slots and wrong factors follow the same failure path
- [ ] Migrate the base-key logic from the original design into Basic KeySlot; this version is unreleased, so no compatibility migration is needed
- [ ] The KeySlot capacity is explicitly chosen by the user from **8 MiB / 16 MiB / 32 MiB**, with **no default value** (to avoid an attacker guessing the configuration intent); evaluate the storage and initialization cost of 8 × capacity × base count
- [ ] Credential slots may carry: steganographic slot metadata (index / length / type / derived seed, excluding keys), nested encrypted slot keys, and other extra information; oversized extra data goes into nested slots
- [ ] Decoy Credential slots: self-consistent content that unlocks to decoy nested content; size/structure must not reveal differences between real and decoy slots

##### Slot-level steganography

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

### Privacy policy

See [PRIVACY.en.md](PRIVACY.en.md) (English) or [PRIVACY.md](PRIVACY.md) (Chinese).

---

### License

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
