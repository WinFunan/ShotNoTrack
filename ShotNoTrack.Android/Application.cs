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
        protected Application(nint javaReference, JniHandleOwnership transfer) : base(javaReference, transfer)
        {
        }

        protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
        {
            // Avalonia 12 can crash on Android before the first view is shown
            // if the compositor's diagnostic text renderer falls back to the
            // unresolved "$Default" family. Point the default at Inter, which
            // WithInterFont registers as "fonts:Inter".
            return base.CustomizeAppBuilder(builder)
                .WithInterFont()
                .With(new FontManagerOptions
                {
                    DefaultFamilyName = "fonts:Inter#Inter",
                    FontFallbacks = new[]
                    {
                        new FontFallback { FontFamily = new FontFamily("sans-serif") },
                    },
                });
        }
    }
}
