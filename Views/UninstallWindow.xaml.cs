using System.Windows;
using CrispLauncher.Models;
using CrispLauncher.Services;

namespace CrispLauncher.Views;

public partial class UninstallWindow : Window
{
    private readonly AppSettings _settings;

    public UninstallWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        Loaded += (_, _) => ThemeService.ApplyTitleBar(this, ThemeService.IsDark(ThemeService.Parse(_settings.Theme)));
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        var deleteData = DeleteDataCheck.IsChecked == true;
        var confirm = System.Windows.MessageBox.Show(this,
            "CrispLauncher wird jetzt deinstalliert. Fortfahren?",
            "CrispLauncher",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            InstallService.RemoveAutoStart();
            InstallService.RemoveUninstallRegistration();
            InstallService.RemoveStartMenuShortcut();

            // If keeping data, save settings now? No need. If deleting data, self-delete script will remove folder.
            InstallService.LaunchSelfDelete(deleteData);
            System.Windows.Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "CrispLauncher", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
