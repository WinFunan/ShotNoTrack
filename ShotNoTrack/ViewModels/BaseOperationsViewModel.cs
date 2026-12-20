// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;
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
    private byte[]? _loadedSlotBytes;
    private SlotMediaType _loadedSlotType;
    private int _loadedSlotIndex = -1;
    private int _freeSlotCount;
    private int _pendingClearSlotIndex = -1;
    private SlotClearPlan? _pendingClearPlan;
    private Func<Task>? _screenOffMaintenanceHandler;
    private bool _holdStressTriggered;

    public Localization L => Localization.Current;

    public bool IsDangerHoldRequired { get; }

    public bool IsSlotContentEnabled => !IsDangerHoldRequired || IsHoldRequirementSatisfied;

    public string HoldBarText => IsHoldRequirementSatisfied
        ? L.DangerHoldBarActive
        : L.DangerHoldBarIdle;

    public ObservableCollection<string> Slots { get; } = new();

    private readonly List<int> _slotIndices = new();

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
    private int _selectedSlotListIndex = -1;

    partial void OnSelectedSlotListIndexChanged(int value)
    {
        // The list only contains used slots, so its position is not necessarily
        // the slot index; map the selected row back to the real slot number.
        if (value >= 0 && value < _slotIndices.Count)
        {
            SlotIndexText = _slotIndices[value].ToString();
        }
    }

    [ObservableProperty]
    private string _payload = "Hello from Shot No Track";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private Bitmap? _previewImage;

    [ObservableProperty]
    private bool _hasPreviewImage;

    [ObservableProperty]
    private bool _hasLoadedSlot;

    [ObservableProperty]
    private bool _isImageViewerVisible;

    [ObservableProperty]
    private bool _isExportConfirmVisible;

    [ObservableProperty]
    private bool _isClearConfirmVisible;

    [ObservableProperty]
    private string _clearConfirmMessage = string.Empty;

    public string FreeSlotsSummary => _context is null
        ? string.Empty
        : L.FreeSlotsSummary(_freeSlotCount, _context.Vault.Config.SlotsPerBase);

    [ObservableProperty]
    private bool _isHoldRequirementSatisfied;

    partial void OnIsHoldRequirementSatisfiedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsSlotContentEnabled));
        OnPropertyChanged(nameof(HoldBarText));
    }

    public BaseOperationsViewModel(BaseOperationsContext? context, Action? closeAction)
    {
        _context = context;
        _closeAction = closeAction;
        IsDangerHoldRequired = context is not null &&
            DangerModeState.IsEnabled &&
            AppPreferences.DangerEnhancedStressEnabled;
        _isHoldRequirementSatisfied = !IsDangerHoldRequired;
        Localization.Current.PropertyChanged += OnLocalizationChanged;
        _screenOffMaintenanceHandler = ApplyScreenOffMaintenanceAsync;
        PlatformServices.ScreenOffMaintenanceHandler = _screenOffMaintenanceHandler;

        if (context is null)
        {
            Status = L.BaseOperationsNoSession;
            return;
        }

        _ = InitializeAsync();
    }

    public void BeginDangerHold()
    {
        if (_disposed || !IsDangerHoldRequired || _holdStressTriggered)
        {
            return;
        }

        IsHoldRequirementSatisfied = true;
    }

    public void EndDangerHold()
    {
        if (_disposed || !IsDangerHoldRequired || !IsHoldRequirementSatisfied || _holdStressTriggered)
        {
            return;
        }

        _holdStressTriggered = true;
        IsHoldRequirementSatisfied = false;
        ClearLoadedSlot();
        var trigger = PlatformServices.DangerStressTrigger;
        if (trigger is { IsSupported: true })
        {
            trigger.Trigger();
        }
        else
        {
            Dispose();
            _closeAction?.Invoke();
        }
    }

    private bool EnsureSlotOperationsEnabled()
    {
        if (IsSlotContentEnabled)
        {
            return true;
        }

        Status = L.DangerHoldBarIdle;
        return false;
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
        catch
        {
            if (!_disposed)
            {
                Status = L.BaseOperationsScanFailed;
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
        SelectedSlotListIndex = -1;
        _slotIndices.Clear();
        Slots.Clear();
        _freeSlotCount = _context is null
            ? 0
            : Math.Max(0, _context.Vault.Config.SlotsPerBase - found.Count);
        OnPropertyChanged(nameof(FreeSlotsSummary));
        foreach (var slot in found)
        {
            // Shards are internal parts of media referenced by an Index slot;
            // show the index instead of flooding the list with raw shards.
            if (slot.Type == SlotMediaType.Shard)
            {
                continue;
            }

            _slotIndices.Add(slot.Index);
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

        if (IsBusy || !EnsureSlotOperationsEnabled())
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

        ClearLoadedSlot();
        Details = string.Empty;
        IsBusy = true;
        try
        {
            await _gate.WaitAsync();
            try
            {
                var slotResult = await Task.Run(() => context.Session.ReadSlotWithInfo(slotIndex));
                byte[] bytes;
                SlotMediaType mediaType;
                var isSharded = false;
                var shardCount = 0;
                if (slotResult.Info.Type == SlotMediaType.Index)
                {
                    CryptographicOperations.ZeroMemory(slotResult.Data);
                    var sharded = await Task.Run(() => context.Session.ReadShardedMedia(slotIndex));
                    bytes = sharded.Data;
                    mediaType = sharded.MediaType;
                    isSharded = true;
                    shardCount = sharded.ShardSlots.Count;
                }
                else if (slotResult.Info.Type == SlotMediaType.Shard)
                {
                    CryptographicOperations.ZeroMemory(slotResult.Data);
                    if (!_disposed)
                    {
                        Status = L.SlotIsShardReadIndex;
                    }

                    return;
                }
                else
                {
                    bytes = slotResult.Data;
                    mediaType = slotResult.Info.Type;
                }

                var retained = false;
                try
                {
                    if (_disposed)
                    {
                        return;
                    }

                    if (mediaType == SlotMediaType.Text)
                    {
                        const int maxPreviewBytes = 4096;
                        var previewLength = Math.Min(bytes.Length, maxPreviewBytes);
                        var preview = Encoding.UTF8.GetString(bytes, 0, previewLength);
                        Details = bytes.Length > previewLength
                            ? preview + L.TextPreviewTruncated(bytes.Length - previewLength)
                            : preview;
                    }
                    else if (mediaType == SlotMediaType.Video)
                    {
                        Details = L.VideoDetailsSummary(bytes.Length);
                    }
                    else
                    {
                        var headerLength = Math.Min(bytes.Length, 16);
                        var hex = Convert.ToHexString(bytes.AsSpan(0, headerLength));
                        Details = L.SlotDetailsSummary(
                            mediaType,
                            bytes.Length,
                            headerLength,
                            hex,
                            bytes.Length > headerLength);
                    }

                    Status = isSharded
                        ? L.ReadShardedStatus(bytes.Length, mediaType, slotIndex, shardCount)
                        : L.ReadStatus(bytes.Length, mediaType, slotIndex);
                    SetLoadedSlot(mediaType, slotIndex, bytes);
                    retained = true;
                }
                finally
                {
                    if (!retained)
                    {
                        CryptographicOperations.ZeroMemory(bytes);
                    }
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
        catch
        {
            if (!_disposed)
            {
                Status = L.ReadFailed;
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
    private void OpenImageViewer()
    {
        if (!EnsureSlotOperationsEnabled())
        {
            return;
        }

        if (HasPreviewImage && PreviewImage is not null)
        {
            IsImageViewerVisible = true;
        }
    }

    [RelayCommand]
    private void CloseImageViewer()
    {
        IsImageViewerVisible = false;
    }

    [RelayCommand]
    private void ExportSlot()
    {
        if (_context is null)
        {
            Status = L.BaseOperationsNoSession;
            return;
        }

        if (IsBusy || !EnsureSlotOperationsEnabled())
        {
            return;
        }

        if (_loadedSlotBytes is null || _loadedSlotBytes.Length == 0)
        {
            Status = L.NoSlotLoadedForExport;
            return;
        }

        if (PlatformServices.SlotExporter is not { IsSupported: true })
        {
            Status = L.ExportUnavailable;
            return;
        }

        IsExportConfirmVisible = true;
    }

    [RelayCommand]
    private void CancelExport()
    {
        IsExportConfirmVisible = false;
    }

    [RelayCommand]
    private async Task ConfirmExportSlotAsync()
    {
        var context = _context;
        if (context is null)
        {
            IsExportConfirmVisible = false;
            Status = L.BaseOperationsNoSession;
            return;
        }

        if (IsBusy || !EnsureSlotOperationsEnabled())
        {
            IsExportConfirmVisible = false;
            return;
        }

        var bytes = _loadedSlotBytes;
        if (bytes is null || bytes.Length == 0)
        {
            IsExportConfirmVisible = false;
            Status = L.NoSlotLoadedForExport;
            return;
        }

        if (PlatformServices.SlotExporter is not { IsSupported: true } exporter)
        {
            IsExportConfirmVisible = false;
            Status = L.ExportUnavailable;
            return;
        }

        IsExportConfirmVisible = false;
        IsBusy = true;
        try
        {
            var path = await exporter.ExportAsync(bytes, _loadedSlotType, _loadedSlotIndex);
            if (_disposed)
            {
                return;
            }

            Status = string.IsNullOrWhiteSpace(path)
                ? L.ExportCancelled
                : L.ExportSucceeded(path);
        }
        catch (ObjectDisposedException)
        {
            if (!_disposed)
            {
                Status = L.BaseOperationsNoSession;
            }
        }
        catch
        {
            if (!_disposed)
            {
                Status = L.ExportFailed;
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

        if (IsBusy || !EnsureSlotOperationsEnabled())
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
                var existing = await Task.Run(() => context.Session.TryGetSlotInfo(slotIndex));
                if (existing is not null)
                {
                    if (!_disposed)
                    {
                        Status = existing.Type switch
                        {
                            SlotMediaType.Index => L.WriteBlockedIndexSlot(slotIndex),
                            SlotMediaType.Shard => L.WriteBlockedShardSlot(slotIndex),
                            _ => L.WriteBlockedOccupiedSlot(slotIndex),
                        };
                    }

                    return;
                }

                await Task.Run(() => context.Session.SaveSlotIfFree(slotIndex, bytes, SlotMediaType.Text));
                var found = await Task.Run(() => context.Session.ScanSlots());
                if (_disposed)
                {
                    return;
                }

                ApplySlots(found);
                ClearLoadedSlot();
                Details = string.Empty;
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
        catch (InvalidOperationException)
        {
            if (!_disposed)
            {
                Status = L.WriteBlockedOccupiedSlot(slotIndex);
            }
        }
        catch
        {
            if (!_disposed)
            {
                Status = L.WriteFailed;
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
    private async Task ClearSlotAsync()
    {
        var context = _context;
        if (context is null)
        {
            Status = L.BaseOperationsNoSession;
            return;
        }

        if (IsBusy || !EnsureSlotOperationsEnabled())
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

        IsClearConfirmVisible = false;
        _pendingClearPlan = null;
        _pendingClearSlotIndex = -1;
        IsBusy = true;
        try
        {
            await _gate.WaitAsync();
            try
            {
                var plan = await Task.Run(() => context.Session.GetSlotClearPlan(slotIndex));
                if (_disposed)
                {
                    return;
                }

                if (plan is null)
                {
                    Status = L.SlotAlreadyEmpty(slotIndex);
                    return;
                }

                if (plan.Type == SlotMediaType.Shard)
                {
                    Status = L.ClearBlockedShardSlot(slotIndex);
                    return;
                }

                _pendingClearSlotIndex = slotIndex;
                _pendingClearPlan = plan;
                ClearConfirmMessage = plan.Type == SlotMediaType.Index
                    ? L.ClearIndexConfirmMessage(
                        slotIndex,
                        plan.ShardSlots.Count,
                        FormatSlotList(plan.ShardSlots))
                    : L.ClearSlotConfirmMessage(slotIndex, L.SlotTypeName(plan.Type));
                IsClearConfirmVisible = true;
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
        catch
        {
            if (!_disposed)
            {
                Status = L.ClearSlotFailed;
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
    private void CancelClearSlot()
    {
        IsClearConfirmVisible = false;
        _pendingClearPlan = null;
        _pendingClearSlotIndex = -1;
    }

    [RelayCommand]
    private async Task ConfirmClearSlotAsync()
    {
        var context = _context;
        var plan = _pendingClearPlan;
        var slotIndex = _pendingClearSlotIndex;
        _pendingClearPlan = null;
        _pendingClearSlotIndex = -1;
        IsClearConfirmVisible = false;

        if (context is null || plan is null)
        {
            Status = L.BaseOperationsNoSession;
            return;
        }

        if (IsBusy || !EnsureSlotOperationsEnabled())
        {
            return;
        }

        IsBusy = true;
        try
        {
            await _gate.WaitAsync();
            try
            {
                var result = await Task.Run(() => context.Session.ClearSlot(slotIndex));
                if (_disposed)
                {
                    return;
                }

                var found = await Task.Run(context.Session.ScanSlots);
                if (_disposed)
                {
                    return;
                }

                ApplySlots(found);
                ClearLoadedSlot();
                if (result is null)
                {
                    Status = L.SlotAlreadyEmpty(slotIndex);
                }
                else if (result.Type == SlotMediaType.Index)
                {
                    Status = L.ClearedIndexGroup(
                        slotIndex,
                        result.ClearedSlots.Count - 1,
                        result.ClearedSlots.Count);
                }
                else
                {
                    Status = L.ClearedSlot(slotIndex, L.SlotTypeName(result.Type));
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
        catch
        {
            if (!_disposed)
            {
                Status = L.ClearSlotFailed;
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

    private static string FormatSlotList(IReadOnlyList<int> slotIndices)
        => string.Join(", ", slotIndices.OrderBy(index => index).Select(index => $"Slot {index:00}"));

    private void SetLoadedSlot(SlotMediaType type, int slotIndex, byte[] bytes)
    {
        _loadedSlotBytes = bytes;
        _loadedSlotType = type;
        _loadedSlotIndex = slotIndex;
        HasLoadedSlot = true;

        if (type != SlotMediaType.Photo)
        {
            return;
        }

        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            PreviewImage = new Bitmap(stream);
            HasPreviewImage = true;
        }
        catch
        {
            HasPreviewImage = false;
            Status = L.ImagePreviewUnavailable;
        }
    }

    private void ClearLoadedSlot()
    {
        IsExportConfirmVisible = false;
        IsClearConfirmVisible = false;
        _pendingClearPlan = null;
        _pendingClearSlotIndex = -1;
        IsImageViewerVisible = false;
        var image = PreviewImage;
        PreviewImage = null;
        HasPreviewImage = false;
        HasLoadedSlot = false;
        image?.Dispose();

        if (_loadedSlotBytes is not null)
        {
            CryptographicOperations.ZeroMemory(_loadedSlotBytes);
            _loadedSlotBytes = null;
        }

        _loadedSlotType = default;
        _loadedSlotIndex = -1;
        // Decrypted preview text must not remain in the managed heap after the
        // slot is cleared; managed strings cannot be zeroed, so drop references.
        Details = string.Empty;
    }

    public async Task ApplyScreenOffMaintenanceAsync()
    {
        var context = _context;
        if (_disposed || context is null ||
            (!AppPreferences.CoverTrafficOnScreenOff && !AppPreferences.FlipMtimeOnScreenOff))
        {
            return;
        }

        try
        {
            await _gate.WaitAsync();
            try
            {
                if (_disposed)
                {
                    return;
                }

                var coverTraffic = AppPreferences.CoverTrafficOnScreenOff;
                var flipMtime = AppPreferences.FlipMtimeOnScreenOff;
                if (!coverTraffic && !flipMtime)
                {
                    return;
                }

                await Task.Run(() =>
                {
                    if (coverTraffic)
                    {
                        context.Vault.ApplyCoverTraffic();
                    }

                    if (flipMtime)
                    {
                        context.Vault.FlipMtimeObfuscationFlag();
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
        OnPropertyChanged(nameof(HoldBarText));
        OnPropertyChanged(nameof(FreeSlotsSummary));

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

        ClearLoadedSlot();
        _disposed = true;
        Localization.Current.PropertyChanged -= OnLocalizationChanged;
        if (ReferenceEquals(PlatformServices.ScreenOffMaintenanceHandler, _screenOffMaintenanceHandler))
        {
            PlatformServices.ScreenOffMaintenanceHandler = null;
        }

        // Drop user-entered / decrypted managed strings on lock/dispose.
        Payload = string.Empty;
        Details = string.Empty;
        Status = string.Empty;
        _context?.Dispose();
        _gate.Dispose();
    }
}
