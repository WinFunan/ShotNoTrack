// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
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
    private bool _closedRaised;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        global::Android.Util.Log.Info(LogTag, "BaseOperationsActivity.OnCreate begin");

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
        global::Android.Util.Log.Info(LogTag, "BaseOperationsActivity.OnCreate end");
    }

    private void FinishFromChild()
    {
        if (IsFinishing || IsDestroyed)
        {
            return;
        }

        Finish();
    }

    protected override void OnPause()
    {
        if (DangerModeState.IsEnabled)
        {
            global::ShotNoTrack.Core.VaultHeaderSession.Clear();
        }

        base.OnPause();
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

        if (!_closedRaised)
        {
            _closedRaised = true;
            BaseOperationsEvents.RaiseClosed();
        }
    }
}
