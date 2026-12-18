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
    private VaultSession? _session;
    private bool _disposed;
    private bool _startupCaptureAttempted;
    private string? _pendingExternalUrl;
    private VaultConfig? _pendingCreateConfig;

    public string VaultPath { get; }

    public Localization L => Localization.Current;

    public ObservableCollection<string> Bases { get; } = new();
    public ObservableCollection<string> Slots { get; } = new();

    [ObservableProperty]
    private string _status = Localization.Current.StatusReady;

    [ObservableProperty]
    private string _details = string.Empty;

    [ObservableProperty]
    private string _password = string.Empty;

    [ObservableProperty]
    private string _slotIndexText = "0";

    [ObservableProperty]
    private string _baseCountText = VaultLayout.DefaultBaseCount.ToString();

    [ObservableProperty]
    private string _slotsPerBaseText = VaultLayout.DefaultSlotsPerBase.ToString();

    [ObservableProperty]
    private string _slotSizeKibText = (VaultLayout.DefaultSlotBodySize / 1024).ToString();

    [ObservableProperty]
    private string _payload = "Hello from Shot No Track";

    [ObservableProperty]
    private int _selectedBaseIndex;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isDangerModeEnabled;

    partial void OnIsDangerModeEnabledChanged(bool value)
    {
        DangerModeState.IsEnabled = value;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMainVisible))]
    private bool _isOobeVisible;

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

    public bool IsMainVisible => !IsOobeVisible;

    public bool IsStartupMain => AppPreferences.StartupScreen == StartupScreenKind.Main;

    public bool IsStartupCamera => AppPreferences.StartupScreen == StartupScreenKind.Camera;

    public MainViewModel()
    {
        // Danger Mode is intentionally ephemeral: every fresh app start begins with it off.
        DangerModeState.IsEnabled = false;
        Localization.Current.PropertyChanged += OnLocalizationChanged;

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
        IsOobeVisible = !string.IsNullOrEmpty(VaultPath) && !File.Exists(VaultPath);

        // New-vault defaults fluctuate so the layout does not look like a fixed fingerprint.
        var defaultBaseCount = RandomNumberGenerator.GetInt32(MinStartupBaseCount, MaxStartupBaseCount + 1);
        BaseCountText = defaultBaseCount.ToString();
        SlotsPerBaseText = VaultLayout.DefaultSlotsPerBase.ToString();
        SlotSizeKibText = RandomNumberGenerator.GetInt32(MinStartupSlotSizeKib, MaxStartupSlotSizeKib + 1).ToString();
        RebuildBases(defaultBaseCount);
        TryOpenExisting();

        if (!IsOobeVisible && _vault is not null && AppPreferences.StartupScreen == StartupScreenKind.Camera)
        {
            // PlatformServices.Camera is wired by MainActivity just after base.OnCreate;
            // posting lets the Android startup sequence finish first.
            Dispatcher.UIThread.Post(() => _ = TryStartupCaptureAsync());
        }
    }

    private async Task TryStartupCaptureAsync()
    {
        if (_startupCaptureAttempted)
        {
            return;
        }

        _startupCaptureAttempted = true;

        if (IsOobeVisible || _vault is null || PlatformServices.Camera is not { IsSupported: true })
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
        Slots.Clear();
        Details = string.Empty;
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

    private void TryOpenExisting()
    {
        if (string.IsNullOrEmpty(VaultPath))
        {
            return;
        }

        if (!File.Exists(VaultPath))
        {
            Status = L.NoVaultYet;
            return;
        }

        try
        {
            _vault = Vault.Open(VaultPath);
            ApplyVaultConfig(_vault.Config);
            Status = L.ExistingVaultOpened(
                _vault.Config.BaseCount,
                _vault.Config.SlotsPerBase,
                _vault.Config.SlotBodySize / 1024);
        }
        catch (Exception ex)
        {
            Status = L.CouldNotOpenExistingVault(ex.Message);
        }
    }

    [RelayCommand]
    private void CreateVault()
    {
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
                _session?.Dispose();
                _session = null;
                _vault?.Dispose();
                _vault = null;

                var password = Password;
                var vault = await Task.Run(() => Vault.Create(VaultPath, password, 0, config));
                _vault = vault;
                ApplyVaultConfig(vault.Config);
                IsOobeVisible = false;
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
                _session?.Dispose();
                _session = null;
                Slots.Clear();
                Details = string.Empty;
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
            await _gate.WaitAsync();
            try
            {
                var password = Password;
                var session = await Task.Run(() => _vault.UnlockBase(baseIndex, password));
                IReadOnlyList<SlotInfo> found;
                try
                {
                    found = await Task.Run(session.ScanSlots);
                }
                catch
                {
                    session.Dispose();
                    throw;
                }

                _session?.Dispose();
                _session = session;
                Slots.Clear();
                foreach (var slot in found)
                {
                    Slots.Add(L.SlotListItem(slot.Index, slot.Type, slot.Length));
                }

                Details = string.Empty;
                Status = found.Count == 0
                    ? L.BaseUnlockedNoSlots(baseIndex)
                    : L.BaseUnlocked(baseIndex, found.Count);
            }
            finally
            {
                _gate.Release();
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
        }
    }

    [RelayCommand]
    private async Task WriteSlotAsync()
    {
        var vault = _vault;
        if (IsBusy || vault is null)
        {
            Status = L.CreateOrOpenVaultFirst;
            return;
        }

        if (!HasValidSelectedBase(vault.Config.BaseCount, out var baseIndex))
        {
            return;
        }

        if (!int.TryParse(SlotIndexText, out var slotIndex) ||
            slotIndex < 0 ||
            slotIndex >= vault.Config.SlotsPerBase)
        {
            Status = L.SlotIndexRange(vault.Config.SlotsPerBase - 1);
            return;
        }

        var bytes = Encoding.UTF8.GetBytes(Payload);
        if (bytes.Length > vault.Config.SlotBodySize)
        {
            Status = L.PayloadTooLarge(bytes.Length, vault.Config.SlotBodySize);
            return;
        }

        IsBusy = true;
        try
        {
            await _gate.WaitAsync();
            try
            {
                await Task.Run(() => vault.SaveSlot(baseIndex, slotIndex, bytes, SlotMediaType.Text));
                Status = L.SlotWritten(bytes.Length, baseIndex, slotIndex);
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception ex)
        {
            Status = L.WriteFailed(ex.Message);
        }
        finally
        {
            IsBusy = false;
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
        }
    }

    [RelayCommand]
    private async Task ReadSlotAsync()
    {
        var vault = _vault;
        var session = _session;
        if (IsBusy || vault is null || session is null)
        {
            Status = L.UnlockSelectedBaseFirst;
            return;
        }

        if (!int.TryParse(SlotIndexText, out var slotIndex) ||
            slotIndex < 0 ||
            slotIndex >= vault.Config.SlotsPerBase)
        {
            Status = L.SlotIndexRange(vault.Config.SlotsPerBase - 1);
            return;
        }

        IsBusy = true;
        try
        {
            await _gate.WaitAsync();
            try
            {
                var result = await Task.Run(() => session.ReadSlotWithInfo(slotIndex));
                var bytes = result.Data;
                if (result.Info.Type == SlotMediaType.Text)
                {
                    const int maxPreviewBytes = 4096;
                    var previewLength = Math.Min(bytes.Length, maxPreviewBytes);
                    var preview = Encoding.UTF8.GetString(bytes, 0, previewLength);
                    Details = bytes.Length > previewLength
                        ? preview + L.TextPreviewTruncated(bytes.Length - previewLength)
                        : preview;
                }
                else
                {
                    var headerLength = Math.Min(bytes.Length, 16);
                    var hex = Convert.ToHexString(bytes.AsSpan(0, headerLength));
                    Details = L.SlotDetailsSummary(
                        result.Info.Type,
                        bytes.Length,
                        headerLength,
                        hex,
                        bytes.Length > headerLength);
                }

                Status = L.ReadStatus(bytes.Length, result.Info.Type, slotIndex);
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception ex)
        {
            Status = L.ReadFailed(ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CompleteOobe() => IsOobeVisible = false;

    [RelayCommand]
    private void ShowAbout() => IsAboutVisible = true;

    [RelayCommand]
    private void CloseAbout() => IsAboutVisible = false;

    [RelayCommand]
    private void ShowSettings() => IsSettingsVisible = true;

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

    /// <summary>
    /// Danger Mode wipe: erase all sensitive UI state and lock any unlocked session.
    /// Vault layout inputs are cleared too so no input field keeps visible data.
    /// </summary>
    private void ClearSensitiveUi()
    {
        _session?.Dispose();
        _session = null;

        Password = string.Empty;
        SlotIndexText = string.Empty;
        Payload = string.Empty;
        BaseCountText = string.Empty;
        SlotsPerBaseText = string.Empty;
        SlotSizeKibText = string.Empty;
        SelectedBaseIndex = -1;
        Slots.Clear();
        Details = string.Empty;
        Status = string.Empty;

        IsAboutVisible = false;
        IsSettingsVisible = false;
        IsCreateConfirmVisible = false;
        IsExternalLinkConfirmVisible = false;
        _pendingCreateConfig = null;
        _pendingExternalUrl = null;
    }

    private void OnLocalizationChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Keep the visible status line consistent with the newly selected language.
        Status = Localization.Current.StatusReady;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DangerModeState.IsEnabled = false;
        Localization.Current.PropertyChanged -= OnLocalizationChanged;
        _session?.Dispose();
        _vault?.Dispose();
        _gate.Dispose();
    }
}
