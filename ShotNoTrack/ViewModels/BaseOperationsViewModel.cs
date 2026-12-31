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
    private byte[]? _blurExportBytes;
    private Func<Task>? _screenOffMaintenanceHandler;
    private bool _holdStressTriggered;

    public Localization L => Localization.Current;

    public bool IsDangerHoldRequired { get; }

    public bool IsDangerPointerHoldAvailable => !PlatformServices.IsDesktopPlatform;

    public bool IsCaptureSupported => PlatformServices.BaseOperationsCamera is { IsSupported: true };

    public bool ShowAutoCaptureHint => IsCaptureSupported && _context?.SimpleModeDisplayName is null;

    public bool IsDangerEmergencyExitVisible =>
        DangerModeState.IsEnabled &&
        PlatformServices.IsDesktopPlatform &&
        PlatformServices.DangerStressTrigger is { IsSupported: true };

    public bool IsSlotContentEnabled => !IsDangerHoldRequired || IsHoldRequirementSatisfied;

    public string HoldBarText => PlatformServices.IsDesktopPlatform
        ? (IsHoldRequirementSatisfied ? L.DangerDesktopHoldBarActive : L.DangerDesktopHoldBarIdle)
        : (IsHoldRequirementSatisfied ? L.DangerHoldBarActive : L.DangerHoldBarIdle);

    public ObservableCollection<string> Slots { get; } = new();

    private readonly List<int> _slotIndices = new();

    public string Header => _context is null
        ? L.BaseOperationsNoSessionTitle
        : _context.SimpleModeDisplayName ?? L.BaseOperationsHeader(
            _context.BaseIndex,
            _context.Vault.Config.SlotsPerBase,
            _context.Vault.Config.SlotBodySize / 1024);

    public string Subtitle => _context?.SimpleModeSubtitle ?? L.BaseOperationsSubtitle;

    public string SlotIndexLabel => _context is null
        ? L.SlotIndexPlaceholder
        : L.SlotIndexLabel(_context.Vault.Config.SlotsPerBase);

    [ObservableProperty]
    private string _status = string.Empty;

    public bool HasStatus => !string.IsNullOrWhiteSpace(Status);

    partial void OnStatusChanged(string value)
        => OnPropertyChanged(nameof(HasStatus));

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

    partial void OnIsBusyChanged(bool value)
        => OnPropertyChanged(nameof(CanUseBlurEditor));

    public bool CanUseBlurEditor => !IsBusy;

    [ObservableProperty]
    private bool _isBlurEditorVisible;

    [ObservableProperty]
    private int _blurEditorSession;

    [ObservableProperty]
    private string _blurEditorMessage = string.Empty;

    public bool HasBlurEditorMessage => !string.IsNullOrWhiteSpace(BlurEditorMessage);

    partial void OnBlurEditorMessageChanged(string value)
        => OnPropertyChanged(nameof(HasBlurEditorMessage));

    public string ExportConfirmMessage =>
        _blurExportBytes is not null ? L.ExportConfirmBlurredMessage : L.ExportConfirmMessage;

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
            (PlatformServices.IsDesktopPlatform
                ? AppPreferences.DangerPcHoldKeyEnabled
                : AppPreferences.DangerEnhancedStressEnabled);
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

    /// <summary>
    /// Called by platform hosts after wiring per-screen services so controls
    /// bound to optional capabilities (for example Base operations camera)
    /// refresh without recreating the view model.
    /// </summary>
    public void RefreshPlatformCapabilities()
    {
        if (!_disposed)
        {
            OnPropertyChanged(nameof(IsCaptureSupported));
        OnPropertyChanged(nameof(ShowAutoCaptureHint));
        }
    }

    [RelayCommand]
    private void DangerEmergencyExit()
    {
        if (!DangerModeState.IsEnabled || _disposed)
        {
            return;
        }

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

        TriggerDangerHoldFailure();
    }

    /// <summary>
    /// Fails the dead-man's switch when the required key/focus is lost or the
    /// window is closed without an active hold. Also used by the desktop host
    /// when the Base window loses focus while hold protection is required.
    /// </summary>
    public void TriggerDangerHoldFailure()
    {
        if (_disposed || !IsDangerHoldRequired || _holdStressTriggered)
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

        Status = HoldBarText;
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
            Status = context.SimpleModeDisplayName is not null
                ? L.SimpleAlbumUnlocked(found.Count)
                : found.Count == 0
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
    private void OpenBlurEditor()
    {
        if (IsBusy || !EnsureSlotOperationsEnabled())
        {
            return;
        }

        if (!HasPreviewImage ||
            _loadedSlotType != SlotMediaType.Photo ||
            _loadedSlotBytes is null ||
            _loadedSlotBytes.Length == 0)
        {
            return;
        }

        BlurEditorMessage = string.Empty;
        BlurEditorSession++;
        IsBlurEditorVisible = true;
    }

    [RelayCommand]
    private void CancelBlurEditor()
    {
        if (IsBusy)
        {
            return;
        }

        IsBlurEditorVisible = false;
        BlurEditorMessage = string.Empty;
    }

    public Task ApplyManualBlurAndExportAsync(IReadOnlyList<ImageBlurRegion> regions)
        => ApplyManualBlurAsync(regions, saveCopy: false);

    public Task ApplyManualBlurAndSaveCopyAsync(IReadOnlyList<ImageBlurRegion> regions)
        => ApplyManualBlurAsync(regions, saveCopy: true);

    private async Task ApplyManualBlurAsync(IReadOnlyList<ImageBlurRegion> regions, bool saveCopy)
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

        if (_loadedSlotType != SlotMediaType.Photo ||
            _loadedSlotBytes is null ||
            _loadedSlotBytes.Length == 0)
        {
            return;
        }

        if (regions.Count == 0 || !regions.Any(region => region.IsUsable))
        {
            BlurEditorMessage = L.ManualBlurNoRegion;
            return;
        }

        if (!saveCopy && PlatformServices.SlotExporter is not { IsSupported: true })
        {
            BlurEditorMessage = L.ExportUnavailable;
            return;
        }

        IsBusy = true;
        byte[]? blurred = null;
        var snapshot = (byte[])_loadedSlotBytes.Clone();
        try
        {
            try
            {
                blurred = await Task.Run(() => ManualImageBlur.ApplyBlur(snapshot, regions));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(snapshot);
            }

            if (_disposed)
            {
                return;
            }

            if (blurred is null || blurred.Length == 0)
            {
                BlurEditorMessage = L.ManualBlurFailed;
                return;
            }

            if (!saveCopy)
            {
                ClearBlurExportBytes();
                _blurExportBytes = blurred;
                blurred = null;
                OnPropertyChanged(nameof(ExportConfirmMessage));
                IsBlurEditorVisible = false;
                BlurEditorMessage = string.Empty;
                IsExportConfirmVisible = true;
                return;
            }

            await _gate.WaitAsync();
            try
            {
                if (_disposed)
                {
                    return;
                }

                var config = context.Vault.Config;
                var freeSlots = await Task.Run(() => context.Session.GetFreeSlots());
                var requiredSlots = MediaSlotSizing.GetRequiredSlots(
                    blurred.Length,
                    config.SlotBodySize);
                if (freeSlots.Count < requiredSlots)
                {
                    BlurEditorMessage = L.ManualBlurNoFreeSlots;
                    return;
                }

                var indexSlot = freeSlots[0];
                if (requiredSlots == 1)
                {
                    await Task.Run(
                        () => context.Session.SaveSlotIfFree(indexSlot, blurred, SlotMediaType.Photo));
                }
                else
                {
                    var shards = freeSlots.Skip(1).Take(requiredSlots - 1).ToArray();
                    await Task.Run(
                        () => context.Vault.SaveShardedMedia(
                            context.BaseIndex,
                            indexSlot,
                            SlotMediaType.Photo,
                            blurred,
                            shards));
                }

                var found = await Task.Run(context.Session.ScanSlots);
                if (_disposed)
                {
                    return;
                }

                ApplySlots(found);
                IsBlurEditorVisible = false;
                BlurEditorMessage = string.Empty;
                Status = L.ManualBlurSavedCopy(indexSlot);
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
                BlurEditorMessage = L.ManualBlurFailed;
            }
        }
        catch
        {
            if (!_disposed)
            {
                BlurEditorMessage = L.ManualBlurFailed;
            }
        }
        finally
        {
            if (blurred is not null)
            {
                CryptographicOperations.ZeroMemory(blurred);
            }

            if (!_disposed)
            {
                IsBusy = false;
            }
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
        ClearBlurExportBytes();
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

        var bytes = _blurExportBytes ?? _loadedSlotBytes;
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
            ClearBlurExportBytes();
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

    [RelayCommand]
    private async Task ImportFileAsync()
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

        if (PlatformServices.FileImport is not { IsSupported: true } importer)
        {
            Status = L.ImportUnavailable;
            return;
        }

        var config = context.Vault.Config;
        IsBusy = true;
        byte[]? picked = null;
        byte[]? sanitized = null;
        try
        {
            var freeSlots = await Task.Run(() => context.Session.GetFreeSlots());
            if (_disposed)
            {
                return;
            }

            if (freeSlots.Count == 0)
            {
                Status = L.ImportNoFreeSlot;
                return;
            }

            var pickedFile = await importer.PickFileAsync(config.SlotBodySize);
            if (_disposed || _context is null)
            {
                if (pickedFile?.Data is { } discarded)
                {
                    CryptographicOperations.ZeroMemory(discarded);
                }

                return;
            }

            if (pickedFile is null)
            {
                Status = L.ImportCancelled;
                return;
            }

            if (pickedFile.TooLarge || pickedFile.Data is null)
            {
                Status = L.ImportTooLarge(config.SlotBodySize);
                return;
            }

            picked = pickedFile.Data;
            byte[] payload;
            SlotMediaType mediaType;
            if (LooksLikeJpeg(picked))
            {
                try
                {
                    sanitized = await Task.Run(() => JpegSanitizer.Sanitize(picked));
                }
                catch
                {
                    if (!_disposed)
                    {
                        Status = L.ImportJpegSanitizeFailed;
                    }

                    return;
                }

                CryptographicOperations.ZeroMemory(picked);
                picked = null;
                payload = sanitized;
                mediaType = SlotMediaType.Photo;
            }
            else
            {
                payload = picked;
                mediaType = SlotMediaType.File;
            }

            if (payload.Length > config.SlotBodySize)
            {
                Status = L.ImportTooLarge(config.SlotBodySize);
                return;
            }

            await _gate.WaitAsync();
            try
            {
                var latestFree = await Task.Run(() => context.Session.GetFreeSlots());
                if (_disposed)
                {
                    return;
                }

                if (latestFree.Count == 0)
                {
                    Status = L.ImportNoFreeSlot;
                    return;
                }

                var targetSlot = latestFree[0];
                await Task.Run(() => context.Session.SaveSlotIfFree(targetSlot, payload, mediaType));
                var found = await Task.Run(context.Session.ScanSlots);
                if (_disposed)
                {
                    return;
                }

                ApplySlots(found);
                ClearLoadedSlot();
                Status = L.ImportSucceeded(payload.Length, targetSlot, L.SlotTypeName(mediaType));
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
                Status = L.ImportFailed;
            }
        }
        catch
        {
            if (!_disposed)
            {
                Status = L.ImportFailed;
            }
        }
        finally
        {
            if (picked is not null)
            {
                CryptographicOperations.ZeroMemory(picked);
            }

            if (sanitized is not null)
            {
                CryptographicOperations.ZeroMemory(sanitized);
            }

            if (!_disposed)
            {
                IsBusy = false;
            }
        }
    }

    [RelayCommand]
    private Task CapturePhotoAsync() => CaptureMediaAsync(CameraCaptureMode.Photo);

    [RelayCommand]
    private Task CaptureVideoAsync() => CaptureMediaAsync(CameraCaptureMode.Video);

    private async Task CaptureMediaAsync(CameraCaptureMode requestedMode)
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

        if (PlatformServices.BaseOperationsCamera is not { IsSupported: true } camera)
        {
            Status = L.CameraUnavailable;
            return;
        }

        var config = context.Vault.Config;
        IsBusy = true;
        byte[]? mediaBytes = null;
        try
        {
            IReadOnlyList<int> freeSlots;
            await _gate.WaitAsync();
            try
            {
                freeSlots = await Task.Run(() => context.Session.GetFreeSlots());
            }
            finally
            {
                _gate.Release();
            }

            if (_disposed)
            {
                return;
            }

            if (freeSlots.Count == 0)
            {
                Status = L.NoFreeSlotsForCapture;
                return;
            }

            var options = new CameraCaptureOptions(
                config.BaseCount,
                config.SlotsPerBase,
                config.SlotBodySize,
                context.BaseIndex,
                freeSlots[0],
                requestedMode,
                LockBase: true,
                AllowedSlotIndices: freeSlots);
            var result = await camera.CaptureAsync(options);
            if (_disposed || _context is null)
            {
                if (result?.Data is { } discarded)
                {
                    CryptographicOperations.ZeroMemory(discarded);
                }

                return;
            }

            mediaBytes = result?.Data;
            if (result is null || mediaBytes is null || mediaBytes.Length == 0)
            {
                Status = L.MediaCaptureCancelled;
                return;
            }

            if (result.BaseIndex != context.BaseIndex ||
                result.SlotIndex < 0 ||
                result.SlotIndex >= config.SlotsPerBase ||
                !freeSlots.Contains(result.SlotIndex))
            {
                Status = L.InvalidCaptureTarget;
                return;
            }

            var bytes = mediaBytes;
            var capturedMode = result.Mode;
            var isVideo = capturedMode == CameraCaptureMode.Video;
            var mediaType = isVideo
                ? SlotMediaType.Video
                : SlotMediaType.Photo;
            var fitsSingleSlot = bytes.Length <= config.SlotBodySize;
            var requiredSlots = MediaSlotSizing.GetRequiredSlots(bytes.Length, config.SlotBodySize);
            var videoCandidates = isVideo
                ? result.ShardSlotCandidates
                : null;
            if (isVideo)
            {
                if (result.MaxSlots < 1 || result.MaxSlots > freeSlots.Count)
                {
                    Status = L.InvalidCaptureTarget;
                    return;
                }

                if (videoCandidates is not null &&
                    (result.MaxSlots != 1 + videoCandidates.Length ||
                     !AreValidAutoShardCandidates(
                         videoCandidates,
                         result.SlotIndex,
                         config.SlotsPerBase,
                         freeSlots)))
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

            if (!fitsSingleSlot && requiredSlots > freeSlots.Count)
            {
                Status = L.NotEnoughFreeSlotsForCapture(requiredSlots, freeSlots.Count);
                return;
            }

            List<int>? shardSlots = null;
            if (!fitsSingleSlot)
            {
                var neededShards = requiredSlots - 1;
                var candidates = new List<int>();
                if (videoCandidates is not null)
                {
                    candidates.AddRange(videoCandidates);
                }
                else
                {
                    candidates.AddRange(freeSlots.Where(slot => slot != result.SlotIndex));
                }

                var seen = new HashSet<int> { result.SlotIndex };
                var picked = new List<int>(neededShards);
                foreach (var slot in candidates)
                {
                    if (freeSlots.Contains(slot) && seen.Add(slot))
                    {
                        picked.Add(slot);
                        if (picked.Count == neededShards)
                        {
                            break;
                        }
                    }
                }

                if (picked.Count != neededShards)
                {
                    Status = L.NotEnoughFreeSlotsForCapture(requiredSlots, freeSlots.Count);
                    return;
                }

                shardSlots = picked;
            }

            await _gate.WaitAsync();
            try
            {
                var latestFree = await Task.Run(() => context.Session.GetFreeSlots());
                if (_disposed)
                {
                    return;
                }

                if (!latestFree.Contains(result.SlotIndex) ||
                    (shardSlots is not null && shardSlots.Any(slot => !latestFree.Contains(slot))))
                {
                    Status = L.InvalidCaptureTarget;
                    return;
                }

                if (fitsSingleSlot)
                {
                    await Task.Run(
                        () => context.Session.SaveSlotIfFree(result.SlotIndex, bytes, mediaType));
                }
                else
                {
                    await Task.Run(
                        () => context.Vault.SaveShardedMedia(
                            context.BaseIndex,
                            result.SlotIndex,
                            mediaType,
                            bytes,
                            shardSlots!));
                }

                var found = await Task.Run(context.Session.ScanSlots);
                if (_disposed)
                {
                    return;
                }

                ApplySlots(found);
                ClearLoadedSlot();
                if (context.SimpleModeDisplayName is not null)
                {
                    Status = isVideo
                        ? L.SimpleAlbumVideoCaptured(bytes.Length)
                        : L.SimpleAlbumPhotoCaptured(bytes.Length);
                }
                else if (fitsSingleSlot)
                {
                    Status = isVideo
                        ? L.VideoCaptured(bytes.Length, context.BaseIndex, result.SlotIndex)
                        : L.PhotoCaptured(bytes.Length, context.BaseIndex, result.SlotIndex);
                }
                else
                {
                    Status = L.MediaSharded(
                        bytes.Length,
                        mediaType,
                        context.BaseIndex,
                        result.SlotIndex,
                        shardSlots!.Count,
                        shardSlots.Count + 1);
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
                Status = L.CaptureFailed;
            }
        }
        finally
        {
            if (mediaBytes is not null)
            {
                CryptographicOperations.ZeroMemory(mediaBytes);
            }

            if (!_disposed)
            {
                IsBusy = false;
            }
        }
    }

    private static bool LooksLikeJpeg(ReadOnlySpan<byte> data)
        => data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;

    private static bool AreValidAutoShardCandidates(
        int[] candidates,
        int indexSlot,
        int slotsPerBase,
        IReadOnlyList<int> freeSlots)
    {
        if (indexSlot < 0 || indexSlot >= slotsPerBase)
        {
            return false;
        }

        var allowed = new HashSet<int>(freeSlots);
        if (!allowed.Contains(indexSlot))
        {
            return false;
        }

        var seen = new HashSet<int> { indexSlot };
        foreach (var slot in candidates)
        {
            if (slot < 0 || slot >= slotsPerBase || !allowed.Contains(slot) || !seen.Add(slot))
            {
                return false;
            }
        }

        return true;
    }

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

        var previewBytes = Array.Empty<byte>();
        try
        {
            previewBytes = ManualImageBlur.CreateUprightPreviewPng(bytes);
            using var stream = new MemoryStream(previewBytes, writable: false);
            PreviewImage = new Bitmap(stream);
            HasPreviewImage = true;
        }
        catch
        {
            HasPreviewImage = false;
            Status = L.ImagePreviewUnavailable;
        }
        finally
        {
            if (previewBytes.Length > 0)
            {
                CryptographicOperations.ZeroMemory(previewBytes);
            }
        }
    }

    private void ClearBlurExportBytes()
    {
        if (_blurExportBytes is not null)
        {
            CryptographicOperations.ZeroMemory(_blurExportBytes);
            _blurExportBytes = null;
            OnPropertyChanged(nameof(ExportConfirmMessage));
        }
    }

    private void ClearLoadedSlot()
    {
        IsExportConfirmVisible = false;
        IsClearConfirmVisible = false;
        IsBlurEditorVisible = false;
        BlurEditorMessage = string.Empty;
        ClearBlurExportBytes();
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
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(SlotIndexLabel));
        OnPropertyChanged(nameof(HoldBarText));
        OnPropertyChanged(nameof(FreeSlotsSummary));
        OnPropertyChanged(nameof(ExportConfirmMessage));

        if (_context is null)
        {
            Status = L.BaseOperationsNoSession;
        }
        else if (!IsBusy)
        {
            Status = _context.SimpleModeDisplayName is not null
                ? L.SimpleAlbumUnlocked(Slots.Count)
                : Slots.Count == 0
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
