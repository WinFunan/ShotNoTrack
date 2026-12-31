// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Avalonia.Android;
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

[Activity(
    Label = "Shot No Track",
    Theme = "@style/MyTheme.NoActionBar",
    Icon = "@drawable/icon",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public class MainActivity : AvaloniaMainActivity
{
    private const string LogTag = "ShotNoTrack";
    private AndroidCameraCaptureLauncher? _cameraLauncher;
    private AndroidAudioCaptureLauncher? _audioLauncher;
    private AndroidBrowserLauncher? _browserLauncher;
    private AndroidToastNotifier? _toastNotifier;
    private AndroidBaseOperationsLauncher? _baseOperationsLauncher;
    private AndroidHeaderKeyProtector? _headerKeyProtector;
    private AndroidHeaderKeyProtector? _simpleModeKeyProtector;
    private AndroidAccessibilityPrivacyController? _accessibilityPrivacy;
    private AndroidTapjackingProtectionController? _tapjackingProtection;
    private AndroidScreenshotProtectionController? _screenshotProtection;
    private AndroidSntexFileService? _sntexFiles;
    private AndroidDangerStressTrigger? _dangerStressTrigger;
    private AndroidShakeMonitor? _shakeMonitor;
    private ScreenOffReceiver? _screenOffReceiver;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
#if DEBUG
        global::Android.Util.Log.Info(LogTag, "MainActivity.OnCreate begin");
#endif
        // Danger Mode is never persisted; a fresh activity launch always starts with it off.
        DangerModeState.IsEnabled = false;
        base.OnCreate(savedInstanceState);
#if DEBUG
        global::Android.Util.Log.Info(LogTag, "MainActivity.OnCreate after base");
#endif

        _screenshotProtection = new AndroidScreenshotProtectionController(this);
        PlatformServices.ScreenshotProtection = _screenshotProtection;
        AndroidScreenshotProtection.ApplyCurrentPreference(this);
        _sntexFiles = new AndroidSntexFileService(this);
        PlatformServices.SntexFiles = _sntexFiles;

        _cameraLauncher = new AndroidCameraCaptureLauncher(this);
        PlatformServices.Camera = _cameraLauncher;
        _audioLauncher = new AndroidAudioCaptureLauncher(this);
        PlatformServices.AudioCapture = _audioLauncher;
        _browserLauncher = new AndroidBrowserLauncher(this);
        PlatformServices.Browser = _browserLauncher;
        _toastNotifier = new AndroidToastNotifier(this);
        PlatformServices.ToastNotifier = _toastNotifier;
        _baseOperationsLauncher = new AndroidBaseOperationsLauncher(this);
        PlatformServices.BaseOperations = _baseOperationsLauncher;
        _headerKeyProtector = new AndroidHeaderKeyProtector(this);
        PlatformServices.HeaderKeyProtector = _headerKeyProtector;
        _simpleModeKeyProtector = new AndroidHeaderKeyProtector(this, "shotnotrack_simple_buffer_v1");
        PlatformServices.SimpleModeKeyProtector = _simpleModeKeyProtector;
        _dangerStressTrigger = new AndroidDangerStressTrigger(this);
        PlatformServices.DangerStressTrigger = _dangerStressTrigger;
        _accessibilityPrivacy = new AndroidAccessibilityPrivacyController(this);
        PlatformServices.AccessibilityPrivacy = _accessibilityPrivacy;
        _tapjackingProtection = new AndroidTapjackingProtectionController(this);
        PlatformServices.TapjackingProtection = _tapjackingProtection;
        _shakeMonitor = new AndroidShakeMonitor(this, HandleDangerShake);
        RegisterScreenOffReceiver();
        global::ShotNoTrack.AppViewFactory.RefreshPlatformCapabilities();
        global::ShotNoTrack.AppViewFactory.UpdateAccessibilityPolicy();
        global::ShotNoTrack.AppViewFactory.UpdateTapjackingProtectionPolicy();
#if DEBUG
        global::Android.Util.Log.Info(LogTag, "MainActivity.OnCreate end");
#endif
    }

    private void RegisterScreenOffReceiver()
    {
        try
        {
            _screenOffReceiver = new ScreenOffReceiver(this);
            var filter = new IntentFilter(Intent.ActionScreenOff);
            if (OperatingSystem.IsAndroidVersionAtLeast(33))
            {
                RegisterReceiver(
                    _screenOffReceiver,
                    filter,
                    global::Android.Content.ReceiverFlags.NotExported);
            }
            else
            {
                // ACTION_SCREEN_OFF is a protected system broadcast on older
                // Android releases and cannot be sent by normal third-party apps;
                // the NotExported flag is only available on Android 13+. Handler
                // transitions remain idempotent.
                RegisterReceiver(_screenOffReceiver, filter);
            }
        }
        catch (Exception ex)
        {
            _screenOffReceiver = null;
#if DEBUG
            global::Android.Util.Log.Error(LogTag, "Failed to register screen-off receiver: " + ex);
#else
            _ = ex;
            global::Android.Util.Log.Error(LogTag, "Failed to register screen-off receiver.");
#endif
        }
    }

    private void ExitForDangerMode()
    {
        if (IsFinishing || IsDestroyed)
        {
            return;
        }

        AndroidDangerStress.TriggerExit(this);
    }

    protected override void OnDestroy()
    {
        _headerKeyProtector?.SetActivityDestroyed();
        _simpleModeKeyProtector?.SetActivityDestroyed();
        if (_screenOffReceiver is not null)
        {
            try
            {
                UnregisterReceiver(_screenOffReceiver);
            }
            catch
            {
                // Receiver may already have been unregistered during teardown.
            }

            _screenOffReceiver = null;
        }

        if (ReferenceEquals(PlatformServices.Camera, _cameraLauncher))
        {
            PlatformServices.Camera = null;
        }

        if (ReferenceEquals(PlatformServices.AudioCapture, _audioLauncher))
        {
            PlatformServices.AudioCapture = null;
        }

        if (ReferenceEquals(PlatformServices.Browser, _browserLauncher))
        {
            PlatformServices.Browser = null;
        }

        if (ReferenceEquals(PlatformServices.ToastNotifier, _toastNotifier))
        {
            PlatformServices.ToastNotifier = null;
        }

        if (ReferenceEquals(PlatformServices.BaseOperations, _baseOperationsLauncher))
        {
            PlatformServices.BaseOperations = null;
        }

        if (ReferenceEquals(PlatformServices.HeaderKeyProtector, _headerKeyProtector))
        {
            PlatformServices.HeaderKeyProtector = null;
        }

        if (ReferenceEquals(PlatformServices.SimpleModeKeyProtector, _simpleModeKeyProtector))
        {
            PlatformServices.SimpleModeKeyProtector = null;
        }

        if (ReferenceEquals(PlatformServices.DangerStressTrigger, _dangerStressTrigger))
        {
            PlatformServices.DangerStressTrigger = null;
        }

        if (ReferenceEquals(PlatformServices.AccessibilityPrivacy, _accessibilityPrivacy))
        {
            PlatformServices.AccessibilityPrivacy = null;
        }

        if (ReferenceEquals(PlatformServices.TapjackingProtection, _tapjackingProtection))
        {
            PlatformServices.TapjackingProtection = null;
        }

        if (ReferenceEquals(PlatformServices.ScreenshotProtection, _screenshotProtection))
        {
            PlatformServices.ScreenshotProtection = null;
        }

        if (ReferenceEquals(PlatformServices.SntexFiles, _sntexFiles))
        {
            PlatformServices.SntexFiles = null;
        }

        _shakeMonitor?.Stop();
        _shakeMonitor?.Dispose();
        _shakeMonitor = null;

        base.OnDestroy();
        global::ShotNoTrack.AppViewFactory.ReleaseMainViewModel();
    }

    private sealed class ScreenOffReceiver : BroadcastReceiver
    {
        private readonly MainActivity _activity;

        public ScreenOffReceiver(MainActivity activity)
        {
            _activity = activity;
        }

        public override void OnReceive(Context? context, Intent? intent)
        {
            if (intent?.Action != Intent.ActionScreenOff)
            {
                return;
            }

            if (DangerModeState.IsEnabled)
            {
                _activity.RunOnUiThread(_activity.ExitForDangerMode);
                return;
            }

            if (!AppPreferences.CoverTrafficOnScreenOff && !AppPreferences.FlipMtimeOnScreenOff)
            {
                return;
            }

            var handler = PlatformServices.ScreenOffMaintenanceHandler;
            if (handler is null)
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await handler();
                }
                catch
                {
                    // Screen-off maintenance is best-effort.
                }
            });
        }
    }

    protected override void OnPause()
    {
        _shakeMonitor?.Stop();
        if (DangerModeState.IsEnabled)
        {
            // Highest-frequency safe revocation: the current Activity keeps its
            // open Vault instance, but any later VM/Activity restore needs re-auth.
            global::ShotNoTrack.Core.VaultHeaderSession.Clear();
        }

        _headerKeyProtector?.SetActivityResumed(false);
        _simpleModeKeyProtector?.SetActivityResumed(false);
        base.OnPause();
    }

    protected override void OnResume()
    {
        base.OnResume();
        AndroidScreenshotProtection.ApplyCurrentPreference(this);
        _headerKeyProtector?.SetActivityResumed(true);
        _simpleModeKeyProtector?.SetActivityResumed(true);
        if (_dangerStressTrigger is not null && PlatformServices.DangerStressTrigger is null)
        {
            PlatformServices.DangerStressTrigger = _dangerStressTrigger;
        }

        if (ReferenceEquals(PlatformServices.AccessibilityPrivacy, _accessibilityPrivacy))
        {
            global::ShotNoTrack.AppViewFactory.RefreshPlatformCapabilities();
            global::ShotNoTrack.AppViewFactory.UpdateAccessibilityPolicy();
        }

        if (ReferenceEquals(PlatformServices.TapjackingProtection, _tapjackingProtection))
        {
            global::ShotNoTrack.AppViewFactory.UpdateTapjackingProtectionPolicy();
        }

        _shakeMonitor?.Start();
#if DEBUG
        global::Android.Util.Log.Info(LogTag, "MainActivity.OnResume");
#endif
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

            ExitForDangerMode();
        });
    }

    public override void OnBackPressed()
    {
        // The newly created vault's recovery key must be explicitly saved and
        // acknowledged before the user can navigate away.
        if (global::ShotNoTrack.AppViewFactory.IsRecoveryKeyDialogVisible ||
            global::ShotNoTrack.AppViewFactory.HasBlockingSntexDialog)
        {
            return;
        }

        base.OnBackPressed();
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        _cameraLauncher?.HandleActivityResult(requestCode, resultCode, data);
        _audioLauncher?.HandleActivityResult(requestCode, resultCode, data);
        _sntexFiles?.HandleActivityResult(requestCode, resultCode, data);
    }
}

