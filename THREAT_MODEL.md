# 威胁模型与应对

[English](THREAT_MODEL.en.md) | [README](README.md) | [安全策略](SECURITY.md) | [隐私政策](PRIVACY.md)

本文档是 [README](README.md) 的技术补充，集中说明 Shot No Track 的威胁模型、核心加密/存储设计、已有应对措施、残余风险以及后续技术设计。漏洞报告方式与支持范围见 [SECURITY.md](SECURITY.md)。

> **重要：** Shot No Track 已进行多轮代码自我审查和模糊测试，但目前仍是尚未经过独立安全审计的原型（Android 与 Windows 桌面端）。项目当前的宏观目标是发展到拥有足够资源以获得独立安全审计的程度。您可以实验性存储一些中等敏感度的资料，但目前不建议将其作为唯一存档位置。它不是取证级“无迹可寻”工具，也不承诺抵御拥有 Root、物理镜像、内存取证或强制交出密码能力的对手。

---

## 1. 项目定位与安全目标

Shot No Track 是一个本地优先、以**合理推诿（plausible deniability）**为目标的加密相机原型：用户拍摄的照片/视频直接进入单文件加密容器，支持多个 Base（可分别设置密码）与 Slot，容器外观尽量接近随机数据，避免明文结构泄露布局和写入位置。

### 安全目标

- **静态保密性**：没有恢复密钥/Keystore 认证和 Base 密码时，无法从 Vault 文件读取清单、Base 布局、Slot 类型或媒体内容。
- **可否认外观**：容器预先随机填充，不包含明文 magic、版本、布局、偏移或“已用/未用”标记；未使用 Slot 与随机字节不可区分。
- **写入位置隐藏**：逻辑 Slot 编号与物理 Slot 位置通过每个 Base 的加密排列映射分离；UI 与 API 只暴露逻辑 Slot。
- **崩溃一致性**：Slot 写入与 Base 激活使用加密 WAL（预写日志），断电后可以确定性恢复。
- **采集隐私**：照片入库前清洗 EXIF/XMP/ICC/IPTC/COM 与 EOI 后附加数据；视频/照片超过单 Slot 时使用加密索引分片；明文临时文件有明确生命周期。
- **密钥可用性边界**：提供外部恢复密钥、可选 Android Keystore 生物识别/锁屏绑定，以及明确标注风险的可选便捷自动解锁。
- **设备侧隐私与应急**：默认开启的防截图保护（Android `FLAG_SECURE` / Windows 窗口捕获排除，仅可在设置中通过随机位置点击验证修改，OOBE 不提供）、默认无障碍屏蔽（OOBE 可访问）、安全键盘、Danger Mode 及其增强应激选项。
- **供应链可验证性**：CI 最小权限、第三方 Action 完整 SHA 固定、Dependabot、Android APK Artifact Attestation、测试与模拟器冒烟。

### 非目标 / 不保证

- 不承诺抵御拥有 Root/特权、物理镜像、内存取证、键盘记录、屏幕录制或设备完全控制权的对手；
- 不承诺对闪存 FTL、文件系统日志、快照、备份、ctime 或块级前后镜像完全隐藏写入痕迹；
- 不承诺抵御强制交出密码/恢复密钥的胁迫场景；
- 不承诺第三方依赖、BouncyCastle 托管实现、Android 系统相机/输入法/OEM 组件不存在漏洞；
- 不承诺应用可在所有设备上绕过系统权限、通知、隐私指示器或企业设备管理策略。

---

## 2. 资产、威胁主体与信任边界

### 受保护资产

| 资产 | 说明 |
|---|---|
| Vault 文件 | 单容器文件（Android 默认 `vault.snt` v4，Windows 默认 `vault.sntw`），包含加密头封装、WAL、BaseHeader 与 Slot 记录 |
| 头密钥 HK | 每 Vault 随机 256 位密钥，仅驻留内存；锁定/销毁时尽量零化 |
| 恢复密钥 | 创建时一次性显示的外部 256 位密钥，只包装 HK，不保存明文 |
| Base 密码与私钥 | 密码经 Argon2id 派生 KEK 加密 Base 私钥；私钥用于解封对应 Base 的 Slot |
| Slot 明文 | 照片/视频/文本/分片索引；解锁 Base 后才会解密到内存 |
| Keystore wrap / 本机密钥 | Android Keystore 包装的 HK，或便捷自动解锁的本地密钥文件 |
| 界面与临时状态 | 密码、恢复码、解密预览/文本、媒体缓冲、临时 MP4、`auto_unlock.key(.tmp)` |
| 构建与发布链 | 源码、CI 权限、签名 Secrets、APK 资产、Attestation 与发布说明 |

### 威胁主体

- **设备拾取者 / 好奇的本地用户**：拿到设备但没有 Vault 恢复密钥、Base 密码或锁屏认证；
- **离线文件分析者**：复制 Vault 文件后进行结构分析、暴力尝试、前后镜像对比；
- **取证/物理攻击者**：拥有 Root、镜像、内存转储、芯片读取或存储固件访问能力；
- **肩窥者 / 无障碍服务 / 截图工具**：通过屏幕、TalkBack、系统 IME、授权/安装器/导出界面观察界面；
- **恶意依赖或供应链攻击者**：篡改构建工具、NuGet 包、GitHub Action 或发布产物；
- **胁迫/法律强制场景**：要求用户主动解锁或交出恢复密钥/密码；
- **系统/OEM 组件**：CameraX、系统相机栈、系统输入法、通知、厂商最近任务缓存等。

### 信任边界

- 应用私有存储与 Android 应用沙箱；
- Android Keystore、TEE/StrongBox 与锁屏/生物识别凭据；
- CameraX/Android 相机栈；
- GitHub Actions、Sigstore/Rekor 及固定 SHA 的第三方 Action；
- 第三方库（BouncyCastle、Konscious Argon2、Avalonia、AndroidX 等）。

---

## 3. 威胁与应对矩阵

