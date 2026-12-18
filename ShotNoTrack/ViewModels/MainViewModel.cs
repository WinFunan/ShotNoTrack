// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ShotNoTrack.Core;
using ShotNoTrack.Services;

namespace ShotNoTrack.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Vault? _vault;
    private VaultSession? _session;
    private bool _disposed;
    private string? _pendingExternalUrl;

    public string VaultPath { get; }

    public string AppVersionText => $"版本 {AppInfo.Version}";
    public string AppLicenseSummary => AppInfo.LicenseSummary;

    public ObservableCollection<string> Bases { get; } = new();
    public ObservableCollection<string> Slots { get; } = new();

    [ObservableProperty]
    private string _status = "Ready.";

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
    [NotifyPropertyChangedFor(nameof(IsMainVisible))]
    private bool _isOobeVisible;

    [ObservableProperty]
    private bool _isAboutVisible;

    [ObservableProperty]
    private bool _isExternalLinkConfirmVisible;

    public bool IsMainVisible => !IsOobeVisible;

    public MainViewModel()
    {
        try
        {
            VaultPath = VaultPaths.DefaultVaultPath;
        }
        catch (Exception ex)
        {
            VaultPath = string.Empty;
            Status = $"Vault path unavailable: {ex.Message}";
        }

        // First-run onboarding: show OOBE only when there is no vault file yet.
        IsOobeVisible = !string.IsNullOrEmpty(VaultPath) && !File.Exists(VaultPath);

        RebuildBases(VaultLayout.DefaultBaseCount);
        TryOpenExisting();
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
            Status = "Base count, slots per base and slot size must be integers.";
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
            Status = $"Invalid vault layout: {ex.Message}";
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
            Status = "No vault yet. Create one to begin.";
            return;
        }

        try
        {
            _vault = Vault.Open(VaultPath);
            ApplyVaultConfig(_vault.Config);
            Status =
                $"Existing vault opened: {_vault.Config.BaseCount} bases x " +
                $"{_vault.Config.SlotsPerBase} slots x {_vault.Config.SlotBodySize / 1024} KiB. " +
                "Select a base and enter its password.";
        }
        catch (Exception ex)
        {
            Status = $"Could not open the existing vault: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task CreateVaultAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(Password))
        {
            Status = "Enter a password for base 00 first.";
            return;
        }

        if (!TryReadConfigFromText(out var config))
        {
            return;
        }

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
                Status =
                    $"Created {vault.Config.BaseCount} bases x {vault.Config.SlotsPerBase} slots x " +
                    $"{vault.Config.SlotBodySize / 1024} KiB. Base 00 is activated with your password; " +
                    "the other bases use discarded keys.";
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception ex)
        {
            Status = $"Create failed: {ex.Message}";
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
            Status = "Create or open a vault first.";
            return;
        }

        if (string.IsNullOrWhiteSpace(Password))
        {
            Status = "Enter a password for this base.";
            return;
        }

        IsBusy = true;
        try
        {
            await _gate.WaitAsync();
            try
            {
                var baseIndex = SelectedBaseIndex;
                var password = Password;
                await Task.Run(() => _vault.ActivateBase(baseIndex, password));
                _session?.Dispose();
                _session = null;
                Slots.Clear();
                Details = string.Empty;
                Status =
                    $"Base {baseIndex:00} re-keyed. Any content written before activation is now " +
                    "unrecoverable by design.";
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception ex)
        {
            Status = $"Activation failed: {ex.Message}";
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
            Status = "Create or open a vault first.";
            return;
        }

        if (string.IsNullOrWhiteSpace(Password))
        {
            Status = "Enter the password for this base.";
            return;
        }

        IsBusy = true;
        try
        {
            await _gate.WaitAsync();
            try
            {
                var baseIndex = SelectedBaseIndex;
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
                    Slots.Add($"Slot {slot.Index:00}  |  {slot.Type}  |  {slot.Length} bytes");
                }

                Details = string.Empty;
                Status = found.Count == 0
                    ? $"Base {baseIndex:00} unlocked. No used slots were found."
                    : $"Base {baseIndex:00} unlocked. {found.Count} used slot(s).";
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (InvalidPasswordException)
        {
            Status = "Wrong password, or this base was never activated.";
        }
        catch (Exception ex)
        {
            Status = $"Unlock failed: {ex.Message}";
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
            Status = "Create or open a vault first.";
            return;
        }

        if (!int.TryParse(SlotIndexText, out var slotIndex) ||
            slotIndex < 0 ||
            slotIndex >= vault.Config.SlotsPerBase)
        {
            Status = $"Slot index must be between 0 and {vault.Config.SlotsPerBase - 1}.";
            return;
        }

        var bytes = Encoding.UTF8.GetBytes(Payload);
        if (bytes.Length > vault.Config.SlotBodySize)
        {
            Status = $"Payload is too large ({bytes.Length} bytes); this vault's slot capacity is {vault.Config.SlotBodySize} bytes.";
            return;
        }

        IsBusy = true;
        try
        {
            await _gate.WaitAsync();
            try
            {
                var baseIndex = SelectedBaseIndex;
                await Task.Run(() => vault.SaveSlot(baseIndex, slotIndex, bytes, SlotMediaType.Text));
                Status =
                    $"Wrote {bytes.Length} bytes to base {baseIndex:00}, slot {slotIndex:00}, " +
                    "without a password. If this base was never activated, the data is now " +
                    "unrecoverable and the app cannot tell.";
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception ex)
        {
            Status = $"Write failed: {ex.Message}";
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
            Status = "Create or open a vault first.";
            return;
        }

        if (PlatformServices.Camera is not { IsSupported: true } camera)
        {
            Status = "Camera capture is not available on this platform.";
            return;
        }

        if (!int.TryParse(SlotIndexText, out var slotIndex) ||
            slotIndex < 0 ||
            slotIndex >= vault.Config.SlotsPerBase)
        {
            Status = $"Slot index must be between 0 and {vault.Config.SlotsPerBase - 1}.";
            return;
        }

        IsBusy = true;
        byte[]? photo = null;
        try
        {
            photo = await camera.CaptureAsync();
            if (photo is null || photo.Length == 0)
            {
                Status = "Photo capture was cancelled.";
                return;
            }

            if (photo.Length > vault.Config.SlotBodySize)
            {
                Status = $"Photo is {photo.Length} bytes; this vault's slot capacity is {vault.Config.SlotBodySize} bytes.";
                return;
            }

            var baseIndex = SelectedBaseIndex;
            await _gate.WaitAsync();
            try
            {
                var bytes = photo;
                await Task.Run(() => vault.SaveSlot(baseIndex, slotIndex, bytes, SlotMediaType.Photo));
                Status =
                    $"Captured {bytes.Length} bytes and wrote them to base {baseIndex:00}, " +
                    $"slot {slotIndex:00}. The JPEG buffer was zeroed after the write.";
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception ex)
        {
            Status = $"Capture failed: {ex.Message}";
        }
        finally
        {
            if (photo is not null)
            {
                CryptographicOperations.ZeroMemory(photo);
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
            Status = "Unlock the selected base first.";
            return;
        }

        if (!int.TryParse(SlotIndexText, out var slotIndex) ||
            slotIndex < 0 ||
            slotIndex >= vault.Config.SlotsPerBase)
        {
            Status = $"Slot index must be between 0 and {vault.Config.SlotsPerBase - 1}.";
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
                        ? preview + $"\n… ({bytes.Length - previewLength} more bytes not shown)"
                        : preview;
                }
                else
                {
                    var headerLength = Math.Min(bytes.Length, 16);
                    var hex = Convert.ToHexString(bytes.AsSpan(0, headerLength));
                    Details =
                        $"[{result.Info.Type}] {bytes.Length} bytes\n" +
                        $"First {headerLength} bytes (hex): {hex}" +
                        (bytes.Length > headerLength ? " …" : string.Empty);
                }

                Status = $"Read {bytes.Length} bytes ({result.Info.Type}) from slot {slotIndex:00}.";
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception ex)
        {
            Status = $"Read failed: {ex.Message}";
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
    private void ShowPrivacyPolicy()
    {
        _pendingExternalUrl = AppInfo.PrivacyPolicyUrl;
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
            Status = "Browser is not available on this platform.";
            return;
        }

        try
        {
            browser.Open(url);
            IsAboutVisible = false;
            Status = "Opened privacy policy in the browser.";
        }
        catch (Exception ex)
        {
            Status = $"Could not open browser: {ex.Message}";
        }
    }

    [RelayCommand]
    private void CancelExternalLink()
    {
        IsExternalLinkConfirmVisible = false;
        _pendingExternalUrl = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _session?.Dispose();
        _vault?.Dispose();
        _gate.Dispose();
    }
}
