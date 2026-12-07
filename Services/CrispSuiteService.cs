using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using CrispLauncher.Models;

namespace CrispLauncher.Services;

public static class CrispSuiteService
{
    public static readonly List<CrispAppInfo> Catalog =
    [
        new() {
            Name="CrispShot", GitHubRepo="silasnetwin/CrispShot", Hotkey="Ctrl+Shift+S", AccentColor="#7C5CFF",
            Description="Ultra-schnelles Screenshot-, Annotation- & OCR-Tool für Windows 11.",
            Tags=["Screenshots","OCR","Annotation","Tray"]
        },
        new() {
            Name="CrispDock", GitHubRepo="silasnetwin/CrispDock", Hotkey="Ctrl+Shift+D", AccentColor="#00C896",
            Description="Schwebendes Drag-&-Drop-Shelf für Dateien, Bilder, Links und ZIPs.",
            Tags=["Shelf","Drag & Drop","Produktivität"]
        },
        new() {
            Name="CrispRun", GitHubRepo="silasnetwin/CrispRun", Hotkey="Ctrl+Space", AccentColor="#4CC9F0",
            Description="Blitzschneller Launcher, Rechner & Converter - Spotlight für Windows.",
            Tags=["Launcher","Rechner","Converter","Commands"]
        },
        new() {
            Name="CrispLauncher", GitHubRepo="silasnetwin/CrispLauncher", Hotkey="", AccentColor="#00E5FF",
            Description="Die CrispSuite Kommandozentrale: Apps, Updates, Marketplace & Plugins.",
            Tags=["Hub","Marketplace","Plugins","Updates"]
        },
    ];

    public static List<CrispAppEntry> GetApps()
    {
        var list = new List<CrispAppEntry>();
        foreach (var info in Catalog)
        {
            var path = FindInstalledPath(info.Name);
            var running = IsRunning(info.Name);
            list.Add(new CrispAppEntry
            {
                Info = info,
                IsInstalled = !string.IsNullOrWhiteSpace(path),
                InstalledPath = path,
                InstalledVersion = path is not null ? TryGetVersion(path) : null,
                IsRunning = running
            });
        }
        return list;
    }

    public static string? FindInstalledPath(string name)
    {
        var exe = name + ".exe";
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), name, exe),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name, exe),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", name, exe),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), name, exe),
        };
        foreach (var c in candidates) if (File.Exists(c)) return c;
        // start menu shortcut
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu) })
        {
            var lnk = Path.Combine(root, "Programs", name + ".lnk");
            if (File.Exists(lnk))
            {
                var target = ResolveShortcutTarget(lnk);
                if (!string.IsNullOrWhiteSpace(target) && File.Exists(target)) return target;
                return lnk; // still counts
            }
        }
        return null;
    }

    public static bool IsRunning(string name)
    {
        try { return Process.GetProcessesByName(name).Any(); } catch { return false; }
    }

    public static void Launch(CrispAppEntry app)
    {
        if (string.IsNullOrWhiteSpace(app.InstalledPath)) return;
        Process.Start(new ProcessStartInfo { FileName = app.InstalledPath, UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(app.InstalledPath) ?? "" });
    }

    public static void OpenFolder(CrispAppEntry app)
    {
        var dir = app.InstalledPath is not null ? Path.GetDirectoryName(app.InstalledPath) : null;
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
    }

    public static async Task<string?> InstallOrUpdateAsync(CrispAppInfo info, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var url = await GetLatestReleaseAssetUrlAsync(info.GitHubRepo, ct);
        if (string.IsNullOrWhiteSpace(url)) throw new InvalidOperationException("Kein Release-Asset gefunden.");

        var targetDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), info.Name);
        Directory.CreateDirectory(targetDir);
        var targetExe = Path.Combine(targetDir, info.ExeName);
        var newExe = targetExe + ".new";

        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CrispLauncher", UpdateManager.CurrentVersion));
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength ?? -1L;
        await using var input = await resp.Content.ReadAsStreamAsync(ct);
        await using var output = new FileStream(newExe, FileMode.Create, FileAccess.Write, FileShare.None);
        var buffer = new byte[81920];
        long readTotal = 0; int read;
        while ((read = await input.ReadAsync(buffer, ct)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
            readTotal += read;
            if (total > 0) progress?.Report((double)readTotal / total);
        }
        output.Close();

        // If running, try to stop (except self)
        if (!info.Name.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase))
        {
            try { foreach (var p in Process.GetProcessesByName(info.Name)) { try { p.Kill(); p.WaitForExit(2000); } catch { } } } catch { }
        }

        if (File.Exists(targetExe)) File.Delete(targetExe);
        File.Move(newExe, targetExe);

        // Start menu shortcut
        var shortcutPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Start Menu\Programs", info.Name + ".lnk");
        InstallService.CreateShortcut(shortcutPath, targetExe, targetDir, $"{info.Name} - CrispSuite");
        return targetExe;
    }

    public static async Task<string?> GetLatestReleaseAssetUrlAsync(string repo, CancellationToken ct = default)
    {
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CrispLauncher", UpdateManager.CurrentVersion));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var resp = await http.GetAsync($"https://api.github.com/repos/{repo}/releases/latest", ct);
        if (!resp.IsSuccessStatusCode) return null;
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (doc.RootElement.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    return a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
            }
        }
        return null;
    }

    public static void Uninstall(CrispAppEntry app)
    {
        if (app.Info.Name.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("CrispLauncher kann über Einstellungen deinstalliert werden.");
        try { foreach (var p in Process.GetProcessesByName(app.Info.Name)) { try { p.Kill(); } catch { } } } catch { }
        if (!string.IsNullOrWhiteSpace(app.InstalledPath))
        {
            try { if (File.Exists(app.InstalledPath)) File.Delete(app.InstalledPath); } catch { }
            var dir = Path.GetDirectoryName(app.InstalledPath);
            try { if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { }
        }
        var shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Start Menu\Programs", app.Info.Name + ".lnk");
        try { if (File.Exists(shortcut)) File.Delete(shortcut); } catch { }
    }

    private static string? TryGetVersion(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            var v = info.ProductVersion ?? info.FileVersion;
            if (string.IsNullOrWhiteSpace(v)) return null;
            // trim build metadata
            var clean = new string(v.TakeWhile(ch => char.IsDigit(ch) || ch == '.').ToArray()).Trim('.');
            return string.IsNullOrWhiteSpace(clean) ? v : clean;
        }
        catch { return null; }
    }

    private static string? ResolveShortcutTarget(string lnkPath)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return null;
            object? shell = Activator.CreateInstance(shellType);
            if (shell is null) return null;
            try
            {
                var shortcut = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                if (shortcut is null) return null;
                return shortcut.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, shortcut, null) as string;
            }
            finally { if (System.Runtime.InteropServices.Marshal.IsComObject(shell)) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
        }
        catch { return null; }
    }
}