| 威胁 | 主要应对 | 残余风险 |
|---|---|---|
| 复制 Vault 文件后读取结构/媒体 | v4 随机外观 HeaderEnvelope；加密 manifest/WAL/BaseHeader；Slot 全量 AEAD；未用 Slot 随机填充 | 文件大小、ctime/atime、写入时机、快照与块级差异仍可能泄露活动模式；弱 Base 密码在获得 HK 后可被离线尝试 |
| 判断哪个 Base/Slot 被写过 | 每 Base 加密的随机逻辑→物理 Slot 排列；无明文 used 标记；未用记录随机字节 | 当前映射在一个 Base 生命周期内静态；块级前后镜像仍可定位变化区域 |
| 写入/激活中断电 | 加密 WAL 提交标记（AEAD tag）；`Flush(true)` 顺序；回放幂等；Vault 创建临时文件 + 原子重命名 | 多 Slot 媒体写入不是单个事务；依赖底层 `fsync` 与存储固件不忽略 flush；WAL 非多副本 |
| Base 密码离线猜测 | Argon2id + 每 Base 独立盐和 KEK；默认标准 m=32 MiB, t=3, p=4，或创建时全局可选增强 m=64 MiB, t=4, p=4；未激活 Base 私钥由丢弃的随机密钥加密 | 参数公开且偏保守；增强模式提高离线猜测成本，但也会增加解锁/创建的 CPU 与内存开销；弱密码仍可被离线尝试（尤其在获得 HK 后）；尚未实现设备自动基准测试 |
| 后量子风险 | 每 Slot 使用 Vault 全局 ML-KEM（默认 768，新建时可选 1024）封装共享密钥，AES-256-GCM 加密记录 | ML-KEM 使用 BouncyCastle 托管实现，尚未经过独立实现/侧信道审计；ML-KEM-1024 仅创建时可选，会增大 Slot 记录并提高密钥生成、封装与解封装的 CPU 开销；HK/恢复密钥仍是对称 256 位密钥 |
| 照片携带设备/时间/GPS 等元数据 | `JpegSanitizer` 在进入进程内桥前重建 JPEG：丢弃 APPn/COM（EXIF/XMP/ICC/IPTC/注释/缩略图等）与 EOI 后数据，仅保留最小方向标签（2–8）；导出前再次清洗 | 导出文件名含时间戳与 Slot 编号；MP4 容器元数据（`moov/mvhd/udta` 创建时间/编码器标签等）尚未清洗；CameraX/系统相机栈仍可能保留临时缓冲 |
| 明文视频临时文件残留 | 启动时同步清扫 `snt-rec-*.mp4`；等待 Finalize 后关闭 Recorder 再读取/覆写/删除；`OnDestroy` 保留 Finalize 处理并带 2 秒兜底；Danger 退出以清理完成为条件，仅保留 30 秒安全阀 | 安全阀/强杀/清理失败依赖下次启动清扫；闪存 FTL/文件系统日志可能保留旧数据块 |
| 自动解锁本地密钥残留 | 默认关闭并需风险确认；文件仅用户读写、临时文件原子替换、删除前覆写；启动与读取时清理 `.tmp` | 任何能读取应用私有目录的对手可绕过恢复密钥；Danger Mode 缓存吊销无法阻止自动解锁（用户自担风险） |
| 恢复密钥泄露 | 只显示一次；移除剪贴板复制按钮且不写入系统剪贴板；确认后清空显示；恢复码输入掩码 | 用户自行抄写/截图可能泄露；托管 `string` 无法可靠清零；丢失恢复密钥且 Keystore 失效则头密钥不可恢复 |
| Keystore 绑定退化/失效 | 非导出 AES-256-GCM，StrongBox 优先；Android 11+ 按次认证、Android 10 时间绑定；Android 10→11+ 检测旧 key 后自动重认证升级；密钥失效检测删除；resume 等待 5 秒超时且销毁取消；失败回退恢复密钥 | Keystore wrap 更新不是 WAL 事务；Android 10 有 30 秒认证窗口；15 分钟进程内缓存不是逐操作认证；缺少 Android 仪器测试 |
| 肩窥、截图与最近任务残留 | 防截图保护默认开启（Android Activity/相机对话框 `FLAG_SECURE`；Windows 窗口 `SetWindowDisplayAffinity` 捕获排除），仅可在设置中按顺序点击随机生成的 1–4 号圆点并通过验证后修改（点错全量重置）；Danger Mode 清空 UI、吊销缓存、移出最近任务并终止进程；危险模式强晃动/按住使能区应激退出 | 用户可通过设置验证关闭保护，之后系统截图/录屏/最近任务可捕获内容；部分 OEM 最近任务/桌面会缓存旧卡片；系统/采集驱动、远程桌面、虚拟机、外部相机或高权限事件注入可绕过应用内保护；best-effort |
| 无障碍服务读取界面 | 默认对 DecorView/content 设置 `importantForAccessibility=NoHideDescendants`，覆盖主界面/Base/相机/对话框；OOBE 保持可访问以便取消；可在设置关闭 | best-effort 标准 API；系统 IME、系统权限/安装器/导出界面、Toast、Root/特权/屏幕录制工具不在控制范围内 |
| 点击劫持/悬浮窗遮挡触摸 | 默认对主界面/Base/相机/OOBE 窗口及相机对话框的 DecorView/content 启用 Android `filterTouchesWhenObscured`，丢弃被其他应用悬浮窗遮挡时的触摸事件；可在 OOBE 或设置关闭 | best-effort 标准触摸过滤；不隐藏或阻止其他应用绘制悬浮窗；忽略系统 IME/可信无障碍等平台判定为可信的窗口；关闭后无此保护 |
| 异常信息、日志与外部链接泄露 | UI 使用固定本地化错误消息，不拼接原始异常文本；详细日志仅 Debug；Release 只输出通用消息；浏览器仅允许 `https://github.com/WinFunan/ShotNoTrack/...` 且检查可解析 Activity；恢复密钥不进入剪贴板 | Debug 日志仍可能含诊断信息，不应在敏感环境分发 Debug 构建；外部浏览器/系统网页行为不受应用控制 |
| 供应链/构建篡改 | 工作流拆分 `build`（`contents: read`）、`attest`、`release`；Windows 签名发布仅 main 且需受保护 `release` 环境审批，证书经临时证书存储 thumbprint 签名并清理；第三方 Action 按完整 SHA 固定；Dependabot 每周检查 Actions/NuGet；签名 Secrets 仅手动 Release 读取，keystore `chmod 600` 且结束删除；Android APK Artifact Attestation | 第三方依赖/运行器/基础镜像自身被攻破；Attestation 证明 Android APK 来源与构建链但不替代 APK 签名校验；Windows MSIX 当前无 Attestation；Dependabot 更新需人工审查 |
| 胁迫/强制解锁 | Danger Mode 应激退出可降低设备被检查时的明文暴露；支持外部恢复密钥与可否认容器设计 | 不承诺抵御强制交出密码或设备长期解锁；屏幕关闭/强晃动退出可能被对手阻止或观察 |
| 合法用途滥用 | OOBE 顶部显示醒目的合法使用警告，说明不得用于违反所在地区法律法规的事项 | 当前为展示型警告，不是强制勾选门禁，也不构成法律合规保证 |

---

## 4. 核心设计与技术实现

### 4.1 容器与头部封装

整个 Vault 是一个**预分配、随机填充**的单文件。每个 Base 是文件中的逻辑区域，每个 Slot 是固定大小的记录；未使用的 Slot 保持随机字节，没有“已用/未用”标记。

文件开头没有明文 magic、版本、布局、偏移或 flags。v4 以固定 512 字节、随机填充的 **Header Envelope** 开始；缺少 HK 时，整个前缀与随机数据不可区分：

```text
HeaderEnvelope (512 B，全部看似随机)
  ├─ Recovery wrap (76 B)：salt + nonce + AES-256-GCM(HK) + tag
  ├─ Keystore wrap slot (60 B)：Android Keystore 包装的 HK，或未启用时的随机字节
  ├─ Encrypted manifest (12 + 64 + 16 B)：用 HK 加密的 v4 清单
  ├─ 可选 Auto-unlock wrap (76 B，原随机填充区)：本地密钥包装的 HK；未开启时为随机字节
  └─ 其余为随机填充
```

- **头密钥 HK**：每个 Vault 创建时生成的随机 256 位密钥，只保存在进程内存中，锁定/销毁时清零。
- **恢复密钥**：创建时生成并唯一一次显示的 256 位外部密钥（16 组 4 位十六进制），只包装 HK；应用不保存明文、不提供复制按钮、不写入系统剪贴板；输入框掩码显示。
- **Keystore 严格绑定**：默认关闭，可在 OOBE 保留推荐项（首次创建并确认恢复密钥后自动认证启用）或设置中手动开启。Android 11+ 使用按次认证密钥（生物识别或锁屏凭据）；Android 10 使用 30 秒有效期密钥配合 BiometricPrompt。Android 10→11+ 升级时检测旧时间绑定 key，并在下次 Keystore 解锁后重新认证升级为 per-use key；失败清空 wrap 并回退恢复密钥。认证成功后同一进程 15 分钟内复用内存缓存。
- **便捷自动解锁**：默认关闭，必须确认风险弹窗后主动启用；本地密钥文件仅用户读写、原子替换、清理 `.tmp`，删除前覆写。它与 Keystore 互斥，任何能读取应用私有数据的对手都可绕过恢复密钥。
- **Danger Mode**：仅在本次运行生效，不持久化；在开启、切后台/暂停、进入子页面、清空 UI、操作完成和退出时尽可能吊销 15 分钟会话缓存。增强子选项提供强晃动检测与 Slot 页面固定按住使能区；松开、取消或失去触点触发应激退出。应激退出会对应用任务 `SetExcludeFromRecents(true)`、`FinishAndRemoveTask()` + `FinishAffinity()`，等待临时视频清理（最多 30 秒安全阀）后终止进程。
- 清单、WAL 元数据和 BaseHeader 全部用 HK 或 HKDF 派生子密钥 AES-GCM 加密；总容器上限 4 GiB；新 Vault 默认随机化 8–20 个 Base、每 Base 16 个 Slot、Slot 2–10 MiB；参数超出随机范围时创建确认框警告指纹/泄露风险。
- v4 不兼容旧开发版 Vault（v1/v2/v3 或旧 v4 映射前格式），旧文件需删除重建。

### 4.2 布局示例

```text
Vault = [HeaderEnvelope 512 B][Journal: encrypted header 128 B + payload][Base 00]...[Base N-1]
Base  = [EncryptedBaseHeader 8220 B = nonce 12 + ciphertext 8192 + tag 16][Slot 0]...[Slot M-1]
Slot  = [SlotHeader 1280 B][SlotBody: slotBodySize]
```

Journal payload 大小为 `max(slotRecordSize, baseHeaderRecordSize, 4)` 字节；整个 Journal 区在创建时随机填充。

### 4.3 事务与预写日志（WAL）

- Journal 元数据（版本、类型、base/slot、载荷长度、SHA-256）用 HK 派生的 journal key 做 AES-GCM 加密；128 字节 Journal header 只保存 nonce、密文、tag 与随机填充，没有固定 magic。
- 写入/覆写 Slot 前先随机化 Journal header 并 flush，将完整 Slot 记录写入 payload 并 flush，最后写入加密后的 Journal header（AEAD tag 成功即提交）并再次 `Flush(true)`；提交后再写目标 Slot，完成后整区随机覆盖。
- `Vault.Open` 用 HK 解密 Journal header；只有认证成功的已提交事务才重放；未提交、撕裂或空闲随机 Journal 会被忽略且不改动目标数据。
- Base 激活（re-key）走同一事务：新 BaseHeader 提交到 Journal 后写目标 Base 并用随机字节覆写其全部 Slot；提交前断电保持旧 Base，提交后断电由恢复流程完成。
- BaseHeader 用 HK 按 base 索引派生的子密钥 AES-GCM 加密；复制到其他 Base 会认证失败。
- 新 Vault 先写同目录临时文件，完整 `Flush(true)` 后原子重命名，失败时清理临时文件。
- Journal 是固定单条区域，不记录历史、时间戳、序列号或操作计数；空闲时与随机字节不可区分。

### 4.4 密钥层级与激活

