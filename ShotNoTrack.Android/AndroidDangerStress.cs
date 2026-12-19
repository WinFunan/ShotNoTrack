// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Content;
using Android.Hardware;
using Android.OS;
using ShotNoTrack.Core;
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

internal static class AndroidDangerStress
{
    private const string LogTag = "ShotNoTrack";

    /// <summary>
    /// Emergency stress exit used by screen-off, strong shake, and hold-switch
    /// release in Danger Mode: revoke the auth cache, clear the task, and kill
    /// the process so decrypted state does not remain in memory.
    /// </summary>
    public static void TriggerExit(Activity activity)
    {
        if (activity.IsFinishing || activity.IsDestroyed)
        {
            return;
        }

        VaultHeaderSession.Clear();
#if DEBUG
        global::Android.Util.Log.Info(LogTag, "Danger mode stress exit");
#endif
        // Stop any active video recording first; the task completes only after
        // CameraX finalizes and the plaintext temp file is wiped (or cleanup is
        // attempted), so the process kill below does not race with final writes.
        var videoCleanupTask = CameraActivity.EmergencyCleanupPendingVideoAsync();
        ExcludeAppTasksFromRecents(activity);
        try
        {
            // FinishAndRemoveTask finishes the whole task and asks the system to
            // remove its recents entry; FinishAffinity is kept as a fallback.
            activity.FinishAndRemoveTask();
        }
        catch
        {
            // Keep going: terminating the process must not depend on task teardown.
        }

        try
        {
            activity.FinishAffinity();
        }
        catch
        {
            // Keep going: terminating the process must not depend on task teardown.
        }

        // ExcludeFromRecents is the best-effort mitigation for launchers that
        // cache the overview card. Keep the original ~500 ms settle delay, but
        // make temp-video cleanup completion a necessary condition before
        // killing the process (overwriting a 256 MiB video can take longer than
        // a few seconds on slow flash).
        var handler = new Handler(Looper.MainLooper!);
        var killScheduled = 0;
        void KillOnce()
        {
            if (Interlocked.Exchange(ref killScheduled, 1) == 0)
            {
                handler.Post(() => Process.KillProcess(Process.MyPid()));
            }
        }

        var settleAndCleanup = Task.WhenAll(
            Task.Delay(500),
            videoCleanupTask.ContinueWith(
                _ => { },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default));
        _ = settleAndCleanup.ContinueWith(_ => KillOnce(), TaskScheduler.Default);

        // Safety valve only for a stuck filesystem/Recorder: if cleanup has not
        // completed after 30 seconds, kill anyway. Application.OnCreate always
        // sweeps leftover snt-rec-*.mp4 files on the next launch.
        _ = Task.Delay(30_000).ContinueWith(
            _ =>
            {
                if (!settleAndCleanup.IsCompleted)
                {
#if DEBUG
                    global::Android.Util.Log.Warn(
                        LogTag,
                        "Danger exit temp-video cleanup exceeded 30s safety valve; relying on startup sweep.");
#endif
                    KillOnce();
                }
            },
            TaskScheduler.Default);
    }

    private static void ExcludeAppTasksFromRecents(Activity activity)
    {
        try
        {
            activity.Intent?.AddFlags(ActivityFlags.ExcludeFromRecents);
        }
        catch
        {
            // Best-effort; AppTask.SetExcludeFromRecents below is the main path.
        }

        try
        {
            if (activity.GetSystemService(Context.ActivityService) is ActivityManager manager &&
                manager.AppTasks is { } tasks)
            {
                foreach (var task in tasks)
                {
                    try
                    {
                        task.SetExcludeFromRecents(true);
                    }
                    catch
                    {
                        // Keep going through all tasks; one OEM task wrapper may fail.
                    }
                }
            }
        }
        catch
        {
            // Recents mitigation is best-effort and must never block stress exit.
        }
    }
}

internal sealed class AndroidDangerStressTrigger : IDangerStressTrigger
{
    private readonly Activity _activity;
    private readonly Action? _beforeExit;

    public AndroidDangerStressTrigger(Activity activity, Action? beforeExit = null)
    {
        _activity = activity;
        _beforeExit = beforeExit;
    }

    public bool IsSupported => true;

    public void Trigger()
    {
        if (_activity.IsFinishing || _activity.IsDestroyed)
        {
            return;
        }

        _activity.RunOnUiThread(() =>
        {
            if (_activity.IsFinishing || _activity.IsDestroyed)
            {
                return;
            }

            try
            {
                _beforeExit?.Invoke();
            }
            catch
            {
                // Best-effort sensitive-memory cleanup before stress exit.
            }

            AndroidDangerStress.TriggerExit(_activity);
        });
    }
}

/// <summary>
/// Local accelerometer monitor for the Danger Mode enhanced-stress option.
/// No sensor data is stored or transmitted; only a strong linear acceleration
/// spike (above ~1.8 g after gravity removal) with a cooldown triggers stress.
/// </summary>
internal sealed class AndroidShakeMonitor : Java.Lang.Object, ISensorEventListener
{
    private const float Gravity = 9.80665f;
    private const float ShakeDeviationThreshold = 18.0f;
    private const long CooldownMilliseconds = 1500;

    private readonly SensorManager? _sensorManager;
    private readonly Sensor? _accelerometer;
    private readonly Action _onShake;
    private long _lastShakeAt;
    private bool _listening;

    public AndroidShakeMonitor(Context context, Action onShake)
    {
        _onShake = onShake;
        _sensorManager = context.GetSystemService(Context.SensorService) as SensorManager;
        _accelerometer = _sensorManager?.GetDefaultSensor(SensorType.Accelerometer);
    }

    public bool IsSupported => _sensorManager is not null && _accelerometer is not null;

    public void Start()
    {
        if (_listening || _sensorManager is null || _accelerometer is null)
        {
            return;
        }

        _listening = _sensorManager.RegisterListener(this, _accelerometer, SensorDelay.Game);
    }

    public void Stop()
    {
        if (!_listening || _sensorManager is null)
        {
            return;
        }

        _sensorManager.UnregisterListener(this);
        _listening = false;
    }

    public void OnAccuracyChanged(Sensor? sensor, SensorStatus accuracy)
    {
    }

    public void OnSensorChanged(SensorEvent? e)
    {
        if (!_listening || e?.Values is not { } values || values.Count < 3)
        {
            return;
        }

        if (!DangerModeState.IsEnabled || !AppPreferences.DangerEnhancedStressEnabled)
        {
            return;
        }

        var x = values[0];
        var y = values[1];
        var z = values[2];
        var magnitude = MathF.Sqrt(x * x + y * y + z * z);
        var deviation = MathF.Abs(magnitude - Gravity);
        if (deviation < ShakeDeviationThreshold)
        {
            return;
        }

        var now = SystemClock.ElapsedRealtime();
        if (now - _lastShakeAt < CooldownMilliseconds)
        {
            return;
        }

        _lastShakeAt = now;
        _onShake();
    }
}
