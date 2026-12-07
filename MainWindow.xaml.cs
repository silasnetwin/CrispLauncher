using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using CrispLauncher.Models;
using CrispLauncher.Services;
using MediaColor = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace CrispLauncher;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly List<LibraryItem> _allItems = new();
    private readonly ObservableCollection<LibraryItem> _visibleItems = new();
    private LibraryItem? _lastLaunched;
    private NativeTrayIcon? _trayIcon;
    private bool _isExitRequested;
    private string _activeTab = "Library"; // Library | Favorites | CrispSuite

    public MainWindow()
    {
        InitializeComponent();
        _settings = SettingsService.Load();
        ItemsGrid.ItemsSource = _visibleItems;
        ApplyWindowIcon();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        ThemeService.Apply(ThemeService.Parse(_settings.Theme));
        ThemeService.ApplyTitleBar(this, ThemeService.IsDark(ThemeService.Parse(_settings.Theme)));
        SetupTray();
        RestoreSortSelection();
        LoadLibrary();
        InstallService.EnsureStartMenuShortcut();
        InstallService.EnsureUninstallRegistration();

        if (_settings.AutoCheckUpdates)
        {
            _ = CheckForUpdatesAsync(silent: true);
        }

        if (_settings.StartMinimized)
        {
            Hide();
            ShowInTaskbar = false;
        }
    }

    private void ApplyWindowIcon()
    {
        try
        {
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                using var icon = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
                if (icon is not null)
                {
                    Icon = Imaging.CreateBitmapSourceFromHIcon(
                        icon.Handle,
                        Int32Rect.Empty,
                        System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                }
            }
        }
        catch
        {
            // Ignore icon load failures.
        }
    }

    private void SetupTray()
    {
        _trayIcon = new NativeTrayIcon(this, "CrispLauncher");
        _trayIcon.OpenRequested += (_, _) => Dispatcher.Invoke(ShowMainWindow);
        _trayIcon.SettingsRequested += (_, _) => Dispatcher.Invoke(() => { ShowMainWindow(); OpenSettings(); });
        _trayIcon.UpdateRequested += (_, _) => Dispatcher.Invoke(async () => { ShowMainWindow(); await CheckForUpdatesAsync(silent: false); });
        _trayIcon.ExitRequested += (_, _) => Dispatcher.Invoke(ExitApp);
    }

    private void ShowMainWindow()
    {
        Show();
        ShowInTaskbar = true;
        WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private void ExitApp()
    {
        _isExitRequested = true;
        _trayIcon?.Dispose();
        _trayIcon = null;
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_isExitRequested && _settings.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            ShowInTaskbar = false;
            return;
        }

        _trayIcon?.Dispose();
        _trayIcon = null;
        SaveSettings();
        base.OnClosing(e);
    }

    private async void LoadLibrary()
    {
        SectionCount.Text = "Scanne Bibliothek…";
        var manual = _settings.ManualEntries.ToList();
        var favs = new HashSet<string>(_settings.Favorites, StringComparer.OrdinalIgnoreCase);
        var lastLaunchedMap = _settings.LastLaunched;

        List<LibraryItem> scanned = await Task.Run(() =>
        {
            var items = LibraryScanner.ScanAll();

            // Add manual entries
            foreach (var m in manual)
            {
                if (string.IsNullOrWhiteSpace(m.Path)) continue;
                var kind = m.Kind.Equals("Game", StringComparison.OrdinalIgnoreCase) ? LibraryKind.Game : LibraryKind.App;
                items.Add(new LibraryItem
                {
                    Title = string.IsNullOrWhiteSpace(m.Title) ? Path.GetFileNameWithoutExtension(m.Path) : m.Title,
                    ExecutablePath = m.Path,
                    LaunchArguments = m.Arguments ?? string.Empty,
                    WorkingDirectory = Path.GetDirectoryName(m.Path) ?? string.Empty,
                    Platform = "Manuell",
                    Kind = kind,
                    IsManual = true
                });
            }

            // Apply persisted state
            foreach (var item in items)
            {
                var key = ItemKey(item);
                item.IsFavorite = favs.Contains(key);
                if (lastLaunchedMap.TryGetValue(key, out var iso) && DateTime.TryParse(iso, out var dt))
                {
                    item.LastLaunched = dt;
                }
                item.IconImage = CoverService.GetIcon(item.ExecutablePath);
                item.CoverImage = CoverService.GetCover(item);
            }

            return items;
        });

        _allItems.Clear();
        _allItems.AddRange(scanned);

        // Restore last launched
        _lastLaunched = _allItems
            .Where(i => i.LastLaunched.HasValue)
            .OrderByDescending(i => i.LastLaunched)
            .FirstOrDefault();
        UpdateLastLaunchedUi();

        ApplyFiltersAndSort();
        UpdateQuickLaunchUi();
    }

    private void ApplyFiltersAndSort()
    {
        IEnumerable<LibraryItem> q = _allItems;

        // Tab
        q = _activeTab switch
        {
            "Favorites" => q.Where(i => i.IsFavorite),
            "CrispSuite" => q.Where(i => i.Kind == LibraryKind.CrispSuite),
            _ => q
        };

        // Filter chips (only meaningful in library tab)
        if (_activeTab == "Library")
        {
            if (FilterGames.IsChecked == true) q = q.Where(i => i.Kind == LibraryKind.Game);
            else if (FilterApps.IsChecked == true) q = q.Where(i => i.Kind == LibraryKind.App || i.Kind == LibraryKind.CrispSuite);
        }

        // Search
        var search = SearchBox.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(search))
        {
            q = q.Where(i => i.SearchKey.Contains(search.ToLowerInvariant()));
        }

        // Sort
        var sort = (SortCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Recent";
        q = sort switch
        {
            "Alphabetical" => q.OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase),
            "Platform" => q.OrderBy(i => i.Platform).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase),
            _ => q.OrderByDescending(i => i.LastLaunched ?? DateTime.MinValue).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)
        };

        var list = q.ToList();
        _visibleItems.Clear();
        foreach (var item in list) _visibleItems.Add(item);

        SectionTitle.Text = _activeTab switch
        {
            "Favorites" => "Favoriten",
            "CrispSuite" => "CrispSuite",
            _ => "Bibliothek"
        };

        SectionCount.Text = $"{list.Count} {(list.Count == 1 ? "Eintrag" : "Einträge")}";
        TotalCountText.Text = $"{_allItems.Count(i => i.Kind == LibraryKind.Game)} Spiele & {_allItems.Count(i => i.Kind != LibraryKind.Game)} Apps erkannt";
        EmptyState.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyStateText.Text = _activeTab == "Favorites"
            ? "Markiere Spiele oder Apps mit dem Stern, um sie hier zu sammeln."
            : "Passe die Filter an oder füge eine App manuell hinzu.";

        UpdateTabStyles();
    }

    private void UpdateTabStyles()
    {
        SetTabActive(TabLibrary, _activeTab == "Library");
        SetTabActive(TabFavorites, _activeTab == "Favorites");
        SetTabActive(TabCrispSuite, _activeTab == "CrispSuite");

        var inLibrary = _activeTab == "Library";
        FilterAll.IsEnabled = inLibrary;
        FilterGames.IsEnabled = inLibrary;
        FilterApps.IsEnabled = inLibrary;
        FilterAll.Opacity = inLibrary ? 1.0 : 0.45;
        FilterGames.Opacity = inLibrary ? 1.0 : 0.45;
        FilterApps.Opacity = inLibrary ? 1.0 : 0.45;
    }

    private static void SetTabActive(System.Windows.Controls.Button btn, bool active)
    {
        btn.Foreground = active ? new SolidColorBrush(MediaColor.FromRgb(255, 255, 255)) : new SolidColorBrush(MediaColor.FromRgb(161, 161, 170));
        btn.Background = active ? new SolidColorBrush(MediaColor.FromRgb(30, 30, 34)) : System.Windows.Media.Brushes.Transparent;
    }

    private void TabLibrary_Click(object sender, RoutedEventArgs e)
    {
        _activeTab = "Library";
        ApplyFiltersAndSort();
    }

    private void TabFavorites_Click(object sender, RoutedEventArgs e)
    {
        _activeTab = "Favorites";
        ApplyFiltersAndSort();
    }

    private void TabCrispSuite_Click(object sender, RoutedEventArgs e)
    {
        _activeTab = "CrispSuite";
        ApplyFiltersAndSort();
    }

    private void Filter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Primitives.ToggleButton clicked) return;
        // Make them behave like radio buttons
        if (clicked == FilterAll) { FilterAll.IsChecked = true; FilterGames.IsChecked = false; FilterApps.IsChecked = false; }
        else if (clicked == FilterGames) { FilterAll.IsChecked = false; FilterGames.IsChecked = true; FilterApps.IsChecked = false; }
        else if (clicked == FilterApps) { FilterAll.IsChecked = false; FilterGames.IsChecked = false; FilterApps.IsChecked = true; }

        // Ensure one is always selected
        if (FilterAll.IsChecked != true && FilterGames.IsChecked != true && FilterApps.IsChecked != true)
        {
            FilterAll.IsChecked = true;
        }

        _activeTab = "Library";
        ApplyFiltersAndSort();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        ApplyFiltersAndSort();
    }

    private void SortCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        _settings.SortMode = (SortCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Recent";
        SaveSettings();
        ApplyFiltersAndSort();
    }

    private void RestoreSortSelection()
    {
        var mode = _settings.SortMode ?? "Recent";
        foreach (var item in SortCombo.Items.OfType<ComboBoxItem>())
        {
            item.IsSelected = string.Equals(item.Tag?.ToString(), mode, StringComparison.OrdinalIgnoreCase);
        }
    }

    private void Card_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is LibraryItem item)
        {
            LaunchItem(item);
        }
    }

    private void Card_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.ContextMenu is System.Windows.Controls.ContextMenu menu)
        {
            foreach (var obj in menu.Items)
            {
                if (obj is System.Windows.Controls.MenuItem mi) mi.Tag = fe.Tag;
            }
        }
    }

    private void MenuStart_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is LibraryItem item) LaunchItem(item);
    }

    private void MenuFavorite_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is LibraryItem item)
        {
            ToggleFavorite(item);
            ApplyFiltersAndSort();
            UpdateQuickLaunchUi();
        }
    }

    private void MenuOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not LibraryItem item) return;
        try
        {
            var path = item.WorkingDirectory;
            if (string.IsNullOrWhiteSpace(path) && File.Exists(item.ExecutablePath))
                path = Path.GetDirectoryName(item.ExecutablePath);
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            else if (File.Exists(item.ExecutablePath))
                Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"/select,\"{item.ExecutablePath}\"", UseShellExecute = true });
        }
        catch { }
    }

    private void MenuRegenCover_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not LibraryItem item) return;
        CoverService.InvalidateCover(item);
        item.IconImage = CoverService.GetIcon(item.ExecutablePath, force: true);
        item.CoverImage = CoverService.GetCover(item, force: true);
        ApplyFiltersAndSort();
        UpdateQuickLaunchUi();
    }

    private void MenuRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not LibraryItem item) return;
        if (!item.IsManual)
        {
            System.Windows.MessageBox.Show("Nur manuell hinzugefügte Einträge können entfernt werden.", "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _settings.ManualEntries.RemoveAll(m => string.Equals(m.Path, item.ExecutablePath, StringComparison.OrdinalIgnoreCase) && string.Equals(m.Title, item.Title, StringComparison.OrdinalIgnoreCase));
        _allItems.Remove(item);
        SaveSettings();
        ApplyFiltersAndSort();
        UpdateQuickLaunchUi();
    }

    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement fe || fe.Tag is not LibraryItem item) return;
        ToggleFavorite(item);
        if (sender is System.Windows.Controls.Button btn)
        {
            btn.Content = item.IsFavorite ? "★" : "☆";
            btn.Foreground = item.IsFavorite ? new SolidColorBrush(MediaColor.FromRgb(255, 209, 102)) : System.Windows.Media.Brushes.White;
        }
        SaveSettings();
        if (_activeTab == "Favorites") ApplyFiltersAndSort();
    }

    private void ToggleFavorite(LibraryItem item)
    {
        item.IsFavorite = !item.IsFavorite;
        var key = ItemKey(item);
        if (item.IsFavorite)
        {
            if (!_settings.Favorites.Contains(key, StringComparer.OrdinalIgnoreCase))
                _settings.Favorites.Add(key);
        }
        else
        {
            _settings.Favorites.RemoveAll(f => string.Equals(f, key, StringComparison.OrdinalIgnoreCase));
        }
    }

    private void LaunchItem(LibraryItem item)
    {
        if (string.IsNullOrWhiteSpace(item.ExecutablePath))
        {
            System.Windows.MessageBox.Show(
                $"Für '{item.Title}' wurde keine ausführbare Datei gefunden.\n\nDu kannst den Pfad manuell über '+ Manuell hinzufügen' hinterlegen.",
                "CrispLauncher",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = item.ExecutablePath,
                UseShellExecute = true
            };

            if (!string.IsNullOrWhiteSpace(item.LaunchArguments))
                psi.Arguments = item.LaunchArguments;

            var wd = item.WorkingDirectory;
            if (string.IsNullOrWhiteSpace(wd) && File.Exists(item.ExecutablePath))
                wd = Path.GetDirectoryName(item.ExecutablePath) ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(wd) && Directory.Exists(wd))
                psi.WorkingDirectory = wd;

            Process.Start(psi);

            item.LastLaunched = DateTime.Now;
            _lastLaunched = item;
            _settings.LastLaunched[ItemKey(item)] = item.LastLaunched.Value.ToString("o");
            SaveSettings();
            UpdateLastLaunchedUi();
            UpdateQuickLaunchUi();

            if (_settings.MinimizeToTrayAfterLaunch)
            {
                Hide();
                ShowInTaskbar = false;
            }
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"'{item.Title}' konnte nicht gestartet werden.\n\n{ex.Message}",
                "CrispLauncher",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void UpdateLastLaunchedUi()
    {
        if (_lastLaunched is null)
        {
            LastLaunchedText.Text = "Noch nichts gestartet";
            LastLaunchedButton.Tag = null;
            return;
        }

        LastLaunchedText.Text = _lastLaunched.Title;
        LastLaunchedButton.Tag = _lastLaunched;
    }

    private void UpdateQuickLaunchUi()
    {
        var recent = _allItems
            .Where(i => i.LastLaunched.HasValue)
            .OrderByDescending(i => i.LastLaunched)
            .Take(5)
            .ToList();
        QuickLaunchItems.ItemsSource = recent;
        QuickLaunchPanel.Visibility = recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LastLaunched_Click(object sender, RoutedEventArgs e)
    {
        if (LastLaunchedButton.Tag is LibraryItem item) LaunchItem(item);
    }

    private void AddManual_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "App oder Spiel hinzufügen",
            Filter = "Anwendungen (*.exe;*.lnk)|*.exe;*.lnk|Alle Dateien (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true) return;

        var path = dialog.FileName;
        var title = Path.GetFileNameWithoutExtension(path);
        var kind = GuessKind(path, title);

        var entry = new ManualEntry
        {
            Title = title,
            Path = path,
            Arguments = string.Empty,
            Kind = kind == LibraryKind.Game ? "Game" : "App"
        };

        _settings.ManualEntries.Add(entry);
        SaveSettings();

        var item = new LibraryItem
        {
            Title = title,
            ExecutablePath = path,
            WorkingDirectory = Path.GetDirectoryName(path) ?? string.Empty,
            Platform = "Manuell",
            Kind = kind,
            IsManual = true
        };
        item.IconImage = CoverService.GetIcon(item.ExecutablePath);
        item.CoverImage = CoverService.GetCover(item);
        _allItems.Add(item);
        ApplyFiltersAndSort();
        UpdateQuickLaunchUi();
    }

    private static LibraryKind GuessKind(string path, string title)
    {
        var lower = (path + " " + title).ToLowerInvariant();
        string[] gameHints = ["game", "steam", "epic", "riot", "minecraft", "ubisoft", "gog", "battle.net", "origin", "uplay"];
        return gameHints.Any(lower.Contains) ? LibraryKind.Game : LibraryKind.App;
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        OpenSettings();
    }

    private void OpenSettings()
    {
        var win = new Views.SettingsWindow(_settings)
        {
            Owner = this
        };
        var result = win.ShowDialog();
        if (result == true)
        {
            ThemeService.Apply(ThemeService.Parse(_settings.Theme));
            ThemeService.ApplyTitleBar(this, ThemeService.IsDark(ThemeService.Parse(_settings.Theme)));
            SaveSettings();
        }
    }

    private async Task CheckForUpdatesAsync(bool silent)
    {
        try
        {
            var result = await UpdateManager.CheckForUpdatesAsync();
            if (result is null)
            {
                if (!silent) System.Windows.MessageBox.Show("Es konnte keine Update-Information abgerufen werden.", "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (!result.IsUpdateAvailable)
            {
                if (!silent) System.Windows.MessageBox.Show($"CrispLauncher ist aktuell (v{result.CurrentVersion}).", "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var win = new Views.UpdateWindow(result) { Owner = this };
            win.ShowDialog();
        }
        catch (Exception ex)
        {
            if (!silent) System.Windows.MessageBox.Show($"Update-Prüfung fehlgeschlagen:\n{ex.Message}", "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SaveSettings()
    {
        try
        {
            SettingsService.Save(_settings);
        }
        catch
        {
            // Ignore save errors to avoid disrupting UX.
        }
    }

    private static string ItemKey(LibraryItem item)
    {
        var basis = !string.IsNullOrWhiteSpace(item.ExecutablePath)
            ? item.Platform + "|" + item.ExecutablePath
            : item.Platform + "|" + item.Title;
        return basis.ToLowerInvariant();
    }
}


