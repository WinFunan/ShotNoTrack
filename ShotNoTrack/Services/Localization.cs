// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.ComponentModel;
using System.Globalization;
using ShotNoTrack.Core;

namespace ShotNoTrack.Services;

public enum AppLanguage
{
    Chinese,
    English,
}

/// <summary>
/// Runtime UI localization for the shared Avalonia UI and the Android shell.
/// The language follows the system locale unless the user picks one in About;
/// the explicit choice is stored in a small file next to the vault.
/// </summary>
public sealed class Localization : INotifyPropertyChanged
{
    private const string LanguageFileName = "language.txt";

    private AppLanguage _language;

    public static Localization Current { get; } = new();

    private Localization()
    {
        _language = TryLoadLanguage() ?? DetectSystemLanguage();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public AppLanguage Language => _language;

    public bool IsChinese => _language == AppLanguage.Chinese;

    public bool IsEnglish => _language == AppLanguage.English;

    public void SetLanguage(AppLanguage language)
    {
        var changed = _language != language;
        _language = language;
        TrySaveLanguage(language);

        if (changed)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    private string Pick(string chinese, string english) => IsChinese ? chinese : english;

    private static bool IsDesktopHost => PlatformServices.IsDesktopPlatform;

    // Common / main screen.
    public string Subtitle => Pick(
        $"可否认 Vault 原型 - {PlatformServices.PlatformDisplayName} / Avalonia / .NET 10",
        $"Deniable vault prototype - {PlatformServices.PlatformDisplayName} / Avalonia / .NET 10");

    public string VaultLayoutLabel => Pick(
        "Vault 布局（仅用于新建 Vault；已有 Vault 保持其已保存布局）",
        "Vault layout (used for a new vault; existing vaults keep their stored layout)");

    public string VaultLayoutExpandButton => Pick("展开参数", "Show parameters");

    public string VaultLayoutCollapseButton => Pick("折叠参数", "Hide parameters");

    public string BaseCountHint => Pick(
        "提示：当前版本创建后暂不支持新增 Base，建议现在就把 Base 数量设大一些（默认随机范围 8–20，建议在范围内取较大值；如确实需要超过 20，创建时会提示指纹/信息泄露风险）。",
        "Tip: adding bases after creation is not supported yet, so set the base count generously now (randomized default range is 8–20; prefer the upper end of that range; exceeding 20 triggers a fingerprinting/information-leak warning on creation).");

    public string BaseCountLabel => Pick("Base 数量（1-32）", "Bases (1-32)");

    public string SlotsPerBaseLabel => Pick("每个 Base 的 Slot 数（1-128）", "Slots/base (1-128)");

    public string SlotSizeLabel => Pick("Slot 大小（KiB，16-10240）", "Slot KiB (16-10240)");

    public string BasesLabel => Pick("Base 列表", "Bases");

    public string BasePasswordPlaceholder => Pick("Base 密码", "Base password");

    public string SlotIndexPlaceholder => Pick("Slot 索引", "Slot index");

    public string PayloadPlaceholder => Pick("写入 Slot 的文本内容", "Payload for Write slot");

    public string ScreenshotProtectionLabel => Pick("防截图保护", "Screenshot protection");

    public string ScreenshotProtectionHint => Pick(
        "默认开启。开启后应用窗口会启用系统防截图/录屏保护（Android FLAG_SECURE；Windows 窗口捕获排除）。只能在设置中修改，OOBE 不提供此选项；每次修改前都需要在随机位置验证画布上依次点击重新生成的编号圆点，点错任何位置都会立即重置全部位置并从 1 重新开始，以降低固定坐标盲选/输入注入攻击风险。防截图依赖系统、窗口合成与采集驱动，远程桌面、部分采集设备、外部摄像头或系统漏洞仍可能绕过，不构成绝对保护。",
        "Enabled by default. When on, app windows enable system screenshot/screen-recording protection (Android FLAG_SECURE; Windows window capture exclusion). This can only be changed in Settings, not in OOBE; every change requires clicking freshly randomized numbered targets in order on a canvas, and clicking the wrong target or empty space immediately regenerates all positions and restarts from 1 to reduce fixed-coordinate blind-input/injection attacks. Screenshot protection depends on the OS, window compositor and capture drivers; remote desktop, some capture devices, external cameras or OS flaws may still bypass it, so it is not absolute protection.");

    public string ScreenshotProtectionStatusEnabled => Pick(
        "当前状态：已开启",
        "Current status: enabled");

    public string ScreenshotProtectionStatusDisabled => Pick(
        "当前状态：已关闭（系统截图/录屏可能捕获应用内容）",
        "Current status: disabled (system screenshots/recording may capture app content)");

    public string ScreenshotProtectionDisableButton => Pick(
        "关闭防截图保护…",
        "Disable screenshot protection…");

    public string ScreenshotProtectionEnableButton => Pick(
        "开启防截图保护…",
        "Enable screenshot protection…");

    public string ScreenshotProtectionEnabledToast => Pick(
        "防截图保护已开启。",
        "Screenshot protection enabled.");

    public string ScreenshotProtectionDisabledToast => Pick(
        "防截图保护已关闭；系统截图/录屏可能捕获应用内容。",
        "Screenshot protection disabled; system screenshots/recording may capture app content.");

    public string ScreenshotProtectionChallengeTitle => Pick(
        "防截图设置安全验证",
        "Screenshot protection verification");

    public string ScreenshotProtectionChallengeInstruction => Pick(
        "请依次点击画布上的 1、2、3、4 号圆点。圆点位置每次随机生成；点错圆点或空白处会立即重新生成全部位置并重置进度。",
        "Click the numbered circles 1, 2, 3, 4 in order. Positions are freshly randomized; clicking the wrong circle or empty space immediately regenerates every position and resets progress.");

    public string ScreenshotProtectionChallengeProgress(int completed, int total)
        => Pick(
            $"已按顺序点击 {completed}/{total}",
            $"Correct clicks: {completed}/{total}");

    public string ScreenshotProtectionChallengeWrong => Pick(
        "点击错误，已重新生成全部位置，请从 1 重新开始。",
        "Wrong click; all positions were regenerated. Start again from 1.");

    public string SecureKeyboardLabel => Pick("使用安全键盘", "Use secure keyboard");

    public string SecureKeyboardHint => Pick(
        "开启后，点击密码框会打开应用内安全键盘，不唤起系统输入法；设置会保存。其他输入框仍使用系统输入法。未开启时系统 TextBox 控件自身可能临时保存不可变字符串；高敏感场景建议开启安全键盘。",
        "When enabled, tapping the password field opens the in-app secure keyboard instead of the system IME. The setting is saved; other text fields still use the system IME. When disabled, the system TextBox control itself may temporarily hold an immutable string; enable the secure keyboard for sensitive passwords.");

    public string SecurePasswordPlaceholder => Pick(
        "Base 密码（点按使用安全键盘）",
        "Base password (tap to use secure keyboard)");

    public string SecureKeyboardClear => Pick("清空", "Clear");

    public string SecureKeyboardClose => Pick("关闭", "Close");

    public string SecureKeyboardSymbols => Pick("符号", "?123");

    public string SecureKeyboardLetters => "ABC";

    public string SecureKeyboardSpace => Pick("空格", "Spc");

    public string PasswordStrengthText(int score) => score switch
    {
        >= 4 => Pick("密码强度：很强", "Password strength: very strong"),
        3 => Pick("密码强度：强", "Password strength: strong"),
        2 => Pick("密码强度：一般", "Password strength: fair"),
        1 => Pick("密码强度：弱", "Password strength: weak"),
        _ => Pick("密码强度：未输入", "Password strength: not entered"),
    };

    public string DangerModeLabel => Pick(
        "危险模式（仅本次运行）",
        "Danger mode (this session only)");

    public string DangerEmergencyExitButton => Pick(
        "应急退出（危险模式）",
        "Emergency exit (Danger Mode)");

    public string DangerEmergencyExitHint => Pick(
        "立即释放 Vault 会话、清理已解密界面并强制关闭应用。",
        "Immediately release vault sessions, clear decrypted UI, and force the app to exit.");

    public string DesktopAlreadyRunningTitle => Pick("Shot No Track 已在运行", "Shot No Track is already running");

    public string DesktopAlreadyRunningBody => Pick(
        "检测到另一个 Shot No Track 桌面实例正在使用同一个本地数据目录。为避免同时写入 Vault，请先关闭已有实例。",
        "Another Shot No Track desktop instance is already using the same local data directory. Close the existing instance before starting a new one to avoid concurrent vault writes.");

    public string DangerModeHint => IsDesktopHost
        ? Pick(
            "开启后：操作完成会自动清空密码、所有输入框、选中的 Base、状态、列表与已解密内容，并锁定已解锁会话；同时会在开启、离开页面、清空界面、操作完成与退出时尽可能高频地吊销 15 分钟头密钥认证会话缓存（当前已打开界面仍可正常使用）。不会持久化保存。桌面版开启后，主界面与 Base 操作窗口会显示“应急退出（危险模式）”按钮，立即清理会话并强制退出进程；还可启用下方的“按住 F8 操作 Base”子选项；当前不监听息屏或强晃动。",
            "When enabled: completing an operation clears the password, all input fields, the selected base, status, lists and decrypted content and locks the unlocked session; the 15-minute header-key auth-session cache is also revoked as frequently as possible (on enabling, leaving the screen, clearing the UI, completing operations, and exit) without disrupting the currently open screen. Not persisted. On desktop, an \"Emergency exit (Danger Mode)\" button appears in the main and Base windows to clear sessions and force-exit the process immediately, and the optional \"hold F8 while operating Base\" sub-option below can be enabled; screen-off and strong shaking are not currently monitored.")
        : Pick(
            "开启后：拍摄完成会自动清空密码、所有输入框、选中的 Base、状态、列表与已解密内容，并锁定已解锁会话；同时会在开启、切到后台/暂停、离开页面、清空界面、拍摄/操作完成与退出时尽可能高频地吊销 15 分钟头密钥认证会话缓存（当前已打开界面仍可正常使用）；检测到息屏将直接退出应用。不会持久化保存。",
            "When enabled: after a capture, the password, all input fields, the selected base, status, lists and decrypted content are cleared and the unlocked session is locked; the 15-minute header-key auth-session cache is also revoked as frequently as possible (on enabling, background/pause, leaving the screen, clearing the UI, completing captures/operations, and exit) without disrupting the currently open screen; turning the screen off exits the app immediately. Not persisted.");

    public string DangerEnhancedStressLabel => Pick(
        "子选项：强烈晃动 + Slot 页面按住使能（多点触控）",
        "Sub-option: strong shake + hold-to-enable on slot page (multi-touch)");

    public string DangerEnhancedStressHint => Pick(
        "仅在危险模式开启时生效。开启后：检测到强烈晃动等同息屏触发应激，立即清空并退出应用；进入 Base/Slot 操作页后，必须用一根手指持续按住页面底部固定的使能区才能操作，另一根手指可正常滚动/读取/写入；松开或失去触点同样立即触发应激退出。",
        "Only active while Danger Mode is enabled. When on: strong shaking is treated like screen-off emergency stress and immediately clears/exits the app; after entering the Base/slot page, one finger must continuously hold the fixed enable area at the bottom before slot operations work, while another finger can scroll/read/write normally; releasing or losing that touch also immediately triggers emergency exit.");

    public string DangerPcHoldKeyLabel => Pick(
        "子选项：操作 Base 时必须按住 F8（松开或失去焦点触发应激退出）",
        "Sub-option: hold F8 while operating Base (release or focus loss triggers emergency exit)");

    public string DangerPcHoldKeyHint => Pick(
        "仅在桌面版危险模式开启时生效。开启后进入 Base 操作窗口时必须持续按住 F8 才能操作；松开 F8、窗口失去焦点（例如 Alt+Tab、打开系统文件对话框或相机窗口）或未按住 F8 就关闭 Base 窗口，都会立即清理会话并触发应激退出。需要正常关闭 Base 时，请先持续按住 F8，再点击关闭按钮或窗口关闭按钮。该选项适合高风险场景，操作前请确认已了解误触发会直接终止应用。",
        "Only active while Danger Mode is enabled on desktop. When on, you must hold F8 continuously in the Base operations window before operations are enabled; releasing F8, losing window focus (for example Alt+Tab, a system file dialog or the camera window), or closing the Base window without holding F8 immediately clears the session and triggers emergency exit. To close Base normally, keep holding F8 while clicking the Close button or the window close button. This option is intended for high-risk situations; be aware that an accidental trigger terminates the app immediately.");

    public string DangerDesktopHoldBarIdle => Pick(
        "按住 F8 以启用 Base 操作（松开、失去焦点或直接关闭窗口将触发应激退出）",
        "Press and hold F8 to enable Base operations (releasing, losing focus or closing without holding triggers emergency exit)");

    public string DangerDesktopHoldBarActive => Pick(
        "Base 操作已使能：请持续按住 F8；松开或失去焦点将触发应激退出",
        "Base operations enabled: keep holding F8; releasing or losing focus triggers emergency exit");

    public string DangerHoldBarIdle => Pick(
        "按住此处以启用 Slot 页面（另一根手指操作；松开将触发应激退出）",
        "Press and hold here to enable the slot page (operate with another finger; releasing triggers emergency exit)");

    public string DangerHoldBarActive => Pick(
        "Slot 页面已使能：请保持按住；松开将触发应激退出",
        "Slot page enabled: keep holding; releasing triggers emergency exit");

    public string CreateVaultButton => Pick("创建 Vault", "Create vault");

    public string CapturePhotoButton => Pick("拍摄照片", "Capture photo");

    public string CaptureVideoButton => Pick("拍摄视频", "Capture video");

    public string ActivateButton => Pick("激活 / 重新生成密钥", "Activate / re-key");

    public string UnlockBaseButton => Pick("解锁并进入", "Unlock & enter");

    public string BaseOperationsTitle => Pick("Base 操作", "Base operations");

    public string BaseOperationsHeader(int baseIndex, int slotsPerBase, int slotSizeKib) => Pick(
        $"Base {baseIndex:00} 已解锁 · {slotsPerBase} 个 Slot × {slotSizeKib} KiB",
        $"Base {baseIndex:00} unlocked · {slotsPerBase} slots × {slotSizeKib} KiB");

    public string BaseOperationsSubtitle => Pick(
        "此页面只操作当前已解锁的 Base；返回后会重新锁定。",
        "This screen operates on the currently unlocked base; returning locks it again.");

    public string BaseOperationsNoSessionTitle => Pick("会话不可用", "Session unavailable");

    public string BaseOperationsNoSession => Pick(
        "已解锁会话已失效，请返回主界面重新解锁 Base。",
        "The unlocked session is no longer available. Return to the main screen and unlock the base again.");

    public string BaseOperationsUnavailable => Pick(
        "当前平台不支持 Base 操作子页面。",
        "Base operations are not available on this platform.");

    public string CouldNotOpenBaseOperations => Pick(
        "无法打开 Base 操作页面，请重试。",
        "Could not open base operations; please try again.");

    public string BaseOperationsLoadingSlots => Pick("正在扫描 Slot…", "Scanning slots…");

    public string BaseOperationsScanFailed => Pick(
        "扫描 Slot 失败，请重试。",
        "Slot scan failed; please try again.");

    public string BaseOperationsCloseButton => Pick("锁定并返回", "Lock & back");

    public string ViewImageButton => Pick("查看图片", "View image");

    public string ExportSlotButton => Pick("导出", "Export");

    public string ConfirmExportButton => Pick("确认导出", "Export");

    public string ExportConfirmTitle => Pick("确认导出？", "Export this item?");

    public string ExportConfirmMessage => IsDesktopHost
        ? Pick(
            "导出后文件将不再受 Vault 加密保护：系统会弹出保存对话框，由你选择保存位置（图片会在保存前再次清洗元数据）。明文文件很难彻底擦除，请确认当前环境安全并确实需要导出。",
            "The exported file will no longer be protected by the vault: a system Save dialog will let you choose the destination (photos are sanitized again before saving). Plaintext files are hard to securely erase; make sure it is safe and intended.")
        : Pick(
            "导出后文件将不再受 Vault 加密保护：图片会写入系统相册的 Pictures/ShotNoTrack，视频会写入 Movies/ShotNoTrack，文本/其他内容会写入 Download/ShotNoTrack。明文文件很难彻底擦除，请确认当前环境安全并确实需要导出。",
            "The exported file will no longer be protected by the vault: images are written to Pictures/ShotNoTrack in the system gallery, videos to Movies/ShotNoTrack, and text/other content to Download/ShotNoTrack. Plaintext files are hard to securely erase; make sure it is safe and intended.");

    public string ImageViewerTitle => Pick("图片预览", "Image preview");

    public string ImagePreviewUnavailable => Pick(
        "图片无法在应用内预览，可尝试导出后查看。",
        "The image cannot be previewed in the app; try exporting it.");

    public string NoSlotLoadedForExport => Pick(
        "请先读取一个 Slot 再导出。",
        "Read a slot before exporting.");

    public string ExportUnavailable => Pick(
        "当前平台不支持导出。",
        "Export is not available on this platform.");

    public string ExportCancelled => Pick("已取消导出。", "Export cancelled.");

    public string ExportSucceeded(string path) => Pick(
        $"已导出：{path}",
        $"Exported: {path}");

    public string ExportFailed => Pick(
        "导出失败，请重试。",
        "Export failed; please try again.");

    public string SlotIndexLabel(int slotsPerBase) => Pick(
        $"Slot 索引（0-{slotsPerBase - 1}）",
        $"Slot index (0-{slotsPerBase - 1})");

    public string UnlockedSlotWritten(int bytes, int slotIndex) => Pick(
        $"已将 {bytes} 字节写入 Slot {slotIndex:00}。",
        $"Wrote {bytes} bytes to slot {slotIndex:00}.");

    public string WriteSlotButton => Pick("写入 Slot", "Write slot");

    public string ReadSlotButton => Pick("读取 Slot", "Read slot");

    public string ClearSlotButton => Pick("清空 Slot", "Clear slot");

    public string ClearSlotConfirmTitle => Pick("确认清空 Slot？", "Clear this slot?");

    public string ClearSlotConfirmButton => Pick("确认清空", "Clear");

    public string ClearSlotHint => Pick(
        "清空会用随机数据覆写整个 Slot；索引 Slot 会在确认后连同其所有分片 Slot 一起清空，分片 Slot 不能单独清空。",
        "Clearing overwrites the entire slot with random bytes; clearing an index slot also erases all of its shard slots after confirmation, and shard slots cannot be cleared directly.");

    public string FreeSlotsSummary(int free, int total) => Pick(
        $"空闲 Slot：{free}/{total}",
        $"Free slots: {free}/{total}");

    public string ImportFileButton => Pick("导入文件", "Import file");

    public string ImportHint => Pick(
        "仅支持不超过单个 Slot 容量的文件并自动写入空闲 Slot；JPEG 会先清洗元数据后保存为照片，其他文件按原样加密保存（不保证清除文件自身元数据）。",
        "Only files that fit in one Slot are supported and are written to a free Slot automatically; JPEG files are metadata-sanitized and stored as photos, other files are encrypted as-is (their embedded metadata is not guaranteed to be removed).");

    public string AutoCaptureHint => Pick(
        "拍摄仅使用当前 Base 的空闲 Slot，自动避开已占用 Slot 和分片；空间不足时会拒绝保存。",
        "Capture uses only free Slots in the current Base and automatically avoids occupied Slots and shards; saving is refused if space is insufficient.");

    public string ImportUnavailable => Pick(
        "当前平台不支持文件导入。",
        "File import is not available on this platform.");

    public string ImportNoFreeSlot => Pick(
        "没有空闲 Slot，无法导入文件；请先清空一个 Slot。",
        "There is no free Slot to import into; clear a Slot first.");

    public string ImportCancelled => Pick("已取消导入。", "Import cancelled.");

    public string ImportTooLarge(int maxBytes) => Pick(
        $"文件超过单个 Slot 容量（{maxBytes} 字节）；当前版本仅支持导入可放入单个 Slot 的文件。",
        $"The file exceeds the single-Slot capacity ({maxBytes} bytes); this version only imports files that fit in one Slot.");

    public string ImportJpegSanitizeFailed => Pick(
        "JPEG 元数据清洗失败，已拒绝导入。",
        "JPEG metadata sanitization failed; the import was rejected.");

    public string ImportSucceeded(int length, int slotIndex, string typeName) => Pick(
        $"已导入 {length} 字节到 Slot {slotIndex:00}（{typeName}）。",
        $"Imported {length} bytes into slot {slotIndex:00} ({typeName}).");

    public string ImportFailed => Pick(
        "导入失败，请重试。",
        "Import failed; please try again.");

    public string NoFreeSlotsForCapture => Pick(
        "没有空闲 Slot，无法拍摄；请先清空至少一个 Slot。",
        "There is no free Slot to capture into; clear at least one Slot first.");

    public string NotEnoughFreeSlotsForCapture(int requiredSlots, int availableSlots) => Pick(
        $"本次拍摄需要 {requiredSlots} 个空闲 Slot，但当前只有 {availableSlots} 个；未保存任何内容。",
        $"This capture needs {requiredSlots} free Slot(s), but only {availableSlots} are available; nothing was saved.");

    public string AboutButton => Pick("关于", "About");

    public string SettingsButton => Pick("设置", "Settings");

    public string UsedSlotsLabel => Pick("已用 Slot（仅解锁后显示）", "Used slots (only after unlock)");

    public string DecryptedPayloadLabel => Pick("解密内容", "Decrypted payload");

    public string PrototypeNotes => IsDesktopHost
        ? Pick(
            "原型说明：ML-KEM-768 + AES-256-GCM + Argon2id。Windows 桌面版当前支持 Vault 创建/解锁、Base 操作、文件导入与导出，以及基于 MIT UsbCamera 的 USB 摄像头拍照/无声 MJPEG AVI 录像。" +
            "写入只需要 Base 公钥，因此写入从未激活的 Base 会静默丢失数据。激活会重新生成密钥并清空该 Base。" +
            "这还不是可用于生产环境的可否认存储；威胁模型请参阅 README。",
            "Prototype notes: ML-KEM-768 + AES-256-GCM + Argon2id. The Windows desktop build currently supports vault creation/unlock, Base operations, file import/export, and USB camera photo/silent MJPEG AVI capture via MIT UsbCamera. " +
            "Writing only needs the base public key, so writing to a never-activated base silently loses the data. " +
            "Activation is a re-key and wipes the base. This is not yet production deniable storage; see README for the threat model.")
        : Pick(
            "原型说明：ML-KEM-768 + AES-256-GCM + Argon2id。相机拍摄通过 CameraX 直接在内存中采集。" +
            "写入只需要 Base 公钥，因此写入从未激活的 Base 会静默丢失数据。激活会重新生成密钥并清空该 Base。" +
            "这还不是可用于生产环境的可否认存储；威胁模型请参阅 README。",
            "Prototype notes: ML-KEM-768 + AES-256-GCM + Argon2id. Camera capture uses CameraX into memory. " +
            "Writing only needs the base public key, so writing to a never-activated base silently loses the data. " +
            "Activation is a re-key and wipes the base. This is not yet production deniable storage; see README for the threat model.");

    // OOBE.
    public string OobeAsIsDisclaimer => Pick(
        "本应用按“现状”（AS IS）提供，不附带任何明示或默示担保，使用风险自负。",
        "This app is provided \"AS IS\", without warranties of any kind, express or implied; use at your own risk.");

    public string OobeSubtitle => Pick(
        "本地优先的可否认存储相机",
        "Local-first deniable storage camera");

    public string OobeLegalWarningTitle => Pick(
        "合法使用警告",
        "Legal use warning");

    public string OobeLegalWarningText => Pick(
        "本应用仅用于合法的隐私保护用途。请勿将本应用用于任何违反您所在国家或地区法律法规的事项。开发者不鼓励、不支持也不对任何违法使用承担责任；使用本应用即表示你自行确认用途合法，并自行承担相应责任。",
        "This app is intended only for lawful privacy protection. Do not use it for any purpose that violates the laws or regulations of your country or region. The developers do not encourage, support, or accept responsibility for any unlawful use; by using this app you confirm that your use is lawful and accept sole responsibility for it.");

    public string OobeReadPolicyLead => Pick(
        "开始前，请先阅读隐私政策。",
        "Please read the privacy policy before you begin.");

    public string OobePolicyBlurb => Pick(
        "本应用是本地原型：照片在设备上加密保存，不上传到服务器。完整说明见 GitHub 上的隐私政策。",
        "This app is a local prototype: photos are encrypted and stored on your device and are never uploaded to a server. See the privacy policy on GitHub for the full details.");

    public string OobeViewPolicyButton => Pick("查看隐私政策", "View privacy policy");

    public string OobePrivacyAgreement => Pick(
        "我已阅读并同意隐私政策",
        "I have read and agree to the privacy policy");

    public string CoverTrafficLabel => Pick(
        "在息屏时自动应用封面流量",
        "Automatically apply cover traffic when the screen turns off");

    public string CoverTrafficHint => Pick(
        "默认启用。息屏时会随机改写 Vault 中的填充/随机区域并混淆文件修改时间，以降低写入痕迹的可辨识度。",
        "Enabled by default. On screen-off this randomizes padding/random areas in the vault and obfuscates file modification time to reduce write-pattern leakage.");

    public string MtimeFlipLabel => Pick(
        "在息屏时反转 mtime 混淆位",
        "Flip the mtime obfuscation bit when the screen turns off");

    public string MtimeFlipHint => Pick(
        "默认启用。软件运行期间（包括后台）检测到息屏时，会通过 WAL 翻转 Vault 清单中的 mtime 混淆位，并重新随机化文件修改时间，以掩盖真实写入时间。",
        "Enabled by default. While the app is running (including in the background), screen-off flips the mtime obfuscation bit in the vault manifest via the WAL and re-randomizes the file modification time to mask real write times.");

    public string AccessibilityBlockLabel => Pick(
        "屏蔽无障碍服务读取应用界面（推荐，默认开启）",
        "Block accessibility services from reading the app UI (recommended, on by default)");

    public string AccessibilityBlockOobeHint => Pick(
        "默认开启。OOBE 本身始终允许无障碍服务访问，方便你在此取消勾选；离开 OOBE 后，除非你已在 OOBE 或设置中关闭此选项，否则 TalkBack 等无障碍服务将无法读取或操作应用界面。依赖屏幕阅读器的用户请在这里取消勾选。",
        "Enabled by default. OOBE itself always remains accessible so you can turn this off here; after leaving OOBE, TalkBack and other accessibility services will not be able to read or operate the app UI unless you disable this option in OOBE or Settings. If you rely on a screen reader, uncheck it here.");

    public string AccessibilityBlockSettingsHint => Pick(
        "默认开启。开启时，主界面、Base 页面、拍摄界面和确认对话框会对无障碍服务隐藏；OOBE 本身仍可访问。关闭后无障碍服务可重新读取应用界面。屏幕阅读器用户如果无法读取当前界面，需要在 OOBE 中取消勾选，或由视力正常的使用者在设置中关闭。",
        "Enabled by default. When on, the main UI, Base screens, camera screen and confirmation dialogs are hidden from accessibility services; OOBE itself stays accessible. Turning it off lets accessibility services read the app UI again. Screen-reader users who cannot read this screen must uncheck it in OOBE, or have a sighted user turn it off here.");

    public string TapjackingProtectionLabel => Pick(
        "阻止被遮挡窗口的触摸（防点击劫持，推荐，默认开启）",
        "Block touches through obscured windows (anti-tapjacking, recommended, on by default)");

    public string TapjackingProtectionOobeHint => Pick(
        "默认开启。启用后会丢弃经过其他应用悬浮窗/遮挡窗口的触摸事件，降低点击劫持风险；关闭后恢复系统默认行为。若悬浮窗遮挡导致无法点击本页，请先关闭悬浮窗或由他人协助在设置中关闭。",
        "Enabled by default. When on, touches that pass through an overlay or other obscuring window are discarded to reduce tapjacking risk; turning it off restores the system default. If an overlay makes this screen untappable, close the overlay first or have someone help disable this option in Settings.");

    public string TapjackingProtectionSettingsHint => Pick(
        "默认开启。开启时主界面、Base 页面、拍摄界面、OOBE 及确认对话框会启用 Android filterTouchesWhenObscured，丢弃被其他窗口遮挡时的触摸事件。关闭后恢复系统默认行为。",
        "Enabled by default. When on, the main UI, Base screen, camera screen, OOBE and confirmation dialogs enable Android's filterTouchesWhenObscured, discarding touches when another window obscures the app. Turning it off restores the system default.");

    public string OobeKeystoreLabel => IsDesktopHost
        ? Pick(
            "推荐：创建 Vault 后启用 Windows CNG/TPM 密钥保护",
            "Recommended: enable Windows CNG/TPM key protection after creating the vault")
        : Pick(
            "推荐：创建 Vault 后启用 Android Keystore 生物识别/锁屏严格绑定",
            "Recommended: enable Android Keystore biometric/lockscreen binding after creating the vault");

    public string OobeKeystoreHint => IsDesktopHost
        ? Pick(
            "默认勾选。创建 Vault 并确认恢复密钥后，会要求 Windows Hello 验证，并用 Windows CNG 的 TPM 密钥存储提供程序（Microsoft Platform Crypto Provider）生成不可导出的 RSA-2048 密钥包装随机 Vault 头密钥；包装密文和元数据保存在 .sntw 容器头部的 268 字节内联 CNG 槽中，不生成外部 sidecar 包装文件。若 TPM 不可用、Windows Hello 未配置/取消或操作失败，会 fail-closed 并继续使用恢复密钥，不会静默降级到软件 KSP；之后可在设置中重新开启。若账户无密码或 Windows Hello 无法配置，可在设置中手动开启“无用户在场确认兼容模式”后重试（OOBE 不会自动开启该兼容模式，风险见设置页提示）。",
            "Checked by default. After the vault is created and you confirm the recovery key, Windows Hello verification is required before creating a non-exportable RSA-2048 key with the Windows CNG TPM key storage provider (Microsoft Platform Crypto Provider) to wrap the random vault header key; the wrapped ciphertext and metadata are stored in the 268-byte inline CNG slot of the .sntw container header, with no external sidecar wrap file. If TPM is unavailable, Windows Hello is not configured/cancelled, or the operation fails, the app fails closed and keeps using the recovery key without silently falling back to a software KSP; you can retry later in Settings. If the account has no password or Windows Hello cannot be configured, manually enable the no-user-presence compatibility mode in Settings and retry; OOBE never enables that compatibility mode automatically, and its risks are shown in Settings.")
        : Pick(
            "Android 10+ 且已设置锁屏时可用，默认勾选。创建 Vault 并确认恢复密钥后，会弹出系统认证提示，把随机 Vault 头密钥包装进不可导出的设备 Keystore 密钥；取消或失败时仍可用恢复密钥解锁，之后可在设置中重新开启。",
            "Available on Android 10+ with a secure lockscreen; checked by default. After the vault is created and you confirm the recovery key, a system authentication prompt appears to wrap the random vault header key with a non-exportable device Keystore key. If you cancel or it fails, you can still unlock with the recovery key and turn it on later in Settings.");

    public string KeystoreOobeAutoPromptStatus => IsDesktopHost
        ? Pick(
            "正在按 OOBE 建议启用 Windows CNG/TPM 头密钥保护，请完成 Windows Hello 验证…",
            "Enabling Windows CNG/TPM header-key protection as recommended in OOBE; complete Windows Hello verification…")
        : Pick(
            "正在按 OOBE 建议启用 Android Keystore 头保护，请完成生物识别/锁屏认证…",
            "Enabling Android Keystore header protection as recommended in OOBE; complete biometric/lockscreen authentication…");

    public string OobeStartButton => Pick("开始使用", "Get started");

    // Desktop vault container location.
    public string PcRandomizeContainerDatesLabel => Pick(
        "操作容器后随机化容器文件日期（创建/修改/访问时间）",
        "Randomize container file dates after container operations (creation/modification/access times)");

    public string PcRandomizeContainerDatesHint => Pick(
        "默认启用，仅 Windows 桌面版生效。每次写入/清空 Slot、激活/更新 Base、应用 cover traffic、更新密钥包装等容器操作后，会尽力将 vault.sntw 的创建时间、最后修改时间、最后访问时间以及（Windows 支持时）变更时间随机化为过去 2–365 天内的不同时间，以掩盖真实操作时间。部分文件系统、同步盘或备份工具可能拒绝或覆盖这些时间；目录时间、NTFS 日志、快照、云同步与备份仍可能保留真实活动记录。关闭后操作容器不再修改容器文件日期。",
        "Enabled by default and effective only on Windows desktop. After container operations such as writing/clearing Slots, activating/updating Bases, applying cover traffic or updating key wraps, the app best-effort randomizes the vault.sntw creation, last-write, last-access and (where Windows supports it) change timestamps to varied times 2–365 days in the past to mask real operation times. Some filesystems, sync clients or backup tools may reject or overwrite these times; directory timestamps, NTFS logs, snapshots, cloud sync and backups may still retain real activity records. When disabled, container operations no longer change container file dates.");

    public string VaultLocationHeading => Pick("容器位置", "Vault location");

    public string VaultLocationHint => Pick(
        "可选择任意文件夹作为容器位置，Windows 容器文件名固定为 vault.sntw。选择位置使用应用内文件夹浏览器，不调用系统 Shell 文件夹对话框，也不会向系统记录最近打开的文件夹。恢复密钥、偏好设置和可选自动解锁密钥仍保存在本机应用数据目录；Windows CNG 包装数据内联在 .sntw 容器头中，随容器文件移动。切换容器位置会释放当前已解锁会话，并需要在新位置重新解锁或创建 Vault。",
        "Choose any folder for the container; on Windows the file name is always vault.sntw. Folder selection uses the in-app browser, not the Windows Shell folder dialog, so it does not add the container folder to Shell/Common Dialog recent-folder history. The recovery key, preferences and optional auto-unlock key remain in the local app data directory; Windows CNG wrap data is inline in the .sntw container header and moves with the container file. Switching locations releases the currently unlocked session and requires unlocking or creating a vault at the new location.");

    public string VaultLocationChooseButton => Pick("选择容器文件夹…", "Choose container folder…");

    public string VaultLocationDoNotPersistLabel => Pick(
        "不在本机持久化记录容器位置（每次启动手动选择）",
        "Do not persist the container location (choose it manually every launch)");

    public string VaultLocationDoNotPersistHint => Pick(
        "勾选后会立即覆盖并删除本机保存的容器路径文件，只保留“不保存位置”这一布尔设置。每次启动都必须重新选择容器文件夹；当前会话仍使用已选位置。应用内选择器不保存上次文件夹，也不写 Shell MRU/最近位置历史。",
        "When checked, any locally stored container path file is overwritten and deleted immediately; only the \"do not persist location\" boolean setting is kept. Every launch requires choosing the container folder again. The current session keeps its chosen path. The in-app picker does not remember the last folder and does not write Shell MRU/recent-location history.");

    public string VaultLocationRequiredTitle => Pick("选择 Vault 容器位置", "Choose vault container location");

    public string VaultLocationRequiredHint => Pick(
        "已启用“不在本机持久化记录容器位置”。请选择包含 vault.sntw 的文件夹以打开现有 Vault，或选择文件夹创建新 Vault；每次启动都会重新询问。",
        "Persisting the container location is disabled. Choose the folder containing vault.sntw to open an existing vault, or choose a folder to create a new vault. You will be asked again on every launch.");

    public string VaultLocationPickerTitle => Pick("选择容器文件夹", "Choose container folder");

    public string VaultLocationPickerHint => Pick(
        "应用内文件夹浏览器：不调用 Shell 文件对话框，不记录历史或上次打开位置。可直接在路径栏输入或粘贴文件夹路径。",
        "In-app folder browser: no Shell file dialog, no history or last-folder record. You can type or paste a folder path in the path box.");

    public string VaultLocationPickerDrivesLabel => Pick("驱动器", "Drive");

    public string VaultLocationPickerPathLabel => Pick("文件夹路径", "Folder path");

    public string VaultLocationPickerGoButton => Pick("转到", "Go");

    public string VaultLocationPickerUpButton => Pick("上一级", "Up");

    public string VaultLocationPickerOpenSelectedButton => Pick("进入所选文件夹", "Open selected folder");

    public string VaultLocationPickerSelectButton => Pick("选择当前文件夹", "Select this folder");

    public string VaultLocationPickerInvalidPath => Pick("无法打开该文件夹，请检查路径或访问权限。", "Cannot open that folder. Check the path or access permissions.");

    public string VaultLocationUnavailable => Pick("当前平台不支持选择容器位置。", "Selecting a container location is not supported on this platform.");

    public string VaultLocationSelectionFailed => Pick("选择容器位置失败或已取消。", "Container location selection failed or was cancelled.");

    public string VaultLocationInvalidSelection => Pick("所选容器位置无效。", "The selected container location is invalid.");

    public string VaultLocationSwitchedRelock => Pick("已切换容器位置，请在新位置重新解锁 Vault。", "Container location changed. Unlock the vault at the new location.");

    public string VaultLocationSwitchedCreate => Pick("已切换容器位置，请在新位置创建 Vault。", "Container location changed. Create a vault at the new location.");

    public string VaultLocationRequiredToCreate => Pick("请先选择容器位置。", "Choose a container location first.");

    public string VaultLocationEphemeralOnHint => Pick(
        "已关闭容器位置持久化并删除本机保存的路径；当前会话继续使用已选位置，下次启动需手动选择。",
        "Container location persistence is off and the locally stored path was deleted. The current session keeps its chosen path; the next launch will ask again.");

    public string VaultLocationEphemeralOffHint => Pick(
        "已开启容器位置持久化；下次启动将使用当前容器位置。",
        "Container location persistence is on; the next launch will use the current container location.");

    // About.
    public string AboutTitle => Pick("关于 Shot No Track", "About Shot No Track");

    public string VersionText => Pick($"版本 {AppInfo.Version}", $"Version {AppInfo.Version}");

    public string AboutDescription => Pick(
        "本地优先的合理推诿存储相机原型。",
        "A local-first plausible-deniability storage camera prototype.");

    public string AboutLicenseHeading => Pick("许可", "License");

    public string LicenseSummary => Pick(
        "核心：LGPL-3.0-or-later · 界面/外壳：WinFunan Partial Licence v1.1",
        "Core: LGPL-3.0-or-later · UI/shell: WinFunan Partial Licence v1.1");

    public string LanguageLabel => Pick("界面语言", "Language");

    public string AboutPrivacyButton => Pick("隐私政策", "Privacy policy");

    public string CloseButton => Pick("关闭", "Close");

    // Settings.
    public string SettingsTitle => Pick("设置", "Settings");

    public string StartupScreenHeading => Pick("启动时进入", "Screen on launch");

    public string StartupScreenHint => Pick(
        "设置将在下次启动 App 时生效。",
        "Takes effect the next time the app launches.");

    public string StartupMainOption => Pick("主界面", "Main screen");

    public string StartupCameraOption => Pick("拍摄界面", "Camera");

    public string StartupCurrentMain => Pick("当前：主界面", "Current: Main screen");

    public string StartupCurrentCamera => Pick("当前：拍摄界面", "Current: Camera");

    // v4 header protection / recovery key.
    public string KeystoreHeaderLabel => IsDesktopHost
        ? Pick(
            "使用 Windows CNG/TPM 保护 Vault 头密钥",
            "Use Windows CNG/TPM protection for the vault header key")
        : Pick(
            "使用 Keystore 生物识别/锁屏解锁 Vault 头",
            "Use Android Keystore biometric/lockscreen unlock for the vault header");

    public string CngNoPresenceCompatibilityLabel => Pick(
        "兼容模式：允许无用户在场确认使用 CNG/TPM（有风险）",
        "Compatibility mode: allow CNG/TPM without user-presence confirmation (risky)");

    public string CngNoPresenceCompatibilityHint => Pick(
        "仅用于账户未设置密码、Windows Hello 未配置或无法弹出用户在场确认的测试/特殊环境。开启后，启用或解锁 Windows CNG/TPM 头密钥不会再弹出 Windows Hello/PIN 验证；同一用户会话中的恶意进程、远程控制工具或无人值守环境可直接调用 CNG 密钥，应用级用户在场门控失效，保护强度明显弱于离线保存恢复密钥。该选项仍只允许 TPM Platform Crypto Provider，不会启用或回退到软件 KSP；OOBE 自动推荐启用流程不会自动开启本兼容模式，需要时请先在设置中手动勾选后再启用 CNG。仅在可信设备上自担风险使用。",
        "Only for test/special environments where the account has no password, Windows Hello is not configured, or the presence prompt cannot be shown. When on, enabling or unlocking the Windows CNG/TPM header key no longer shows Windows Hello/PIN verification; a malicious process in the same user session, remote-control tooling, or an unattended environment can invoke the CNG key directly, so application-level user-presence gating is lost and protection is clearly weaker than an offline recovery key. This option still allows only the TPM Platform Crypto Provider and never enables or falls back to a software KSP. The OOBE automatic recommended-enable flow does not turn on this compatibility mode; enable it manually in Settings before enabling CNG. Use only on trusted devices and at your own risk.");

    public string CngNoPresenceActiveWarning => Pick(
        "警告：CNG 兼容模式已开启，解锁时不会要求 Windows Hello 用户在场确认。",
        "Warning: CNG compatibility mode is on; unlocking will not require Windows Hello user-presence confirmation.");

    public string KeystoreHeaderHint => IsDesktopHost
        ? Pick(
            "默认关闭，可在设置中主动开启；若在 OOBE 保留“推荐启用”勾选，则会在首次创建 Vault 并确认恢复密钥后自动开启。开启和每次解锁前都会弹出 Windows Hello 验证，通过后使用 Windows CNG 的 TPM 密钥存储提供程序（Microsoft Platform Crypto Provider）生成不可导出的 RSA-2048 持久密钥，并用 RSA-OAEP-SHA256 包装随机 Vault 头密钥：认证明文为 44 字节（载荷版本、provider、10 字节随机令牌、32 字节头密钥）。上述版本、provider、令牌和 256 字节 RSA 密文一起内联保存在 .sntw 容器头的 268 字节 CNG 槽中，不生成外部 vault_header.cngwrap 文件；CNG 非导出私钥本身仍保存在 TPM/CNG 密钥存储中，不能也不会写入容器。仅支持 TPM；TPM 不可用、密钥创建失败或 Windows Hello 未配置/取消/失败时 fail-closed 并回退恢复密钥输入，不会静默降级到软件 KSP。注意：Windows Hello 门控属于应用级用户存在认证，同用户恶意进程仍可能直接调用 CNG 密钥接口（微软 KSP 不保证跨进程/每次操作的全新授权）；这比恢复密钥离线保存弱。CNG 槽被篡改、容器被替换为不匹配的 CNG 槽或密钥失效时会回退恢复密钥。关闭设置会用随机字节覆盖 .sntw 中的 CNG 槽并删除 CNG 密钥，之后新进程启动需要恢复密钥。CNG 槽写入不是 WAL 事务，异常断电可能损坏槽并需要恢复密钥；当前为单 Vault 设计，固定使用一个 CNG 密钥名，但包装数据随 .sntw 容器保存。若账户未设置密码或 Windows Hello 无法配置，可在下方开启“无用户在场确认兼容模式”后重试；该模式风险已在界面提示。",
            "Disabled by default and can be turned on manually in Settings; if you keep the recommended OOBE option checked, it is enabled automatically after the first vault is created and its recovery key is confirmed. Enabling and every unlock require a Windows Hello verification. After verification, a non-exportable persisted RSA-2048 key is created through the Windows CNG TPM key storage provider (Microsoft Platform Crypto Provider) and wraps the random vault header key with RSA-OAEP-SHA256; the authenticated plaintext is 44 bytes (payload version, provider, 10-byte random token and 32-byte header key). That version, provider, token and the 256-byte RSA ciphertext are stored inline together in the 268-byte CNG slot of the .sntw container header, with no external vault_header.cngwrap file; the non-exportable CNG private key itself remains in the TPM/CNG key storage provider and is never written to the container. Only TPM is supported: if TPM is unavailable, key creation fails, or Windows Hello is not configured/cancelled/fails, the app fails closed to recovery-key entry and does not silently downgrade to a software KSP. Note: the Windows Hello gate is an application-level user-presence check; a malicious same-user process may still call the CNG key APIs directly (Microsoft KSPs do not guarantee fresh cross-process per-operation authorization), so this is weaker than keeping the recovery key offline. A tampered CNG slot, a mismatched slot or an invalidated key falls back to recovery-key entry. Turning this off overwrites the .sntw CNG slot with random bytes and deletes the CNG key, and new process launches then require the recovery key. Writing the CNG slot is not a WAL transaction; an unexpected power loss may corrupt the slot and require the recovery key. The current design is single-vault with one fixed CNG key name, while the wrap data travels inside the .sntw container. If the account has no password or Windows Hello cannot be configured, enable the no-user-presence compatibility mode below and retry; its risks are shown in the UI.")
        : Pick(
            "默认关闭，可由你在设置中主动开启；若在 OOBE 保留“推荐启用”勾选，则会在首次创建 Vault 并确认恢复密钥后自动弹出认证并开启。开启后会生成不可导出的设备 Keystore 密钥（要求生物识别或锁屏认证），用它包装随机 Vault 头密钥；严格绑定本机。认证取消、失败或密钥失效时，会回退到恢复密钥输入。关闭设置会删除 Keystore 密钥，之后新进程启动需要输入恢复密钥。注意：这是可用性折中，不是应用内每次操作都重新认证——认证后同一进程 15 分钟内会复用内存中的头密钥缓存；Android 10 使用 30 秒有效期 Keystore 密钥并在认证后立即使用，Android 11+ 才使用按次 CryptoObject 绑定。Keystore 包装槽写入不是 WAL 事务，写入中异常断电可能损坏包装槽并需要恢复密钥。当前为单 Vault 设计，固定使用一个 Keystore 别名。",
            "Disabled by default and can be turned on manually in Settings; if you keep the recommended OOBE option checked, it is enabled automatically with an authentication prompt after the first vault is created and its recovery key is confirmed. When enabled, a non-exportable device Keystore key (requiring biometric or lockscreen authentication) wraps the random vault header key; this is strictly bound to this device. If authentication is cancelled/fails or the key is invalidated, the app falls back to recovery-key entry. Turning this off deletes the Keystore key, and new process launches then require the recovery key. Note: this is an availability trade-off, not per-operation app authentication — after successful auth the in-memory header-key cache is reused for 15 minutes in the same process. Android 10 uses a 30-second auth-validity Keystore key used immediately after auth, while Android 11+ uses per-use CryptoObject binding. Writing the Keystore wrap slot is not a WAL transaction; a power loss during that write may corrupt the slot and require the recovery key. The current design is single-vault with one fixed Keystore alias.");

    public string KeystoreEnableButton => IsDesktopHost
        ? Pick("开启 CNG/TPM 密钥保护", "Enable CNG/TPM key protection")
        : Pick("开启 Keystore 解锁", "Enable Keystore unlock");

    public string KeystoreDisableButton => IsDesktopHost
        ? Pick("关闭 CNG/TPM 密钥保护", "Disable CNG/TPM key protection")
        : Pick("关闭 Keystore 解锁", "Disable Keystore unlock");

    public string KeystoreStatusEnabled => IsDesktopHost
        ? Pick(
            "当前状态：已开启（Vault 头密钥由 Windows CNG/TPM 密钥包装）",
            "Current status: enabled (vault header key wrapped by a Windows CNG/TPM key)")
        : Pick("当前状态：已开启", "Current status: enabled");

    public string KeystoreStatusEnabledWithProvider(string providerName, bool hardwareBacked) => IsDesktopHost
        ? Pick(
            $"当前状态：已开启（{(hardwareBacked ? "硬件支持" : "软件回退")}：{providerName}）",
            $"Current status: enabled ({(hardwareBacked ? "hardware-backed" : "software fallback")}: {providerName})")
        : Pick("当前状态：已开启", "Current status: enabled");

    public string WindowsHelloPromptWrap => Pick(
        "验证 Windows Hello 以启用 Windows CNG/TPM 头密钥保护",
        "Verify Windows Hello to enable Windows CNG/TPM header-key protection");

    public string WindowsHelloPromptUnwrap => Pick(
        "验证 Windows Hello 以解锁 Vault 头",
        "Verify Windows Hello to unlock the vault header");

    public string KeystoreStatusDisabled => Pick(
        "当前状态：已关闭（新进程启动时需输入恢复密钥）",
        "Current status: disabled (recovery key required on each new process launch)");

    public string KeystoreUnavailable => IsDesktopHost
        ? Pick(
            "此设备不支持 Windows CNG/TPM 密钥保护（需要可用的 TPM Platform Crypto Provider 与 Windows Hello）。",
            "Windows CNG/TPM key protection is not available on this device (requires a usable TPM Platform Crypto Provider and Windows Hello).")
        : Pick(
            "此设备不支持 Keystore 生物识别/锁屏认证（需要 Android 10+ 且已设置锁屏）。",
            "Keystore biometric/lockscreen authentication is not available on this device (requires Android 10+ with a secure lockscreen).");

    public string KeystoreEnabled => IsDesktopHost
        ? Pick(
            "已开启 Windows CNG/TPM 密钥保护，Vault 头密钥已由 TPM 密钥包装；之后每次解锁需要 Windows Hello 验证。",
            "Windows CNG/TPM key protection enabled. The vault header key is now wrapped by a TPM key; every future unlock requires Windows Hello verification.")
        : Pick(
            "已开启 Keystore 解锁，Vault 头密钥已由设备 Keystore 包装。",
            "Keystore unlock enabled. The vault header key is now wrapped by the device Keystore.");

    public string KeystoreDisabled => IsDesktopHost
        ? Pick(
            "已关闭 Windows CNG/TPM 密钥保护，已用随机字节覆盖 .sntw 中的 CNG 槽并删除 CNG 密钥；后续新进程启动将回退到恢复密钥。",
            "Windows CNG/TPM key protection disabled; the CNG slot in the .sntw container was overwritten with random bytes and the CNG key was deleted. Future new process launches will fall back to the recovery key.")
        : Pick(
            "已关闭 Keystore 解锁并删除设备密钥；后续新进程启动将回退到恢复密钥。",
            "Keystore unlock disabled and the device key was deleted. Future new process launches will fall back to the recovery key.");

    public string KeystoreToggleFailed => IsDesktopHost
        ? Pick(
            "切换 Windows CNG 密钥保护失败，请重试或继续使用恢复密钥。",
            "Failed to change Windows CNG key protection; please try again or keep using the recovery key.")
        : Pick(
            "切换 Keystore 解锁失败，请重试。",
            "Failed to change Keystore unlock; please try again.");

    public string LegacyKeystoreRebindPromptStatus => Pick(
        "检测到旧版 Keystore 绑定，正在重新认证并升级为按次认证绑定…",
        "Legacy Keystore binding detected; authenticating again to upgrade it to per-use binding…");

    public string LegacyKeystoreRebound => Pick(
        "已将旧版 Keystore 绑定升级为按次认证绑定。",
        "The legacy Keystore binding was upgraded to per-use authentication.");

    public string LegacyKeystoreRebindFailedFallback => Pick(
        "Keystore 绑定升级未完成；请使用恢复密钥解锁 Vault，随后可在设置中重新启用 Keystore。",
        "Keystore binding upgrade did not complete; unlock the vault with the recovery key, then re-enable Keystore in Settings.");

    public string KeystoreToggleCancelled => IsDesktopHost
        ? Pick(
            "Windows Hello 验证已取消或失败，未开启 CNG/TPM 密钥保护；仍可使用恢复密钥解锁。",
            "Windows Hello verification was cancelled or failed; CNG/TPM key protection was not enabled. You can still unlock with the recovery key.")
        : Pick(
            "已取消 Keystore 认证，未开启 Keystore 解锁；仍可使用恢复密钥解锁。",
            "Keystore authentication was cancelled; Keystore unlock was not enabled. You can still unlock with the recovery key.");

    public string KeystoreAuthPromptStatus => IsDesktopHost
        ? Pick(
            "正在等待 Windows Hello 验证并包装/解包 Vault 头密钥…",
            "Waiting for Windows Hello verification and wrapping/unwrapping the vault header key…")
        : Pick(
            "正在验证生物识别或锁屏…",
            "Verifying biometric or lockscreen credentials…");

    public string KeystorePromptTitle => Pick("解锁 Vault 头", "Unlock vault header");

    public string KeystorePromptSubtitle => Pick(
        "验证生物识别或锁屏凭据",
        "Verify biometric or lockscreen credentials");

    public string KeystoreAuthCancelledFallback => IsDesktopHost
        ? Pick(
            "Windows Hello 验证已取消或失败，请输入恢复密钥恢复 Vault 头。",
            "Windows Hello verification was cancelled or failed. Enter the recovery key to restore the vault header.")
        : Pick(
            "认证已取消或失败，请输入恢复密钥恢复 Vault 头。",
            "Authentication was cancelled or failed. Enter the recovery key to restore the vault header.");

    public string KeystoreUnlockFailedFallback => IsDesktopHost
        ? Pick(
            "Windows Hello 或 CNG/TPM 密钥解锁失败，请输入恢复密钥。",
            "Windows Hello or CNG/TPM key unlock failed. Enter the recovery key.")
        : Pick(
            "Keystore 解锁失败，请输入恢复密钥。",
            "Keystore unlock failed. Enter the recovery key.");

    public string KeystoreUnlockButton => IsDesktopHost
        ? Pick("使用 CNG/TPM 密钥解锁", "Use CNG/TPM key unlock")
        : Pick("使用 Keystore 解锁", "Use Keystore unlock");

    public string LocalAutoUnlockLabel => IsDesktopHost
        ? Pick(
            "便捷自动解锁（不需要每次输入恢复密钥）",
            "Convenient auto-unlock (no recovery-key prompt on launch)")
        : Pick(
            "便捷自动解锁（不启用 Keystore，也不需要输入恢复密钥）",
            "Convenient auto-unlock (no Keystore, no recovery-key prompt)");

    public string LocalAutoUnlockHint => IsDesktopHost
        ? Pick(
            "默认关闭。若你不想每次新进程启动都输入恢复密钥，可以主动开启此便捷模式：应用会在本机应用数据目录保存一把随机本地密钥，并用它包装 Vault 头密钥，之后启动会自动打开 Vault 头。注意：这是为了便捷而做的安全妥协，后果自担——任何能读取本机应用私有数据的人（同账户恶意软件、备份/取证提取等）都可以绕过恢复密钥解锁 Vault 头；删除本地密钥后会丢失自动解锁能力，需要恢复密钥兜底。恢复密钥仍建议妥善保存（Base 仍需各自密码）。",
            "Off by default. If you do not want to enter the recovery key on every new process launch, you can explicitly enable this convenience mode: the app stores a random local key in the local app data directory and uses it to wrap the vault header key, so future launches open the vault header automatically. Warning: this is a convenience trade-off with consequences you bear yourself — anyone who can read the app's private data (malware running as the same user, backup/forensic extraction, etc.) can bypass the recovery key to unlock the vault header; removing the local key loses auto-unlock and requires the recovery key as fallback. Keeping the recovery key safe is still recommended (bases still require their own passwords).")
        : Pick(
            "默认关闭。若你不想启用 Keystore，又不想每次新进程启动都输入恢复密钥，可以主动开启此便捷模式：应用会在私有目录保存一把随机本地密钥，并用它包装 Vault 头密钥，之后启动会自动打开 Vault 头。注意：这是为了便捷而做的安全妥协，后果自担——任何能读取应用私有数据的人（Root、备份/取证提取、同沙箱恶意软件等）都可以绕过恢复密钥解锁 Vault 头；卸载或清除数据后本地密钥会丢失，需要恢复密钥兜底。启用此模式需要先关闭 Keystore 解锁；开启 Keystore 也会自动关闭并清除此模式。恢复密钥仍建议妥善保存（Base 仍需各自密码）。",
            "Off by default. If you do not want Keystore unlock and do not want to enter the recovery key on every new process launch, you can explicitly enable this convenience mode: the app stores a random local key in its private directory and uses it to wrap the vault header key, so future launches open the vault header automatically. Warning: this is a convenience trade-off with consequences you bear yourself — anyone who can read the app's private data (root, backup/forensic extraction, malware in the same sandbox, etc.) can bypass the recovery key to unlock the vault header; uninstalling or clearing app data loses the local key, requiring the recovery key as fallback. Enabling this mode requires Keystore unlock to be disabled; enabling Keystore automatically disables and clears this mode. Keeping the recovery key safe is still recommended (bases still require their own passwords).");

    public string LocalAutoUnlockEnableButton => Pick(
        "开启便捷自动解锁",
        "Enable convenient auto-unlock");

    public string LocalAutoUnlockDisableButton => Pick(
        "关闭便捷自动解锁",
        "Disable convenient auto-unlock");

    public string LocalAutoUnlockStatusEnabled => IsDesktopHost
        ? Pick(
            "当前状态：已开启（启动时自动打开 Vault 头；自担风险）",
            "Current status: enabled (auto-opens the vault header on launch; use at your own risk)")
        : Pick(
            "当前状态：已开启（不启用 Keystore 时自动打开 Vault 头；自担风险）",
            "Current status: enabled (auto-opens vault header when Keystore is disabled; use at your own risk)");

    public string LocalAutoUnlockStatusDisabled => IsDesktopHost
        ? Pick(
            "当前状态：已关闭（新进程启动需要恢复密钥或启用其他自动解锁方式）",
            "Current status: disabled (new process launches require the recovery key or another unlock method)")
        : Pick(
            "当前状态：已关闭（不启用 Keystore 时新进程启动需要恢复密钥）",
            "Current status: disabled (new process launches require the recovery key when Keystore is disabled)");

    public string LocalAutoUnlockEnableNeedsKeystoreOff => IsDesktopHost
        ? Pick(
            "请先关闭 Windows CNG 密钥保护，再开启便捷自动解锁。",
            "Disable Windows CNG key protection before enabling convenient auto-unlock.")
        : Pick(
            "请先关闭 Keystore 解锁，再开启便捷自动解锁。",
            "Disable Keystore unlock before enabling convenient auto-unlock.");

    public string LocalAutoUnlockEnabledStatus => IsDesktopHost
        ? Pick(
            "已开启便捷自动解锁；下次启动将自动打开 Vault 头（安全妥协，后果自担）。",
            "Convenient auto-unlock enabled. Future launches will auto-open the vault header (security trade-off; use at your own risk).")
        : Pick(
            "已开启便捷自动解锁；下次启动将在不启用 Keystore 的情况下自动打开 Vault 头（安全妥协，后果自担）。",
            "Convenient auto-unlock enabled. Future launches will auto-open the vault header without Keystore (security trade-off; use at your own risk).");

    public string LocalAutoUnlockDisabledStatus => IsDesktopHost
        ? Pick(
            "已关闭便捷自动解锁并清除本地密钥；之后新进程启动需要恢复密钥或使用其他解锁方式。",
            "Convenient auto-unlock disabled and the local key was cleared. Future new process launches will require the recovery key or another unlock method.")
        : Pick(
            "已关闭便捷自动解锁并清除本地密钥；之后不启用 Keystore 时新进程启动需要恢复密钥。",
            "Convenient auto-unlock disabled and the local key was cleared. Future new process launches without Keystore will require the recovery key.");

    public string LocalAutoUnlockToggleFailed => Pick(
        "切换便捷自动解锁失败，请重试。",
        "Failed to change convenient auto-unlock; please try again.");

    public string LocalAutoUnlockFailedFallback => Pick(
        "便捷自动解锁失败（本地密钥缺失或不匹配），请输入恢复密钥。",
        "Convenient auto-unlock failed (local key missing or mismatched). Enter the recovery key.");

    public string LocalAutoUnlockConfirmTitle => Pick(
        "开启便捷自动解锁？",
        "Enable convenient auto-unlock?");

    public string LocalAutoUnlockConfirmWarning => IsDesktopHost
        ? Pick(
            "这是为了便捷而做的安全妥协，后果自担：\n\n" +
            "• 应用会把一把随机本地密钥保存在本机应用数据目录，并用它包装 Vault 头密钥；\n" +
            "• 之后启动时无需输入恢复密钥，即可自动恢复 Vault 头；\n" +
            "• 任何能读取本机应用私有数据的人（同账户恶意软件、备份或取证提取等）都可以绕过恢复密钥保护；\n" +
            "• 删除本地密钥后，只能使用你保存的外部恢复密钥；\n" +
            "• 恢复密钥仍然只恢复 Vault 头，Base 密码仍用于保护各 Base 私钥。\n\n" +
            "如果你不能接受这些风险，请取消并继续使用恢复密钥。",
            "This is a convenience trade-off with consequences you bear yourself:\n\n" +
            "• The app stores a random local key in the local app data directory and uses it to wrap the vault header key;\n" +
            "• Future launches will auto-restore the vault header without entering the recovery key;\n" +
            "• Anyone who can read the app's private data (malware running as the same user, backup/forensic extraction, etc.) can bypass recovery-key protection;\n" +
            "• Removing the local key leaves only your externally saved recovery key;\n" +
            "• The recovery key still only restores the vault header; base passwords still protect each base's private key.\n\n" +
            "If you cannot accept these risks, cancel and keep using the recovery key.")
        : Pick(
            "这是为了便捷而做的安全妥协，后果自担：\n\n" +
            "• 应用会把一把随机本地密钥保存在自己的私有目录，并用它包装 Vault 头密钥；\n" +
            "• 之后启动时无需 Keystore 认证，也无需输入恢复密钥，即可自动恢复 Vault 头；\n" +
            "• 任何能读取应用私有数据的人（Root、备份或取证提取、同沙箱恶意软件等）都可以绕过恢复密钥保护；\n" +
            "• 卸载应用或清除数据会丢失本地密钥，此时只能使用你保存的外部恢复密钥；\n" +
            "• 恢复密钥仍然只恢复 Vault 头，Base 密码仍用于保护各 Base 私钥。\n\n" +
            "如果你不能接受这些风险，请取消并改用 Keystore 解锁或继续使用恢复密钥。",
            "This is a convenience trade-off with consequences you bear yourself:\n\n" +
            "• The app stores a random local key in its private directory and uses it to wrap the vault header key;\n" +
            "• Future launches will auto-restore the vault header without Keystore authentication or entering the recovery key;\n" +
            "• Anyone who can read the app's private data (root, backup/forensic extraction, malware in the same sandbox, etc.) can bypass recovery-key protection;\n" +
            "• Uninstalling the app or clearing app data loses the local key; only your externally saved recovery key can then restore the header;\n" +
            "• The recovery key still only restores the vault header; base passwords still protect each base's private key.\n\n" +
            "If you cannot accept these risks, cancel and use Keystore unlock or keep using the recovery key.");

    public string LocalAutoUnlockConfirmCheckbox => Pick(
        "我了解这是便捷性妥协，后果由我自行承担",
        "I understand this is a convenience trade-off and accept the consequences myself");

    public string LocalAutoUnlockConfirmButton => Pick(
        "确认开启（自担风险）",
        "Enable anyway (at my own risk)");

    public string RecoveryUnlockTitle => Pick("解锁 Vault 头", "Unlock vault header");

    public string RecoveryUnlockDescription => IsDesktopHost
        ? Pick(
            "Vault 文件不再包含明文结构头。请输入创建 Vault 时保存在外部的恢复密钥来恢复头密钥；如果已在设置中开启 Windows CNG/TPM 密钥保护，也可以使用 CNG/TPM 解锁（需要 Windows Hello 验证）。恢复密钥只恢复 Vault 头，Base 仍需各自的密码。",
            "The vault file no longer contains a plaintext structural header. Enter the external recovery key you saved when creating the vault to restore the header key; if you enabled Windows CNG/TPM key protection in Settings, you can unlock with CNG/TPM instead (Windows Hello verification is required). The recovery key only restores the vault header; bases still require their own passwords.")
        : Pick(
            "Vault 文件不再包含明文结构头。请输入创建 Vault 时保存在外部的恢复密钥来恢复头密钥；如果已在设置中开启 Keystore 解锁，也可以使用生物识别/锁屏认证。恢复密钥只恢复 Vault 头，Base 仍需各自的密码。",
            "The vault file no longer contains a plaintext structural header. Enter the external recovery key you saved when creating the vault to restore the header key; if you enabled Keystore unlock in Settings, you can authenticate with biometrics/lockscreen instead. The recovery key only restores the vault header; bases still require their own passwords.");

    public string RecoveryCodePlaceholder => Pick(
        "恢复密钥（XXXX-XXXX-XXXX-…）",
        "Recovery key (XXXX-XXXX-XXXX-…)");

    public string RecoveryUnlockButton => Pick("使用恢复密钥解锁", "Unlock with recovery key");

    public string RecoveryUnlockPrompt => IsDesktopHost
        ? Pick(
            "请输入恢复密钥；如果已启用 Windows CNG/TPM 密钥保护，也可以使用 CNG 密钥解锁。",
            "Enter your recovery key, or use CNG/TPM key unlock if it is enabled.")
        : Pick(
            "请输入恢复密钥；如果已启用 Keystore 解锁，也可以使用生物识别/锁屏认证。",
            "Enter your recovery key, or use biometric/lockscreen unlock if it is enabled.");

    public string RecoveryCodeRequired => Pick("请输入恢复密钥。", "Enter a recovery key.");

    public string RecoveryUnlockFailed => Pick(
        "恢复密钥无效或 Vault 头无法解密，请检查后重试。",
        "The recovery key is invalid or the vault header cannot be decrypted; check it and try again.");

    public string RecoveryKeyDialogTitle => Pick("保存恢复密钥", "Save your recovery key");

    public string RecoveryKeyDialogDescription => IsDesktopHost
        ? Pick(
            "这是 256 位恢复密钥，仅用于恢复 Vault 头密钥。它不会以明文保存在设备中，请立即手动抄写或打印并保存到外部安全位置，或存入可信的密码管理器。应用不会把恢复密钥放入系统剪贴板；请勿自行复制到剪贴板、截图或上传到不可信位置。如果设备丢失、CNG/TPM 密钥失效或 .sntw 容器中的 CNG 包装槽损坏且没有此恢复密钥，Vault 头将无法恢复；即使持有恢复密钥，解锁 Base 仍需要对应密码。",
            "This is a 256-bit recovery key used only to restore the vault header key. It is not stored in plaintext on the device. Write it down manually or print it now and keep it somewhere safe outside the app, or store it in a trusted password manager. The app never puts the recovery key on the system clipboard; do not copy it to the clipboard yourself, screenshot it, or upload it to an untrusted place. If the device is lost, the CNG/TPM key is invalidated, or the CNG wrap slot inside the .sntw container is damaged and you do not have this key, the vault header cannot be recovered; even with the key, unlocking a base still requires its password.")
        : Pick(
            "这是 256 位恢复密钥，仅用于恢复 Vault 头密钥。它不会以明文保存在设备中，请立即手动抄写或打印并保存到外部安全位置，或存入可信的密码管理器。应用不会把恢复密钥放入系统剪贴板；请勿自行复制到剪贴板、截图或上传到不可信位置。如果设备丢失或 Keystore 失效且没有此恢复密钥，Vault 头将无法恢复；即使持有恢复密钥，解锁 Base 仍需要对应密码。",
            "This is a 256-bit recovery key used only to restore the vault header key. It is not stored in plaintext on the device. Write it down manually or print it now and keep it somewhere safe outside the app, or store it in a trusted password manager. The app never puts the recovery key on the system clipboard; do not copy it to the clipboard yourself, screenshot it, or upload it to an untrusted place. If the device is lost or the Keystore entry is invalidated and you do not have this key, the vault header cannot be recovered; even with the key, unlocking a base still requires its password.");

    public string RecoveryKeyConfirmCheckbox => Pick(
        "我已将恢复密钥保存到外部安全位置",
        "I have saved the recovery key in a safe place outside the app");

    public string RecoveryKeyConfirmButton => Pick("我已保存，继续", "Saved, continue");

    // Create-vault confirmation.
    public string CreateConfirmTitle => Pick("确认创建 Vault？", "Create vault?");

    public string CreateConfirmSummary(int bases, int slots, int slotSizeKib) => Pick(
        $"将创建：{bases} 个 Base × {slots} 个 Slot × {slotSizeKib} KiB（每个 Slot）",
        $"About to create: {bases} bases x {slots} slots x {slotSizeKib} KiB per slot");

    public string CreateConfirmSize(string humanSize, long bytes) => Pick(
        $"预计占用空间：约 {humanSize}（{bytes.ToString("N0", CultureInfo.InvariantCulture)} 字节）",
        $"Estimated disk usage: about {humanSize} ({bytes.ToString("N0", CultureInfo.InvariantCulture)} bytes)");

    public string CreateConfirmWarning => Pick(
        "Vault 文件会预先分配并填充随机数据，因此会立即占用上述磁盘空间；创建可能需要一点时间，且之后不会自动缩小。",
        "The vault file is preallocated and filled with random data, so it will occupy this disk space immediately. Creation may take a moment, and the file is not shrunk automatically afterwards.");

    public string CreateConfirmBaseCountReminder => Pick(
        "提醒：当前版本创建后暂不支持新增 Base，请确认 Base 数量足够；建议在默认随机范围内适当往大设置（超过 20 会失去默认随机范围并提示指纹/泄露风险）。",
        "Reminder: adding bases after creation is not supported yet, so make sure the base count is sufficient; prefer a larger value within the randomized default range (exceeding 20 leaves the randomized range and triggers a fingerprinting/leak warning).");

    public string CreateConfirmNonRandomWarning => Pick(
        "警告：当前参数超出了新建 Vault 的默认随机化范围（Base 数量 8–20、每 Base 16 个 Slot、Slot 大小 2–10 MiB）。固定或异常的布局/容量会更容易形成可识别的指纹，可能造成信息泄露；如无特殊需求，建议取消并改用默认随机范围。",
        "Warning: these parameters are outside the randomized defaults for a new vault (8–20 bases, 16 slots per base, 2–10 MiB per slot). Fixed or unusual layouts/capacities are easier to fingerprint and may leak information; unless you have a specific need, cancel and use the randomized range.");

    public string CreateConfirmButton => Pick("创建", "Create");

    public string CancelButton => Pick("取消", "Cancel");

    public string FormatByteSize(long bytes)
    {
        const double MiB = 1024.0 * 1024.0;
        var mib = bytes / MiB;
        return mib >= 1024.0
            ? (mib / 1024.0).ToString("0.##", CultureInfo.InvariantCulture) + " GiB"
            : mib.ToString("0.##", CultureInfo.InvariantCulture) + " MiB";
    }

    // External link confirmation.
    public string ExternalLinkTitle => Pick("打开浏览器？", "Open browser?");

    public string ExternalLinkMessage => Pick(
        "将在浏览器中打开 GitHub 上的 Shot No Track 隐私政策页面。",
        "The Shot No Track privacy policy on GitHub will open in your browser.");

    public string ExternalLinkCancelButton => Pick("取消", "Cancel");

    public string ExternalLinkOpenButton => Pick("打开浏览器", "Open browser");

    public string PrivacyPolicyUrl => IsChinese
        ? AppInfo.PrivacyPolicyUrlZh
        : AppInfo.PrivacyPolicyUrlEn;

    // Desktop camera window.
    public string DesktopCameraTitle => Pick("Shot No Track 相机（Windows）", "Shot No Track Camera (Windows)");

    public string DesktopCameraDeviceLabel => Pick("摄像头", "Camera");

    public string DesktopCameraFormatLabel => Pick("格式/分辨率", "Format / resolution");

    public string DesktopCameraTargetBaseLabel => Pick("目标 Base", "Target Base");

    public string DesktopCameraStartSlotLabel => Pick("起始 Slot", "Start slot");

    public string DesktopCameraMaxSlotsLabel => Pick("最大 Slot 数（含索引 Slot）", "Max slots (including index slot)");

    public string DesktopCameraSwitchToVideo => Pick("切换到视频模式", "Switch to video mode");

    public string DesktopCameraSwitchToPhoto => Pick("切换到照片模式", "Switch to photo mode");

    public string DesktopCameraVideoFormatNote => Pick(
        "桌面版照片会清洗 JPEG 元数据后保存；视频为无声 MJPEG AVI（保存在内存中，不写明文临时文件），导出时自动使用 .avi。",
        "Desktop photos are sanitized JPEGs; videos are silent MJPEG AVI kept in memory (no plaintext temp file) and exported with the .avi extension.");

    public string DesktopCameraStarting => Pick("正在启动摄像头…", "Starting camera…");

    public string DesktopCameraReady => Pick("摄像头已就绪。", "Camera ready.");

    public string DesktopCameraNoCamera => Pick(
        "未检测到可用摄像头（DirectShow/UVC）。可关闭窗口后使用“导入文件”。",
        "No usable camera detected (DirectShow/UVC). Close this window and use Import file instead.");

    public string DesktopCameraOpenFailed => Pick(
        "无法打开摄像头（可能被其他程序占用或设备不受支持）。",
        "Could not open the camera (busy or unsupported).");

    public string DesktopCameraDefaultFormat => Pick("默认格式", "Default format");

    public string DesktopCameraMaxSlotsHint(int maxSlots) => Pick(
        $"允许 1–{maxSlots}；视频大小受所选 Slot 预算限制（桌面版上限 64 MiB）。",
        $"Allowed 1–{maxSlots}; video size is bounded by the selected slot budget (desktop cap 64 MiB).");

    public string DesktopCameraVideoMaxSlotsInvalid(int maxSlots) => Pick(
        $"请输入 1 到 {maxSlots} 之间的整数。",
        $"Enter an integer between 1 and {maxSlots}.");

    public string DesktopCameraNoFreeSlot => Pick(
        "当前 Base 没有可用的空闲 Slot。",
        "There is no free Slot available in the current Base.");

    public string DesktopCameraFrameNotReady => Pick(
        "摄像头画面尚未就绪，请稍候重试。",
        "Camera frame is not ready yet; wait a moment and try again.");

    public string DesktopCameraJpegFailed => Pick(
        "JPEG 编码或元数据清洗失败，未保存照片。",
        "JPEG encoding or metadata sanitization failed; the photo was not saved.");

    public string DesktopCameraRecordingBudgetTooSmall => Pick(
        "所选 Slot 预算太小，无法写入视频容器；请增大最大 Slot 数或更换更大的 Slot。",
        "The selected slot budget is too small for a video container; increase the max slots or use a larger slot.");

    public string DesktopCameraRecordingFailed => Pick(
        "视频录制失败，未保存。",
        "Video recording failed; nothing was saved.");

    public string DesktopCameraRecordingLimitReached => Pick(
        "已达到所选 Slot 预算，自动停止并保存视频。",
        "The selected slot budget was reached; recording stopped and the video was saved.");

    // Android camera activity.
    public string CameraTitle => Pick("Shot No Track 相机", "Shot No Track Camera");

    public string CameraCaptureButton => Pick("拍摄", "Capture");

    public string CameraFocusButton => Pick("对焦", "Focus");

    public string CameraFocusHint => Pick("点按预览区域对焦", "Tap preview to focus");

    public string CameraModeButton(CameraCaptureMode mode) => mode == CameraCaptureMode.Video
        ? Pick("视频模式", "Video mode")
        : Pick("照片模式", "Photo mode");

    public string CameraRecordButton => Pick("录制", "Record");

    public string CameraStopButton => Pick("停止", "Stop");

    public string CameraStopNowButton => Pick("立即停止", "Stop now");

    public string CameraRecordingStatus(int seconds) => Pick(
        $"● 录制中… {seconds} 秒",
        $"● Recording… {seconds}s");

    public string CameraRecordingNearLimitStatus(
        int elapsedSeconds,
        double remainingMiB,
        int remainingSeconds) => Pick(
        $"● 即将达到限制，建议停止拍摄（已录 {elapsedSeconds} 秒，容量约剩 {remainingMiB:0.0} MiB / 时间约剩 {remainingSeconds} 秒）",
        $"● Near limit — stopping is recommended (recorded {elapsedSeconds}s, ~{remainingMiB:0.0} MiB / ~{remainingSeconds}s remaining)");

    public string CameraRecordingNearLimitToast(double remainingMiB, int remainingSeconds) => Pick(
        $"视频即将达到限制，建议尽快停止拍摄（容量约剩 {remainingMiB:0.0} MiB / 时间约剩 {remainingSeconds} 秒）。",
        $"Video is near the limit; stop recording soon (~{remainingMiB:0.0} MiB / ~{remainingSeconds}s remaining).");

    public string CameraPreparingRecording => Pick("正在准备录制…", "Preparing recording…");

    public string CameraVideoConfirmTitle => Pick(
        "确认视频起始 Slot 与最大 Slot 数",
        "Confirm video start slot & max slots");

    public string CameraVideoConfirmMessage(int baseIndex, int startSlot, int availableSlots) => Pick(
        $"即将在 Base {baseIndex:00}、起始 Slot {startSlot:00} 录制视频。\n\n" +
        $"请二次确认起始 Slot，并输入本次视频最多占用的 Slot 数（1–{availableSlots}，包括索引 Slot）。\n\n" +
        $"从 Slot {startSlot:00} 起连续占用的 Slot 中，已有数据可能被覆盖。",
        $"You are about to record video in Base {baseIndex:00}, starting at Slot {startSlot:00}.\n\n" +
        $"Confirm the starting slot and enter the maximum number of slots this video may use (1–{availableSlots}, including the index slot).\n\n" +
        $"Existing data in the consecutive slots starting at Slot {startSlot:00} may be overwritten.");

    public string CameraVideoMaxSlotsLabel => Pick(
        "最大使用 Slot 数（含索引 Slot）",
        "Max slots to use (including index slot)");

    public string CameraVideoMaxSlotsHint(int maxSlots) => Pick(
        $"输入 1–{maxSlots}",
        $"Enter 1–{maxSlots}");

    public string CameraVideoMaxSlotsInvalid(int minSlots, int maxSlots) => Pick(
        $"请输入 {minSlots} 到 {maxSlots} 之间的整数。",
        $"Enter an integer between {minSlots} and {maxSlots}.");

    public string CameraVideoEstimatePrompt(int maxSlots) => Pick(
        $"输入最大 Slot 数后显示预计可拍摄时间（1–{maxSlots}，按约 4 Mbps 估算）。",
        $"Enter the max slots to see an estimated recording time (1–{maxSlots}, estimated at ~4 Mbps).");

    public string CameraVideoEstimatedDuration(int seconds) => Pick(
        $"预计最长可拍摄约 {FormatDuration(seconds)}（按约 4 Mbps 估算，实际时长受画面内容/设备编码影响；上限 10 分钟 / 256 MiB）。",
        $"Estimated max recording time: about {FormatDuration(seconds)} (estimated at ~4 Mbps; actual duration varies with scene/encoder; capped at 10 min / 256 MiB).");

    private string FormatDuration(int seconds)
    {
        if (seconds < 60)
        {
            return IsChinese ? $"{seconds} 秒" : $"{seconds}s";
        }

        var minutes = seconds / 60;
        var remainder = seconds % 60;
        return IsChinese
            ? $"{minutes} 分 {remainder} 秒"
            : $"{minutes}m {remainder}s";
    }

    public string CameraVideoConfirmButton => Pick("确认并录制", "Confirm & record");

    public string CameraVideoOverflowTitle => Pick(
        "视频超出已确认的 Slot 上限",
        "Video exceeded the confirmed slot limit");

    public string CameraVideoOverflowMessage(
        int baseIndex,
        int indexSlot,
        int allowedSlots,
        int requiredSlots,
        int neededExtra) => Pick(
        $"当前视频约需 {requiredSlots} 个 Slot，已确认 {allowedSlots} 个（Base {baseIndex:00}，索引 Slot {indexSlot:00}）。\n\n" +
        $"请勾选额外使用的 Slot（至少 {neededExtra} 个，不要求连续）；未勾选的 Slot 不会被写入。\n" +
        "被勾选 Slot 中的已有数据可能被覆盖，请确认后再继续。",
        $"The current video needs about {requiredSlots} slot(s); {allowedSlots} are confirmed (base {baseIndex:00}, index slot {indexSlot:00}).\n\n" +
        $"Check the extra slots to use (at least {neededExtra}, no contiguity required); unchecked slots are not written.\n" +
        "Existing data in checked slots may be overwritten; confirm before continuing.");

    public string CameraVideoOverflowNoSpace(int neededExtra, int availableExtra) => Pick(
        $"当前 Base 只有 {availableExtra} 个额外可用 Slot，少于所需的 {neededExtra} 个；无法继续录制，只能停止并丢弃本次录制。",
        $"This base has only {availableExtra} extra available slot(s), fewer than the required {neededExtra}; recording cannot continue and must be stopped/discarded.");

    public string CameraVideoOverflowConfirmButton => Pick("追加并继续", "Add slots & continue");

    public string CameraVideoOverflowSelectEnough(int neededExtra) => Pick(
        $"请至少勾选 {neededExtra} 个额外 Slot。",
        $"Select at least {neededExtra} extra slot(s).");

    public string CameraVideoOverflowAdded(int addedSlots, int totalSlots) => Pick(
        $"已追加 {addedSlots} 个 Slot（当前最多使用 {totalSlots} 个），继续录制。",
        $"Added {addedSlots} slot(s) (current max {totalSlots} slot(s)); recording continues.");

    public string CameraVideoStopDiscardButton => Pick("停止并丢弃", "Stop & discard");

    public string CameraRecordingDiscarded => Pick(
        "已停止并丢弃本次录制。",
        "Recording stopped and discarded.");

    public string CameraVideoFinalizeError => Pick(
        "视频录制失败，未保存该视频。",
        "Video recording failed; the video was not saved.");

    public string CameraPermissionDenied => Pick("相机权限被拒绝。", "Camera permission denied.");

    public string CameraStartFailed => Pick(
        "相机启动失败，请检查相机权限后重试。",
        "Camera start failed; check camera permission and try again.");

    // Status messages.
    public string StatusReady => Pick("就绪。", "Ready.");

    public string VaultPathUnavailable => Pick(
        "Vault 存储路径不可用，请检查应用存储状态。",
        "The vault storage path is unavailable; check the app's storage state.");

    public string VaultConfigMustBeIntegers => Pick(
        "Base 数量、每个 Base 的 Slot 数和 Slot 大小必须是整数。",
        "Base count, slots per base and slot size must be integers.");

    public string InvalidVaultLayout => Pick(
        "Vault 布局参数无效，请检查 Base 数量、Slot 数量和 Slot 大小是否在允许范围内。",
        "Invalid vault layout parameters; check the base count, slots per base and slot size limits.");

    public string NoVaultYet => Pick(
        "尚未创建 Vault，请先创建一个。",
        "No vault yet. Create one to begin.");

    public string ExistingVaultOpened(int bases, int slots, int slotSizeKib) => Pick(
        $"已打开现有 Vault：{bases} 个 Base × {slots} 个 Slot × {slotSizeKib} KiB。请选择 Base 并输入密码。",
        $"Existing vault opened: {bases} bases x {slots} slots x {slotSizeKib} KiB. Select a base and enter its password.");

    public string CouldNotOpenExistingVault => Pick(
        "无法打开现有 Vault，请重试或检查存储状态。",
        "Could not open the existing vault; try again or check the storage state.");

    public string UnlockVaultFirst => Pick(
        "请先解锁 Vault 头。",
        "Unlock the vault header first.");

    public string PasswordForBase00First => Pick(
        "请先为 Base 00 输入密码。",
        "Enter a password for base 00 first.");

    public string CreatedVault(int bases, int slots, int slotSizeKib) => Pick(
        $"已创建 {bases} 个 Base × {slots} 个 Slot × {slotSizeKib} KiB。Base 00 已使用你的密码激活；其他 Base 使用已丢弃的密钥。",
        $"Created {bases} bases x {slots} slots x {slotSizeKib} KiB. Base 00 is activated with your password; the other bases use discarded keys.");

    public string CreateFailed => Pick(
        "创建 Vault 失败，请重试；如问题持续请检查可用存储空间。",
        "Failed to create the vault; try again, and check free storage if the problem persists.");

    public string CreateOrOpenVaultFirst => Pick(
        "请先创建或打开 Vault。",
        "Create or open a vault first.");

    public string SelectBaseFirst => Pick(
        "请先选择一个 Base。",
        "Select a base first.");

    public string EnterPasswordForThisBase => Pick(
        "请输入此 Base 的密码。",
        "Enter a password for this base.");

    public string EnterThePasswordForThisBase => Pick(
        "请输入此 Base 的密码。",
        "Enter the password for this base.");

    public string BaseRekeyed(int baseIndex) => Pick(
        $"Base {baseIndex:00} 已重新生成密钥。激活前写入的内容按设计已永久不可恢复。",
        $"Base {baseIndex:00} re-keyed. Any content written before activation is now unrecoverable by design.");

    public string ActivationFailed => Pick(
        "激活 Base 失败，请重试。",
        "Base activation failed; please try again.");

    public string BaseUnlockedNoSlots(int baseIndex) => Pick(
        $"Base {baseIndex:00} 已解锁，未发现已用 Slot。",
        $"Base {baseIndex:00} unlocked. No used slots were found.");

    public string BaseUnlocked(int baseIndex, int usedSlots) => Pick(
        $"Base {baseIndex:00} 已解锁，发现 {usedSlots} 个已用 Slot。",
        $"Base {baseIndex:00} unlocked. {usedSlots} used slot(s).");

    public string WrongPasswordOrUnactivated => Pick(
        "密码错误，或此 Base 从未激活。",
        "Wrong password, or this base was never activated.");

    public string UnlockFailed => Pick(
        "解锁失败，请检查密码后重试。",
        "Unlock failed; check the password and try again.");

    public string SlotIndexRange(int maxIndex) => Pick(
        $"Slot 索引必须在 0 到 {maxIndex} 之间。",
        $"Slot index must be between 0 and {maxIndex}.");

    public string PayloadTooLarge(int payloadBytes, int capacity) => Pick(
        $"内容过大（{payloadBytes} 字节）；此 Vault 的 Slot 容量为 {capacity} 字节。",
        $"Payload is too large ({payloadBytes} bytes); this vault's slot capacity is {capacity} bytes.");

    public string WriteSlotProtectionHint => Pick(
        "提示：写入文本仅允许空 Slot；索引 Slot、媒体分片 Slot 和已有内容的 Slot 都不会被覆盖，请先清空或改用空 Slot。",
        "Note: text writes only go to empty slots; index slots, media shard slots, and occupied slots are never overwritten. Clear a slot or choose an empty one first.");

    public string WriteBlockedIndexSlot(int slotIndex) => Pick(
        $"已阻止写入：Slot {slotIndex:00} 是分片媒体的索引 Slot，覆盖它会破坏由它索引的图片/视频。请改用其他 Slot（该媒体的分片 Slot 同样受保护）。",
        $"Write blocked: slot {slotIndex:00} is an index slot for sharded media; overwriting it would corrupt the photo/video it indexes. Use another slot (its shard slots are protected too).");

    public string WriteBlockedShardSlot(int slotIndex) => Pick(
        $"已阻止写入：Slot {slotIndex:00} 是分片媒体的分片 Slot，覆盖它会破坏完整图片/视频。请读取对应的索引 Slot，或改用其他 Slot。",
        $"Write blocked: slot {slotIndex:00} is a shard slot of sharded media; overwriting it would corrupt the full photo/video. Read its index slot or use another slot.");

    public string WriteBlockedOccupiedSlot(int slotIndex) => Pick(
        $"已阻止写入：Slot {slotIndex:00} 已有内容。请先清空该 Slot，或改用空 Slot。",
        $"Write blocked: slot {slotIndex:00} already contains data. Clear it first or choose an empty slot.");

    public string SlotAlreadyEmpty(int slotIndex) => Pick(
        $"Slot {slotIndex:00} 已经是空的，无需清空。",
        $"Slot {slotIndex:00} is already empty.");

    public string ClearBlockedShardSlot(int slotIndex) => Pick(
        $"Slot {slotIndex:00} 是分片 Slot，不能单独清空。请清空对应的索引 Slot，以连同其全部分片一起擦除。",
        $"Slot {slotIndex:00} is a shard slot and cannot be cleared directly. Clear its index slot to erase the index together with all its shards.");

    public string ClearSlotConfirmMessage(int slotIndex, string typeName) => Pick(
        $"将用随机数据覆写并清空 Slot {slotIndex:00}（{typeName}）。此操作不可恢复；随机覆写不等同于物理安全擦除，闪存/快照中的旧数据仍可能残留。",
        $"Slot {slotIndex:00} ({typeName}) will be overwritten with random data and cleared. This cannot be undone; random overwrite is not a physical secure erase and old data may remain in flash or snapshots.");

    public string ClearIndexConfirmMessage(int slotIndex, int shardCount, string shardList) => Pick(
        $"Slot {slotIndex:00} 是分片媒体的索引 Slot。确认后将同时清空该索引及其 {shardCount} 个分片 Slot（{shardList}），共 {shardCount + 1} 个 Slot。此操作不可恢复；随机覆写不等同于物理安全擦除。",
        $"Slot {slotIndex:00} is a sharded-media index slot. Confirming will clear the index and its {shardCount} shard slot(s) ({shardList}), {shardCount + 1} slot(s) total. This cannot be undone; random overwrite is not a physical secure erase.");

    public string ClearedSlot(int slotIndex, string typeName) => Pick(
        $"已清空 Slot {slotIndex:00}（{typeName}）。",
        $"Cleared slot {slotIndex:00} ({typeName}).");

    public string ClearedIndexGroup(int slotIndex, int shardCount, int totalSlots) => Pick(
        $"已清空索引 Slot {slotIndex:00} 及其 {shardCount} 个分片 Slot（共 {totalSlots} 个 Slot）。",
        $"Cleared index slot {slotIndex:00} and its {shardCount} shard slot(s) ({totalSlots} slot(s) total).");

    public string ClearSlotFailed => Pick(
        "清空 Slot 失败，请重试。",
        "Clear slot failed; please try again.");

    public string VideoSavedSlotRangeToast(int baseIndex, int startSlot, int endSlot, int totalSlots)
    {
        if (startSlot == endSlot)
        {
            return Pick(
                $"视频已保存到 Base {baseIndex:00} 的 Slot {startSlot:00}（共 1 个 Slot）。",
                $"Video saved to base {baseIndex:00}, slot {startSlot:00} (1 slot).");
        }

        return Pick(
            $"视频已保存到 Base {baseIndex:00}：占用 Slot {startSlot:00}–{endSlot:00}，共 {totalSlots} 个 Slot（Slot {startSlot:00} 为索引 Slot）。",
            $"Video saved to base {baseIndex:00}: slots {startSlot:00}–{endSlot:00} ({totalSlots} slots total; slot {startSlot:00} is the index slot).");
    }

    public string VideoSavedSlotsListToast(int baseIndex, string slotList, int totalSlots) => Pick(
        $"视频已保存到 Base {baseIndex:00}：使用 Slot {slotList}，共 {totalSlots} 个 Slot。",
        $"Video saved to base {baseIndex:00}: used slots {slotList} ({totalSlots} slots total).");

    public string VideoOverflowSlotPickerLabel => Pick(
        "视频达到已确认 Slot 上限时，暂停并让我勾选额外 Slot",
        "Pause at the confirmed video slot limit and let me pick extra slots");

    public string VideoOverflowSlotPickerCheckbox => Pick(
        "启用视频溢出 Slot 选择器（默认关闭）",
        "Enable video overflow slot picker (off by default)");

    public string VideoOverflowSlotPickerHint => Pick(
        "默认关闭。开启后，录制视频达到当前确认的 Slot 上限时会自动暂停并弹窗：由你勾选额外使用的 Slot（不要求连续，可位于起始 Slot 之前或之后）；已确认占用的 Slot 不会重复列出，未勾选的 Slot 不会被写入。可用 Slot 用尽时仍需停止；超过 10 分钟 / 256 MiB 硬限制仍会结束录制。",
        "Off by default. When enabled, reaching the currently confirmed video slot limit pauses recording and opens a picker: you explicitly check extra slots to use (no contiguity required; slots before or after the start slot are allowed). Already confirmed slots are not listed again, and unchecked slots are never written. If all slots are exhausted recording must still stop; the 10-minute / 256 MiB hard limits still end recording.");

    public string SlotWritten(int bytes, int baseIndex, int slotIndex) => Pick(
        $"已将 {bytes} 字节写入 Base {baseIndex:00} 的 Slot {slotIndex:00}（无需密码）。" +
        "如果此 Base 从未激活，数据现在已永久不可恢复，而应用无法分辨。",
        $"Wrote {bytes} bytes to base {baseIndex:00}, slot {slotIndex:00}, without a password. " +
        "If this base was never activated, the data is now unrecoverable and the app cannot tell.");

    public string WriteFailed => Pick(
        "写入失败，请重试。",
        "Write failed; please try again.");

    public string CameraUnavailable => Pick(
        "当前平台不支持相机拍摄。",
        "Camera capture is not available on this platform.");

    public string PhotoCaptureCancelled => Pick(
        "照片拍摄已取消。",
        "Photo capture was cancelled.");

    public string PhotoSanitizationFailed => Pick(
        "照片元数据清理失败，未保存该照片。",
        "Failed to sanitize photo metadata; the photo was not saved.");

    public string MediaCaptureCancelled => Pick(
        "拍摄已取消。",
        "Capture was cancelled.");

    public string PhotoTooLarge(int photoBytes, int capacity) => Pick(
        $"照片大小为 {photoBytes} 字节；此 Vault 的 Slot 容量为 {capacity} 字节。",
        $"Photo is {photoBytes} bytes; this vault's slot capacity is {capacity} bytes.");

    public string PhotoCaptured(int bytes, int baseIndex, int slotIndex) => Pick(
        $"已拍摄 {bytes} 字节并写入 Base {baseIndex:00} 的 Slot {slotIndex:00}。EXIF/元数据已清洗，写入后 JPEG 缓冲区已清零。",
        $"Captured {bytes} bytes and wrote them to base {baseIndex:00}, slot {slotIndex:00}. EXIF/metadata was sanitized and the JPEG buffer was zeroed after the write.");

    public string VideoCaptured(int bytes, int baseIndex, int slotIndex) => Pick(
        $"已录制 {bytes} 字节视频并写入 Base {baseIndex:00} 的 Slot {slotIndex:00}。写入后 MP4 缓冲区已清零。",
        $"Recorded {bytes} bytes of video and wrote them to base {baseIndex:00}, slot {slotIndex:00}. The MP4 buffer was zeroed after the write.");

    public string MediaExceedsConfirmedSlots(int requiredSlots, int confirmedMaxSlots) => Pick(
        $"该视频需要 {requiredSlots} 个 Slot，超过确认的最大 Slot 数 {confirmedMaxSlots}；未写入任何内容，避免覆盖未确认的 Slot。",
        $"This video needs {requiredSlots} slot(s), exceeding the confirmed maximum of {confirmedMaxSlots}; nothing was written so unconfirmed slots are not overwritten.");

    public string MediaNeedsMoreSlots(int requiredSlots, int availableSlots, int startSlotIndex) => Pick(
        $"该媒体需要从 Slot {startSlotIndex:00} 起连续的 {requiredSlots} 个 Slot（1 个索引 + 分片），但只剩 {availableSlots} 个可用；请选择更靠前的起始 Slot 或更大的 Vault。",
        $"This media needs {requiredSlots} consecutive slots from slot {startSlotIndex:00} (1 index + shards), but only {availableSlots} are available. Choose an earlier starting slot or a larger vault.");

    public string MediaSharded(
        int bytes,
        SlotMediaType mediaType,
        int baseIndex,
        int indexSlot,
        int shardCount,
        int totalSlots) => Pick(
        $"已保存 {bytes} 字节{SlotTypeName(mediaType)}：Base {baseIndex:00} 的 Slot {indexSlot:00} 为加密索引，另有 {shardCount} 个分片（共 {totalSlots} 个连续 Slot）。缓冲区已清零。",
        $"Saved {bytes} bytes of {mediaType}: base {baseIndex:00}, slot {indexSlot:00} is the encrypted index, with {shardCount} shard(s) ({totalSlots} consecutive slots total). The buffer was zeroed.");

    public string CaptureFailed => Pick(
        "拍摄失败，请重试。",
        "Capture failed; please try again.");

    public string CaptureFailedWithReason(string reason) => Pick(
        $"拍摄失败：{reason}",
        $"Capture failed: {reason}");

    public string InvalidCaptureTarget => Pick(
        "相机返回的目标 Base / Slot 无效。",
        "The camera returned an invalid target base/slot.");

    public string UnlockSelectedBaseFirst => Pick(
        "请先解锁选中的 Base。",
        "Unlock the selected base first.");

    public string SlotTypeName(SlotMediaType type)
    {
        if (!IsChinese)
        {
            return type.ToString();
        }

        return type switch
        {
            SlotMediaType.Photo => "照片",
            SlotMediaType.Video => "视频",
            SlotMediaType.Audio => "音频",
            SlotMediaType.Text => "文本",
            SlotMediaType.Index => "索引",
            SlotMediaType.Shard => "分片",
            SlotMediaType.File => "文件",
            _ => "未知",
        };
    }

    public string SlotListItem(int index, SlotMediaType type, int length) => Pick(
        $"Slot {index:00}  |  {SlotTypeName(type)}  |  {length} 字节",
        $"Slot {index:00}  |  {type}  |  {length} bytes");

    public string TextPreviewTruncated(int remaining) => Pick(
        $"\n…（还有 {remaining} 字节未显示）",
        $"\n… ({remaining} more bytes not shown)");

    public string SlotDetailsSummary(SlotMediaType type, int length, int headerLength, string hex, bool truncated)
    {
        if (type == SlotMediaType.Video)
        {
            return VideoDetailsSummary(length);
        }

        var suffix = truncated ? " …" : string.Empty;
        return IsChinese
            ? $"[{SlotTypeName(type)}] {length} 字节\n前 {headerLength} 字节（十六进制）：{hex}{suffix}"
            : $"[{type}] {length} bytes\nFirst {headerLength} bytes (hex): {hex}{suffix}";
    }

    public string VideoDetailsSummary(int length) => Pick(
        $"[视频] {length} 字节\n应用内暂不播放视频；请导出为 MP4 后使用系统播放器查看。",
        $"[Video] {length} bytes\nIn-app video playback is not implemented yet; export the MP4 and open it with the system player.");

    public string SlotIsShardReadIndex => Pick(
        "该 Slot 是媒体分片，请读取对应的索引 Slot。",
        "This slot is a media shard; read its index slot instead.");

    public string ReadShardedStatus(int length, SlotMediaType type, int indexSlot, int shardCount) => Pick(
        $"已按索引 Slot {indexSlot:00} 重组 {length} 字节（{SlotTypeName(type)}，{shardCount} 个分片）。",
        $"Reassembled {length} bytes ({type}) from index slot {indexSlot:00} with {shardCount} shard(s).");

    public string ReadStatus(int length, SlotMediaType type, int slotIndex) => Pick(
        $"已从 Slot {slotIndex:00} 读取 {length} 字节（{SlotTypeName(type)}）。",
        $"Read {length} bytes ({type}) from slot {slotIndex:00}.");

    public string ReadFailed => Pick(
        "读取失败，请重试。",
        "Read failed; please try again.");

    public string BrowserUnavailable => Pick(
        "当前平台不支持浏览器。",
        "Browser is not available on this platform.");

    public string PrivacyPolicyOpened => Pick(
        "已在浏览器中打开隐私政策。",
        "Opened privacy policy in the browser.");

    public string CouldNotOpenBrowser => Pick(
        "无法打开浏览器，请重试。",
        "Could not open the browser; please try again.");

    private static AppLanguage DetectSystemLanguage()
    {
        foreach (var culture in new[] { CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture })
        {
            if (culture.TwoLetterISOLanguageName.Equals("zh", StringComparison.OrdinalIgnoreCase))
            {
                return AppLanguage.Chinese;
            }

            if (!string.IsNullOrEmpty(culture.Name))
            {
                return AppLanguage.English;
            }
        }

        return CultureInfo.InstalledUICulture.TwoLetterISOLanguageName.Equals("zh", StringComparison.OrdinalIgnoreCase)
            ? AppLanguage.Chinese
            : AppLanguage.English;
    }

    private static AppLanguage? TryLoadLanguage()
    {
        try
        {
            var path = TryGetLanguageFilePath();
            if (path is null || !File.Exists(path))
            {
                return null;
            }

            return File.ReadAllText(path).Trim().ToLowerInvariant() switch
            {
                "zh" or "zh-cn" or "chinese" => AppLanguage.Chinese,
                "en" or "en-us" or "english" => AppLanguage.English,
                _ => null,
            };
        }
        catch
        {
            return null;
        }
    }

    private static void TrySaveLanguage(AppLanguage language)
    {
        try
        {
            var path = TryGetLanguageFilePath();
            if (path is not null)
            {
                File.WriteAllText(path, language == AppLanguage.Chinese ? "zh" : "en");
            }
        }
        catch
        {
            // Persisting the language preference is best-effort only.
        }
    }

    private static string? TryGetLanguageFilePath()
    {
        try
        {
            var directory = VaultPaths.DefaultVaultDirectory;
            return string.IsNullOrEmpty(directory)
                ? null
                : Path.Combine(directory, LanguageFileName);
        }
        catch
        {
            return null;
        }
    }
}
