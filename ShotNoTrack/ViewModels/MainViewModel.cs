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

    public string VaultPath { get; }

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
    private string _payload = "Hello from Shot No Track";

    [ObservableProperty]
    private int _selectedBaseIndex;

    [ObservableProperty]
    private bool _isBusy;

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

        for (var i = 0; i < VaultLayout.BaseCount; i++)
        {
            Bases.Add($"Base {i:00}");
        }

        TryOpenExisting();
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
            Status = "Existing vault opened. Select a base and enter its password.";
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
                _vault = await Task.Run(() => Vault.Create(VaultPath, password, 0));
                Slots.Clear();
                Details = string.Empty;
                Status =
                    $"Created {VaultLayout.BaseCount} bases x {VaultLayout.SlotsPerBase} slots x " +
                    $"{VaultLayout.SlotBodySize / 1024} KiB. Base 00 is activated with your password; " +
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
        if (IsBusy || _vault is null)
        {
            Status = "Create or open a vault first.";
            return;
        }

        if (!int.TryParse(SlotIndexText, out var slotIndex) ||
            slotIndex < 0 ||
            slotIndex >= VaultLayout.SlotsPerBase)
        {
            Status = $"Slot index must be between 0 and {VaultLayout.SlotsPerBase - 1}.";
            return;
        }

        var bytes = Encoding.UTF8.GetBytes(Payload);
        if (bytes.Length > VaultLayout.SlotBodySize)
        {
            Status = $"Payload is too large ({bytes.Length} bytes).";
            return;
        }

        IsBusy = true;
        try
        {
            await _gate.WaitAsync();
            try
            {
                var baseIndex = SelectedBaseIndex;
                await Task.Run(() => _vault.SaveSlot(baseIndex, slotIndex, bytes, SlotMediaType.Text));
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
        if (IsBusy || _vault is null)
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
            slotIndex >= VaultLayout.SlotsPerBase)
        {
            Status = $"Slot index must be between 0 and {VaultLayout.SlotsPerBase - 1}.";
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

            var vault = _vault!;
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
        if (IsBusy || _session is null)
        {
            Status = "Unlock the selected base first.";
            return;
        }

        if (!int.TryParse(SlotIndexText, out var slotIndex) ||
            slotIndex < 0 ||
            slotIndex >= VaultLayout.SlotsPerBase)
        {
            Status = $"Slot index must be between 0 and {VaultLayout.SlotsPerBase - 1}.";
            return;
        }

        IsBusy = true;
        try
        {
            await _gate.WaitAsync();
            try
            {
                var bytes = await Task.Run(() => _session.ReadSlot(slotIndex));
                Details = Encoding.UTF8.GetString(bytes);
                Status = $"Read {bytes.Length} bytes from slot {slotIndex:00}.";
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
