using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.Json;
using CrispLauncher.Models;

namespace CrispLauncher.Services;

public static class CrispSuiteService
{
    public static readonly List<CrispAppInfo> Catalog =
    [
        new() { Name="CrispShot", GitHubRepo="silasnetwin/CrispShot", Hotkey="Ctrl+Shift+S", AccentColor="#00E5FF", Description="Schnelle Screenshots, Annotationen und OCR für Windows 11.", Tags=["Screenshots","OCR","Annotation"] },
        new() { Name="CrispDock", GitHubRepo="silasnetwin/CrispDock", Hotkey="Ctrl+Shift+D", AccentColor="#8B5CF6", Description="Schwebendes Drag-&-Drop-Shelf für Dateien, Bilder, Links und ZIPs.", Tags=["Shelf","Drag & Drop"] },
        new() { Name="CrispRun", GitHubRepo="silasnetwin/CrispRun", Hotkey="Ctrl+Space", AccentColor="#10B981", Description="Blitzschneller Launcher, Rechner und Converter für Windows.", Tags=["Launcher","Rechner"] },
        new() { Name="CrispLauncher", GitHubRepo="silasnetwin/CrispLauncher", Hotkey="", AccentColor="#38BDF8", Description="CrispSuite Kommandozentrale: Apps, Updates, Marketplace und Plugins.", Tags=["Hub","Marketplace"] },
    ];

    public static List<CrispAppEntry> GetApps()
    {
        var list = new List<CrispAppEntry>();
        foreach (var info in Catalog)
        {
            var path = FindInstalledPath(info.Name);
            var (running, ram) = GetProcessStats(info.Name);
            var bmp = LoadHighResIcon(path, 256);
            list.Add(new CrispAppEntry
            {
                Info = info,
                IsInstalled = !string.IsNullOrWhiteSpace(path),
                InstalledPath = path,
                InstalledVersion = path is not null ? TryGetVersion(path) : null,
                IsRunning = running,
                WorkingSetBytes = ram,
                IconBitmap = bmp
            });
        }
        return list;
    }

    public static async Task RefreshUpdateInfoAsync(IEnumerable<CrispAppEntry> apps, CancellationToken ct = default)
    {
        foreach (var app in apps)
        {
            try
            {
                var latest = await GetLatestVersionAsync(app.Info.GitHubRepo, ct);
                if (string.IsNullOrWhiteSpace(latest)) continue;
                app.LatestVersion = latest;
                app.UpdateAvailable = !string.IsNullOrWhiteSpace(app.InstalledVersion) && IsNewer(latest, app.InstalledVersion);
            }
            catch { }
        }
    }

    public static (bool running, long ram) GetProcessStats(string name)
    {
        try
        {
            var procs = Process.GetProcessesByName(name);
            if (procs.Length == 0) return (false, 0);
            long ram = procs.Sum(p => { try { return p.PrivateMemorySize64; } catch { return 0; } });
            foreach (var p in procs) p.Dispose();
            return (true, ram);
        }
        catch { return (false, 0); }
    }

