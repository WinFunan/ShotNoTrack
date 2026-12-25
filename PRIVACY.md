# Shot No Track 隐私政策

**简体中文** | [English](PRIVACY.en.md)

生效日期：2026 年 12 月 20 日

本政策适用于 Shot No Track Android 应用、Windows 桌面应用（MSIX 分发）及其源代码仓库（以下称“本应用”）。不同平台的功能与权限可能不同，下文会分别说明。

## 1. 我们收集什么

当前版本是本地优先的原型，不创建账户，不收集、不上传、不出售或共享您的个人信息，不包含广告或分析 SDK。

## 2. 相机与照片

Android 版仅在您主动发起拍摄时请求并使用相机权限。拍摄得到的 JPEG 在内存中加密后写入本应用私有目录中的 vault；本应用不会将照片上传到服务器，也不会自动写入系统相册。只有您在已解锁的 Base 操作页面主动点击“导出”时，解密后的内容才会写入系统相册（`Pictures/ShotNoTrack`）或下载目录（`Download/ShotNoTrack`）；导出的文件不再受 vault 保护。Windows 桌面版在您主动打开相机窗口时，会通过 Windows DirectShow/UVC 摄像头接口（MIT UsbCamera）访问摄像头并显示本地预览；照片经应用内 JPEG 编码与元数据清洗后加密写入 vault；视频逐帧同样清洗后录制为无声 MJPEG AVI 并仅保存在内存中（不写明文临时视频文件），达到 Slot 预算或 64 MiB 上限自动停止。桌面版也可通过系统文件选择器将您主动选择的文件在内存中读取（JPEG 会先清洗元数据）后加密写入 vault；导出时由系统保存对话框选择保存位置，导出文件同样不再受 vault 保护。

## 3. 本地存储

