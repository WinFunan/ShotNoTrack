// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Media;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.App;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using ShotNoTrack.Core;
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

[Activity(
    Label = "Shot No Track",
    Theme = "@style/MyTheme.NoActionBar",
    Exported = false,
    ConfigurationChanges = global::Android.Content.PM.ConfigChanges.Orientation |
                           global::Android.Content.PM.ConfigChanges.ScreenSize |
                           global::Android.Content.PM.ConfigChanges.UiMode)]
public sealed class AudioRecordActivity : AppCompatActivity
{
    public const string ExtraBaseCount = "shotnotrack.audio.base_count";
    public const string ExtraSlotsPerBase = "shotnotrack.audio.slots_per_base";
    public const string ExtraSlotBodySize = "shotnotrack.audio.slot_body_size";
    public const string ExtraBaseIndex = "shotnotrack.audio.base_index";
    public const string ExtraSlotIndex = "shotnotrack.audio.slot_index";
    public const string ExtraMaxSlots = "shotnotrack.audio.max_slots";
    public const string ExtraHideTargetSelectors = "shotnotrack.audio.hide_targets";

    private const int RecordAudioPermissionRequest = 0x415544; // "AUD"
    private const int AudioBitrate = 64_000;
    // Conservative budget estimate (~96 kbps) above the 64 kbps AAC bitrate,
    // leaving room for MP4 container overhead so auto-stop stays within slots.
    private const int BudgetBytesPerSecond = 12_000;

    private bool _recording;
    private bool _finishing;
    private bool _permissionGranted;
    private int _baseIndex;
    private int _slotIndex;
    private int _maxSlots;
    private int _slotBodySize;
    private int _maxDurationMs;
    private long _startedAtMs;
    private MediaRecorder? _recorder;
    private string? _tempPath;
    private Handler? _timerHandler;

