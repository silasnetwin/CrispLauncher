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

    public static List<CrispAppEntry> GetApps(IReadOnlyList<CrispAppEntry>? previous = null)
    {
        var list = new List<CrispAppEntry>(Catalog.Count);
        foreach (var info in Catalog)
        {
            var path = FindInstalledPath(info.Name);
            var (running, ram) = GetProcessStats(info.Name);

            // Reuse previously loaded icon when the resolved path is unchanged.
            Bitmap? bmp = null;
            var prev = previous?.FirstOrDefault(x => x.Info.Name.Equals(info.Name, StringComparison.OrdinalIgnoreCase));
            if (prev?.IconBitmap is not null && string.Equals(prev.InstalledPath, path, StringComparison.OrdinalIgnoreCase))
            {
                bmp = prev.IconBitmap;
            }
            else
            {
                bmp = LoadHighResIcon(path, 256);
            }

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
        if (string.IsNullOrWhiteSpace(url)) throw new InvalidOperationException("Kein Release-Asset (.exe) im neuesten GitHub-Release gefunden.");

        UpdateManager.EnsureTrustedDownloadUrl(url);

        var targetDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), info.Name);
        Directory.CreateDirectory(targetDir);
        var targetExe = Path.Combine(targetDir, info.ExeName);
        var newExe = targetExe + ".new";

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CrispLauncher", UpdateManager.CurrentVersion));
            using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode)
                throw new InvalidOperationException($"Download fehlgeschlagen (HTTP {(int)resp.StatusCode}).");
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

            await UpdateManager.VerifyDownloadedFileAsync(newExe, url, info.GitHubRepo, info.ExeName, ct);
        }
        catch
        {
            try { if (File.Exists(newExe)) File.Delete(newExe); } catch { }
            throw;
        }

        if (!info.Name.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase))
        {
            try { foreach (var p in Process.GetProcessesByName(info.Name)) { try { p.Kill(); p.WaitForExit(2000); } catch { } p.Dispose(); } } catch { }
        }

        var backupExe = targetExe + ".bak";
        try
        {
            if (File.Exists(backupExe)) File.Delete(backupExe);
            if (File.Exists(targetExe))
            {
                try { File.Move(targetExe, backupExe); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    throw new InvalidOperationException($"'{info.Name}' konnte nicht aktualisiert werden, weil die Datei gesperrt ist. Bitte die App schließen und erneut versuchen.", ex);
                }
            }

            File.Move(newExe, targetExe);

            try { if (File.Exists(backupExe)) File.Delete(backupExe); } catch { }
        }
        catch
        {
            try { if (!File.Exists(targetExe) && File.Exists(backupExe)) File.Move(backupExe, targetExe); } catch { }
            try { if (File.Exists(newExe)) File.Delete(newExe); } catch { }
            throw;
        }

        var shortcutPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Start Menu\Programs", info.Name + ".lnk");
        InstallService.CreateShortcut(shortcutPath, targetExe, targetDir, $"{info.Name} - CrispSuite");
        return targetExe;
    }

    public static async Task<string?> GetLatestReleaseAssetUrlAsync(string repo, CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CrispLauncher", UpdateManager.CurrentVersion));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var resp = await http.GetAsync($"https://api.github.com/repos/{repo}/releases/latest", ct);
        await UpdateManager.EnsureGitHubApiSuccessAsync(resp, ct);
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (doc.RootElement.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    var url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(url)) UpdateManager.EnsureTrustedDownloadUrl(url);
                    return url;
                }
            }
        }
        return null;
    }

    public static async Task<string?> GetLatestReleaseNotesAsync(string repo, CancellationToken ct = default)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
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
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CrispLauncher", UpdateManager.CurrentVersion));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var resp = await http.GetAsync($"https://api.github.com/repos/{repo}/releases/latest", ct);
        await UpdateManager.EnsureGitHubApiSuccessAsync(resp, ct);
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

            // 1) Best quality: SHGetImageList JUMBO (256) then downscale.
            var bmp = TryGetShellImageIcon(path, SHIL_JUMBO);
            if (bmp is null) bmp = TryGetShellImageIcon(path, SHIL_EXTRALARGE);
            if (bmp is null) bmp = TryGetShellImageIcon(path, SHIL_LARGE);
            if (bmp is null) bmp = TryExtractIconEx(path, large: true);
            if (bmp is null) bmp = TryExtractIconEx(path, large: false);

            // 2) Fallback: associated icon
            if (bmp is null)
            {
                using var extracted = Icon.ExtractAssociatedIcon(path);
                if (extracted is not null)
                    bmp = extracted.ToBitmap();
            }

            if (bmp is null) return null;
            using (bmp)
            {
                return ScaleBitmapHighQuality(bmp, Math.Max(16, size));
            }
        }
        catch { return null; }
    }

    private static Bitmap? TryGetShellImageIcon(string path, int imageListSize)
    {
        IntPtr ppv = IntPtr.Zero;
        int hIcon = 0;
        try
        {
            var shinfo = new SHFILEINFO();
            var hr = SHGetFileInfo(path, 0, ref shinfo, (uint)Marshal.SizeOf(shinfo), SHGFI_SYSICONINDEX);
            if (hr == IntPtr.Zero) return null;

            var iid = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"); // IImageList
            if (SHGetImageList(imageListSize, ref iid, out ppv) != 0 || ppv == IntPtr.Zero) return null;

            var vtable = Marshal.ReadIntPtr(ppv);
            // IImageList::GetIcon is vtable index 10
            var getIconPtr = Marshal.ReadIntPtr(vtable, IntPtr.Size * 10);
            var getIcon = Marshal.GetDelegateForFunctionPointer<ImageListGetIcon>(getIconPtr);
            // ILD_IMAGE = 0x20
            if (getIcon(ppv, shinfo.iIcon, 0x00000020, out hIcon) != 0 || hIcon == 0) return null;

            using var icon = Icon.FromHandle((IntPtr)hIcon);
            using var rawBmp = icon.ToBitmap();
            return new Bitmap(rawBmp);
        }
        catch { return null; }
        finally
        {
            if (hIcon != 0) DestroyIcon((IntPtr)hIcon);
            if (ppv != IntPtr.Zero) Marshal.Release(ppv);
        }
    }

    private static Bitmap? TryExtractIconEx(string path, bool large)
    {
        IntPtr[] largeIcons = new IntPtr[1];
        IntPtr[] smallIcons = new IntPtr[1];
        try
        {
            uint count = ExtractIconEx(path, 0, large ? largeIcons : null, large ? null : smallIcons, 1);
            IntPtr hIcon = large ? largeIcons[0] : smallIcons[0];
            if (count == 0 || hIcon == IntPtr.Zero)
            {
                if (largeIcons[0] != IntPtr.Zero) DestroyIcon(largeIcons[0]);
                if (smallIcons[0] != IntPtr.Zero) DestroyIcon(smallIcons[0]);
                return null;
            }
            try
            {
                using var icon = Icon.FromHandle(hIcon);
                using var rawBmp = icon.ToBitmap();
                return new Bitmap(rawBmp);
            }
            finally
            {
                if (hIcon != IntPtr.Zero) DestroyIcon(hIcon);
            }
        }
        catch { return null; }
    }

    private static Bitmap ScaleBitmapHighQuality(Bitmap source, int size)
    {
        var dest = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(dest))
        {
            g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
            g.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighQuality;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            g.DrawImage(source, new Rectangle(0, 0, size, size), new Rectangle(0, 0, source.Width, source.Height), GraphicsUnit.Pixel);
        }
        return dest;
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
    private const int SHIL_LARGE = 0x0; // 32
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);
    [DllImport("shell32.dll", EntryPoint = "#727")] private static extern int SHGetImageList(int iImageList, ref Guid riid, out IntPtr ppvObj);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint ExtractIconEx(string lpszFile, int nIconIndex, IntPtr[]? phiconLarge, IntPtr[]? phiconSmall, uint nIcons);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr hIcon);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ImageListGetIcon(IntPtr self, int i, int flags, out int picon);
}
