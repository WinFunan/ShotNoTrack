// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ShotNoTrack.Core;
using ShotNoTrack.Services;

namespace ShotNoTrack.ViewModels;

public enum OobePage
{
    Privacy,
    VaultLayout,
    BasePassword,
    Options,
}

public partial class MainViewModel : ViewModelBase
{
    private const int MinStartupBaseCount = 8;
    private const int MaxStartupBaseCount = 20;
    private const int MinStartupSlotSizeKib = 2 * 1024;
    private const int MaxStartupSlotSizeKib = 10 * 1024;
    private const int MaxPasswordChars = 1024;
    private const int MaxRecoveryCodeChars = 512;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly PinnedCharBuffer _password = new(MaxPasswordChars);
    private readonly PinnedCharBuffer _simpleAdditionalPassword1 = new(MaxPasswordChars);
    private readonly PinnedCharBuffer _simpleAdditionalPassword2 = new(MaxPasswordChars);
    private readonly PinnedCharBuffer _simpleAddAlbumPassword = new(MaxPasswordChars);
    private readonly PinnedCharBuffer _simpleAddAlbumConfirmPassword = new(MaxPasswordChars);
    private readonly PinnedCharBuffer _simpleResetPassword = new(MaxPasswordChars);
    private readonly PinnedCharBuffer _simpleResetConfirmPassword = new(MaxPasswordChars);
    private readonly PinnedCharBuffer _recoveryCodeInput = new(MaxRecoveryCodeChars);
    private readonly ObservableCollection<string> _simpleBufferSlots = new();
    private readonly List<int> _simpleBufferSlotIndices = new();
    private readonly ObservableCollection<string> _simpleResetAlbumChoices = new();
    private readonly List<int> _simpleResetTargetBaseIndices = new();
    private Vault? _vault;
    private VaultSession? _simpleBufferSession;
    private SimpleModeState? _simpleModeState;
    private PinnedByteBuffer? _headerKey;
    private int _vaultGeneration;
    private int _selectedSimplePresetIndex;
    private bool _isSimpleModeSelected;
    private bool _isMlKem1024Selected;
    private bool _useHardenedArgon2;
    private bool _pendingSimpleModeCreate;
    private bool _isSimpleModeActive;
    private bool _isSimpleModeReady;
    private bool _isSimpleModeInitializing;
    private bool _enableSimpleAdditionalAlbum1;
    private bool _enableSimpleAdditionalAlbum2;
    private int _selectedSimpleBufferSlotListIndex = -1;
    private int _pendingSimpleDeleteSlotIndex = -1;
    private bool _isSimpleDeleteConfirmVisible;
    private bool _isSimpleAddAlbumDialogVisible;
    private bool _isSimpleAddAlbumNewVisible;
    private string _simpleAddAlbumMessage = string.Empty;
    private bool _isSimpleResetAlbumDialogVisible;
    private string _simpleResetAlbumMessage = string.Empty;
    private int _simpleResetAlbumChoiceIndex = -1;
    private bool _isSimpleResetAcknowledged;
    private bool _disposed;
    private bool _startupCaptureAttempted;
    private bool _keyboardShift;
    private bool _keyboardSymbols;
    private string? _pendingExternalUrl;
    private SntexImportSource? _pendingSntexImportSource;
    private string? _pendingSntexImportDestination;
    private int? _pendingActivateBaseIndex;
    private VaultConfig? _pendingCreateConfig;
    private bool _oobeWasShown;
    private bool _pendingOobeKeystoreEnable;
    private Func<Task>? _screenOffMaintenanceHandler;
    private DispatcherTimer? _screenshotProtectionChallengeLockoutTimer;
    private DateTimeOffset _screenshotProtectionChallengeLockoutUntil;

    [ObservableProperty]
    private string _vaultPath = string.Empty;

    public Localization L => Localization.Current;

    public bool IsVaultLocationControlAvailable =>
        PlatformServices.VaultLocationPicker is { IsSupported: true };

    private static VaultEnvelopeProfile PlatformVaultEnvelopeProfile =>
        PlatformServices.IsDesktopPlatform
            ? VaultEnvelopeProfile.Windows
            : VaultEnvelopeProfile.Standard;

    private static VaultFileTimestampObfuscation PlatformFileTimestampObfuscation =>
        PlatformServices.IsDesktopPlatform
            ? (AppPreferences.PcRandomizeContainerDatesEnabled
                ? VaultFileTimestampObfuscation.AllTimestamps
                : VaultFileTimestampObfuscation.Disabled)
            : VaultFileTimestampObfuscation.ManifestDefault;

    public ObservableCollection<string> Bases { get; } = new();

    [ObservableProperty]
    private string _status = Localization.Current.StatusReady;

    public bool HasStatus =>
        !string.IsNullOrWhiteSpace(Status) &&
        !string.Equals(Status, L.StatusReady, StringComparison.Ordinal) &&
        !string.Equals(Status, L.RecoveryUnlockPrompt, StringComparison.Ordinal);

    partial void OnStatusChanged(string value)
    {
        OnPropertyChanged(nameof(HasStatus));
        OnPropertyChanged(nameof(ShowStandardStatusBanner));
    }

    public bool ShowStandardStatusBanner => IsStandardVaultPageVisible && HasStatus;

    /// <summary>
    /// Raised when the view model clears the password so the view can clear
    /// the system password TextBox (which itself holds a framework string
    /// while using the system IME).
    /// </summary>
    public event Action? PasswordFieldCleared;

    public event Action? RecoveryCodeFieldCleared;

    [ObservableProperty]
    private bool _isPrivacyPolicyAccepted;

    [ObservableProperty]
    private bool _autoCoverTrafficOnScreenOff = AppPreferences.CoverTrafficOnScreenOff;

    partial void OnAutoCoverTrafficOnScreenOffChanged(bool value)
    {
        AppPreferences.CoverTrafficOnScreenOff = value;
    }

    [ObservableProperty]
    private bool _flipMtimeOnScreenOff = AppPreferences.FlipMtimeOnScreenOff;

