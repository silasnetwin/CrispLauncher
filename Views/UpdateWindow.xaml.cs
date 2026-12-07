using System.Windows;
using CrispLauncher.Services;

namespace CrispLauncher.Views;

public partial class UpdateWindow : Window
{
    private readonly UpdateCheckResult _result;

    public UpdateWindow(UpdateCheckResult result)
    {
        InitializeComponent();
        _result = result;
        VersionText.Text = $"Installiert: v{result.CurrentVersion}   •   Neu: v{result.LatestVersion}";
        NotesText.Text = string.IsNullOrWhiteSpace(result.ReleaseNotes) ? "Keine Release Notes verfügbar." : result.ReleaseNotes;
        Loaded += (_, _) => ThemeService.ApplyTitleBar(this, ThemeService.IsDark(ThemeService.Parse(SettingsService.Load().Theme)));
    }

    private void Later_Click(object sender, RoutedEventArgs e) => Close();

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_result.DownloadUrl))
        {
            System.Windows.MessageBox.Show(this, "Keine Download-URL im Release gefunden.", "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            InstallButton.IsEnabled = false;
            LaterButton.IsEnabled = false;
            Progress.Visibility = Visibility.Visible;
            StatusText.Text = "Update wird heruntergeladen...";
            var progress = new Progress<double>(p =>
            {
                Progress.Value = p * 100;
                StatusText.Text = $"Download: {p:P0}";
            });

            var newPath = await UpdateManager.DownloadUpdateAsync(_result.DownloadUrl, progress);
            if (string.IsNullOrWhiteSpace(newPath))
            {
                StatusText.Text = "Download fehlgeschlagen.";
                InstallButton.IsEnabled = true;
                LaterButton.IsEnabled = true;
                return;
            }

            StatusText.Text = "Update heruntergeladen. CrispLauncher wird neu gestartet...";
            UpdateManager.ApplyUpdateAndRestart(newPath);
            await Task.Delay(400);
            System.Windows.Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Fehler beim Update.";
            System.Windows.MessageBox.Show(this, ex.Message, "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Error);
            InstallButton.IsEnabled = true;
            LaterButton.IsEnabled = true;
        }
    }
}
