# Shot No Track

**简体中文** | [English](README.en.md)

> “致力于让您拍摄的照片无迹可寻”的相机应用 —— 当前为 **Android 雏形**。

这是一个基于 **.NET 10 + Avalonia** 的合理推诿（plausible deniability）存储原型。
它不是可直接用于真实敏感数据的成品，也没有经过安全审计。当前目标是把核心数据模型
和加密管线跑通，并用 GitHub Actions 产出可安装的 Android Debug APK。

---

## 当前实现

| 项目 | 状态 |
|---|---|
| .NET 10 | ✅ |
| Avalonia 12 | ✅ |
| Android APK | ✅ GitHub Actions 构建 |
| 单容器文件（随机预填充） | ✅ |
| base 数量 / 每 base slot 数 / slot 容量可自定义（默认 8 × 16 × 512 KiB） | ✅ v2 清单 + flags 保留位 |
| Argon2id 解锁 base 私钥 | ✅ |
| ML-KEM-768 封装每个 slot 的 AES 密钥 | ✅ 托管 BouncyCastle 2.7.0 |
| AES-256-GCM 加密 slot 头与 body | ✅ |
| 写入不需要密码（写入未激活 base 会静默丢失） | ✅ |
| 激活 = 重新生成密钥并清空该 base | ✅ |
| 后量子 KEM | ✅ ML-KEM-768 |
| 相机采集 | ✅ CameraX 单张 JPEG |
| 视频 | ⏳ 待实现 |
| 完整元数据对抗（ctime、块级写入模式） | ⏳ 设计阶段 |

> 说明：.NET 10 内置的 `MLKem` 在 Android/iOS/macOS 上**不受支持**
> （仅 Windows CNG 和 Linux OpenSSL 3.5+），因此这里使用 BouncyCastle
> 2.7.0 的**全托管 ML-KEM-768**，保证 Android 与 CI 行为一致。

---

## 目录结构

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
  CameraActivity.cs        CameraX 采集到内存
  AndroidCameraCaptureLauncher.cs
  CameraCaptureBridge.cs   进程内 JPEG 交接
ShotNoTrack.Core.Tests/    xUnit 测试
.github/workflows/         Android CI
```

---

## 构建

需要 .NET 10 SDK。Android 构建还需要 Android workload 与 Android SDK。

```powershell
# 核心测试
dotnet test ShotNoTrack.Core.Tests/ShotNoTrack.Core.Tests.csproj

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

### 手动发布签名 APK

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

## 核心机制

### 容器

整个 vault 是一个**预分配、随机填充**的单文件。每个 base 是文件中的一个逻辑区域，
每个 slot 是固定大小的记录。未使用的 slot 保持随机字节，没有“已用/未用”标记。

文件开头有一个 64 字节的 **v2 布局清单**（明文）：

```
[0..8)   magic "SNTVAULT"
[8..12)  version = 2
[12..16) baseCount        (1..32)
[16..20) slotsPerBase     (1..128)
[20..24) slotBodySize     (16 KiB..8 MiB)
[24..28) flags             (uint32 LE；bit 0 = AutoMtimeObfuscation 预留；其余位必须为 0)
[28..64) random padding
```

清单用于在输入密码前定位 base；这是原型阶段的折中，布局本身是可观测元数据。
总容器大小上限为 512 MiB。界面里可设置 base 数量、每 base 的 slot 数以及 slot 容量；
已有 vault 打开后以自身清单为准。**旧开发版 vault（包括无 flags 字段的旧 v2 清单）
不再兼容。**

`flags` 的第 0 位预留给**自动 mtime 混淆操作**。当前版本只实现该位的写入、读取和校验
（`VaultFlags.AutoMtimeObfuscation`）；真正的 mtime 混淆行为尚未实现。

### 布局示例

```
Vault = [Manifest 64 B][Base 00][Base 01]...[Base N-1]
Base  = [BaseHeader 8 KiB][Slot 0][Slot 1]...[Slot M-1]
Slot  = [SlotHeader 1280 B][SlotBody: slotBodySize]
```

### 密钥层级

