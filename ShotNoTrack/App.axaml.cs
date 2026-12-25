// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ShotNoTrack.ViewModels;
using ShotNoTrack.Views;

namespace ShotNoTrack;

public partial class App : Application
{
    /// <summary>
    /// Optional hook installed by the Windows desktop host before Avalonia
    /// starts. It lets the host wire platform services and window lifecycle
    /// around the shared MainWindow/MainViewModel without moving desktop code
    /// into the shared UI or Android projects.
    /// </summary>
    public static Func<MainWindow>? DesktopMainWindowFactory { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            desktop.MainWindow = DesktopMainWindowFactory?.Invoke() ?? new MainWindow
            {
                DataContext = new MainViewModel()
            };
            DesktopMainWindowFactory = null;
        }
        else if (ApplicationLifetime is IActivityApplicationLifetime singleViewFactoryApplicationLifetime)
        {
            singleViewFactoryApplicationLifetime.MainViewFactory = AppViewFactory.CreateMainView;
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleViewPlatform)
        {
            singleViewPlatform.MainView = new MainView
            {
                DataContext = new MainViewModel()
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
