# Security Policy / 安全策略

## 支持版本 / Supported versions

Shot No Track 已进行多轮代码自我审查和模糊测试，但目前仍是**尚未经过独立安全审计的 Shot No Track 原型（Android 与 Windows 桌面端/MSIX）**。项目当前的宏观目标是发展到拥有足够资源以获得独立安全审计的程度。您可以实验性存储一些中等敏感度的资料，但目前不建议将其作为唯一存档位置。安全修复只针对最新 `main` 分支和最新发布的测试/候选构建；旧的开发提交、旧开发版 Vault 文件和自行修改的构建不在支持范围内。

Shot No Track has undergone multiple rounds of code self-review and fuzzing, but it is still a **Shot No Track prototype (Android and Windows desktop/MSIX) that has not been independently security-audited**. The project's current high-level goal is to reach a stage where it has enough resources to obtain an independent security audit. You may experimentally store some moderately sensitive material, but it is not recommended as your sole archive location at this stage. Security fixes target the latest `main` branch and the latest pre-release/candidate build only; old development commits, old development-format vault files, and locally modified builds are unsupported.

## 报告安全漏洞 / Reporting a vulnerability

请**不要**通过公开 Issue 报告安全漏洞。优先使用 GitHub 私密漏洞报告（Private vulnerability reporting）：

Please **do not** report security vulnerabilities through public issues. Prefer GitHub private vulnerability reporting:

- https://github.com/WinFunan/ShotNoTrack/security/advisories/new
- 仓库 **Security** 页面 → **Report a vulnerability**

请尽量提供：

- 受影响的提交、版本、APK/MSIX SHA-256 与平台（Android 或 Windows）；
- Android 版本、设备型号/ABI，或 Windows 版本/MSIX 版本，以及是否启用 Keystore/平台密钥保护、便捷自动解锁、危险模式等；
- 复现步骤、预期结果与实际影响，可附最小 PoC；
- 必要的日志或崩溃信息（请先移除恢复密钥、密码、Vault 文件、媒体内容、设备序列号等敏感信息）。

Please include as much as possible of:

- Affected commit, version, APK/MSIX SHA-256, and platform (Android or Windows);
- Android version, device model/ABI, or Windows version/MSIX version, and whether Keystore/platform key protection, convenience auto-unlock, Danger Mode, etc. were enabled;
- Reproduction steps, expected vs. actual impact, and a minimal proof of concept if available;
- Relevant logs or crash details after removing recovery keys, passwords, vault files, media content, device serial numbers, and other sensitive data.

**请勿**在报告、附件或测试 Vault 中放入真实的恢复密钥、密码、个人照片/视频或其它敏感数据；请使用一次性测试 Vault 和测试数据。也请不要测试、访问或破坏他人的设备与数据。

**Never** include real recovery keys, passwords, personal photos/videos, or other sensitive data in reports, attachments, or test vaults. Use disposable test vaults and synthetic data. Do not test, access, or damage devices or data you do not own or have permission to test.

这是一个无赏金的志愿项目，不提供响应时限或修复 SLA，但维护者会尽力确认、评估并在合理时间内修复。请在修复发布前给我们合理的协调披露时间；如需署名请在报告中说明。

This is a volunteer project without a bug bounty or a formal response/fix SLA, but maintainers will make a best-effort attempt to acknowledge, assess, and fix reports. Please allow reasonable coordinated-disclosure time before publishing; tell us if you want credit.

## 安全边界与范围 / Scope and security boundaries

欢迎报告以下范围的问题：