Android 上 vault、配置与密钥派生数据保存在应用私有存储中；Windows 桌面版的偏好设置、密钥派生数据与可选 `auto_unlock.key` 保存在 `%LOCALAPPDATA%\ShotNoTrack\`，Vault 容器默认也位于该目录，并可由用户在 OOBE、锁定页或设置中选择任意文件夹作为容器位置（文件名固定为 `vault.sntw`）。Windows 桌面版允许开启“不在本机持久化记录容器位置”：此时只保存该布尔开关，之前保存的容器路径文件 `vault_location.txt` 会被覆写并删除，每次启动都必须手动选择容器文件夹；容器位置选择使用应用内文件夹浏览器，不调用 Windows Shell 文件夹对话框，因此不会向系统 `ComDlg32` 最近位置/MRU 历史或上次打开文件夹记录写入容器位置。创建 Vault 时会生成 256 位恢复密钥并仅在界面上显示一次，本应用不会以明文保存该恢复密钥，请您自行保存到外部安全位置。在 Android 上，若您主动在设置中开启“使用 Keystore 生物识别/锁屏解锁 Vault 头”，本应用会在 Android Keystore 中生成不可导出的设备密钥（每次使用要求生物识别或锁屏认证）来包装 Vault 头密钥；关闭该设置时会删除相应 Keystore 密钥。Windows 桌面版提供可选的 Windows Hello 门控 CNG/TPM 头密钥保护：本应用会通过 Windows CNG 的 TPM Platform Crypto Provider（Microsoft Platform Crypto Provider）生成不可导出的 RSA-2048 持久密钥，用 RSA-OAEP-SHA256 包装随机 Vault 头密钥；每次启用或解包前会弹出 Windows Hello 验证，未配置、不可用、取消或失败时不启用并回退恢复密钥，不会静默回退软件 KSP。44 字节认证明文（载荷版本、provider、10 字节随机令牌与 32 字节 Vault 头密钥）经包装后得到 256 字节 RSA 密文，连同版本、provider、令牌一起内联保存在 `.sntw` 容器头的 268 字节 CNG 槽中，不生成外部 `vault_header.cngwrap` 文件，CNG 包装数据随容器文件移动；不可导出的 CNG 私钥本身仍保存在 TPM/CNG 密钥存储中。关闭该设置时会用随机字节覆盖内联 CNG 槽并尽力删除 CNG 密钥。Windows Hello 门控属于应用级用户存在验证，同一用户上下文内能直接调用该 CNG 密钥的恶意进程仍可能绕过提示。设置页另提供默认关闭的“无用户在场确认兼容模式”（`cng_no_presence_compat.txt`）：仅当用户在设置中明确开启并接受界面风险提示后，启用或解包 CNG 槽不再要求 Windows Hello/PIN；该模式仍只使用 TPM Platform Crypto Provider，不会启用或回退软件 KSP；开启后同一用户会话中的恶意进程、远程控制工具或无人值守环境可直接调用该 CNG 密钥，应用级用户在场门控失效。Windows 桌面版还提供可选的“便捷自动解锁”：本应用会在本机应用数据目录保存一把随机本地密钥来包装 Vault 头密钥，以便自动打开 Vault；该模式是便捷性妥协，关闭时会尽力删除本地密钥。Android 视频录制期间，本应用会短暂在应用私有缓存目录写入一个无声临时 MP4 文件；停止录制后会在后台读取到内存、尽力覆写并删除该临时文件，再将视频分片加密写入 vault 并清零内存缓冲。若进程被强制终止、清理失败或底层闪存/文件系统日志保留旧块，临时视频仍可能短暂或残留存在。Android 卸载本应用时，系统会删除应用私有数据（系统备份/迁移行为除外；本应用已声明 `allowBackup=false`）。Windows 桌面版的配置、可选本地密钥与默认 `vault.sntw` 位于 `%LOCALAPPDATA%\ShotNoTrack\`（CNG 包装数据内联在 `vault.sntw` 中），卸载 MSIX 不保证删除该目录；自定义位置的 `vault.sntw` 位于您选择的文件夹，同样需要您自行备份或清理。Windows 桌面版默认启用“操作容器后随机化容器文件日期”设置（可在设置中关闭，偏好文件 `pc_randomize_container_dates.txt`）：在容器操作后，本应用会尽力将 `vault.sntw` 的创建时间、最后修改时间、最后访问时间以及（Windows 支持时）变更时间随机化为过去 2–365 天内的不同时间，以掩盖真实操作时间；该设置只修改容器文件本身的时间戳，不会清除目录时间、文件系统日志/快照、云同步或备份中的记录。防截图保护默认开启（Android 使用 `FLAG_SECURE`，Windows 窗口尽力使用 `SetWindowDisplayAffinity` 捕获排除）。该选项只能在设置中修改，OOBE 不提供开关；每次开启或关闭前，应用会在画布上随机生成 1–4 号圆点，要求用户按顺序连续点击，点错圆点或空白处会立即重新生成全部位置并重来，以降低固定坐标盲选/输入注入攻击风险。关闭后系统截图/录屏/最近任务缩略图可能捕获应用内容；即使开启，防截图也受系统版本、采集驱动、远程桌面环境、外部摄像头及系统漏洞影响，不代表绝对防止截图。

## 4. 网络

当前版本的业务代码不包含上传照片、密钥或使用数据的功能。Android 构建已显式移除由第三方框架合并的 `INTERNET` / `ACCESS_NETWORK_STATE` 权限，安装包不声明网络权限；Windows MSIX 清单通过 XML allowlist 仅声明 `runFullTrust`，不声明网络能力。Windows 桌面应用以当前用户权限运行，无网络能力声明不等价于操作系统级网络防火墙或沙箱。

当您点击“隐私政策”并确认后，本应用会在系统浏览器中打开 GitHub 上与当前界面语言对应的本政策版本；该页面由 GitHub 提供，适用 GitHub 自身的隐私政策。若未来版本加入网络功能，我们会更新本政策。

## 5. 权限

- 相机（Android `CAMERA`）：仅用于您主动发起的拍摄；Windows 桌面版仅在您打开相机窗口时通过系统 DirectShow/UVC 摄像头接口访问摄像头，实际设备访问还受 Windows“允许桌面应用访问相机”隐私设置约束。
- 生物识别（Android `USE_BIOMETRIC`）：仅当您在设置中主动开启 Keystore 头保护解锁时，用于调用系统生物识别/锁屏认证；不采集或上传生物特征数据。Windows 桌面端不声明生物识别权限；如启用 CNG 头密钥保护，Windows Hello 验证由系统处理。
- 加速度计（Android）：仅当危险模式及其增强子选项开启时在本地内存中读取加速度以检测强烈晃动；不存储、不共享、不上传传感器数据，Windows 桌面版不读取传感器。
- 网络相关权限：Android 已移除网络权限；Windows MSIX 不声明网络能力，见第 4 节。
- 文件选择/保存对话框：仅在您主动点击“导入文件”或“导出”时由系统界面选择文件或保存位置；本应用不会将文件上传。

当前版本不请求位置、通讯录、短信、麦克风等权限。

## 6. 第三方组件

本应用使用 Avalonia、.NET、BouncyCastle、Argon2、CameraX 等开源组件。它们不用于向开发者收集您的个人信息。相关许可证见仓库 [NOTICE](NOTICE)。Windows 桌面版使用 Avalonia.Desktop/Win32 与 .NET 桌面运行时，同样不包含开发者数据收集组件。

## 7. 安全与原型声明

本应用已进行多轮代码自我审查和模糊测试，但仍是尚未完成独立安全审计的原型；项目当前的宏观目标是发展到拥有足够资源以获得独立安全审计的程度。您可以实验性存储一些中等敏感度的资料，但目前不建议将其作为唯一存档位置；vault 的合理推诿设计不等于绝对安全。

## 8. 政策更新

本政策更新会发布在仓库的 `PRIVACY.md` 与 `PRIVACY.en.md` 中，并更新生效日期。

## 9. 联系方式

如有疑问，请通过 GitHub Issues 联系：<https://github.com/WinFunan/ShotNoTrack/issues>
