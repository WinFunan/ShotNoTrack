# SNTEX — Shot No Track Exchange (.sntex)

**简体中文** | [English](#english)

`.sntex` 是 Shot No Track 的统一整 Vault 交换格式。它只携带平台无关的密码学状态，剥离 `.snt`/`.sntw` 外层容器、Android Keystore、Windows CNG/TPM、自动解锁密钥、物理 Slot 映射、路径、时间戳、设置和平台标识；导入后在目标平台创建全新的原生 Vault，并保留原有 Base 密码保护。当前 v1 只支持**整 Vault 交换**与**一次性交换密钥**模式，不提供口令模式或部分导出。

> 核心实现位于 `ShotNoTrack.Core`（`SntexExchange`、`SntexKey`）；Android 与 Windows 桌面端的共享 UI 已在设置页（以及锁定页的导入入口）提供 `.sntex` 导入/导出界面：导出显示一次性交换密钥并要求确认已保存，导入输入交换密钥并创建新的原生 Vault。

## 外层文件格式

固定 64 字节头 + 单次流式 AES-256-GCM 密文 + 16 字节认证标签：

| 偏移 | 长度 | 字段 |
|---|---|---|
| 0 | 8 | magic：`SNTEX001` |
| 8 | 1 | 外层格式版本：`1` |
| 9 | 1 | 算法套件：`1`（HKDF-SHA256 + AES-256-GCM） |
| 10 | 2 | 保留，必须为 0 |
| 12 | 16 | 每次导出随机生成的 salt |
| 28 | 12 | 每次导出随机生成的 96-bit nonce |
| 40 | 8 | `paddedPlaintextLength`（u64 小端） |
| 48 | 16 | 保留，必须为 0 |
| 64 | paddedPlaintextLength | 加密后的 Inner 明文 + 随机填充 |
| 末尾 | 16 | AES-GCM 认证标签 |

文件总长度必须严格等于 `64 + paddedPlaintextLength + 16`。

- **密钥**：一次性 256-bit 交换密钥由导出端随机生成，以与恢复密钥相同的分组大写十六进制字符串展示，通过带外方式交给导入端；密钥不写入 `.sntex`，不落盘保存。
- **密钥派生**：`outerKey = HKDF-SHA256(ikm = exchangeKey, salt = header.salt, info = "ShotNoTrack/sntex/key/v1", length = 32)`。
- **加密**：使用一个 AES-256-GCM 实例对“Inner 载荷 + 随机填充”整个明文流加密，`AAD = 完整 64 字节外层头部`，16 字节 tag 附在末尾。实现使用 BouncyCastle `GcmBlockCipher` 流式处理，支持大 Vault 且不产生明文临时文件。
- **每次导出重新随机化**：每次导出都生成新的 salt、nonce、随机 Inner 填充和一次性交换密钥；相同内容两次导出的密文与 tag 完全不相关。
- **长度填充**：`paddedPlaintextLength` 为 Inner 长度向上取整到 64 KiB 的倍数，填充字节由 CSPRNG 生成并位于 GCM 明文内；填充长度不依赖 Slot 是否被使用。

## Inner 可移植载荷

外层 GCM 解密并认证通过后的明文由 canonical 小端 TLV 组成，无压缩、无平台字段、无稳定 ID/时间戳：

| 偏移 | 长度 | 字段 |
|---|---|---|
| 0 | 8 | magic：`SNTEXPV1`（v1，32 字节头）或 `SNTEXPV2`（v2，48 字节头） |
| 8 | 2 | Inner 版本：v1 为 `1`，v2 为 `2` |
| 10 | 1 | v1：保留为 0；v2：KEM 模式（`0` = ML-KEM-768，`1` = ML-KEM-1024） |
| 11 | 1 | 保留，必须为 0 |
| 12 | 4 | `baseCount`（u32） |
| 16 | 4 | `slotsPerBase`（u32） |
| 20 | 4 | `slotBodySize`（u32） |
| 24 | 8 | `innerLength`（u64，不含外层填充） |
| 32 | 4 | 仅 v2：`argonMemoryKib`（u32，Vault 全局密码派生默认值） |
| 36 | 4 | 仅 v2：`argonIterations`（u32） |
| 40 | 4 | 仅 v2：`argonParallelism`（u32） |
| 44 | 4 | 仅 v2：保留，必须为 0 |

v1 使用 32 字节头，固定隐含 ML-KEM-768 与标准 Argon2id 参数（32 MiB、3 次、4 路）。v2 使用 48 字节头，同时携带 Vault 全局 KEM 模式与默认 Argon2id 参数；导入时据此恢复整个 Vault 的密钥/槽几何与后续 Base 激活的密码派生参数。新建且使用标准 Argon2id 的 768 Vault 仍导出为 v1 以保持兼容；ML-KEM-1024 或非标准 Argon2id 参数的 Vault 导出为 v2。导入同时支持 v1 与 v2。几何参数校验沿用 Core 的 `VaultConfig` 范围（Base 1–32、Slots/Base 1–128、SlotBody 16 KiB–10 MiB、总尺寸不超过 4 GiB）。

随后按逻辑 Base 顺序重复 `baseCount` 次：

1. **可移植 Base 头部**
   - `publicKeyLength`（u32）+ 该 Vault 的 ML-KEM 公钥（768 为 1184 字节，1024 为 1568 字节）
   - `salt`（16）
   - `argonMemoryKib`、`argonIterations`、`argonParallelism`（各 u32）
   - `privateNonce`（12）
   - `privateCiphertextLength`（u32）+ 被 Base 密码加密的 ML-KEM 私钥密文（768 为 2400 字节，1024 为 3168 字节）
   - `privateTag`（16）
   - `flags`（u32，保留原 BaseHeader flags）
2. **逻辑 Slot 记录**
   - 按逻辑索引 `0 .. slotsPerBase-1` 依次排列
   - 每条为 `slotRecordSize = SlotHeaderSize + slotBodySize` 字节的原始 Slot 记录（包括未使用的随机 Slot 记录）；`SlotHeaderSize` 由 KEM 模式决定：768 为 1280 字节，1024 为 1760 字节
   - 不导出 `SlotMapping`；导入时重新生成随机逻辑→物理映射

### 导入/导出语义

- **导出**：只需要已解锁的 Vault 头密钥 HK，不需要输入 Base 密码；读取每个 Base 的密码保护私钥密文和逻辑 Slot 原始记录。
- **导入**：校验外层 GCM 后，在目标平台创建新的原生容器（Android `.snt` / Windows `.sntw`），生成新的 HK、新恢复密钥、新 Journal、新随机物理 Slot 映射，并把可移植 Base 头部用新 HK 重新加密后写入；原 Base 密码继续有效，未激活 Base 保持不可解锁状态。
- **剥离内容**：`.snt`/`.sntw` 头部配置、HK 与恢复密钥包装、Android Keystore、Windows CNG/TPM 槽、自动解锁包装、平台设置、路径、文件时间戳、Journal 历史和来源平台信息。`VaultFlags.AutoMtimeObfuscation` 仍剥离，但 v2 Inner 头显式携带全局 KEM 模式与默认 Argon2id 参数，并在导入时恢复为 `VaultFlags.MlKem1024` / `VaultFlags.Argon2Custom` 与 Vault 级 Argon2id 配置；每个可移植 Base 头仍保留自己的实际 Argon2id 参数。
- **重新导出**：导入后的 Vault 可再次导出为新的 `.sntex`，生成新的 Inner（内容由目标 Vault 的平台无关字段重建）与全新外层密文，不携带来源平台痕迹。

## 抗中间方差分分析

完整单次 AES-GCM 的作用：

- 每次导出使用全新 salt/nonce/一次性密钥，整个明文在同一 GCM 流中加密；修改任意一个 Slot 或字节都会改变整个密文与 tag，不会暴露“未变化的记录密文块”。
- 不使用 per-record 稳定 nonce 或固定分块加密，避免中间方通过密文相等/差异定位变化位置。
- 可移植载荷长度只由 Vault 几何决定，不随 Slot 占用或内容变化；外层再按 64 KiB 分桶填充，隐藏几何细节。
- 无平台、路径、时间、设备 ID 或稳定 Vault ID 等明文元数据；外层 magic/版本/套件固定且平台中立。

残余风险：

- 中间方仍可观察交换发生的时间、频率、文件数量、大小分桶和传输路径，这些无法靠文件格式消除。
- 一次性密钥模式下，只要用户按一次性原则使用并在导入后丢弃密钥，旧 `.sntex` 在密钥不再可得后具备前向保密效果；若复用密钥或密钥被记录，则不能保证。
- 外层密钥泄露后，Inner 中仍保存原有 Base 密码保护的私钥密文和 Slot 密文；Base 密码仍保护内容，但原始 Slot 密文在不同导出间保持稳定，持有交换密钥者可差分出哪些记录发生变化，却不能读取内容。
- 不能防御端点被攻破、内存/键盘记录、弱密钥、旧文件重放、临时 staging 文件或文件系统/云盘残留。
- GCM 单次调用限制远高于当前 4 GiB Vault 上限；大文件导入需要磁盘空间创建 staging Vault，且只有完整 tag 验证通过后才原子提交。

## Core API

```csharp
using ShotNoTrack.Core;

// 导出整 Vault；返回一次性交换密钥（只显示/传递一次）
SntexExportResult export = SntexExchange.ExportVault(vault, @"C:\path\vault.sntex");

// 导入为目标平台原生 Vault；保留原 Base 密码，需要保存返回的新恢复密钥
using SntexImportResult import = SntexExchange.ImportVault(
    @"C:\path\vault.sntex",
    @"C:\path\new-vault.sntw",
    export.ExchangeKey,
    VaultEnvelopeProfile.Windows,
    VaultFileTimestampObfuscation.AllTimestamps);
```

`sntex` v1 的 `ExportVault` 每次调用都会生成新的随机一次性密钥；不提供复用密钥或口令模式。导入时输出路径成功后原子替换，失败时不留下目标 Vault 或临时文件。

---

<a id="english"></a>

## English

`.sntex` is Shot No Track's unified whole-vault exchange format. It carries only platform-neutral cryptographic state and strips `.snt`/`.sntw` envelopes, Android Keystore, Windows CNG/TPM, convenience auto-unlock keys, physical Slot mappings, paths, timestamps, settings and platform identifiers. Import creates a fresh native vault on the target platform while preserving existing Base-password protection. V1 supports **whole-vault exchange** and **one-time exchange keys** only (no passphrase mode or partial export).

> The core implementation lives in `ShotNoTrack.Core` (`SntexExchange`, `SntexKey`); the shared Android and Windows desktop UI provides `.sntex` export/import entry points in Settings (plus an import entry on the locked screen): export shows the one-time exchange key and requires confirming it was saved, while import prompts for the exchange key and creates a new native vault.

### Outer file format

Fixed 64-byte header + one streaming AES-256-GCM ciphertext + 16-byte tag:

| Offset | Length | Field |
|---|---|---|
| 0 | 8 | magic: `SNTEX001` |
| 8 | 1 | outer format version: `1` |
| 9 | 1 | algorithm suite: `1` (HKDF-SHA256 + AES-256-GCM) |
| 10 | 2 | reserved, must be zero |
| 12 | 16 | fresh random salt per export |
| 28 | 12 | fresh random 96-bit nonce per export |
| 40 | 8 | `paddedPlaintextLength` (u64 LE) |
| 48 | 16 | reserved, must be zero |
| 64 | paddedPlaintextLength | encrypted Inner payload + random padding |
| end | 16 | AES-GCM authentication tag |

File length must equal `64 + paddedPlaintextLength + 16`.

- **Key**: a one-time random 256-bit exchange key generated per export and shown in grouped uppercase hex (same format as the recovery key), transferred out-of-band; it is never stored in the `.sntex` file.
- **Key derivation**: `outerKey = HKDF-SHA256(ikm = exchangeKey, salt = header.salt, info = "ShotNoTrack/sntex/key/v1", length = 32)`.
- **Encryption**: one AES-256-GCM instance encrypts the entire “Inner payload + random padding” stream with `AAD = full 64-byte outer header` and the 16-byte tag appended. BouncyCastle `GcmBlockCipher` streams the data, supporting large vaults without plaintext temporary files.
- **Fresh randomness every export**: fresh salt, nonce, padding and one-time exchange key; two exports of identical content produce unrelated ciphertext and tags.
- **Length padding**: `paddedPlaintextLength` rounds Inner length up to a multiple of 64 KiB; CSPRNG padding is inside the GCM plaintext and its length does not depend on Slot occupancy.

### Inner portable payload

Canonical little-endian TLV, uncompressed, with no platform fields, stable IDs or timestamps:

| Offset | Length | Field |
|---|---|---|
| 0 | 8 | magic: `SNTEXPV1` (v1, 32-byte header) or `SNTEXPV2` (v2, 48-byte header) |
| 8 | 2 | Inner version: `1` for v1, `2` for v2 |
| 10 | 1 | v1: reserved zero; v2: KEM mode (`0` = ML-KEM-768, `1` = ML-KEM-1024) |
| 11 | 1 | reserved, must be zero |
| 12 | 4 | `baseCount` (u32) |
| 16 | 4 | `slotsPerBase` (u32) |
| 20 | 4 | `slotBodySize` (u32) |
| 24 | 8 | `innerLength` (u64, excludes outer padding) |
| 32 | 4 | v2 only: `argonMemoryKib` (u32, vault-wide password-hashing default) |
| 36 | 4 | v2 only: `argonIterations` (u32) |
| 40 | 4 | v2 only: `argonParallelism` (u32) |
| 44 | 4 | v2 only: reserved, must be zero |

Inner v1 uses a 32-byte header and implicitly fixes ML-KEM-768 with standard Argon2id parameters (32 MiB, 3 iterations, 4 lanes). Inner v2 uses a 48-byte header carrying both the vault-wide KEM mode and default Argon2id parameters, restoring key/slot geometry and the password-hashing defaults for future Base activation on import. New ML-KEM-768 vaults with standard Argon2id still export as v1 for compatibility; vaults using ML-KEM-1024 or non-standard Argon2id parameters export as v2. Import accepts both v1 and v2. Geometry uses Core's `VaultConfig` bounds (1–32 Bases, 1–128 Slots/Base, 16 KiB–10 MiB Slot body, total ≤ 4 GiB).

Then, for each logical Base (`baseCount` times):

1. **Portable Base header**
   - `publicKeyLength` (u32) + the vault's ML-KEM public key (1184 bytes for 768, 1568 bytes for 1024)
   - `salt` (16)
   - `argonMemoryKib`, `argonIterations`, `argonParallelism` (u32 each)
   - `privateNonce` (12)
   - `privateCiphertextLength` (u32) + Base-password-encrypted ML-KEM private key ciphertext (2400 bytes for 768, 3168 bytes for 1024)
   - `privateTag` (16)
   - `flags` (u32, preserving BaseHeader flags)
2. **Logical Slot records**
   - In logical index order `0 .. slotsPerBase-1`
   - Raw fixed-size `slotRecordSize = SlotHeaderSize + slotBodySize` records, including unused random Slot records; `SlotHeaderSize` depends on the KEM mode: 1280 bytes for 768, 1760 bytes for 1024
   - `SlotMapping` is omitted and regenerated randomly on import

### Export/import semantics

- **Export** needs only the unlocked vault header key HK; no Base passwords are required. It reads each Base's password-protected private-key material and logical Slot records.
- **Import** verifies the outer GCM first, then creates a new native container (Android `.snt` / Windows `.sntw`) with a fresh HK, fresh recovery code, fresh journal and fresh random physical Slot mapping. Portable Base headers are re-encrypted under the new HK; Base passwords continue to work and unactivated Bases remain unactivated.
- **Stripped**: `.snt`/`.sntw` envelope profiles, HK/recovery wraps, Android Keystore, Windows CNG/TPM slots, auto-unlock wraps, platform settings, paths, file timestamps, journal history and source-platform metadata. `VaultFlags.AutoMtimeObfuscation` is still stripped, but the v2 Inner header explicitly carries the vault-wide KEM mode and default Argon2id parameters and restores `VaultFlags.MlKem1024` / `VaultFlags.Argon2Custom` plus the vault-wide Argon2id configuration on import; each portable Base header still carries its own actual Argon2id parameters.
- **Re-export**: an imported vault can be exported to a new `.sntex` with a freshly rebuilt portable Inner and fresh outer ciphertext, carrying no source-platform traces.

### Anti-differential-analysis properties and limits

Full-file single AES-GCM means every export uses a fresh salt/nonce/one-time key and re-encrypts every plaintext byte in one GCM stream; changing any Slot or byte changes the whole ciphertext/tag, and unchanged records do not share ciphertext blocks. There are no per-record stable nonces or fixed chunks. Portable payload length depends only on vault geometry (all fixed-size Slot records are present), and 64 KiB padding buckets hide geometry details. The header has no platform, path, time, device ID or stable vault ID.

Residual risks: an intermediary still observes exchange timing, frequency, file count, size bucket and transport metadata; one-time-key forward secrecy depends on discarding the key and not reusing or exposing it; if the outer key leaks, Base passwords still protect content but stable raw Slot ciphertext inside the Inner can reveal which records changed (not their contents); endpoint compromise, memory/keyloggers, weak keys, old-file replay and staging/filesystem residue are out of scope; large imports need temporary disk space for a staging vault that is committed only after full tag verification.

### Core API

```csharp
using ShotNoTrack.Core;

// Export a whole vault; returns a one-time exchange key (show/transfer once)
SntexExportResult export = SntexExchange.ExportVault(vault, @"C:\path\vault.sntex");

// Import into a native target-platform vault; Base passwords survive, save the new recovery code
using SntexImportResult import = SntexExchange.ImportVault(
    @"C:\path\vault.sntex",
    @"C:\path\new-vault.sntw",
    export.ExchangeKey,
    VaultEnvelopeProfile.Windows,
    VaultFileTimestampObfuscation.AllTimestamps);
```

`ExportVault` generates a fresh random one-time key on every call; key reuse and passphrase mode are intentionally not provided in v1. Output is atomically replaced on success and no target vault or temporary file is left behind on failure.
