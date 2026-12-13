# Shot No Track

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
| 8 个 base × 16 个 slot × 64 KiB | ✅ |
| Argon2id 解锁 base 私钥 | ✅ |
| RSA-2048-OAEP 封装每个 slot 的 AES 密钥 | ✅ |
| AES-256-GCM 加密 slot 头与 body | ✅ |
| 写入不需要密码（写入未激活 base 会静默丢失） | ✅ |
| 激活 = 重新生成密钥并清空该 base | ✅ |
| ML-KEM / 后量子 | ⏳ 待接入 |
| 相机采集 / 视频 | ⏳ 待实现 |
| 完整元数据对抗（ctime、块级写入模式） | ⏳ 设计阶段 |

> 说明：原设计建议使用后量子 KEM。但 .NET 10 内置的 `MLKem` 在
> Android/iOS/macOS 上**不受支持**（仅 Windows CNG 和 Linux OpenSSL 3.5+），
> 因此雏形先用 RSA-2048-OAEP 把管线跑通。后续会接入全托管 ML-KEM 实现。

---

## 目录结构

```
ShotNoTrack.Core/          核心容器、加密、会话
  VaultLayout.cs           固定布局与偏移量
  VaultCrypto.cs           Argon2id + AES-GCM
  Vault.cs                 容器创建 / 激活 / 写入 / 解锁
  VaultSession.cs          已解锁 base 的扫描与读取
ShotNoTrack/               Avalonia 共享 UI
ShotNoTrack.Android/       Android 宿主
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
dotnet build ShotNoTrack.Android/ShotNoTrack.Android.csproj -c Debug -f net10.0-android
```

APK 输出在 `ShotNoTrack.Android/bin/Debug/net10.0-android/`。

推送到 `main` 或手动触发 Actions 后，可在 CI 的 `ShotNoTrack-android-debug`
artifact 中下载 APK。

> 本机 NuGet 如果配置了失效代理，请先清除 `HTTPS_PROXY`/`HTTP_PROXY`，
> 或确保代理可用。

---

## 核心机制

### 容器

整个 vault 是一个**预分配、随机填充**的单文件。每个 base 是文件中的一个逻辑区域，
每个 slot 是固定大小的记录。未使用的 slot 保持随机字节，没有“已用/未用”标记。

### 密钥层级

```
用户密码
  └─ Argon2id(salt, m=32MiB, t=3, p=4)
       └─ KEK ──AES-256-GCM──> base 私钥 (RSA-2048 PKCS#8)
                                   └─ RSA-OAEP ──> slot AES-256 key
                                                     └─ AES-256-GCM ──> slot meta + body
```

- 每个 base 在创建时都生成合法 RSA 密钥对。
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
[0..256)    RSA-OAEP wrapped slot key
[256..268)  meta nonce
[268..316)  AES-GCM(meta) + tag
[316..328)  body nonce
[328..344)  body tag
[344..384)  random padding
[384..)     AES-GCM(body), 固定 64 KiB
```

未使用 slot 的整个记录是随机字节。对于没有 base 私钥的观察者，
已用与未用 slot 在字节层面不可区分。

---

## 已知限制（重要）

1. **不是取证级“无迹可寻”。** 单文件能消除“哪个 base 被写过”的 inode 级信号，
   但 ctime 仍会记录“何时写过”；块级前后镜像仍可定位变化的区域；
   APFS/Btrfs/ZFS 快照、NTFS USN、闪存 FTL 都可能保留旧数据。
2. **闪存上无法安全删除。** 覆写 slot 只在逻辑上删除旧数据；物理旧块可能残留。
3. **没有相机采集。** 当前通过文本 payload 演示加密管线；相机接入、
   “采集到内存→立即加密→擦除”仍是待办。
4. **没有封面流量 / 元数据归一。** 真实使用时需要定期 cover write、
   排除备份/索引/快照，并避免日志与临时文件。
5. **覆写已有 slot 不是崩溃原子的。** 写入顺序是 body → header；如果进程在两步之间
   崩溃，旧 slot 可能不可读。日志/事务机制在路线图中。
6. **RSA 不是后量子算法。** 仅用于把雏形跑通；生产应使用 ML-KEM-768（或混合）。
7. **Argon2id 参数是公开的。** 这是刻意的：把迭代数当秘密会带来时序泄露、
   参数暴力尝试和用户遗忘风险。需要额外因子时，用独立 keyfile/pepper。
8. **应用层威胁模型。** 它主要对抗“拿到设备但没有密码/只能看文件”的对手；
   不承诺对抗能镜像存储、录屏、键盘记录或强制交出所有密码的对手。

---

## 路线图

- [ ] 全托管 ML-KEM-768（或 X25519 + ML-KEM 混合）替换 RSA
- [ ] Android 相机采集：CameraX → 内存 → 立即加密 → 擦除
- [ ] 图片/视频分片到多个 slot，加密索引
- [ ] 单容器内的日志结构随机放置 + 加密索引，降低块级定位
- [ ] cover traffic / mtime 归一 / 备份与索引排除
- [ ] 屏幕遮罩、后台切换清屏、禁截图（已加 `FLAG_SECURE`）
- [ ] 安全内存：pinned buffer、`ZeroMemory`、避免 `string` 保存密码
- [ ] 集成测试与模糊测试

---

## 许可

尚未添加许可证。默认保留所有权利。
