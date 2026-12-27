// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
namespace ShotNoTrack.Desktop;

/// <summary>
/// Process-wide single-instance guard for the Windows desktop host. Desktop
/// instances normally share the same container file (default vault.sntw, with
/// the CNG wrap data inline in its header), so two live processes could
/// otherwise interleave writes, delete each other's CNG keys, or keep
/// separate unlocked sessions. The mutex is per interactive session (Local\) so separate
/// Windows users remain independent.
/// </summary>
internal sealed class SingleInstanceGuard : IDisposable
{
    private const string MutexName = @"Local\ShotNoTrack_Desktop_Singleton";
    private Mutex? _mutex;
    private bool _ownsMutex;

    private SingleInstanceGuard()
    {
    }

    private SingleInstanceGuard(Mutex mutex)
    {
        _mutex = mutex;
        _ownsMutex = true;
    }

    /// <summary>
    /// Returns null when another instance already owns the mutex. On
    /// non-Windows hosts the guard is a no-op.
    /// </summary>
    public static SingleInstanceGuard? TryAcquire()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new SingleInstanceGuard();
        }

        var mutex = new Mutex(initiallyOwned: false, MutexName, out _);
        var acquired = false;
        try
        {
            acquired = mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            // The previous owner terminated without releasing the mutex; the
            // current process now owns it and may safely continue.
            acquired = true;
        }

        if (!acquired)
        {
            mutex.Dispose();
            return null;
        }

        return new SingleInstanceGuard(mutex);
    }

    public void Dispose()
    {
        var mutex = _mutex;
        if (mutex is null)
        {
            return;
        }

        _mutex = null;
        if (_ownsMutex)
        {
            _ownsMutex = false;
            try
            {
                mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Best-effort release if the owning thread already exited.
            }
        }

        mutex.Dispose();
    }
}