```text
恢复密钥（外部保存）或 Android Keystore（按次认证 / Android 10 时间绑定）
  └─ 解包 ──> HK (随机 256 位头密钥，仅内存)
                 ├─ AES-256-GCM ──> v4 加密清单（布局/flags）
                 ├─ HKDF ──> journal key ──> 加密 WAL 元数据
                 └─ HKDF(baseIndex) ──> 加密 BaseHeader（ML-KEM 公钥/加密私钥）

用户密码
  └─ Argon2id(salt, Vault 全局参数：默认标准 m=32 MiB/t=3/p=4，或创建时可选增强 m=64 MiB/t=4/p=4)
       └─ KEK ──AES-256-GCM──> Base 私钥 (ML-KEM-768 默认，或 ML-KEM-1024)
                                   └─ ML-KEM 封装 ──> Slot 共享密钥 (AES-256)
                                                        └─ AES-256-GCM ──> Slot meta + body
```

- 每个 Base 创建时按 Vault 全局模式生成合法 ML-KEM 密钥对；默认 ML-KEM-768，新建 Vault 时可通过 `VaultFlags.MlKem1024` 选择全局 ML-KEM-1024（创建后不可切换；重置/激活与 WAL 清单 flags 事务会保留或拒绝修改该创建时标志）；已激活 Base 私钥由用户密码派生的 KEK 加密。
- Argon2id 参数为 Vault 全局且仅创建时可配置：标准模式（32 MiB、3 次、4 路）保持为默认以兼容旧 Vault；非默认参数需要 `VaultFlags.Argon2Custom` 并写入加密清单（偏移 28–39）。每个 BaseHeader 保留自己的实际 Argon2id 参数，因此已有 Base 继续按原参数解锁，而激活/重置使用 Vault 全局设置。`ManifestFlags` 日志恢复与 `FlipMtimeObfuscationFlag` 拒绝修改创建时标志/参数。`.sntex` Inner v2（48 字节头）携带 Vault 全局 KEM 模式与 Argon2id 默认值；v1 导入为 ML-KEM-768 + 标准 Argon2id。
- 未激活 Base 私钥由一个 CSPRNG 生成后立即丢弃的 32 字节密钥加密；没有密码能解开它，但公钥仍合法；写入只需要 Base 公钥，因此写入未激活 Base 会静默永久丢失。
- **激活 = re-key**：因为已丢弃的随机密钥无法恢复，激活操作生成新密钥对、覆盖公钥、把该 Base 所有 Slot 重填随机；激活前写入内容永久作废，UI 必须明确警告。

### 4.5 Slot 记录与逻辑/物理映射

```text
[0..E)       KEM encapsulation（密文）；ML-KEM-768 时 E = 1088，ML-KEM-1024 时 E = 1568
[E..E+12)    meta nonce
[E+12..E+60) AES-GCM(meta) + tag
[E+60..E+72) body nonce
[E+72..E+88) body tag
[E+88..H)    random padding；H = 768 时为 1280，1024 时为 1760
[H..)        AES-GCM(body)，固定为 Slot 容量（可配置）
```

未使用 Slot 整个记录是随机字节；对于没有 Base 私钥的观察者，已用与未用 Slot 在字节层不可区分。ML-KEM 解封装使用隐式拒绝：随机封装密文会返回伪随机密钥，随后 AES-GCM 认证失败，因此空槽不会被误判为已用槽。

**逻辑 Slot 与物理 Slot 分离：** 每个 BaseHeader 加密体包含逻辑→物理映射（`SlotMapVersion = 1`，位于预留随机区的每槽 1 字节完整排列）。UI、分片索引、相机确认/溢出选择和 Core 公共 API 全部使用稳定逻辑 Slot 编号 `0..N-1`，Vault/VaultSession 读写时通过映射解析实际物理偏移；映射由 HK 派生的 BaseHeader 密钥 AEAD 加密，无 HK 不可读。当前映射在一次 Base 生命周期内是静态排列；日志结构随机放置/重定位需要可变映射与额外映射更新事务。

**清空 Slot：** `Vault.ClearSlot` 生成 CSPRNG 随机字节的完整 Slot 记录，并复用现有 `SlotWrite` WAL 事务覆写目标逻辑槽（崩溃前保留旧数据，提交后重放得到随机记录）；清空后 `ScanSlots` 不再识别该槽。`VaultSession.ClearSlot` 拒绝单独清空 `Shard`，对 `Index` 先清空其索引引用的所有分片、最后清空索引；UI 展示确认框（索引槽列出分片数量/列表）后才执行。`VaultSession.GetFreeSlots` / `IsSlotFree` 统计所有可读槽（含 Index/Shard）之外的空槽，`SaveSlotIfFree` 只允许写入空槽且拒绝 Index/Shard 类型。清空不等同于闪存物理擦除；索引+分片清空不是单个 WAL 事务，若中途断电，索引保留到分片清完才清，重试清空索引可收敛。

### 4.6 相机采集、媒体分片与临时文件

- **照片**：CameraX `ImageCapture.OnImageCapturedCallback` 拿到 `ImageProxy`，复制 JPEG 字节；Core `JpegSanitizer` 在字节进入进程内静态桥前重建 JPEG：移除所有 APPn/COM（EXIF/XMP/ICC/IPTC/厂商注释/内嵌缩略图/注释等）与 EOI 后附加数据，写入规范化 JFIF，并仅在需要时重新生成只包含方向标签（2–8）的最小 EXIF 段。原始含 EXIF 缓冲清零；清洗失败则拒绝照片，绝不保存未清洗数据。照片路径不写临时文件。
- **视频**：录制前确认起始 Base/Slot 并显式输入最大 Slot 数（含索引），警告连续 Slot 可能被覆盖，实时估算拍摄时间（目标约 4 Mbps，实际受场景/编码影响）；上限受确认 Slot 数、10 分钟和 `min(256 MiB, …)` 约束；达到 85% 容量或剩余 30 秒时提示并建议停止。`CameraActivity` 录制无声 MP4 到应用私有 cache 临时文件；等到 CameraX `Finalize` 后先关闭 Recorder，再读取到内存；正常停止/丢弃后擦除并删除临时文件。`Application.OnCreate` 启动时同步清扫残留 `snt-rec-*.mp4`；`OnDestroy` 保留 Finalize 处理并带 2 秒兜底；Danger Mode 退出先停止录制并等待清理完成，仅保留 30 秒安全阀。
- 设置中可开启（默认关闭）视频达到确认 Slot 上限时暂停并勾选额外 Slot（不要求连续）；未勾选 Slot 不写入；可用 Slot 用尽只能停止/丢弃。
- 超过单 Slot 的照片/视频自动分片：后续连续 Slot 保存密文分片，起始 Slot 最后写入加密索引（索引内容本身由 Slot AEAD 加密）；索引支持非连续/任意顺序 Shard Slot。多 Slot 集合不是单个 WAL 事务；中途断电可能留下部分分片或被覆盖旧索引（索引最后写入，提交前不被视为完整媒体）。
- 写入后清零 JPEG/MP4 内存缓冲；Base 页面隐藏分片行，读取索引 Slot 时按索引重组完整媒体，显示空闲 Slot 数量，文本写入仅允许空 Slot 并禁止覆盖索引/分片/已有内容；清空普通 Slot 前需确认，清空索引 Slot 时确认框会说明并连同其所有分片 Slot 一起随机覆写（分片不能单独清空）；视频保存成功 Toast 告知实际占用 Slot 编号。
- Base 页面支持导入不超过单个 Slot 容量的文件并自动写入空闲 Slot：JPEG（魔数 `FF D8 FF`）经 `JpegSanitizer` 清洗后保存为 Photo，其他内容保存为 File（按原样加密，不保证清除文件内嵌元数据）；不保存原文件名/路径，也不写明文临时文件；读取流最多保留 `SlotBodySize` 字节，超限拒绝。导入源文件仍留在原位置，应用无法清除。
- 解锁 Base 后可直接在该 Base 内拍摄：锁定当前 Base，仅把当前空闲 Slot 传给 CameraActivity；照片可选空闲起始 Slot，视频限制在起始 Slot 起的连续空闲区，溢出选择器也只列出空闲 Slot；保存前重新检查空闲集合，单 Slot 使用 `SaveSlotIfFree`，分片媒体只使用仍为空的 Slot，空间不足/目标不再空闲则拒绝保存。已占用 Slot（含 Index/Shard）不会被自动拍摄覆盖。
- 导出 JPEG 前再次调用 `JpegSanitizer`；视频/文本导出经确认后写入 MediaStore（Pictures/ShotNoTrack、Movies/ShotNoTrack、Download/ShotNoTrack）。视频暂不支持应用内播放。

### 4.7 Android 平台与界面隐私控制