- Core 加密管线：v4 HeaderEnvelope、HK/HKDF 域分离、manifest/WAL/BaseHeader、逻辑 Slot 到物理 Slot 映射、分片媒体索引与重组、JPEG 元数据清洗器；
- 密钥管理：密码/恢复密钥处理、Android Keystore/BiometricPrompt 绑定、Windows Hello 门控的 CNG/TPM 头密钥包装与 `.sntw` 容器头内联 CNG 槽（含设置页默认关闭的无用户在场确认兼容模式与风险提示，仅 TPM、不启用软件 KSP）、便捷自动解锁、密钥升级与回退；
- 明文临时文件清理：视频临时 MP4、自动解锁 `.tmp`、启动清扫、危险模式退出时序；
- Android 权限、Activity 导出、`FLAG_SECURE` 防截图保护（默认开启，仅设置中通过随机位置点击验证修改，OOBE 不提供；失败 5 次冻结 10 秒，达到 100 次后每 5 次失败冻结 1 小时）、无障碍屏蔽与 OOBE/设置边界；
- Windows 桌面/MSIX：`runFullTrust` 清单 XML allowlist 与无网络能力校验、单实例互斥锁、窗口捕获排除（`SetWindowDisplayAffinity`，默认开启，仅设置中通过随机位置点击验证修改，OOBE 不提供；失败 5 次冻结 10 秒，达到 100 次后每 5 次失败冻结 1 小时）、文件导入/导出内存处理与覆盖失败保护、USB 摄像头（MIT UsbCamera/MotionJPEGWriter）尺寸边界/帧清洗与内存 AVI 录制、恢复密钥/Windows Hello 门控 CNG 内联槽/便捷自动解锁、Windows 容器文件日期随机化（创建/修改/访问/变更时间，默认启用、可关闭）、危险模式应急退出与强制进程终止、桌面危险模式“操作 Base 时必须按住 F8”断联子选项（松开/失焦/未按住关闭窗口触发强制退出）、外部链接白名单与窗口生命周期；
- 构建与发布链路：GitHub Actions 最小权限、Action SHA 固定、仅 APK 的 Artifact Attestation、签名密钥处理（Android keystore 与 Windows PFX/证书存储）以及 main + 受保护 `release` 环境审批。

We welcome reports in these areas:

- Core cryptography: v4 HeaderEnvelope, HK/HKDF domain separation, manifest/WAL/BaseHeader, logical-to-physical slot mapping, sharded media index/reassembly, and the JPEG metadata sanitizer;
- Key management: password/recovery-key handling, Android Keystore/BiometricPrompt binding, Windows Hello-gated Windows CNG/TPM header-key wrapping and the `.sntw` inline CNG slot (including the default-off Settings no-user-presence compatibility option with risk warning, TPM-only and no software KSP), convenience auto-unlock, key upgrade and fallback paths;
- Plaintext temporary-file cleanup: temporary MP4 video, auto-unlock `.tmp` files, startup sweep, and Danger Mode exit timing;
- Android permissions, exported Activities, `FLAG_SECURE` screenshot protection (default enabled, changeable only in Settings via a randomized-position click challenge, not in OOBE; 5 failures freeze it for 10 seconds, and after 100 failures every 5 failures freeze it for 1 hour), accessibility blocking, and OOBE/Settings boundaries;
- Windows desktop/MSIX: `runFullTrust` manifest XML allowlist and no-network-capability checks, single-instance mutex, window capture exclusion (`SetWindowDisplayAffinity`, default enabled, changeable only in Settings via a randomized-position click challenge, not in OOBE; 5 failures freeze it for 10 seconds, and after 100 failures every 5 failures freeze it for 1 hour), file import/export memory handling and overwrite-failure protection, USB camera (MIT UsbCamera/MotionJPEGWriter) dimension bounds/frame sanitization and in-memory AVI recording, recovery-key/Windows Hello-gated CNG inline-slot/convenience auto-unlock handling, Windows container file date randomization (creation/modification/access/change timestamps, default enabled and configurable), Danger Mode emergency exit with forced process termination, the desktop Danger Mode hold-F8 dead-man's switch while operating Base (release/focus loss/closing without hold triggers forced exit), external-link allowlist, and window lifecycle;
- Build and release pipeline: GitHub Actions least privilege, pinned action SHAs, APK-only Artifact Attestation, signing-key handling (Android keystore and Windows PFX/certificate store), and main + protected `release` environment approval.

以下内容已在 [威胁模型与应对](THREAT_MODEL.md) 的“已知限制与残余风险”中披露，通常不属于新的漏洞报告；如果发现绕过已披露缓解措施的新路径，仍然欢迎报告：

- 闪存 FTL/文件系统日志/快照残留，以及 ctime、块级写入模式等取证侧信道；
- 已获得 root、物理镜像、内存取证或设备控制权的对手；
- 丢失恢复密钥或设备锁屏/Keystore 失效导致的不可恢复；
- BouncyCastle 托管 ML-KEM 尚未经过独立实现审计；
- 多 Slot 媒体写入不是单个 WAL 事务，以及视频 MP4 元数据尚未清洗；
- 社会工程、仅影响可用性的拒绝服务、第三方应用/系统组件自身漏洞。

The following are already documented in the "Known Limitations and Residual Risks" section of [Threat Model & Mitigations](THREAT_MODEL.en.md) and are generally not treated as new vulnerability reports; bypasses of the documented mitigations are still welcome:

- Flash FTL/filesystem-log/snapshot remnants and forensic side channels such as ctime or block-level write patterns;
- Adversaries with root, physical imaging, memory-forensics, or device-control access;
- Unrecoverable data after losing the recovery key or invalidating the lockscreen/Keystore;
- BouncyCastle's managed ML-KEM not having undergone an independent implementation audit;
- Multi-slot media writes not being a single WAL transaction, and unsanitized MP4 container metadata;
- Social engineering, availability-only denial of service, and vulnerabilities in third-party apps or OS components.

## 供应链与自动化 / Supply chain and automation

- 第三方 GitHub Actions 在工作流中按完整 commit SHA 固定，并附带版本注释；
- `.github/dependabot.yml` 每周检查 GitHub Actions 与 NuGet 依赖更新（含固定 Action SHA 的更新）；
- 工作流按事件拆分权限：普通构建/PR 仅 `contents: read`；Artifact Attestation 仅用于 Android 受信任事件并授予 `id-token`/`attestations: write`；普通 CI 工作流（`android.yml`、`windows.yml`）不读取签名 Secrets、不发布 Release；唯一发布入口 `.github/workflows/release.yml` 仅允许手动从 `refs/heads/main` 派发唯一 `release_tag`，最终 `release` job 经 `release` GitHub Environment 审批后才获得 `contents: write`；Android 签名 Secrets（`ANDROID_KEYSTORE_*`）只在发布 workflow 的 Android 构建 job 中读取，并从 `main` 限定；
- 统一发布的 `release` job 在一个 `gh release create` 调用中把 Android 签名 APK、Windows InnoSetup 安装包与 `SHA256SUMS` 一起附加到同一 Draft Release（同一 tag、同一 release，适配不可变发布，避免发布后补传资产）；发布 APK 附带 GitHub Artifact Attestation（SLSA build provenance）与 SHA-256/签名证书指纹，Attestation 验证方法见 README，它不能替代 Android APK 签名校验。**Windows InnoSetup 与 Windows MSIX 当前均不生成 SLSA Artifact Attestation**，且统一发布中的 Windows InnoSetup 安装包未进行 Authenticode 签名。Windows CI 普通构建只生成未签名 MSIX/InnoSetup 用于验证（MSIX artifact 同目录附带 `SelfSignAndInstallMsix.bat` 供用户本机自签名、信任根导入和安装，自签名证书仅用于本地测试）；MSIX 清单通过 XML allowlist 仅允许 `runFullTrust`；包内附带 `licenses/SOURCE-OFFER.txt` 对应源码说明；时间戳 URL 强制 HTTPS。

- Third-party GitHub Actions are pinned to full commit SHAs with version comments;
- `.github/dependabot.yml` checks for GitHub Actions and NuGet dependency updates weekly (including updates to pinned action SHAs);
- Workflow permissions are scoped by event: ordinary builds/PRs only get `contents: read`; Artifact Attestation is used for Android trusted events and receives `id-token`/`attestations: write`; ordinary CI (`android.yml`, `windows.yml`) does not read signing secrets or publish releases. The sole release entry point `.github/workflows/release.yml` accepts manual dispatch only from `refs/heads/main` with one unique `release_tag`; the final `release` job gets `contents: write` only after protected `release` GitHub Environment approval. Android signing secrets (`ANDROID_KEYSTORE_*`) are read only by the release workflow's Android build job and are restricted to `main`;
- The unified release `release` job attaches the signed Android APK, Windows InnoSetup installer and `SHA256SUMS` together to one Draft Release in a single `gh release create` call (one tag and one release, compatible with immutable releases, with no post-publication asset uploads). Release APKs carry GitHub Artifact Attestation (SLSA build provenance) plus SHA-256/signing-certificate fingerprints; see the README for verification, and attestation does not replace Android APK signature verification. **Neither the Windows InnoSetup installer nor Windows MSIX currently produces SLSA Artifact Attestation**, and the unified Windows InnoSetup installer is not Authenticode-signed. Windows CI regular builds only produce unsigned MSIX/InnoSetup artifacts for validation (the MSIX artifact also ships `SelfSignAndInstallMsix.bat` in the same folder for local self-signing, trusted-root import and installation; the self-signed certificate is for local testing only). The MSIX manifest is validated by XML allowlist to permit only `runFullTrust`, the package includes `licenses/SOURCE-OFFER.txt`, and timestamp URLs must be HTTPS.
