// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Avalonia.Controls;
using ShotNoTrack.ViewModels;
using ShotNoTrack.Views;

namespace ShotNoTrack;

/// <summary>
/// One-shot view routing for AvaloniaMainActivity instances. The main Activity
/// uses the default MainView; the child base-operations Activity installs an
/// override immediately before base.OnCreate so Avalonia creates its view.
/// </summary>
public static class AppViewFactory
{
    public static Func<Control>? Override { get; set; }

    public static Control CreateMainView()
    {
        var factory = Override;
        Override = null;
        return factory is not null
            ? factory()
            : new MainView { DataContext = new MainViewModel() };
    }
}