- **权限与组件**：仅相机与生物识别权限；通过 Manifest Merger `tools:node="remove"` 显式移除第三方框架合并的 `INTERNET` / `ACCESS_NETWORK_STATE` 权限，CI 用 `aapt2 dump permissions` 验证 APK 不含网络权限；`allowBackup=false`、`usesCleartextTraffic=false`、Activity 未导出；不请求存储/FGS 权限。
- **防截图保护（`FLAG_SECURE`）**：默认开启；开启时主界面、Base 页面、相机界面及相机确认/溢出对话框设置 Secure，避免截图/最近任务缩略图；视频/预览路径与相机 Activity 同样设置，Activity/Dialog 在创建与恢复时重新应用持久化偏好。该选项仅可在设置中（OOBE 不提供）通过随机位置点击验证修改：画布使用 CSPRNG 随机生成四个编号圆点，必须按 1→4 顺序点击，点错圆点或空白处立即重新生成全部位置并清零进度；每累计失败 5 次冻结 10 秒，累计失败达到 100 次后每满 5 次失败冻结 1 小时，冻结期间忽略点击并显示剩余时间，重新打开挑战仍保留剩余冻结时间；失败计数与冻结截止时间持久化，仅在挑战成功后清零。能够修改/删除本机应用数据或调整系统时钟的同用户/高权限攻击者可绕过冻结，该机制仅提高反复盲试成本。关闭后清除当前与后续 Activity/Dialog 的 `FLAG_SECURE`。
- **无障碍屏蔽**：默认对 DecorView/content 设置 `NoHideDescendants`，覆盖主界面、Base 页面、拍摄界面和相机对话框；OOBE 始终允许无障碍访问，方便屏幕阅读器用户取消；设置中可关闭。属于 Android 标准机制上的 best-effort，系统 IME、系统权限/安装器/导出界面、Toast、Root/特权或屏幕录制工具不在控制范围内。
- **防点击劫持（tapjacking）**：默认开启（文件 `tapjacking_protection.txt`，缺省为真）。对主界面、Base 页面、拍摄界面、OOBE 和相机确认/溢出对话框的 DecorView/content 设置 `FilterTouchesWhenObscured = true`（Java `setFilterTouchesWhenObscured(true)`），被其他应用悬浮窗/遮挡窗口覆盖时丢弃触摸事件；可在 OOBE 或设置中关闭，关闭后设为 `false` 恢复系统默认行为。属于 best-effort 触摸过滤，不隐藏其他应用悬浮窗，也不改变系统 IME/可信无障碍窗口等平台可信窗口的处理。
- **恢复密钥与密码**：恢复密钥只显示一次，无剪贴板复制按钮且不写入系统剪贴板；恢复码输入框掩码；创建/激活后清除密码；显式锁定后释放内存中的头密钥；Base 页面清空/销毁时清空解密预览、文本输入与状态；安全键盘可选，密码尽量保存在 pinned 缓冲并支持 `ZeroMemory`。
- **错误与日志**：UI 失败消息使用固定本地化文案，不拼接原始异常细节；详细异常、事件、路径日志仅 Debug 构建输出，Release 只输出通用消息。
- **外部链接**：浏览器仅允许 HTTPS、`github.com`、路径前缀 `/WinFunan/ShotNoTrack/`，并检查可解析 Activity。
- **Screen-off receiver**：Android 13+ 使用 `NotExported`；Android <13 依赖受保护系统广播 `ACTION_SCREEN_OFF`，普通第三方应用无法伪造；状态转换幂等。
- **OOBE**：必须阅读并勾选隐私政策；顶部显示醒目合法使用警告；默认勾选推荐启用 Android Keystore（可用设备），并默认开启无障碍屏蔽和防点击劫持；同意隐私政策前开始按钮禁用。

### 4.8 Windows 桌面端与 MSIX

