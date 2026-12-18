// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;

namespace ShotNoTrack.ViewModels;

public sealed class SecureKeyboardKey
{
    public SecureKeyboardKey(string label, Action action)
    {
        Label = label;
        Command = new RelayCommand(action);
    }

    public string Label { get; }

    public ICommand Command { get; }
}

public sealed class SecureKeyboardRow
{
    public ObservableCollection<SecureKeyboardKey> Keys { get; } = new();
}
