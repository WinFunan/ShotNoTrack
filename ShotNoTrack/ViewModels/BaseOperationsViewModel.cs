// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ShotNoTrack.Core;
using ShotNoTrack.Services;

namespace ShotNoTrack.ViewModels;

public partial class BaseOperationsViewModel : ViewModelBase
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly BaseOperationsContext? _context;
    private readonly Action? _closeAction;
    private bool _disposed;

    public Localization L => Localization.Current;

    public ObservableCollection<string> Slots { get; } = new();

    public string Header => _context is null
        ? L.BaseOperationsNoSessionTitle
        : L.BaseOperationsHeader(
            _context.BaseIndex,
            _context.Vault.Config.SlotsPerBase,
            _context.Vault.Config.SlotBodySize / 1024);

    public string SlotIndexLabel => _context is null
        ? L.SlotIndexPlaceholder
        : L.SlotIndexLabel(_context.Vault.Config.SlotsPerBase);

    [ObservableProperty]
    private string _status = string.Empty;

    [ObservableProperty]
    private string _details = string.Empty;

    [ObservableProperty]
    private string _slotIndexText = "0";

    [ObservableProperty]
    private string _payload = "Hello from Shot No Track";

    [ObservableProperty]
    private bool _isBusy;

    public BaseOperationsViewModel(BaseOperationsContext? context, Action? closeAction)
    {
        _context = context;
        _closeAction = closeAction;
        Localization.Current.PropertyChanged += OnLocalizationChanged;

        if (context is null)
        {
            Status = L.BaseOperationsNoSession;
            return;
        }

        _ = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        var context = _context;
        if (context is null)
        {
            return;
        }

        IsBusy = true;
        Status = L.BaseOperationsLoadingSlots;
        try
        {
            var found = await Task.Run(context.Session.ScanSlots);
            if (_disposed)
            {
                return;
            }

            ApplySlots(found);
            Status = found.Count == 0
                ? L.BaseUnlockedNoSlots(context.BaseIndex)
                : L.BaseUnlocked(context.BaseIndex, found.Count);
        }
        catch (ObjectDisposedException)
        {
            if (!_disposed)
            {
                Status = L.BaseOperationsNoSession;
            }
        }
        catch (Exception ex)
        {
            if (!_disposed)
            {
                Status = L.BaseOperationsScanFailed(ex.Message);
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsBusy = false;
            }
        }
    }

    private void ApplySlots(IReadOnlyList<SlotInfo> found)
    {
        Slots.Clear();
        foreach (var slot in found)
        {
            Slots.Add(L.SlotListItem(slot.Index, slot.Type, slot.Length));
        }
    }

    [RelayCommand]
    private async Task ReadSlotAsync()
    {
        var context = _context;
        if (context is null)
        {
            Status = L.BaseOperationsNoSession;
            return;
        }

        if (IsBusy)
        {
            return;
        }

        if (!int.TryParse(SlotIndexText, out var slotIndex) ||
            slotIndex < 0 ||
            slotIndex >= context.Vault.Config.SlotsPerBase)
        {
            Status = L.SlotIndexRange(context.Vault.Config.SlotsPerBase - 1);
            return;
        }

        IsBusy = true;
        try
        {
            await _gate.WaitAsync();
            try
            {
                var result = await Task.Run(() => context.Session.ReadSlotWithInfo(slotIndex));
                var bytes = result.Data;
                try
                {
                    if (_disposed)
                    {
                        return;
                    }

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
                    CryptographicOperations.ZeroMemory(bytes);
                }
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (ObjectDisposedException)
        {
            if (!_disposed)
            {
                Status = L.BaseOperationsNoSession;
            }
        }
        catch (Exception ex)
        {
            if (!_disposed)
            {
                Status = L.ReadFailed(ex.Message);
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsBusy = false;
            }
        }
    }

    [RelayCommand]
    private async Task WriteSlotAsync()
    {
        var context = _context;
        if (context is null)
        {
            Status = L.BaseOperationsNoSession;
            return;
        }

        if (IsBusy)
        {
            return;
        }

        if (!int.TryParse(SlotIndexText, out var slotIndex) ||
            slotIndex < 0 ||
            slotIndex >= context.Vault.Config.SlotsPerBase)
        {
            Status = L.SlotIndexRange(context.Vault.Config.SlotsPerBase - 1);
            return;
        }

        var bytes = Encoding.UTF8.GetBytes(Payload);
        if (bytes.Length > context.Vault.Config.SlotBodySize)
        {
            Status = L.PayloadTooLarge(bytes.Length, context.Vault.Config.SlotBodySize);
            return;
        }

        IsBusy = true;
        try
        {
            await _gate.WaitAsync();
            try
            {
                var baseIndex = context.BaseIndex;
                await Task.Run(() => context.Vault.SaveSlot(baseIndex, slotIndex, bytes, SlotMediaType.Text));
                var found = await Task.Run(() => context.Session.ScanSlots());
                if (_disposed)
                {
                    return;
                }

                ApplySlots(found);
                Status = L.UnlockedSlotWritten(bytes.Length, slotIndex);
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (ObjectDisposedException)
        {
            if (!_disposed)
            {
                Status = L.BaseOperationsNoSession;
            }
        }
        catch (Exception ex)
        {
            if (!_disposed)
            {
                Status = L.WriteFailed(ex.Message);
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsBusy = false;
            }
        }
    }

    [RelayCommand]
    private void Close()
    {
        Dispose();
        _closeAction?.Invoke();
    }

    private void OnLocalizationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        OnPropertyChanged(nameof(Header));
        OnPropertyChanged(nameof(SlotIndexLabel));

        if (_context is null)
        {
            Status = L.BaseOperationsNoSession;
        }
        else if (!IsBusy)
        {
            Status = Slots.Count == 0
                ? L.BaseUnlockedNoSlots(_context.BaseIndex)
                : L.BaseUnlocked(_context.BaseIndex, Slots.Count);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Localization.Current.PropertyChanged -= OnLocalizationChanged;
        _context?.Dispose();
        _gate.Dispose();
    }
}