- **复用与隔离**：Windows 宿主 `ShotNoTrack.Desktop/` 复用同一 `ShotNoTrack.Core` 与共享 Avalonia UI；Android 专属功能通过 `PlatformServices` 能力标记在桌面隐藏，平台胶水仅放在桌面工程中。
- **无网络能力**：MSIX 清单通过 XML 解析与 allowlist 校验，必须且只能声明 `runFullTrust`；打包脚本与 Windows CI 同时检查清单和包内容，任何其他能力（包括所有网络能力）都会被拒绝。业务代码不调用网络（隐私政策外链仅通过系统默认浏览器打开白名单 GitHub URL）。`runFullTrust` 应用具有当前用户权限，无网络 capability 只是清单声明而非强制网络隔离边界，也不等于操作系统防火墙或 AppContainer 沙箱。
- **窗口捕获排除**：默认开启；主窗口、Base 操作窗口与相机窗口在首次显示前（句柄可用时）调用 `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`（Windows 10 2004+），失败时回退 `WDA_MONITOR`；若显示前句柄不可用，则延后到首帧呈现后应用，避免在首次合成中途修改 affinity 造成 Windows 11 输入命中延迟（需移动窗口才响应）或系统强调色边框残留。Windows 11 22000+ 将 `DWMWA_BORDER_COLOR` 设为 `DWMWA_COLOR_NONE` 抑制强调色边框；窗口打开后由 UI 线程主动激活；固定尺寸窗口按所属屏幕工作区/DPI 缩放收敛，避免标题栏越出屏幕。该设置仅可在设置中（OOBE 不提供）通过同一套四目标随机位置点击验证修改；关闭后对已跟踪窗口应用 `WDA_NONE`，后续窗口读取偏好，从而允许截图/录屏。共享随机位置控件自绘且使用 CSPRNG 生成位置，要求 1→4 顺序点击，点错/空白即全量重置位置，以提高固定坐标盲选输入注入成本；每累计失败 5 次冻结 10 秒，累计失败达到 100 次后每满 5 次失败冻结 1 小时，冻结期间忽略点击并显示剩余时间，重新打开挑战仍保留剩余冻结时间，失败计数与冻结截止时间本地持久化且仅在挑战成功后清零。受系统版本/采集驱动/远程桌面/虚拟机影响，捕获排除仍属 best-effort，不保证阻止截图/录屏。
- **文件导入/导出**：导入使用系统文件选择器并仅在内存中读取（限制为单 Slot 容量，读到内存后清零临时 MemoryStream 缓冲；不保存原文件名/路径、不写明文临时文件）；JPEG 在导入和导出前均调用 `JpegSanitizer`；导出使用系统保存对话框，明文导出后不再受 vault 保护。导出写入/flush 失败时仅在目标文件是本次新建（原不存在）时才删除它，若覆盖已有文件失败则保留目标而不误删用户旧文件。
- **容器位置与位置持久化**：Windows 桌面版支持在 OOBE、锁定页和设置中选择任意文件夹和自定义文件名作为容器位置（默认文件名 `vault.sntw`；允许其他文件名及扩展名，非 `.sntw` 扩展名可用但界面提示不推荐）；默认位置仍为 `%LOCALAPPDATA%\ShotNoTrack\vault.sntw`。持久化模式下完整容器路径（含自定义文件名）写入 `%LOCALAPPDATA%\ShotNoTrack\vault_location.txt`（默认路径不写覆盖文件）。用户可启用“不持久化记录容器位置”：此时只保存布尔开关 `vault_location_ephemeral.txt`，`vault_location.txt` 会先随机覆写再删除，每次启动必须重新选择容器位置；当前会话的路径仅保存在内存中。容器位置选择使用应用内文件夹/文件名选择器，不调用 Windows Shell/Common Item Dialog，因此不会写入 `ComDlg32\LastVisitedPidlMRU`/`OpenSavePidlMRU` 等 Shell 最近位置历史，选择器本身也不保存上次位置、不写日志或临时记录。偏好设置与可选 `auto_unlock.key` 仍固定在 `%LOCALAPPDATA%\ShotNoTrack\`，不会随容器目录移动，也不会把自定义容器路径写入这些 sidecar 文件；CNG 包装数据内联在 `.sntw` 容器头中并随容器移动。切换容器位置会先释放当前已解锁会话；旧位置文件不删除，新位置需重新解锁或创建 Vault。残余风险：不持久化模式下“不保存位置”这一布尔设置仍会落盘（但不含路径）；路径文件删除/覆写为 best-effort，NTFS 日志/快照/备份仍可能保留旧路径；UI 在会话内仍显示当前容器路径（含自定义文件名）；Windows/Microsoft 组件（Defender、搜索索引、备份、系统遥测等）可能在应用控制之外记录文件活动；恢复密钥与单 Vault 固定密钥名的既有限制仍适用。
- **Windows 摄像头（MIT 第三方组件）**：桌面相机窗口使用 vendored MIT `secile/UsbCamera.cs`（DirectShow 捕获，原始 RGB24 帧）和 MIT `secile/MotionJPEGWriter` 的 `AviWriter/RiffFile`；JPEG 编码使用 MIT SkiaSharp。照片入库前经 `JpegSanitizer` 清洗，视频每帧编码后同样先经 `JpegSanitizer` 清洗再写入 AVI。视频为无声 MJPEG AVI，全程保存在内存（`NonClosingMemoryStream`，不写明文临时视频文件），受所选 Slot 预算与 64 MiB 上限约束，达到预算自动停止；导出时检测 `RIFF....AVI ` 并自动使用 `.avi`。相机窗口支持在解锁 Base 时仅列出空闲 Slot、主界面/Base 保存前仍由共享 ViewModel 复核空闲 Slot；窗口使用捕获排除并在 Danger Mode 失焦时取消关闭。桌面端不请求音频，也不提供 H.264/MP4 编码（后续可选接入 Media Foundation/Vortice）；DirectShow/UVC 摄像头可见性受设备驱动与 Windows 相机隐私设置约束。应用层对相机上报尺寸/帧长做边界校验（160×120 至 3840×2160，使用 checked/64 位计算）并拒绝异常 BufferLen；vendored UsbCamera 增加帧尺寸/stride 上限、`BufferCB` 长度校验，以及 `AM_MEDIA_TYPE`/capability 缓冲 try/finally 与按 `cbFormat` 释放的本地加固补丁（仍保持 MIT 许可，非完全等同上游原样拷贝）。画面帧缓冲、Skia 编码缓冲与 AVI 缓冲在返回后由调用方/相机窗口清零；vendored UsbCamera 内部最近一帧 managed buffer 及 DirectShow 驱动缓冲无法由本应用彻底清零。
- **Danger Mode / 关闭**：桌面版新增主界面与 Base 操作窗口中的“应急退出（危险模式）”按钮（仅桌面且危险模式开启时显示），调用 `PlatformServices.DangerStressTrigger.Trigger()`；清理顺序为清除头密钥缓存、释放并 Dispose 主/Base ViewModel（关闭 vault 句柄并清零 pinned 缓冲）、关闭窗口、请求 Avalonia lifetime 关闭，随后短暂宽限后调用 `Environment.Exit(0)` 强制终止进程，避免依赖 GC 回收不可变恢复密钥字符串或残留帧/AVI 缓冲。关闭主窗口正常释放 Vault、Base 会话与解密界面；窗口失焦时在 Danger Mode 下吊销头密钥认证缓存。桌面版危险模式新增可选的“操作 Base 时必须按住 F8”子选项（持久化偏好 `danger_pc_hold_key.txt`，默认关闭）：Base 窗口打开时内容默认禁用；Base 窗口的隧道 KeyDown 处理在按住 F8 时启用操作，KeyUp、窗口失焦（例如 Alt+Tab、系统文件/相机对话框）或未按住 F8 就关闭窗口会触发同一 `DangerStressTrigger` 强制退出路径；按住 F8 关闭窗口则执行普通清理。该保护是应用级键盘/焦点断联开关，不是物理按键验证；恶意同用户进程注入输入、屏蔽事件或阻止进程退出不在防护范围内，且按键固定为 F8。桌面版仍未接入息屏/锁屏/系统挂起监听或强晃动，Android 式强晃动/多点触控按住使能选项在桌面隐藏。启动时使用命名互斥锁 `Local\ShotNoTrack_Desktop_Singleton` 防止同用户会话并发实例同时写入当前容器文件（默认 `vault.sntw`，其头部包含内联 CNG 包装槽），第二个实例会提示并退出；自检命令不占用 GUI 单实例锁。
- **平台密钥保护（Windows CNG/TPM，Windows Hello 门控）**：`WindowsCngHeaderKeyProtector` 实现 `IVaultHeaderKeyProtector` 与 `IHeaderKeyProtectorInfo`。生产路径**仅允许** `Microsoft Platform Crypto Provider`（TPM）：创建不可导出、`Key Usage=Decrypt`、`Export Policy=0` 的 RSA-2048 持久密钥（固定密钥名 `ShotNoTrack_VaultHeader_v4`），不会静默回退到 `Microsoft Software Key Storage Provider`；TPM 不可用或 TPM key 创建失败时 fail-closed 并继续使用恢复密钥。每次 wrap/unwrap 前在 UI 线程通过 WinRT `UserConsentVerifierInterop.RequestVerificationForWindowAsync(activeHwnd, …)` 请求 Windows Hello 验证；未配置、不可用、取消或失败时 wrap 抛 `OperationCanceledException`，unwrap 返回 null，均回退恢复密钥。设置页提供默认关闭并持久化的兼容选项（`cng_no_presence_compat.txt`），允许用户在 Hello 无法配置的环境（例如账户未设置密码）显式绕过 Windows Hello 用户在场提示；该选项仍仅允许 TPM Platform Crypto Provider，不会启用软件 KSP，但界面会持续显示风险警告：应用级用户在场门控此后仅依赖用户主动选择开启。OOBE 不提供且不会自动开启该兼容模式。包装使用 RSA-OAEP-SHA256 加密 44 字节明文（载荷版本 + provider id + 10 字节随机令牌 + 32 字节 Vault 头密钥）。`.sntw` 容器头部的 268 字节内联 CNG 槽保存版本 1 + provider 1 + 令牌 10 + RSA-2048 OAEP 密文 256，不生成外部 `vault_header.cngwrap` 文件，也不再需要单独的包装文件 ACL。解包时要求内联槽 provider 在允许集合内、OAEP 解密成功，并逐一验证解密后的版本、provider 与令牌和槽元数据一致后才释放头密钥；篡改 provider/版本/令牌/密文均被拒绝。UI 状态显示实际 provider（硬件支持/软件回退）；软件 KSP 仅保留给隔离的 `--self-test-cng` 诊断构造（`requireUserPresence:false, allowSoftwareFallback:true`），不进入生产 UI。创建失败时会尝试 `NCryptDeleteKey` 清理未完成/孤儿 key 对象；关闭保护时用随机字节覆盖内联 CNG 槽并尽力删除两个 provider 的 CNG 密钥，重建 Vault 时删除旧 CNG 密钥，新容器从随机槽开始。**残余限制**：Windows Hello 门控属于应用级用户存在验证，不等同于 TPM/KSP 对每次密钥操作的强制跨进程授权，同用户恶意进程仍可能直接调用 CNG 密钥接口；内联 CNG 槽写入仍不是 WAL 事务；CNG 密钥名与槽仍为单 Vault 固定设计（复制 `.sntw` 到其他机器仍因 TPM 密钥本机绑定而需要使用恢复密钥）。可选的便捷自动解锁（本地密钥）与 CNG 互斥，仍是明确安全妥协。
- **Windows 容器格式（`.sntw`）与统一交换格式**：Windows 桌面端创建默认文件名为 `vault.sntw` 的 `.sntw` 容器（可自定义文件名和扩展名；非 `.sntw` 扩展名可用但不推荐，Android 保持 `vault.snt` v4）。二者使用相同的 512 字节随机外观头封装及相同的 journal/Base/Slot 几何，但 `.sntw` 将封装内部重新排布为：恢复密钥包装 76 字节 + 加密 manifest 92 字节 + 自动解锁包装 76 字节 + 内联 CNG 槽 268 字节 = 512 字节。CNG 私钥本身从不写入容器，容器只保存其 RSA-OAEP 包装后的头密钥与元数据。Core 在成功认证 manifest 后自动识别封装 profile；`Vault.ReadKeystoreWrap(path, profile)` 与实例 `ReadKeystoreWrap()` 会按 profile 读取。标准 `.snt` 布局与现有测试保持不变。跨平台的 `.sntex` 整 Vault 交换格式已实现 Core API 与共享 UI 导入/导出界面（见 [SNTEX.md](SNTEX.md)）；`.snt` 与 `.sntw` 仍作为 Android/Windows 平台原生容器并存，跨平台交换使用 `.sntex`。

### 4.9 构建、供应链与测试

- **工作流权限拆分**：Android CI `build` 仅 `contents: read`，`attest` 仅在非 PR 事件授予 `id-token: write`/`attestations: write` 与 `actions: read`；Windows CI 普通 `build` 仅有 `contents: read` 且不读取签名 Secrets；两个普通 CI 工作流都不发布 Release。唯一发布入口 `.github/workflows/release.yml` 仅允许从 `refs/heads/main` 手动派发唯一 `release_tag`，最终 `release` job 经受保护的 `release` GitHub Environment 审批后才获得 `contents: write` 与 `actions: read`；Android 签名 Secrets 只在该 workflow 的 Android 构建 job 中读取；非 main 派发或重复 tag/release 会在校验阶段被拒绝。
- **签名与发布**：Android keystore 在发布 workflow 中从 Secrets 解码、`chmod 600`，结束时删除；签名 APK 用 `apksigner verify --print-certs` 校验并生成 Android Artifact Attestation。统一发布同时构建并验证 Windows InnoSetup 安装包；最终 `release` job 在一个 `gh release create` 调用中把 Android 签名 APK、Windows InnoSetup 安装包与 `SHA256SUMS` 一起附加到同一 Draft Release（同一 tag/同一 release，适配不可变发布，避免发布后补传资产）。草稿说明包含 APK 与安装包 SHA-256、Android 签名证书 SHA-256、提交/运行链接与双端截图，并明确 Windows InnoSetup 当前未进行 Authenticode 签名且无 SLSA Attestation；Windows MSIX 保持普通 CI 的未签名本地/验证 artifact（附带 `SelfSignAndInstallMsix.bat`），不参与统一发布，也不需要 `WINDOWS_MSIX_*` Secrets。MSIX/InnoSetup 许可证目录包含 `licenses/SOURCE-OFFER.txt` 对应源码提供说明。
- **打包与时间戳校验**：MSIX 打包脚本与 Windows CI 使用 XML namespace 解析 `AppxManifest.xml`，能力 allowlist 只允许且必须包含一个 `runFullTrust`；默认时间戳 URL 改为 `https://timestamp.digicert.com`，脚本和独立签名脚本拒绝任何非 `https://` 时间戳 URL。
- **供应链**：第三方 Action 按完整 commit SHA 固定并附版本注释；`.github/dependabot.yml` 每周检查 GitHub Actions（含固定 SHA 更新）与 NuGet 依赖；Dependabot alerts 与 automated security fixes 已启用。
- **Attestation**：仅 Debug/Release **Android APK** 生成 GitHub Artifact Attestation（SLSA build provenance），可用 `gh attestation verify <apk> -R WinFunan/ShotNoTrack` 验证；它证明来源与构建链，不替代 Android APK 签名校验。**Windows InnoSetup 安装包与 Windows MSIX 当前均不生成 SLSA Artifact Attestation**，文档与发布说明不得暗示它们具有 attestation。
- **测试**：Core xUnit 集成/故障注入/确定性模糊测试（manifest、恢复码、随机/变异容器、分片索引、JPEG 清洗器；`SHOTNOTRACK_FUZZ_SCALE` 可放大）；每周模拟器冒烟测试在 API 29 x86_64 模拟器验证 OOBE 合法警告/隐私门禁/布局折叠展开，并在宿主机运行 10 倍 fuzz；无资产上传、只读权限。
- **漏洞报告**：见 [SECURITY.md](SECURITY.md)；私密漏洞报告已启用。

