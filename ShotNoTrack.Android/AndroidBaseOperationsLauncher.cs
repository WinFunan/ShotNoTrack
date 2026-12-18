// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Content;
using ShotNoTrack.Services;

namespace ShotNoTrack.Android;

public sealed class AndroidBaseOperationsLauncher : IBaseOperationsLauncher
{
    private readonly Activity _activity;

    public AndroidBaseOperationsLauncher(Activity activity)
    {
        _activity = activity;
    }

    public bool IsSupported => true;

    public void Open(BaseOperationsContext context)
    {
        BaseOperationsBridge.SetPending(context);
        try
        {
            var intent = new Intent(_activity, typeof(BaseOperationsActivity));
            _activity.StartActivity(intent);
        }
        catch
        {
            BaseOperationsBridge.DisposePending();
            throw;
        }
    }
}