    private TextView? _budgetText;
    private TextView? _timerText;
    private TextView? _statusText;
    private Button? _startButton;
    private Button? _stopButton;
    private Button? _cancelButton;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        AndroidScreenshotProtection.ApplyCurrentPreference(this);
        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);

        var intent = Intent;
        var baseCount = Math.Clamp(intent?.GetIntExtra(ExtraBaseCount, 1) ?? 1, 1, VaultLayout.MaxBaseCount);
        var slotsPerBase = Math.Clamp(intent?.GetIntExtra(ExtraSlotsPerBase, 1) ?? 1, 1, VaultLayout.MaxSlotsPerBase);
        const int fallbackSlotBodySize = 2 * 1024 * 1024;
        _slotBodySize = Math.Clamp(
            intent?.GetIntExtra(ExtraSlotBodySize, fallbackSlotBodySize) ?? fallbackSlotBodySize,
            VaultLayout.MinSlotBodySize,
            VaultLayout.MaxSlotBodySize);
        _baseIndex = Math.Clamp(intent?.GetIntExtra(ExtraBaseIndex, 0) ?? 0, 0, baseCount - 1);
        _slotIndex = Math.Clamp(intent?.GetIntExtra(ExtraSlotIndex, 0) ?? 0, 0, slotsPerBase - 1);
        _maxSlots = Math.Clamp(intent?.GetIntExtra(ExtraMaxSlots, 1) ?? 1, 1, slotsPerBase);
        var hideTargets = intent?.GetBooleanExtra(ExtraHideTargetSelectors, false) ?? false;

        var bytesBudget = (long)_maxSlots * _slotBodySize;
        var rawDurationMs = bytesBudget * 1000 / BudgetBytesPerSecond;
        _maxDurationMs = (int)Math.Clamp(rawDurationMs, 1000, 60 * 60 * 1000);

        Title = Localization.Current.AudioRecorderTitle;
        BuildUi(hideTargets);
        AndroidAccessibilityPrivacy.ApplyCurrentPreferenceToNonOobeActivity(this);
        AndroidTapjackingProtection.ApplyCurrentPreferenceToActivity(this);

        if (ContextCompat.CheckSelfPermission(this, global::Android.Manifest.Permission.RecordAudio) != Permission.Granted)
        {
            ActivityCompat.RequestPermissions(
                this,
                new[] { global::Android.Manifest.Permission.RecordAudio },
                RecordAudioPermissionRequest);
        }
        else
        {
            _permissionGranted = true;
            UpdateUi();
        }
    }

    protected override void OnResume()
    {
        base.OnResume();
        AndroidScreenshotProtection.ApplyCurrentPreference(this);
        AndroidAccessibilityPrivacy.ApplyCurrentPreferenceToNonOobeActivity(this);
        AndroidTapjackingProtection.ApplyCurrentPreferenceToActivity(this);
    }

    public override void OnRequestPermissionsResult(
        int requestCode,
        string[] permissions,
        Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode != RecordAudioPermissionRequest)
        {
            return;
        }

        _permissionGranted = grantResults.Length > 0 && grantResults[0] == Permission.Granted;
        if (!_permissionGranted)
        {
            SetStatus(Localization.Current.AudioRecorderPermissionDenied);
        }
        else
        {
            SetStatus(Localization.Current.AudioRecorderIdleStatus);
        }

        UpdateUi();
    }

    protected override void OnPause()
    {
        if (_recording && !_finishing)
        {
            DiscardRecordingAndClose();
        }

        base.OnPause();
    }

    public override void OnBackPressed()
    {
        if (_recording || _finishing)
        {
            DiscardRecordingAndClose();
            return;
        }

        CancelAndClose();
    }

    protected override void OnDestroy()
    {
        StopTimer();
        ReleaseRecorder();
        CleanupTempFile();
        base.OnDestroy();
    }

    private void BuildUi(bool hideTargets)
    {
        var localization = Localization.Current;
        var scroll = new ScrollView(this);
        scroll.FillViewport = true;
        scroll.SetBackgroundColor(Color.ParseColor("#FF141415"));

        var root = new LinearLayout(this) { Orientation = global::Android.Widget.Orientation.Vertical };
        root.SetGravity(GravityFlags.CenterHorizontal);
        root.SetPadding(Dp(24), Dp(36), Dp(24), Dp(24));
        scroll.AddView(root, new ViewGroup.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent));

        var brand = new TextView(this)
        {
            Text = "SHOT NO TRACK",
            Gravity = GravityFlags.CenterHorizontal,
        };
        brand.SetTextColor(Color.ParseColor("#FFA1A1AA"));
        brand.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 11);
        root.AddView(brand, MatchWrap(bottomMarginDp: 12));

        var title = new TextView(this)
        {
            Text = localization.AudioRecorderTitle,
            Gravity = GravityFlags.CenterHorizontal,
        };
        title.SetTextColor(Color.ParseColor("#FFFAFAFA"));
        title.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 26);
        title.SetTypeface(Typeface.Default, TypefaceStyle.Bold);
        root.AddView(title, MatchWrap(bottomMarginDp: 8));

        _budgetText = new TextView(this)
        {
            Text = localization.AudioRecorderBudgetInfo(
                hideTargets,
                _baseIndex,
                _slotIndex,
                _maxSlots,
                FormatDuration(_maxDurationMs)),
            Gravity = GravityFlags.CenterHorizontal,
        };
        _budgetText.SetTextColor(Color.ParseColor("#FFB4B4BD"));
        _budgetText.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 13);
        root.AddView(_budgetText, MatchWrap(bottomMarginDp: 28));

        _timerText = new TextView(this)
        {
            Text = $"00:00 / {FormatDuration(_maxDurationMs)}",
            Gravity = GravityFlags.CenterHorizontal,
            Typeface = Typeface.Monospace,
        };
        _timerText.SetTextColor(Color.ParseColor("#FFFAFAFA"));
        _timerText.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 34);
        root.AddView(_timerText, MatchWrap(bottomMarginDp: 12));

        _statusText = new TextView(this)
        {
            Text = localization.AudioRecorderIdleStatus,
            Gravity = GravityFlags.CenterHorizontal,
        };
        _statusText.SetTextColor(Color.ParseColor("#FFA1A1AA"));
        _statusText.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 13);
        root.AddView(_statusText, MatchWrap(bottomMarginDp: 28));

        _startButton = CreateActionButton(
            localization.AudioRecorderStartButton,
            "#FF2D6CDF",
            "#FFFFFFFF",
            strokeColor: null);
        _startButton.Click += (_, _) => StartRecording();
        root.AddView(_startButton, ButtonLayout(bottomMarginDp: 12));

        _stopButton = CreateActionButton(
            localization.AudioRecorderStopButton,
            "#FFC0392B",
            "#FFFFFFFF",
            strokeColor: null);
        _stopButton.Click += (_, _) => _ = StopAndSaveAsync();
        root.AddView(_stopButton, ButtonLayout(bottomMarginDp: 12));

        _cancelButton = CreateActionButton(
            localization.CancelButton,
            "#00000000",
            "#FFD4D4D8",
            strokeColor: "#33FFFFFF");
        _cancelButton.Click += (_, _) => CancelAndClose();
        root.AddView(_cancelButton, ButtonLayout(bottomMarginDp: 0));

        SetContentView(scroll);
        UpdateUi();
    }

    private void UpdateUi()
    {
        if (_startButton is not null)
        {
            _startButton.Visibility = _recording || _finishing ? ViewStates.Gone : ViewStates.Visible;
            _startButton.Enabled = _permissionGranted && !_recording && !_finishing;
        }

        if (_stopButton is not null)
        {
            _stopButton.Visibility = _recording && !_finishing ? ViewStates.Visible : ViewStates.Gone;
            _stopButton.Enabled = _recording && !_finishing;
        }

        if (_cancelButton is not null)
        {
            _cancelButton.Enabled = !_finishing;
        }
    }

    private void StartRecording()
    {
        if (_recording || _finishing || !_permissionGranted)
        {
            return;
        }

        var directory = CacheDir?.AbsolutePath ?? FilesDir?.AbsolutePath;
        if (string.IsNullOrWhiteSpace(directory))
        {
            SetStatus(Localization.Current.AudioRecorderStartFailed);
            return;
        }

        var path = System.IO.Path.Combine(directory, $"snt-audio-{Guid.NewGuid():N}.m4a");
        MediaRecorder? recorder = null;
        try
        {
            Directory.CreateDirectory(directory);
            recorder = CreateMediaRecorder();
            recorder.SetAudioSource(AudioSource.Mic);
            recorder.SetOutputFormat(OutputFormat.Mpeg4);
            recorder.SetAudioEncoder(AudioEncoder.Aac);
            recorder.SetAudioSamplingRate(44_100);
            recorder.SetAudioChannels(1);
            recorder.SetAudioEncodingBitRate(AudioBitrate);
            recorder.SetOutputFile(path);
            recorder.Prepare();
            recorder.Start();

            _recorder = recorder;
            _tempPath = path;
            _recording = true;
            _startedAtMs = SystemClock.ElapsedRealtime();
            SetStatus(Localization.Current.AudioRecorderRecordingStatus);
            UpdateUi();
            StartTimer();
        }
        catch
        {
            try
            {
                recorder?.Reset();
                recorder?.Release();
            }
            catch
            {
                // Best-effort recorder cleanup.
            }

            AndroidVideoTempCleanup.OverwriteAndDeleteFile(path);
            _recorder = null;
            _tempPath = null;
            _recording = false;
            SetStatus(Localization.Current.AudioRecorderStartFailed);
            UpdateUi();
        }
    }

    private async Task StopAndSaveAsync()
    {
        if (!_recording || _finishing)
        {
            return;
        }

        _finishing = true;
        _recording = false;
        StopTimer();
        SetStatus(Localization.Current.AudioRecorderSavingStatus);
        UpdateUi();

        var path = _tempPath;
        _tempPath = null;
        var stoppedCleanly = true;
        try
        {
            _recorder?.Stop();
        }
        catch
        {
            stoppedCleanly = false;
        }
        finally
        {
            ReleaseRecorder();
        }

        if (!stoppedCleanly || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                AndroidVideoTempCleanup.OverwriteAndDeleteFile(path);
            }

            FailSave();
            return;
        }

        try
        {
            var maxBytes = Math.Min(long.MaxValue / 2, (long)_maxSlots * _slotBodySize);
            var bytes = await Task.Run(() =>
            {
                var length = new FileInfo(path).Length;
                if (length <= 0 || length > maxBytes || length > int.MaxValue)
                {
                    AndroidVideoTempCleanup.OverwriteAndDeleteFile(path);
                    return null;
                }

                var data = File.ReadAllBytes(path);
                AndroidVideoTempCleanup.OverwriteAndDeleteFile(path);
                return data;
            });

            if (bytes is null || bytes.Length == 0)
            {
                FailSave();
                return;
            }

            AudioCaptureBridge.PendingData = bytes;
            AudioCaptureBridge.PendingBaseIndex = _baseIndex;
            AudioCaptureBridge.PendingSlotIndex = _slotIndex;
            AudioCaptureBridge.PendingMaxSlots = _maxSlots;
            SetResult(Result.Ok);
            Finish();
        }
        catch
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                AndroidVideoTempCleanup.OverwriteAndDeleteFile(path);
            }

            FailSave();
        }
    }

    private void FailSave()
    {
        _finishing = false;
        SetStatus(Localization.Current.AudioRecorderSaveFailed);
        if (_timerText is not null)
        {
            _timerText.Text = $"00:00 / {FormatDuration(_maxDurationMs)}";
        }

        UpdateUi();
    }

    private void CancelAndClose()
    {
        if (_finishing)
        {
            return;
        }

        StopTimer();
        ReleaseRecorder();
        CleanupTempFile();
        _recording = false;
        SetResult(Result.Canceled);
        Finish();
    }

    private void DiscardRecordingAndClose()
    {
        _finishing = true;
        StopTimer();
        ReleaseRecorder();
        CleanupTempFile();
        _recording = false;
        SetResult(Result.Canceled);
        Finish();
    }

    private void StartTimer()
    {
        StopTimer();
        var handler = new Handler(Looper.MainLooper!);
        _timerHandler = handler;
        UpdateTimer();
    }

    private void UpdateTimer()
    {
        if (!_recording || _finishing)
        {
            return;
        }

        var elapsedMs = Math.Max(0L, SystemClock.ElapsedRealtime() - _startedAtMs);
        if (_timerText is not null)
        {
            _timerText.Text = $"{FormatDuration(elapsedMs)} / {FormatDuration(_maxDurationMs)}";
        }

        if (elapsedMs >= _maxDurationMs)
        {
            _ = StopAndSaveAsync();
            return;
        }

        _timerHandler?.PostDelayed(new RunnableAction(UpdateTimer), 200);
    }

    private void StopTimer()
    {
        var handler = _timerHandler;
        _timerHandler = null;
        handler?.RemoveCallbacksAndMessages(null);
    }

    private void ReleaseRecorder()
    {
        var recorder = _recorder;
        _recorder = null;
        if (recorder is null)
        {
            return;
        }

        try
        {
            recorder.Reset();
        }
        catch
        {
            // Best-effort reset after a stop failure.
        }

        try
        {
            recorder.Release();
        }
        catch
        {
            // Best-effort release.
        }
    }

    private void CleanupTempFile()
    {
        var path = _tempPath;
        _tempPath = null;
        if (!string.IsNullOrWhiteSpace(path))
        {
            AndroidVideoTempCleanup.OverwriteAndDeleteFile(path);
        }
    }

    private void SetStatus(string text)
    {
        if (_statusText is not null)
        {
            _statusText.Text = text;
        }
    }

    private MediaRecorder CreateMediaRecorder()
    {
#pragma warning disable CS0618, CA1422
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            return new MediaRecorder(this);
        }

        return new MediaRecorder();
