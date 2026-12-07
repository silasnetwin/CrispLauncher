using System.Windows;
using CrispLauncher.Services;
using CrispLauncher.Views;

namespace CrispLauncher;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var args = e.Args.Select(a => a.ToLowerInvariant()).ToHashSet();
        var settings = SettingsService.Load();
        ThemeService.Apply(ThemeService.Parse(settings.Theme));

        if (args.Contains("--uninstall"))
        {
            var win = new UninstallWindow(settings);
            win.ShowDialog();
            Shutdown();
            return;
        }

        var main = new MainWindow();
        MainWindow = main;
        main.Show();
    }
}
