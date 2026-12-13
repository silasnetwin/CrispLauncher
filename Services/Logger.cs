using System.IO;
using System.Text;

namespace CrispLauncher.Services;

public static class Logger
{
    private static readonly object _lock = new();
    public static string LogDir => Path.Combine(AppPaths.LauncherDataDir, "logs");
    public static string LogFile => Path.Combine(LogDir, "launcher.log");

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null)
        => Write("ERROR", ex is null ? message : $"{message}: {ex}");

    public static void Write(string level, string message)
    {
        try
        {
            Directory.CreateDirectory(LogDir);
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}";
            lock (_lock)
            {
                File.AppendAllText(LogFile, line, Encoding.UTF8);
            }
        }
        catch { }
    }

    public static string ExportDiagnosticReport()
    {
        AppPaths.EnsureDataDirs();
        var sb = new StringBuilder();
        sb.AppendLine("CrispLauncher Diagnostic Report");
        sb.AppendLine($"Created: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"App Version: {UpdateManager.CurrentVersion}");
        sb.AppendLine($"OS: {Environment.OSVersion}");
        sb.AppendLine($".NET: {Environment.Version}");
        sb.AppendLine($"64-bit OS: {Environment.Is64BitOperatingSystem}");
        sb.AppendLine($"64-bit Process: {Environment.Is64BitProcess}");
        sb.AppendLine($"Portable Mode: {AppPaths.IsPortable}");
        sb.AppendLine($"Exe Dir: {AppPaths.ExeDir}");
        sb.AppendLine($"Launcher Data: {AppPaths.LauncherDataDir}");
        sb.AppendLine($"Suite Data: {AppPaths.SuiteDataDir}");
        sb.AppendLine($"Settings Path: {AppPaths.SettingsPath}");
        sb.AppendLine($"Plugins Dir: {AppPaths.PluginsDir}");
        sb.AppendLine();
        try
        {
            var plugins = PluginService.LoadRegistry();
            sb.AppendLine($"Installed Plugins: {plugins.Count}");
            foreach (var p in plugins.Take(100))
                sb.AppendLine($" - {p.Id} | {p.Name} | {p.TargetApp} | v{p.Version} | enabled={p.IsEnabled}");
        }
        catch (Exception ex) { sb.AppendLine($"Installed Plugins: error reading ({ex.Message})"); }

        sb.AppendLine();
        sb.AppendLine("Recent log tail:");
        try
        {
            if (File.Exists(LogFile))
            {
                var lines = File.ReadAllLines(LogFile);
                foreach (var line in lines.TakeLast(120)) sb.AppendLine(line);
            }
            else
            {
                sb.AppendLine("(no log file yet)");
            }
        }
        catch (Exception ex) { sb.AppendLine($"(could not read log: {ex.Message})"); }

        return sb.ToString();
    }
}
