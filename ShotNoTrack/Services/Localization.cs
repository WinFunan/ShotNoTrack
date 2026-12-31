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
/// The language follows the system locale unless the user picks one in OOBE,
/// Settings or About; the explicit choice is stored in a small file next to
/// the vault.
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
        "本地优先的隐私相机与加密存储",
        "Local-first private camera and encrypted vault");

    public string VaultLayoutLabel => Pick(
        "新建 Vault 的布局",
        "Layout for a new vault");

    public string VaultLayoutExpandButton => Pick("展开参数", "Show parameters");

    public string VaultLayoutCollapseButton => Pick("折叠参数", "Hide parameters");

    public string BaseCountHint => Pick(
        "Base 数量创建后无法更改，请按需预留。",
        "The number of bases cannot be changed after creation, so choose enough now.");

    public string BaseCountLabel => Pick("Base 数量（1-32）", "Bases (1-32)");

    public string SlotsPerBaseLabel => Pick("每个 Base 的 Slot 数（1-128）", "Slots/base (1-128)");

    public string SlotSizeLabel => Pick("Slot 大小（KiB，16-10240）", "Slot KiB (16-10240)");

    public string BasesLabel => Pick("Base 列表", "Bases");

    public string BasePasswordPlaceholder => Pick("Base 密码", "Base password");

    public string SlotIndexPlaceholder => Pick("Slot 编号", "Slot index");

    public string PayloadPlaceholder => Pick("文本内容", "Text content");

    public string ScreenshotProtectionLabel => Pick("防截图保护", "Screenshot protection");

    public string ScreenshotProtectionHint => Pick(
        "默认开启。开启后，帮助防止应用内容被系统截图或录屏捕获。",
        "On by default. Helps prevent app content from appearing in screenshots or screen recordings.");

    public string ScreenshotProtectionStatusEnabled => Pick(
        "当前状态：已开启",
        "Current status: enabled");

    public string ScreenshotProtectionStatusDisabled => Pick(
        "当前状态：已关闭",
        "Current status: disabled");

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
        "防截图保护已关闭。",
        "Screenshot protection disabled.");

    public string ScreenshotProtectionChallengeTitle => Pick(
        "修改防截图保护",
        "Change screenshot protection");

    public string ScreenshotProtectionChallengeInstruction => Pick(
        "请依次点击 1、2、3、4 号圆点。点错会重新生成位置并从头开始。",
        "Click circles 1, 2, 3, 4 in order. A wrong click will regenerate the positions and restart.");

    public string ScreenshotProtectionChallengeProgress(int completed, int total)
        => Pick(
            $"已点击 {completed}/{total}",
            $"Clicked {completed}/{total}");

    public string ScreenshotProtectionChallengeWrong => Pick(
        "点错了，请从 1 重新开始。",
        "Wrong click. Start again from 1.");

    public string ScreenshotProtectionChallengeLocked(TimeSpan remaining) => Pick(
        $"失败次数过多，请在 {FormatLockoutRemaining(remaining)}后重试。",
        $"Too many failed attempts. Try again in {FormatLockoutRemaining(remaining)}.");

    private string FormatLockoutRemaining(TimeSpan remaining)
    {
        var totalSeconds = Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds));
        var hours = totalSeconds / 3600;
        var minutes = (totalSeconds % 3600) / 60;
        var seconds = totalSeconds % 60;
        if (hours > 0)
        {
            return IsChinese ? $"{hours} 小时" : $"{hours} hour";
        }

        if (minutes > 0)
        {
            if (seconds == 0)
            {
                return IsChinese ? $"{minutes} 分" : $"{minutes}m";
            }

            return IsChinese ? $"{minutes} 分 {seconds} 秒" : $"{minutes}m {seconds}s";
        }

        return IsChinese ? $"{seconds} 秒" : $"{seconds}s";
    }

    public string SecureKeyboardLabel => Pick("使用安全键盘", "Use secure keyboard");

    public string SecureKeyboardHint => Pick(
        "开启后，输入密码时会使用应用内安全键盘，不调用系统输入法。",
        "When on, password fields use the in-app secure keyboard instead of the system keyboard.");

    public string SecurePasswordPlaceholder => Pick(
        "Base 密码",
        "Base password");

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
        "立即清理并关闭应用。",
        "Immediately clear the session and close the app.");

    public string DesktopAlreadyRunningTitle => Pick("Shot No Track 已在运行", "Shot No Track is already running");

    public string DesktopAlreadyRunningBody => Pick(
        "请先关闭已有窗口，再重新打开。",
        "Close the existing window, then open Shot No Track again.");

    public string DangerModeHint => IsDesktopHost
        ? Pick(
            "启用后，程序会在操作完成、离开页面或退出时清理界面上密码等信息，并尽量减少密钥暴露；可随时使用“应急退出”。仅本次运行有效。",
            "When enabled, passwords and other information on screen are cleared after operations, when leaving a screen, and on exit, and key exposure is minimized where possible. Use Emergency exit at any time. Applies to this session only.")
        : Pick(
            "启用后，程序会在拍摄或操作完成、离开页面时清理界面上密码等信息，并尽量减少密钥暴露；检测到息屏时会自动退出。仅本次运行有效。",
            "When enabled, passwords and other information on screen are cleared after capture or operations and when leaving a screen, and key exposure is minimized where possible. Turning the screen off exits the app. Applies to this session only.");

    public string DangerEnhancedStressLabel => Pick(
        "增强模式：晃动手机退出，操作时需按住屏幕",
        "Enhanced mode: shake to exit, hold to operate");

    public string DangerEnhancedStressHint => Pick(
        "开启后，强烈晃动手机将立即清理并退出应用。操作 Base 时需持续按住屏幕底部的区域，松开或失去触点也会立即退出。",
        "When on, strongly shaking the phone immediately clears and exits the app. While using a Base, keep holding the area at the bottom of the screen; releasing or losing contact also exits immediately.");

    public string DangerPcHoldKeyLabel => Pick(
        "操作 Base 时必须按住 F8",
        "Hold F8 while operating a Base");

    public string DangerPcHoldKeyHint => Pick(
        "开启后，进入 Base 窗口需持续按住 F8 才能操作；松开 F8、窗口失去焦点（如 Alt+Tab 或打开文件对话框）或未按住就关闭窗口时，应用会立即清理并退出。正常关闭请先按住 F8 再关闭窗口。",
        "When on, hold F8 continuously in the Base window to operate. Releasing F8, losing window focus (for example Alt+Tab or opening a file dialog), or closing without holding it immediately clears the session and exits the app. To close normally, keep holding F8 while closing the window.");

    public string DangerDesktopHoldBarIdle => Pick(
        "按住 F8 以启用 Base 操作",
        "Hold F8 to enable Base operations");

    public string DangerDesktopHoldBarActive => Pick(
        "Base 操作已启用，松开 F8 将立即退出",
        "Base operations enabled; releasing F8 exits immediately");

    public string DangerHoldBarIdle => Pick(
        "按住此处以启用操作",
        "Hold here to enable operations");

    public string DangerHoldBarActive => Pick(
        "已启用，松开将立即退出",
        "Enabled; release to exit immediately");

    public string CreateVaultButton => Pick("创建 Vault", "Create vault");

    public string CapturePhotoButton => Pick("拍摄照片", "Capture photo");

    public string CaptureVideoButton => Pick("拍摄视频", "Capture video");

    public string CaptureAudioButton => Pick("录音", "Record audio");

    public string AudioRecorderTitle => Pick("录音", "Audio recording");

    public string AudioRecorderBudgetInfo(
        bool hideTarget,
        int baseIndex,
        int slotIndex,
        int maxSlots,
        string maxDuration) => hideTarget
        ? Pick(
            $"最多占用 {maxSlots} 个位置，最长约 {maxDuration}。",
            $"Up to {maxSlots} slot(s), about {maxDuration} max.")
        : Pick(
            $"目标：Base {baseIndex:00} · Slot {slotIndex:00}；最多占用 {maxSlots} 个位置，最长约 {maxDuration}。",
            $"Target: base {baseIndex:00}, slot {slotIndex:00}; up to {maxSlots} slot(s), about {maxDuration} max.");

    public string AudioRecorderIdleStatus => Pick(
        "点击开始录音",
        "Tap start to record");

    public string AudioRecorderRecordingStatus => Pick(
        "正在录音；离开当前页面会取消本次录音。",
        "Recording; leaving this screen cancels this recording.");

    public string AudioRecorderSavingStatus => Pick(
        "正在保存…",
        "Saving…");

    public string AudioRecorderPermissionDenied => Pick(
        "未获得麦克风权限，无法录音。",
        "Microphone permission is required to record audio.");

    public string AudioRecorderStartButton => Pick("开始录音", "Start recording");

    public string AudioRecorderStopButton => Pick("停止并保存", "Stop and save");

    public string AudioRecorderStartFailed => Pick(
        "无法开始录音，请重试。",
        "Could not start recording; please try again.");

    public string AudioRecorderSaveFailed => Pick(
        "无法保存录音，请重试。",
        "Could not save the recording; please try again.");

    public string ActivateButton => Pick("激活 Base（清除原内容）", "Activate Base (clears existing content)");

    public string ActivateConfirmTitle => Pick("确认激活 Base？", "Activate Base?");

    public string ActivateConfirmMessage(int baseIndex) => Pick(
        $"激活 Base {baseIndex:00} 会清除该 Base 中原有的全部内容，且无法恢复。确定继续吗？",
        $"Activating Base {baseIndex:00} will erase everything already stored in that Base and cannot be undone. Continue?");

    public string ActivateConfirmButton => Pick("确认激活", "Activate");

    public string UnlockBaseButton => Pick("解锁并进入", "Unlock & enter");

    public string BaseOperationsTitle => Pick("Base 操作", "Base operations");

    public string BaseOperationsHeader(int baseIndex, int slotsPerBase, int slotSizeKib) => Pick(
        $"Base {baseIndex:00} 已解锁 · {slotsPerBase} 个 Slot × {slotSizeKib} KiB",
        $"Base {baseIndex:00} unlocked · {slotsPerBase} slots × {slotSizeKib} KiB");

    public string BaseOperationsSubtitle => Pick(
        "返回主界面后会重新锁定当前 Base。",
        "Returning to the main screen locks the Base again.");

    public string BaseOperationsNoSessionTitle => Pick("Base 已锁定", "Base locked");

    public string BaseOperationsNoSession => Pick(
        "请返回主界面重新解锁 Base。",
        "Return to the main screen and unlock the Base again.");

    public string BaseOperationsUnavailable => Pick(
        "此平台不支持 Base 操作。",
        "Base operations are not supported on this platform.");

    public string ExportConfirmMessage => Pick(
        "导出后，文件将不再受应用保护。",
        "Exported files are no longer protected by the app.");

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

    public string ImageViewerTitle => Pick("图片预览", "Image preview");

    public string ImagePreviewUnavailable => Pick(
        "图片无法在应用内预览，可尝试导出后查看。",
        "The image cannot be previewed in the app; try exporting it.");

    public string NoSlotLoadedForExport => Pick(
        "请先读取一个 Slot。",
        "Read a Slot first.");

    public string ManualBlurButton => Pick("手动模糊", "Manual blur");

    public string ManualBlurDialogTitle => Pick("手动人脸模糊", "Manual face blur");

    public string ManualBlurHint => Pick(
        "在照片上拖动框选需要模糊的人脸或其他敏感区域，可添加多个区域。",
        "Drag on the photo to mark faces or other sensitive areas; you can add multiple areas.");

    public string ManualBlurUndoButton => Pick("撤销上一个", "Undo last");

    public string ManualBlurClearButton => Pick("清除全部", "Clear all");

    public string ManualBlurExportButton => Pick("导出模糊照片", "Export blurred photo");

    public string ManualBlurSaveCopyButton => Pick("保存为加密副本", "Save encrypted copy");

    public string ExportConfirmBlurredMessage => Pick(
        "将导出刚生成的模糊照片，原始加密照片保持不变；导出文件将离开 Vault 加密保护。",
        "The newly created blurred photo will be exported; the original encrypted photo stays unchanged, and the exported file is no longer protected by the vault.");

    public string ManualBlurNoRegion => Pick(
        "请先在照片上框选至少一个要模糊的区域。",
        "Mark at least one area to blur first.");

    public string ManualBlurFailed => Pick(
        "无法生成模糊照片，请重试。",
        "Could not create the blurred photo; please try again.");

    public string ManualBlurNoFreeSlots => Pick(
        "空闲空间不足，无法保存模糊副本；可改为导出模糊照片。",
        "Not enough free space to save a copy; export the blurred photo instead.");

    public string ManualBlurSavedCopy(int slotIndex) => Pick(
        $"已保存模糊副本到 Slot {slotIndex:00}；原照片保持不变。",
        $"Saved blurred copy to slot {slotIndex:00}; the original photo is unchanged.");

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
        $"Slot 编号（0-{slotsPerBase - 1}）",
        $"Slot index (0-{slotsPerBase - 1})");

    public string UnlockedSlotWritten(int bytes, int slotIndex) => Pick(
        $"已写入 Slot {slotIndex:00}。",
        $"Wrote slot {slotIndex:00}.");

    public string WriteSlotButton => Pick("写入 Slot", "Write slot");

    public string ReadSlotButton => Pick("读取 Slot", "Read slot");

    public string ClearSlotButton => Pick("清空 Slot", "Clear slot");

    public string ClearSlotConfirmTitle => Pick("确认清空 Slot？", "Clear this slot?");

    public string ClearSlotConfirmButton => Pick("确认清空", "Clear");

    public string ClearSlotHint => Pick(
        "清空后内容无法恢复；清空索引 Slot 会同时清空它的所有分片 Slot。",
        "Clearing cannot be undone; clearing an index slot also clears all of its shard slots.");

    public string FreeSlotsSummary(int free, int total) => Pick(
        $"空闲 Slot：{free}/{total}",
        $"Free slots: {free}/{total}");

    public string ImportFileButton => Pick("导入文件", "Import file");

    public string ImportHint => Pick(
        "文件需不超过单个空闲 Slot 的容量；照片会清除元数据，其他文件按原样加密保存。",
        "Files must fit in one free Slot; photos have metadata removed, and other files are encrypted as-is.");

    public string AutoCaptureHint => Pick(
        "拍摄会使用当前 Base 中的空闲 Slot。",
        "Capture uses a free Slot in the current Base.");

    public string ImportUnavailable => Pick(
        "当前平台不支持文件导入。",
        "File import is not available on this platform.");

    public string ImportNoFreeSlot => Pick(
        "没有空闲 Slot，无法导入文件；请先清空一个 Slot。",
        "There is no free Slot to import into; clear a Slot first.");

    public string ImportCancelled => Pick("已取消导入。", "Import cancelled.");

    public string ImportTooLarge(int maxBytes) => Pick(
        $"文件太大，单个 Slot 最多容纳 {maxBytes} 字节。",
        $"The file is too large; one Slot holds at most {maxBytes} bytes.");

    public string ImportJpegSanitizeFailed => Pick(
        "无法处理这张照片，未导入。",
        "Could not process this photo; nothing was imported.");

    public string ImportSucceeded(int length, int slotIndex, string typeName) => Pick(
        $"已导入到 Slot {slotIndex:00}（{typeName}）。",
        $"Imported into slot {slotIndex:00} ({typeName}).");

    public string ImportFailed => Pick(
        "导入失败，请重试。",
        "Import failed; please try again.");

    public string NoFreeSlotsForCapture => Pick(
        "没有空闲 Slot，无法拍摄；请先清空至少一个 Slot。",
        "There is no free Slot to capture into; clear at least one Slot first.");

    public string NotEnoughFreeSlotsForCapture(int requiredSlots, int availableSlots) => Pick(
        $"空间不足：需要 {requiredSlots} 个空闲 Slot，当前只有 {availableSlots} 个；未保存任何内容。",
        $"Not enough space: this needs {requiredSlots} free Slots but only {availableSlots} are available; nothing was saved.");

    public string AboutButton => Pick("关于", "About");

    public string SettingsButton => Pick("设置", "Settings");

    public string UsedSlotsLabel => Pick("已用 Slot", "Used slots");

    public string DecryptedPayloadLabel => Pick("解密内容", "Decrypted payload");

    // OOBE.
    public string OobeAsIsDisclaimer => Pick(
        "本应用按“现状”（AS IS）提供，不附带任何明示或默示担保，使用风险自负。",
        "This app is provided \"AS IS\", without warranties of any kind, express or implied; use at your own risk.");

    public string OobeSubtitle => Pick(
        "本地优先的隐私相机与加密存储",
        "Local-first private camera and encrypted vault");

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
        "照片和文件只保存在本机，不会上传。完整说明见隐私政策。",
        "Photos and files stay on your device and are never uploaded. See the privacy policy for details.");

    public string OobeViewPolicyButton => Pick("查看隐私政策", "View privacy policy");

    public string OobePrivacyAgreement => Pick(
        "我已阅读并同意隐私政策",
        "I have read and agree to the privacy policy");

    public string CoverTrafficLabel => Pick(
        "息屏时自动混淆 Vault 写入",
        "Obfuscate vault writes when the screen turns off");

    public string CoverTrafficHint => Pick(
        "默认开启。息屏时会自动改写 Vault 的随机区域并调整文件时间，减少写入痕迹。",
        "On by default. When the screen turns off, random areas in the vault are rewritten and file time is adjusted to reduce write traces.");

    public string MtimeFlipLabel => Pick(
        "息屏时同时随机化文件时间",
        "Also randomize the file time when the screen turns off");

    public string MtimeFlipHint => Pick(
        "默认开启。息屏时会重新随机化 Vault 文件的修改时间，减少从时间推断操作的线索。",
        "On by default. When the screen turns off, the vault file's modification time is randomized again to reduce timing clues.");

    public string AccessibilityBlockLabel => Pick(
        "阻止无障碍服务读取应用界面（推荐，默认开启）",
        "Block accessibility services from reading the app UI (recommended, on by default)");

    public string AccessibilityBlockOobeHint => Pick(
        "开启后，TalkBack 等屏幕阅读器将无法读取或操作应用界面。依赖屏幕阅读器请取消勾选。",
        "When on, screen readers such as TalkBack cannot read or operate the app UI. Uncheck this if you rely on a screen reader.");

    public string AccessibilityBlockSettingsHint => Pick(
        "开启后，应用界面会对无障碍服务隐藏；关闭后屏幕阅读器可重新读取。若无法读取当前界面，请在首次启动时取消勾选。",
        "When on, the app UI is hidden from accessibility services; turn it off to let screen readers read it again. If you cannot read this screen, uncheck it during first-run setup instead.");

    public string TapjackingProtectionLabel => Pick(
        "阻止被遮挡窗口的触摸（推荐，默认开启）",
        "Block touches through overlaid windows (recommended, on by default)");

    public string TapjackingProtectionOobeHint => Pick(
        "开启后，应用会忽略被其他悬浮窗遮挡时的触摸，降低误触风险。若悬浮窗导致无法点击本页，请先关闭悬浮窗。",
        "When on, touches are ignored while another window covers the app, reducing accidental taps. If an overlay blocks this screen, close the overlay first.");

    public string TapjackingProtectionSettingsHint => Pick(
        "开启后，应用会忽略被其他窗口遮挡时的触摸。",
        "When on, touches are ignored while another window covers the app.");

    public string OobeKeystoreLabel => IsDesktopHost
        ? Pick(
            "推荐：创建 Vault 后启用 Windows Hello 密钥保护",
            "Recommended: enable Windows Hello key protection after creating the vault")
        : Pick(
            "推荐：创建 Vault 后启用指纹或锁屏保护",
            "Recommended: enable biometric or lockscreen protection after creating the vault");

    public string OobeKeystoreHint => IsDesktopHost
        ? Pick(
            "默认勾选。创建 Vault 并确认恢复密钥后，会要求 Windows Hello 验证，并由本机安全硬件保护 Vault 密钥；之后解锁时需要 Windows Hello。",
            "Checked by default. After the vault is created and its recovery key is confirmed, Windows Hello verification is required and the vault key is protected by this device's secure hardware; future unlocks require Windows Hello.")
        : Pick(
            "默认勾选。创建 Vault 并确认恢复密钥后，需要通过系统指纹或锁屏验证，Vault 密钥将由本机安全存储保护；之后解锁时需要指纹或锁屏验证。",
            "Checked by default. After the vault is created and its recovery key is confirmed, system biometric or lockscreen verification is required and the vault key is protected by this device's secure storage; future unlocks require biometric or lockscreen verification.");

    public string KeystoreOobeAutoPromptStatus => IsDesktopHost
        ? Pick(
            "正在启用 Windows Hello 密钥保护，请完成验证…",
            "Enabling Windows Hello key protection; complete verification…")
        : Pick(
            "正在启用指纹或锁屏保护，请完成验证…",
            "Enabling biometric or lockscreen protection; complete verification…");

    public string OobeStartButton => Pick("开始使用", "Get started");

    public string OobeContinueButton => Pick("下一步", "Continue");

    public string OobeBackButton => Pick("返回", "Back");

    public string OobeCreateButton => Pick("完成并创建 Vault", "Finish and create vault");

    public string OobeStepProgress(int step, int total) => Pick(
        $"第 {step} 步，共 {total} 步",
        $"Step {step} of {total}");

    public string OobePrivacyPageTitle => Pick("隐私与使用条款", "Privacy and terms");

    public string OobePrivacyPageHint => Pick(
        "查看并同意以下说明后继续。",
        "Review and accept the following to continue.");

    public string OobeVaultLayoutPageTitle => Pick("选择 Vault 参数", "Vault layout");

    public string OobeVaultLayoutPageHint => Pick(
        "Base 数量创建后无法更改，请按需预留。",
        "The number of Bases cannot be changed after creation, so choose enough now.");

    public string OobeBasePasswordPageTitle => Pick("初始化 Base 00", "Initialize Base 00");

    public string OobeBasePasswordPageHint => Pick(
        "为第一个 Base 设置密码。进入 Vault 后可继续激活其他 Base。",
        "Set a password for the first Base. You can activate other Bases after entering the vault.");

    public string OobeOptionsPageTitle => Pick("附加选项", "Additional options");

    public string OobeOptionsPageHint => Pick(
        "以下选项可随时在设置中修改。",
        "You can change these options at any time in Settings.");

    public string NavVault => "Vault";

    public string NavCamera => Pick("相机", "Camera");

    public string NavAudio => Pick("录音", "Audio");

    public string NavAbout => Pick("关于", "About");

    public string NavNavigation => Pick("导航", "Navigation");

    public string NavExpand => Pick("展开导航", "Expand navigation");

    public string NavCollapse => Pick("收起导航", "Collapse navigation");

    public string VaultPageSubtitle => Pick(
        "选择 Base 并输入密码以继续。",
        "Choose a Base and enter its password to continue.");

    public string VaultEnterBaseTitle => Pick("进入 Base", "Open a Base");

    public string VaultBaseSelectorLabel => "Base";

    public string VaultStatsBases => Pick("Base 数量", "Bases");

    public string VaultStatsSlots => Pick("每个 Base 的 Slot", "Slots / Base");

    public string VaultStatsSlotSize => Pick("Slot 大小", "Slot size");

    // Desktop vault container location.
    public string PcRandomizeContainerDatesLabel => Pick(
        "操作后随机化容器文件时间",
        "Randomize container file dates after changes");

    public string PcRandomizeContainerDatesHint => Pick(
        "默认开启。每次操作后，会将 Vault 文件的创建、修改和访问时间调整为过去 2–365 天内的不同时间，以减少真实操作时间的暴露。关闭后不再修改这些时间。",
        "On by default. After each operation, the vault file's creation, modification, and access times are set to varied times 2–365 days in the past to make real activity times less obvious. When off, these times are left unchanged.");

    public string VaultLocationHeading => Pick("容器位置", "Vault location");

    public string VaultLocationHint => Pick(
        "可选择任意文件夹和文件名存放 Vault 容器；Windows 默认文件名为 vault.sntw，可使用其他文件名或扩展名（非 .sntw 扩展名不推荐）。切换位置后需要在新位置重新解锁或创建 Vault。",
        "Choose any folder and file name for the vault container; on Windows the default is vault.sntw, and other file names or extensions are allowed (extensions other than .sntw are not recommended). After switching locations, unlock or create a vault at the new location.");

    public string VaultLocationChooseButton => Pick("选择容器位置…", "Choose container location…");

    public string VaultLocationDoNotPersistLabel => Pick(
        "每次启动时重新选择容器位置",
        "Choose the container location on every launch");

    public string VaultLocationDoNotPersistHint => Pick(
        "开启后，每次启动都需要重新选择容器位置；当前会话仍使用已选位置。",
        "When on, you will choose the container location again on every launch. The current session keeps its location.");

    public string VaultLocationRequiredTitle => Pick("选择 Vault 容器位置", "Choose vault container location");

    public string VaultLocationRequiredHint => Pick(
        "请选择或输入 Vault 文件位置（文件夹和文件名），打开现有 Vault 或创建新 Vault。每次启动都会重新询问。",
        "Choose or enter the vault file location (folder and file name) to open an existing vault or create a new one. You will be asked again on every launch.");

    public string VaultLocationPickerTitle => Pick("选择 Vault 容器位置", "Choose vault container location");

    public string VaultLocationPickerHint => Pick(
        "选择文件夹并设置文件名；可直接输入或粘贴文件夹路径。",
        "Choose a folder and file name; you can also type or paste a folder path.");

    public string VaultLocationPickerDrivesLabel => Pick("驱动器", "Drive");

    public string VaultLocationPickerPathLabel => Pick("文件夹路径", "Folder path");

    public string VaultLocationPickerFileNameLabel => Pick("文件名", "File name");

    public string VaultLocationPickerFileNameHint => Pick(
        "可自定义文件名并包含扩展名；非 .sntw 扩展名也可使用，但不推荐。",
        "You can customize the file name and extension; extensions other than .sntw work but are not recommended.");

    public string VaultLocationPickerGoButton => Pick("转到", "Go");

    public string VaultLocationPickerUpButton => Pick("上一级", "Up");

    public string VaultLocationPickerOpenSelectedButton => Pick("进入所选文件夹", "Open selected folder");

    public string VaultLocationPickerSelectButton => Pick("使用此位置", "Use this location");

    public string VaultLocationPickerInvalidPath => Pick("无法打开该文件夹，请检查路径或访问权限。", "Cannot open that folder. Check the path or access permissions.");

    public string VaultLocationPickerInvalidFileName => Pick("文件名无效，请检查名称后重试。", "Invalid file name. Check the name and try again.");

    public string VaultLocationUnavailable => Pick("当前平台不支持选择容器位置。", "Selecting a container location is not supported on this platform.");

    public string VaultLocationSelectionFailed => Pick("选择容器位置失败或已取消。", "Container location selection failed or was cancelled.");

    public string VaultLocationInvalidSelection => Pick("所选容器位置无效。", "The selected container location is invalid.");

    public string VaultLocationSwitchedRelock => Pick("已切换容器位置，请在新位置重新解锁 Vault。", "Container location changed. Unlock the vault at the new location.");

    public string VaultLocationSwitchedCreate => Pick("已切换容器位置，请在新位置创建 Vault。", "Container location changed. Create a vault at the new location.");

    public string VaultLocationRequiredToCreate => Pick("请先选择容器位置。", "Choose a container location first.");

    public string VaultLocationEphemeralOnHint => Pick(
        "已关闭位置记忆；下次启动需重新选择。当前会话继续使用已选位置。",
        "Location memory is off; choose the location again next launch. The current session keeps its location.");

    public string VaultLocationEphemeralOffHint => Pick(
        "已开启位置记忆。",
        "Location memory is on.");

    // .sntex whole-vault exchange.
    public string SntexSectionHeading => Pick("Vault 传输（.sntex）", "Vault transfer (.sntex)");

    public string SntexSectionHint => Pick(
        "导出或导入整个 Vault。导出需要当前 Vault 已解锁；导入会创建一个新的 Vault，并保留各 Base 密码。",
        "Export or import a whole vault. Export requires the vault to be unlocked; import creates a new vault and keeps Base passwords.");

    public string SntexExportButton => Pick("导出为 .sntex 文件…", "Export to .sntex file…");

    public string SntexImportButton => Pick("从 .sntex 文件导入…", "Import from .sntex file…");

    public string SntexExportFilePickerTitle => Pick("导出为 .sntex 文件", "Export as .sntex file");

    public string SntexImportFilePickerTitle => Pick("选择 .sntex 文件", "Choose .sntex file");

    public string SntexExchangeUnavailable => Pick(
        "当前平台不支持 .sntex 导入导出。",
        ".sntex import/export is not available on this platform.");

    public string SntexExportUnavailable => Pick(
        "请先解锁 Vault 再导出。",
        "Unlock the vault before exporting.");

    public string SntexExportSamePath => Pick(
        "导出位置不能与当前 Vault 文件相同。",
        "The export destination cannot be the current vault file.");

    public string SntexImportSamePath => Pick(
        "导入文件不能与目标 Vault 为同一路径。",
        "The import file and destination vault must be different files.");

    public string SntexExportFailed => Pick(
        "导出失败，请重试。",
        "Export failed; please try again.");

    public string SntexImportFailed => Pick(
        "导入失败，请检查存储空间后重试。",
        "Import failed; check free storage and try again.");

    public string SntexImportInvalidKey => Pick(
        "交换密钥格式无效，请检查后重试。",
        "Invalid exchange key. Check it and try again.");

    public string SntexImportKeyRequired => Pick(
        "请输入交换密钥。",
        "Enter the exchange key.");

    public string SntexImportDecryptFailed => Pick(
        "无法解密：交换密钥无效或文件已损坏。",
        "Could not decrypt: the exchange key is invalid or the file is damaged.");

    public string SntexExportResultTitle => Pick("导出完成", "Export complete");

    public string SntexExportDestinationLabel => Pick("文件位置", "File location");

    public string SntexExportExchangeKeyLabel => Pick("一次性交换密钥", "One-time exchange key");

    public string SntexExportResultDescription => Pick(
        "请立即保存或发送交换密钥给接收方。它只显示这一次，关闭后不会再次显示；.sntex 文件本身不包含密钥。",
        "Save or send the exchange key to the recipient now. It is shown only once and will not appear again after closing; the .sntex file itself does not contain the key.");

    public string SntexExportConfirmCheckbox => Pick(
        "我已保存交换密钥",
        "I have saved the exchange key");

    public string SntexExportResultCloseButton => Pick("我已保存，关闭", "Saved, close");

    public string SntexImportDialogTitle => Pick("导入 .sntex 文件", "Import .sntex file");

    public string SntexImportSourceLabel => Pick("所选文件", "Selected file");

    public string SntexImportKeyLabel => Pick("一次性交换密钥", "One-time exchange key");

    public string SntexImportKeyPlaceholder => Pick(
        "交换密钥（XXXX-XXXX-…）",
        "Exchange key (XXXX-XXXX-…)");

    public string SntexImportKeyHint => Pick(
        "请输入导出时显示的交换密钥。",
        "Enter the exchange key shown when the vault was exported.");

    public string SntexImportConfirmButton => Pick("继续导入", "Continue");

    public string SntexImportOverwriteTitle => Pick("替换现有 Vault？", "Replace existing vault?");

    public string SntexImportOverwriteMessage(string path) => Pick(
        $"目标位置已有 Vault：\n{path}\n\n导入会替换它，原 Vault 将无法恢复。",
        $"A vault already exists at:\n{path}\n\nImporting will replace it and the original vault cannot be recovered.");

    public string SntexImportOverwriteConfirmButton => Pick("替换并导入", "Replace and import");

    public string SntexImportSucceeded => Pick(
        "已导入 Vault。请保存新的恢复密钥。",
        "Vault imported. Save the new recovery key.");

    // About.
    public string AboutTitle => Pick("关于 Shot No Track", "About Shot No Track");

    public string VersionText => Pick($"版本 {AppInfo.Version}", $"Version {AppInfo.Version}");

    public string AboutDescription => Pick(
        "本地优先的隐私相机与加密存储。",
        "A local-first private camera and encrypted vault.");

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
        "下次启动时生效。",
        "Takes effect on the next launch.");

    public string StartupMainOption => Pick("主界面", "Main screen");

    public string StartupCameraOption => Pick("拍摄界面", "Camera");

    public string StartupCurrentMain => Pick("当前：主界面", "Current: Main screen");

    public string StartupCurrentCamera => Pick("当前：拍摄界面", "Current: Camera");

    // v4 header protection / recovery key.
    public string KeystoreHeaderLabel => IsDesktopHost
        ? Pick(
            "使用 Windows Hello 保护 Vault 密钥",
            "Protect the vault key with Windows Hello")
        : Pick(
            "使用指纹或锁屏解锁 Vault",
            "Unlock the vault with biometrics or lockscreen");

    public string CngNoPresenceCompatibilityLabel => Pick(
        "兼容模式：跳过 Windows Hello 验证（有风险）",
        "Compatibility mode: skip Windows Hello verification (risky)");

    public string CngNoPresenceCompatibilityHint => Pick(
        "仅在无法使用 Windows Hello（例如账户未设置密码）时开启。开启后，启用或解锁密钥保护时不再要求 Windows Hello 验证；同一账户下的其他程序或远程控制工具可能直接使用该密钥，保护强度会降低。仍只使用本机安全硬件保护。建议仅在可信设备上使用。",
        "Only use this when Windows Hello is unavailable (for example, an account without a password). When on, enabling or unlocking key protection no longer requires Windows Hello verification; other programs in the same account or remote-control tools may use the key directly, reducing protection. It still uses only this device's secure hardware. Use only on trusted devices.");

    public string CngNoPresenceActiveWarning => Pick(
        "兼容模式已开启：解锁时不会要求 Windows Hello 验证。",
        "Compatibility mode is on: unlocking will not require Windows Hello verification.");

    public string KeystoreHeaderHint => IsDesktopHost
        ? Pick(
            "默认关闭，可在设置中开启；若在首次启动时保留推荐勾选，会在首次创建 Vault 并确认恢复密钥后开启。开启后，启用或解锁时需要 Windows Hello 验证，Vault 密钥由本机安全硬件保护。",
            "Off by default; can be enabled in Settings. If the recommended first-run option is kept checked, it turns on after the first vault is created and its recovery key is confirmed. When on, enabling or unlocking requires Windows Hello verification, and the vault key is protected by this device's secure hardware.")
        : Pick(
            "默认关闭，可在设置中开启；若在首次启动时保留推荐勾选，会在首次创建 Vault 并确认恢复密钥后开启。开启后，启用或解锁时需要指纹或锁屏验证，Vault 密钥由本机安全存储保护。",
            "Off by default; can be enabled in Settings. If the recommended first-run option is kept checked, it turns on after the first vault is created and its recovery key is confirmed. When on, enabling or unlocking requires biometric or lockscreen verification, and the vault key is protected by this device's secure storage.");

    public string KeystoreEnableButton => IsDesktopHost
        ? Pick("开启 Windows Hello 保护", "Enable Windows Hello protection")
        : Pick("开启指纹或锁屏保护", "Enable biometric or lockscreen protection");

    public string KeystoreDisableButton => IsDesktopHost
        ? Pick("关闭 Windows Hello 保护", "Disable Windows Hello protection")
        : Pick("关闭指纹或锁屏保护", "Disable biometric or lockscreen protection");

    public string KeystoreStatusEnabled => Pick("当前状态：已开启", "Current status: enabled");

    public string KeystoreStatusEnabledWithProvider(string providerName, bool hardwareBacked)
        => Pick("当前状态：已开启", "Current status: enabled");

    public string WindowsHelloPromptWrap => Pick(
        "验证 Windows Hello 以开启密钥保护",
        "Verify Windows Hello to enable key protection");

    public string WindowsHelloPromptUnwrap => Pick(
        "验证 Windows Hello 以解锁 Vault",
        "Verify Windows Hello to unlock the vault");

    public string KeystoreStatusDisabled => Pick(
        "当前状态：已关闭",
        "Current status: disabled");

    public string KeystoreUnavailable => IsDesktopHost
        ? Pick(
            "此设备无法使用 Windows Hello 密钥保护。",
            "Windows Hello key protection is not available on this device.")
        : Pick(
            "此设备无法使用指纹或锁屏保护。",
            "Biometric or lockscreen protection is not available on this device.");

    public string KeystoreEnabled => IsDesktopHost
        ? Pick(
            "已开启 Windows Hello 保护。",
            "Windows Hello protection enabled.")
        : Pick(
            "已开启指纹或锁屏保护。",
            "Biometric or lockscreen protection enabled.");

    public string KeystoreDisabled => IsDesktopHost
        ? Pick(
            "已关闭 Windows Hello 保护；下次启动需要使用恢复密钥解锁。",
            "Windows Hello protection disabled; the next launch will require the recovery key.")
        : Pick(
            "已关闭指纹或锁屏保护；下次启动需要使用恢复密钥解锁。",
            "Biometric or lockscreen protection disabled; the next launch will require the recovery key.");

    public string KeystoreToggleFailed => Pick(
        "操作失败，请重试。",
        "Could not change this setting; please try again.");

    public string LegacyKeystoreRebindPromptStatus => Pick(
        "正在更新解锁设置，请完成验证…",
        "Updating unlock settings; complete verification…");

    public string LegacyKeystoreRebound => Pick(
        "解锁设置已更新。",
        "Unlock settings updated.");

    public string LegacyKeystoreRebindFailedFallback => Pick(
        "更新未完成，请使用恢复密钥解锁后重试。",
        "Update did not complete. Unlock with the recovery key and try again.");

    public string KeystoreToggleCancelled => IsDesktopHost
        ? Pick(
            "已取消，未开启 Windows Hello 保护。",
            "Cancelled; Windows Hello protection was not enabled.")
        : Pick(
            "已取消，未开启指纹或锁屏保护。",
            "Cancelled; biometric or lockscreen protection was not enabled.");

    public string KeystoreAuthPromptStatus => IsDesktopHost
        ? Pick(
            "正在等待 Windows Hello 验证…",
            "Waiting for Windows Hello verification…")
        : Pick(
            "正在验证指纹或锁屏…",
            "Verifying biometric or lockscreen…");

    public string KeystorePromptTitle => Pick("解锁 Vault", "Unlock vault");

    public string KeystorePromptSubtitle => Pick(
        "验证指纹或锁屏凭据",
        "Verify biometric or lockscreen credentials");

    public string KeystoreAuthCancelledFallback => Pick(
        "验证未通过，请输入恢复密钥解锁。",
        "Verification did not succeed. Enter the recovery key to unlock.");

    public string KeystoreUnlockFailedFallback => Pick(
        "无法使用系统验证解锁，请输入恢复密钥。",
        "Could not unlock with system verification. Enter the recovery key.");

    public string KeystoreUnlockButton => IsDesktopHost
        ? Pick("使用 Windows Hello 解锁", "Unlock with Windows Hello")
        : Pick("使用指纹或锁屏解锁", "Unlock with biometrics or lockscreen");

    public string LocalAutoUnlockLabel => Pick(
        "便捷自动解锁（无需每次输入恢复密钥）",
        "Convenient auto-unlock (no recovery key each time)");

    public string LocalAutoUnlockHint => IsDesktopHost
        ? Pick(
            "默认关闭。开启后，本机会保存自动解锁信息，启动时无需输入恢复密钥即可解锁 Vault。请注意：能访问这台设备或应用数据的其他人也可能直接解锁 Vault；各 Base 密码仍然有效。",
            "Off by default. When enabled, unlock information is stored on this device so the vault unlocks on launch without entering the recovery key. Note: anyone who can access this device or its app data may also unlock the vault. Base passwords still apply.")
        : Pick(
            "默认关闭。开启后，应用会保存自动解锁信息，启动时无需输入恢复密钥即可解锁 Vault。请注意：能访问此设备或应用数据的其他人也可能直接解锁 Vault；卸载或清除应用数据后需使用恢复密钥。各 Base 密码仍然有效。使用此模式需先关闭指纹或锁屏保护。",
            "Off by default. When enabled, unlock information is stored on this device so the vault unlocks on launch without entering the recovery key. Note: anyone who can access this device or its app data may also unlock the vault; after uninstalling or clearing app data you will need the recovery key. Base passwords still apply. Biometric or lockscreen protection must be turned off first.");

    public string LocalAutoUnlockEnableButton => Pick(
        "开启便捷自动解锁",
        "Enable convenient auto-unlock");

    public string LocalAutoUnlockDisableButton => Pick(
        "关闭便捷自动解锁",
        "Disable convenient auto-unlock");

    public string LocalAutoUnlockStatusEnabled => Pick(
        "当前状态：已开启（启动时自动解锁）",
        "Current status: enabled (unlocks on launch)");

    public string LocalAutoUnlockStatusDisabled => Pick(
        "当前状态：已关闭",
        "Current status: disabled");

    public string LocalAutoUnlockEnableNeedsKeystoreOff => IsDesktopHost
        ? Pick(
            "请先关闭 Windows Hello 保护，再开启便捷自动解锁。",
            "Turn off Windows Hello protection before enabling convenient auto-unlock.")
        : Pick(
            "请先关闭指纹或锁屏保护，再开启便捷自动解锁。",
            "Turn off biometric or lockscreen protection before enabling convenient auto-unlock.");

    public string LocalAutoUnlockEnabledStatus => Pick(
        "已开启便捷自动解锁，下次启动将自动解锁 Vault。",
        "Convenient auto-unlock enabled. The vault will unlock automatically on the next launch.");

    public string LocalAutoUnlockDisabledStatus => Pick(
        "已关闭便捷自动解锁。",
        "Convenient auto-unlock disabled.");

    public string LocalAutoUnlockToggleFailed => Pick(
        "操作失败，请重试。",
        "Could not change this setting; please try again.");

    public string LocalAutoUnlockFailedFallback => Pick(
        "自动解锁失败，请输入恢复密钥。",
        "Auto-unlock failed. Enter the recovery key.");

    public string LocalAutoUnlockConfirmTitle => Pick(
        "开启便捷自动解锁？",
        "Enable convenient auto-unlock?");

    public string LocalAutoUnlockConfirmWarning => IsDesktopHost
        ? Pick(
            "开启后，本机会保存自动解锁信息，启动时无需输入恢复密钥即可解锁 Vault。\n\n" +
            "请注意：任何能访问这台设备或应用数据的人，也可能直接解锁 Vault。各 Base 密码仍然有效。\n\n" +
            "确定要开启吗？",
            "When enabled, unlock information is stored on this device so the vault unlocks on launch without entering the recovery key.\n\n" +
            "Note: anyone who can access this device or its app data may also be able to unlock the vault. Base passwords still apply.\n\n" +
            "Enable convenient auto-unlock?")
        : Pick(
            "开启后，应用会保存自动解锁信息，启动时无需输入恢复密钥即可解锁 Vault。\n\n" +
            "请注意：任何能访问此设备或应用数据的人，也可能直接解锁 Vault；卸载或清除应用数据后，需要使用恢复密钥解锁。各 Base 密码仍然有效。\n\n" +
            "确定要开启吗？",
            "When enabled, unlock information is stored on this device so the vault unlocks on launch without entering the recovery key.\n\n" +
            "Note: anyone who can access this device or its app data may also be able to unlock the vault; after uninstalling or clearing app data you will need the recovery key. Base passwords still apply.\n\n" +
            "Enable convenient auto-unlock?");

    public string LocalAutoUnlockConfirmCheckbox => Pick(
        "我了解风险并确认开启",
        "I understand the risk and want to enable it");

    public string LocalAutoUnlockConfirmButton => Pick(
        "确认开启",
        "Enable");

    public string RecoveryUnlockTitle => Pick("解锁 Vault", "Unlock vault");

    public string RecoveryUnlockDescription => Pick(
        "请输入创建 Vault 时保存的恢复密钥，或使用系统验证解锁。恢复密钥只解锁 Vault，进入各 Base 仍需对应密码。",
        "Enter the recovery key you saved when creating the vault, or use system verification if it is enabled. The recovery key only unlocks the vault; each Base still needs its own password.");

    public string RecoveryCodePlaceholder => Pick(
        "恢复密钥（XXXX-XXXX-XXXX-…）",
        "Recovery key (XXXX-XXXX-XXXX-…)");

    public string RecoveryUnlockButton => Pick("使用恢复密钥解锁", "Unlock with recovery key");

    public string RecoveryUnlockPrompt => Pick(
        "请输入恢复密钥，或使用系统验证解锁。",
        "Enter your recovery key or use system verification.");

    public string RecoveryCodeRequired => Pick("请输入恢复密钥。", "Enter a recovery key.");

    public string RecoveryUnlockFailed => Pick(
        "恢复密钥无效，请检查后重试。",
        "The recovery key is not valid; check it and try again.");

    public string RecoveryKeyDialogTitle => Pick("保存恢复密钥", "Save your recovery key");

    public string RecoveryKeyDialogDescription => Pick(
        "这是恢复 Vault 的密钥，只显示这一次。请立即抄写、打印或存入可信的密码管理器，并保存在安全的地方。应用不会保存它；如果丢失，在设备或系统密钥不可用时 Vault 将无法恢复。各 Base 密码仍用于进入对应 Base。",
        "This is the key for recovering your vault, shown only once. Write it down, print it, or save it in a trusted password manager in a safe place now. The app does not store it; if you lose it, the vault cannot be recovered when the device or system key is unavailable. Base passwords still control access to each Base.");

    public string RecoveryKeyConfirmCheckbox => Pick(
        "我已保存恢复密钥",
        "I have saved the recovery key");

    public string RecoveryKeyConfirmButton => Pick("我已保存，继续", "Saved, continue");

    // Create-vault confirmation.
    public string CreateConfirmTitle => Pick("确认创建 Vault？", "Create vault?");

    public string CreateConfirmSummary(int bases, int slots, int slotSizeKib) => Pick(
        $"将创建：{bases} 个 Base × {slots} 个 Slot × {slotSizeKib} KiB（每个 Slot）",
        $"About to create: {bases} bases x {slots} slots x {slotSizeKib} KiB per slot");

    public string CreateConfirmSize(string humanSize, long bytes) => Pick(
        $"将占用约 {humanSize} 磁盘空间。",
        $"Uses about {humanSize} of disk space.");

    public string CreateConfirmWarning => Pick(
        "创建后会立即占用上述空间，文件不会自动缩小。",
        "This space is allocated immediately and the file does not shrink automatically.");

    public string CreateConfirmBaseCountReminder => Pick(
        "Base 数量创建后无法更改，请确认数量充足。",
        "The number of bases cannot be changed after creation; make sure it is enough.");

    public string CreateConfirmNonRandomWarning => Pick(
        "当前参数与默认随机布局不同，可能更容易被识别。如无特殊需要，建议改用默认布局。",
        "These settings differ from the default randomized layout and may be easier to identify. Unless you need them, consider using the defaults.");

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
        "将在浏览器中打开 Shot No Track 隐私政策页面。",
        "The Shot No Track privacy policy will open in your browser.");

    public string ExternalLinkCancelButton => Pick("取消", "Cancel");

    public string ExternalLinkOpenButton => Pick("打开浏览器", "Open browser");

    public string PrivacyPolicyUrl => IsChinese
        ? AppInfo.PrivacyPolicyUrlZh
        : AppInfo.PrivacyPolicyUrlEn;

    // Desktop camera window.
    public string DesktopCameraTitle => Pick("Shot No Track 相机（Windows）", "Shot No Track Camera (Windows)");

    public string DesktopCameraCaptureSection => Pick("拍摄", "Capture");

    public string DesktopCameraTargetSection => Pick("保存位置", "Save to");

    public string DesktopCameraDeviceSection => Pick("摄像头", "Camera source");

    public string DesktopCameraDeviceLabel => Pick("摄像头", "Camera");

    public string DesktopCameraFormatLabel => Pick("格式/分辨率", "Format / resolution");

    public string DesktopCameraTargetBaseLabel => Pick("目标 Base", "Target Base");

    public string DesktopCameraStartSlotLabel => Pick("起始 Slot", "Start slot");

    public string DesktopCameraMaxSlotsLabel => Pick("最大 Slot 数", "Max slots");

    public string DesktopCameraSwitchToVideo => Pick("切换到视频模式", "Switch to video mode");

    public string DesktopCameraSwitchToPhoto => Pick("切换到照片模式", "Switch to photo mode");

    public string DesktopCameraVideoFormatNote => Pick(
        "照片会清除元数据后保存；视频为无声 AVI，导出后可用系统播放器查看。",
        "Photos are saved with metadata removed; videos are silent AVI files that can be played after export.");

    public string DesktopCameraStarting => Pick("正在启动摄像头…", "Starting camera…");

    public string DesktopCameraReady => Pick("摄像头已就绪。", "Camera ready.");

    public string DesktopCameraNoCamera => Pick(
        "未检测到可用摄像头。可关闭窗口后使用“导入文件”。",
        "No camera detected. Close this window and use Import file instead.");

    public string DesktopCameraOpenFailed => Pick(
        "无法打开摄像头，可能被其他程序占用。",
        "Could not open the camera; it may be in use by another app.");

    public string DesktopCameraDefaultFormat => Pick("默认格式", "Default format");

    public string DesktopCameraMaxSlotsHint(int maxSlots) => Pick(
        $"可输入 1–{maxSlots}。",
        $"Enter a value from 1 to {maxSlots}.");

    public string DesktopCameraVideoMaxSlotsInvalid(int maxSlots) => Pick(
        $"请输入 1 到 {maxSlots} 之间的整数。",
        $"Enter an integer between 1 and {maxSlots}.");

    public string DesktopCameraNoFreeSlot => Pick(
        "当前 Base 没有空闲 Slot。",
        "There is no free Slot in the current Base.");

    public string DesktopCameraFrameNotReady => Pick(
        "画面尚未就绪，请稍候重试。",
        "The camera is not ready yet; wait a moment and try again.");

    public string DesktopCameraJpegFailed => Pick(
        "照片处理失败，未保存。",
        "Could not save the photo.");

    public string DesktopCameraRecordingBudgetTooSmall => Pick(
        "所选 Slot 数量不足，请增加 Slot 数量或选择更大的 Slot。",
        "Not enough space; increase the max slots or choose larger slots.");

    public string DesktopCameraRecordingFailed => Pick(
        "视频录制失败，未保存。",
        "Recording failed; the video was not saved.");

    public string DesktopCameraRecordingLimitReached => Pick(
        "已达到所选 Slot 上限，视频已自动保存。",
        "The selected Slot limit was reached; the video was saved automatically.");

    // Android camera activity.
    public string CameraTitle => Pick("Shot No Track 相机", "Shot No Track Camera");

    public string CameraCaptureButton => Pick("拍摄", "Capture");

    public string CameraFocusButton => Pick("对焦", "Focus");

    public string CameraFocusHint => Pick("点按对焦，双指缩放", "Tap to focus, pinch to zoom");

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
        $"● 接近上限，建议停止（已录 {elapsedSeconds} 秒，剩余约 {remainingMiB:0.0} MiB / {remainingSeconds} 秒）",
        $"● Near the limit — stopping is recommended ({elapsedSeconds}s recorded, ~{remainingMiB:0.0} MiB / ~{remainingSeconds}s left)");

    public string CameraRecordingNearLimitToast(double remainingMiB, int remainingSeconds) => Pick(
        $"视频接近上限，建议尽快停止（剩余约 {remainingMiB:0.0} MiB / {remainingSeconds} 秒）。",
        $"Video is near the limit; stop soon (~{remainingMiB:0.0} MiB / ~{remainingSeconds}s left).");

    public string CameraPreparingRecording => Pick("正在准备录制…", "Preparing recording…");

    public string CameraVideoConfirmTitle => Pick(
        "确认视频录制设置",
        "Confirm video recording settings");

    public string CameraVideoConfirmMessage(int baseIndex, int startSlot, int availableSlots) => Pick(
        $"即将在 Base {baseIndex:00}、Slot {startSlot:00} 开始录制视频。\n\n" +
        $"请设置最多占用的 Slot 数（1–{availableSlots}）。这些位置中已有的内容可能被覆盖。",
        $"You are about to record video in Base {baseIndex:00}, starting at Slot {startSlot:00}.\n\n" +
        $"Set the maximum number of slots to use (1–{availableSlots}). Existing content in these slots may be overwritten.");

    public string CameraVideoMaxSlotsLabel => Pick(
        "最多使用的 Slot 数",
        "Max slots to use");

    public string CameraVideoMaxSlotsHint(int maxSlots) => Pick(
        $"输入 1–{maxSlots}",
        $"Enter 1–{maxSlots}");

    public string CameraVideoMaxSlotsInvalid(int minSlots, int maxSlots) => Pick(
        $"请输入 {minSlots} 到 {maxSlots} 之间的整数。",
        $"Enter an integer between {minSlots} and {maxSlots}.");

    public string CameraVideoEstimatePrompt(int maxSlots) => Pick(
        $"输入最多使用的 Slot 数，即可看到预计可录制时长。",
        $"Enter the max slots to see the estimated recording time.");

    public string CameraVideoEstimatedDuration(int seconds) => Pick(
        $"预计最长可录制约 {FormatDuration(seconds)}（实际时长受画面和编码影响；上限 10 分钟 / 256 MiB）。",
        $"Estimated max recording time: about {FormatDuration(seconds)} (actual duration varies; capped at 10 min / 256 MiB).");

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
        "视频超出已选 Slot 数量",
        "Video exceeded the selected slot limit");

    public string CameraVideoOverflowMessage(
        int baseIndex,
        int indexSlot,
        int allowedSlots,
        int requiredSlots,
        int neededExtra) => Pick(
        $"当前视频约需 {requiredSlots} 个 Slot，已选 {allowedSlots} 个（Base {baseIndex:00}）。\n\n" +
        $"请再选择至少 {neededExtra} 个额外 Slot（无需连续）；未勾选的 Slot 不会被写入，已勾选 Slot 中的原有内容可能被覆盖。",
        $"This video needs about {requiredSlots} slots; {allowedSlots} are selected (Base {baseIndex:00}).\n\n" +
        $"Select at least {neededExtra} extra slot(s) (they do not need to be consecutive). Unchecked slots will not be written; existing content in checked slots may be overwritten.");

    public string CameraVideoOverflowNoSpace(int neededExtra, int availableExtra) => Pick(
        $"剩余空间不足：还需要 {neededExtra} 个额外 Slot，当前只有 {availableExtra} 个；只能停止并丢弃本次录制。",
        $"Not enough extra slots: {neededExtra} more are needed but only {availableExtra} are available. Recording must stop and be discarded.");

    public string CameraVideoOverflowConfirmButton => Pick("追加并继续", "Add slots & continue");

    public string CameraVideoOverflowSelectEnough(int neededExtra) => Pick(
        $"请至少勾选 {neededExtra} 个额外 Slot。",
        $"Select at least {neededExtra} extra slot(s).");

    public string CameraVideoOverflowAdded(int addedSlots, int totalSlots) => Pick(
        $"已追加 {addedSlots} 个 Slot，继续录制。",
        $"Added {addedSlots} slot(s); recording continues.");

    public string CameraVideoStopDiscardButton => Pick("停止并丢弃", "Stop & discard");

    public string CameraRecordingDiscarded => Pick(
        "已停止并丢弃本次录制。",
        "Recording stopped and discarded.");

    public string CameraVideoFinalizeError => Pick(
        "视频录制失败，未保存。",
        "Recording failed; the video was not saved.");

    public string CameraPermissionDenied => Pick("相机权限被拒绝。", "Camera permission denied.");

    public string CameraStartFailed => Pick(
        "相机启动失败，请检查相机权限后重试。",
        "Camera start failed; check camera permission and try again.");

    // Status messages.
    public string StatusReady => Pick("就绪。", "Ready.");

    public string VaultPathUnavailable => Pick(
        "Vault 存储位置不可用。",
        "The vault storage location is unavailable.");

    public string VaultConfigMustBeIntegers => Pick(
        "Base 数量、每个 Base 的 Slot 数和 Slot 大小必须是整数。",
        "Base count, slots per base and slot size must be integers.");

    public string InvalidVaultLayout => Pick(
        "布局参数超出允许范围，请检查后重试。",
        "These layout values are out of range; check them and try again.");

    public string NoVaultYet => Pick(
        "尚未创建 Vault，请先创建一个。",
        "No vault yet. Create one to begin.");

    public string ExistingVaultOpened(int bases, int slots, int slotSizeKib) => Pick(
        "已打开 Vault。请选择 Base 并输入密码。",
        "Vault opened. Select a Base and enter its password.");

    public string CouldNotOpenExistingVault => Pick(
        "无法打开 Vault，请重试。",
        "Could not open the vault; please try again.");

    public string UnlockVaultFirst => Pick(
        "请先解锁 Vault。",
        "Unlock the vault first.");

    public string PasswordForBase00First => Pick(
        "请先为 Base 00 输入密码。",
        "Enter a password for base 00 first.");

    public string CreatedVault(int bases, int slots, int slotSizeKib) => Pick(
        "已创建 Vault。Base 00 已激活；其他 Base 使用前请先激活。",
        "Vault created. Base 00 is active; activate other bases before using them.");

    public string CreateFailed => Pick(
        "创建 Vault 失败，请检查存储空间后重试。",
        "Failed to create the vault; check free storage and try again.");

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
        $"Base {baseIndex:00} 已激活，此前写入的内容将无法恢复。",
        $"Base {baseIndex:00} is active. Any content written before activation can no longer be recovered.");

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
        $"Slot 编号必须在 0 到 {maxIndex} 之间。",
        $"Slot index must be between 0 and {maxIndex}.");

    public string PayloadTooLarge(int payloadBytes, int capacity) => Pick(
        $"内容过大（{payloadBytes} 字节）；此 Vault 的 Slot 容量为 {capacity} 字节。",
        $"Payload is too large ({payloadBytes} bytes); this vault's slot capacity is {capacity} bytes.");

    public string WriteSlotProtectionHint => Pick(
        "只能写入空的 Slot；已有内容不会被覆盖。",
        "Only empty Slots can be written to; existing content is never overwritten.");

    public string WriteBlockedIndexSlot(int slotIndex) => Pick(
        $"Slot {slotIndex:00} 属于一条分片媒体记录，不能覆盖。请换一个空 Slot。",
        $"Slot {slotIndex:00} is part of a sharded media item and cannot be overwritten. Choose an empty Slot.");

    public string WriteBlockedShardSlot(int slotIndex) => Pick(
        $"Slot {slotIndex:00} 属于一条分片媒体记录，不能覆盖。请换一个空 Slot。",
        $"Slot {slotIndex:00} is part of a sharded media item and cannot be overwritten. Choose an empty Slot.");

    public string WriteBlockedOccupiedSlot(int slotIndex) => Pick(
        $"Slot {slotIndex:00} 已有内容。请先清空或换一个空 Slot。",
        $"Slot {slotIndex:00} already has content. Clear it or choose an empty Slot.");

    public string SlotAlreadyEmpty(int slotIndex) => Pick(
        $"Slot {slotIndex:00} 已经是空的，无需清空。",
        $"Slot {slotIndex:00} is already empty.");

    public string ClearBlockedShardSlot(int slotIndex) => Pick(
        $"Slot {slotIndex:00} 属于一条分片媒体记录，不能单独清空。请清空对应的索引 Slot。",
        $"Slot {slotIndex:00} is part of a sharded media item and cannot be cleared alone. Clear its index Slot instead.");

    public string ClearSlotConfirmMessage(int slotIndex, string typeName) => Pick(
        $"将清空 Slot {slotIndex:00}（{typeName}）。此操作无法撤销。",
        $"Slot {slotIndex:00} ({typeName}) will be cleared. This cannot be undone.");

    public string ClearIndexConfirmMessage(int slotIndex, int shardCount, string shardList) => Pick(
        $"将清空索引 Slot {slotIndex:00} 及其 {shardCount} 个分片 Slot（{shardList}），共 {shardCount + 1} 个 Slot。此操作无法撤销。",
        $"Index slot {slotIndex:00} and its {shardCount} shard slot(s) ({shardList}) will be cleared ({shardCount + 1} Slots total). This cannot be undone.");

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
                $"视频已保存到 Base {baseIndex:00} 的 Slot {startSlot:00}。",
                $"Video saved to base {baseIndex:00}, slot {startSlot:00}.");
        }

        return Pick(
            $"视频已保存到 Base {baseIndex:00}（Slot {startSlot:00}–{endSlot:00}，共 {totalSlots} 个）。",
            $"Video saved to base {baseIndex:00} (slots {startSlot:00}–{endSlot:00}, {totalSlots} total).");
    }

    public string VideoSavedSlotsListToast(int baseIndex, string slotList, int totalSlots) => Pick(
        $"视频已保存到 Base {baseIndex:00}（Slot {slotList}）。",
        $"Video saved to base {baseIndex:00} (slots {slotList}).");

    public string VideoOverflowSlotPickerLabel => Pick(
        "达到 Slot 上限时暂停并选择额外 Slot",
        "Pause at the Slot limit to pick extra slots");

    public string VideoOverflowSlotPickerCheckbox => Pick(
        "启用此功能（默认关闭）",
        "Enable this feature (off by default)");

    public string VideoOverflowSlotPickerHint => Pick(
        "默认关闭。开启后，视频达到所选 Slot 数量上限时会暂停，由你选择额外使用的 Slot；未勾选的 Slot 不会被写入。",
        "Off by default. When on, recording pauses at the selected Slot limit so you can choose extra slots; unchecked slots are not written.");

    public string SlotWritten(int bytes, int baseIndex, int slotIndex) => Pick(
        $"已写入 Base {baseIndex:00} 的 Slot {slotIndex:00}。如果此 Base 尚未激活，内容将无法恢复。",
        $"Wrote to base {baseIndex:00}, slot {slotIndex:00}. If this base has not been activated, the content cannot be recovered.");

    public string WriteFailed => Pick(
        "写入失败，请重试。",
        "Write failed; please try again.");

    public string CameraUnavailable => Pick(
        "当前平台不支持相机拍摄。",
        "Camera capture is not available on this platform.");

    public string AudioCaptureUnavailable => Pick(
        "当前平台不支持录音。",
        "Audio recording is not available on this platform.");

    public string AudioCaptureCancelled => Pick(
        "录音已取消。",
        "Audio recording was cancelled.");

    public string PhotoCaptureCancelled => Pick(
        "照片拍摄已取消。",
        "Photo capture was cancelled.");

    public string PhotoSanitizationFailed => Pick(
        "无法处理这张照片，未保存。",
        "Could not process this photo; it was not saved.");

    public string MediaCaptureCancelled => Pick(
        "拍摄已取消。",
        "Capture was cancelled.");

    public string PhotoTooLarge(int photoBytes, int capacity) => Pick(
        $"照片超出 Slot 容量（{capacity} 字节）。",
        $"The photo exceeds the Slot capacity ({capacity} bytes).");

    public string PhotoCaptured(int bytes, int baseIndex, int slotIndex) => Pick(
        $"照片已保存到 Base {baseIndex:00} 的 Slot {slotIndex:00}。",
        $"Photo saved to base {baseIndex:00}, slot {slotIndex:00}.");

    public string VideoCaptured(int bytes, int baseIndex, int slotIndex) => Pick(
        $"视频已保存到 Base {baseIndex:00} 的 Slot {slotIndex:00}。",
        $"Video saved to base {baseIndex:00}, slot {slotIndex:00}.");

    public string AudioCaptured(int bytes, int baseIndex, int slotIndex) => Pick(
        $"录音已保存到 Base {baseIndex:00} 的 Slot {slotIndex:00}。",
        $"Audio saved to base {baseIndex:00}, slot {slotIndex:00}.");

    public string AudioSharded(int baseIndex, int indexSlot, int totalSlots) => Pick(
        $"录音已保存到 Base {baseIndex:00} 的 Slot {indexSlot:00}（共 {totalSlots} 个 Slot）。",
        $"Audio saved to base {baseIndex:00}, slot {indexSlot:00} ({totalSlots} Slots total).");

    public string AudioExceedsConfirmedSlots(int requiredSlots, int maxSlots) => Pick(
        $"录音需要 {requiredSlots} 个 Slot，超过可用上限 {maxSlots}；未保存任何内容。",
        $"This recording needs {requiredSlots} Slots, more than the available maximum of {maxSlots}; nothing was saved.");

    public string MediaExceedsConfirmedSlots(int requiredSlots, int confirmedMaxSlots) => Pick(
        $"视频需要 {requiredSlots} 个 Slot，超过你选择的最大数量 {confirmedMaxSlots}；未保存任何内容。",
        $"This video needs {requiredSlots} Slots, more than the selected maximum of {confirmedMaxSlots}; nothing was saved.");

    public string MediaNeedsMoreSlots(int requiredSlots, int availableSlots, int startSlotIndex) => Pick(
        $"需要从 Slot {startSlotIndex:00} 起连续的 {requiredSlots} 个空闲 Slot，但当前只有 {availableSlots} 个。请选择更靠前的起始 Slot 或使用更大的 Vault。",
        $"This needs {requiredSlots} consecutive free Slots starting at slot {startSlotIndex:00}, but only {availableSlots} are available. Choose an earlier start slot or use a larger vault.");

    public string MediaSharded(
        int bytes,
        SlotMediaType mediaType,
        int baseIndex,
        int indexSlot,
        int shardCount,
        int totalSlots) => Pick(
        $"已保存{SlotTypeName(mediaType)}到 Base {baseIndex:00} 的 Slot {indexSlot:00}（共 {totalSlots} 个 Slot）。",
        $"Saved {mediaType} to base {baseIndex:00}, slot {indexSlot:00} ({totalSlots} Slots total).");

    public string CaptureFailed => Pick(
        "拍摄失败，请重试。",
        "Capture failed; please try again.");

    public string CaptureFailedWithReason(string reason) => Pick(
        $"拍摄失败：{reason}",
        $"Capture failed: {reason}");

    public string InvalidCaptureTarget => Pick(
        "拍摄目标无效，请重试。",
        "Invalid capture target; please try again.");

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
            ? $"[{SlotTypeName(type)}] {length} 字节\n十六进制预览：{hex}{suffix}"
            : $"[{type}] {length} bytes\nHex preview: {hex}{suffix}";
    }

    public string VideoDetailsSummary(int length) => Pick(
        $"[视频] {length} 字节\n请导出后使用系统播放器查看。",
        $"[Video] {length} bytes\nExport it to view in your system player.");

    public string SlotIsShardReadIndex => Pick(
        "该 Slot 属于一条分片媒体记录，请读取对应的索引 Slot。",
        "This Slot is part of a sharded media item; read its index Slot instead.");

    public string ReadShardedStatus(int length, SlotMediaType type, int indexSlot, int shardCount) => Pick(
        $"已从 Slot {indexSlot:00} 读取（{SlotTypeName(type)}，跨 {shardCount} 个分片）。",
        $"Read from slot {indexSlot:00} ({type}, {shardCount} shards).");

    public string ReadStatus(int length, SlotMediaType type, int slotIndex) => Pick(
        $"已从 Slot {slotIndex:00} 读取（{SlotTypeName(type)}）。",
        $"Read from slot {slotIndex:00} ({type}).");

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

    // Simple mode (OOBE wrapper) and capture buffer.
    public string OobeModeHeading => Pick("使用方式", "Setup style");

    public string OobeModeHint => Pick(
        "仅在创建 Vault 时选择一次；已有 Vault 不会被转换。",
        "Chosen once when creating a vault; existing vaults are not converted.");

    public string MenuButton => Pick("菜单", "Menu");

    public string OobeKemHeading => Pick("加密模式", "Encryption mode");

    public string OobeKemHint => Pick(
        "为新 Vault 选择加密强度；默认使用标准模式，创建后不能更改。",
        "Choose the encryption strength for the new vault; standard is the default and cannot be changed after creation.");

    public string Kem768ModeLabel => Pick("标准（ML-KEM-768）", "Standard (ML-KEM-768)");

    public string Kem1024ModeLabel => Pick("增强（ML-KEM-1024）", "Enhanced (ML-KEM-1024)");

    public string MlKemModeSummary(string mode) => Pick(
        $"加密模式：{mode}",
        $"Encryption mode: {mode}");

    public string Kem1024PerformanceWarning => Pick(
        "切换到 ML-KEM-1024 后，创建 Vault、解锁以及每次保存和读取都会明显变慢，低性能设备上的等待和卡顿会更明显。该选择仅对当前新建的 Vault 生效，创建后无法更改。",
        "Switching to ML-KEM-1024 makes vault creation, unlocking, and every save/read noticeably slower; waiting and lag will be more noticeable on low-performance devices. This choice applies only to the vault being created and cannot be changed later.");

    public string OobeArgon2Heading => Pick("密码派生强度（Argon2id）", "Password hashing strength (Argon2id)");

    public string OobeArgon2Hint => Pick(
        "为新 Vault 选择密码派生强度；默认使用标准模式，创建后不能更改。",
        "Choose the password hashing strength for the new vault; standard is the default and cannot be changed after creation.");

    public string Argon2StandardLabel => Pick("标准（32 MiB）", "Standard (32 MiB)");

    public string Argon2HardenedLabel => Pick("增强（64 MiB）", "Enhanced (64 MiB)");

    public string Argon2Summary(string mode) => Pick(
        $"密码派生：{mode}",
        $"Password hashing: {mode}");

    public string Argon2HardenedWarning => Pick(
        "增强密码派生会增加创建 Vault、解锁、激活或重置相册时的等待时间，低性能设备上更明显。该选择仅对当前新建的 Vault 生效，创建后无法更改。",
        "Enhanced password hashing makes vault creation, unlocking, activating, or resetting albums slower, especially on low-performance devices. This choice applies only to the vault being created and cannot be changed later.");

    public string SimpleModeOption => Pick("简易模式", "Simple mode");

    public string AdvancedModeOption => Pick("高级模式", "Advanced mode");

    public string OobeSimpleModeHint => Pick(
        "会创建 4 个等容量相册：拍摄缓冲、主相册和 2 个可选附加相册。拍摄先进入缓冲，缓冲由系统安全保护托管；空间不足时请及时转存或删除。",
        "Creates 4 equal-sized albums: a capture buffer, a main album, and 2 optional additional albums. Captures go to the buffer first; it is protected by system security. Transfer or delete items when space runs low.");

    public string SimplePresetHeading => Pick("总空间预设", "Total-space preset");

    public string SimplePresetHint => Pick(
        "四个相册等容量分配；创建时会按所选空间预分配并随机填充。",
        "All four albums share the same capacity; the vault is preallocated and randomly filled on creation.");

    public string SimplePresetLightLabel => Pick(
        "约 1 GiB · 4 × 32 个位置 × 8 MiB",
        "About 1 GiB · 4 × 32 slots × 8 MiB");

    public string SimplePresetStandardLabel => Pick(
        "约 2 GiB · 4 × 64 个位置 × 8 MiB",
        "About 2 GiB · 4 × 64 slots × 8 MiB");

    public string SimplePresetLargeLabel => Pick(
        "约 3.75 GiB · 4 × 96 个位置 × 10 MiB",
        "About 3.75 GiB · 4 × 96 slots × 10 MiB");

    public string SimpleModeUnavailable => Pick(
        "此设备的安全存储当前不可用，无法创建简易模式。",
        "Secure storage is unavailable on this device, so simple mode cannot be created.");

    public string OobeSimpleMainPasswordTitle => Pick(
        "设置主相册密码",
        "Set main album password");

    public string OobeSimpleMainPasswordHint => Pick(
        "请为主相册设置密码；可按需启用附加相册并分别设置独立密码。",
        "Set a password for the main album; optionally enable additional albums with their own passwords.");

    public string SimpleMainAlbumPasswordLabel => Pick("主相册密码", "Main album password");

    public string SimpleEnableAdditionalAlbum1Label => Pick(
        "启用附加相册 1（需密码才能识别）",
        "Enable additional album 1 (password required to detect)");

    public string SimpleEnableAdditionalAlbum2Label => Pick(
        "启用附加相册 2（需密码才能识别）",
        "Enable additional album 2 (password required to detect)");

    public string SimpleAdditionalAlbumPasswordPlaceholder => Pick(
        "附加相册密码",
        "Additional album password");

    public string SimpleAdditionalAlbumHint => Pick(
        "未启用的附加相册保持隐藏；附加相册不会显示在主页，输入正确密码后才能识别并打开。",
        "Disabled additional albums stay hidden; additional albums are not listed on home and are only detected and opened after entering their password.");

    public string SimpleMainAlbumPasswordRequired => Pick(
        "请输入主相册密码。",
        "Enter the main album password.");

    public string SimpleAdditionalPasswordRequired(int number) => Pick(
        $"请输入附加相册 {number} 的密码。",
        $"Enter the password for additional album {number}.");

    public string SimpleAdditionalPasswordMustDiffer => Pick(
        "附加相册密码必须与主相册及其他附加相册不同。",
        "Additional album passwords must differ from the main album and each other.");

    public string SimpleCreateConfirmSummary => Pick(
        "将创建 4 个等容量相册：拍摄缓冲、主相册和 2 个可选附加相册。",
        "Creates 4 equal-sized albums: a capture buffer, a main album, and 2 optional additional albums.");

    public string SimpleBufferPlatformNotice => Pick(
        "拍摄缓冲由系统安全保护托管；如果系统安全密钥丢失，缓冲中的内容将无法恢复。主相册和附加相册仍由各自密码保护。",
        "The capture buffer is protected by system security; if the system security key is lost, buffer contents cannot be recovered. The main and additional albums remain protected by their own passwords.");

    public string SimpleAdditionalHiddenNotice => Pick(
        "附加相册不会显示在主页；输入其密码后才能识别并打开。",
        "Additional albums are not shown on home; enter their password to detect and open them.");

    public string SimpleModeTitle => Pick("简易模式", "Simple mode");

    public string SimpleModeSubtitle => Pick(
        "拍摄内容先进入缓冲，再转存到相册。",
        "Captures go to the buffer first, then move to albums.");

    public string SimpleBufferTitle => Pick("拍摄缓冲", "Capture buffer");

    public string SimpleQuickPhotoButton => Pick("拍照", "Photo");

    public string SimpleQuickVideoButton => Pick("录像", "Video");

    public string SimpleQuickAudioButton => Pick("录音", "Audio");

    public string SimpleAlbumsTitle => Pick("相册", "Albums");

    public string SimpleAlbumsSubtitle => Pick(
        "输入相册密码可打开相册，或将选中的缓冲内容转存过去。",
        "Enter an album password to open it, or move the selected buffered item into it.");

    public string SimpleTransferHint => Pick(
        "转存前请先在拍摄缓冲中选择一项。",
        "Select an item in the capture buffer before moving it.");

    public string SimpleTransferMainShortButton => Pick(
        "转存到主相册",
        "Move to main album");

    public string SimpleTransferAdditionalShortButton => Pick(
        "转存到附加相册",
        "Move to additional album");

    public string SimpleOpenAdditionalAlbumShortButton => Pick(
        "打开附加相册",
        "Open additional album");

    public string SimpleResetButton => Pick("忘记相册密码？", "Forgot album password?");

    public string SimpleResetDialogTitle => Pick("重置相册", "Reset album");

    public string SimpleResetDialogGuidance => Pick(
        "重置会用新密码替换所选相册的密码，并清空该相册内的全部内容；原内容无法恢复。其他相册和拍摄缓冲不受影响。",
        "Resetting replaces the selected album's password and clears everything in it; the old contents cannot be recovered. Other albums and the capture buffer are not affected.");

    public string SimpleResetAlbumLabel => Pick("要重置的相册", "Album to reset");

    public string SimpleResetNewPasswordLabel => Pick("新密码", "New password");

    public string SimpleResetNewPasswordPlaceholder => Pick("输入新密码", "Enter new password");

    public string SimpleResetConfirmPasswordLabel => Pick("再次输入新密码", "Enter the new password again");

    public string SimpleResetConfirmPasswordPlaceholder => Pick("确认新密码", "Confirm new password");

    public string SimpleResetAcknowledge => Pick(
        "我了解此操作会清空所选相册且无法恢复",
        "I understand the selected album will be cleared and cannot be recovered");

    public string SimpleResetConfirmButton => Pick("重置相册", "Reset album");

    public string SimpleResetSelectAlbum => Pick("请选择要重置的相册。", "Choose the album to reset.");

    public string SimpleResetPasswordRequired => Pick("请输入新密码。", "Enter a new password.");

    public string SimpleResetPasswordMismatch => Pick(
        "两次输入的新密码不一致。",
        "The new passwords do not match.");

    public string SimpleResetPasswordInUse => Pick(
        "该密码已被其他相册使用，请换一个密码。",
        "This password is already used by another album; choose another password.");

    public string SimpleResetNotAcknowledged => Pick(
        "请先确认已知晓相册内容将被清空。",
        "Confirm that the album contents will be cleared first.");

    public string SimpleResetSuccess(string albumLabel) => Pick(
        $"“{albumLabel}”已重置并设置新密码；原内容已清空。",
        $"{albumLabel} was reset with a new password; its old contents were cleared.");

    public string SimpleResetFailed => Pick(
        "无法重置相册，请重试。",
        "Could not reset the album; please try again.");

    public string SimpleAdditionalAlbum1Title => Pick("附加相册 1", "Additional album 1");

    public string SimpleAdditionalAlbum2Title => Pick("附加相册 2", "Additional album 2");

    public string SimpleBufferUsage(int used, int free, int total) => Pick(
        $"已用 {used} · 剩余 {free} / {total} 个位置",
        $"{used} used · {free} of {total} slots free");

    public string SimpleBufferReminderNear => Pick(
        "缓冲空间不多了，请尽快转存或删除。",
        "Buffer space is running low; transfer or delete items soon.");

    public string SimpleBufferReminderFull => Pick(
        "缓冲已满，请先转存或删除后再拍摄。",
        "The buffer is full; transfer or delete items before capturing.");

    public string SimpleBufferEmpty => Pick(
        "缓冲中没有待处理内容。",
        "Nothing waiting in the buffer.");

    public string SimpleBufferItem(SlotMediaType type, int length)
    {
        var size = length < 1024
            ? $"{length} B"
            : length < 1024 * 1024
                ? $"{length / 1024.0:0.#} KiB"
                : FormatByteSize(length);
        return $"{SlotTypeName(type)} · {size}";
    }

    public string SimpleCapturePhotoButton => Pick(
        "拍照存入缓冲",
        "Capture photo to buffer");

    public string SimpleCaptureVideoButton => Pick(
        "录制视频存入缓冲",
        "Record video to buffer");

    public string SimpleCaptureAudioButton => Pick(
        "录音存入缓冲",
        "Record audio to buffer");

    public string SimpleTransferMainButton => Pick(
        "转存选中到主相册",
        "Move selected to main album");

    public string SimpleTransferAdditionalButton => Pick(
        "转存选中到附加相册",
        "Move selected to additional album");

    public string SimpleDeleteSelectedButton => Pick(
        "删除选中项",
        "Delete selected");

    public string SimpleOpenMainAlbumButton => Pick(
        "打开主相册",
        "Open main album");

    public string SimpleUnlockAdditionalAlbumButton => Pick(
        "识别并打开附加相册",
        "Detect and open additional album");

    public string SimpleAlbumPasswordLabel => Pick("相册密码", "Album password");

    public string SimpleAlbumPasswordPlaceholder => Pick(
        "输入相册密码",
        "Enter album password");

    public string SimpleNeedSelectBufferItem => Pick(
        "请先选择缓冲中的待处理项。",
        "Select a buffered item first.");

    public string SimpleNeedAlbumPassword => Pick(
        "请输入相册密码。",
        "Enter the album password.");

    public string SimpleAlbumUnlockFailed => Pick(
        "无法解锁相册，请检查密码。",
        "Could not unlock the album; check the password.");

    public string SimpleBufferUnavailableTitle => Pick(
        "无法解锁拍摄缓冲",
        "Could not unlock capture buffer");

    public string SimpleBufferUnavailableHint => Pick(
        "无法打开拍摄缓冲。可以重试，或切换到高级模式手动选择相册。",
        "Could not open the capture buffer. Retry, or switch to advanced mode to choose an album manually.");

    public string SimpleRetryBufferUnlockButton => Pick("重试", "Retry");

    public string SimpleSwitchAdvancedButton => Pick(
        "切换到高级模式",
        "Use advanced mode");

    public string SimpleSwitchAdvancedStatus => Pick(
        "已切换到高级模式；可手动选择并解锁。",
        "Switched to advanced mode; choose and unlock manually.");

    public string SimpleBufferCreated => Pick(
        "简易模式 Vault 已创建；拍摄内容会先进入缓冲。",
        "Simple-mode vault created; captures go to the buffer first.");

    public string SimpleBufferSetupFailed => Pick(
        "无法准备拍摄缓冲，请重试。",
        "Could not prepare the capture buffer; please try again.");

    public string SimpleDestinationFull => Pick(
        "目标相册空闲空间不足，请选择其他相册或先清理空间。",
        "The destination album does not have enough free space; choose another album or free some space first.");

    public string SimpleAddAlbumButton => Pick(
        "添加附加相册",
        "Add additional album");

    public string SimpleAddAlbumTitle => Pick(
        "添加附加相册",
        "Add additional album");

    public string SimpleAddAlbumGuidance => Pick(
        "如果已有附加相册，请先输入它的密码并查找；只有未找到匹配时，才可以用新密码新建，已有相册不会被覆盖。",
        "If you already have an additional album, enter its password and search first; only create a new one when no match is found, so existing albums are not overwritten.");

    public string SimpleAddAlbumConfirmLabel => Pick(
        "再次输入新密码",
        "Enter the new password again");

    public string SimpleAddAlbumConfirmPlaceholder => Pick(
        "确认新密码",
        "Confirm new password");

    public string SimpleAddAlbumProbeButton => Pick(
        "查找已有附加相册",
        "Find existing additional album");

    public string SimpleAddAlbumCreateButton => Pick(
        "用此密码新建附加相册",
        "Create additional album with this password");

    public string SimpleAddAlbumNotFound => Pick(
        "没有找到匹配的附加相册。如要新建，请再次输入该密码并确认。",
        "No matching additional album was found. To create one, enter the same password again to confirm.");

    public string SimpleAddAlbumNoFreeSlot => Pick(
        "没有可用的附加相册位置，未新建任何内容。",
        "No additional album position is available; nothing was created.");

    public string SimpleAddAlbumPasswordMismatch => Pick(
        "两次输入的密码不一致。",
        "The passwords do not match.");

    public string SimpleAddAlbumPasswordIsMain => Pick(
        "该密码已用于主相册，请换一个密码。",
        "This password is already used by the main album; choose another password.");

    public string SimpleAddAlbumPasswordExists => Pick(
        "该密码对应的附加相册已存在，请直接查找并打开。",
        "An additional album with this password already exists; search and open it instead.");

    public string SimpleAddAlbumAdded => Pick(
        "附加相册已添加；输入密码即可识别并打开。",
        "Additional album added; enter its password to detect and open it.");

    public string SimpleAddAlbumFailed => Pick(
        "无法添加附加相册，请重试。",
        "Could not add the additional album; please try again.");

    public string SimpleManageAlbumsInSimpleMode => Pick(
        "简易模式下的相册请在简易模式中添加或打开。",
        "Manage simple-mode albums from simple mode.");

    public string SimpleBufferCapturedPhoto(int length, int freeSlots) => Pick(
        $"已存入缓冲（{FormatByteSize(length)}）；剩余 {freeSlots} 个位置。",
        $"Saved to buffer ({FormatByteSize(length)}); {freeSlots} slot(s) free.");

    public string SimpleBufferCapturedVideo(int length, int usedSlots, int freeSlots) => Pick(
        $"已存入缓冲（{FormatByteSize(length)}，占用 {usedSlots} 个位置）；剩余 {freeSlots} 个位置。",
        $"Saved to buffer ({FormatByteSize(length)}, {usedSlots} slot(s)); {freeSlots} slot(s) free.");

    public string SimpleBufferCapturedAudio(int length, int usedSlots, int freeSlots) => Pick(
        $"录音已存入缓冲（{FormatByteSize(length)}，占用 {usedSlots} 个位置）；剩余 {freeSlots} 个位置。",
        $"Audio saved to buffer ({FormatByteSize(length)}, {usedSlots} slot(s)); {freeSlots} slot(s) free.");

    public string SimpleTransferSucceeded => Pick(
        "已转存并从缓冲移除。",
        "Moved and removed from the buffer.");

    public string SimpleTransferFailed => Pick(
        "转存失败，请稍后重试。",
        "Move failed; please try again.");

    public string SimpleBufferItemDeleted => Pick(
        "已从缓冲删除选中项。",
        "Deleted the selected buffered item.");

    public string SimpleDeleteConfirmTitle => Pick(
        "删除缓冲项？",
        "Delete buffered item?");

    public string SimpleDeleteConfirmMessage => Pick(
        "将从缓冲中移除选中项；内容无法恢复。",
        "The selected item will be removed from the buffer and cannot be recovered.");

    public string SimpleDeleteConfirmButton => Pick("删除", "Delete");

    public string SimpleMainAlbumTitle => Pick("主相册", "Main album");

    public string SimpleAdditionalAlbumTitle => Pick("附加相册", "Additional album");

    public string SimpleAlbumSubtitle => Pick(
        "相册内容保持加密；可在此管理照片和文件。",
        "Album contents stay encrypted; manage photos and files here.");

    public string SimpleBufferFullStatus => Pick(
        "拍摄缓冲已满，请先转存或删除内容。",
        "The capture buffer is full; transfer or delete items first.");

    public string SimpleModeInitializingStatus => Pick(
        "正在准备简易模式...",
        "Preparing simple mode...");

    public string CameraVideoConfirmMessageSimple(int availableSlots) => Pick(
        $"将录入拍摄缓冲，最多可用 {availableSlots} 个位置。",
        $"Recording into the capture buffer with up to {availableSlots} slot(s).");

    public string SimpleAlbumUnlocked(int mediaCount) => Pick(
        $"相册已解锁，发现 {mediaCount} 项内容。",
        $"Album unlocked with {mediaCount} item(s).");

    public string SimpleAlbumPhotoCaptured(int length) => Pick(
        $"已存入相册（{FormatByteSize(length)}）。",
        $"Saved to album ({FormatByteSize(length)}).");

    public string SimpleAlbumVideoCaptured(int length) => Pick(
        $"已存入相册（{FormatByteSize(length)}）。",
        $"Saved to album ({FormatByteSize(length)}).");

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
