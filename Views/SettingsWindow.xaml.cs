using System.Windows;
using System.Windows.Controls;
using CrispLauncher.Models;
using CrispLauncher.Services;

namespace CrispLauncher.Views;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;

        ThemeCombo.SelectedIndex = ThemeService.Parse(_settings.Theme) switch
        {
            AppTheme.Light => 1,
            AppTheme.System => 2,
            _ => 0
        };
        TrayOnCloseCheck.IsChecked = _settings.MinimizeToTrayOnClose;
        TrayAfterLaunchCheck.IsChecked = _settings.MinimizeToTrayAfterLaunch;
        StartMinimizedCheck.IsChecked = _settings.StartMinimized;
        AutoUpdateCheck.IsChecked = _settings.AutoCheckUpdates;
        AutoStartCheck.IsChecked = _settings.AutoStart;
        VersionText.Text = $"CrispLauncher v{UpdateManager.CurrentVersion} • {InstallService.InstallDir}";

        Loaded += (_, _) => ThemeService.ApplyTitleBar(this, ThemeService.IsDark(ThemeService.Parse(_settings.Theme)));
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _settings.Theme = (ThemeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Dark";
        _settings.MinimizeToTrayOnClose = TrayOnCloseCheck.IsChecked == true;
        _settings.MinimizeToTrayAfterLaunch = TrayAfterLaunchCheck.IsChecked == true;
        _settings.StartMinimized = StartMinimizedCheck.IsChecked == true;
        _settings.AutoCheckUpdates = AutoUpdateCheck.IsChecked == true;
        _settings.AutoStart = AutoStartCheck.IsChecked == true;
        InstallService.SetAutoStart(_settings.AutoStart);
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var btn = (System.Windows.Controls.Button)sender;
            btn.IsEnabled = false;
            btn.Content = "Prüfe...";
            var result = await UpdateManager.CheckForUpdatesAsync();
            if (result is null)
            {
                System.Windows.MessageBox.Show(this, "Update-Informationen konnten nicht abgerufen werden.", "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else if (!result.IsUpdateAvailable)
            {
                System.Windows.MessageBox.Show(this, $"CrispLauncher ist aktuell (v{result.CurrentVersion}).", "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                var win = new UpdateWindow(result) { Owner = this };
                win.ShowDialog();
            }
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            if (sender is System.Windows.Controls.Button b) { b.IsEnabled = true; b.Content = "Nach Updates suchen"; }
        }
    }

    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        var win = new UninstallWindow(_settings) { Owner = this };
        win.ShowDialog();
    }
}


