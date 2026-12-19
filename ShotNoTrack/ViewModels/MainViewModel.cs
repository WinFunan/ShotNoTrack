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

public partial class MainViewModel : ViewModelBase
{
    private const int MinStartupBaseCount = 8;
    private const int MaxStartupBaseCount = 20;
    private const int MinStartupSlotSizeKib = 512;
    private const int MaxStartupSlotSizeKib = 4096;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private Vault? _vault;
    private byte[]? _headerKey;
    private bool _disposed;
    private bool _startupCaptureAttempted;
    private bool _keyboardShift;
    private bool _keyboardSymbols;
    private string? _pendingExternalUrl;
    private VaultConfig? _pendingCreateConfig;
    private Func<Task>? _screenOffMaintenanceHandler;

    public string VaultPath { get; }

    public Localization L => Localization.Current;

    public ObservableCollection<string> Bases { get; } = new();

    [ObservableProperty]
    private string _status = Localization.Current.StatusReady;

    [ObservableProperty]
    private string _password = string.Empty;

    partial void OnPasswordChanged(string value)
    {
        OnPropertyChanged(nameof(MaskedPassword));
        OnPropertyChanged(nameof(HasPassword));
        OnPropertyChanged(nameof(HasNoPassword));
        OnPropertyChanged(nameof(PasswordStrengthScore));
        OnPropertyChanged(nameof(PasswordStrengthValue));
        OnPropertyChanged(nameof(PasswordStrengthText));
    }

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
        if (!value)
        {
            IsSecureKeyboardVisible = false;
        }
    }

    [ObservableProperty]
    private bool _isSecureKeyboardVisible;

    public bool UseSystemPasswordBox => !SecureKeyboardEnabled;

    public string MaskedPassword => new('*', Password.Length);

    public bool HasPassword => Password.Length > 0;

    public bool HasNoPassword => Password.Length == 0;

    public int PasswordStrengthScore => EvaluatePasswordStrength(Password);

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
    private int _selectedBaseIndex;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isDangerModeEnabled;

    partial void OnIsDangerModeEnabledChanged(bool value)
    {
        DangerModeState.IsEnabled = value;
        if (value)
        {
            VaultHeaderSession.Clear();
        }
    }

    [ObservableProperty]
    private bool _isDangerEnhancedStressEnabled = AppPreferences.DangerEnhancedStressEnabled;

    partial void OnIsDangerEnhancedStressEnabledChanged(bool value)
    {
        AppPreferences.DangerEnhancedStressEnabled = value;
        RevokeDangerGraceSession();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMainVisible))]
    private bool _isOobeVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMainVisible))]
    private bool _isVaultLocked;

    [ObservableProperty]
    private string _recoveryCodeInput = string.Empty;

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
    private bool _isExternalLinkConfirmVisible;

    public bool IsMainVisible => !IsOobeVisible && !IsVaultLocked;

    public bool IsStartupMain => AppPreferences.StartupScreen == StartupScreenKind.Main;

    public bool IsStartupCamera => AppPreferences.StartupScreen == StartupScreenKind.Camera;

    public bool IsKeystoreHeaderAvailable => PlatformServices.HeaderKeyProtector is { IsAvailable: true };

    public bool CanRetryKeystoreUnlock =>
        IsVaultLocked &&
        IsKeystoreHeaderEnabled &&
        PlatformServices.HeaderKeyProtector is { IsAvailable: true, HasKeystoreKey: true };

    public string KeystoreToggleButtonText =>
        IsKeystoreHeaderEnabled ? L.KeystoreDisableButton : L.KeystoreEnableButton;

    public string KeystoreStatusText =>
        IsKeystoreHeaderEnabled ? L.KeystoreStatusEnabled : L.KeystoreStatusDisabled;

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

        try
        {
            VaultPath = VaultPaths.DefaultVaultPath;
        }
        catch (Exception ex)
        {
            VaultPath = string.Empty;
            Status = L.VaultPathUnavailable(ex.Message);
        }

        // First-run onboarding: show OOBE only when there is no vault file yet.
        // Existing vaults start locked: the header key must be recovered through
        // Android Keystore authentication (opt-in via Settings) or the external
        // recovery key before the main UI is revealed.
        var vaultExists = !string.IsNullOrEmpty(VaultPath) && File.Exists(VaultPath);
        IsOobeVisible = !string.IsNullOrEmpty(VaultPath) && !vaultExists;
        IsVaultLocked = vaultExists;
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

        if (VaultHeaderSession.TryGet(VaultPath, out var cachedHeaderKey))
        {
            bool opened;
            try
            {
                opened = OpenVaultWithHeaderKey(cachedHeaderKey, storeSession: false);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(cachedHeaderKey);
            }

            if (opened)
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

        var localKey = LocalAutoUnlockStore.TryReadKey();
        if (localKey is null)
        {
            AppPreferences.LocalAutoUnlockEnabled = false;
            IsLocalAutoUnlockEnabled = false;
            RefreshLocalAutoUnlockProperties();
            Status = L.RecoveryUnlockPrompt;
            return false;
        }

        try
        {
            if (!Vault.TryUnwrapAutoUnlockHeaderKey(VaultPath, localKey, out var headerKey))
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
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(localKey);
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
        _vault?.Dispose();
        _vault = vault;

        if (_headerKey is not null)
        {
            CryptographicOperations.ZeroMemory(_headerKey);
        }

        _headerKey = vault.GetHeaderKeyCopy();
        if (storeSession && !IsDangerModeEnabled)
        {
            VaultHeaderSession.Store(VaultPath, _headerKey);
        }

        ApplyVaultConfig(vault.Config);
        IsVaultLocked = false;
        IsOobeVisible = false;
        Status = L.ExistingVaultOpened(
            vault.Config.BaseCount,
            vault.Config.SlotsPerBase,
            vault.Config.SlotBodySize / 1024);
        RefreshKeystoreProperties();

        if (allowStartupCapture)
        {
            ScheduleStartupCameraIfNeeded();
        }
    }

    private bool OpenVaultWithHeaderKey(byte[] headerKey, bool storeSession)
    {
        if (string.IsNullOrEmpty(VaultPath))
        {
            return false;
        }

        try
        {
            var vault = Vault.OpenWithHeaderKey(VaultPath, headerKey);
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
        catch (Exception ex)
        {
            VaultHeaderSession.Clear();
            Status = L.CouldNotOpenExistingVault(ex.Message);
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
        OnPropertyChanged(nameof(CanRetryKeystoreUnlock));
        OnPropertyChanged(nameof(KeystoreToggleButtonText));
        OnPropertyChanged(nameof(KeystoreStatusText));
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
            var parsed = new VaultConfig(
                baseCount,
                slotsPerBase,
                checked(slotSizeKib * 1024));
            parsed.Validate();
            config = parsed;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or OverflowException)
        {
            Status = L.InvalidVaultLayout(ex.Message);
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

        if (string.IsNullOrWhiteSpace(RecoveryCodeInput))
        {
            Status = L.RecoveryCodeRequired;
            return;
        }

        IsBusy = true;
        try
        {
            var code = RecoveryCodeInput.Trim();
            var vault = await Task.Run(() => Vault.Open(VaultPath, code));
            RecoveryCodeInput = string.Empty;
            ApplyUnlockedVault(vault, storeSession: true);
        }
        catch (Exception ex)
        {
            Status = L.RecoveryUnlockFailed(ex.Message);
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
            var blob = Vault.ReadKeystoreWrap(VaultPath);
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

                OpenVaultWithHeaderKey(headerKey, storeSession: true);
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
        catch (Exception ex)
        {
            Status = L.KeystoreUnlockFailedFallback(ex.Message);
        }
        finally
        {
            IsBusy = false;
            RefreshKeystoreProperties();
            RevokeDangerGraceSession();
        }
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

                var headerKey = _vault.GetHeaderKeyCopy();
                byte[] wrapped;
                try
                {
                    wrapped = await protector.WrapHeaderKeyAsync(headerKey);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(headerKey);
                }

                if (wrapped.Length != VaultLayout.EnvelopeKeystoreWrapSize)
                {
                    throw new CryptographicException("Unexpected Keystore wrap length.");
                }

                _vault.SetKeystoreWrap(wrapped);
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
                AppPreferences.KeystoreHeaderEnabled = false;
                VaultHeaderSession.Clear();
                IsKeystoreHeaderEnabled = false;
                Status = L.KeystoreDisabled;
            }
        }
        catch (Exception ex)
        {
            Status = L.KeystoreToggleFailed(ex.Message);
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
            catch (Exception ex)
            {
                Status = L.LocalAutoUnlockToggleFailed(ex.Message);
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

        byte[]? localKey = null;
        try
        {
            PlatformServices.HeaderKeyProtector?.DeleteKeystoreKey();
            localKey = LocalAutoUnlockStore.CreateAndSaveKey();
            _vault.SetAutoUnlockWrap(localKey);
            AppPreferences.LocalAutoUnlockEnabled = true;
            IsLocalAutoUnlockEnabled = true;
            VaultHeaderSession.Clear();
            Status = L.LocalAutoUnlockEnabledStatus;
        }
        catch (Exception ex)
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

            Status = L.LocalAutoUnlockToggleFailed(ex.Message);
        }
        finally
        {
            if (localKey is not null)
            {
                CryptographicOperations.ZeroMemory(localKey);
            }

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

        if (string.IsNullOrWhiteSpace(Password))
        {
            Status = L.PasswordForBase00First;
            return;
        }

        if (!TryReadConfigFromText(out var config))
        {
            return;
        }

        _pendingCreateConfig = config;
        CreateConfirmSummary = L.CreateConfirmSummary(
            config.BaseCount,
            config.SlotsPerBase,
            config.SlotBodySize / 1024);
        CreateConfirmSize = L.CreateConfirmSize(L.FormatByteSize(config.TotalSize), config.TotalSize);
        IsCreateConfirmVisible = true;
    }

    [RelayCommand]
    private void CancelCreateVault()
    {
        _pendingCreateConfig = null;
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

        _pendingCreateConfig = null;
        IsCreateConfirmVisible = false;
        IsBusy = true;
        try
        {
            await _gate.WaitAsync();
            try
            {
                _vault?.Dispose();
                _vault = null;

                var password = Password;
                var vault = await Task.Run(() => Vault.Create(VaultPath, password, 0, config));
                _vault = vault;
                if (_headerKey is not null)
                {
                    CryptographicOperations.ZeroMemory(_headerKey);
                }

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

                _headerKey = vault.GetHeaderKeyCopy();
                if (IsDangerModeEnabled)
                {
                    VaultHeaderSession.Clear();
                }
                else
                {
                    VaultHeaderSession.Store(VaultPath, _headerKey);
                }

                ApplyVaultConfig(vault.Config);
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
        catch (Exception ex)
        {
            Status = L.CreateFailed(ex.Message);
        }
        finally
        {
            IsBusy = false;
            RevokeDangerGraceSession();
        }
    }

    [RelayCommand]
    private async Task ActivateBaseAsync()
    {
        if (IsBusy || _vault is null)
        {
            Status = L.CreateOrOpenVaultFirst;
            return;
        }

        if (string.IsNullOrWhiteSpace(Password))
        {
            Status = L.EnterPasswordForThisBase;
            return;
        }

        if (!HasValidSelectedBase(_vault.Config.BaseCount, out var baseIndex))
        {
            return;
        }

        IsBusy = true;
        try
        {
            await _gate.WaitAsync();
            try
            {
                var password = Password;
                await Task.Run(() => _vault.ActivateBase(baseIndex, password));
                Status = L.BaseRekeyed(baseIndex);
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception ex)
        {
            Status = L.ActivationFailed(ex.Message);
        }
        finally
        {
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

        if (string.IsNullOrWhiteSpace(Password))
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
                var password = Password;
                var session = await Task.Run(() => vault.UnlockBase(baseIndex, password));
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
            catch (Exception ex)
            {
                context.Dispose();
                ReloadVaultAfterBaseOperationsClosed();
                Status = L.CouldNotOpenBaseOperations(ex.Message);
            }
        }
        catch (InvalidPasswordException)
        {
            Status = L.WrongPasswordOrUnactivated;
        }
        catch (Exception ex)
        {
            Status = L.UnlockFailed(ex.Message);
        }
        finally
        {
            IsBusy = false;
            RevokeDangerGraceSession();
        }
    }

    [RelayCommand]
    private async Task CapturePhotoAsync()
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

        var initialBaseIndex = Math.Clamp(SelectedBaseIndex, 0, vault.Config.BaseCount - 1);
        var initialSlotIndex = int.TryParse(SlotIndexText, out var parsedSlotIndex) &&
            parsedSlotIndex >= 0 &&
            parsedSlotIndex < vault.Config.SlotsPerBase
            ? parsedSlotIndex
            : 0;
        var options = new CameraCaptureOptions(
            vault.Config.BaseCount,
            vault.Config.SlotsPerBase,
            initialBaseIndex,
            initialSlotIndex);

        IsBusy = true;
        var captureFlowStarted = false;
        byte[]? photo = null;
        try
        {
            captureFlowStarted = true;
            var result = await camera.CaptureAsync(options);
            photo = result?.Jpeg;
            if (result is null || photo is null || photo.Length == 0)
            {
                Status = L.PhotoCaptureCancelled;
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

            if (photo.Length > vault.Config.SlotBodySize)
            {
                Status = L.PhotoTooLarge(photo.Length, vault.Config.SlotBodySize);
                return;
            }

            var baseIndex = result.BaseIndex;
            var slotIndex = result.SlotIndex;
            await _gate.WaitAsync();
            try
            {
                var bytes = photo;
                await Task.Run(() => vault.SaveSlot(baseIndex, slotIndex, bytes, SlotMediaType.Photo));
                SelectedBaseIndex = baseIndex;
                SlotIndexText = slotIndex.ToString();
                Status = L.PhotoCaptured(bytes.Length, baseIndex, slotIndex);
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception ex)
        {
            Status = L.CaptureFailed(ex.Message);
        }
        finally
        {
            if (photo is not null)
            {
                CryptographicOperations.ZeroMemory(photo);
            }

            if (captureFlowStarted && IsDangerModeEnabled)
            {
                ClearSensitiveUi();
            }

            IsBusy = false;
            RevokeDangerGraceSession();
        }
    }

    [RelayCommand]
    private void CompleteOobe()
    {
        if (!IsPrivacyPolicyAccepted)
        {
            return;
        }

        IsOobeVisible = false;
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
        IsSettingsVisible = true;
    }

    [RelayCommand]
    private void CloseSettings() => IsSettingsVisible = false;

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
        catch (Exception ex)
        {
            Status = L.CouldNotOpenBrowser(ex.Message);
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

    private void AppendSecureKey(string value)
    {
        Password += value;
    }

    private void BackspaceSecureKey()
    {
        if (Password.Length > 0)
        {
            Password = Password[..^1];
        }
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
                CharKey("!"), CharKey("@"), CharKey("#"), CharKey("$"), CharKey("%"),
                CharKey("^"), CharKey("&"), CharKey("*"), CharKey("("), CharKey(")"));
            AddSecureKeyboardRow(
                CharKey("-"), CharKey("_"), CharKey("="), CharKey("+"), CharKey("["),
                CharKey("]"), CharKey("{"), CharKey("}"), CharKey("/"), CharKey("\\"));
            AddSecureKeyboardRow(
                CharKey(";"), CharKey(":"), CharKey("'"), CharKey("\""), CharKey("<"),
                CharKey(">"), CharKey(","), CharKey("."), CharKey("?"), BackspaceKey());
            AddSecureKeyboardRow(
                CharKey("~"),
                CharKey("`"),
                CharKey("|"),
                new SecureKeyboardKey(L.SecureKeyboardSpace, () => AppendSecureKey(" ")),
                new SecureKeyboardKey(L.SecureKeyboardLetters, ToggleSecureKeyboardSymbols),
                new SecureKeyboardKey(L.SecureKeyboardClear, () => Password = string.Empty),
                new SecureKeyboardKey(L.SecureKeyboardClose, CloseSecureKeyboard));
            return;
        }

        AddSecureKeyboardRow(
            CharKey("1"), CharKey("2"), CharKey("3"), CharKey("4"), CharKey("5"),
            CharKey("6"), CharKey("7"), CharKey("8"), CharKey("9"), CharKey("0"));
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
            CharKey("!"), CharKey("?"));
        AddSecureKeyboardRow(
            new SecureKeyboardKey(L.SecureKeyboardSymbols, ToggleSecureKeyboardSymbols),
            new SecureKeyboardKey(L.SecureKeyboardSpace, () => AppendSecureKey(" ")),
            CharKey("."), CharKey("_"), CharKey("-"), CharKey("@"), CharKey("#"), CharKey(","),
            new SecureKeyboardKey(L.SecureKeyboardClear, () => Password = string.Empty),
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

    private SecureKeyboardKey CharKey(string value) => new(value, () => AppendSecureKey(value));

    private SecureKeyboardKey LetterKey(char lower)
    {
        var value = _keyboardShift
            ? char.ToUpperInvariant(lower).ToString()
            : lower.ToString();
        return new SecureKeyboardKey(value, () => AppendSecureKey(value));
    }

    private SecureKeyboardKey BackspaceKey() => new("⌫", BackspaceSecureKey);

    private static int EvaluatePasswordStrength(string password)
    {
        if (string.IsNullOrEmpty(password))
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
        IsSecureKeyboardVisible = false;
        Password = string.Empty;
        SlotIndexText = string.Empty;
        BaseCountText = string.Empty;
        SlotsPerBaseText = string.Empty;
        SlotSizeKibText = string.Empty;
        SelectedBaseIndex = -1;
        Status = string.Empty;

        IsAboutVisible = false;
        IsSettingsVisible = false;
        IsCreateConfirmVisible = false;
        IsExternalLinkConfirmVisible = false;
        IsLocalAutoUnlockConfirmVisible = false;
        IsLocalAutoUnlockWarningAccepted = false;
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
        _vault?.Dispose();
        _vault = null;
        ResetUiFields();

        if (_headerKey is not null)
        {
            try
            {
                var vault = Vault.OpenWithHeaderKey(VaultPath, _headerKey);
                ApplyUnlockedVault(vault, storeSession: false, allowStartupCapture: false);
                RevokeDangerGraceSession();
                return;
            }
            catch (Exception ex)
            {
                Status = L.CouldNotOpenExistingVault(ex.Message);
            }
        }

        IsVaultLocked = true;
        RefreshKeystoreProperties();
    }

    public async Task ApplyScreenOffMaintenanceAsync()
    {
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
        RebuildSecureKeyboard();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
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

        _vault?.Dispose();
        if (_headerKey is not null)
        {
            CryptographicOperations.ZeroMemory(_headerKey);
            _headerKey = null;
        }

        _gate.Dispose();
    }
}
