using System.IO;

namespace CrispLauncher.Services;

public static class AppPaths
{
    public static string ExeDir { get; } = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    public static bool IsPortable { get; }
    public static string LauncherDataDir { get; }
    public static string SuiteDataDir { get; }
    public static string SettingsPath => Path.Combine(LauncherDataDir, "settings.json");
    public static string PluginsDir => Path.Combine(SuiteDataDir, "plugins");
    public static string PluginRegistryPath => Path.Combine(SuiteDataDir, "installed-plugins.json");
    public static string ActivePluginsPath => Path.Combine(SuiteDataDir, "active-plugins.json");
    public static string ThemePath => Path.Combine(SuiteDataDir, "theme.json");
    public static string MarketplaceCachePath => Path.Combine(SuiteDataDir, "marketplace-cache.json");
    public static string PluginConsentPath => Path.Combine(SuiteDataDir, "plugin-consent.json");

    public static string ModeLabel => IsPortable ? $"Portable ({LauncherDataDir})" : "Standard (%AppData%)";

    static AppPaths()
    {
        var flag = Path.Combine(ExeDir, "portable.flag");
        var localSettings = Path.Combine(ExeDir, "settings.json");
        var dataSettings = Path.Combine(ExeDir, "data", "settings.json");

        if (File.Exists(flag) || File.Exists(dataSettings))
        {
            IsPortable = true;
            LauncherDataDir = Path.Combine(ExeDir, "data");
            SuiteDataDir = Path.Combine(ExeDir, "data", "CrispSuite");
        }
        else if (File.Exists(localSettings))
        {
            IsPortable = true;
            LauncherDataDir = ExeDir;
            SuiteDataDir = Path.Combine(ExeDir, "CrispSuite");
        }
        else
        {
            IsPortable = false;
            LauncherDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispLauncher");
            SuiteDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispSuite");
        }
    }

    public static void EnsureDataDirs()
    {
        Directory.CreateDirectory(LauncherDataDir);
        Directory.CreateDirectory(SuiteDataDir);
    }
}
