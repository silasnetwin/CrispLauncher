using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace CrispLauncher.Services;

public static class InstallService
{
    public const string AppName = "CrispLauncher";
    public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "CrispLauncher");
    public static string ExePath => Path.Combine(InstallDir, "CrispLauncher.exe");
    public static string StartMenuShortcutPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Start Menu\Programs\CrispLauncher.lnk");
    public static string AppDataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispLauncher");

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\CrispLauncher";

    public static void EnsureStartMenuShortcut()
    {
        try
        {
            var exe = Environment.ProcessPath ?? ExePath;
            if (!File.Exists(exe)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(StartMenuShortcutPath)!);
            CreateShortcut(StartMenuShortcutPath, exe, InstallDir, "CrispLauncher - CrispSuite Hub & Plugin Marketplace");
        }
        catch { }
    }

    public static void EnsureUninstallRegistration()
    {
        try
        {
            var exe = Environment.ProcessPath ?? ExePath;
            using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
            key.SetValue("DisplayName", "CrispLauncher");
            key.SetValue("DisplayVersion", UpdateManager.CurrentVersion);
            key.SetValue("Publisher", "silasnetwin");
            key.SetValue("InstallLocation", InstallDir);
            key.SetValue("DisplayIcon", exe);
            key.SetValue("UninstallString", $"\"{exe}\" --uninstall");
            key.SetValue("QuietUninstallString", $"\"{exe}\" --uninstall --quiet");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            key.SetValue("URLInfoAbout", "https://github.com/silasnetwin/CrispLauncher");
        }
        catch { }
    }

    public static void SetAutoStart(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
            {
                var exe = Environment.ProcessPath ?? ExePath;
                key.SetValue(AppName, $"\"{exe}\"");
            }
            else
            {
                key.DeleteValue(AppName, false);
            }
        }
        catch { }
    }

    public static void RemoveAutoStart()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            key?.DeleteValue(AppName, false);
        }
        catch { }
    }

    public static void RemoveUninstallRegistration()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\CrispLauncher", false); } catch { }
    }

    public static void RemoveStartMenuShortcut()
    {
        try { if (File.Exists(StartMenuShortcutPath)) File.Delete(StartMenuShortcutPath); } catch { }
    }

    public static void CreateShortcut(string shortcutPath, string targetPath, string workingDir, string description)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return;
        object? shell = Activator.CreateInstance(shellType);
        if (shell is null) return;
        try
        {
            var shortcut = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            if (shortcut is null) return;
            var t = shortcut.GetType();
            t.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
            t.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { workingDir });
            t.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { description });
            t.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { targetPath + ",0" });
            t.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, shortcut, null);
        }
        finally
        {
            if (System.Runtime.InteropServices.Marshal.IsComObject(shell))
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
        }
    }

    public static void LaunchSelfDelete(bool deleteData)
    {
        var exe = Environment.ProcessPath ?? ExePath;
        var pid = Environment.ProcessId;
        var appData = AppDataDir;
        var installDir = InstallDir;
        var startMenu = StartMenuShortcutPath;

        var scriptPath = Path.Combine(Path.GetTempPath(), "crisplauncher_uninstall.ps1");
        var dataBlock = deleteData
            ? $"if (Test-Path -LiteralPath '{EscapePs(appData)}') {{ Remove-Item -LiteralPath '{EscapePs(appData)}' -Recurse -Force -ErrorAction SilentlyContinue }}"
            : "# user chose to keep data";
        var script = $@"
$ErrorActionPreference = 'SilentlyContinue'
for ($i=0; $i -lt 60; $i++) {{
  $p = Get-Process -Id {pid} -ErrorAction SilentlyContinue
  if (-not $p) {{ break }}
  Start-Sleep -Milliseconds 250
}}
Start-Sleep -Milliseconds 400
try {{ Remove-Item -LiteralPath '{EscapePs(startMenu)}' -Force -ErrorAction SilentlyContinue }} catch {{}}
{dataBlock}
try {{ Remove-Item -LiteralPath '{EscapePs(exe)}' -Force -ErrorAction SilentlyContinue }} catch {{}}
# Clean install dir if empty or only exe remains gone
try {{
  if (Test-Path -LiteralPath '{EscapePs(installDir)}') {{
    $items = Get-ChildItem -LiteralPath '{EscapePs(installDir)}' -Force -ErrorAction SilentlyContinue
    if (-not $items -or $items.Count -eq 0) {{ Remove-Item -LiteralPath '{EscapePs(installDir)}' -Force -ErrorAction SilentlyContinue }}
  }}
}} catch {{}}
try {{ Remove-Item -LiteralPath '{EscapePs(scriptPath)}' -Force -ErrorAction SilentlyContinue }} catch {{}}
";
        File.WriteAllText(scriptPath, script);

        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        });
    }

    private static string EscapePs(string value) => value.Replace("'", "''");
}
