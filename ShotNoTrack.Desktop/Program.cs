// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Avalonia;
using ShotNoTrack.Services;

namespace ShotNoTrack.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        PlatformServices.IsDesktopPlatform = true;
        PlatformServices.PlatformDisplayName = "Windows";

        using var runtime = new DesktopRuntime();
        runtime.RegisterServices();
        App.DesktopMainWindowFactory = runtime.CreateMainWindow;

        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            runtime.Dispose();
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
