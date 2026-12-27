// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ShotNoTrack.Services;

namespace ShotNoTrack.Desktop;

/// <summary>
/// Opens the in-app vault container chooser (folder + customizable file name).
/// Deliberately does not use the Windows Shell/common item dialog, because that
/// dialog records visited folders in ComDlg32 MRU/LastVisited history and would
/// expose the vault container directory. This picker keeps no history and
/// writes nothing to disk or logs.
/// </summary>
internal sealed class DesktopVaultLocationPicker : IVaultLocationPicker
{
    private readonly Func<Window?> _ownerProvider;
    private bool _isOpen;

    public DesktopVaultLocationPicker(Func<Window?> ownerProvider)
    {
        _ownerProvider = ownerProvider;
    }

    public bool IsSupported => OperatingSystem.IsWindows();

    public async Task<string?> PickVaultPathAsync(string? initialVaultPath)
    {
        if (!IsSupported || _isOpen)
        {
            return null;
        }

        var owner = _ownerProvider();
        if (owner is null)
        {
            return null;
        }

        _isOpen = true;
        VaultLocationPickerWindow? window = null;
        try
        {
            window = new VaultLocationPickerWindow(initialVaultPath, owner.Icon);
            DesktopWindowLayout.FitToWorkingArea(window, owner);
            DesktopWindowSecurity.ConfigureWindow(window);
            await window.ShowDialog(owner);
            return window.SelectedPath;
        }
        catch
        {
            if (window is not null)
            {
                try
                {
                    window.Close();
                }
                catch
                {
                    // Best-effort cleanup when the picker fails.
                }
            }

            return null;
        }
        finally
        {
            _isOpen = false;
        }
    }
}

internal sealed class VaultLocationPickerWindow : Window
{
    private readonly Localization _loc = Localization.Current;
    private readonly TextBox _pathBox = new();
    private readonly TextBox _fileNameBox = new();
    private readonly ComboBox _driveCombo = new();
    private readonly ListBox _folderList = new();
    private readonly Button _goButton = new();
    private readonly Button _upButton = new();
    private readonly Button _openSelectedButton = new();
    private readonly Button _selectButton = new();
    private readonly Button _cancelButton = new();
    private readonly TextBlock _statusText = new();
    private DriveEntry[] _drives = Array.Empty<DriveEntry>();
    private List<string> _folders = new();
    private string _currentDirectory = string.Empty;
    private bool _suppressDriveSelection;
    private bool _suppressFolderSelection;

    public string? SelectedPath { get; private set; }

    public VaultLocationPickerWindow(string? initialVaultPath, WindowIcon? icon)
    {
        Title = _loc.VaultLocationPickerTitle;
        Icon = icon;
        Width = 620;
        Height = 640;
        MinWidth = 460;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.Parse("#FF141414"));
        Content = BuildContent();

