// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Avalonia.Android;
using ShotNoTrack.Services;
using ShotNoTrack.ViewModels;
using ShotNoTrack.Views;

namespace ShotNoTrack.Android;

[Activity(
    Label = "Shot No Track Base",
    Theme = "@style/MyTheme.NoActionBar",
    Exported = false,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public class BaseOperationsActivity : AvaloniaMainActivity
{
    private const string LogTag = "ShotNoTrack";
    private BaseOperationsViewModel? _viewModel;
    private AndroidSlotExporter? _slotExporter;
    private AndroidFileImportLauncher? _fileImporter;
    private AndroidCameraCaptureLauncher? _baseCameraLauncher;
    private AndroidDangerStressTrigger? _dangerStressTrigger;
    private AndroidShakeMonitor? _shakeMonitor;
    private bool _closedRaised;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
#if DEBUG
        global::Android.Util.Log.Info(LogTag, "BaseOperationsActivity.OnCreate begin");
#endif

        AppViewFactory.Override = () =>
        {
            var context = BaseOperationsBridge.Take();
            _viewModel = new BaseOperationsViewModel(context, FinishFromChild);
            return new BaseOperationsView { DataContext = _viewModel };
        };

        try
        {
            base.OnCreate(savedInstanceState);
        }
        finally
        {
            AppViewFactory.Override = null;
        }

        // Keep unlocked slot content out of the recent-apps thumbnail and screenshots.
        Window?.SetFlags(WindowManagerFlags.Secure, WindowManagerFlags.Secure);
        Title = Localization.Current.BaseOperationsTitle;
        _slotExporter = new AndroidSlotExporter(this);
        PlatformServices.SlotExporter = _slotExporter;
        _fileImporter = new AndroidFileImportLauncher(this);
        PlatformServices.FileImport = _fileImporter;
        _baseCameraLauncher = new AndroidCameraCaptureLauncher(this);
        PlatformServices.BaseOperationsCamera = _baseCameraLauncher;
        _dangerStressTrigger = new AndroidDangerStressTrigger(
            this,
            () =>
            {
                _viewModel?.Dispose();
                _viewModel = null;
            });
        PlatformServices.DangerStressTrigger = _dangerStressTrigger;
        _viewModel?.RefreshPlatformCapabilities();
        AndroidAccessibilityPrivacy.ApplyCurrentPreferenceToNonOobeActivity(this);
        AndroidTapjackingProtection.ApplyCurrentPreferenceToActivity(this);
        _shakeMonitor = new AndroidShakeMonitor(this, HandleDangerShake);
#if DEBUG
        global::Android.Util.Log.Info(LogTag, "BaseOperationsActivity.OnCreate end");
#endif
    }

    private void FinishFromChild()
    {
        if (IsFinishing || IsDestroyed)
        {
            return;
        }

        Finish();
    }

    protected override void OnResume()
    {
        base.OnResume();
        AndroidAccessibilityPrivacy.ApplyCurrentPreferenceToNonOobeActivity(this);
        AndroidTapjackingProtection.ApplyCurrentPreferenceToActivity(this);
        _shakeMonitor?.Start();
    }

    protected override void OnPause()
    {
        _shakeMonitor?.Stop();
        if (DangerModeState.IsEnabled)
        {
            global::ShotNoTrack.Core.VaultHeaderSession.Clear();
        }

        base.OnPause();
    }

    private void HandleDangerShake()
    {
        if (!DangerModeState.IsEnabled || !AppPreferences.DangerEnhancedStressEnabled)
        {
            return;
        }

        RunOnUiThread(() =>
        {
            if (IsFinishing || IsDestroyed)
            {
                return;
            }

            _viewModel?.Dispose();
            _viewModel = null;
            AndroidDangerStress.TriggerExit(this);
        });
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        _fileImporter?.HandleActivityResult(requestCode, resultCode, data);
        _baseCameraLauncher?.HandleActivityResult(requestCode, resultCode, data);
    }

    protected override void OnDestroy()
    {
        base.OnDestroy();
        _viewModel?.Dispose();
        _viewModel = null;

        if (ReferenceEquals(PlatformServices.SlotExporter, _slotExporter))
        {
            PlatformServices.SlotExporter = null;
        }

        if (ReferenceEquals(PlatformServices.FileImport, _fileImporter))
        {
            PlatformServices.FileImport = null;
        }

        if (ReferenceEquals(PlatformServices.BaseOperationsCamera, _baseCameraLauncher))
        {
            PlatformServices.BaseOperationsCamera = null;
        }

        if (ReferenceEquals(PlatformServices.DangerStressTrigger, _dangerStressTrigger))
        {
            PlatformServices.DangerStressTrigger = null;
        }

        _shakeMonitor?.Stop();
        _shakeMonitor?.Dispose();
        _shakeMonitor = null;

        if (!_closedRaised)
        {
            _closedRaised = true;
            BaseOperationsEvents.RaiseClosed();
        }
    }
}