    public static string? FindInstalledPath(string name)
    {
        var exe = name + ".exe";
        var candidates = new[]
        {
            Environment.ProcessPath is not null && Path.GetFileNameWithoutExtension(Environment.ProcessPath).Equals(name, StringComparison.OrdinalIgnoreCase) ? Environment.ProcessPath : null,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), name, exe),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name, exe),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", name, exe),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), name, exe),
        };
        foreach (var c in candidates) if (!string.IsNullOrWhiteSpace(c) && File.Exists(c)) return c;
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu) })
        {
            var lnk = Path.Combine(root, "Programs", name + ".lnk");
            if (File.Exists(lnk))
            {
                var target = ResolveShortcutTarget(lnk);
                if (!string.IsNullOrWhiteSpace(target) && File.Exists(target)) return target;
            }
        }
        return null;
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
        await using (var output = new FileStream(newExe, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var buffer = new byte[81920];
            long readTotal = 0; int read;
            while ((read = await input.ReadAsync(buffer, ct)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
                readTotal += read;
                if (total > 0) progress?.Report((double)readTotal / total);
            }
        }

        if (!info.Name.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase))
        {
            try { foreach (var p in Process.GetProcessesByName(info.Name)) { try { p.Kill(); p.WaitForExit(2000); } catch { } p.Dispose(); } } catch { }
        }
        if (File.Exists(targetExe)) File.Delete(targetExe);
        File.Move(newExe, targetExe);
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

    public static async Task<string?> GetLatestReleaseNotesAsync(string repo, CancellationToken ct = default)
    {
        try
        {
            using var http = new HttpClient();
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CrispLauncher", UpdateManager.CurrentVersion));
            http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var resp = await http.GetAsync($"https://api.github.com/repos/{repo}/releases/latest", ct);
            if (!resp.IsSuccessStatusCode) return null;
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var body = doc.RootElement.TryGetProperty("body", out var b) ? b.GetString() : null;
            if (string.IsNullOrWhiteSpace(body)) return null;
            body = body.Replace("\r", "").Trim();
            return body.Length > 1600 ? body[..1600] + "\n..." : body;
        }
        catch { return null; }
    }

    public static async Task<string?> GetLatestVersionAsync(string repo, CancellationToken ct = default)
    {
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CrispLauncher", UpdateManager.CurrentVersion));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var resp = await http.GetAsync($"https://api.github.com/repos/{repo}/releases/latest", ct);
        if (!resp.IsSuccessStatusCode) return null;
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var tag = doc.RootElement.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        return NormalizeVersion(tag);
    }

    public static void Uninstall(CrispAppEntry app)
    {
        if (app.Info.Name.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("CrispLauncher kann über Einstellungen deinstalliert werden.");
        try { foreach (var p in Process.GetProcessesByName(app.Info.Name)) { try { p.Kill(); p.WaitForExit(1500); } catch { } p.Dispose(); } } catch { }
        if (!string.IsNullOrWhiteSpace(app.InstalledPath))
        {
            try { if (File.Exists(app.InstalledPath)) File.Delete(app.InstalledPath); } catch { }
            var dir = Path.GetDirectoryName(app.InstalledPath);
            try { if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { }
        }
        var shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Start Menu\Programs", app.Info.Name + ".lnk");
        try { if (File.Exists(shortcut)) File.Delete(shortcut); } catch { }
    }

    public static Bitmap? LoadHighResIcon(string? path, int size)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            // Try SHGetImageList jumbo (256)
            var shinfo = new SHFILEINFO();
            var flags = SHGFI_SYSICONINDEX;
            var hr = SHGetFileInfo(path, 0, ref shinfo, (uint)Marshal.SizeOf(shinfo), flags);
            if (hr != IntPtr.Zero)
            {
                var iid = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"); // IImageList
                int imageListSize = size >= 256 ? SHIL_JUMBO : SHIL_EXTRALARGE;
                if (SHGetImageList(imageListSize, ref iid, out var ppv) == 0 && ppv != IntPtr.Zero)
                {
                    try
                    {
                        var vtable = Marshal.ReadIntPtr(ppv);
                        // IImageList::GetIcon is index 10 (0-based) in vtable? Actually: QueryInterface,AddRef,Release,Draw,ReplaceIcon,Add,Replace,Remove,GetIcon,...
                        // IUnknown(3) + Draw(1)+ReplaceIcon(1)+Add(1)+Replace(1)+Remove(1)+GetIcon(1) => GetIcon is 10th (index 9)
                        var getIconPtr = Marshal.ReadIntPtr(vtable, IntPtr.Size * 10);
                        var getIcon = Marshal.GetDelegateForFunctionPointer<ImageListGetIcon>(getIconPtr);
                        int hIcon = 0;
                        // ILD_TRANSPARENT = 1
                        if (getIcon(ppv, shinfo.iIcon, 1, out hIcon) == 0 && hIcon != 0)
                        {
                            using var icon = Icon.FromHandle((IntPtr)hIcon);
                            var bmp = icon.ToBitmap();
                            DestroyIcon((IntPtr)hIcon);
                            // ensure requested size
                            if (bmp.Width != size)
                            {
                                var scaled = new Bitmap(size, size);
                                using (var g = Graphics.FromImage(scaled))
                                {
                                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                    g.SmoothingMode = SmoothingMode.AntiAlias;
                                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                                    g.Clear(Color.Transparent);
                                    g.DrawImage(bmp, 0, 0, size, size);
                                }
                                bmp.Dispose();
                                return scaled;
                            }
                            return bmp;
                        }
                    }
                    finally { Marshal.Release(ppv); }
                }
            }
        }
        catch { }
        // fallback
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            using var icon = Icon.ExtractAssociatedIcon(path);
            if (icon is null) return null;
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                g.DrawIcon(icon, new Rectangle(0, 0, size, size));
            }
            return bmp;
        }
        catch { return null; }
    }

    private static string? TryGetVersion(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            var v = info.ProductVersion ?? info.FileVersion;
            if (string.IsNullOrWhiteSpace(v)) return null;
            var clean = new string(v.TakeWhile(ch => char.IsDigit(ch) || ch == '.').ToArray()).Trim('.');
            return string.IsNullOrWhiteSpace(clean) ? v : clean;
        }
        catch { return null; }
    }

    private static bool IsNewer(string latest, string current)
    {
        if (Version.TryParse(NormalizeVersion(latest), out var l) && Version.TryParse(NormalizeVersion(current), out var c))
            return new Version(l.Major, Math.Max(0, l.Minor), Math.Max(0, l.Build)) > new Version(c.Major, Math.Max(0, c.Minor), Math.Max(0, c.Build));
        return false;
    }

    private static string NormalizeVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        value = value.Trim();
        if (value.StartsWith("v", StringComparison.OrdinalIgnoreCase)) value = value[1..];
        return new string(value.TakeWhile(ch => char.IsDigit(ch) || ch == '.').ToArray()).Trim('.');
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
            finally { if (Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell); }
        }
        catch { return null; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO { public IntPtr hIcon; public int iIcon; public uint dwAttributes; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName; }
    private const uint SHGFI_SYSICONINDEX = 0x000004000;
    private const int SHIL_JUMBO = 0x4; // 256
    private const int SHIL_EXTRALARGE = 0x2; // 48
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);
    [DllImport("shell32.dll", EntryPoint = "#727")] private static extern int SHGetImageList(int iImageList, ref Guid riid, out IntPtr ppvObj);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr hIcon);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ImageListGetIcon(IntPtr self, int i, int flags, out int picon);
}