---

## 5. 已知限制与残余风险

1. **不是取证级“无迹可寻”。** 单文件能消除“哪个 Base 被写过”的 inode 级信号，但 ctime 仍记录写入时间；块级前后镜像仍可定位变化区域；APFS/Btrfs/ZFS 快照、NTFS USN、闪存 FTL 都可能保留旧数据。
2. **闪存上无法安全删除。** 覆写 Slot 只在逻辑上删除旧数据；物理旧块可能残留。清空索引 Slot 会先清分片、最后清索引，每个 Slot 各自走 WAL，但整组不是单个事务；中途断电后索引仍可用于重试清空剩余分片。
3. **相机支持单张 JPEG 与无声视频，临时文件与多 Slot 写入存在边界。** 照片经 CameraX 直接进入内存；视频经 CameraX `Recorder` 写入应用私有 cache 临时 MP4。应用启动时同步清扫残留 `snt-rec-*.mp4`；正常停止/丢弃在 Finalize 后关闭 Recorder 再读取/覆写/删除；`OnDestroy` 保留 Finalize 处理并带 2 秒兜底；Danger Mode 退出以清理完成为条件，仅保留 30 秒安全阀。安全阀、强杀或清理失败时依赖下次启动清扫；闪存 FTL/文件系统日志仍可能保留旧块。视频无音频；应用内视频播放、连拍、缩略图缓存、前后台切换清屏仍是待办。分片媒体各 Slot 写入分别走 WAL，但“索引 + 分片”不是单个事务；录制确认和最大 Slot 数限制只能限定单次录制可覆盖的连续范围；未解锁 Base 时无法提前判断范围中已有数据，需用户确认可覆盖。CameraX 与系统相机栈仍可能留下临时缓冲/日志；MP4 容器元数据（`moov/mvhd/udta` 等）尚未清洗。Android 另支持纯录音（单声道 AAC `.m4a`）：录音期间在应用私有 cache 写入 `snt-audio-*.m4a`，停止后读取到内存并尽力覆写/删除临时文件再交接，离开或暂停录音页会取消并清理，应用启动时同步清扫 `snt-rec-*.mp4` 与 `snt-audio-*.m4a`；录音无应用内播放、M4A 容器元数据尚未清洗，真实设备麦克风/MediaRecorder 行为仍需验证，Windows 桌面版暂未提供录音。
3a. **手动照片模糊是辅助功能，不是自动匿名。** 共享界面允许用户在已解密照片上拖动一个或多个矩形，仅在这些区域执行内存中的 SkiaSharp 高斯模糊；原始加密 Slot 保持不变。用户可导出模糊 JPEG，或在空闲 Slot 中另存为新的加密照片副本。模糊后的 JPEG 会再次经过 `JpegSanitizer`；中间缓冲尽量清零，但 SkiaSharp 原生分配与托管预览位图无法保证完全擦除。人工框选可能漏掉人脸或其他可识别细节，模糊处理本身也不提供密码学匿名；分享前请自行检查结果。本功能不包含自动人脸检测，也不引入网络或 ML SDK。
4. **封面流量仍是基础形态。** 默认息屏随机改写 Slot 元数据随机填充区、Journal 区域（以及加密 BaseHeader 之外的布局）并混淆 mtime；不写入假 Slot 记录，也无法掩盖真实 Slot body 的块级变化。完整使用仍需 cover write、排除备份/索引/快照、避免日志与临时文件。
5. **断电恢复依赖底层 `fsync` 与存储设备行为。** WAL 非多副本/校验文件系统，无法防御闪存固件忽略 flush、存储介质/文件系统损坏或恶意篡改；空闲 Journal 与随机字节不可区分。
6. **ML-KEM 使用 BouncyCastle 托管实现。** 为了 Android 可用；生产前需要审计实现、常量时间属性与性能。
7. **Argon2id 参数公开且偏保守；全局增强仅创建时可选。** 标准为 m=32 MiB, t=3, p=4；增强为 m=64 MiB, t=4, p=4（同样遵循参数公开原则）。增强会提高解锁/创建时间与内存占用，低性能设备上可能明显变慢；设备级自动基准测试仍为后续工作。需要额外因子时用独立 keyfile/pepper。
8. **应用层威胁模型。** 主要对抗“拿到设备但没有密码/只能看文件”的对手；不承诺对抗镜像存储、录屏、键盘记录或强制交出所有密码的对手。
9. **v4 隐藏固定结构与布局，但仍存在侧信道。** 文件大小、写入时机、mtime/ctime、文件系统日志、快照与块级变化仍可能泄露活动模式；哈希/长度/布局值不再明文出现；弱 Base 密码在获得 HK（恢复密钥/Keystore 授权）后仍可离线尝试。
10. **v4 不兼容旧开发版 Vault。** v1/v2/v3 及引入逻辑 Slot 映射前的旧 v4 开发版文件无法打开，需要删除后重建。
11. **恢复密钥必须由用户外部保存。** 应用不以明文保存恢复密钥；若 Keystore 失效且用户丢失恢复密钥，Vault 头及所有 Base 定位信息无法恢复。未开启 Keystore 时每次新进程启动需输入恢复密钥；开启后同进程 15 分钟内免重复认证。
12. **时间戳混淆是 best-effort，不能隐藏全部元数据。** Android/manifest 模式（flags bit 0 默认开启）只在写入/激活/恢复/封面流量后随机化 mtime。Windows 桌面版设置（默认启用，`pc_randomize_container_dates.txt`）使用 `VaultFileTimestampObfuscation.AllTimestamps`，在容器操作后把创建时间、最后修改时间、最后访问时间以及（Windows 支持时通过 `SetFileInformationByHandle`）变更时间随机化为过去 2–365 天内的不同时间；关闭后跳过时间戳修改。部分文件系统、同步盘或备份工具可能拒绝或覆盖这些时间；目录时间、文件系统日志/USN、快照、备份、块级变化与文件大小仍可见，随机时间可能不符合单调/常规顺序，也不能保证早于实际时间线。
13. **安全内存只能缩短/减少暴露，不等于抗内存取证。** 长期密钥、密码与恢复密钥优先使用 pinned buffer 并在 Clear/Dispose 时 `ZeroMemory`；Core/UI 避免把密码作为不可变 `string`，提供 span 重载，安全键盘写入 pinned 字符缓冲。仍存在的限制：
    - 未开启安全键盘时系统 IME/TextBox 仍临时持有框架 `string`；一次性恢复密钥显示也产生 `string`（已移除剪贴板复制）；Base 页面清空会丢弃解密预览/文本，但托管字符串可能留在 GC 堆；
    - Argon2id/Konscious、BouncyCastle ML-KEM 内部工作区、JNI/Keystore 桥接、GC 转储、swap 或 root 内存读取可能留下副本；`VaultSession.Dispose` 反射清零固定版本 BouncyCastle 2.7.0 私钥对象的部分字段，但不能保证所有临时数组；
    - pinned buffer 不是 `mlock`/不可换出保证，不防御 root/内存取证；
    - 密码缓冲容量 1024 字符、恢复码输入 512 字符，超出部分不进入缓冲（密码截断，恢复码可能格式错误）。