        LoadDrives();
        var (directory, fileName) = ResolveInitialLocation(initialVaultPath);
        _fileNameBox.Text = fileName;
        NavigateTo(directory, updatePathBox: true);
    }

    private Control BuildContent()
    {
        var root = new Grid
        {
            Margin = new Thickness(16),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*,Auto,Auto"),
        };

        var hint = new TextBlock
        {
            Text = _loc.VaultLocationPickerHint,
            Foreground = new SolidColorBrush(Color.Parse("#B0B0B0")),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10),
        };
        Grid.SetRow(hint, 0);
        root.Children.Add(hint);

        var driveRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 8,
            Margin = new Thickness(0, 0, 0, 8),
        };
        driveRow.Children.Add(new TextBlock
        {
            Text = _loc.VaultLocationPickerDrivesLabel,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center,
        });
        _driveCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
        _driveCombo.SelectionChanged += OnDriveSelectionChanged;
        Grid.SetColumn(_driveCombo, 1);
        driveRow.Children.Add(_driveCombo);
        _upButton.Content = _loc.VaultLocationPickerUpButton;
        _upButton.Click += (_, _) => GoUp();
        Grid.SetColumn(_upButton, 2);
        driveRow.Children.Add(_upButton);
        Grid.SetRow(driveRow, 1);
        root.Children.Add(driveRow);

        var pathRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8,
            Margin = new Thickness(0, 0, 0, 8),
        };
        _pathBox.PlaceholderText = _loc.VaultLocationPickerPathLabel;
        _pathBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                NavigateTo(_pathBox.Text, updatePathBox: true);
                e.Handled = true;
            }
        };
        pathRow.Children.Add(_pathBox);
        _goButton.Content = _loc.VaultLocationPickerGoButton;
        _goButton.Click += (_, _) => NavigateTo(_pathBox.Text, updatePathBox: true);
        Grid.SetColumn(_goButton, 1);
        pathRow.Children.Add(_goButton);
        Grid.SetRow(pathRow, 2);
        root.Children.Add(pathRow);

        var fileNameRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 8,
            Margin = new Thickness(0, 0, 0, 8),
        };
        fileNameRow.Children.Add(new TextBlock
        {
            Text = _loc.VaultLocationPickerFileNameLabel,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 4, 0, 0),
        });
        var fileNamePanel = new StackPanel { Spacing = 4 };
        _fileNameBox.Text = VaultLocationStore.VaultFileName;
        _fileNameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                SelectCurrentLocation();
                e.Handled = true;
            }
        };
        fileNamePanel.Children.Add(_fileNameBox);
        fileNamePanel.Children.Add(new TextBlock
        {
            Text = _loc.VaultLocationPickerFileNameHint,
            Foreground = new SolidColorBrush(Color.Parse("#B0B0B0")),
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
        });
        Grid.SetColumn(fileNamePanel, 1);
        fileNameRow.Children.Add(fileNamePanel);
        Grid.SetRow(fileNameRow, 3);
        root.Children.Add(fileNameRow);

        var listBorder = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#FF1E1E1E")),
            BorderBrush = new SolidColorBrush(Color.Parse("#33FFFFFF")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(4),
        };
        _folderList.Background = Brushes.Transparent;
        _folderList.Foreground = Brushes.White;
        _folderList.SelectionChanged += (_, _) => UpdateOpenSelectedEnabled();
        _folderList.DoubleTapped += (_, _) => OpenSelectedFolder();
        listBorder.Child = _folderList;
        Grid.SetRow(listBorder, 4);
        root.Children.Add(listBorder);

        _statusText.Foreground = new SolidColorBrush(Color.Parse("#FFFFB74D"));
        _statusText.FontSize = 12;
        _statusText.TextWrapping = TextWrapping.Wrap;
        _statusText.Margin = new Thickness(0, 8, 0, 0);
        Grid.SetRow(_statusText, 5);
        root.Children.Add(_statusText);

        var buttons = new WrapPanel
        {
            Margin = new Thickness(0, 10, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        _openSelectedButton.Content = _loc.VaultLocationPickerOpenSelectedButton;
        _openSelectedButton.IsEnabled = false;
        _openSelectedButton.Margin = new Thickness(0, 0, 8, 0);
        _openSelectedButton.Click += (_, _) => OpenSelectedFolder();
        buttons.Children.Add(_openSelectedButton);

        _selectButton.Content = _loc.VaultLocationPickerSelectButton;
        _selectButton.Background = new SolidColorBrush(Color.Parse("#FF2D6CDF"));
        _selectButton.Foreground = Brushes.White;
        _selectButton.Margin = new Thickness(0, 0, 8, 0);
        _selectButton.Click += (_, _) => SelectCurrentLocation();
        buttons.Children.Add(_selectButton);

        _cancelButton.Content = _loc.CancelButton;
        _cancelButton.Click += (_, _) =>
        {
            SelectedPath = null;
            Close();
        };
        buttons.Children.Add(_cancelButton);
        Grid.SetRow(buttons, 6);
        root.Children.Add(buttons);

        return root;
    }

    private void SelectCurrentLocation()
    {
        if (!VaultLocationStore.TryCombineFolderAndFileName(
                _currentDirectory,
                _fileNameBox.Text,
                out var fullPath,
                out var error))
        {
            _statusText.Text = error == VaultLocationPathError.InvalidFileName
                ? _loc.VaultLocationPickerInvalidFileName
                : _loc.VaultLocationPickerInvalidPath;
            return;
        }

        SelectedPath = fullPath;
        Close();
    }

    private (string Directory, string FileName) ResolveInitialLocation(string? initialVaultPath)
    {
        var fileName = VaultLocationStore.VaultFileName;
        string? directory = null;
        if (!string.IsNullOrWhiteSpace(initialVaultPath))
        {
            try
            {
                var raw = initialVaultPath.Trim().Trim('"');
                var full = Path.GetFullPath(raw);
                if (Directory.Exists(full))
                {
                    directory = full;
                }
                else if (!Path.EndsInDirectorySeparator(raw))
                {
                    var parent = Path.GetDirectoryName(full);
                    var name = Path.GetFileName(full);
                    if (!string.IsNullOrWhiteSpace(parent) &&
                        Directory.Exists(parent) &&
                        VaultLocationStore.TryCombineFolderAndFileName(parent, name, out var existingPath, out _))
                    {
                        directory = parent;
                        fileName = Path.GetFileName(existingPath);
                    }
                }
            }
            catch
            {
                // Fall back to a neutral location and the default file name.
            }
        }

        return (ResolveInitialDirectory(directory), fileName);
    }

    private string ResolveInitialDirectory(string? initialDirectory)
    {
        if (!string.IsNullOrWhiteSpace(initialDirectory))
        {
            try
            {
                var full = Path.GetFullPath(initialDirectory);
                if (Directory.Exists(full))
                {
                    return full;
                }
            }
            catch
            {
                // Fall back to a neutral location.
            }
        }

        foreach (var special in new[]
                 {
                     Environment.SpecialFolder.UserProfile,
                     Environment.SpecialFolder.DesktopDirectory,
                     Environment.SpecialFolder.MyDocuments,
                 })
        {
            try
            {
                var candidate = Environment.GetFolderPath(special);
                if (!string.IsNullOrWhiteSpace(candidate) && Directory.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
                // Try the next neutral starting location.
            }
        }

        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory);
            if (!string.IsNullOrWhiteSpace(root) && Directory.Exists(root))
            {
                return root;
            }
        }
        catch
        {
            // Fall through to current directory.
        }

        return Directory.GetCurrentDirectory();
    }

    private void LoadDrives()
    {
        var drives = new List<DriveEntry>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady)
                    {
                        continue;
                    }

                    var label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? string.Empty : $" ({drive.VolumeLabel})";
                    drives.Add(new DriveEntry($"{drive.Name}{label}", drive.RootDirectory.FullName));
                }
                catch
                {
                    // Skip drives whose properties are unavailable.
                }
            }
        }
        catch
        {
            // Keep the drive combo empty; the path textbox still works.
        }

        _drives = drives.ToArray();
        _suppressDriveSelection = true;
        try
        {
            _driveCombo.ItemsSource = _drives.Select(d => d.Display).ToArray();
            _driveCombo.SelectedIndex = -1;
        }
        finally
        {
            _suppressDriveSelection = false;
        }
    }

    private void OnDriveSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressDriveSelection)
        {
            return;
        }

        var index = _driveCombo.SelectedIndex;
        if (index >= 0 && index < _drives.Length)
        {
            NavigateTo(_drives[index].Root, updatePathBox: true);
        }
    }

    private void SyncDriveSelection()
    {
        var bestIndex = -1;
        var bestLength = -1;
        for (var i = 0; i < _drives.Length; i++)
        {
            var root = _drives[i].Root;
            if (_currentDirectory.StartsWith(root, StringComparison.OrdinalIgnoreCase) && root.Length > bestLength)
            {
                bestIndex = i;
                bestLength = root.Length;
            }
        }

        _suppressDriveSelection = true;
        try
        {
            _driveCombo.SelectedIndex = bestIndex;
        }
        finally
        {
            _suppressDriveSelection = false;
        }
    }

    private void NavigateTo(string? input, bool updatePathBox)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return;
        }

        string candidate;
        try
        {
            candidate = Path.GetFullPath(input.Trim().Trim('"'));
            if (File.Exists(candidate))
            {
                var fileName = Path.GetFileName(candidate);
                if (!string.IsNullOrWhiteSpace(fileName))
                {
                    _fileNameBox.Text = fileName;
                }

                candidate = Path.GetDirectoryName(candidate) ?? candidate;
            }
        }
        catch
        {
            _statusText.Text = _loc.VaultLocationPickerInvalidPath;
            return;
        }

        if (!Directory.Exists(candidate))
        {
            _statusText.Text = _loc.VaultLocationPickerInvalidPath;
            return;
        }

        _currentDirectory = candidate;
        if (updatePathBox)
        {
            _pathBox.Text = candidate;
        }

        _statusText.Text = string.Empty;
        PopulateFolders();
        SyncDriveSelection();
    }

    private void PopulateFolders()
    {
        var folders = new List<string>();
        try
        {
            var options = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = false,
                AttributesToSkip = 0,
            };
            foreach (var directory in Directory.EnumerateDirectories(_currentDirectory, "*", options))
            {
                try
                {
                    if (!string.IsNullOrEmpty(Path.GetFileName(directory)))
                    {
                        folders.Add(directory);
                    }
                }
                catch
                {
                    // Skip entries whose names cannot be read.
                }
            }
        }
        catch
        {
            // Show an empty list; the user can enter another path.
        }

        _folders = folders
            .OrderBy(path => Path.GetFileName(path), StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        _suppressFolderSelection = true;
        try
        {
            _folderList.ItemsSource = _folders.Select(path => Path.GetFileName(path)).ToArray();
            _folderList.SelectedIndex = -1;
        }
        finally
        {
            _suppressFolderSelection = false;
        }

        UpdateOpenSelectedEnabled();
    }

    private void UpdateOpenSelectedEnabled()
    {
        _openSelectedButton.IsEnabled =
            !_suppressFolderSelection &&
            _folderList.SelectedIndex >= 0 &&
            _folderList.SelectedIndex < _folders.Count;
    }

    private void OpenSelectedFolder()
    {
        var index = _folderList.SelectedIndex;
        if (index >= 0 && index < _folders.Count)
        {
            NavigateTo(_folders[index], updatePathBox: true);
        }
    }

    private void GoUp()
    {
        try
        {
            var parent = Directory.GetParent(_currentDirectory)?.FullName;
            if (!string.IsNullOrWhiteSpace(parent))
            {
                NavigateTo(parent, updatePathBox: true);
            }
        }
        catch
        {
            _statusText.Text = _loc.VaultLocationPickerInvalidPath;
        }
    }

    private sealed record DriveEntry(string Display, string Root);
}
