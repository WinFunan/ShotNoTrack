# Security Policy / 安全策略

## 支持版本 / Supported versions

Shot No Track 已进行多轮代码自我审查和模糊测试，但目前仍是**尚未经过独立安全审计的 Android 原型**。项目当前的宏观目标是发展到拥有足够资源以获得独立安全审计的程度。您可以实验性存储一些中等敏感度的资料，但目前不建议将其作为唯一存档位置。安全修复只针对最新 `main` 分支和最新发布的测试/候选构建；旧的开发提交、旧开发版 Vault 文件和自行修改的构建不在支持范围内。

Shot No Track has undergone multiple rounds of code self-review and fuzzing, but it is still an **Android prototype that has not been independently security-audited**. The project's current high-level goal is to reach a stage where it has sufficient resources to obtain an independent security audit. You may experimentally store some moderately sensitive material, but it is not recommended as your sole archive location at this stage. Security fixes target the latest `main` branch and the latest pre-release/candidate build only; old development commits, old development-format vault files, and locally modified builds are unsupported.

## 报告安全漏洞 / Reporting a vulnerability

请**不要**通过公开 Issue 报告安全漏洞。优先使用 GitHub 私密漏洞报告（Private vulnerability reporting）：

Please **do not** report security vulnerabilities through public issues. Prefer GitHub private vulnerability reporting:

- https://github.com/WinFunan/ShotNoTrack/security/advisories/new
- 仓库 **Security** 页面 → **Report a vulnerability**

请尽量提供：

- 受影响的提交、版本或 APK SHA-256；
- Android 版本、设备型号/ABI，以及是否启用 Keystore、便捷自动解锁、危险模式等；
- 复现步骤、预期结果与实际影响，可附最小 PoC；
- 必要的日志或崩溃信息（请先移除恢复密钥、密码、Vault 文件、媒体内容、设备序列号等敏感信息）。

Please include as much as possible of:

- Affected commit, version, or APK SHA-256;
- Android version, device model/ABI, and whether Keystore, convenience auto-unlock, Danger Mode, etc. were enabled;
- Reproduction steps, expected vs. actual impact, and a minimal proof of concept if available;
- Relevant logs or crash details after removing recovery keys, passwords, vault files, media content, device serial numbers, and other sensitive data.

**请勿**在报告、附件或测试 Vault 中放入真实的恢复密钥、密码、个人照片/视频或其它敏感数据；请使用一次性测试 Vault 和测试数据。也请不要测试、访问或破坏他人的设备与数据。

**Never** include real recovery keys, passwords, personal photos/videos, or other sensitive data in reports, attachments, or test vaults. Use disposable test vaults and synthetic data. Do not test, access, or damage devices or data you do not own or have permission to test.

这是一个无赏金的志愿项目，不提供响应时限或修复 SLA，但维护者会尽力确认、评估并在合理时间内修复。请在修复发布前给我们合理的协调披露时间；如需署名请在报告中说明。

This is a volunteer project without a bug bounty or a formal response/fix SLA, but maintainers will make a best-effort attempt to acknowledge, assess, and fix reports. Please allow reasonable coordinated-disclosure time before publishing; tell us if you want credit.

## 安全边界与范围 / Scope and security boundaries

欢迎报告以下范围的问题：

- Core 加密管线：v4 HeaderEnvelope、HK/HKDF 域分离、manifest/WAL/BaseHeader、逻辑 Slot 到物理 Slot 映射、分片媒体索引与重组、JPEG 元数据清洗器；
- 密钥管理：密码/恢复密钥处理、Android Keystore/BiometricPrompt 绑定、便捷自动解锁、密钥升级与回退；
- 明文临时文件清理：视频临时 MP4、自动解锁 `.tmp`、启动清扫、危险模式退出时序；
- Android 权限、Activity 导出、`FLAG_SECURE`、无障碍屏蔽与 OOBE/设置边界；
- 构建与发布链路：GitHub Actions 最小权限、Action SHA 固定、Artifact Attestation、签名密钥处理。

We welcome reports in these areas:

- Core cryptography: v4 HeaderEnvelope, HK/HKDF domain separation, manifest/WAL/BaseHeader, logical-to-physical slot mapping, sharded media index/reassembly, and the JPEG metadata sanitizer;
- Key management: password/recovery-key handling, Android Keystore/BiometricPrompt binding, convenience auto-unlock, key upgrade and fallback paths;
- Plaintext temporary-file cleanup: temporary MP4 video, auto-unlock `.tmp` files, startup sweep, and Danger Mode exit timing;
- Android permissions, exported Activities, `FLAG_SECURE`, accessibility blocking, and OOBE/Settings boundaries;
- Build and release pipeline: GitHub Actions least privilege, pinned action SHAs, Artifact Attestation, and signing-key handling.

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
- 工作流按事件拆分权限：普通构建/PR 仅 `contents: read`，Artifact Attestation 仅在受信任事件授予 `id-token`/`attestations: write`，发布仅手动触发并授予 `contents: write`；
- 发布 APK 附带 GitHub Artifact Attestation（SLSA build provenance）与 SHA-256/签名证书指纹。Attestation 验证方法见 README；它不能替代 Android APK 签名校验。

- Third-party GitHub Actions are pinned to full commit SHAs with version comments;
- `.github/dependabot.yml` checks for GitHub Actions and NuGet dependency updates weekly (including updates to pinned action SHAs);
- Workflow permissions are scoped by event: ordinary builds/PRs only get `contents: read`, Artifact Attestation receives `id-token`/`attestations: write` only on trusted events, and releases run only on manual dispatch with `contents: write`;
- Release APKs carry GitHub Artifact Attestation (SLSA build provenance) plus SHA-256/signing-certificate fingerprints. See the README for verification; attestation does not replace Android APK signature verification.