14. **15 分钟缓存与 Android 10 认证窗口不是逐操作认证。** 认证成功后同进程 15 分钟内复用头密钥缓存；Android 10 使用 30 秒有效期 Keystore 密钥，Android 11+ 使用按次 CryptoObject 绑定；已解锁进程或时间窗口被控制的设备不保证每次操作重新认证。
15. **Keystore/CNG 包装槽更新不是 WAL 事务。** 启用/关闭/升级 Android Keystore 时直接覆写 60 字节 Keystore wrap slot 并 `Flush(true)`；Windows CNG 保护启用/关闭时覆写 `.sntw` 中 268 字节内联 CNG 槽并 `Flush(true)`。写入途中断电可能撕裂，导致平台密钥解包失败并回退恢复密钥（恢复密钥包装槽不受影响）；若同时丢失恢复密钥，Vault 头无法恢复。
16. **当前是固定单 Vault 设计。** Android 使用单个 `vault.snt`、固定 Keystore alias `shotnotrack_vault_header_v4` 和简易模式独立别名 `shotnotrack_simple_buffer_v1`；Windows 使用单个容器文件（默认 `vault.sntw`，文件名可自定义）以及固定 CNG 密钥名 `ShotNoTrack_VaultHeader_v4` 和简易模式独立密钥名 `ShotNoTrack_SimpleBuffer_v1`。未来多 Vault 需按 Vault 派生独立 alias/密钥名和删除/检测逻辑；跨平台整 Vault 交换由 `.sntex` 承担（Core API 与共享 UI 导入/导出界面均已实现），`.snt`/`.sntw` 原生容器继续并存。
17. **Android Keystore 平台胶水仍缺少仪器测试。** StrongBox 回退、Android 10/11+ 分支、认证取消/失败、密钥失效删除、Android 10→11+ 旧时间绑定 key 检测与自动升级/回退、销毁/超时取消等待、Back 拦截恢复密钥对话框等依赖编译检查和人工验证；后续需 Android instrumentation tests / 平台服务软件 double。
18. **便捷自动解锁是明确的安全妥协。** 开启后 `auto_unlock.key` 与 Auto-unlock wrap 可绕过恢复密钥解锁头密钥；任何能读取应用私有数据或控制设备的对手等同获得头部访问权。不替代 Base 密码；卸载/清数据丢失本地密钥时只能用外部恢复密钥兜底；Danger Mode 缓存吊销无法阻止便捷自动解锁（用户确认后自担风险）；与 Keystore 互斥。
19. **无障碍屏蔽是 Android 标准机制上的 best-effort 防护，不是强制隔离。** 开启屏蔽后设置页对无障碍服务同样不可读，只能由视力正常用户点击关闭或在 OOBE 取消；系统 IME、系统权限/安装器/导出界面、Toast、Root/特权或屏幕录制工具不在控制范围，应用内敏感输入建议同时启用安全键盘。
20. **合法使用警告是展示型提示。** OOBE 顶部警告用于提醒用户遵守所在地区法律法规，当前不是强制勾选确认门禁，也不构成法律合规保证。
21. **Windows 桌面端当前范围与限制。** 已实现 Windows Hello 门控的 TPM-only CNG 头密钥保护（包装数据内联在 `.sntw` CNG 槽）、单实例互斥锁、主界面/Base 危险模式应急退出（清理后强制退出进程）、可选的桌面“操作 Base 时必须按住 F8”断联子选项（松开/失焦/未按住关闭窗口触发强制退出；仅应用级键盘/焦点门控，固定 F8，不做物理按键验证，也不防御恶意同用户进程输入注入、事件屏蔽或阻止退出）、逐帧 JPEG 清洗与相机输入尺寸/帧长边界校验；仍未接入息屏/锁屏/系统挂起自动退出与强晃动应激；窗口捕获排除为 best-effort；MSIX `runFullTrust` 不是沙箱，无网络 capability 仅为清单声明，且 Windows MSIX 不生成 SLSA Artifact Attestation。Windows 摄像头基于 vendored MIT DirectShow 组件（UVC/DirectShow 设备；仅 Media Foundation 的内置摄像头可能不可见），视频为无声 MJPEG AVI 且上限 64 MiB，无 H.264/MP4/音频；硬件拍摄路径、摄像头驱动/系统相机栈和 vendored 帧缓冲仍可能留下日志/缓冲残留；摄像头访问受 Windows 隐私设置约束；vendored UsbCamera 已做本地边界/释放加固但仍未在物理摄像头硬件上完成本环境验证。Windows CNG/TPM 保护已实现但仍存在残余风险：Windows Hello 门控属于应用级用户存在验证，不是 TPM/KSP 对每次密钥操作的强制跨进程授权，同用户恶意进程仍可能直接调用 CNG 密钥接口；TPM 不可用或 key 创建失败时 fail-closed 并回退恢复密钥（不再静默回退软件 KSP，软件回退仅用于隔离自检构造）；CNG 包装数据已内联在 `.sntw` 头部的 CNG 槽中，但 TPM 密钥与本机绑定，复制 `.sntw` 到其他机器或密钥失效时仍只能使用恢复密钥；RSA-2048/OAEP-SHA256 与 CNG 互操作尚未经过独立审计；固定单 Vault 使用固定 CNG 密钥名与内联槽；CNG 槽写入非 WAL 事务；危险模式强制退出只保证进程终止，不保证操作系统/固件缓存中的副本被物理擦除。默认 `vault.sntw`/配置/可选 `auto_unlock.key` 位于 `%LOCALAPPDATA%\ShotNoTrack\`（CNG 包装数据在 `vault.sntw` 内），卸载 MSIX 不保证删除；便捷自动解锁同 Android 一样是可绕过恢复密钥的本地安全妥协；详见 [WINDOWS.md](WINDOWS.md)。

---

## 6. 后续路线与技术设计

### 已完成的核心里程碑

- [x] 全托管 ML-KEM-768（默认）与创建时全局可选 ML-KEM-1024（BouncyCastle）替换 RSA
- [x] Vault 全局可配置 Argon2id 增强（默认标准 32 MiB/3/4；创建时可选增强 64 MiB/4/4；由 `.sntex` Inner v2 携带）
- [x] Android CameraX 照片/无声视频采集；JPEG 元数据脱敏（拍摄 + 导出）
- [x] 可配置 Base 数量/每 Base Slot 数/Slot 容量（v4 加密清单、随机默认范围与越界警告）
- [x] v4 随机外观头封装：恢复密钥 + 可选 Android Keystore 绑定 + 自动升级；加密 manifest/WAL/BaseHeader
- [x] 逻辑 Slot 与物理 Slot 分离（每 Base 加密排列映射；当前为静态排列）
- [x] 媒体分片与加密索引（非连续 Shard Slot、溢出选择器、导出）
- [x] 加密 WAL、原子创建与故障注入/集成/确定性模糊测试
- [x] 息屏基础封面流量与自动 mtime 混淆
- [x] 安全内存（pinned buffer、`ZeroMemory`、span API、安全键盘）
- [x] OOBE 合法使用警告/Keystore 推荐/无障碍屏蔽；Danger Mode 应激退出与最近任务移除
- [x] 每周模拟器冒烟测试、Android APK Artifact Attestation、Action SHA 固定与 Dependabot

### 后续方向

- [x] 简易模式首版（仅 OOBE 选择；4 Base 上层封装、拍摄缓冲 Base、三个总空间预设、隐藏附加相册与跨 Base 转存；真实平台密钥硬件/Android 验证仍待补，见下文）
- [ ] KeySlot 重构与槽级隐写（见下文）
- [ ] 单容器内日志结构随机放置 + 加密索引，降低块级定位
- [ ] 完整 cover traffic（假 Slot 写入/日志结构布局）、备份与索引排除
- [ ] 屏幕遮罩、后台切换清屏、进一步减少系统/应用日志与临时文件
- [ ] Android instrumentation tests（Keystore/BiometricPrompt、Activity/UI、多点触控按住使能、临时文件时序）
- [ ] 视频流式 AEAD 落地（减少明文临时文件生命周期）与 MP4 元数据清洗
- [ ] Argon2id 设备自适应参数基准测试（标准/增强可配置预设已实现）

#### 悬浮窗拍摄（前台服务）

- [ ] 使用 `foregroundServiceType="camera"` 的前台服务承载 CameraX，悬浮窗显示预览/快门
- [ ] 权限与合规：`FOREGROUND_SERVICE_CAMERA`、`POST_NOTIFICATIONS`、`SYSTEM_ALERT_WINDOW`；仅从可见 Activity 启动
- [ ] Activity 结束后由 Service 继续持有相机与 vault；停止/关闭时移除悬浮窗与通知
- [ ] 验证 Android 15/16 的后台启动限制、FGS 通知、相机绿点/Privacy Dashboard、OEM 后台策略
- [ ] 定位为“不离开当前 App 的快捷拍摄”；不承诺绕过屏幕时间或隐藏相机使用痕迹

#### 简易模式（上层封装，仅 OOBE 选择）

> 以下为已实现的首版状态与剩余验证项。简易模式只在创建 Vault 的 OOBE 中选择；已有 Vault 不转换，高级模式保持不变；底层 Vault/Core 不记录“缓冲/主相册/附加相册”等角色，不修改容器格式。

- [x] **仅 OOBE 可选模式**：新建 Vault 时选择“简易模式”或“高级模式”；简易模式固定创建 4 个 Base，底层仍使用标准 v4 布局，不增加角色字段或明文元数据。当前会话中若缓冲密钥不可用，可手动切换到高级模式解锁。
- [x] **三个总空间预设**：按 Vault 总空间提供 3 个预设（约 1 GiB = 4 × 32 Slot × 8 MiB；约 2 GiB = 4 × 64 Slot × 8 MiB；约 3.75 GiB = 4 × 96 Slot × 10 MiB）；底层所有 Base 共享相同的 `SlotsPerBase`/`SlotBodySize`，因此每个 Base 等容量分配，不按角色改变容量。
- [x] **上层角色分配**：4 个 Base 中固定 1 个作为“拍摄缓冲”，剩余 3 个中随机指定 1 个为“主相册”（仅在首次创建时向用户说明，底层不感知角色），另外 2 个作为可选“附加相册”；随机化角色对应的 Base 索引。角色映射使用缓冲密码派生的 HKDF/AES-GCM 密钥加密后保存在应用私有目录；仅额外保存一个路径哈希标记用于判断当前容器是否属于简易模式，不写入 Vault 容器。残余风险：本地攻击者可观察到应用私有目录中存在简易模式元数据文件与路径标记，但无法直接读取角色映射或缓冲密码。
- [x] **缓冲 Base 密码托管**：创建时随机生成 32 字节缓冲 Base 密码，由独立平台密钥包装保存，不写明文或日志：Android 使用独立 Keystore 别名 `shotnotrack_simple_buffer_v1`（沿用每用户认证/BiometricPrompt 路径），Windows 使用独立 CNG 密钥名 `ShotNoTrack_SimpleBuffer_v1`（TPM-only、Windows Hello 门控、不静默降级软件 KSP）。平台安全存储不可用时禁用简易模式创建；只把已解锁会话保留在内存，并在锁屏/息屏维护、退出、切换相册或进入 Danger Mode 清理时释放。平台密钥丢失时缓冲内容不可恢复；主相册/附加相册仍由各自密码与恢复密钥流程保护，创建确认页已作简短提示。真实 Android Keystore 与 Windows TPM/Hello 硬件路径仍待真机验证。
- [x] **主相机强制写入缓冲**：简易模式主相机隐藏 Base/Slot 选择器，只允许选择缓冲 Base 当前最长连续空闲段并写入缓冲；拍摄前预检照片/分片视频容量，剩余低位时提醒尽快转存或删除，缓冲满时阻止继续拍摄；写入前再次在锁内确认目标 Slot 为空，绝不自动覆盖已有内容；删除需二次确认并走 `ClearSlot` 安全清空/覆写流程。打开相册后仍复用现有相册操作页，但标题/副标题/初始状态使用“主相册/附加相册”封装文案。
- [x] **跨 Base 转存**：Core 新增与角色无关的 `VaultTransfer.CopySlot/MoveSlot`，覆盖单 Slot 与分片媒体（Index + 全部分片），由目标 Base 空闲 Slot 分配；先写入并校验目标元数据成功后再清空缓冲源 Slot/媒体组；失败或崩溃时最多留下重复副本而不能先清源丢数据；不承诺跨 Slot 原子事务，明文缓冲在内存使用后清零，不写临时文件。已增加 Core 转存单元测试。
- [x] **附加相册需密码探测识别**：两个附加相册在创建时可选启用并分别设置独立密码；主界面不显示名称、数量、存在性或启用状态。简易模式提供统一的“识别并打开附加相册”入口，非空密码会按固定顺序尝试两个候选 Base，错误/空密码与未启用状态均返回相同的通用失败提示，不泄露 Base 索引或是否存在。底层仍保留 4 个 Base，不能把 UI 层隐藏描述为密码学隐藏。
- [x] **不记录、不探测附加相册启用状态（消除存在性泄露）**：OOBE 可按需为两个附加位置设置密码并激活，但加密角色元数据只保存随机角色映射与路径哈希（当前 schema v3），不保存任何启用/占用标记；读取旧 v1/v2 元数据时忽略旧占用字节；进入简易模式前会强制将旧元数据迁移重写并校验为 v3，迁移或校验失败时 fail-closed（不进入简易模式，可重试），不会用旧元数据继续运行。探测打开、转存目标探测与密码冲突检查均对候选 Base 走相同流程和通用失败提示，不读取占用状态。此前“按密码查找已有相册，未匹配后新建”的流程会通过成功/无空位提示或元数据间接暴露存在性，已移除。附加位置不会显示在主页；不掌握其密码时无法通过应用界面判断某个位置是否已有相册（Core 中未激活 Base 与未知密码的已激活 Base 都会执行相同的 KDF 并返回相同的解锁失败）。简易模式 Vault 仍禁止通过高级模式 `ActivateBase` 激活额外 Base，避免绕过上层流程；底层仍有 4 个 Base，UI 层隐藏不是密码学隐藏。
- [x] **固定位置重置/设置相册（无存在性泄露）**：简易模式主页提供“重置或设置相册密码”入口；弹窗始终固定列出主相册、附加相册 1、附加相册 2，绝不根据元数据增删选项或显示启用状态。用户必须显式选择目标、两次输入新密码并确认原有内容会被清空；新密码若可解锁其他相册则拒绝。确认后只对目标 Base 调用 `ActivateBase`，无论该位置此前是否已激活都走完全相同的路径：未激活位置由此创建，已激活位置的旧内容永久不可读；不读取或保存占用标记，不存在随占用状态变化的平台验证、提示或分支，成功消息一致。该操作为破坏性操作，无法恢复已有相册内容；代价是固定列表不揭示哪个附加位置已启用，用户需自行选择位置，若选错已启用的附加相册会清空该相册。真实平台密钥路径与 Android 真机/模拟器验证仍待完成。
- [ ] **剩余验证与完善**：真实 Android Keystore/BiometricPrompt 与 Windows TPM/Windows Hello 硬件路径的创建、解锁、取消、平台密钥失效验证；Android 模拟器/真机简易模式 UI 冒烟（主相机缓冲、转存、删除、隐藏附加相册探测、固定位置重置/设置相册、旧元数据迁移）；验证未启用/未知密码 Base 的探测开销与失败路径一致性、相册操作页更彻底的 Slot 术语封装以及缓冲满时的更进一步引导。

#### KeySlot 与槽级隐写（替代保留区方案）

> 以下为设计目标，尚未实现。当前实现仍是单 Base 密钥 + v4 加密头封装 + 槽记录格式。

**KeySlot**

- [ ] 每个 Base 固定 8 个彼此独立的 KeySlot，始终存在、等长、随机填充；使用与否/类型在字节层不可区分
- [ ] 每个 KeySlot 通过各自独立因子（口令/KDF 等）解出**同一个 Base master key**；Basic 只交付 master key，Credential 额外交付附加数据（可为诱饵）
- [ ] Basic/Credential 类型与标志放在 AEAD 密文内部，不设明文类型位；未使用与错误因子走同一失败路径
- [ ] 原设计中的 Base 密钥逻辑迁移为 Basic KeySlot；当前未发布版本无需兼容迁移
- [ ] KeySlot 容量由用户显式选择 **8 MiB / 16 MiB / 32 MiB**，**不提供默认值**；评估 8 × 容量 × Base 数的存储与初始化成本
- [ ] Credential 槽可携带隐写槽元数据（索引/长度/类型/派生 seed，不含密钥）、嵌套加密槽密钥与其他附加信息；超长附加信息放进嵌套槽
- [ ] 诱饵 Credential 槽内容自洽，可解锁到诱饵嵌套内容；不因大小/结构暴露真实与诱饵差异

**槽级隐写**

- [ ] 取消每 Base 32 MiB 保留隐藏区；隐写内容只放在普通 Data Slot 中
- [ ] 隐写槽**不使用 Base 公钥封装**；使用独立密钥做整槽 AEAD，无明文 magic/header/length；空槽与隐写槽字节层不可区分
- [ ] 隐写因子直接来自外部（用户输入、外部密钥、图片隐写等），不从 Base master key 派生；可选再用 Base master key 加密该因子（增加一层，不作为唯一因子）
- [ ] **隐写必须在拍摄完成后由用户手动指定**，不在拍摄前选择/预分配，避免 UI 与写入路径泄露意图
- [ ] 解锁 Credential 后只能识别隐写槽元数据（索引/长度等，不含密钥）；隐写槽密钥由外部因子 + Credential 元数据经 HKDF 等派生（双因子）
- [ ] 嵌套加密槽：Credential 携带嵌套槽密钥；限制最大深度、禁止循环、每层独立 AEAD key/nonce、固定大小
- [ ] 图片/外部载体只携带因子，不携带内容；评估载体重压缩/丢失、备份与可选 Shamir 分片
- [ ] 评估块级前后镜像、ctime、闪存残留、Credential 解锁后暴露元数据、胁迫场景；不把隐写当作核心推诿边界

---

## 7. 相关文档

- [README](README.md) — 项目定位、核心创新点、构建与使用入口
- [SECURITY.md](SECURITY.md) — 漏洞报告、支持范围与安全边界
- [PRIVACY.md](PRIVACY.md) — 隐私政策
- [WINDOWS.md](WINDOWS.md) — Windows 桌面端能力、MSIX 打包/签名、CNG/TPM 密钥保护与 Windows Hello 路线
- [LICENSING.md](LICENSING.md) / [NOTICE](NOTICE) — 分层许可、第三方组件与 LGPL/GPL Google Play 附加许可
