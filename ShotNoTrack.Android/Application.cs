// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Avalonia.Media;

namespace ShotNoTrack.Android
{
    [Application]
    public class Application : AvaloniaAndroidApplication<App>
    {
        private const string LogTag = "ShotNoTrack";

        protected Application(nint javaReference, JniHandleOwnership transfer) : base(javaReference, transfer)
        {
            AndroidEnvironment.UnhandledExceptionRaiser += (_, args) =>
            {
#if DEBUG
                global::Android.Util.Log.Error(LogTag, "Managed exception: " + args.Exception);
#else
                _ = args;
                global::Android.Util.Log.Error(LogTag, "Unhandled managed exception.");
#endif
            };
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            {
#if DEBUG
                global::Android.Util.Log.Error(LogTag, "Unhandled exception: " + args.ExceptionObject);
#else
                _ = args;
                global::Android.Util.Log.Error(LogTag, "Unhandled managed exception.");
#endif
            };
        }

        public override void OnCreate()
        {
#if DEBUG
            global::Android.Util.Log.Info(LogTag, "Application.OnCreate begin");
#endif
            base.OnCreate();
            // Remove any plaintext video temp files / local auto-unlock temp files
            // left by a crash, force-stop, or process death before the user can
            // use the app again.
            AndroidVideoTempCleanup.SweepOrphanedFiles(this);
            global::ShotNoTrack.Services.LocalAutoUnlockStore.CleanupStaleTempFile();
#if DEBUG
            global::Android.Util.Log.Info(LogTag, "Application.OnCreate end");
#endif
        }

        protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
        {
#if DEBUG
            global::Android.Util.Log.Info(LogTag, "CustomizeAppBuilder begin");
#endif

            // Use the Android system family as the default. The compositor's
            // diagnostic text renderer can otherwise try to resolve the
            // unresolved "$Default" family before the font system is ready.
            // Inter stays registered for theme usage.
            var result = base.CustomizeAppBuilder(builder)
                // EGL surface recreation can stay black after background/foreground
                // transitions on some Android 10 devices (observed on vivo PD1829).
                // Use Avalonia's software framebuffer backend instead.
                .With(new AndroidPlatformOptions
                {
                    RenderingMode = new[] { AndroidRenderingMode.Software },
                })
                .WithInterFont()
                .With(new FontManagerOptions
                {
                    DefaultFamilyName = "sans-serif",
                    FontFallbacks = new[]
                    {
                        new FontFallback { FontFamily = new FontFamily("sans-serif") },
                    },
                });

#if DEBUG
            global::Android.Util.Log.Info(LogTag, "CustomizeAppBuilder end");
#endif
            return result;
        }
    }
}