```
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

### 为什么“激活”是 re-key

如果私钥已被丢弃的随机 key 加密，就不可能再用用户密码重新加密同一把私钥。
所以本原型的激活操作是：**生成新密钥对、覆盖公钥、把该 base 的所有 slot 重填随机**。
激活前写入的内容会永久作废。这与“写错就丢”的规则一致，但必须在 UI 中明确警告。

### slot 记录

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

### 相机采集

Android 端使用 CameraX 的 `ImageCapture` 直接采集到内存中的 JPEG：

1. `CameraActivity` 通过 `ImageCapture.OnImageCapturedCallback` 拿到 `ImageProxy`；
2. 从 `PlaneProxy.Buffer` 复制出 JPEG 字节；
3. 通过进程内静态桥把字节交给 Avalonia 活动（不写临时文件）；
4. `MainViewModel` 调用 `Vault.SaveSlot` 加密写入所选 base/slot；
5. 写入后 `CryptographicOperations.ZeroMemory` 清零 JPEG 缓冲。

相机活动本身也设置了 `FLAG_SECURE`，避免预览与截图进入最近任务缩略图。

---

## 已知限制（重要）

1. **不是取证级“无迹可寻”。** 单文件能消除“哪个 base 被写过”的 inode 级信号，
   但 ctime 仍会记录“何时写过”；块级前后镜像仍可定位变化的区域；
   APFS/Btrfs/ZFS 快照、NTFS USN、闪存 FTL 都可能保留旧数据。
2. **闪存上无法安全删除。** 覆写 slot 只在逻辑上删除旧数据；物理旧块可能残留。
3. **相机只支持单张 JPEG。** 视频、连拍、缩略图缓存、前后台切换清屏仍是待办。
   当前采集路径已经做到“内存 → 加密 → 清零”，但 CameraX 与系统相机栈本身可能
   留下临时缓冲/日志，需要进一步审计。
4. **没有封面流量 / 元数据归一。** 真实使用时需要定期 cover write、
   排除备份/索引/快照，并避免日志与临时文件。
5. **覆写已有 slot 不是崩溃原子的。** 写入顺序是 body → header；如果进程在两步之间
   崩溃，旧 slot 可能不可读。日志/事务机制在路线图中。
6. **ML-KEM 使用 BouncyCastle 托管实现。** 这是为了在 Android 上可用；
   生产前需要审计其实现、常量时间属性和性能。
7. **Argon2id 参数是公开的。** 这是刻意的：把迭代数当秘密会带来时序泄露、
   参数暴力尝试和用户遗忘风险。需要额外因子时，用独立 keyfile/pepper。
8. **应用层威胁模型。** 它主要对抗“拿到设备但没有密码/只能看文件”的对手；
   不承诺对抗能镜像存储、录屏、键盘记录或强制交出所有密码的对手。
9. **布局清单是明文元数据。** v2 文件开头的 base 数量、slot 数、slot 容量可被读取；
   这是为了让自定义布局在输入密码前可定位。后续可考虑更隐蔽的布局编码。
10. **v1 vault 不兼容。** 之前的固定布局文件没有 v2 清单，当前版本无法打开。
11. **自动 mtime 混淆只预留了标志位。** v2 清单 `flags` 的 bit 0 已定义并读写校验，
    但写入后的 mtime 归一/随机化行为尚未实现。

---

## 路线图

- [x] 全托管 ML-KEM-768（BouncyCastle）替换 RSA
- [x] Android 相机采集：CameraX → 内存 → 立即加密 → 擦除
- [x] base 数量 / 每 base slot 数 / slot 容量可自定义（v2 清单）
- [ ] KeySlot 重构（8 个彼此独立的密钥槽解出同一个 master key）与槽级隐写（无保留区）
- [ ] 视频采集与多 slot 分片
- [ ] 图片/视频分片到多个 slot，加密索引
- [ ] 单容器内的日志结构随机放置 + 加密索引，降低块级定位
- [ ] cover traffic / 自动 mtime 混淆（清单 flags bit 0 已预留，行为待实现）/ 备份与索引排除
- [ ] 屏幕遮罩、后台切换清屏、禁截图（已加 `FLAG_SECURE`）
- [ ] 安全内存：pinned buffer、`ZeroMemory`、避免 `string` 保存密码
- [ ] 集成测试与模糊测试

### 悬浮窗拍摄（前台服务）

- [ ] 使用 `foregroundServiceType="camera"` 的前台服务承载 CameraX，悬浮窗显示预览/快门
- [ ] 权限与合规：`FOREGROUND_SERVICE_CAMERA`、`POST_NOTIFICATIONS`、`SYSTEM_ALERT_WINDOW`；仅从可见 Activity 启动
- [ ] Activity 结束后由 Service 继续持有相机与 vault；停止/关闭时移除悬浮窗与通知
- [ ] 验证 Android 15/16 的后台启动限制、FGS 通知、相机绿点/Privacy Dashboard、OEM 后台策略
- [ ] 定位为“不离开当前 App 的快捷拍摄”；不承诺绕过屏幕时间或隐藏相机使用痕迹

### KeySlot 与槽级隐写（替代保留区方案）

> 以下为设计目标，尚未实现。当前实现仍是单 Base 密钥 + v2 清单 + 槽记录格式。

#### KeySlot

- [ ] 每个 base 固定 8 个彼此独立的 KeySlot，始终存在、等长、随机填充；使用与否/类型在字节层不可区分
- [ ] 每个 KeySlot 通过各自独立因子（口令 / KDF 等）解出**同一个 base master key**；Basic 只交付 master key，Credential 额外交付附加数据（可为诱饵）
- [ ] Basic / Credential 类型与标志放在 AEAD 密文内部，不设明文类型位；未使用与错误因子走同一失败路径
- [ ] 原设计中的 base 密钥逻辑迁移为 Basic KeySlot；当前未发布版本，无需兼容迁移
- [ ] KeySlot 容量由用户显式选择 **8 MiB / 16 MiB / 32 MiB**，**不提供默认值**（避免攻击者猜测配置意图）；评估 8 × 容量 × base 数的存储与初始化成本
- [ ] Credential 槽可携带：隐写槽元数据（索引 / 长度 / 类型 / 派生 seed，不含密钥）、嵌套加密槽密钥、其他附加信息；超长附加信息放进嵌套槽
- [ ] 诱饵 Credential 槽：内容自洽、可解锁到诱饵嵌套内容；不因大小 / 结构暴露真实与诱饵的差异

#### 槽级隐写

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

## 隐私政策

见 [PRIVACY.md](PRIVACY.md)。

---

## 许可

本项目采用**分层许可**，详见 [LICENSING.md](LICENSING.md)：

| 部分 | 许可证 |
|---|---|
| `ShotNoTrack.Core/` 与 `ShotNoTrack.Core.Tests/` | **GPL-3.0-or-later**，全文见 [COPYING](COPYING) |
| `ShotNoTrack/`（Avalonia UI）、`ShotNoTrack.Android/`（Android 宿主与平台胶水） | **WinFunan Partial Licence v1.1**，全文见 [LICENSE](LICENSE) |
| 文档、构建/CI 配置 | WinFunan Partial Licence v1.1，除非另有说明 |
| “Shot No Track”“WinFunan”、图标、商标与商业外观 | WinFunan 保留商标权，不授予商标许可 |
| 第三方组件 | 各自许可证，见 [NOTICE](NOTICE) |

- **核心是 GPL-3.0-or-later**：可自由使用、修改、再分发，但分发时须遵守 GPL 的源码提供与许可声明义务。
- **外壳/UI 不是开源许可证**：商业性使用、修改以及修改版本的分发需要事先取得书面明确许可；v1.1 已补充无担保声明、责任限制、法律适用、终止等条款。
- **GPL 的 copyleft 注意事项**：UI 引用了 GPL 核心，二者的组合分发须对核心遵守 GPL。WinFunan 作为核心版权人，可另行授权官方 APP 构建；该授权不自动适用于第三方。详见 [LICENSING.md](LICENSING.md)。
- **核心贡献 CLA**：向 GPL 核心提交贡献须同意 [CLA.md](CLA.md)。贡献者保留著作权，同时授权 WinFunan 将贡献用于 GPL 核心、WFPL 许可的非核心部分，以及在事先公告后更换为其他许可证类型。
- 第三方组件不适用上述任一许可证，仍受其各自许可证约束；详见 [NOTICE](NOTICE)。