    partial void OnFlipMtimeOnScreenOffChanged(bool value)
    {
        AppPreferences.FlipMtimeOnScreenOff = value;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UseSystemPasswordBox))]
    private bool _secureKeyboardEnabled = AppPreferences.SecureKeyboardEnabled;

    partial void OnSecureKeyboardEnabledChanged(bool value)
    {
        AppPreferences.SecureKeyboardEnabled = value;
        IsSecureKeyboardVisible = false;
        // Do not leave a secret in one input path after switching input modes.
        ClearPassword();
    }

    [ObservableProperty]
    private bool _isSecureKeyboardVisible;

    public const int ScreenshotProtectionChallengeTargetCount = 4;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScreenshotProtectionStatusText))]
    [NotifyPropertyChangedFor(nameof(ScreenshotProtectionToggleButtonText))]
    private bool _isScreenshotProtectionEnabled = AppPreferences.ScreenshotProtectionEnabled;

    partial void OnIsScreenshotProtectionEnabledChanged(bool value)
    {
        AppPreferences.ScreenshotProtectionEnabled = value;
        PlatformServices.ScreenshotProtection?.Apply(value);
    }

    [ObservableProperty]
    private bool _isScreenshotProtectionChallengeVisible;

    [ObservableProperty]
    private int _screenshotProtectionChallengeGeneration;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScreenshotProtectionChallengeProgressText))]
    private int _screenshotProtectionChallengeProgress;

    [ObservableProperty]
    private string _screenshotProtectionChallengeMessage = string.Empty;

    [ObservableProperty]
    private bool _isScreenshotProtectionChallengeLocked;

    [ObservableProperty]
    private string _screenshotProtectionChallengeLockoutMessage = string.Empty;

    public string ScreenshotProtectionStatusText => IsScreenshotProtectionEnabled
        ? L.ScreenshotProtectionStatusEnabled
        : L.ScreenshotProtectionStatusDisabled;

    public string ScreenshotProtectionToggleButtonText => IsScreenshotProtectionEnabled
        ? L.ScreenshotProtectionDisableButton
        : L.ScreenshotProtectionEnableButton;

    public string ScreenshotProtectionChallengeProgressText =>
        L.ScreenshotProtectionChallengeProgress(
            ScreenshotProtectionChallengeProgress,
            ScreenshotProtectionChallengeTargetCount);

    public string VaultBaseCountValue => string.IsNullOrWhiteSpace(BaseCountText) ? "—" : BaseCountText;

    public string VaultSlotsPerBaseValue => string.IsNullOrWhiteSpace(SlotsPerBaseText) ? "—" : SlotsPerBaseText;

    public string VaultSlotSizeValue => string.IsNullOrWhiteSpace(SlotSizeKibText)
        ? "—"
        : $"{SlotSizeKibText} KiB";

    partial void OnBaseCountTextChanged(string value)
        => OnPropertyChanged(nameof(VaultBaseCountValue));

    partial void OnSlotsPerBaseTextChanged(string value)
        => OnPropertyChanged(nameof(VaultSlotsPerBaseValue));

    partial void OnSlotSizeKibTextChanged(string value)
        => OnPropertyChanged(nameof(VaultSlotSizeValue));

    public bool UseSystemPasswordBox => !SecureKeyboardEnabled;

    public string MaskedPassword => new('*', _password.Length);

    public bool HasPassword => _password.Length > 0;

    public bool HasNoPassword => _password.Length == 0;

    public int PasswordStrengthScore => EvaluatePasswordStrength(_password.AsReadOnlySpan());

    public double PasswordStrengthValue => PasswordStrengthScore;

    public string PasswordStrengthText => L.PasswordStrengthText(PasswordStrengthScore);

    public ObservableCollection<SecureKeyboardRow> SecureKeyboardRows { get; } = new();

    [ObservableProperty]
    private string _slotIndexText = "0";

    [ObservableProperty]
    private string _baseCountText = VaultLayout.DefaultBaseCount.ToString();

    [ObservableProperty]
    private string _slotsPerBaseText = VaultLayout.DefaultSlotsPerBase.ToString();

    [ObservableProperty]
    private string _slotSizeKibText = (VaultLayout.DefaultSlotBodySize / 1024).ToString();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VaultLayoutToggleButtonText))]
    private bool _isVaultLayoutExpanded;

    public string VaultLayoutToggleButtonText => IsVaultLayoutExpanded
        ? L.VaultLayoutCollapseButton
        : L.VaultLayoutExpandButton;

    [ObservableProperty]
    private bool _isCreateRangeWarningVisible;

    public bool IsCameraAvailable => PlatformServices.Camera is { IsSupported: true };

    public bool IsAudioCaptureAvailable => PlatformServices.AudioCapture is { IsSupported: true };

    public bool IsVideoOverflowPickerAvailable =>
        IsCameraAvailable && !PlatformServices.IsDesktopPlatform;

    public bool IsDangerEmergencyExitVisible =>
        IsDangerModeEnabled &&
        PlatformServices.IsDesktopPlatform &&
        PlatformServices.DangerStressTrigger is { IsSupported: true };

    public bool IsAccessibilityBlockAvailable =>
        PlatformServices.AccessibilityPrivacy is { IsSupported: true };

    public bool IsTapjackingProtectionAvailable =>
        PlatformServices.TapjackingProtection is { IsSupported: true };

    public bool IsAndroidPrivacyControlsAvailable =>
        IsAccessibilityBlockAvailable || IsTapjackingProtectionAvailable;

    public bool IsScreenOffMaintenanceAvailable => !PlatformServices.IsDesktopPlatform;

    public bool IsDangerEnhancedStressAvailable => !PlatformServices.IsDesktopPlatform;

    public bool IsDangerEnhancedStressOptionVisible =>
        IsDangerModeEnabled && IsDangerEnhancedStressAvailable;

    public bool IsDangerPcHoldKeyAvailable => PlatformServices.IsDesktopPlatform;

    public bool IsDangerPcHoldKeyOptionVisible =>
        IsDangerModeEnabled && IsDangerPcHoldKeyAvailable;

    public bool IsPcContainerDateSettingAvailable => PlatformServices.IsDesktopPlatform;

    [RelayCommand]
    private void ToggleVaultLayout()
    {
        IsVaultLayoutExpanded = !IsVaultLayoutExpanded;
    }

    [ObservableProperty]
    private int _selectedBaseIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNavigationRailCollapsed))]
    [NotifyPropertyChangedFor(nameof(NavigationRailWidth))]
    private bool _isNavigationRailExpanded;

    public bool IsDesktopLayout => PlatformServices.IsDesktopPlatform;

    public bool IsMobileLayout => !PlatformServices.IsDesktopPlatform;

    public bool IsNavigationRailCollapsed => !IsNavigationRailExpanded;

    public double NavigationRailWidth => IsNavigationRailExpanded ? 232 : 72;

    [RelayCommand]
    private void ToggleNavigationRail()
    {
        IsNavigationRailExpanded = !IsNavigationRailExpanded;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOobePrivacyPage))]
    [NotifyPropertyChangedFor(nameof(IsOobeVaultLayoutPage))]
    [NotifyPropertyChangedFor(nameof(IsOobeBasePasswordPage))]
    [NotifyPropertyChangedFor(nameof(IsOobeOptionsPage))]
    [NotifyPropertyChangedFor(nameof(IsOobeFirstPage))]
    [NotifyPropertyChangedFor(nameof(CanOobeGoBack))]
    [NotifyPropertyChangedFor(nameof(IsOobeLastPage))]
    [NotifyPropertyChangedFor(nameof(OobeProgressValue))]
    [NotifyPropertyChangedFor(nameof(OobeStepProgressText))]
    private OobePage _oobePage = OobePage.Privacy;

    public bool IsOobePrivacyPage => OobePage == OobePage.Privacy;

    public bool IsOobeVaultLayoutPage => OobePage == OobePage.VaultLayout;

    public bool IsOobeBasePasswordPage => OobePage == OobePage.BasePassword;

    public bool IsOobeOptionsPage => OobePage == OobePage.Options;

    public bool IsOobeFirstPage => OobePage == OobePage.Privacy;

    public bool CanOobeGoBack => OobePage != OobePage.Privacy;

    public bool IsOobeLastPage => OobePage == OobePage.Options;

    public double OobeProgressValue => (int)OobePage + 1;

    public string OobeStepProgressText => L.OobeStepProgress((int)OobePage + 1, 4);

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDangerEnhancedStressOptionVisible))]
    [NotifyPropertyChangedFor(nameof(IsDangerPcHoldKeyOptionVisible))]
    [NotifyPropertyChangedFor(nameof(IsDangerEmergencyExitVisible))]
    private bool _isDangerModeEnabled;

    partial void OnIsDangerModeEnabledChanged(bool value)
    {
        DangerModeState.IsEnabled = value;
        if (value)
        {
            VaultHeaderSession.Clear();
        }
    }

    private int _simpleBufferFreeCount;
    private int _simpleBufferUsedCount;

    public bool IsSimpleModeAvailable => PlatformServices.SimpleModeKeyProtector is { IsAvailable: true };

    public bool IsSimpleModeUnavailable => !IsSimpleModeAvailable;

    public bool IsSimpleModeSelected
    {
        get => _isSimpleModeSelected;
        set => SetSimpleModeSelected(value);
    }

    public bool IsAdvancedModeSelected
    {
        get => !_isSimpleModeSelected;
        set
        {
            if (value)
            {
                SetSimpleModeSelected(false);
            }
        }
    }

    public bool IsMlKem768Selected
    {
        get => !_isMlKem1024Selected;
        set
        {
            if (value)
            {
                SetMlKem1024Selected(false);
            }
        }
    }

    public bool IsMlKem1024Selected
    {
        get => _isMlKem1024Selected;
        set => SetMlKem1024Selected(value);
    }

    public string KemModeSummary => L.MlKemModeSummary(
        IsMlKem1024Selected ? L.Kem1024ModeLabel : L.Kem768ModeLabel);

    private void SetMlKem1024Selected(bool value)
    {
        if (_isMlKem1024Selected == value)
        {
            return;
        }

        _isMlKem1024Selected = value;
        OnPropertyChanged(nameof(IsMlKem1024Selected));
        OnPropertyChanged(nameof(IsMlKem768Selected));
        OnPropertyChanged(nameof(KemModeSummary));
    }

    public bool IsArgon2StandardSelected
    {
        get => !_useHardenedArgon2;
        set
        {
            if (value)
            {
                SetArgon2Hardened(false);
            }
        }
    }

    public bool IsArgon2HardenedSelected
    {
        get => _useHardenedArgon2;
        set => SetArgon2Hardened(value);
    }

    public string Argon2Summary => L.Argon2Summary(
        IsArgon2HardenedSelected ? L.Argon2HardenedLabel : L.Argon2StandardLabel);

    private Argon2Parameters SelectedArgon2Parameters =>
        _useHardenedArgon2 ? Argon2Parameters.Hardened : Argon2Parameters.Standard;

    private void SetArgon2Hardened(bool value)
    {
        if (_useHardenedArgon2 == value)
        {
            return;
        }

        _useHardenedArgon2 = value;
        OnPropertyChanged(nameof(IsArgon2HardenedSelected));
        OnPropertyChanged(nameof(IsArgon2StandardSelected));
        OnPropertyChanged(nameof(Argon2Summary));
    }

    public bool IsSimplePresetLight
    {
        get => _selectedSimplePresetIndex == 0;
        set { if (value) SelectSimplePreset(0); }
    }

    public bool IsSimplePresetStandard
    {
        get => _selectedSimplePresetIndex == 1;
        set { if (value) SelectSimplePreset(1); }
    }

    public bool IsSimplePresetLarge
    {
        get => _selectedSimplePresetIndex == 2;
        set { if (value) SelectSimplePreset(2); }
    }

    public string OobePasswordPageTitle => IsSimpleModeSelected
        ? L.OobeSimpleMainPasswordTitle
        : L.OobeBasePasswordPageTitle;

    public string OobePasswordPageHint => IsSimpleModeSelected
        ? L.OobeSimpleMainPasswordHint
        : L.OobeBasePasswordPageHint;

    public string OobePasswordFieldLabel => IsSimpleModeSelected
        ? L.SimpleMainAlbumPasswordLabel
        : L.BasePasswordPlaceholder;

    public bool EnableSimpleAdditionalAlbum1
    {
        get => _enableSimpleAdditionalAlbum1;
        set
        {
            if (_enableSimpleAdditionalAlbum1 == value)
            {
                return;
            }

            _enableSimpleAdditionalAlbum1 = value;
            OnPropertyChanged();
            if (!value)
            {
                _simpleAdditionalPassword1.Clear();
                SimpleAdditionalPasswordCleared?.Invoke();
            }
        }
    }

    public bool EnableSimpleAdditionalAlbum2
    {
        get => _enableSimpleAdditionalAlbum2;
        set
        {
            if (_enableSimpleAdditionalAlbum2 == value)
            {
                return;
            }

            _enableSimpleAdditionalAlbum2 = value;
            OnPropertyChanged();
            if (!value)
            {
                _simpleAdditionalPassword2.Clear();
                SimpleAdditionalPasswordCleared?.Invoke();
            }
        }
    }

    public event Action? SimpleAdditionalPasswordCleared;

    public bool IsSimpleCreateConfirm => _pendingSimpleModeCreate;

    public bool IsAdvancedCreateConfirm => !_pendingSimpleModeCreate;

    public bool IsSimpleModeActive
    {
        get => _isSimpleModeActive;
        private set
        {
            if (_isSimpleModeActive == value)
            {
                return;
            }

            _isSimpleModeActive = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsStandardVaultPageVisible));
        OnPropertyChanged(nameof(ShowStandardStatusBanner));
            OnPropertyChanged(nameof(ShowStandardStatusBanner));
            OnPropertyChanged(nameof(IsSimpleBufferUnavailable));
            OnPropertyChanged(nameof(IsSimpleBufferLoading));
        }
    }

    public bool IsStandardVaultPageVisible => !IsSimpleModeActive;

    public bool IsSimpleModeReady
    {
        get => _isSimpleModeReady;
        private set
        {
            if (_isSimpleModeReady == value)
            {
                return;
            }

            _isSimpleModeReady = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsSimpleBufferUnavailable));
            OnPropertyChanged(nameof(IsSimpleBufferLoading));
            OnPropertyChanged(nameof(HasSimpleBufferReminder));
            OnPropertyChanged(nameof(IsSimpleBufferFull));
        }
    }

    public bool IsSimpleModeInitializing
    {
        get => _isSimpleModeInitializing;
        private set
        {
            if (_isSimpleModeInitializing == value)
            {
                return;
            }

            _isSimpleModeInitializing = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsSimpleBufferUnavailable));
            OnPropertyChanged(nameof(IsSimpleBufferLoading));
        }
    }

    public bool IsSimpleBufferLoading => IsSimpleModeActive && IsSimpleModeInitializing;

    public bool IsSimpleBufferUnavailable => IsSimpleModeActive && !IsSimpleModeReady && !IsSimpleModeInitializing;

    public ObservableCollection<string> SimpleBufferSlots => _simpleBufferSlots;

    public int SelectedSimpleBufferSlotListIndex
    {
        get => _selectedSimpleBufferSlotListIndex;
        set
        {
            if (_selectedSimpleBufferSlotListIndex == value)
            {
                return;
            }

            _selectedSimpleBufferSlotListIndex = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelectedSimpleBufferSlot));
        }
    }

    public bool HasSelectedSimpleBufferSlot =>
        _selectedSimpleBufferSlotListIndex >= 0 &&
        _selectedSimpleBufferSlotListIndex < _simpleBufferSlotIndices.Count;

    public bool IsSimpleDeleteConfirmVisible
    {
        get => _isSimpleDeleteConfirmVisible;
        private set
        {
            if (_isSimpleDeleteConfirmVisible == value)
            {
                return;
            }

            _isSimpleDeleteConfirmVisible = value;
            OnPropertyChanged();
        }
    }

    public bool IsSimpleAddAlbumDialogVisible
    {
        get => _isSimpleAddAlbumDialogVisible;
        private set
        {
            if (_isSimpleAddAlbumDialogVisible == value)
            {
                return;
            }

            _isSimpleAddAlbumDialogVisible = value;
            OnPropertyChanged();
        }
    }

    public bool IsSimpleAddAlbumNewVisible
    {
        get => _isSimpleAddAlbumNewVisible;
        private set
        {
            if (_isSimpleAddAlbumNewVisible == value)
            {
                return;
            }

            _isSimpleAddAlbumNewVisible = value;
            OnPropertyChanged();
        }
    }

    public string SimpleAddAlbumMessage
    {
        get => _simpleAddAlbumMessage;
        private set
        {
            if (_simpleAddAlbumMessage == value)
            {
                return;
            }

            _simpleAddAlbumMessage = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSimpleAddAlbumMessage));
        }
    }

    public bool HasSimpleAddAlbumMessage => !string.IsNullOrEmpty(_simpleAddAlbumMessage);

    public event Action? SimpleAddAlbumFieldsCleared;

    public bool IsSimpleResetAlbumDialogVisible
    {
        get => _isSimpleResetAlbumDialogVisible;
        private set
        {
            if (_isSimpleResetAlbumDialogVisible == value)
            {
                return;
            }

            _isSimpleResetAlbumDialogVisible = value;
            OnPropertyChanged();
        }
    }

    public ObservableCollection<string> SimpleResetAlbumChoices => _simpleResetAlbumChoices;

    public int SimpleResetAlbumChoiceIndex
    {
        get => _simpleResetAlbumChoiceIndex;
        set
        {
            if (_simpleResetAlbumChoiceIndex == value)
            {
                return;
            }

            _simpleResetAlbumChoiceIndex = value;
            OnPropertyChanged();
        }
    }

    public string SimpleResetAlbumMessage
    {
        get => _simpleResetAlbumMessage;
        private set
        {
            if (_simpleResetAlbumMessage == value)
            {
                return;
            }

            _simpleResetAlbumMessage = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSimpleResetAlbumMessage));
        }
    }

    public bool HasSimpleResetAlbumMessage => !string.IsNullOrEmpty(_simpleResetAlbumMessage);

    public bool IsSimpleResetAcknowledged
    {
        get => _isSimpleResetAcknowledged;
        set
        {
            if (_isSimpleResetAcknowledged == value)
            {
                return;
            }

            _isSimpleResetAcknowledged = value;
            OnPropertyChanged();
        }
    }

    public event Action? SimpleResetFieldsCleared;

    public int SimpleBufferTotalSlots => _vault?.Config.SlotsPerBase ?? 0;

    public int SimpleBufferFreeCount => _simpleBufferFreeCount;

    public int SimpleBufferUsedCount => _simpleBufferUsedCount;

    public string SimpleBufferUsageText => L.SimpleBufferUsage(
        SimpleBufferUsedCount,
        SimpleBufferFreeCount,
        SimpleBufferTotalSlots);

    public bool IsSimpleBufferEmpty => _simpleBufferSlotIndices.Count == 0;

    public bool HasSimpleBufferItems => !IsSimpleBufferEmpty;

    public bool IsSimpleBufferFull =>
        IsSimpleModeActive && IsSimpleModeReady && SimpleBufferFreeCount == 0;

    public bool HasSimpleBufferReminder
    {
        get
        {
            if (!IsSimpleModeActive || !IsSimpleModeReady || SimpleBufferTotalSlots <= 0)
            {
                return false;
            }

            if (SimpleBufferFreeCount == 0)
            {
                return true;
            }

            return SimpleBufferFreeCount <= Math.Max(1, SimpleBufferTotalSlots / 4);
        }
    }

    public string SimpleBufferReminderText =>
        SimpleBufferFreeCount == 0 ? L.SimpleBufferReminderFull : L.SimpleBufferReminderNear;

    public void ReplaceSimpleAdditionalPassword(int index, ReadOnlySpan<char> text)
    {
        if (_disposed)
        {
            return;
        }

        var buffer = index == 1 ? _simpleAdditionalPassword1 : _simpleAdditionalPassword2;
        if (text.Length > buffer.Capacity)
        {
            text = text[..buffer.Capacity];
        }

        buffer.Set(text);
    }

    public void ReplaceSimpleAddAlbumPassword(ReadOnlySpan<char> text)
    {
        if (_disposed)
        {
            return;
        }

        if (text.Length > _simpleAddAlbumPassword.Capacity)
        {
            text = text[.._simpleAddAlbumPassword.Capacity];
        }

        _simpleAddAlbumPassword.Set(text);
        if (IsSimpleAddAlbumNewVisible)
        {
            IsSimpleAddAlbumNewVisible = false;
            SimpleAddAlbumMessage = string.Empty;
        }
    }

    public void ReplaceSimpleAddAlbumConfirmPassword(ReadOnlySpan<char> text)
    {
        if (_disposed)
        {
            return;
        }

        if (text.Length > _simpleAddAlbumConfirmPassword.Capacity)
        {
            text = text[.._simpleAddAlbumConfirmPassword.Capacity];
        }

        _simpleAddAlbumConfirmPassword.Set(text);
    }

    private void ClearSimpleAddAlbumFields()
    {
        _simpleAddAlbumPassword.Clear();
        _simpleAddAlbumConfirmPassword.Clear();
        SimpleAddAlbumFieldsCleared?.Invoke();
    }

    public void ReplaceSimpleResetPassword(ReadOnlySpan<char> text)
    {
        if (_disposed)
        {
            return;
        }

        if (text.Length > _simpleResetPassword.Capacity)
        {
            text = text[.._simpleResetPassword.Capacity];
        }

        _simpleResetPassword.Set(text);
        SimpleResetAlbumMessage = string.Empty;
    }

    public void ReplaceSimpleResetConfirmPassword(ReadOnlySpan<char> text)
    {
        if (_disposed)
        {
            return;
        }

        if (text.Length > _simpleResetConfirmPassword.Capacity)
        {
            text = text[.._simpleResetConfirmPassword.Capacity];
        }

        _simpleResetConfirmPassword.Set(text);
        SimpleResetAlbumMessage = string.Empty;
    }

    private void ClearSimpleResetFields()
    {
        _simpleResetPassword.Clear();
        _simpleResetConfirmPassword.Clear();
        SimpleResetFieldsCleared?.Invoke();
    }

    private void SetSimpleModeSelected(bool value)
    {
        if (value == _isSimpleModeSelected)
        {
            return;
        }

        if (value && !IsSimpleModeAvailable)
        {
            Status = L.SimpleModeUnavailable;
            OnPropertyChanged(nameof(IsSimpleModeSelected));
            OnPropertyChanged(nameof(IsAdvancedModeSelected));
            return;
        }

        _isSimpleModeSelected = value;
        OnPropertyChanged(nameof(IsSimpleModeSelected));
        OnPropertyChanged(nameof(IsAdvancedModeSelected));
        OnPropertyChanged(nameof(OobePasswordPageTitle));
        OnPropertyChanged(nameof(OobePasswordPageHint));
        OnPropertyChanged(nameof(OobePasswordFieldLabel));
        if (!value)
        {
            EnableSimpleAdditionalAlbum1 = false;
            EnableSimpleAdditionalAlbum2 = false;
        }
    }

    private void SelectSimplePreset(int index)
    {
        if (index < 0 || index >= SimpleModeConstants.Presets.Count ||
            _selectedSimplePresetIndex == index)
        {
            return;
        }

        _selectedSimplePresetIndex = index;
        OnPropertyChanged(nameof(IsSimplePresetLight));
        OnPropertyChanged(nameof(IsSimplePresetStandard));
        OnPropertyChanged(nameof(IsSimplePresetLarge));
    }

    [ObservableProperty]
    private bool _isDangerEnhancedStressEnabled = AppPreferences.DangerEnhancedStressEnabled;

    partial void OnIsDangerEnhancedStressEnabledChanged(bool value)
    {
        AppPreferences.DangerEnhancedStressEnabled = value;
        RevokeDangerGraceSession();
    }

    [ObservableProperty]
    private bool _isDangerPcHoldKeyEnabled = AppPreferences.DangerPcHoldKeyEnabled;

    partial void OnIsDangerPcHoldKeyEnabledChanged(bool value)
    {
        AppPreferences.DangerPcHoldKeyEnabled = value;
        RevokeDangerGraceSession();
    }

    [ObservableProperty]
    private bool _pcRandomizeContainerDatesEnabled = AppPreferences.PcRandomizeContainerDatesEnabled;

    partial void OnPcRandomizeContainerDatesEnabledChanged(bool value)
    {
        AppPreferences.PcRandomizeContainerDatesEnabled = value;
        var vault = _vault;
        if (vault is null)
        {
            return;
        }

        vault.FileTimestampObfuscation = PlatformFileTimestampObfuscation;
        if (value)
        {
            try
            {
                vault.ApplyFileTimestampObfuscation();
            }
            catch (ObjectDisposedException)
            {
                // The vault was disposed concurrently with the preference change.
            }
        }
    }

    [ObservableProperty]
    private bool _isVideoOverflowSlotPickerEnabled = AppPreferences.VideoOverflowSlotPickerEnabled;

    partial void OnIsVideoOverflowSlotPickerEnabledChanged(bool value)
    {
        AppPreferences.VideoOverflowSlotPickerEnabled = value;
    }

    [ObservableProperty]
    private bool _isAccessibilityBlocked = AppPreferences.AccessibilityBlocked;

    partial void OnIsAccessibilityBlockedChanged(bool value)
    {
        AppPreferences.AccessibilityBlocked = value;
        ApplyAccessibilityPolicy();
    }

    [ObservableProperty]
    private bool _isTapjackingProtectionEnabled = AppPreferences.TapjackingProtectionEnabled;

    partial void OnIsTapjackingProtectionEnabledChanged(bool value)
    {
        AppPreferences.TapjackingProtectionEnabled = value;
        ApplyTapjackingProtectionPolicy();
    }

    [ObservableProperty]
    private bool _doNotPersistVaultLocation;

    partial void OnDoNotPersistVaultLocationChanged(bool value)
    {
        if (!PlatformServices.IsDesktopPlatform)
        {
            return;
        }

        VaultLocationStore.SetDoNotPersist(
            value,
            string.IsNullOrWhiteSpace(VaultPath) ? null : VaultPath);
        Status = value ? L.VaultLocationEphemeralOnHint : L.VaultLocationEphemeralOffHint;
    }

    [ObservableProperty]
    private bool _isOobeKeystoreRequested = AppPreferences.OobeKeystoreRequested;

    partial void OnIsOobeKeystoreRequestedChanged(bool value)
    {
        AppPreferences.OobeKeystoreRequested = value;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMainVisible))]
    private bool _isOobeVisible;

    partial void OnIsOobeVisibleChanged(bool value)
    {
        ApplyAccessibilityPolicy();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMainVisible))]
    private bool _isVaultLocked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMainVisible))]
    private bool _isVaultLocationSelectionRequired;

    [ObservableProperty]
    private bool _isRecoveryKeyDialogVisible;

    [ObservableProperty]
    private string _recoveryKeyText = string.Empty;

    [ObservableProperty]
    private bool _isRecoveryKeyConfirmed;

    [ObservableProperty]
    private bool _isKeystoreHeaderEnabled;

    [ObservableProperty]
    private bool _isLocalAutoUnlockEnabled;

    [ObservableProperty]
    private bool _isLocalAutoUnlockConfirmVisible;

    [ObservableProperty]
    private bool _isLocalAutoUnlockWarningAccepted;

    [ObservableProperty]
    private bool _isAboutVisible;

    [ObservableProperty]
    private bool _isSettingsVisible;

    [ObservableProperty]
    private bool _isCreateConfirmVisible;

    [ObservableProperty]
    private string _createConfirmSummary = string.Empty;

    [ObservableProperty]
    private string _createConfirmSize = string.Empty;

    [ObservableProperty]
    private bool _isActivateConfirmVisible;

    [ObservableProperty]
    private string _activateConfirmMessage = string.Empty;

    [ObservableProperty]
    private bool _isExternalLinkConfirmVisible;

    [ObservableProperty]
    private bool _isSntexExportResultVisible;

    [ObservableProperty]
    private string _sntexExportDestination = string.Empty;

    [ObservableProperty]
    private string _sntexExportExchangeKey = string.Empty;

    [ObservableProperty]
    private bool _isSntexExportKeyConfirmed;

    [ObservableProperty]
    private bool _isSntexImportDialogVisible;

    [ObservableProperty]
    private string _sntexImportSourceName = string.Empty;

    [ObservableProperty]
    private string _sntexImportExchangeKeyInput = string.Empty;

    [ObservableProperty]
    private string _sntexImportError = string.Empty;

    partial void OnSntexImportErrorChanged(string value)
        => OnPropertyChanged(nameof(HasSntexImportError));

    [ObservableProperty]
    private bool _isSntexImportOverwriteConfirmVisible;

    [ObservableProperty]
    private string _sntexImportOverwriteMessage = string.Empty;

    [ObservableProperty]
    private string _sntexError = string.Empty;

    partial void OnSntexErrorChanged(string value)
        => OnPropertyChanged(nameof(HasSntexError));

    public bool HasSntexError => !string.IsNullOrWhiteSpace(SntexError);

    public bool HasSntexImportError => !string.IsNullOrWhiteSpace(SntexImportError);

    public bool IsSntexExchangeAvailable => PlatformServices.SntexFiles is { IsSupported: true };

    public bool CanExportSntex => IsSntexExchangeAvailable && _vault is not null && !IsBusy;

    public bool CanImportSntex => IsSntexExchangeAvailable && !IsBusy;

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanExportSntex));
        OnPropertyChanged(nameof(CanImportSntex));
    }

    public bool IsMainVisible => !IsOobeVisible && !IsVaultLocked && !IsVaultLocationSelectionRequired;

    public bool IsStartupMain => AppPreferences.StartupScreen == StartupScreenKind.Main;

    public bool IsStartupCamera => AppPreferences.StartupScreen == StartupScreenKind.Camera;

    public bool IsKeystoreHeaderAvailable => PlatformServices.HeaderKeyProtector is { IsAvailable: true };

    public bool IsCngNoPresenceCompatibilityAvailable =>
        PlatformServices.IsDesktopPlatform &&
        PlatformServices.HeaderKeyProtector is { IsAvailable: true } &&
        PlatformServices.HeaderKeyProtector is IUserPresenceConfigurableHeaderKeyProtector;

    [ObservableProperty]
    private bool _isWindowsCngNoPresenceCompatEnabled = AppPreferences.WindowsCngNoPresenceCompatEnabled;

    partial void OnIsWindowsCngNoPresenceCompatEnabledChanged(bool value)
    {
        AppPreferences.WindowsCngNoPresenceCompatEnabled = value;
        ApplyHeaderKeyProtectorPresencePolicy();
        OnPropertyChanged(nameof(KeystoreStatusText));
    }

    private void ApplyHeaderKeyProtectorPresencePolicy()
    {
        if (PlatformServices.HeaderKeyProtector is IUserPresenceConfigurableHeaderKeyProtector policy)
        {
            policy.SetRequiresUserPresence(!IsWindowsCngNoPresenceCompatEnabled);
        }
    }

    public bool CanRetryKeystoreUnlock =>
        IsVaultLocked &&
        IsKeystoreHeaderEnabled &&
        PlatformServices.HeaderKeyProtector is { IsAvailable: true, HasKeystoreKey: true };

    public string KeystoreToggleButtonText =>
        IsKeystoreHeaderEnabled ? L.KeystoreDisableButton : L.KeystoreEnableButton;

    public string KeystoreStatusText
    {
        get
        {
            if (!IsKeystoreHeaderEnabled)
            {
                return L.KeystoreStatusDisabled;
            }

            if (PlatformServices.HeaderKeyProtector is IHeaderKeyProtectorInfo info &&
                !string.IsNullOrWhiteSpace(info.ActiveProviderName))
            {
                return L.KeystoreStatusEnabledWithProvider(info.ActiveProviderName, info.IsHardwareBacked);
            }

            return L.KeystoreStatusEnabled;
        }
    }

    public string LocalAutoUnlockToggleButtonText =>
        IsLocalAutoUnlockEnabled ? L.LocalAutoUnlockDisableButton : L.LocalAutoUnlockEnableButton;

    public string LocalAutoUnlockStatusText =>
        IsLocalAutoUnlockEnabled ? L.LocalAutoUnlockStatusEnabled : L.LocalAutoUnlockStatusDisabled;

    public MainViewModel()
    {
        // Danger Mode is intentionally ephemeral: every fresh app start begins with it off.
        DangerModeState.IsEnabled = false;
        Localization.Current.PropertyChanged += OnLocalizationChanged;
        BaseOperationsEvents.Closed += OnBaseOperationsClosed;
        _screenOffMaintenanceHandler = ApplyScreenOffMaintenanceAsync;
        PlatformServices.ScreenOffMaintenanceHandler = _screenOffMaintenanceHandler;

        _doNotPersistVaultLocation =
            PlatformServices.IsDesktopPlatform && VaultLocationStore.DoNotPersist;

        try
        {
            if (PlatformServices.IsDesktopPlatform)
            {
                var resolved = VaultLocationStore.ResolveStartupVaultPath(out var requiresManualSelection);
                VaultPath = requiresManualSelection ? string.Empty : resolved;
            }
            else
            {
                VaultPath = VaultPaths.DefaultVaultPath;
            }
        }
        catch
        {
            VaultPath = string.Empty;
            Status = L.VaultPathUnavailable;
        }

        SyncBoundHeaderKeyProtectorVaultPath();
        ApplyHeaderKeyProtectorPresencePolicy();

        // First-run onboarding: show OOBE only when a location is selected but
        // no vault file exists yet. If desktop configured "do not persist
        // location", no path is loaded and the user must choose one first.
        // Existing vaults start locked: the header key must be recovered through
        // platform key protection (opt-in via Settings) or the external recovery
        // key before the main UI is revealed.
        var hasSelectedPath = !string.IsNullOrWhiteSpace(VaultPath);
        var vaultExists = hasSelectedPath && File.Exists(VaultPath);
        IsVaultLocationSelectionRequired = PlatformServices.IsDesktopPlatform && !hasSelectedPath;
        IsOobeVisible = hasSelectedPath && !vaultExists;
        _oobeWasShown = IsOobeVisible;
        IsVaultLocked = vaultExists;
        IsVaultLayoutExpanded = !vaultExists;
        IsKeystoreHeaderEnabled = AppPreferences.KeystoreHeaderEnabled;
        IsLocalAutoUnlockEnabled = AppPreferences.LocalAutoUnlockEnabled;

        // New-vault defaults fluctuate so the layout does not look like a fixed fingerprint.
        var defaultBaseCount = RandomNumberGenerator.GetInt32(MinStartupBaseCount, MaxStartupBaseCount + 1);
        BaseCountText = defaultBaseCount.ToString();
        SlotsPerBaseText = VaultLayout.DefaultSlotsPerBase.ToString();
        SlotSizeKibText = RandomNumberGenerator.GetInt32(MinStartupSlotSizeKib, MaxStartupSlotSizeKib + 1).ToString();
        RebuildBases(defaultBaseCount);
        RebuildSecureKeyboard();

        if (IsVaultLocked)
        {
            // Platform services (Keystore protector, camera) are wired by
            // MainActivity just after base.OnCreate; posting lets startup finish.
            Dispatcher.UIThread.Post(() => _ = TryInitialVaultUnlockAsync());
        }
    }

    private async Task TryInitialVaultUnlockAsync()
    {
        if (_disposed || !IsVaultLocked)
        {
            return;
        }

        using (var cachedHeaderKey = new PinnedByteBuffer(VaultLayout.HeaderKeySize))
        {
            if (VaultHeaderSession.TryCopy(VaultPath, cachedHeaderKey.AsSpan()) &&
                OpenVaultWithHeaderKey(cachedHeaderKey.AsReadOnlySpan(), storeSession: false))
            {
                return;
            }
        }

        RefreshKeystoreProperties();
        RefreshLocalAutoUnlockProperties();
        if (AppPreferences.KeystoreHeaderEnabled)
        {
            if (PlatformServices.HeaderKeyProtector is { IsAvailable: true, HasKeystoreKey: true })
            {
                // No structured marker is present at the start of a v4 vault;
                // detection of the matching Keystore entry triggers authentication
                // before the app UI is entered.
                await TryKeystoreUnlockAsync();
                return;
            }

            DisableKeystorePreferenceIfKeyMissing();
        }

        if (AppPreferences.LocalAutoUnlockEnabled)
        {
            TryOpenWithLocalAutoUnlock();
            return;
        }

        Status = L.RecoveryUnlockPrompt;
    }

    private bool TryOpenWithLocalAutoUnlock()
    {
        if (!AppPreferences.LocalAutoUnlockEnabled ||
            AppPreferences.KeystoreHeaderEnabled ||
            string.IsNullOrEmpty(VaultPath))
        {
            return false;
        }

        using var localKey = LocalAutoUnlockStore.TryReadKey();
        if (localKey is null)
        {
            AppPreferences.LocalAutoUnlockEnabled = false;
            IsLocalAutoUnlockEnabled = false;
            RefreshLocalAutoUnlockProperties();
            Status = L.RecoveryUnlockPrompt;
            return false;
        }

        byte[]? headerKey = null;
        try
        {
            if (!Vault.TryUnwrapAutoUnlockHeaderKey(VaultPath, localKey.AsReadOnlySpan(), out headerKey))
            {
                Status = L.LocalAutoUnlockFailedFallback;
                return false;
            }

            try
            {
                // Convenience auto-unlock does not populate the 15-minute auth
                // cache; the local key is the auto-unlock credential.
                return OpenVaultWithHeaderKey(headerKey, storeSession: false);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(headerKey);
                headerKey = null;
            }
        }
        finally
        {
            if (headerKey is not null)
            {
                CryptographicOperations.ZeroMemory(headerKey);
            }
        }
    }

    private void DisableKeystorePreferenceIfKeyMissing()
    {
        var protector = PlatformServices.HeaderKeyProtector;
        if (AppPreferences.KeystoreHeaderEnabled &&
            protector is not { IsAvailable: true, HasKeystoreKey: true })
        {
            AppPreferences.KeystoreHeaderEnabled = false;
            IsKeystoreHeaderEnabled = false;
            RefreshKeystoreProperties();
        }
    }

    private void ApplyUnlockedVault(Vault vault, bool storeSession, bool allowStartupCapture = true)
    {
        DisposeSimpleModeSession();
        _isSimpleModeInitializing = false;
        _isSimpleModeReady = false;
        _isSimpleModeActive = false;
        OnPropertyChanged(nameof(IsSimpleModeActive));
        OnPropertyChanged(nameof(IsSimpleModeReady));
        OnPropertyChanged(nameof(IsSimpleModeInitializing));
        OnPropertyChanged(nameof(IsStandardVaultPageVisible));
        OnPropertyChanged(nameof(ShowStandardStatusBanner));
        OnPropertyChanged(nameof(IsSimpleBufferUnavailable));
        OnPropertyChanged(nameof(IsSimpleBufferLoading));
        OnPropertyChanged(nameof(HasSimpleBufferReminder));
        OnPropertyChanged(nameof(IsSimpleBufferFull));

        _vault?.Dispose();
        _vault = vault;
        _vaultGeneration++;

        _headerKey?.Dispose();
        _headerKey = new PinnedByteBuffer(VaultLayout.HeaderKeySize);
        vault.CopyHeaderKey(_headerKey.AsSpan());
        if (storeSession && !IsDangerModeEnabled)
        {
            VaultHeaderSession.Store(VaultPath, _headerKey.AsReadOnlySpan());
        }

        ApplyVaultConfig(vault.Config);
        IsVaultLayoutExpanded = false;
        IsCreateRangeWarningVisible = false;
        IsVaultLocked = false;
        IsOobeVisible = false;
        SyncBoundHeaderKeyProtectorVaultPath();
        Status = L.ExistingVaultOpened(
            vault.Config.BaseCount,
            vault.Config.SlotsPerBase,
            vault.Config.SlotBodySize / 1024);
        RefreshKeystoreProperties();
        BeginSimpleModeInitialization(vault);

        if (allowStartupCapture && (!IsSimpleModeActive || IsSimpleModeReady))
        {
            ScheduleStartupCameraIfNeeded();
        }
    }

    private void DisposeSimpleModeSession()
    {
        _simpleBufferSession?.Dispose();
        _simpleBufferSession = null;
        _simpleModeState = null;
        _simpleBufferSlots.Clear();
        _simpleBufferSlotIndices.Clear();
        _selectedSimpleBufferSlotListIndex = -1;
        _simpleBufferFreeCount = 0;
        _simpleBufferUsedCount = 0;
        _pendingSimpleDeleteSlotIndex = -1;
        IsSimpleDeleteConfirmVisible = false;
        IsSimpleResetAlbumDialogVisible = false;
        SimpleResetAlbumMessage = string.Empty;
        IsSimpleResetAcknowledged = false;
        SimpleResetAlbumChoiceIndex = -1;
        _simpleResetAlbumChoices.Clear();
        _simpleResetTargetBaseIndices.Clear();
        ClearSimpleResetFields();
        OnPropertyChanged(nameof(SelectedSimpleBufferSlotListIndex));
        OnPropertyChanged(nameof(HasSelectedSimpleBufferSlot));
        NotifySimpleBufferProperties();
    }

    private void ClearSimpleAdditionalPasswords()
    {
        _simpleAdditionalPassword1.Clear();
        _simpleAdditionalPassword2.Clear();
        SimpleAdditionalPasswordCleared?.Invoke();
    }

    private void ClearSimpleModeStorageAndKey()
    {
        SimpleModeStore.Clear();
        try
        {
            PlatformServices.SimpleModeKeyProtector?.DeleteKeystoreKey();
        }
        catch
        {
            // Best-effort platform key cleanup.
        }
    }

    private void BeginSimpleModeInitialization(Vault vault)
    {
        if (!SimpleModeStore.IsSimpleModeForVault(VaultPath))
        {
            IsSimpleModeActive = false;
            IsSimpleModeReady = false;
            IsSimpleModeInitializing = false;
            return;
        }

        IsSimpleModeActive = true;
        IsSimpleModeInitializing = true;
        IsSimpleModeReady = false;
        var generation = _vaultGeneration;
        Dispatcher.UIThread.Post(() => _ = InitializeSimpleModeAsync(vault, generation));
    }

    private async Task InitializeSimpleModeAsync(Vault vault, int generation)
    {
        if (_disposed || generation != _vaultGeneration || !ReferenceEquals(_vault, vault))
        {
            return;
        }

        if (!SimpleModeStore.TryReadWrappedBufferPassword(out var wrapped))
        {
            IsSimpleModeInitializing = false;
            return;
        }

        byte[]? bufferPassword = null;
        try
        {
            var protector = PlatformServices.SimpleModeKeyProtector;
            if (protector is not { IsAvailable: true })
            {
                IsSimpleModeInitializing = false;
                return;
            }

            bufferPassword = await protector.UnwrapHeaderKeyAsync(wrapped);
            if (_disposed || generation != _vaultGeneration || !ReferenceEquals(_vault, vault))
            {
                return;
            }

            if (bufferPassword is null || bufferPassword.Length != 32 ||
                !SimpleModeStore.TryDecryptState(bufferPassword, VaultPath, out var state) ||
                state is null ||
                state.BufferBaseIndex < 0 ||
                state.BufferBaseIndex >= vault.Config.BaseCount)
            {
                IsSimpleModeInitializing = false;
                return;
            }

            var session = await Task.Run(() => vault.UnlockBase(state.BufferBaseIndex, bufferPassword));
            if (_disposed || generation != _vaultGeneration || !ReferenceEquals(_vault, vault))
            {
                session.Dispose();
                return;
            }

            _simpleModeState = state;
            _simpleBufferSession = session;
            IsSimpleModeInitializing = false;
            IsSimpleModeReady = true;
            RefreshSimpleBufferState();
            if (string.Equals(Status, L.ExistingVaultOpened(
                    vault.Config.BaseCount,
                    vault.Config.SlotsPerBase,
                    vault.Config.SlotBodySize / 1024),
                StringComparison.Ordinal))
            {
                Status = string.Empty;
            }

            if (!_startupCaptureAttempted && AppPreferences.StartupScreen == StartupScreenKind.Camera)
            {
                ScheduleStartupCameraIfNeeded();
            }
        }
        catch (OperationCanceledException)
        {
            IsSimpleModeInitializing = false;
        }
        catch
        {
            IsSimpleModeInitializing = false;
        }
        finally
        {
            if (bufferPassword is not null)
            {
                CryptographicOperations.ZeroMemory(bufferPassword);
            }
        }
    }

    private void RefreshSimpleBufferState()
    {
        _simpleBufferSlots.Clear();
        _simpleBufferSlotIndices.Clear();
        _selectedSimpleBufferSlotListIndex = -1;
        _simpleBufferFreeCount = 0;
        _simpleBufferUsedCount = 0;

        if (IsSimpleModeReady && _simpleBufferSession is not null && _vault is not null)
        {
            try
            {
                var freeSlots = _simpleBufferSession.GetFreeSlots();
                _simpleBufferFreeCount = freeSlots.Count;
                _simpleBufferUsedCount = Math.Max(0, _vault.Config.SlotsPerBase - freeSlots.Count);
                var slots = _simpleBufferSession.ScanSlots()
                    .Where(slot => slot.Type != SlotMediaType.Shard)
                    .OrderBy(slot => slot.Index)
                    .ToList();
                foreach (var slot in slots)
                {
                    _simpleBufferSlotIndices.Add(slot.Index);
                    _simpleBufferSlots.Add(L.SimpleBufferItem(slot.Type, slot.Length));
                }
            }
            catch
            {
                _simpleBufferSlots.Clear();
                _simpleBufferSlotIndices.Clear();
            }
        }

        _selectedSimpleBufferSlotListIndex = -1;
        OnPropertyChanged(nameof(SelectedSimpleBufferSlotListIndex));
        OnPropertyChanged(nameof(HasSelectedSimpleBufferSlot));
        NotifySimpleBufferProperties();
    }

    private void NotifySimpleBufferProperties()
    {
        OnPropertyChanged(nameof(SimpleBufferTotalSlots));
        OnPropertyChanged(nameof(SimpleBufferFreeCount));
        OnPropertyChanged(nameof(SimpleBufferUsedCount));
        OnPropertyChanged(nameof(SimpleBufferUsageText));
        OnPropertyChanged(nameof(IsSimpleBufferEmpty));
        OnPropertyChanged(nameof(HasSimpleBufferItems));
        OnPropertyChanged(nameof(IsSimpleBufferFull));
        OnPropertyChanged(nameof(HasSimpleBufferReminder));
        OnPropertyChanged(nameof(SimpleBufferReminderText));
    }

    private bool TryGetSelectedSimpleBufferSlot(out int slotIndex)
    {
        slotIndex = -1;
        if (_selectedSimpleBufferSlotListIndex < 0 ||
            _selectedSimpleBufferSlotListIndex >= _simpleBufferSlotIndices.Count)
        {
            Status = L.SimpleNeedSelectBufferItem;
            return false;
        }

        slotIndex = _simpleBufferSlotIndices[_selectedSimpleBufferSlotListIndex];
        return true;
    }

    private bool OpenVaultWithHeaderKey(ReadOnlySpan<byte> headerKey, bool storeSession)
    {
        if (string.IsNullOrEmpty(VaultPath))
        {
            return false;
        }

        try
        {
            var vault = Vault.OpenWithHeaderKey(
                VaultPath,
                headerKey,
                fileTimestampObfuscation: PlatformFileTimestampObfuscation);
            try
            {
                ApplyUnlockedVault(vault, storeSession);
                return true;
            }
            catch
            {
                vault.Dispose();
                throw;
            }
        }
        catch
        {
            VaultHeaderSession.Clear();
            Status = L.CouldNotOpenExistingVault;
            RefreshKeystoreProperties();
            return false;
        }
    }

    private void ScheduleStartupCameraIfNeeded()
    {
        if (!IsOobeVisible && !IsVaultLocked && _vault is not null &&
            AppPreferences.StartupScreen == StartupScreenKind.Camera)
        {
            Dispatcher.UIThread.Post(() => _ = TryStartupCaptureAsync());
        }
    }

    private void RefreshKeystoreProperties()
    {
        OnPropertyChanged(nameof(IsKeystoreHeaderAvailable));
        OnPropertyChanged(nameof(IsCngNoPresenceCompatibilityAvailable));
        OnPropertyChanged(nameof(IsSntexExchangeAvailable));
        OnPropertyChanged(nameof(CanExportSntex));
        OnPropertyChanged(nameof(CanImportSntex));
        OnPropertyChanged(nameof(CanRetryKeystoreUnlock));
        OnPropertyChanged(nameof(KeystoreToggleButtonText));
        OnPropertyChanged(nameof(KeystoreStatusText));
    }

    /// <summary>
    /// Applies the current accessibility visibility policy. OOBE is the only
    /// screen allowed to remain visible to accessibility services while
    /// blocking is enabled, because that is where users can turn blocking off.
    /// </summary>
    public void ApplyAccessibilityPolicy()
    {
        PlatformServices.AccessibilityPrivacy?.Apply(IsAccessibilityBlocked, IsOobeVisible);
    }

    /// <summary>
    /// Applies the tapjacking touch-filter policy to the active window. The
    /// option is enabled by default and can be disabled in OOBE or Settings.
    /// </summary>
    public void ApplyTapjackingProtectionPolicy()
    {
        PlatformServices.TapjackingProtection?.Apply(IsTapjackingProtectionEnabled);
    }

    /// <summary>
    /// Called by MainActivity once platform services are wired after
    /// base.OnCreate, because bindings evaluated during view creation may have
    /// observed a null platform service.
    /// </summary>
    public void RefreshPlatformCapabilities()
    {
        RefreshKeystoreProperties();
        OnPropertyChanged(nameof(IsCameraAvailable));
        OnPropertyChanged(nameof(IsAudioCaptureAvailable));
        OnPropertyChanged(nameof(IsVideoOverflowPickerAvailable));
        OnPropertyChanged(nameof(IsAccessibilityBlockAvailable));
        OnPropertyChanged(nameof(IsTapjackingProtectionAvailable));
        OnPropertyChanged(nameof(IsAndroidPrivacyControlsAvailable));
        OnPropertyChanged(nameof(IsScreenOffMaintenanceAvailable));
        OnPropertyChanged(nameof(IsDangerEnhancedStressAvailable));
        OnPropertyChanged(nameof(IsDangerEnhancedStressOptionVisible));
        OnPropertyChanged(nameof(IsDangerEmergencyExitVisible));
        OnPropertyChanged(nameof(IsDangerEnhancedStressAvailable));
        OnPropertyChanged(nameof(IsDangerEnhancedStressOptionVisible));
        OnPropertyChanged(nameof(IsDangerPcHoldKeyAvailable));
        OnPropertyChanged(nameof(IsDangerPcHoldKeyOptionVisible));
        OnPropertyChanged(nameof(IsPcContainerDateSettingAvailable));
        OnPropertyChanged(nameof(IsDesktopLayout));
        OnPropertyChanged(nameof(IsMobileLayout));
        OnPropertyChanged(nameof(IsVaultLocationControlAvailable));
        OnPropertyChanged(nameof(IsSimpleModeAvailable));
        OnPropertyChanged(nameof(IsSimpleModeUnavailable));
        OnPropertyChanged(nameof(IsSntexExchangeAvailable));
        OnPropertyChanged(nameof(CanExportSntex));
        OnPropertyChanged(nameof(CanImportSntex));
        PlatformServices.ScreenshotProtection?.Apply(IsScreenshotProtectionEnabled);
        ApplyHeaderKeyProtectorPresencePolicy();
        SyncBoundHeaderKeyProtectorVaultPath();
    }

    private void SyncBoundHeaderKeyProtectorVaultPath()
    {
        if (PlatformServices.HeaderKeyProtector is not IVaultBoundHeaderKeyProtector bound)
        {
            return;
        }

        bound.SetActiveVaultPath(string.IsNullOrWhiteSpace(VaultPath) ? null : VaultPath);
        byte[]? slot = null;
        try
        {
            if (_vault is not null)
            {
                try
                {
                    slot = _vault.ReadKeystoreWrap();
                }
                catch
                {
                    slot = null;
                }
            }

            bound.SetActiveKeystoreSlot(slot);
        }
        finally
        {
            if (slot is not null)
            {
                CryptographicOperations.ZeroMemory(slot);
            }
        }
    }

    [RelayCommand]
    private async Task ChooseVaultLocationAsync()
    {
        if (IsBusy || _disposed)
        {
            return;
        }

        var picker = PlatformServices.VaultLocationPicker;
        if (!PlatformServices.IsDesktopPlatform || picker is not { IsSupported: true })
        {
            Status = L.VaultLocationUnavailable;
            return;
        }

        var initialVaultPath = !DoNotPersistVaultLocation && !string.IsNullOrWhiteSpace(VaultPath)
            ? VaultPath
            : null;

        IsBusy = true;
        try
        {
            var selectedPath = await picker.PickVaultPathAsync(initialVaultPath);
            if (string.IsNullOrWhiteSpace(selectedPath))
            {
                return;
            }

            await SwitchVaultLocationAsync(selectedPath);
        }
        catch
        {
            Status = L.VaultLocationSelectionFailed;
        }
        finally
        {
            IsBusy = false;
            RevokeDangerGraceSession();
        }
    }

    private async Task SwitchVaultLocationAsync(string selectedPath)
    {
        if (!VaultLocationStore.TryNormalizeVaultFilePath(selectedPath, out var newPath, out _))
        {
            Status = L.VaultLocationInvalidSelection;
            return;
        }

        if (PathsEqual(newPath, VaultPath))
        {
            VaultLocationStore.SaveSelection(newPath, DoNotPersistVaultLocation);
            return;
        }

        var hadUnlockedVault = _vault is not null;
        if (hadUnlockedVault)
        {
            // Changing the container location releases the active session;
            // the old vault file stays untouched at its old location.
            VaultHeaderSession.Clear();
            try
            {
                _vault?.Dispose();
            }
            catch
            {
                // Best-effort disposal while switching containers.
            }

            _vault = null;
            _headerKey?.Dispose();
            _headerKey = null;
            ResetUiFields();
        }
        else
        {
            // Location can also be changed from Settings while no vault is
            // open; close overlays that would otherwise sit above OOBE/locked UI.
            IsSettingsVisible = false;
            IsAboutVisible = false;
            IsExternalLinkConfirmVisible = false;
            IsLocalAutoUnlockConfirmVisible = false;
            IsCreateConfirmVisible = false;
            IsCreateRangeWarningVisible = false;
            IsActivateConfirmVisible = false;
            ActivateConfirmMessage = string.Empty;
            _pendingActivateBaseIndex = null;
            ResetScreenshotProtectionChallengeUi();
            ClearSntexExchangeState();
            _pendingCreateConfig = null;
            _pendingExternalUrl = null;
        }

        VaultPath = newPath;
        SyncBoundHeaderKeyProtectorVaultPath();
        VaultLocationStore.SaveSelection(newPath, DoNotPersistVaultLocation);

        var vaultExists = File.Exists(newPath);
        IsVaultLocationSelectionRequired = false;
        IsVaultLocked = vaultExists;
        IsOobeVisible = !vaultExists;
        _oobeWasShown = IsOobeVisible;
        if (IsOobeVisible)
        {
            OobePage = OobePage.Privacy;
            IsPrivacyPolicyAccepted = false;
        }

        IsVaultLayoutExpanded = !vaultExists;

        if (vaultExists)
        {
            Dispatcher.UIThread.Post(() => _ = TryInitialVaultUnlockAsync());
            Status = hadUnlockedVault
                ? L.VaultLocationSwitchedRelock
                : L.RecoveryUnlockPrompt;
        }
        else if (hadUnlockedVault)
        {
            Status = L.VaultLocationSwitchedCreate;
        }

        RefreshKeystoreProperties();
        RefreshLocalAutoUnlockProperties();
        await Task.CompletedTask;
    }

    private static bool PathsEqual(string left, string right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            return false;
        }

        try
        {
            return string.Equals(
                Path.GetFullPath(left),
                Path.GetFullPath(right),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    [RelayCommand]
    private void BeginScreenshotProtectionChallenge()
    {
        // Only Settings may change screenshot protection; OOBE has no control
        // and cannot invoke this path.
        if (!IsSettingsVisible)
        {
            return;
        }

        ResetScreenshotProtectionChallengeUi();
        ScreenshotProtectionChallengeGeneration++;
        var remainingLockout = GetPersistedScreenshotProtectionChallengeLockoutRemaining();
        if (remainingLockout > TimeSpan.Zero)
        {
            _screenshotProtectionChallengeLockoutUntil = DateTimeOffset.UtcNow.Add(remainingLockout);
            IsScreenshotProtectionChallengeLocked = true;
            UpdateScreenshotProtectionChallengeLockoutMessage(remainingLockout);
            StartScreenshotProtectionChallengeLockoutTimer();
        }
        else if (AppPreferences.ScreenshotProtectionChallengeLockedUntilUtcTicks != 0)
        {
            AppPreferences.ScreenshotProtectionChallengeLockedUntilUtcTicks = 0;
        }

        IsScreenshotProtectionChallengeVisible = true;
    }

    [RelayCommand]
    private void CancelScreenshotProtectionChallenge()
    {
        ResetScreenshotProtectionChallengeUi();
    }

    public void ReportScreenshotProtectionChallengeProgress(int completed)
    {
        if (!IsScreenshotProtectionChallengeVisible || IsScreenshotProtectionChallengeLocked)
        {
            return;
        }

        ScreenshotProtectionChallengeProgress = Math.Clamp(
            completed,
            0,
            ScreenshotProtectionChallengeTargetCount);
        if (completed > 0)
        {
            ScreenshotProtectionChallengeMessage = string.Empty;
        }
    }

    public void ReportScreenshotProtectionChallengeFailed()
    {
        if (!IsScreenshotProtectionChallengeVisible || IsScreenshotProtectionChallengeLocked)
        {
            return;
        }

        ScreenshotProtectionChallengeProgress = 0;
        var failures = AppPreferences.ScreenshotProtectionChallengeFailures;
        if (failures < int.MaxValue)
        {
            failures++;
        }

        AppPreferences.ScreenshotProtectionChallengeFailures = failures;
        var lockout = ScreenshotProtectionChallengeLockout.GetLockoutDuration(failures);
        if (lockout > TimeSpan.Zero)
        {
            var lockoutUntil = DateTimeOffset.UtcNow.Add(lockout);
            _screenshotProtectionChallengeLockoutUntil = lockoutUntil;
            AppPreferences.ScreenshotProtectionChallengeLockedUntilUtcTicks = lockoutUntil.UtcTicks;
            IsScreenshotProtectionChallengeLocked = true;
            ScreenshotProtectionChallengeMessage = string.Empty;
            UpdateScreenshotProtectionChallengeLockoutMessage(lockout);
            StartScreenshotProtectionChallengeLockoutTimer();
            return;
        }

        ScreenshotProtectionChallengeMessage = L.ScreenshotProtectionChallengeWrong;
    }

    public void ReportScreenshotProtectionChallengeCompleted()
    {
        if (!IsScreenshotProtectionChallengeVisible ||
            IsScreenshotProtectionChallengeLocked ||
            !IsSettingsVisible)
        {
            return;
        }

        ResetScreenshotProtectionChallengeUi();
        AppPreferences.ScreenshotProtectionChallengeFailures = 0;
        AppPreferences.ScreenshotProtectionChallengeLockedUntilUtcTicks = 0;
        var newValue = !IsScreenshotProtectionEnabled;
        IsScreenshotProtectionEnabled = newValue;
        Status = newValue
            ? L.ScreenshotProtectionEnabledToast
            : L.ScreenshotProtectionDisabledToast;
    }

    private void ResetScreenshotProtectionChallengeUi()
    {
        StopScreenshotProtectionChallengeLockoutTimer();
        IsScreenshotProtectionChallengeVisible = false;
        IsScreenshotProtectionChallengeLocked = false;
        _screenshotProtectionChallengeLockoutUntil = default;
        ScreenshotProtectionChallengeProgress = 0;
        ScreenshotProtectionChallengeMessage = string.Empty;
        ScreenshotProtectionChallengeLockoutMessage = string.Empty;
    }

    private static TimeSpan GetPersistedScreenshotProtectionChallengeLockoutRemaining()
    {
        var ticks = AppPreferences.ScreenshotProtectionChallengeLockedUntilUtcTicks;
        if (ticks <= 0 || ticks > DateTimeOffset.MaxValue.UtcTicks)
        {
            return TimeSpan.Zero;
        }

        return new DateTimeOffset(ticks, TimeSpan.Zero) - DateTimeOffset.UtcNow;
    }

    private void StartScreenshotProtectionChallengeLockoutTimer()
    {
        if (_disposed)
        {
            return;
        }

        if (_screenshotProtectionChallengeLockoutTimer is null)
        {
            _screenshotProtectionChallengeLockoutTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(250),
            };
            _screenshotProtectionChallengeLockoutTimer.Tick += OnScreenshotProtectionChallengeLockoutTick;
        }

        _screenshotProtectionChallengeLockoutTimer.Start();
    }

    private void StopScreenshotProtectionChallengeLockoutTimer()
    {
        _screenshotProtectionChallengeLockoutTimer?.Stop();
    }

    private void OnScreenshotProtectionChallengeLockoutTick(object? sender, EventArgs e)
    {
        if (_disposed || !IsScreenshotProtectionChallengeVisible || !IsScreenshotProtectionChallengeLocked)
        {
            StopScreenshotProtectionChallengeLockoutTimer();
            return;
        }

        var remaining = _screenshotProtectionChallengeLockoutUntil - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            FinishScreenshotProtectionChallengeLockout();
            return;
        }

        UpdateScreenshotProtectionChallengeLockoutMessage(remaining);
    }

    private void FinishScreenshotProtectionChallengeLockout()
    {
        StopScreenshotProtectionChallengeLockoutTimer();
        IsScreenshotProtectionChallengeLocked = false;
        _screenshotProtectionChallengeLockoutUntil = default;
        ScreenshotProtectionChallengeLockoutMessage = string.Empty;
        ScreenshotProtectionChallengeMessage = string.Empty;
        ScreenshotProtectionChallengeProgress = 0;
        AppPreferences.ScreenshotProtectionChallengeLockedUntilUtcTicks = 0;
        if (IsScreenshotProtectionChallengeVisible)
        {
            ScreenshotProtectionChallengeGeneration++;
        }
    }

    private void UpdateScreenshotProtectionChallengeLockoutMessage(TimeSpan remaining)
    {
        ScreenshotProtectionChallengeLockoutMessage = L.ScreenshotProtectionChallengeLocked(
            remaining > TimeSpan.Zero ? remaining : TimeSpan.FromMilliseconds(1));
    }

    [RelayCommand]
    private void DangerEmergencyExit()
    {
        if (!IsDangerModeEnabled)
        {
            return;
        }

        var trigger = PlatformServices.DangerStressTrigger;
        if (trigger is { IsSupported: true })
        {
            trigger.Trigger();
        }
        else
        {
            Dispose();
        }
    }

    private void RefreshLocalAutoUnlockProperties()
    {
        OnPropertyChanged(nameof(LocalAutoUnlockToggleButtonText));
        OnPropertyChanged(nameof(LocalAutoUnlockStatusText));
    }

    /// <summary>
    /// Danger Mode revokes the 15-minute header-key grace session as often as
    /// possible without disturbing the currently open Vault instance.
    /// </summary>
    private void RevokeDangerGraceSession()
    {
        if (IsDangerModeEnabled)
        {
            VaultHeaderSession.Clear();
        }
    }

    private async Task TryStartupCaptureAsync()
    {
        if (_startupCaptureAttempted)
        {
            return;
        }

        if (IsSimpleModeActive && !IsSimpleModeReady)
        {
            return;
        }

        _startupCaptureAttempted = true;

        if (IsOobeVisible || IsVaultLocked || _vault is null ||
            PlatformServices.Camera is not { IsSupported: true })
        {
            return;
        }

        if (AppPreferences.StartupScreen != StartupScreenKind.Camera)
        {
            return;
        }

        await CapturePhotoAsync();
    }

    private void RebuildBases(int count)
    {
        Bases.Clear();
        for (var i = 0; i < count; i++)
        {
            Bases.Add($"Base {i:00}");
        }

        SelectedBaseIndex = 0;
    }

    private bool HasValidSelectedBase(int baseCount, out int baseIndex)
    {
        baseIndex = SelectedBaseIndex;
        if (baseIndex < 0 || baseIndex >= baseCount)
        {
            Status = L.SelectBaseFirst;
            return false;
        }

        return true;
    }

    private void ApplyVaultConfig(VaultConfig config)
    {
        BaseCountText = config.BaseCount.ToString();
        SlotsPerBaseText = config.SlotsPerBase.ToString();
        SlotSizeKibText = (config.SlotBodySize / 1024).ToString();
        SetMlKem1024Selected(config.UsesMlKem1024);
        SetArgon2Hardened(!config.Argon2.IsStandard);
        RebuildBases(config.BaseCount);
    }

    private bool TryReadConfigFromText(out VaultConfig config)
    {
        config = VaultConfig.Default;
        if (!int.TryParse(BaseCountText, out var baseCount) ||
            !int.TryParse(SlotsPerBaseText, out var slotsPerBase) ||
            !int.TryParse(SlotSizeKibText, out var slotSizeKib) ||
            slotSizeKib <= 0)
        {
            Status = L.VaultConfigMustBeIntegers;
            return false;
        }

        try
        {
            var flags = VaultFlags.AutoMtimeObfuscation;
            if (_isMlKem1024Selected)
            {
                flags |= VaultFlags.MlKem1024;
            }

            if (_useHardenedArgon2)
            {
                flags |= VaultFlags.Argon2Custom;
            }

            var parsed = new VaultConfig(
                baseCount,
                slotsPerBase,
                checked(slotSizeKib * 1024),
                flags)
            {
                Argon2 = SelectedArgon2Parameters,
            };
            parsed.Validate();
            config = parsed;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or OverflowException)
        {
            Status = L.InvalidVaultLayout;
            return false;
        }
    }

    [RelayCommand]
    private async Task UnlockWithRecoveryKeyAsync()
    {
        if (IsBusy || !IsVaultLocked)
        {
            return;
        }

        if (IsRecoveryCodeInputBlank())
        {
            Status = L.RecoveryCodeRequired;
            return;
        }

        IsBusy = true;
        try
        {
            using var recoveryCodeSnapshot = _recoveryCodeInput.Clone();
            var vault = await Task.Run(
                () => Vault.Open(
                    VaultPath,
                    recoveryCodeSnapshot.AsReadOnlySpan(),
                    PlatformFileTimestampObfuscation));
            ClearRecoveryCodeInput();
            ApplyUnlockedVault(vault, storeSession: true);
        }
        catch
        {
            Status = L.RecoveryUnlockFailed;
        }
        finally
        {
            IsBusy = false;
            RefreshKeystoreProperties();
            RevokeDangerGraceSession();
        }
    }

    [RelayCommand]
    private async Task TryKeystoreUnlockAsync()
    {
        if (IsBusy || _disposed || !IsVaultLocked)
        {
            return;
        }

        RefreshKeystoreProperties();
        var protector = PlatformServices.HeaderKeyProtector;
        if (protector is not { IsAvailable: true } ||
            !protector.HasKeystoreKey ||
            !AppPreferences.KeystoreHeaderEnabled)
        {
            DisableKeystorePreferenceIfKeyMissing();
            Status = L.RecoveryUnlockPrompt;
            return;
        }

        IsBusy = true;
        try
        {
            var blob = Vault.ReadKeystoreWrap(VaultPath, PlatformVaultEnvelopeProfile);
            if (blob is null)
            {
                Status = L.RecoveryUnlockPrompt;
                return;
            }

            byte[]? headerKey = null;
            try
            {
                Status = L.KeystoreAuthPromptStatus;
                headerKey = await protector.UnwrapHeaderKeyAsync(blob);
                if (headerKey is null)
                {
                    DisableKeystorePreferenceIfKeyMissing();
                    Status = L.KeystoreAuthCancelledFallback;
                    return;
                }

                if (OpenVaultWithHeaderKey(headerKey, storeSession: true) &&
                    protector.NeedsKeyUpgrade)
                {
                    await RebindLegacyKeystoreAsync(protector);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(blob);
                if (headerKey is not null)
                {
                    CryptographicOperations.ZeroMemory(headerKey);
                }
            }
        }
        catch
        {
            Status = L.KeystoreUnlockFailedFallback;
        }
        finally
        {
            IsBusy = false;
            RefreshKeystoreProperties();
            RevokeDangerGraceSession();
        }
    }

    /// <summary>
    /// Upgrades a legacy time-bound Keystore key (created on Android 10) to a
    /// per-use authentication key after the old key has unlocked the vault.
    /// The old key must be removed before recreating the same alias; the fresh
    /// wrap is committed afterwards. If the user cancels or wrapping fails, the
    /// Keystore wrap is cleared and the recovery key remains the fallback.
    /// </summary>
    private async Task RebindLegacyKeystoreAsync(IVaultHeaderKeyProtector protector)
    {
        var vault = _vault;
        if (vault is null || _disposed)
        {
            return;
        }

        Status = L.LegacyKeystoreRebindPromptStatus;
        try
        {
            protector.DeleteKeystoreKey();
            AppPreferences.KeystoreHeaderEnabled = false;
            IsKeystoreHeaderEnabled = false;

            using var headerKey = new PinnedByteBuffer(VaultLayout.HeaderKeySize);
            vault.CopyHeaderKey(headerKey.AsSpan());
            var headerKeyForPlatform = headerKey.AsReadOnlySpan().ToArray();
            byte[] wrapped;
            try
            {
                wrapped = await protector.WrapHeaderKeyAsync(headerKeyForPlatform);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(headerKeyForPlatform);
            }

            if (wrapped.Length != vault.KeystoreWrapSize)
            {
                CryptographicOperations.ZeroMemory(wrapped);
                throw new CryptographicException("Unexpected Keystore wrap length.");
            }

            vault.SetKeystoreWrap(wrapped);
            CryptographicOperations.ZeroMemory(wrapped);
            AppPreferences.KeystoreHeaderEnabled = true;
            IsKeystoreHeaderEnabled = true;
            Status = L.LegacyKeystoreRebound;
        }
        catch (OperationCanceledException)
        {
            DisableKeystoreAfterFailedUpgrade(vault);
        }
        catch
        {
            DisableKeystoreAfterFailedUpgrade(vault);
        }
        finally
        {
            RefreshKeystoreProperties();
            RefreshLocalAutoUnlockProperties();
        }
    }

    private void DisableKeystoreAfterFailedUpgrade(Vault vault)
    {
        AppPreferences.KeystoreHeaderEnabled = false;
        IsKeystoreHeaderEnabled = false;
        try
        {
            vault.ClearKeystoreWrap();
        }
        catch
        {
            // Best-effort clearing; the recovery key still restores the header.
        }

        Status = L.LegacyKeystoreRebindFailedFallback;
    }

    [RelayCommand]
    private async Task ToggleKeystoreHeaderAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (_vault is null)
        {
            Status = L.UnlockVaultFirst;
            return;
        }

        var protector = PlatformServices.HeaderKeyProtector;
        if (protector is not { IsAvailable: true })
        {
            Status = L.KeystoreUnavailable;
            return;
        }

        IsBusy = true;
        try
        {
            if (!AppPreferences.KeystoreHeaderEnabled)
            {
                if (protector.HasKeystoreKey)
                {
                    protector.DeleteKeystoreKey();
                }

                using var headerKey = new PinnedByteBuffer(VaultLayout.HeaderKeySize);
                _vault.CopyHeaderKey(headerKey.AsSpan());
                var headerKeyForPlatform = headerKey.AsReadOnlySpan().ToArray();
                byte[] wrapped;
                try
                {
                    wrapped = await protector.WrapHeaderKeyAsync(headerKeyForPlatform);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(headerKeyForPlatform);
                }

                if (wrapped.Length != _vault.KeystoreWrapSize)
                {
                    throw new CryptographicException("Unexpected Keystore wrap length.");
                }

                _vault.SetKeystoreWrap(wrapped);
                SyncBoundHeaderKeyProtectorVaultPath();
                AppPreferences.KeystoreHeaderEnabled = true;
                IsKeystoreHeaderEnabled = true;
                if (IsLocalAutoUnlockEnabled)
                {
                    try
                    {
                        DisableLocalAutoUnlockCore(clearSession: false);
                    }
                    catch
                    {
                        // Best-effort cleanup: Keystore protection is already active.
                    }
                }

                Status = L.KeystoreEnabled;
            }
            else
            {
                protector.DeleteKeystoreKey();
                _vault.ClearKeystoreWrap();
                SyncBoundHeaderKeyProtectorVaultPath();
                AppPreferences.KeystoreHeaderEnabled = false;
                VaultHeaderSession.Clear();
                IsKeystoreHeaderEnabled = false;
                Status = L.KeystoreDisabled;
            }
        }
        catch (OperationCanceledException)
        {
            Status = L.KeystoreToggleCancelled;
        }
        catch
        {
            Status = L.KeystoreToggleFailed;
        }
        finally
        {
            IsBusy = false;
            RefreshKeystoreProperties();
            RefreshLocalAutoUnlockProperties();
            RevokeDangerGraceSession();
        }
    }

    [RelayCommand]
    private void ToggleLocalAutoUnlock()
    {
        if (IsBusy)
        {
            return;
        }

        if (IsLocalAutoUnlockEnabled)
        {
            try
            {
                DisableLocalAutoUnlockCore(clearSession: true);
                Status = L.LocalAutoUnlockDisabledStatus;
            }
            catch
            {
                Status = L.LocalAutoUnlockToggleFailed;
            }

            RevokeDangerGraceSession();
            return;
        }

        if (_vault is null)
        {
            Status = L.UnlockVaultFirst;
            return;
        }

        if (IsKeystoreHeaderEnabled || AppPreferences.KeystoreHeaderEnabled)
        {
            Status = L.LocalAutoUnlockEnableNeedsKeystoreOff;
            return;
        }

        IsLocalAutoUnlockWarningAccepted = false;
        IsLocalAutoUnlockConfirmVisible = true;
    }

    [RelayCommand]
    private void CancelLocalAutoUnlockEnable()
    {
        IsLocalAutoUnlockConfirmVisible = false;
        IsLocalAutoUnlockWarningAccepted = false;
    }

    [RelayCommand]
    private void ConfirmLocalAutoUnlockEnable()
    {
        if (!IsLocalAutoUnlockWarningAccepted || _vault is null)
        {
            return;
        }

        IsLocalAutoUnlockConfirmVisible = false;
        if (IsKeystoreHeaderEnabled || AppPreferences.KeystoreHeaderEnabled)
        {
            IsLocalAutoUnlockWarningAccepted = false;
            Status = L.LocalAutoUnlockEnableNeedsKeystoreOff;
            return;
        }

        PinnedByteBuffer? localKey = null;
        try
        {
            PlatformServices.HeaderKeyProtector?.DeleteKeystoreKey();
            localKey = LocalAutoUnlockStore.CreateAndSaveKey();
            _vault.SetAutoUnlockWrap(localKey.AsReadOnlySpan());
            AppPreferences.LocalAutoUnlockEnabled = true;
            IsLocalAutoUnlockEnabled = true;
            VaultHeaderSession.Clear();
            Status = L.LocalAutoUnlockEnabledStatus;
        }
        catch
        {
            LocalAutoUnlockStore.DeleteKey();
            try
            {
                _vault.ClearAutoUnlockWrap();
            }
            catch
            {
                // Best-effort cleanup after a failed enable.
            }

            Status = L.LocalAutoUnlockToggleFailed;
        }
        finally
        {
            localKey?.Dispose();
            IsLocalAutoUnlockWarningAccepted = false;
            RefreshLocalAutoUnlockProperties();
            RevokeDangerGraceSession();
        }
    }

    private void DisableLocalAutoUnlockCore(bool clearSession)
    {
        try
        {
            LocalAutoUnlockStore.DeleteKey();
            _vault?.ClearAutoUnlockWrap();
        }
        finally
        {
            AppPreferences.LocalAutoUnlockEnabled = false;
            IsLocalAutoUnlockEnabled = false;
            if (clearSession)
            {
                VaultHeaderSession.Clear();
            }

            RefreshLocalAutoUnlockProperties();
        }
    }

    private async Task EnableKeystoreFromOobeAsync(bool scheduleStartupCamera)
    {
        var shouldEnable = _pendingOobeKeystoreEnable;
        _pendingOobeKeystoreEnable = false;
        try
        {
            if (shouldEnable && !_disposed && _vault is not null && !IsBusy &&
                IsOobeKeystoreRequested && IsKeystoreHeaderAvailable)
            {
                Status = L.KeystoreOobeAutoPromptStatus;
                await ToggleKeystoreHeaderAsync();
            }
        }
        finally
        {
            if (scheduleStartupCamera)
            {
                ScheduleStartupCameraIfNeeded();
            }
        }
    }

    [RelayCommand]
    private void ConfirmRecoveryKey()
    {
        if (!IsRecoveryKeyConfirmed)
        {
            return;
        }

        IsRecoveryKeyDialogVisible = false;
        RecoveryKeyText = string.Empty;
        IsRecoveryKeyConfirmed = false;
        RevokeDangerGraceSession();
        if (_pendingOobeKeystoreEnable)
        {
            Dispatcher.UIThread.Post(() => _ = EnableKeystoreFromOobeAsync(scheduleStartupCamera: true));
            return;
        }

        ScheduleStartupCameraIfNeeded();
    }

    [RelayCommand]
    private void CreateVault()
    {
        IsSecureKeyboardVisible = false;

        if (IsBusy)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(VaultPath))
        {
            Status = L.VaultLocationRequiredToCreate;
            return;
        }

        VaultConfig config;
        if (IsSimpleModeSelected)
        {
            if (!IsSimpleModeAvailable)
            {
                Status = L.SimpleModeUnavailable;
                return;
            }

            if (IsPasswordBlank())
            {
                Status = L.SimpleMainAlbumPasswordRequired;
                return;
            }

            if (!ValidateSimpleAdditionalPasswords())
            {
                return;
            }

            try
            {
                config = SimpleModeConstants.CreateConfig(_selectedSimplePresetIndex);
                var flags = config.Flags;
                if (_isMlKem1024Selected)
                {
                    flags |= VaultFlags.MlKem1024;
                }

                if (_useHardenedArgon2)
                {
                    flags |= VaultFlags.Argon2Custom;
                }

                config = config with
                {
                    Flags = flags,
                    Argon2 = SelectedArgon2Parameters,
                };
            }
            catch
            {
                Status = L.InvalidVaultLayout;
                return;
            }

            _pendingSimpleModeCreate = true;
            OnPropertyChanged(nameof(IsSimpleCreateConfirm));
            OnPropertyChanged(nameof(IsAdvancedCreateConfirm));
            CreateConfirmSummary = L.SimpleCreateConfirmSummary;
            CreateConfirmSize = L.CreateConfirmSize(L.FormatByteSize(config.TotalSize), config.TotalSize);
            IsCreateRangeWarningVisible = false;
        }
        else
        {
            if (IsPasswordBlank())
            {
                Status = L.PasswordForBase00First;
                return;
            }

            if (!TryReadConfigFromText(out config))
            {
                return;
            }

            _pendingSimpleModeCreate = false;
            OnPropertyChanged(nameof(IsSimpleCreateConfirm));
            OnPropertyChanged(nameof(IsAdvancedCreateConfirm));
            CreateConfirmSummary = L.CreateConfirmSummary(
                config.BaseCount,
                config.SlotsPerBase,
                config.SlotBodySize / 1024);
            CreateConfirmSize = L.CreateConfirmSize(L.FormatByteSize(config.TotalSize), config.TotalSize);
            IsCreateRangeWarningVisible = !IsVaultLayoutWithinRandomDefaults(config);
        }

        _pendingCreateConfig = config;
        IsCreateConfirmVisible = true;
    }

    private static bool IsVaultLayoutWithinRandomDefaults(VaultConfig config)
    {
        return config.BaseCount is >= MinStartupBaseCount and <= MaxStartupBaseCount &&
            config.SlotsPerBase == VaultLayout.DefaultSlotsPerBase &&
            config.SlotBodySize >= MinStartupSlotSizeKib * 1024 &&
            config.SlotBodySize <= MaxStartupSlotSizeKib * 1024;
    }

    private bool ValidateSimpleAdditionalPasswords()
    {
        var main = _password.AsReadOnlySpan();
        if (EnableSimpleAdditionalAlbum1)
        {
            var first = _simpleAdditionalPassword1.AsReadOnlySpan();
            if (first.IsEmpty)
            {
                Status = L.SimpleAdditionalPasswordRequired(1);
                return false;
            }

            if (first.SequenceEqual(main))
            {
                Status = L.SimpleAdditionalPasswordMustDiffer;
                return false;
            }

            if (EnableSimpleAdditionalAlbum2)
            {
                var second = _simpleAdditionalPassword2.AsReadOnlySpan();
                if (second.IsEmpty)
                {
                    Status = L.SimpleAdditionalPasswordRequired(2);
                    return false;
                }

                if (second.SequenceEqual(main) || second.SequenceEqual(first))
                {
                    Status = L.SimpleAdditionalPasswordMustDiffer;
                    return false;
                }
            }
        }
        else if (EnableSimpleAdditionalAlbum2)
        {
            var second = _simpleAdditionalPassword2.AsReadOnlySpan();
            if (second.IsEmpty)
            {
                Status = L.SimpleAdditionalPasswordRequired(2);
                return false;
            }

            if (second.SequenceEqual(main))
            {
                Status = L.SimpleAdditionalPasswordMustDiffer;
                return false;
            }
        }

        return true;
    }

    [RelayCommand]
    private void CancelCreateVault()
    {
        _pendingCreateConfig = null;
        _pendingSimpleModeCreate = false;
        OnPropertyChanged(nameof(IsSimpleCreateConfirm));
            OnPropertyChanged(nameof(IsAdvancedCreateConfirm));
        IsCreateRangeWarningVisible = false;
        IsCreateConfirmVisible = false;
    }

    [RelayCommand]
    private async Task ConfirmCreateVaultAsync()
    {
        var config = _pendingCreateConfig;
        if (IsBusy || config is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(VaultPath))
        {
            Status = L.VaultLocationRequiredToCreate;
            return;
        }

        var simpleMode = _pendingSimpleModeCreate;
        _pendingCreateConfig = null;
        _pendingSimpleModeCreate = false;
        OnPropertyChanged(nameof(IsSimpleCreateConfirm));
            OnPropertyChanged(nameof(IsAdvancedCreateConfirm));
        IsCreateConfirmVisible = false;
        IsCreateRangeWarningVisible = false;
        IsBusy = true;
        try
        {
            await _gate.WaitAsync();
            try
            {
                if (simpleMode)
                {
                    await CreateSimpleModeVaultCoreAsync(config);
                    return;
                }

                DisposeSimpleModeSession();
                IsSimpleModeActive = false;
                ClearSimpleModeStorageAndKey();
                _vault?.Dispose();
                _vault = null;
                SyncBoundHeaderKeyProtectorVaultPath();

                using var passwordSnapshot = _password.Clone();
                var vault = await Task.Run(
                    () => Vault.Create(
                        VaultPath,
                        passwordSnapshot.AsReadOnlySpan(),
                        0,
                        config,
                        PlatformVaultEnvelopeProfile,
                        PlatformFileTimestampObfuscation));
                _vault = vault;
                _vaultGeneration++;
                _pendingOobeKeystoreEnable =
                    _oobeWasShown && IsOobeKeystoreRequested && IsKeystoreHeaderAvailable;
                _oobeWasShown = false;

                // A newly created container has fresh random wrap slots; old
                // Keystore / convenience-unlock material must not linger.
                PlatformServices.HeaderKeyProtector?.DeleteKeystoreKey();
                LocalAutoUnlockStore.DeleteKey();
                AppPreferences.KeystoreHeaderEnabled = false;
                AppPreferences.LocalAutoUnlockEnabled = false;
                IsKeystoreHeaderEnabled = false;
                IsLocalAutoUnlockEnabled = false;
                IsLocalAutoUnlockConfirmVisible = false;
                IsLocalAutoUnlockWarningAccepted = false;
                RefreshKeystoreProperties();
                RefreshLocalAutoUnlockProperties();

                _headerKey?.Dispose();
                _headerKey = new PinnedByteBuffer(VaultLayout.HeaderKeySize);
                vault.CopyHeaderKey(_headerKey.AsSpan());
                if (IsDangerModeEnabled)
                {
                    VaultHeaderSession.Clear();
                }
                else
                {
                    VaultHeaderSession.Store(VaultPath, _headerKey.AsReadOnlySpan());
                }

                SyncBoundHeaderKeyProtectorVaultPath();
                ApplyVaultConfig(vault.Config);
                IsVaultLayoutExpanded = false;
                IsOobeVisible = false;
                IsVaultLocked = false;
                RecoveryKeyText = vault.TakeRecoveryCode();
                IsRecoveryKeyConfirmed = false;
                IsRecoveryKeyDialogVisible = true;
                RefreshKeystoreProperties();
                Status = L.CreatedVault(
                    vault.Config.BaseCount,
                    vault.Config.SlotsPerBase,
                    vault.Config.SlotBodySize / 1024);
            }
            finally
            {
                _gate.Release();
            }
        }
        catch
        {
            Status = L.CreateFailed;
        }
        finally
        {
            ClearPassword();
            ClearSimpleAdditionalPasswords();
            IsBusy = false;
            RevokeDangerGraceSession();
        }
    }

    private async Task<bool> CreateSimpleModeVaultCoreAsync(VaultConfig config)
    {
        var protector = PlatformServices.SimpleModeKeyProtector;
        if (protector is not { IsAvailable: true })
        {
            Status = L.SimpleModeUnavailable;
            return false;
        }

        var pathBefore = VaultPath;
        var existedBefore = File.Exists(pathBefore);
        byte[]? bufferPassword = null;
        byte[]? wrapped = null;
        Vault? createdVault = null;
        VaultSession? bufferSession = null;
        try
        {
            using var mainSnapshot = _password.Clone();
            using var add1Snapshot = EnableSimpleAdditionalAlbum1 ? _simpleAdditionalPassword1.Clone() : null;
            using var add2Snapshot = EnableSimpleAdditionalAlbum2 ? _simpleAdditionalPassword2.Clone() : null;
            bufferPassword = RandomNumberGenerator.GetBytes(32);
            protector.DeleteKeystoreKey();
            wrapped = await protector.WrapHeaderKeyAsync(bufferPassword);
            if (wrapped.Length == 0)
            {
                throw new CryptographicException("Empty platform wrap for simple buffer password.");
            }

            var enableAdditional1 = EnableSimpleAdditionalAlbum1;
            var enableAdditional2 = EnableSimpleAdditionalAlbum2;
            var state = SimpleModeState.CreateRandom(
                _selectedSimplePresetIndex,
                VaultPath,
                enableAdditional1,
                enableAdditional2);
            createdVault = await Task.Run(() =>
            {
                var vault = Vault.Create(
                    VaultPath,
                    mainSnapshot.AsReadOnlySpan(),
                    state.MainAlbumBaseIndex,
                    config,
                    PlatformVaultEnvelopeProfile,
                    PlatformFileTimestampObfuscation);
                try
                {
                    vault.ActivateBase(state.BufferBaseIndex, bufferPassword);
                    if (enableAdditional1)
                    {
                        vault.ActivateBase(state.AdditionalBaseIndex1, add1Snapshot!.AsReadOnlySpan());
                    }

                    if (enableAdditional2)
                    {
                        vault.ActivateBase(state.AdditionalBaseIndex2, add2Snapshot!.AsReadOnlySpan());
                    }

                    return vault;
                }
                catch
                {
                    vault.Dispose();
                    throw;
                }
            });
            bufferSession = await Task.Run(
                () => createdVault.UnlockBase(state.BufferBaseIndex, bufferPassword));
            SimpleModeStore.Save(state, bufferPassword, wrapped);

            DisposeSimpleModeSession();
            _vault?.Dispose();
            _vault = createdVault;
            createdVault = null;
            _simpleBufferSession = bufferSession;
            bufferSession = null;
            _simpleModeState = state;
            _vaultGeneration++;
            IsSimpleModeInitializing = false;
            IsSimpleModeActive = true;
            IsSimpleModeReady = true;
            _pendingOobeKeystoreEnable =
                _oobeWasShown && IsOobeKeystoreRequested && IsKeystoreHeaderAvailable;
            _oobeWasShown = false;

            PlatformServices.HeaderKeyProtector?.DeleteKeystoreKey();
            LocalAutoUnlockStore.DeleteKey();
            AppPreferences.KeystoreHeaderEnabled = false;
            AppPreferences.LocalAutoUnlockEnabled = false;
            IsKeystoreHeaderEnabled = false;
            IsLocalAutoUnlockEnabled = false;
            IsLocalAutoUnlockConfirmVisible = false;
            IsLocalAutoUnlockWarningAccepted = false;
            RefreshKeystoreProperties();
            RefreshLocalAutoUnlockProperties();

            _headerKey?.Dispose();
            _headerKey = new PinnedByteBuffer(VaultLayout.HeaderKeySize);
            _vault.CopyHeaderKey(_headerKey.AsSpan());
            if (IsDangerModeEnabled)
            {
                VaultHeaderSession.Clear();
            }
            else
            {
                VaultHeaderSession.Store(VaultPath, _headerKey.AsReadOnlySpan());
            }

            SyncBoundHeaderKeyProtectorVaultPath();
            ApplyVaultConfig(_vault.Config);
            IsVaultLayoutExpanded = false;
            IsOobeVisible = false;
            IsVaultLocked = false;
            RecoveryKeyText = _vault.TakeRecoveryCode();
            IsRecoveryKeyConfirmed = false;
            IsRecoveryKeyDialogVisible = true;
            RefreshSimpleBufferState();
            Status = L.SimpleBufferCreated;
            return true;
        }
        catch (OperationCanceledException)
        {
            Status = L.SimpleBufferSetupFailed;
            return false;
        }
        catch
        {
            Status = L.SimpleBufferSetupFailed;
            return false;
        }
        finally
        {
            bufferSession?.Dispose();
            if (createdVault is not null)
            {
                createdVault.Dispose();
                if (!existedBefore)
                {
                    try
                    {
                        if (File.Exists(pathBefore))
                        {
                            File.Delete(pathBefore);
                        }
                    }
                    catch
                    {
                        // Best-effort cleanup of an incomplete simple-mode vault.
                    }
                }
            }

            if (bufferPassword is not null)
            {
                CryptographicOperations.ZeroMemory(bufferPassword);
            }

            if (wrapped is not null)
            {
                CryptographicOperations.ZeroMemory(wrapped);
            }
        }
    }

    [RelayCommand]
    private void ActivateBase()
    {
        if (IsBusy || _vault is null)
        {
            Status = L.CreateOrOpenVaultFirst;
            return;
        }

        if (IsPasswordBlank())
        {
            Status = L.EnterPasswordForThisBase;
            return;
        }

        if (!HasValidSelectedBase(_vault.Config.BaseCount, out var baseIndex))
        {
            return;
        }

        if (SimpleModeStore.IsSimpleModeForVault(VaultPath))
        {
            Status = L.SimpleManageAlbumsInSimpleMode;
            return;
        }

        _pendingActivateBaseIndex = baseIndex;
        ActivateConfirmMessage = L.ActivateConfirmMessage(baseIndex);
        IsActivateConfirmVisible = true;
    }

    [RelayCommand]
    private void CancelActivateBase()
    {
        _pendingActivateBaseIndex = null;
        IsActivateConfirmVisible = false;
        ActivateConfirmMessage = string.Empty;
    }

    [RelayCommand]
    private async Task ConfirmActivateBaseAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var baseIndex = _pendingActivateBaseIndex;
        _pendingActivateBaseIndex = null;
        IsActivateConfirmVisible = false;
        ActivateConfirmMessage = string.Empty;
        if (baseIndex is null || _vault is null)
        {
            return;
        }

        if (IsPasswordBlank())
        {
            Status = L.EnterPasswordForThisBase;
            return;
        }

        IsBusy = true;
        try
        {
            await _gate.WaitAsync();
            try
            {
                var vault = _vault;
                if (SimpleModeStore.IsSimpleModeForVault(VaultPath))
                {
                    Status = L.SimpleManageAlbumsInSimpleMode;
                    return;
                }

                using var passwordSnapshot = _password.Clone();
                await Task.Run(() => vault.ActivateBase(baseIndex.Value, passwordSnapshot.AsReadOnlySpan()));
                Status = L.BaseRekeyed(baseIndex.Value);
            }
            finally
            {
                _gate.Release();
            }
        }
        catch
        {
            Status = L.ActivationFailed;
        }
        finally
        {
            ClearPassword();
            IsBusy = false;
            RevokeDangerGraceSession();
        }
    }

    [RelayCommand]
    private async Task UnlockBaseAsync()
    {
        if (IsBusy || _vault is null)
        {
            Status = L.CreateOrOpenVaultFirst;
            return;
        }

        if (PlatformServices.BaseOperations is not { IsSupported: true } launcher)
        {
            Status = L.BaseOperationsUnavailable;
            return;
        }

        if (IsPasswordBlank())
        {
            Status = L.EnterThePasswordForThisBase;
            return;
        }

        if (!HasValidSelectedBase(_vault.Config.BaseCount, out var baseIndex))
        {
            return;
        }

        IsBusy = true;
        try
        {
            BaseOperationsContext? context = null;
            await _gate.WaitAsync();
            try
            {
                var vault = _vault ?? throw new InvalidOperationException("Vault is no longer open.");
                using var passwordSnapshot = _password.Clone();
                var session = await Task.Run(() => vault.UnlockBase(baseIndex, passwordSnapshot.AsReadOnlySpan()));
                _vault = null; // ownership moves to the child Activity via the context
                context = new BaseOperationsContext(vault, session);
            }
            finally
            {
                _gate.Release();
            }

            if (context is null)
            {
                return;
            }

            // Reset the main Activity before navigating to the child Activity.
            ResetUiFields();
            try
            {
                launcher.Open(context);
            }
            catch
            {
                context.Dispose();
                ReloadVaultAfterBaseOperationsClosed();
                Status = L.CouldNotOpenBaseOperations;
            }
        }
        catch (InvalidPasswordException)
        {
            Status = L.WrongPasswordOrUnactivated;
        }
        catch
        {
            Status = L.UnlockFailed;
        }
        finally
        {
            IsBusy = false;
            RevokeDangerGraceSession();
        }
    }

    [RelayCommand]
    private Task CapturePhotoAsync() => CaptureMediaAsync(CameraCaptureMode.Photo);

    [RelayCommand]
    private Task CaptureVideoAsync() => CaptureMediaAsync(CameraCaptureMode.Video);

    [RelayCommand]
    private async Task CaptureAudioAsync()
    {
        var vault = _vault;
        if (IsBusy || vault is null)
        {
            Status = L.CreateOrOpenVaultFirst;
            return;
        }

        if (PlatformServices.AudioCapture is not { IsSupported: true } audioCapture)
        {
            Status = L.AudioCaptureUnavailable;
            return;
        }

        var config = vault.Config;
        AudioCaptureOptions options;
        if (IsSimpleModeActive)
        {
            if (!IsSimpleModeReady || _simpleModeState is null || _simpleBufferSession is null)
            {
                Status = L.SimpleBufferUnavailableHint;
                return;
            }

            var freeSlots = _simpleBufferSession.GetFreeSlots();
            if (freeSlots.Count == 0)
            {
                Status = L.SimpleBufferFullStatus;
                return;
            }

            var run = FindLongestContiguousFreeRun(freeSlots, config.SlotsPerBase);
            if (run.Length == 0)
            {
                Status = L.SimpleBufferFullStatus;
                return;
            }

            options = new AudioCaptureOptions(
                config.BaseCount,
                config.SlotsPerBase,
                config.SlotBodySize,
                _simpleModeState.BufferBaseIndex,
                run[0],
                run.Length,
                HideTargetSelectors: true);
        }
        else
        {
            var initialBaseIndex = Math.Clamp(SelectedBaseIndex, 0, config.BaseCount - 1);
            var initialSlotIndex = int.TryParse(SlotIndexText, out var parsedSlotIndex) &&
                parsedSlotIndex >= 0 &&
                parsedSlotIndex < config.SlotsPerBase
                ? parsedSlotIndex
                : 0;
            var maxSlots = config.SlotsPerBase - initialSlotIndex;
            if (maxSlots < 1)
            {
                Status = L.InvalidCaptureTarget;
                return;
            }

            options = new AudioCaptureOptions(
                config.BaseCount,
                config.SlotsPerBase,
                config.SlotBodySize,
                initialBaseIndex,
                initialSlotIndex,
                maxSlots);
        }

        IsBusy = true;
        var captureFlowStarted = false;
        byte[]? audioBytes = null;
        try
        {
            captureFlowStarted = true;
            var result = await audioCapture.CaptureAsync(options);
            audioBytes = result?.Data;
            if (result is null || audioBytes is null || audioBytes.Length == 0)
            {
                Status = L.AudioCaptureCancelled;
                return;
            }

            if (IsSimpleModeActive)
            {
                await SaveSimpleModeAudioAsync(vault, result, audioBytes);
                return;
            }

            if (result.BaseIndex < 0 ||
                result.BaseIndex >= config.BaseCount ||
                result.SlotIndex < 0 ||
                result.SlotIndex >= config.SlotsPerBase ||
                result.MaxSlots < 1 ||
                result.MaxSlots > config.SlotsPerBase)
            {
                Status = L.InvalidCaptureTarget;
                return;
            }

            var requiredSlots = MediaSlotSizing.GetRequiredSlots(
                audioBytes.Length,
                config.SlotBodySize);
            var availableSlots = config.SlotsPerBase - result.SlotIndex;
            if (result.MaxSlots > availableSlots)
            {
                Status = L.InvalidCaptureTarget;
                return;
            }

            if (requiredSlots > result.MaxSlots)
            {
                Status = L.AudioExceedsConfirmedSlots(requiredSlots, result.MaxSlots);
                return;
            }

            if (requiredSlots > availableSlots)
            {
                Status = L.MediaNeedsMoreSlots(requiredSlots, availableSlots, result.SlotIndex);
                return;
            }

            await _gate.WaitAsync();
            try
            {
                var fitsSingleSlot = audioBytes.Length <= config.SlotBodySize;
                ShardedMediaWriteResult? shardedResult = null;
                if (fitsSingleSlot)
                {
                    await Task.Run(
                        () => vault.SaveSlot(
                            result.BaseIndex,
                            result.SlotIndex,
                            audioBytes,
                            SlotMediaType.Audio));
                }
                else
                {
                    shardedResult = await Task.Run(
                        () => vault.SaveShardedMedia(
                            result.BaseIndex,
                            result.SlotIndex,
                            SlotMediaType.Audio,
                            audioBytes));
                }

                SelectedBaseIndex = result.BaseIndex;
                SlotIndexText = result.SlotIndex.ToString();
                if (shardedResult is not null)
                {
                    Status = L.AudioSharded(
                        result.BaseIndex,
                        shardedResult.IndexSlot,
                        shardedResult.ShardSlots.Count + 1);
                }
                else
                {
                    Status = L.AudioCaptured(audioBytes.Length, result.BaseIndex, result.SlotIndex);
                }
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (InsufficientSlotsException ex)
        {
            Status = L.MediaNeedsMoreSlots(
                ex.RequiredSlots,
                ex.AvailableSlots,
                ex.StartSlotIndex);
        }
        catch
        {
            Status = L.CaptureFailed;
        }
        finally
        {
            if (audioBytes is not null)
            {
                CryptographicOperations.ZeroMemory(audioBytes);
            }

            if (captureFlowStarted && IsDangerModeEnabled)
            {
                ClearSensitiveUi();
            }

            IsBusy = false;
            RevokeDangerGraceSession();
        }
    }

    private async Task CaptureMediaAsync(CameraCaptureMode requestedMode)
    {
        var vault = _vault;
        if (IsBusy || vault is null)
        {
            Status = L.CreateOrOpenVaultFirst;
            return;
        }

        if (PlatformServices.Camera is not { IsSupported: true } camera)
        {
            Status = L.CameraUnavailable;
            return;
        }

        CameraCaptureOptions options;
        if (IsSimpleModeActive)
        {
            if (!IsSimpleModeReady || _simpleModeState is null || _simpleBufferSession is null)
            {
                Status = L.SimpleBufferUnavailableHint;
                return;
            }

            var freeSlots = _simpleBufferSession.GetFreeSlots();
            if (freeSlots.Count == 0)
            {
                Status = L.SimpleBufferFullStatus;
                return;
            }

            var run = FindLongestContiguousFreeRun(freeSlots, vault.Config.SlotsPerBase);
            if (run.Length == 0)
            {
                Status = L.SimpleBufferFullStatus;
                return;
            }

            options = new CameraCaptureOptions(
                vault.Config.BaseCount,
                vault.Config.SlotsPerBase,
                vault.Config.SlotBodySize,
                _simpleModeState.BufferBaseIndex,
                run[0],
                requestedMode,
                LockBase: true,
                AllowedSlotIndices: run,
                HideTargetSelectors: true);
        }
        else
        {
            var initialBaseIndex = Math.Clamp(SelectedBaseIndex, 0, vault.Config.BaseCount - 1);
            var initialSlotIndex = int.TryParse(SlotIndexText, out var parsedSlotIndex) &&
                parsedSlotIndex >= 0 &&
                parsedSlotIndex < vault.Config.SlotsPerBase
                ? parsedSlotIndex
                : 0;
            options = new CameraCaptureOptions(
                vault.Config.BaseCount,
                vault.Config.SlotsPerBase,
                vault.Config.SlotBodySize,
                initialBaseIndex,
                initialSlotIndex,
                requestedMode);
        }

        IsBusy = true;
        var captureFlowStarted = false;
        byte[]? mediaBytes = null;
        try
        {
            captureFlowStarted = true;
            var result = await camera.CaptureAsync(options);
            mediaBytes = result?.Data;
            if (result is null || mediaBytes is null || mediaBytes.Length == 0)
            {
                Status = L.MediaCaptureCancelled;
                return;
            }

            if (IsSimpleModeActive)
            {
                await SaveSimpleModeCaptureAsync(vault, result, mediaBytes);
                return;
            }

            if (result.BaseIndex < 0 ||
                result.BaseIndex >= vault.Config.BaseCount ||
                result.SlotIndex < 0 ||
                result.SlotIndex >= vault.Config.SlotsPerBase)
            {
                Status = L.InvalidCaptureTarget;
                return;
            }

            var mediaType = result.Mode == CameraCaptureMode.Video
                ? SlotMediaType.Video
                : SlotMediaType.Photo;
            var isVideo = mediaType == SlotMediaType.Video;
            var config = vault.Config;
            var baseIndex = result.BaseIndex;
            var slotIndex = result.SlotIndex;
            var fitsSingleSlot = mediaBytes.Length <= config.SlotBodySize;
            var requiredSlots = MediaSlotSizing.GetRequiredSlots(
                mediaBytes.Length,
                config.SlotBodySize);
            var availableSlots = config.SlotsPerBase - slotIndex;
            var videoShardCandidates = isVideo ? result.ShardSlotCandidates : null;
            if (isVideo)
            {
                if (result.MaxSlots < 1 || result.MaxSlots > config.SlotsPerBase)
                {
                    Status = L.InvalidCaptureTarget;
                    return;
                }

                if (videoShardCandidates is not null)
                {
                    if (result.MaxSlots != 1 + videoShardCandidates.Length ||
                        !AreValidShardCandidates(videoShardCandidates, slotIndex, config.SlotsPerBase))
                    {
                        Status = L.InvalidCaptureTarget;
                        return;
                    }
                }
                else if (result.MaxSlots > availableSlots)
                {
                    Status = L.InvalidCaptureTarget;
                    return;
                }

                if (requiredSlots > result.MaxSlots)
                {
                    Status = L.MediaExceedsConfirmedSlots(requiredSlots, result.MaxSlots);
                    return;
                }
            }

            if (!isVideo || videoShardCandidates is null)
            {
                if (requiredSlots > availableSlots)
                {
                    Status = L.MediaNeedsMoreSlots(requiredSlots, availableSlots, slotIndex);
                    return;
                }
            }

            await _gate.WaitAsync();
            try
            {
                var bytes = mediaBytes;
                ShardedMediaWriteResult? shardedResult = null;
                if (fitsSingleSlot)
                {
                    await Task.Run(() => vault.SaveSlot(baseIndex, slotIndex, bytes, mediaType));
                }
                else if (videoShardCandidates is not null)
                {
                    var requiredShardCount = requiredSlots - 1;
                    var usedShards = new int[requiredShardCount];
                    Array.Copy(videoShardCandidates, usedShards, requiredShardCount);
                    shardedResult = await Task.Run(
                        () => vault.SaveShardedMedia(baseIndex, slotIndex, mediaType, bytes, usedShards));
                }
                else
                {
                    shardedResult = await Task.Run(
                        () => vault.SaveShardedMedia(baseIndex, slotIndex, mediaType, bytes));
                }

                SelectedBaseIndex = baseIndex;
                SlotIndexText = slotIndex.ToString();
                if (shardedResult is not null)
                {
                    Status = L.MediaSharded(
                        bytes.Length,
                        mediaType,
                        baseIndex,
                        shardedResult.IndexSlot,
                        shardedResult.ShardSlots.Count,
                        shardedResult.ShardSlots.Count + 1);
                }
                else if (isVideo)
                {
                    Status = L.VideoCaptured(bytes.Length, baseIndex, slotIndex);
                }
                else
                {
                    Status = L.PhotoCaptured(bytes.Length, baseIndex, slotIndex);
                }

                if (isVideo)
                {
                    var usedSlots = new List<int> { slotIndex };
                    if (shardedResult is not null)
                    {
                        usedSlots.AddRange(shardedResult.ShardSlots);
                    }

                    usedSlots.Sort();
                    var totalSlots = usedSlots.Count;
                    if (totalSlots == 1)
                    {
                        PlatformServices.ToastNotifier?.Show(
                            L.VideoSavedSlotRangeToast(baseIndex, slotIndex, slotIndex, 1));
                    }
                    else
                    {
                        var contiguous = usedSlots[totalSlots - 1] - usedSlots[0] + 1 == totalSlots;
                        if (contiguous)
                        {
                            PlatformServices.ToastNotifier?.Show(
                                L.VideoSavedSlotRangeToast(
                                    baseIndex,
                                    usedSlots[0],
                                    usedSlots[totalSlots - 1],
                                    totalSlots));
                        }
                        else
                        {
                            var slotList = string.Join(", ", usedSlots.Select(s => s.ToString("00")));
                            PlatformServices.ToastNotifier?.Show(
                                L.VideoSavedSlotsListToast(baseIndex, slotList, totalSlots));
                        }
                    }
                }
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (InsufficientSlotsException ex)
        {
            Status = L.MediaNeedsMoreSlots(
                ex.RequiredSlots,
                ex.AvailableSlots,
                ex.StartSlotIndex);
        }
        catch
        {
            Status = L.CaptureFailed;
        }
        finally
        {
            if (mediaBytes is not null)
            {
                CryptographicOperations.ZeroMemory(mediaBytes);
            }

            if (captureFlowStarted && IsDangerModeEnabled)
            {
                ClearSensitiveUi();
            }

            IsBusy = false;
            RevokeDangerGraceSession();
        }
    }

    private static int[] FindLongestContiguousFreeRun(IReadOnlyList<int> freeSlots, int slotsPerBase)
    {
        if (freeSlots.Count == 0)
        {
            return Array.Empty<int>();
        }

        var freeSet = new HashSet<int>(freeSlots);
        var ordered = freeSlots.OrderBy(index => index).ToArray();
        var bestStart = 0;
        var bestLength = 0;
        foreach (var start in ordered)
        {
            if (start <= 0 || !freeSet.Contains(start - 1))
            {
                var length = 0;
                while (start + length < slotsPerBase && freeSet.Contains(start + length))
                {
                    length++;
                }

                if (length > bestLength || (length == bestLength && start < bestStart))
                {
                    bestLength = length;
                    bestStart = start;
                }
            }
        }

        return bestLength == 0
            ? Array.Empty<int>()
            : Enumerable.Range(bestStart, bestLength).ToArray();
    }

    private async Task SaveSimpleModeCaptureAsync(
        Vault vault,
        CameraCaptureResult result,
        byte[] mediaBytes)
    {
        var state = _simpleModeState;
        var bufferSession = _simpleBufferSession;
        if (!IsSimpleModeReady || state is null || bufferSession is null)
        {
            Status = L.SimpleBufferUnavailableHint;
            return;
        }

        if (result.BaseIndex != state.BufferBaseIndex)
        {
            Status = L.InvalidCaptureTarget;
            return;
        }

        var config = vault.Config;
        var mediaType = result.Mode == CameraCaptureMode.Video
            ? SlotMediaType.Video
            : SlotMediaType.Photo;
        var isVideo = mediaType == SlotMediaType.Video;
        var slotIndex = result.SlotIndex;
        if (slotIndex < 0 || slotIndex >= config.SlotsPerBase)
        {
            Status = L.InvalidCaptureTarget;
            return;
        }

        var fitsSingleSlot = mediaBytes.Length <= config.SlotBodySize;
        var requiredSlots = MediaSlotSizing.GetRequiredSlots(mediaBytes.Length, config.SlotBodySize);
        if (!fitsSingleSlot && requiredSlots < 1)
        {
            Status = L.InvalidCaptureTarget;
            return;
        }

        if (isVideo)
        {
            if (result.MaxSlots < 1 || result.MaxSlots > config.SlotsPerBase)
            {
                Status = L.InvalidCaptureTarget;
                return;
            }

            if (requiredSlots > result.MaxSlots)
            {
                Status = L.MediaExceedsConfirmedSlots(requiredSlots, result.MaxSlots);
                return;
            }
        }

        int[]? selectedShards = null;
        if (!fitsSingleSlot)
        {
            var shardCount = requiredSlots - 1;
            if (isVideo && result.ShardSlotCandidates is not null)
            {
                if (result.MaxSlots != 1 + result.ShardSlotCandidates.Length ||
                    !AreValidShardCandidates(result.ShardSlotCandidates, slotIndex, config.SlotsPerBase))
                {
                    Status = L.InvalidCaptureTarget;
                    return;
                }

                selectedShards = new int[shardCount];
                Array.Copy(result.ShardSlotCandidates, selectedShards, shardCount);
            }
            else
            {
                selectedShards = new int[shardCount];
                for (var i = 0; i < shardCount; i++)
                {
                    selectedShards[i] = slotIndex + 1 + i;
                }
            }
        }

        await _gate.WaitAsync();
        try
        {
            if (!ReferenceEquals(_simpleBufferSession, bufferSession) || !IsSimpleModeReady)
            {
                Status = L.SimpleBufferUnavailableHint;
                return;
            }

            var freeSet = bufferSession.GetFreeSlots().ToHashSet();
            if (!freeSet.Contains(slotIndex) ||
                (!fitsSingleSlot && selectedShards is not null && selectedShards.Any(slot => !freeSet.Contains(slot))) ||
                (!fitsSingleSlot && selectedShards is null))
            {
                Status = L.InvalidCaptureTarget;
                return;
            }

            ShardedMediaWriteResult? shardedResult = null;
            if (fitsSingleSlot)
            {
                await Task.Run(() => vault.SaveSlot(
                    state.BufferBaseIndex,
                    slotIndex,
                    mediaBytes,
                    mediaType));
            }
            else
            {
                var shards = selectedShards!;
                shardedResult = await Task.Run(() => vault.SaveShardedMedia(
                    state.BufferBaseIndex,
                    slotIndex,
                    mediaType,
                    mediaBytes,
                    shards));
            }

            RefreshSimpleBufferState();
            var freeAfter = SimpleBufferFreeCount;
            string capturedStatus;
            if (isVideo)
            {
                var usedSlots = 1 + (shardedResult?.ShardSlots.Count ?? 0);
                capturedStatus = L.SimpleBufferCapturedVideo(mediaBytes.Length, usedSlots, freeAfter);
            }
            else
            {
                capturedStatus = L.SimpleBufferCapturedPhoto(mediaBytes.Length, freeAfter);
            }

            if (freeAfter == 0)
            {
                capturedStatus = capturedStatus + " " + L.SimpleBufferReminderFull;
            }
            else if (HasSimpleBufferReminder)
            {
                capturedStatus = capturedStatus + " " + L.SimpleBufferReminderNear;
            }

            Status = capturedStatus;
        }
        catch (InsufficientSlotsException ex)
        {
            Status = L.MediaNeedsMoreSlots(ex.RequiredSlots, ex.AvailableSlots, ex.StartSlotIndex);
        }
        catch
        {
            Status = L.CaptureFailed;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task SaveSimpleModeAudioAsync(
        Vault vault,
        AudioCaptureResult result,
        byte[] audioBytes)
    {
        var state = _simpleModeState;
        var bufferSession = _simpleBufferSession;
        if (!IsSimpleModeReady || state is null || bufferSession is null)
        {
            Status = L.SimpleBufferUnavailableHint;
            return;
        }

        if (result.BaseIndex != state.BufferBaseIndex)
        {
            Status = L.InvalidCaptureTarget;
            return;
        }

        var config = vault.Config;
        var slotIndex = result.SlotIndex;
        if (slotIndex < 0 ||
            slotIndex >= config.SlotsPerBase ||
            result.MaxSlots < 1 ||
            result.MaxSlots > config.SlotsPerBase)
        {
            Status = L.InvalidCaptureTarget;
            return;
        }

        var fitsSingleSlot = audioBytes.Length <= config.SlotBodySize;
        var requiredSlots = MediaSlotSizing.GetRequiredSlots(audioBytes.Length, config.SlotBodySize);
        if (!fitsSingleSlot && requiredSlots < 1)
        {
            Status = L.InvalidCaptureTarget;
            return;
        }

        if (requiredSlots > result.MaxSlots)
        {
            Status = L.AudioExceedsConfirmedSlots(requiredSlots, result.MaxSlots);
            return;
        }

        int[]? selectedShards = null;
        if (!fitsSingleSlot)
        {
            var shardCount = requiredSlots - 1;
            selectedShards = new int[shardCount];
            for (var i = 0; i < shardCount; i++)
            {
                selectedShards[i] = slotIndex + 1 + i;
            }
        }

        await _gate.WaitAsync();
        try
        {
            if (!ReferenceEquals(_simpleBufferSession, bufferSession) || !IsSimpleModeReady)
            {
                Status = L.SimpleBufferUnavailableHint;
                return;
            }

            var freeSet = bufferSession.GetFreeSlots().ToHashSet();
            if (!freeSet.Contains(slotIndex) ||
                (selectedShards is not null && selectedShards.Any(slot => !freeSet.Contains(slot))))
            {
                Status = L.InvalidCaptureTarget;
                return;
            }

            ShardedMediaWriteResult? shardedResult = null;
            if (fitsSingleSlot)
            {
                await Task.Run(
                    () => vault.SaveSlot(
                        state.BufferBaseIndex,
                        slotIndex,
                        audioBytes,
                        SlotMediaType.Audio));
            }
            else
            {
                var shards = selectedShards!;
                shardedResult = await Task.Run(
                    () => vault.SaveShardedMedia(
                        state.BufferBaseIndex,
                        slotIndex,
                        SlotMediaType.Audio,
                        audioBytes,
                        shards));
            }

            RefreshSimpleBufferState();
            var freeAfter = SimpleBufferFreeCount;
            var usedSlots = 1 + (shardedResult?.ShardSlots.Count ?? 0);
            var capturedStatus = L.SimpleBufferCapturedAudio(audioBytes.Length, usedSlots, freeAfter);
            if (freeAfter == 0)
            {
                capturedStatus = capturedStatus + " " + L.SimpleBufferReminderFull;
            }
            else if (HasSimpleBufferReminder)
            {
                capturedStatus = capturedStatus + " " + L.SimpleBufferReminderNear;
            }

            Status = capturedStatus;
        }
        catch (InsufficientSlotsException ex)
        {
            Status = L.MediaNeedsMoreSlots(
                ex.RequiredSlots,
                ex.AvailableSlots,
                ex.StartSlotIndex);
        }
        catch
        {
            Status = L.CaptureFailed;
        }
        finally
        {
            _gate.Release();
        }
    }

    [RelayCommand]
    private async Task RetrySimpleBufferUnlockAsync()
    {
        if (IsBusy || _vault is null || !IsSimpleModeActive)
        {
            return;
        }

        IsBusy = true;
        IsSimpleModeInitializing = true;
        IsSimpleModeReady = false;
        try
        {
            await InitializeSimpleModeAsync(_vault, _vaultGeneration);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void SwitchSimpleModeToAdvanced()
    {
        if (!IsSimpleModeActive)
        {
            return;
        }

        DisposeSimpleModeSession();
        IsSimpleModeInitializing = false;
        IsSimpleModeReady = false;
        IsSimpleModeActive = false;
        Status = L.SimpleSwitchAdvancedStatus;
    }

    [RelayCommand]
    private Task OpenSimpleMainAlbumAsync() => OpenSimpleAlbumAsync(mainAlbum: true);

    [RelayCommand]
    private Task OpenSimpleAdditionalAlbumAsync() => OpenSimpleAlbumAsync(mainAlbum: false);

    private async Task OpenSimpleAlbumAsync(bool mainAlbum)
    {
        if (IsBusy || _vault is null || !IsSimpleModeReady || _simpleModeState is null)
        {
            return;
        }

        if (PlatformServices.BaseOperations is not { IsSupported: true } launcher)
        {
            Status = L.BaseOperationsUnavailable;
            return;
        }

        if (IsPasswordBlank())
        {
            Status = mainAlbum ? L.SimpleNeedAlbumPassword : L.SimpleAlbumUnlockFailed;
            return;
        }

        IsBusy = true;
        BaseOperationsContext? context = null;
        VaultSession? openedSession = null;
        try
        {
            await _gate.WaitAsync();
            try
            {
                var vault = _vault;
                var state = _simpleModeState;
                if (vault is null || state is null)
                {
                    return;
                }

                using var snapshot = _password.Clone();
                try
                {
                    openedSession = mainAlbum
                        ? await Task.Run(() => vault.UnlockBase(state.MainAlbumBaseIndex, snapshot.AsReadOnlySpan()))
                        : await UnlockAdditionalAlbumUniformAsync(vault, state, snapshot);
                }
                catch (InvalidPasswordException)
                {
                    Status = L.SimpleAlbumUnlockFailed;
                    return;
                }

                if (openedSession is null)
                {
                    Status = L.SimpleAlbumUnlockFailed;
                    return;
                }

                DisposeSimpleModeSession();
                _vault = null;
                context = new BaseOperationsContext(
                    vault,
                    openedSession,
                    mainAlbum ? L.SimpleMainAlbumTitle : L.SimpleAdditionalAlbumTitle,
                    L.SimpleAlbumSubtitle);
                openedSession = null;
            }
            finally
            {
                _gate.Release();
            }

            if (context is null)
            {
                return;
            }

            ResetUiFields();
            try
            {
                launcher.Open(context);
                context = null;
            }
            catch
            {
                context?.Dispose();
                context = null;
                ReloadVaultAfterBaseOperationsClosed();
                Status = L.CouldNotOpenBaseOperations;
            }
        }
        catch (InvalidPasswordException)
        {
            Status = L.SimpleAlbumUnlockFailed;
        }
        catch
        {
            Status = L.SimpleAlbumUnlockFailed;
        }
        finally
        {
            openedSession?.Dispose();
            context?.Dispose();
            ClearPassword();
            IsBusy = false;
            RevokeDangerGraceSession();
        }
    }

    private static async Task<VaultSession?> UnlockAdditionalAlbumUniformAsync(
        Vault vault,
        SimpleModeState state,
        PinnedCharBuffer passwordSnapshot)
    {
        VaultSession? match = null;
        foreach (var baseIndex in state.AdditionalBaseIndices)
        {
            try
            {
                var session = await Task.Run(
                    () => vault.UnlockBase(baseIndex, passwordSnapshot.AsReadOnlySpan()));
                if (match is null)
                {
                    match = session;
                }
                else
                {
                    session.Dispose();
                }
            }
            catch (InvalidPasswordException)
            {
                // Probing every additional album candidate produces the same
                // failure path whether it is wrong or not activated.
            }
            catch
            {
                // Treat every failed candidate identically.
            }
        }

        return match;
    }

    [RelayCommand]
    private Task TransferSimpleBufferToMainAsync()
        => TransferSimpleBufferToAlbumAsync(additionalAlbum: false);

    [RelayCommand]
    private Task TransferSimpleBufferToAdditionalAsync()
        => TransferSimpleBufferToAlbumAsync(additionalAlbum: true);

    private async Task TransferSimpleBufferToAlbumAsync(bool additionalAlbum)
    {
        if (IsBusy || !IsSimpleModeReady || _vault is null ||
            _simpleBufferSession is null || _simpleModeState is null)
        {
            return;
        }

        if (!TryGetSelectedSimpleBufferSlot(out var sourceSlot))
        {
            return;
        }

        if (IsPasswordBlank())
        {
            Status = additionalAlbum ? L.SimpleAlbumUnlockFailed : L.SimpleNeedAlbumPassword;
            return;
        }

        IsBusy = true;
        var destinationSessions = new List<VaultSession>();
        try
        {
            await _gate.WaitAsync();
            try
            {
                var vault = _vault;
                var state = _simpleModeState;
                var bufferSession = _simpleBufferSession;
                if (vault is null || state is null || bufferSession is null)
                {
                    return;
                }

                using var snapshot = _password.Clone();
                if (!additionalAlbum)
                {
                    try
                    {
                        destinationSessions.Add(await Task.Run(
                            () => vault.UnlockBase(state.MainAlbumBaseIndex, snapshot.AsReadOnlySpan())));
                    }
                    catch (InvalidPasswordException)
                    {
                        Status = L.SimpleAlbumUnlockFailed;
                        return;
                    }
                }
                else
                {
                    foreach (var baseIndex in state.AdditionalBaseIndices)
                    {
                        try
                        {
                            destinationSessions.Add(await Task.Run(
                                () => vault.UnlockBase(baseIndex, snapshot.AsReadOnlySpan())));
                        }
                        catch (InvalidPasswordException)
                        {
                            // Same failure path for wrong or disabled candidates.
                        }
                        catch
                        {
                            // Ignore and continue probing the other candidate.
                        }
                    }

                    if (destinationSessions.Count == 0)
                    {
                        Status = L.SimpleAlbumUnlockFailed;
                        return;
                    }
                }

                var destination = destinationSessions[0];
                try
                {
                    await Task.Run(() => VaultTransfer.MoveSlot(bufferSession, sourceSlot, destination));
                }
                catch (InsufficientSlotsException)
                {
                    Status = L.SimpleDestinationFull;
                    return;
                }

                RefreshSimpleBufferState();
                Status = SimpleWithReminder(L.SimpleTransferSucceeded);
            }
            catch (InsufficientSlotsException)
            {
                Status = L.SimpleDestinationFull;
            }
            catch
            {
                Status = L.SimpleTransferFailed;
            }
            finally
            {
                _gate.Release();
            }
        }
        finally
        {
            foreach (var session in destinationSessions)
            {
                session.Dispose();
            }

            ClearPassword();
            IsBusy = false;
            RevokeDangerGraceSession();
        }
    }

    private string SimpleWithReminder(string status)
    {
        if (!HasSimpleBufferReminder)
        {
            return status;
        }

        var reminder = SimpleBufferFreeCount == 0
            ? L.SimpleBufferReminderFull
            : L.SimpleBufferReminderNear;
        return status + " " + reminder;
    }

    [RelayCommand]
    private void RequestDeleteSimpleBufferItem()
    {
        if (IsBusy || !IsSimpleModeReady)
        {
            return;
        }

        if (!TryGetSelectedSimpleBufferSlot(out var slotIndex))
        {
            return;
        }

        _pendingSimpleDeleteSlotIndex = slotIndex;
        IsSimpleDeleteConfirmVisible = true;
    }

    [RelayCommand]
    private void CancelDeleteSimpleBufferItem()
    {
        _pendingSimpleDeleteSlotIndex = -1;
        IsSimpleDeleteConfirmVisible = false;
    }

    [RelayCommand]
    private async Task ConfirmDeleteSimpleBufferItemAsync()
    {
        var slotIndex = _pendingSimpleDeleteSlotIndex;
        _pendingSimpleDeleteSlotIndex = -1;
        IsSimpleDeleteConfirmVisible = false;
        if (IsBusy || slotIndex < 0 || !IsSimpleModeReady || _simpleBufferSession is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await _gate.WaitAsync();
            try
            {
                var bufferSession = _simpleBufferSession;
                if (bufferSession is null)
                {
                    return;
                }

                await Task.Run(() => bufferSession.ClearSlot(slotIndex));
                RefreshSimpleBufferState();
                Status = L.SimpleBufferItemDeleted;
            }
            catch
            {
                Status = L.ClearSlotFailed;
            }
            finally
            {
                _gate.Release();
            }
        }
        finally
        {
            IsBusy = false;
            RevokeDangerGraceSession();
        }
    }

    [RelayCommand]
    private void OpenSimpleAddAlbumDialog()
    {
        if (IsBusy || !IsSimpleModeReady)
        {
            return;
        }

        IsSimpleAddAlbumNewVisible = false;
        SimpleAddAlbumMessage = string.Empty;
        ClearSimpleAddAlbumFields();
        IsSimpleAddAlbumDialogVisible = true;
    }

    [RelayCommand]
    private void CancelSimpleAddAlbum()
    {
        if (IsBusy)
        {
            return;
        }

        IsSimpleAddAlbumDialogVisible = false;
        IsSimpleAddAlbumNewVisible = false;
        SimpleAddAlbumMessage = string.Empty;
        ClearSimpleAddAlbumFields();
    }

    [RelayCommand]
    private void OpenSimpleResetAlbumDialog()
    {
        if (IsBusy || !IsSimpleModeReady || _simpleModeState is null)
        {
            return;
        }

        var state = _simpleModeState;
        _simpleResetAlbumChoices.Clear();
        _simpleResetTargetBaseIndices.Clear();
        _simpleResetTargetBaseIndices.Add(state.MainAlbumBaseIndex);
        _simpleResetAlbumChoices.Add(L.SimpleMainAlbumTitle);
        if (state.AdditionalBaseActivated1)
        {
            _simpleResetTargetBaseIndices.Add(state.AdditionalBaseIndex1);
            _simpleResetAlbumChoices.Add(L.SimpleAdditionalAlbum1Title);
        }

        if (state.AdditionalBaseActivated2)
        {
            _simpleResetTargetBaseIndices.Add(state.AdditionalBaseIndex2);
            _simpleResetAlbumChoices.Add(L.SimpleAdditionalAlbum2Title);
        }

        ClearSimpleResetFields();
        SimpleResetAlbumMessage = string.Empty;
        IsSimpleResetAcknowledged = false;
        // When several albums exist, require an explicit choice so the main
        // album is never the silent default for a destructive reset.
        SimpleResetAlbumChoiceIndex = _simpleResetAlbumChoices.Count == 1 ? 0 : -1;
        IsSimpleResetAlbumDialogVisible = true;
    }

    [RelayCommand]
    private void CancelSimpleResetAlbum()
    {
        if (IsBusy)
        {
            return;
        }

        IsSimpleResetAlbumDialogVisible = false;
        SimpleResetAlbumMessage = string.Empty;
        IsSimpleResetAcknowledged = false;
        SimpleResetAlbumChoiceIndex = -1;
        _simpleResetAlbumChoices.Clear();
        _simpleResetTargetBaseIndices.Clear();
        ClearSimpleResetFields();
    }

    [RelayCommand]
    private async Task ConfirmSimpleResetAlbumAsync()
    {
        if (IsBusy || !IsSimpleModeReady || _vault is null || _simpleModeState is null)
        {
            return;
        }

        var choice = SimpleResetAlbumChoiceIndex;
        if (choice < 0 || choice >= _simpleResetTargetBaseIndices.Count)
        {
            SimpleResetAlbumMessage = L.SimpleResetSelectAlbum;
            return;
        }

        if (_simpleResetPassword.AsReadOnlySpan().IsEmpty)
        {
            SimpleResetAlbumMessage = L.SimpleResetPasswordRequired;
            return;
        }

        if (!_simpleResetPassword.AsReadOnlySpan().SequenceEqual(
                _simpleResetConfirmPassword.AsReadOnlySpan()))
        {
            SimpleResetAlbumMessage = L.SimpleResetPasswordMismatch;
            return;
        }

        if (!IsSimpleResetAcknowledged)
        {
            SimpleResetAlbumMessage = L.SimpleResetNotAcknowledged;
            return;
        }

        var targetBaseIndex = _simpleResetTargetBaseIndices[choice];
        var albumLabel = _simpleResetAlbumChoices[choice];
        IsBusy = true;
        try
        {
            await _gate.WaitAsync();
            try
            {
                var vault = _vault;
                var state = _simpleModeState;
                if (vault is null || state is null)
                {
                    return;
                }

                using var snapshot = _simpleResetPassword.Clone();
                if (await IsSimpleResetPasswordUsedByOtherAlbumAsync(
                        vault,
                        state,
                        targetBaseIndex,
                        snapshot))
                {
                    SimpleResetAlbumMessage = L.SimpleResetPasswordInUse;
                    return;
                }

                // Re-keying the selected Base makes all old Slots permanently
                // unreadable while leaving the capture buffer and every other
                // album untouched. Simple-mode role metadata stays unchanged.
                await Task.Run(
                    () => vault.ActivateBase(targetBaseIndex, snapshot.AsReadOnlySpan()));
                Status = L.SimpleResetSuccess(albumLabel);
                IsSimpleResetAlbumDialogVisible = false;
                SimpleResetAlbumMessage = string.Empty;
                IsSimpleResetAcknowledged = false;
                SimpleResetAlbumChoiceIndex = -1;
                _simpleResetAlbumChoices.Clear();
                _simpleResetTargetBaseIndices.Clear();
                ClearSimpleResetFields();
                ClearPassword();
            }
            finally
            {
                _gate.Release();
            }
        }
        catch
        {
            SimpleResetAlbumMessage = L.SimpleResetFailed;
        }
        finally
        {
            IsBusy = false;
            RevokeDangerGraceSession();
        }
    }

    private static async Task<bool> IsSimpleResetPasswordUsedByOtherAlbumAsync(
        Vault vault,
        SimpleModeState state,
        int targetBaseIndex,
        PinnedCharBuffer passwordSnapshot)
    {
        var candidates = new List<int>(SimpleModeConstants.BaseCount);
        if (state.MainAlbumBaseIndex != targetBaseIndex)
        {
            candidates.Add(state.MainAlbumBaseIndex);
        }

        foreach (var additionalBaseIndex in state.AdditionalBaseIndices)
        {
            if (additionalBaseIndex != targetBaseIndex &&
                additionalBaseIndex != state.MainAlbumBaseIndex)
            {
                candidates.Add(additionalBaseIndex);
            }
        }

        foreach (var baseIndex in candidates)
        {
            VaultSession? session = null;
            try
            {
                session = await Task.Run(
                    () => vault.UnlockBase(baseIndex, passwordSnapshot.AsReadOnlySpan()));
                return true;
            }
            catch (InvalidPasswordException)
            {
                // Password belongs to no album at this candidate.
            }
            catch
            {
                // Treat probe failures as non-matches.
            }
            finally
            {
                session?.Dispose();
            }
        }

        return false;
    }

    [RelayCommand]
    private async Task ProbeSimpleExistingAdditionalAlbumAsync()
    {
        if (IsBusy || !IsSimpleModeReady || _vault is null || _simpleModeState is null)
        {
            return;
        }

        if (_simpleAddAlbumPassword.AsReadOnlySpan().IsEmpty)
        {
            IsSimpleAddAlbumNewVisible = false;
            SimpleAddAlbumMessage = L.SimpleNeedAlbumPassword;
            return;
        }

        if (PlatformServices.BaseOperations is not { IsSupported: true } launcher)
        {
            SimpleAddAlbumMessage = L.BaseOperationsUnavailable;
            return;
        }

        IsBusy = true;
        BaseOperationsContext? context = null;
        VaultSession? openedSession = null;
        try
        {
            await _gate.WaitAsync();
            try
            {
                var vault = _vault;
                var state = _simpleModeState;
                if (vault is null || state is null)
                {
                    return;
                }

                using var snapshot = _simpleAddAlbumPassword.Clone();
                openedSession = await UnlockAdditionalAlbumUniformAsync(vault, state, snapshot);
                if (openedSession is null)
                {
                    VaultSession? mainSession = null;
                    try
                    {
                        mainSession = await Task.Run(
                            () => vault.UnlockBase(state.MainAlbumBaseIndex, snapshot.AsReadOnlySpan()));
                    }
                    catch (InvalidPasswordException)
                    {
                        // Not the main album password.
                    }

                    if (mainSession is not null)
                    {
                        mainSession.Dispose();
                        IsSimpleAddAlbumNewVisible = false;
                        SimpleAddAlbumMessage = L.SimpleAddAlbumPasswordIsMain;
                        return;
                    }

                    IsSimpleAddAlbumNewVisible = state.HasFreeAdditionalBase;
                    SimpleAddAlbumMessage = state.HasFreeAdditionalBase
                        ? L.SimpleAddAlbumNotFound
                        : L.SimpleAddAlbumNoFreeSlot;
                    return;
                }

                DisposeSimpleModeSession();
                _vault = null;
                context = new BaseOperationsContext(
                    vault,
                    openedSession,
                    L.SimpleAdditionalAlbumTitle,
                    L.SimpleAlbumSubtitle);
                openedSession = null;
            }
            finally
            {
                _gate.Release();
            }

            if (context is null)
            {
                return;
            }

            IsSimpleAddAlbumDialogVisible = false;
            IsSimpleAddAlbumNewVisible = false;
            SimpleAddAlbumMessage = string.Empty;
            ClearSimpleAddAlbumFields();
            ResetUiFields();
            try
            {
                launcher.Open(context);
                context = null;
            }
            catch
            {
                context?.Dispose();
                context = null;
                ReloadVaultAfterBaseOperationsClosed();
                Status = L.CouldNotOpenBaseOperations;
            }
        }
        catch
        {
            SimpleAddAlbumMessage = L.SimpleAddAlbumFailed;
        }
        finally
        {
            openedSession?.Dispose();
            context?.Dispose();
            IsBusy = false;
            RevokeDangerGraceSession();
        }
    }

    [RelayCommand]
    private async Task CreateSimpleAdditionalAlbumAsync()
    {
        if (IsBusy || !IsSimpleModeReady || !IsSimpleAddAlbumNewVisible ||
            _vault is null || _simpleModeState is null)
        {
            return;
        }

        var password = _simpleAddAlbumPassword.AsReadOnlySpan();
        var confirmation = _simpleAddAlbumConfirmPassword.AsReadOnlySpan();
        if (password.IsEmpty)
        {
            IsSimpleAddAlbumNewVisible = false;
            SimpleAddAlbumMessage = L.SimpleNeedAlbumPassword;
            return;
        }

        if (!password.SequenceEqual(confirmation))
        {
            SimpleAddAlbumMessage = L.SimpleAddAlbumPasswordMismatch;
            return;
        }

        IsBusy = true;
        byte[]? bufferPassword = null;
        byte[]? wrapped = null;
        try
        {
            await _gate.WaitAsync();
            try
            {
                var vault = _vault;
                var state = _simpleModeState;
                if (vault is null || state is null)
                {
                    return;
                }

                var chosenIndex = !state.AdditionalBaseActivated1
                    ? state.AdditionalBaseIndex1
                    : !state.AdditionalBaseActivated2
                        ? state.AdditionalBaseIndex2
                        : -1;
                if (chosenIndex < 0)
                {
                    IsSimpleAddAlbumNewVisible = false;
                    SimpleAddAlbumMessage = L.SimpleAddAlbumNoFreeSlot;
                    return;
                }

                using var snapshot = _simpleAddAlbumPassword.Clone();

                // Re-probe every additional candidate with the current field
                // value: a later edit must never turn an existing album into
                // an ActivateBase re-key that would destroy its content.
                var existing = await UnlockAdditionalAlbumUniformAsync(vault, state, snapshot);
                if (existing is not null)
                {
                    existing.Dispose();
                    SimpleAddAlbumMessage = L.SimpleAddAlbumPasswordExists;
                    return;
                }

                VaultSession? mainSession = null;
                try
                {
                    mainSession = await Task.Run(
                        () => vault.UnlockBase(state.MainAlbumBaseIndex, snapshot.AsReadOnlySpan()));
                }
                catch (InvalidPasswordException)
                {
                    // Not the main album password; continue.
                }

                if (mainSession is not null)
                {
                    mainSession.Dispose();
                    SimpleAddAlbumMessage = L.SimpleAddAlbumPasswordIsMain;
                    return;
                }

                var protector = PlatformServices.SimpleModeKeyProtector;
                if (protector is not { IsAvailable: true } ||
                    !SimpleModeStore.TryReadWrappedBufferPassword(out wrapped))
                {
                    SimpleAddAlbumMessage = L.SimpleAddAlbumFailed;
                    return;
                }

                bufferPassword = await protector.UnwrapHeaderKeyAsync(wrapped);
                if (bufferPassword is null || bufferPassword.Length != 32)
                {
                    SimpleAddAlbumMessage = L.SimpleAddAlbumFailed;
                    return;
                }

                // Persist the occupied flag before the re-key activation. If
                // activation fails, the metadata conservatively keeps the
                // position occupied so a retry cannot overwrite anything.
                var updatedState = state.WithAdditionalActivated(chosenIndex);
                SimpleModeStore.Save(updatedState, bufferPassword, wrapped);
                _simpleModeState = updatedState;
                try
                {
                    await Task.Run(
                        () => vault.ActivateBase(chosenIndex, snapshot.AsReadOnlySpan()));
                }
                catch
                {
                    IsSimpleAddAlbumNewVisible = false;
                    SimpleAddAlbumMessage = L.SimpleAddAlbumFailed;
                    return;
                }

                Status = L.SimpleAddAlbumAdded;
                IsSimpleAddAlbumDialogVisible = false;
                IsSimpleAddAlbumNewVisible = false;
                SimpleAddAlbumMessage = string.Empty;
                ClearSimpleAddAlbumFields();
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            SimpleAddAlbumMessage = L.SimpleAddAlbumFailed;
        }
        catch
        {
            SimpleAddAlbumMessage = L.SimpleAddAlbumFailed;
        }
        finally
        {
            if (bufferPassword is not null)
            {
                CryptographicOperations.ZeroMemory(bufferPassword);
            }

            if (wrapped is not null)
            {
                CryptographicOperations.ZeroMemory(wrapped);
            }

            IsBusy = false;
            RevokeDangerGraceSession();
        }
    }

    private static bool AreValidShardCandidates(int[] candidates, int indexSlot, int slotsPerBase)
    {
        if (indexSlot < 0 || indexSlot >= slotsPerBase)
        {
            return false;
        }

        var seen = new bool[slotsPerBase];
        seen[indexSlot] = true;
        foreach (var slot in candidates)
        {
            if (slot < 0 || slot >= slotsPerBase || seen[slot])
            {
                return false;
            }

            seen[slot] = true;
        }

        return true;
    }

    [RelayCommand]
    private void OobeContinue()
    {
        if (IsBusy)
        {
            return;
        }

        switch (OobePage)
        {
            case OobePage.Privacy:
                if (!IsPrivacyPolicyAccepted)
                {
                    return;
                }

                Status = string.Empty;
                OobePage = OobePage.VaultLayout;
                break;
            case OobePage.VaultLayout:
                if (IsSimpleModeSelected)
                {
                    if (!IsSimpleModeAvailable)
                    {
                        Status = L.SimpleModeUnavailable;
                        return;
                    }

                    if (_selectedSimplePresetIndex < 0 ||
                        _selectedSimplePresetIndex >= SimpleModeConstants.Presets.Count)
                    {
                        Status = L.InvalidVaultLayout;
                        return;
                    }
                }
                else if (!TryReadConfigFromText(out _))
                {
                    return;
                }

                Status = string.Empty;
                OobePage = OobePage.BasePassword;
                OnPropertyChanged(nameof(OobePasswordPageTitle));
                OnPropertyChanged(nameof(OobePasswordPageHint));
                OnPropertyChanged(nameof(OobePasswordFieldLabel));
                break;
            case OobePage.BasePassword:
                IsSecureKeyboardVisible = false;
                if (IsSimpleModeSelected)
                {
                    if (IsPasswordBlank())
                    {
                        Status = L.SimpleMainAlbumPasswordRequired;
                        return;
                    }

                    if (!ValidateSimpleAdditionalPasswords())
                    {
                        return;
                    }
                }
                else if (IsPasswordBlank())
                {
                    Status = L.EnterPasswordForThisBase;
                    return;
                }

                Status = string.Empty;
                OobePage = OobePage.Options;
                break;
            case OobePage.Options:
                CreateVault();
                break;
        }
    }

    [RelayCommand]
    private void OobeBack()
    {
        if (IsBusy || OobePage == OobePage.Privacy)
        {
            return;
        }

        IsSecureKeyboardVisible = false;
        Status = string.Empty;
        OobePage = (OobePage)((int)OobePage - 1);
    }

    [RelayCommand]
    private void ShowAbout()
    {
        RevokeDangerGraceSession();
        IsSecureKeyboardVisible = false;
        IsAboutVisible = true;
    }

    [RelayCommand]
    private void CloseAbout() => IsAboutVisible = false;

    [RelayCommand]
    private void ShowSettings()
    {
        RevokeDangerGraceSession();
        IsSecureKeyboardVisible = false;
        RefreshKeystoreProperties();
        RefreshLocalAutoUnlockProperties();
        SntexError = string.Empty;
        OnPropertyChanged(nameof(IsSntexExchangeAvailable));
        OnPropertyChanged(nameof(CanExportSntex));
        OnPropertyChanged(nameof(CanImportSntex));
        IsSettingsVisible = true;
    }

    [RelayCommand]
    private void CloseSettings() => IsSettingsVisible = false;

    [RelayCommand]
    private async Task ExportSntexAsync()
    {
        if (IsBusy || _disposed)
        {
            return;
        }

        var vault = _vault;
        if (vault is null)
        {
            SntexError = L.SntexExportUnavailable;
            Status = L.SntexExportUnavailable;
            return;
        }

        var service = PlatformServices.SntexFiles;
        if (service is not { IsSupported: true })
        {
            SntexError = L.SntexExchangeUnavailable;
            Status = L.SntexExchangeUnavailable;
            return;
        }

        SntexError = string.Empty;
        IsBusy = true;
        SntexExportTarget? target = null;
        try
        {
            target = await service.PickExportTargetAsync(DefaultSntexExportFileName());
            if (target is null)
            {
                return;
            }

            if (PathsEqual(target.LocalPath, VaultPath))
            {
                try
                {
                    await target.AbortAsync();
                }
                catch
                {
                    // Best-effort cleanup of the selected destination.
                }

                target = null;
                SntexError = L.SntexExportSamePath;
                Status = L.SntexExportSamePath;
                return;
            }

            var displayName = target.DisplayName;
            SntexExportResult result;
            await _gate.WaitAsync();
            try
            {
                var currentVault = _vault;
                if (currentVault is null)
                {
                    try
                    {
                        await target.AbortAsync();
                    }
                    catch
                    {
                        // Best-effort cleanup of the selected destination.
                    }

                    target = null;
                    SntexError = L.SntexExportUnavailable;
                    return;
                }

                result = await Task.Run(() => SntexExchange.ExportVault(currentVault, target.LocalPath));
            }
            finally
            {
                _gate.Release();
            }

            await target.CommitAsync();
            target = null;
            SntexExportDestination = displayName;
            SntexExportExchangeKey = result.ExchangeKey;
            IsSntexExportKeyConfirmed = false;
            IsSntexExportResultVisible = true;
        }
        catch
        {
            if (target is not null)
            {
                try
                {
                    await target.AbortAsync();
                }
                catch
                {
                    // Best-effort cleanup of a failed export.
                }
            }

            SntexError = L.SntexExportFailed;
            Status = L.SntexExportFailed;
        }
        finally
        {
            IsBusy = false;
            RevokeDangerGraceSession();
        }
    }

    [RelayCommand]
    private void ConfirmSntexExportResult()
    {
        if (!IsSntexExportKeyConfirmed)
        {
            return;
        }

        IsSntexExportResultVisible = false;
        SntexExportDestination = string.Empty;
        SntexExportExchangeKey = string.Empty;
        IsSntexExportKeyConfirmed = false;
    }

    [RelayCommand]
    private async Task ImportSntexAsync()
    {
        if (IsBusy || _disposed)
        {
            return;
        }

        var service = PlatformServices.SntexFiles;
        if (service is not { IsSupported: true })
        {
            SntexError = L.SntexExchangeUnavailable;
            Status = L.SntexExchangeUnavailable;
            return;
        }

        SntexError = string.Empty;
        IsBusy = true;
        try
        {
            var source = await service.PickImportSourceAsync();
            if (source is null)
            {
                return;
            }

            await DiscardPendingSntexImportSourceAsync();
            _pendingSntexImportSource = source;
            _pendingSntexImportDestination = null;
            SntexImportSourceName = source.DisplayName;
            SntexImportExchangeKeyInput = string.Empty;
            SntexImportError = string.Empty;
            SntexImportOverwriteMessage = string.Empty;
            IsSntexImportOverwriteConfirmVisible = false;
            IsSntexImportDialogVisible = true;
        }
        catch
        {
            SntexError = L.SntexImportFailed;
            Status = L.SntexImportFailed;
        }
        finally
        {
            IsBusy = false;
            RevokeDangerGraceSession();
        }
    }

    [RelayCommand]
    private async Task CancelSntexImportAsync()
    {
        if (IsBusy || _disposed)
        {
            return;
        }

        IsSntexImportOverwriteConfirmVisible = false;
        IsSntexImportDialogVisible = false;
        _pendingSntexImportDestination = null;
        SntexImportSourceName = string.Empty;
        SntexImportExchangeKeyInput = string.Empty;
        SntexImportError = string.Empty;
        SntexImportOverwriteMessage = string.Empty;
        await DiscardPendingSntexImportSourceAsync();
    }

    [RelayCommand]
    private async Task ConfirmSntexImportAsync()
    {
        if (IsBusy || _disposed)
        {
            return;
        }

        var source = _pendingSntexImportSource;
        if (source is null)
        {
            return;
        }

        var keyInput = SntexImportExchangeKeyInput;
        if (string.IsNullOrWhiteSpace(keyInput))
        {
            SntexImportError = L.SntexImportKeyRequired;
            return;
        }

        if (!SntexKey.TryParse(keyInput, out var parsedKey))
        {
            SntexImportError = L.SntexImportInvalidKey;
            return;
        }

        CryptographicOperations.ZeroMemory(parsedKey);
        SntexImportError = string.Empty;
        IsBusy = true;
        try
        {
            var destination = await ResolveSntexImportDestinationAsync();
            if (string.IsNullOrWhiteSpace(destination))
            {
                return;
            }

            if (PathsEqual(destination, source.LocalPath))
            {
                SntexImportError = L.SntexImportSamePath;
                return;
            }

            if (Directory.Exists(destination))
            {
                SntexImportError = L.SntexImportFailed;
                return;
            }

            if (File.Exists(destination))
            {
                _pendingSntexImportDestination = destination;
                SntexImportOverwriteMessage = L.SntexImportOverwriteMessage(destination);
                IsSntexImportOverwriteConfirmVisible = true;
                return;
            }

            await PerformSntexImportAsync(source, destination, keyInput);
        }
        catch
        {
            SntexImportError = L.SntexImportFailed;
        }
        finally
        {
            IsBusy = false;
            RevokeDangerGraceSession();
        }
    }

    [RelayCommand]
    private void CancelSntexImportOverwrite()
    {
        IsSntexImportOverwriteConfirmVisible = false;
        _pendingSntexImportDestination = null;
        SntexImportOverwriteMessage = string.Empty;
    }

    [RelayCommand]
    private async Task ConfirmSntexImportOverwriteAsync()
    {
        if (IsBusy || _disposed)
        {
            return;
        }

        var source = _pendingSntexImportSource;
        var destination = _pendingSntexImportDestination;
        IsSntexImportOverwriteConfirmVisible = false;
        if (source is null || string.IsNullOrWhiteSpace(destination))
        {
            return;
        }

        var keyInput = SntexImportExchangeKeyInput;
        IsBusy = true;
        try
        {
            await PerformSntexImportAsync(source, destination, keyInput);
        }
        catch
        {
            SntexImportError = L.SntexImportFailed;
        }
        finally
        {
            IsBusy = false;
            RevokeDangerGraceSession();
        }
    }

    private async Task<string?> ResolveSntexImportDestinationAsync()
    {
        if (!PlatformServices.IsDesktopPlatform)
        {
            return string.IsNullOrWhiteSpace(VaultPath) ? VaultPaths.DefaultVaultPath : VaultPath;
        }

        var picker = PlatformServices.VaultLocationPicker;
        if (picker is not { IsSupported: true })
        {
            SntexImportError = L.VaultLocationUnavailable;
            return null;
        }

        string suggested;
        try
        {
            var directory = string.IsNullOrWhiteSpace(VaultPath) ? null : Path.GetDirectoryName(VaultPath);
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                directory = VaultPaths.DefaultVaultDirectory;
            }

            suggested = Path.Combine(directory, "imported.sntw");
        }
        catch
        {
            suggested = Path.Combine(VaultPaths.DefaultVaultDirectory, "imported.sntw");
        }

        var selected = await picker.PickVaultPathAsync(suggested);
        return string.IsNullOrWhiteSpace(selected) ? null : selected;
    }

    private async Task PerformSntexImportAsync(SntexImportSource source, string destination, string keyInput)
    {
        SntexImportError = string.Empty;
        var oldPath = VaultPath;
        var replacingCurrent = PathsEqual(destination, oldPath);
        var hadOpenVault = replacingCurrent && _vault is not null;
        if (hadOpenVault)
        {
            await _gate.WaitAsync();
            try
            {
                _vault?.Dispose();
                _vault = null;
            }
            finally
            {
                _gate.Release();
            }
        }

        SntexImportResult? result = null;
        try
        {
            result = await Task.Run(() => SntexExchange.ImportVault(
                source.LocalPath,
                destination,
                keyInput,
                PlatformVaultEnvelopeProfile,
                PlatformFileTimestampObfuscation));

            var recoveryCode = result.RecoveryCode;
            var importedVault = result.Vault;
            result = null;

            // The imported vault has fresh native protection slots; old
            // platform-key, simple-mode and convenience-unlock material must not linger.
            DisposeSimpleModeSession();
            ClearSimpleModeStorageAndKey();
            VaultHeaderSession.Clear();
            PlatformServices.HeaderKeyProtector?.DeleteKeystoreKey();
            LocalAutoUnlockStore.DeleteKey();
            AppPreferences.KeystoreHeaderEnabled = false;
            AppPreferences.LocalAutoUnlockEnabled = false;
            IsKeystoreHeaderEnabled = false;
            IsLocalAutoUnlockEnabled = false;
            IsLocalAutoUnlockConfirmVisible = false;
            IsLocalAutoUnlockWarningAccepted = false;

            ResetUiFields();
            VaultPath = destination;
            if (PlatformServices.IsDesktopPlatform)
            {
                VaultLocationStore.SaveSelection(destination, DoNotPersistVaultLocation);
            }

            try
            {
                ApplyUnlockedVault(importedVault, storeSession: true, allowStartupCapture: false);
            }
            catch
            {
                _vault = null;
                importedVault.Dispose();
                throw;
            }

            RecoveryKeyText = recoveryCode;
            IsRecoveryKeyConfirmed = false;
            IsRecoveryKeyDialogVisible = true;
            Status = L.SntexImportSucceeded;
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidDataException)
        {
            SntexImportError = L.SntexImportDecryptFailed;
            RestoreVaultAfterFailedSntexImport(oldPath, hadOpenVault);
        }
        catch
        {
            SntexImportError = L.SntexImportFailed;
            RestoreVaultAfterFailedSntexImport(oldPath, hadOpenVault);
        }
        finally
        {
            result?.Dispose();
        }
    }

    private void RestoreVaultAfterFailedSntexImport(string oldPath, bool hadOpenVault)
    {
        if (_vault is not null)
        {
            return;
        }

        if (_headerKey is not null && !string.IsNullOrWhiteSpace(oldPath) && File.Exists(oldPath))
        {
            try
            {
                var restored = Vault.OpenWithHeaderKey(
                    oldPath,
                    _headerKey.AsReadOnlySpan(),
                    fileTimestampObfuscation: PlatformFileTimestampObfuscation);
                _vault = restored;
                ApplyVaultConfig(restored.Config);
                IsVaultLocked = false;
                IsOobeVisible = false;
                SyncBoundHeaderKeyProtectorVaultPath();
                RefreshKeystoreProperties();
                return;
            }
            catch
            {
                _headerKey.Dispose();
                _headerKey = null;
            }
        }

        if (hadOpenVault || !string.IsNullOrWhiteSpace(oldPath))
        {
            IsVaultLocked = !string.IsNullOrWhiteSpace(oldPath) && File.Exists(oldPath);
            SyncBoundHeaderKeyProtectorVaultPath();
            RefreshKeystoreProperties();
        }
    }

    private static string DefaultSntexExportFileName()
        => $"ShotNoTrack_{DateTime.Now:yyyyMMdd_HHmmss}.sntex";

    private async Task DiscardPendingSntexImportSourceAsync()
    {
        var source = _pendingSntexImportSource;
        _pendingSntexImportSource = null;
        if (source is null)
        {
            return;
        }

        try
        {
            await source.DisposeAsync();
        }
        catch
        {
            // Best-effort cleanup of a staged import file.
        }
    }

    private void DiscardPendingSntexImportSource()
        => _ = DiscardPendingSntexImportSourceAsync();

    private void ClearSntexExchangeState()
    {
        IsSntexExportResultVisible = false;
        SntexExportDestination = string.Empty;
        SntexExportExchangeKey = string.Empty;
        IsSntexExportKeyConfirmed = false;
        IsSntexImportDialogVisible = false;
        IsSntexImportOverwriteConfirmVisible = false;
        SntexImportSourceName = string.Empty;
        SntexImportExchangeKeyInput = string.Empty;
        SntexImportError = string.Empty;
        SntexImportOverwriteMessage = string.Empty;
        SntexError = string.Empty;
        _pendingSntexImportDestination = null;
        DiscardPendingSntexImportSource();
    }

    [RelayCommand]
    private void SetStartupMain() => SetStartupScreen(StartupScreenKind.Main);

    [RelayCommand]
    private void SetStartupCamera() => SetStartupScreen(StartupScreenKind.Camera);

    private void SetStartupScreen(StartupScreenKind screen)
    {
        AppPreferences.StartupScreen = screen;
        OnPropertyChanged(nameof(IsStartupMain));
        OnPropertyChanged(nameof(IsStartupCamera));
    }

    [RelayCommand]
    private void UseChinese() => Localization.Current.SetLanguage(AppLanguage.Chinese);

    [RelayCommand]
    private void UseEnglish() => Localization.Current.SetLanguage(AppLanguage.English);

    [RelayCommand]
    private void ShowPrivacyPolicy()
    {
        _pendingExternalUrl = Localization.Current.PrivacyPolicyUrl;
        IsExternalLinkConfirmVisible = true;
    }

    [RelayCommand]
    private void ConfirmExternalLink()
    {
        IsExternalLinkConfirmVisible = false;
        var url = _pendingExternalUrl;
        _pendingExternalUrl = null;
        if (url is null)
        {
            return;
        }

        if (PlatformServices.Browser is not { IsSupported: true } browser)
        {
            Status = L.BrowserUnavailable;
            return;
        }

        try
        {
            browser.Open(url);
            IsAboutVisible = false;
            Status = L.PrivacyPolicyOpened;
        }
        catch
        {
            Status = L.CouldNotOpenBrowser;
        }
    }

    [RelayCommand]
    private void CancelExternalLink()
    {
        IsExternalLinkConfirmVisible = false;
        _pendingExternalUrl = null;
    }

    public void OpenSecureKeyboard()
    {
        if (!SecureKeyboardEnabled)
        {
            return;
        }

        if (SecureKeyboardRows.Count == 0)
        {
            RebuildSecureKeyboard();
        }

        IsSecureKeyboardVisible = true;
    }

    public void CloseSecureKeyboard()
    {
        IsSecureKeyboardVisible = false;
    }

    /// <summary>
    /// Copies text from the system password TextBox into the pinned buffer.
    /// The framework TextBox still holds its own string while the system IME is
    /// in use; the view model and crypto layer never retain that string.
    /// </summary>
    public void ReplacePassword(ReadOnlySpan<char> text)
    {
        if (_disposed)
        {
            return;
        }

        if (text.Length > _password.Capacity)
        {
            text = text[.._password.Capacity];
        }

        _password.Set(text);
        NotifyPasswordChanged();
    }

    public void ReplaceRecoveryCodeInput(ReadOnlySpan<char> text)
    {
        if (_disposed)
        {
            return;
        }

        if (text.Length > _recoveryCodeInput.Capacity)
        {
            text = text[.._recoveryCodeInput.Capacity];
        }

        _recoveryCodeInput.Set(text);
    }

    private bool IsPasswordBlank()
    {
        foreach (var c in _password.AsReadOnlySpan())
        {
            if (!char.IsWhiteSpace(c))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsRecoveryCodeInputBlank()
    {
        foreach (var c in _recoveryCodeInput.AsReadOnlySpan())
        {
            if (!char.IsWhiteSpace(c))
            {
                return false;
            }
        }

        return true;
    }

    private void ClearPassword()
    {
        _password.Clear();
        NotifyPasswordChanged();
        PasswordFieldCleared?.Invoke();
    }

    private void ClearRecoveryCodeInput()
    {
        _recoveryCodeInput.Clear();
        RecoveryCodeFieldCleared?.Invoke();
    }

    private void NotifyPasswordChanged()
    {
        OnPropertyChanged(nameof(MaskedPassword));
        OnPropertyChanged(nameof(HasPassword));
        OnPropertyChanged(nameof(HasNoPassword));
        OnPropertyChanged(nameof(PasswordStrengthScore));
        OnPropertyChanged(nameof(PasswordStrengthValue));
        OnPropertyChanged(nameof(PasswordStrengthText));
    }

    private void AppendSecureKey(char value)
    {
        if (_password.TryAppend(value))
        {
            NotifyPasswordChanged();
        }
    }

    private void BackspaceSecureKey()
    {
        _password.Backspace();
        NotifyPasswordChanged();
    }

    private void ToggleSecureKeyboardShift()
    {
        _keyboardShift = !_keyboardShift;
        RebuildSecureKeyboard();
    }

    private void ToggleSecureKeyboardSymbols()
    {
        _keyboardSymbols = !_keyboardSymbols;
        _keyboardShift = false;
        RebuildSecureKeyboard();
    }

    private void RebuildSecureKeyboard()
    {
        SecureKeyboardRows.Clear();

        if (_keyboardSymbols)
        {
            AddSecureKeyboardRow(
                CharKey('!'), CharKey('@'), CharKey('#'), CharKey('$'), CharKey('%'),
                CharKey('^'), CharKey('&'), CharKey('*'), CharKey('('), CharKey(')'));
            AddSecureKeyboardRow(
                CharKey('-'), CharKey('_'), CharKey('='), CharKey('+'), CharKey('['),
                CharKey(']'), CharKey('{'), CharKey('}'), CharKey('/'), CharKey('\\'));
            AddSecureKeyboardRow(
                CharKey(';'), CharKey(':'), CharKey('\''), CharKey('"'), CharKey('<'),
                CharKey('>'), CharKey(','), CharKey('.'), CharKey('?'), BackspaceKey());
            AddSecureKeyboardRow(
                CharKey('~'),
                CharKey('`'),
                CharKey('|'),
                new SecureKeyboardKey(L.SecureKeyboardSpace, () => AppendSecureKey(' ')),
                new SecureKeyboardKey(L.SecureKeyboardLetters, ToggleSecureKeyboardSymbols),
                new SecureKeyboardKey(L.SecureKeyboardClear, ClearPassword),
                new SecureKeyboardKey(L.SecureKeyboardClose, CloseSecureKeyboard));
            return;
        }

        AddSecureKeyboardRow(
            CharKey('1'), CharKey('2'), CharKey('3'), CharKey('4'), CharKey('5'),
            CharKey('6'), CharKey('7'), CharKey('8'), CharKey('9'), CharKey('0'));
        AddSecureKeyboardRow(
            LetterKey('q'), LetterKey('w'), LetterKey('e'), LetterKey('r'), LetterKey('t'),
            LetterKey('y'), LetterKey('u'), LetterKey('i'), LetterKey('o'), LetterKey('p'));
        AddSecureKeyboardRow(
            LetterKey('a'), LetterKey('s'), LetterKey('d'), LetterKey('f'), LetterKey('g'),
            LetterKey('h'), LetterKey('j'), LetterKey('k'), LetterKey('l'), BackspaceKey());
        AddSecureKeyboardRow(
            new SecureKeyboardKey("⇧", ToggleSecureKeyboardShift),
            LetterKey('z'), LetterKey('x'), LetterKey('c'), LetterKey('v'),
            LetterKey('b'), LetterKey('n'), LetterKey('m'),
            CharKey('!'), CharKey('?'));
        AddSecureKeyboardRow(
            new SecureKeyboardKey(L.SecureKeyboardSymbols, ToggleSecureKeyboardSymbols),
            new SecureKeyboardKey(L.SecureKeyboardSpace, () => AppendSecureKey(' ')),
            CharKey('.'), CharKey('_'), CharKey('-'), CharKey('@'), CharKey('#'), CharKey(','),
            new SecureKeyboardKey(L.SecureKeyboardClear, ClearPassword),
            new SecureKeyboardKey(L.SecureKeyboardClose, CloseSecureKeyboard));
    }

    private void AddSecureKeyboardRow(params SecureKeyboardKey[] keys)
    {
        var row = new SecureKeyboardRow();
        foreach (var key in keys)
        {
            row.Keys.Add(key);
        }

        SecureKeyboardRows.Add(row);
    }

    private SecureKeyboardKey CharKey(char value)
        => new(value.ToString(), () => AppendSecureKey(value));

    private SecureKeyboardKey LetterKey(char lower)
    {
        var value = _keyboardShift ? char.ToUpperInvariant(lower) : lower;
        return new SecureKeyboardKey(value.ToString(), () => AppendSecureKey(value));
    }

    private SecureKeyboardKey BackspaceKey() => new("⌫", BackspaceSecureKey);

    private static int EvaluatePasswordStrength(ReadOnlySpan<char> password)
    {
        if (password.IsEmpty)
        {
            return 0;
        }

        if (password.Length < 6)
        {
            return 1;
        }

        var hasLower = false;
        var hasUpper = false;
        var hasDigit = false;
        var hasOther = false;
        foreach (var c in password)
        {
            if (char.IsLower(c))
            {
                hasLower = true;
            }
            else if (char.IsUpper(c))
            {
                hasUpper = true;
            }
            else if (char.IsDigit(c))
            {
                hasDigit = true;
            }
            else
            {
                hasOther = true;
            }
        }

        var classes = (hasLower ? 1 : 0) + (hasUpper ? 1 : 0) + (hasDigit ? 1 : 0) + (hasOther ? 1 : 0);
        if (password.Length >= 14 && classes >= 3)
        {
            return 4;
        }

        if (password.Length >= 10 && classes >= 2)
        {
            return 3;
        }

        return 2;
    }

    /// <summary>
    /// Danger Mode wipe: erase all sensitive UI state. The unlocked session lives
    /// in the child base-operations Activity, if one is open.
    /// </summary>
    private void ClearSensitiveUi()
    {
        RevokeDangerGraceSession();
        ResetUiFields();
    }

    /// <summary>
    /// Reset visible inputs and transient UI state so the main Activity is clean
    /// before jumping to the child Activity and when the child returns.
    /// </summary>
    private void ResetUiFields()
    {
        RevokeDangerGraceSession();
        DisposeSimpleModeSession();
        _isSimpleModeInitializing = false;
        _isSimpleModeReady = false;
        _isSimpleModeActive = false;
        _pendingSimpleModeCreate = false;
        _pendingSimpleDeleteSlotIndex = -1;
        IsSimpleDeleteConfirmVisible = false;
        IsSimpleAddAlbumDialogVisible = false;
        IsSimpleAddAlbumNewVisible = false;
        SimpleAddAlbumMessage = string.Empty;
        ClearSimpleAddAlbumFields();
        IsSimpleResetAlbumDialogVisible = false;
        SimpleResetAlbumMessage = string.Empty;
        IsSimpleResetAcknowledged = false;
        SimpleResetAlbumChoiceIndex = -1;
        _simpleResetAlbumChoices.Clear();
        _simpleResetTargetBaseIndices.Clear();
        ClearSimpleResetFields();
        _isSimpleModeSelected = false;
        _selectedSimplePresetIndex = 0;
        SetMlKem1024Selected(false);
        SetArgon2Hardened(false);
        OnPropertyChanged(nameof(IsSimpleModeSelected));
        OnPropertyChanged(nameof(IsAdvancedModeSelected));
        OnPropertyChanged(nameof(IsSimplePresetLight));
        OnPropertyChanged(nameof(IsSimplePresetStandard));
        OnPropertyChanged(nameof(IsSimplePresetLarge));
        OnPropertyChanged(nameof(OobePasswordPageTitle));
        OnPropertyChanged(nameof(OobePasswordPageHint));
        OnPropertyChanged(nameof(OobePasswordFieldLabel));
        EnableSimpleAdditionalAlbum1 = false;
        EnableSimpleAdditionalAlbum2 = false;
        ClearSimpleAdditionalPasswords();
        OnPropertyChanged(nameof(IsSimpleCreateConfirm));
            OnPropertyChanged(nameof(IsAdvancedCreateConfirm));
        OnPropertyChanged(nameof(IsSimpleModeActive));
        OnPropertyChanged(nameof(IsSimpleModeReady));
        OnPropertyChanged(nameof(IsSimpleModeInitializing));
        OnPropertyChanged(nameof(IsStandardVaultPageVisible));
        OnPropertyChanged(nameof(ShowStandardStatusBanner));
        OnPropertyChanged(nameof(IsSimpleBufferUnavailable));
        OnPropertyChanged(nameof(IsSimpleBufferLoading));
        OnPropertyChanged(nameof(HasSimpleBufferReminder));
        OnPropertyChanged(nameof(IsSimpleBufferFull));
        IsSecureKeyboardVisible = false;
        ClearPassword();
        ClearRecoveryCodeInput();
        SlotIndexText = string.Empty;
        BaseCountText = string.Empty;
        SlotsPerBaseText = string.Empty;
        SlotSizeKibText = string.Empty;
        SelectedBaseIndex = -1;
        Status = string.Empty;

        IsAboutVisible = false;
        IsSettingsVisible = false;
        IsCreateConfirmVisible = false;
        IsCreateRangeWarningVisible = false;
        IsActivateConfirmVisible = false;
        ActivateConfirmMessage = string.Empty;
        _pendingActivateBaseIndex = null;
        ResetScreenshotProtectionChallengeUi();
        RecoveryKeyText = string.Empty;
        IsRecoveryKeyConfirmed = false;
        IsRecoveryKeyDialogVisible = false;
        IsExternalLinkConfirmVisible = false;
        IsLocalAutoUnlockConfirmVisible = false;
        IsLocalAutoUnlockWarningAccepted = false;
        ClearSntexExchangeState();
        _pendingCreateConfig = null;
        _pendingExternalUrl = null;
    }

    private void OnBaseOperationsClosed()
    {
        Dispatcher.UIThread.Post(ReloadVaultAfterBaseOperationsClosed);
    }

    private void ReloadVaultAfterBaseOperationsClosed()
    {
        if (_disposed)
        {
            return;
        }

        PlatformServices.ScreenOffMaintenanceHandler = _screenOffMaintenanceHandler;
        DisposeSimpleModeSession();
        _vault?.Dispose();
        _vault = null;
        ResetUiFields();

        if (_headerKey is not null)
        {
            try
            {
                var vault = Vault.OpenWithHeaderKey(
                    VaultPath,
                    _headerKey.AsReadOnlySpan(),
                    fileTimestampObfuscation: PlatformFileTimestampObfuscation);
                ApplyUnlockedVault(vault, storeSession: false, allowStartupCapture: false);
                RevokeDangerGraceSession();
                return;
            }
            catch
            {
                Status = L.CouldNotOpenExistingVault;
            }
        }

        // Do not keep the in-memory header key alive after transitioning to the
        // locked state; recovery/Keystore auth must be repeated to unlock again.
        _headerKey?.Dispose();
        _headerKey = null;
        SyncBoundHeaderKeyProtectorVaultPath();
        IsVaultLocked = true;
        RefreshKeystoreProperties();
    }

    public async Task ApplyScreenOffMaintenanceAsync()
    {
        if (IsSimpleModeActive)
        {
            IsSimpleAddAlbumDialogVisible = false;
            IsSimpleAddAlbumNewVisible = false;
            SimpleAddAlbumMessage = string.Empty;
            ClearSimpleAddAlbumFields();
            DisposeSimpleModeSession();
            IsSimpleModeInitializing = false;
            IsSimpleModeReady = false;
        }

        if (_disposed || _vault is null ||
            (!AutoCoverTrafficOnScreenOff && !FlipMtimeOnScreenOff))
        {
            return;
        }

        RevokeDangerGraceSession();
        try
        {
            await _gate.WaitAsync();
            try
            {
                if (_disposed || _vault is null)
                {
                    return;
                }

                var vault = _vault;
                var coverTraffic = AutoCoverTrafficOnScreenOff;
                var flipMtime = FlipMtimeOnScreenOff;
                if (!coverTraffic && !flipMtime)
                {
                    return;
                }

                await Task.Run(() =>
                {
                    if (coverTraffic)
                    {
                        vault.ApplyCoverTraffic();
                    }

                    if (flipMtime)
                    {
                        vault.FlipMtimeObfuscationFlag();
                    }
                });
            }
            finally
            {
                _gate.Release();
            }
        }
        catch
        {
            // Screen-off maintenance is best-effort and must never crash the app.
        }
        finally
        {
            RevokeDangerGraceSession();
        }
    }

    private void OnLocalizationChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Keep the visible status line consistent with the newly selected language.
        Status = Localization.Current.StatusReady;
        OnPropertyChanged(nameof(PasswordStrengthText));
        OnPropertyChanged(nameof(KeystoreToggleButtonText));
        OnPropertyChanged(nameof(KeystoreStatusText));
        OnPropertyChanged(nameof(LocalAutoUnlockToggleButtonText));
        OnPropertyChanged(nameof(LocalAutoUnlockStatusText));
        OnPropertyChanged(nameof(VaultLayoutToggleButtonText));
        OnPropertyChanged(nameof(ScreenshotProtectionStatusText));
        OnPropertyChanged(nameof(ScreenshotProtectionToggleButtonText));
        OnPropertyChanged(nameof(ScreenshotProtectionChallengeProgressText));
        OnPropertyChanged(nameof(OobeStepProgressText));
        OnPropertyChanged(nameof(OobePasswordPageTitle));
        OnPropertyChanged(nameof(OobePasswordPageHint));
        OnPropertyChanged(nameof(OobePasswordFieldLabel));
        OnPropertyChanged(nameof(KemModeSummary));
        OnPropertyChanged(nameof(Argon2Summary));
        OnPropertyChanged(nameof(IsSimpleModeAvailable));
        OnPropertyChanged(nameof(IsSimpleModeUnavailable));
        OnPropertyChanged(nameof(SimpleBufferUsageText));
        OnPropertyChanged(nameof(SimpleBufferReminderText));
        OnPropertyChanged(nameof(HasSimpleBufferReminder));
        if (IsScreenshotProtectionChallengeLocked)
        {
            UpdateScreenshotProtectionChallengeLockoutMessage(
                _screenshotProtectionChallengeLockoutUntil - DateTimeOffset.UtcNow);
        }

        RebuildSecureKeyboard();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _pendingOobeKeystoreEnable = false;
        if (IsDangerModeEnabled)
        {
            VaultHeaderSession.Clear();
        }

        DangerModeState.IsEnabled = false;
        Localization.Current.PropertyChanged -= OnLocalizationChanged;
        BaseOperationsEvents.Closed -= OnBaseOperationsClosed;
        if (ReferenceEquals(PlatformServices.ScreenOffMaintenanceHandler, _screenOffMaintenanceHandler))
        {
            PlatformServices.ScreenOffMaintenanceHandler = null;
        }

        DisposeSimpleModeSession();
        _vault?.Dispose();
        _vault = null;
        _headerKey?.Dispose();
        _headerKey = null;
        _password.Dispose();
        _simpleAdditionalPassword1.Dispose();
        _simpleAdditionalPassword2.Dispose();
        _simpleAddAlbumPassword.Dispose();
        _simpleAddAlbumConfirmPassword.Dispose();
        _recoveryCodeInput.Dispose();
        RecoveryKeyText = string.Empty;
        SntexExportExchangeKey = string.Empty;
        SntexImportExchangeKeyInput = string.Empty;
        DiscardPendingSntexImportSource();
        StopScreenshotProtectionChallengeLockoutTimer();
        if (_screenshotProtectionChallengeLockoutTimer is not null)
        {
            _screenshotProtectionChallengeLockoutTimer.Tick -= OnScreenshotProtectionChallengeLockoutTick;
            _screenshotProtectionChallengeLockoutTimer = null;
        }

        ScreenshotProtectionChallengeLockoutMessage = string.Empty;
        _gate.Dispose();
    }
}
