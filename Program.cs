using System.Diagnostics;
using System.IO;

namespace CrispLauncher;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var argSet = args.Select(a => a.ToLowerInvariant()).ToHashSet();
        var settings = Services.SettingsService.Load();
        var theme = Services.ThemeService.Parse(settings.Theme);
        var overrideTheme = Services.PluginService.GetActiveLauncherThemePalette();
        Services.ThemeService.Apply(theme, overrideTheme);

        if (argSet.Contains("--uninstall"))
        {
            var confirm = MessageBox.Show("CrispLauncher wirklich deinstallieren?", "CrispLauncher", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm == DialogResult.Yes)
            {
                Services.InstallService.RemoveAutoStart();
                Services.InstallService.RemoveUninstallRegistration();
                Services.InstallService.RemoveStartMenuShortcut();
                Services.InstallService.LaunchSelfDelete(deleteData: true);
            }
            return;
        }

        // single instance
        using var mutex = new Mutex(true, "Local\\CrispLauncher_SingleInstance_v4", out bool created);
        if (!created)
        {
            // try to signal existing by starting a named event? simple: just exit
            return;
        }

        Application.Run(new MainForm(settings));
    }
}
