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
                global::Android.Util.Log.Error(LogTag, "Managed exception: " + args.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
                global::Android.Util.Log.Error(LogTag, "Unhandled exception: " + args.ExceptionObject);
        }

        public override void OnCreate()
        {
            global::Android.Util.Log.Info(LogTag, "Application.OnCreate begin");
            base.OnCreate();
            global::Android.Util.Log.Info(LogTag, "Application.OnCreate end");
        }

        protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
        {
            global::Android.Util.Log.Info(LogTag, "CustomizeAppBuilder begin");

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

            global::Android.Util.Log.Info(LogTag, "CustomizeAppBuilder end");
            return result;
        }
    }
}

