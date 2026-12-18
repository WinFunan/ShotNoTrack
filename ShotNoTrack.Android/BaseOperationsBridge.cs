// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

/// <summary>
/// In-process hand-off of the unlocked vault/session from MainActivity to the
/// base-operations child Activity. Both activities live in the same process.
/// </summary>
internal static class BaseOperationsBridge
{
    private static BaseOperationsContext? _pending;

    public static bool HasPending => _pending is not null;

    public static void SetPending(BaseOperationsContext context)
    {
        Interlocked.Exchange(ref _pending, context)?.Dispose();
    }

    public static BaseOperationsContext? Take()
        => Interlocked.Exchange(ref _pending, null);

    public static void DisposePending()
        => Interlocked.Exchange(ref _pending, null)?.Dispose();
}