#pragma warning restore CS0618, CA1422
    }

    private Button CreateActionButton(string text, string fillColor, string textColor, string? strokeColor)
    {
        var button = new Button(this)
        {
            Text = text,
            Gravity = GravityFlags.Center,
        };
        button.SetAllCaps(false);
        button.SetTextColor(Color.ParseColor(textColor));
        button.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 15);
        button.Background = CreateRoundedDrawable(fillColor, 14, strokeColor);
        button.SetPadding(Dp(16), Dp(10), Dp(16), Dp(10));
        return button;
    }

    private GradientDrawable CreateRoundedDrawable(string fillColor, int cornerRadiusDp, string? strokeColor)
    {
        var drawable = new GradientDrawable();
        drawable.SetColor(Color.ParseColor(fillColor));
        drawable.SetCornerRadius(Dp(cornerRadiusDp));
        if (!string.IsNullOrWhiteSpace(strokeColor))
        {
            drawable.SetStroke(Dp(1), Color.ParseColor(strokeColor));
        }

        return drawable;
    }

    private LinearLayout.LayoutParams MatchWrap(int bottomMarginDp = 0)
    {
        var layout = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent);
        layout.BottomMargin = Dp(bottomMarginDp);
        return layout;
    }

    private LinearLayout.LayoutParams ButtonLayout(int bottomMarginDp)
    {
        var layout = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            Dp(52));
        layout.BottomMargin = Dp(bottomMarginDp);
        return layout;
    }

    private int Dp(int value)
        => (int)(value * (Resources?.DisplayMetrics?.Density ?? 1f));

    private static string FormatDuration(long milliseconds)
    {
        var totalSeconds = Math.Max(0L, milliseconds) / 1000;
        var hours = totalSeconds / 3600;
        var minutes = totalSeconds % 3600 / 60;
        var seconds = totalSeconds % 60;
        return hours > 0
            ? $"{hours}:{minutes:00}:{seconds:00}"
            : $"{minutes:00}:{seconds:00}";
    }

    private sealed class RunnableAction : Java.Lang.Object, Java.Lang.IRunnable
    {
        private readonly Action _action;

        public RunnableAction(Action action)
        {
            _action = action;
        }

        public void Run() => _action();
    }
}
