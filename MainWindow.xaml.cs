using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using CrispLauncher.Models;
using CrispLauncher.Services;

namespace CrispLauncher;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private NativeTrayIcon? _trayIcon;
    private bool _isExitRequested;
    private bool _loadingSettings;
    private List<CrispAppEntry> _suiteApps = new();
    private List<CrispPlugin> _plugins = new();
    private string _marketplaceFilter = "All";
    private CrispAppEntry? _detailApp;

    public MainWindow()
    {
        InitializeComponent();
        _settings = SettingsService.Load();
        VersionText.Text = $"v{UpdateManager.CurrentVersion}";
        ApplyWindowIcon();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        ThemeService.Apply(ThemeService.Parse(_settings.Theme));
        ThemeService.ApplyTitleBar(this, ThemeService.IsDark(ThemeService.Parse(_settings.Theme)));
        SetupTray();
        InstallService.EnsureStartMenuShortcut();
        InstallService.EnsureUninstallRegistration();
        LoadSettingsView();
        RefreshSuite();
        LoadMarketplace();
        UpdateSubmitPreview();
        ShowView("suite");
        if (_settings.AutoCheckUpdates) _ = CheckForUpdatesAsync(silent: true);
        if (_settings.StartMinimized) { Hide(); ShowInTaskbar = false; }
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
                    Icon = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            }
        }
        catch { }
    }

    private void SetupTray()
    {
        _trayIcon = new NativeTrayIcon(this, "CrispLauncher");
        _trayIcon.OpenRequested += (_, _) => Dispatcher.Invoke(ShowMainWindow);
        _trayIcon.SettingsRequested += (_, _) => Dispatcher.Invoke(() => { ShowMainWindow(); ShowView("settings"); });
        _trayIcon.UpdateRequested += (_, _) => Dispatcher.Invoke(async () => { ShowMainWindow(); await CheckForUpdatesAsync(silent: false); });
        _trayIcon.ExitRequested += (_, _) => Dispatcher.Invoke(ExitApp);
    }

    private void ShowMainWindow() { Show(); ShowInTaskbar = true; WindowState = WindowState.Normal; Activate(); Topmost = true; Topmost = false; Focus(); }
    private void ExitApp() { _isExitRequested = true; _trayIcon?.Dispose(); _trayIcon = null; Close(); }
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_isExitRequested && _settings.MinimizeToTrayOnClose) { e.Cancel = true; Hide(); ShowInTaskbar = false; return; }
        _trayIcon?.Dispose(); _trayIcon = null; SaveSettings(); base.OnClosing(e);
    }

    private async void RefreshSuite()
    {
        _suiteApps = CrispSuiteService.GetApps();
        SuiteAppsList.ItemsSource = null;
        SuiteAppsList.ItemsSource = _suiteApps;
        UpdateHero();
        try
        {
            await CrispSuiteService.RefreshUpdateInfoAsync(_suiteApps);
            SuiteAppsList.ItemsSource = null;
            SuiteAppsList.ItemsSource = _suiteApps;
            UpdateHero();
            if (_detailApp is not null)
            {
                var refreshed = _suiteApps.FirstOrDefault(a => a.Info.Name == _detailApp.Info.Name);
                if (refreshed is not null) { _detailApp = refreshed; await PopulateDetailAsync(refreshed, reloadNotes: false); }
            }
        }
        catch { }
    }

    private void UpdateHero()
    {
        var installed = _suiteApps.Count(a => a.IsInstalled);
        var running = _suiteApps.Count(a => a.IsRunning);
        long totalRam = _suiteApps.Where(a => a.IsRunning).Sum(a => a.WorkingSetBytes);
        var activePlugins = PluginService.LoadRegistry().Count(p => p.IsEnabled);
        var ramMb = totalRam / 1024 / 1024;
        SuiteStatusText.Text = $"{installed} von {_suiteApps.Count} Crisp-Apps installiert • {running} aktiv";
        HeroStatsText.Text = $"{installed} von {_suiteApps.Count} Apps installiert • {activePlugins} aktive Plugins";
        HeroDetailText.Text = $"{running} Apps aktiv · {ramMb} MB RAM gesamt";
    }

    private async void AppPrimaryAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not CrispAppEntry app) return;
        await PrimaryActionForAppAsync(app, sender as System.Windows.Controls.Button);
    }

    private async Task PrimaryActionForAppAsync(CrispAppEntry app, System.Windows.Controls.Button? btn)
    {
        try
        {
            if (app.IsInstalled && !app.UpdateAvailable)
            {
                CrispSuiteService.Launch(app);
                await Task.Delay(900);
                RefreshSuite();
            }
            else
            {
                if (btn is not null) { btn.IsEnabled = false; btn.Content = "Installiere..."; }
                await CrispSuiteService.InstallOrUpdateAsync(app.Info);
                System.Windows.MessageBox.Show(this, $"{app.Info.Name} wurde installiert/aktualisiert.", "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Information);
                RefreshSuite();
            }
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Warning);
            RefreshSuite();
        }
    }

    private void AppOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is CrispAppEntry app) CrispSuiteService.OpenFolder(app);
    }

    private void AppUninstall_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not CrispAppEntry app) return;
        UninstallApp(app);
    }

    private void UninstallApp(CrispAppEntry app)
    {
        if (app.Info.Name.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase)) { ShowView("settings"); return; }
        var confirm = System.Windows.MessageBox.Show(this, $"{app.Info.Name} wirklich deinstallieren?", "CrispLauncher", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;
        try { CrispSuiteService.Uninstall(app); RefreshSuite(); if (_detailApp?.Info.Name == app.Info.Name) { _detailApp = _suiteApps.FirstOrDefault(a => a.Info.Name == app.Info.Name) ?? _detailApp; if (_detailApp is not null) _ = PopulateDetailAsync(_detailApp, false); } }
        catch (Exception ex) { System.Windows.MessageBox.Show(this, ex.Message, "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void CheckAllUpdates_Click(object sender, RoutedEventArgs e) { await CheckForUpdatesAsync(silent: false); RefreshSuite(); }
    private void RefreshSuite_Click(object sender, RoutedEventArgs e) => RefreshSuite();

    // Navigation
    private void ShowView(string view)
    {
        SuiteView.Visibility = view == "suite" ? Visibility.Visible : Visibility.Collapsed;
        MarketplaceView.Visibility = view == "market" ? Visibility.Visible : Visibility.Collapsed;
        SubmitView.Visibility = view == "submit" ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = view == "settings" ? Visibility.Visible : Visibility.Collapsed;
        AppDetailView.Visibility = view == "detail" ? Visibility.Visible : Visibility.Collapsed;
        SetNavActive(NavSuite, view == "suite" || view == "detail");
        SetNavActive(NavMarketplace, view == "market");
        SetNavActive(NavSubmit, view == "submit");
        SetNavActive(NavSettings, view == "settings");
        if (view == "settings") LoadSettingsView();
        if (view == "market") LoadMarketplace();
    }

    private static void SetNavActive(System.Windows.Controls.Button btn, bool active)
    {
        btn.Background = active ? (System.Windows.Media.Brush)System.Windows.Application.Current.Resources["AccentSoft"] : System.Windows.Media.Brushes.Transparent;
        btn.Foreground = (System.Windows.Media.Brush)System.Windows.Application.Current.Resources[active ? "TextPrimary" : "TextSecondary"];
    }

    private void NavSuite_Click(object sender, RoutedEventArgs e) { RefreshSuite(); ShowView("suite"); }
    private void NavMarketplace_Click(object sender, RoutedEventArgs e) { LoadMarketplace(); ShowView("market"); }
    private void NavSubmit_Click(object sender, RoutedEventArgs e) { ShowView("submit"); UpdateSubmitPreview(); }
    private void NavSettings_Click(object sender, RoutedEventArgs e) => ShowView("settings");
    private void BackToSuite_Click(object sender, RoutedEventArgs e) { ShowView("suite"); }

    // App detail
    private async void AppInfo_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not CrispAppEntry app) return;
        _detailApp = app;
        ShowView("detail");
        await PopulateDetailAsync(app, reloadNotes: true);
    }

    private async Task PopulateDetailAsync(CrispAppEntry app, bool reloadNotes)
    {
        _detailApp = app;
        DetailIcon.Source = app.Icon;
        DetailName.Text = app.Info.Name;
        DetailStatus.Text = app.StatusText + (string.IsNullOrWhiteSpace(app.InstalledVersion) ? "" : $" · v{app.InstalledVersion}");
        DetailTagline.Text = app.Info.Description;
        DetailPrimaryBtn.Content = app.IsInstalled ? (app.UpdateAvailable ? $"Update v{app.LatestVersion}" : "Öffnen") : "Installieren";
        DetailFeaturesList.ItemsSource = GetFeatures(app.Info.Name);

        var active = PluginService.GetActivePluginsForApp(app.Info.Name);
        var pluginsText = active.Count == 0 ? "Keine aktiven Marketplace-Plugins für diese App." : string.Join(", ", active.Select(p => $"{p.Name} (v{p.Version})"));
        var installPath = string.IsNullOrWhiteSpace(app.InstalledPath) ? "(nicht installiert)" : app.InstalledPath;
        var configPath = app.Info.Name.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispLauncher")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), app.Info.Name);
        var hotkey = string.IsNullOrWhiteSpace(app.Info.Hotkey) ? "Kein globaler Hotkey" : app.Info.Hotkey;
        DetailInfoText.Text =
            $"Hotkey: {hotkey}\n" +
            $"Installationspfad: {installPath}\n" +
            $"Konfigurationspfad: {configPath}\n" +
            $"Aktive Plugins: {pluginsText}\n" +
            $"GitHub: https://github.com/{app.Info.GitHubRepo}";

        if (reloadNotes)
        {
            DetailChangelogText.Text = "Lade Release Notes...";
            var notes = await CrispSuiteService.GetLatestReleaseNotesAsync(app.Info.GitHubRepo);
            DetailChangelogText.Text = string.IsNullOrWhiteSpace(notes) ? "Keine Release Notes verfügbar (Offline oder kein Release gefunden)." : notes;
        }
    }

    private static List<FeatureCard> GetFeatures(string appName) => appName switch
    {
        "CrispShot" => new()
        {
            new("📸", "Blitzschnelle Screenshots", "Bereichs- & Vollbild-Screenshots per Ctrl+Shift+S – sofort bereit."),
            new("✏️", "Live-Annotation-Editor", "Pfeile, Text, Blur, Rahmen und Highlights direkt im Editor."),
            new("📋", "Clipboard & Export", "Automatischer Clipboard- und Ordner-Export für schnelle Workflows."),
            new("🪟", "Native Win11-Integration", "Tray-Integration, Dark/Light und saubere Windows-11-Optik.")
        },
        "CrispDock" => new()
        {
            new("🧲", "Drag-&-Drop-Shelf", "Dateien, Ordner, Bilder & Links schwebend parken und wieder ziehen."),
            new("🫨", "Shake-to-Open", "Dock per Maus-Shake öffnen – Empfindlichkeit einstellbar."),
            new("⌨️", "Globaler Hotkey", "Ctrl+Shift+D blendet CrispDock sofort ein oder aus."),
            new("✨", "Auto-Hide", "Verschwindet automatisch nach dem Drag-Out – bleibt unaufdringlich.")
        },
        "CrispRun" => new()
        {
            new("⚡", "Instant-Befehlszeile", "Ctrl+Space öffnet die Spotlight-Leiste in unter 20 ms."),
            new("🧮", "Rechner & Converter", "Live-Taschenrechner, Einheiten- und Währungsumrechnung."),
            new("🔎", "Web-Schnellsuche", "Shortcuts wie g, yt, gh und Systembefehle direkt ausführen."),
            new("🧩", "Marketplace-Plugins", "Live-Anbindung an Crisp Marketplace Plugins & Commands.")
        },
        _ => new()
        {
            new("🧭", "CrispSuite-Zentrale", "Steuere alle CrispSuite-Apps von einem Hub aus."),
            new("📊", "Live-Telemetrie", "RAM-, Prozess- und Versions-Status in Echtzeit."),
            new("🛒", "Plugin Marketplace", "Installiere .crispplugin-Erweiterungen mit einem Klick."),
            new("🛠️", "Plugin-Builder", "Erstelle, teste und reiche Plugins per GitHub-Flow ein.")
        }
    };

    private async void DetailPrimary_Click(object sender, RoutedEventArgs e)
    {
        if (_detailApp is null) return;
        await PrimaryActionForAppAsync(_detailApp, sender as System.Windows.Controls.Button);
    }
    private void DetailOpenFolder_Click(object sender, RoutedEventArgs e) { if (_detailApp is not null) CrispSuiteService.OpenFolder(_detailApp); }
    private void DetailGitHub_Click(object sender, RoutedEventArgs e)
    {
        if (_detailApp is null) return;
        Process.Start(new ProcessStartInfo { FileName = $"https://github.com/{_detailApp.Info.GitHubRepo}", UseShellExecute = true });
    }
    private void DetailUninstall_Click(object sender, RoutedEventArgs e) { if (_detailApp is not null) UninstallApp(_detailApp); }

    // Marketplace
    private void LoadMarketplace() { _plugins = PluginService.GetMarketplacePlugins(); ApplyMarketplaceFilter(); }
    private void ApplyMarketplaceFilter()
    {
        IEnumerable<CrispPlugin> q = _plugins;
        if (_marketplaceFilter != "All") q = q.Where(p => p.TargetApp.Equals(_marketplaceFilter, StringComparison.OrdinalIgnoreCase));
        var s = PluginSearchBox?.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(s)) q = q.Where(p => (p.Name + " " + p.Description + " " + p.TargetApp + " " + p.Category).Contains(s, StringComparison.OrdinalIgnoreCase));
        var list = q.OrderByDescending(p => p.IsInstalled).ThenBy(p => p.Name).ToList();
        MarketplaceList.ItemsSource = list;
        var installed = _plugins.Count(p => p.IsInstalled);
        MarketplaceCountText.Text = $"{installed} von {_plugins.Count} Plugins installiert";
    }

    private void MarketplaceFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Primitives.ToggleButton clicked) return;
        MpAll.IsChecked = clicked == MpAll; MpRun.IsChecked = clicked == MpRun; MpShot.IsChecked = clicked == MpShot; MpDock.IsChecked = clicked == MpDock; MpLauncher.IsChecked = clicked == MpLauncher;
        _marketplaceFilter = clicked == MpRun ? "CrispRun" : clicked == MpShot ? "CrispShot" : clicked == MpDock ? "CrispDock" : clicked == MpLauncher ? "CrispLauncher" : "All";
        ApplyMarketplaceFilter();
    }

    private void PluginSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        PluginSearchPlaceholder.Visibility = string.IsNullOrEmpty(PluginSearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        ApplyMarketplaceFilter();
    }

    private void PluginInstall_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not CrispPlugin plugin) return;
        try { PluginService.Install(plugin); LoadMarketplace(); UpdateHero(); System.Windows.MessageBox.Show(this, $"'{plugin.Name}' wurde installiert.", "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Information); }
        catch (Exception ex) { System.Windows.MessageBox.Show(this, ex.Message, "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
    private void PluginExport_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not CrispPlugin plugin) return;
        try { var path = PluginService.ExportPlugin(plugin, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory))); System.Windows.MessageBox.Show(this, $"Exportiert nach:\n{path}", "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Information); }
        catch (Exception ex) { System.Windows.MessageBox.Show(this, ex.Message, "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
    private void PluginRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not CrispPlugin plugin) return;
        try { PluginService.Uninstall(plugin); LoadMarketplace(); UpdateHero(); } catch (Exception ex) { System.Windows.MessageBox.Show(this, ex.Message, "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
    private void ImportPlugin_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Crisp Plugin importieren", Filter = "Crisp Plugin (*.crispplugin)|*.crispplugin|Alle Dateien (*.*)|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        try { var p = PluginService.ImportPlugin(dlg.FileName); LoadMarketplace(); UpdateHero(); System.Windows.MessageBox.Show(this, $"'{p.Name}' importiert.", "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Information); }
        catch (Exception ex) { System.Windows.MessageBox.Show(this, ex.Message, "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    // Submit
    private CrispPlugin BuildPluginFromForm() => new()
    {
        Name = SubName.Text.Trim(), Id = SubId.Text.Trim().ToLowerInvariant(),
        TargetApp = (SubTarget.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "CrispRun",
        Category = SubCategory.Text.Trim(), Author = SubAuthor.Text.Trim(), Version = SubVersion.Text.Trim(),
        EntryType = (SubEntryType.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "command",
        TriggerPrefix = SubTrigger.Text.Trim(), Description = SubDescription.Text.Trim(), ScriptOrPayload = SubPayload.Text.Trim()
    };

    private static string RepoForTarget(string target) => target switch
    {
        "CrispShot" => "silasnetwin/CrispShot",
        "CrispDock" => "silasnetwin/CrispDock",
        "CrispRun" => "silasnetwin/CrispRun",
        _ => "silasnetwin/CrispLauncher"
    };

    private void UpdateSubmitPreview()
    {
        if (PreviewName is null) return;
        var p = BuildPluginFromForm();
        PreviewTarget.Text = string.IsNullOrWhiteSpace(p.TargetApp) ? "CrispRun" : p.TargetApp;
        PreviewCategory.Text = string.IsNullOrWhiteSpace(p.Category) ? "Kategorie" : p.Category;
        PreviewName.Text = string.IsNullOrWhiteSpace(p.Name) ? "Plugin-Name" : p.Name;
        PreviewDesc.Text = string.IsNullOrWhiteSpace(p.Description) ? "Beschreibung erscheint hier." : p.Description;
        PreviewMeta.Text = $"von {(string.IsNullOrWhiteSpace(p.Author) ? "Autor" : p.Author)}  •  v{(string.IsNullOrWhiteSpace(p.Version) ? "1.0.0" : p.Version)}  •  {p.EntryType}";
        PreviewJson.Text = System.Text.Json.JsonSerializer.Serialize(p, new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        TargetRepoText.Text = $"Ziel-Repository: https://github.com/{RepoForTarget(p.TargetApp)}";
    }

    private void SubmitFormChanged(object sender, RoutedEventArgs e) => UpdateSubmitPreview();
    private void SubmitFormChanged(object sender, SelectionChangedEventArgs e) => UpdateSubmitPreview();
    private void SubmitFormChanged(object sender, TextChangedEventArgs e) => UpdateSubmitPreview();

    private void ShowSubmitBanner(bool ok, string msg)
    {
        SubmitBanner.Visibility = Visibility.Visible;
        SubmitBanner.Background = new SolidColorBrush(ok ? (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#1A2ECC71") : (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#22FF5F6D"));
        SubmitBanner.BorderBrush = new SolidColorBrush(ok ? (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#2ECC71") : (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#FF5F6D"));
        SubmitBanner.BorderThickness = new Thickness(1);
        SubmitBannerText.Foreground = new SolidColorBrush(ok ? (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#2ECC71") : (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#FF8A95"));
        SubmitBannerText.Text = msg;
        SubmitStatus.Text = msg;
    }

    private void LoadTemplate_Click(object sender, RoutedEventArgs e)
    {
        var target = (SubTarget.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "CrispRun";
        var (id, name, trigger, entry, payload, desc, cat) = target switch
        {
            "CrispShot" => ("crispshot-my-preset", "Mein CrispShot Preset", "", "preset", "{\n  \"frame\": \"macos\",\n  \"shadow\": 24,\n  \"radius\": 12,\n  \"padding\": 48,\n  \"background\": \"#0F1218\"\n}", "Ein eigenes CrispShot-Export-Preset.", "Design"),
            "CrispDock" => ("crispdock-my-workflow", "Mein CrispDock Workflow", "", "workflow", "{\n  \"onDrop\": \"convertImage\",\n  \"targetFormat\": \"webp\",\n  \"quality\": 82\n}", "Automatische Aktion beim Ablegen von Dateien.", "Medien"),
            "CrispLauncher" => ("crisplauncher-my-theme", "Mein CrispLauncher Theme", "", "theme", "{\n  \"bg\": \"#000000\",\n  \"surface\": \"#0A0A0A\",\n  \"accent\": \"#00E5FF\",\n  \"text\": \"#F5F5F5\"\n}", "Ein eigenes CrispLauncher-Theme.", "Themes"),
            _ => ("crisprun-my-command", "Mein CrispRun Command", "my ", "command", "{\n  \"command\": \"my-tool\",\n  \"action\": \"openUrl\",\n  \"url\": \"https://example.com/?q={query}\"\n}", "Ein eigener CrispRun-Suchbefehl.", "Produktivität")
        };
        SubId.Text = id; SubName.Text = name; SubTrigger.Text = trigger; SubDescription.Text = desc; SubCategory.Text = cat; SubPayload.Text = payload;
        foreach (var item in SubEntryType.Items.OfType<ComboBoxItem>()) item.IsSelected = item.Content?.ToString() == entry;
        UpdateSubmitPreview();
        ShowSubmitBanner(true, "Template geladen. Passe es an und teste es lokal.");
    }

    private void InstallLocalPlugin_Click(object sender, RoutedEventArgs e)
    {
        try { var p = BuildPluginFromForm(); PluginService.Validate(p); PluginService.Install(p); LoadMarketplace(); UpdateHero(); ShowSubmitBanner(true, $"✓ '{p.Name}' lokal installiert ({Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispSuite", "plugins", p.Id)})."); }
        catch (Exception ex) { ShowSubmitBanner(false, "✗ " + ex.Message); }
    }
    private void ExportPlugin_Click(object sender, RoutedEventArgs e)
    {
        try { var p = BuildPluginFromForm(); PluginService.Validate(p); var path = PluginService.ExportPlugin(p, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)); ShowSubmitBanner(true, $"✓ Exportiert: {path}"); }
        catch (Exception ex) { ShowSubmitBanner(false, "✗ " + ex.Message); }
    }
    private void SubmitToGitHub_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var p = BuildPluginFromForm(); PluginService.Validate(p);
            var json = System.Text.Json.JsonSerializer.Serialize(p, new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            var repo = RepoForTarget(p.TargetApp);
            var title = Uri.EscapeDataString($"[Plugin Submission] {p.Name} v{p.Version} ({p.TargetApp})");
            var bodyText = $"## Plugin-Steckbrief\n" +
                $"- **Name:** {p.Name}\n- **ID:** {p.Id}\n- **Ziel-App:** {p.TargetApp}\n- **Kategorie:** {p.Category}\n- **Version:** {p.Version}\n- **Autor:** {p.Author}\n- **Entry-Type:** {p.EntryType}\n- **Trigger/Prefix:** {(string.IsNullOrWhiteSpace(p.TriggerPrefix) ? "(keiner)" : p.TriggerPrefix)}\n\n" +
                $"## Funktionsbeschreibung & Anwendungsfall\n{p.Description}\n\n" +
                $"## Vollständiges plugin.json Manifest\n```json\n{json}\n```\n\n" +
                $"## Prüf-Checkliste für Maintainer\n- [x] Manifest lokal validiert\n- [ ] Keine externen unsicheren Binaries\n- [ ] Kompatibel mit aktueller {p.TargetApp}-Version\n\n" +
                $"---\n*Eingereicht über CrispLauncher Plugin Builder.*";
            var url = $"https://github.com/{repo}/issues/new?title={title}&labels={Uri.EscapeDataString("plugin-submission,marketplace")}&body={Uri.EscapeDataString(bodyText)}";
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            ShowSubmitBanner(true, $"✓ GitHub-Issue wurde geöffnet: github.com/{repo}");
        }
        catch (Exception ex) { ShowSubmitBanner(false, "✗ " + ex.Message); }
    }

    // Settings
    private void LoadSettingsView()
    {
        _loadingSettings = true;
        var theme = ThemeService.Parse(_settings.Theme);
        ThemeDarkBtn.IsChecked = theme == AppTheme.Dark;
        ThemeLightBtn.IsChecked = theme == AppTheme.Light;
        ThemeSystemBtn.IsChecked = theme == AppTheme.System;
        SetTrayClose.IsChecked = _settings.MinimizeToTrayOnClose;
        SetTrayLaunch.IsChecked = _settings.MinimizeToTrayAfterLaunch;
        SetStartMin.IsChecked = _settings.StartMinimized;
        SetAutoUpdate.IsChecked = _settings.AutoCheckUpdates;
        SetAutoStart.IsChecked = _settings.AutoStart;
        SuitePathsText.Text = $"Aktive Plugins: %AppData%\\CrispSuite\\active-plugins.json\nPlugin-Ordner: %AppData%\\CrispSuite\\plugins\\\nLauncher-Einstellungen: %AppData%\\CrispLauncher\\settings.json";
        _loadingSettings = false;
    }

    private void ThemeSegment_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Primitives.ToggleButton btn) return;
        var theme = btn == ThemeLightBtn ? "Light" : btn == ThemeSystemBtn ? "System" : "Dark";
        _settings.Theme = theme;
        ThemeDarkBtn.IsChecked = theme == "Dark"; ThemeLightBtn.IsChecked = theme == "Light"; ThemeSystemBtn.IsChecked = theme == "System";
        ThemeService.Apply(ThemeService.Parse(theme));
        ThemeService.ApplyTitleBar(this, ThemeService.IsDark(ThemeService.Parse(theme)));
        SaveSettings();
    }

    private void SettingsChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings) return;
        _settings.MinimizeToTrayOnClose = SetTrayClose.IsChecked == true;
        _settings.MinimizeToTrayAfterLaunch = SetTrayLaunch.IsChecked == true;
        _settings.StartMinimized = SetStartMin.IsChecked == true;
        _settings.AutoCheckUpdates = SetAutoUpdate.IsChecked == true;
        _settings.AutoStart = SetAutoStart.IsChecked == true;
        InstallService.SetAutoStart(_settings.AutoStart);
        SaveSettings();
    }

    private async void CheckUpdatesSettings_Click(object sender, RoutedEventArgs e) => await CheckForUpdatesAsync(silent: false);
    private void OpenPluginFolder_Click(object sender, RoutedEventArgs e)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispSuite", "plugins");
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
    }
    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        var win = new Views.UninstallWindow(_settings) { Owner = this };
        win.ShowDialog();
    }

    private async Task CheckForUpdatesAsync(bool silent)
    {
        try
        {
            var result = await UpdateManager.CheckForUpdatesAsync();
            if (result is null) { if (!silent) System.Windows.MessageBox.Show(this, "Keine Update-Information verfügbar.", "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            if (!result.IsUpdateAvailable) { if (!silent) System.Windows.MessageBox.Show(this, $"CrispLauncher ist aktuell (v{result.CurrentVersion}).", "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            new Views.UpdateWindow(result) { Owner = this }.ShowDialog();
        }
        catch (Exception ex) { if (!silent) System.Windows.MessageBox.Show(this, ex.Message, "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void SaveSettings() { try { SettingsService.Save(_settings); } catch { } }
}

public sealed record FeatureCard(string Icon, string Title, string Text);
