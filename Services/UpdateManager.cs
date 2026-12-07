using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace CrispLauncher.Services;

public sealed record UpdateCheckResult(
    string CurrentVersion,
    string LatestVersion,
    string ReleaseNotes,
    string DownloadUrl,
    string HtmlUrl)
{
    public bool IsUpdateAvailable => UpdateManager.IsNewer(LatestVersion, CurrentVersion);
}

public static class UpdateManager
{
    private const string LatestReleaseApi = "https://api.github.com/repos/silasnetwin/CrispLauncher/releases/latest";
    public static string CurrentVersion
    {
        get
        {
            try
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                if (v is null) return "1.0.0";
                return $"{v.Major}.{v.Minor}.{v.Build}";
            }
            catch { return "1.0.0"; }
        }
    }

    public static async Task<UpdateCheckResult?> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CrispLauncher", CurrentVersion));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        using var resp = await http.GetAsync(LatestReleaseApi, ct);
        if (!resp.IsSuccessStatusCode) return null;

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = doc.RootElement;

        var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? string.Empty : string.Empty;
        var notes = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() ?? string.Empty : string.Empty;
        var htmlUrl = root.TryGetProperty("html_url", out var htmlEl) ? htmlEl.GetString() ?? "https://github.com/silasnetwin/CrispLauncher/releases/latest" : "https://github.com/silasnetwin/CrispLauncher/releases/latest";

        string downloadUrl = string.Empty;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    downloadUrl = asset.TryGetProperty("browser_download_url", out var d) ? d.GetString() ?? string.Empty : string.Empty;
                    if (name.Equals("CrispLauncher.exe", StringComparison.OrdinalIgnoreCase)) break;
                }
            }
        }

        var latest = NormalizeVersion(tag);
        if (string.IsNullOrWhiteSpace(latest)) return null;
        return new UpdateCheckResult(CurrentVersion, latest, notes, downloadUrl, htmlUrl);
    }

    public static bool IsNewer(string latest, string current)
    {
        if (Version.TryParse(NormalizeVersion(latest), out var l) && Version.TryParse(NormalizeVersion(current), out var c))
        {
            // Normalize to 3-part comparison
            l = new Version(l.Major, Math.Max(0, l.Minor), Math.Max(0, l.Build));
            c = new Version(c.Major, Math.Max(0, c.Minor), Math.Max(0, c.Build));
            return l > c;
        }
        return false;
    }

    public static string NormalizeVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        value = value.Trim();
        if (value.StartsWith("v", StringComparison.OrdinalIgnoreCase)) value = value[1..];
        // keep only digits and dots prefix
        var chars = value.TakeWhile(ch => char.IsDigit(ch) || ch == '.').ToArray();
        return new string(chars).Trim('.');
    }

    public static async Task<string?> DownloadUpdateAsync(string downloadUrl, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(downloadUrl)) return null;
        var exe = Environment.ProcessPath ?? InstallService.ExePath;
        var dir = Path.GetDirectoryName(exe) ?? InstallService.InstallDir;
        Directory.CreateDirectory(dir);
        var newPath = Path.Combine(dir, "CrispLauncher.exe.new");

        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CrispLauncher", CurrentVersion));
        using var resp = await http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        var total = resp.Content.Headers.ContentLength ?? -1L;
        await using var input = await resp.Content.ReadAsStreamAsync(ct);
        await using var output = new FileStream(newPath, FileMode.Create, FileAccess.Write, FileShare.None);
        var buffer = new byte[81920];
        long readTotal = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, ct)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
            readTotal += read;
            if (total > 0) progress?.Report((double)readTotal / total);
        }

        return newPath;
    }

    public static void ApplyUpdateAndRestart(string newExePath)
    {
        var exe = Environment.ProcessPath ?? InstallService.ExePath;
        var pid = Environment.ProcessId;
        var scriptPath = Path.Combine(Path.GetTempPath(), "crisplauncher_update.ps1");
        var script = $@"
$ErrorActionPreference = 'SilentlyContinue'
for ($i=0; $i -lt 120; $i++) {{
  $p = Get-Process -Id {pid} -ErrorAction SilentlyContinue
  if (-not $p) {{ break }}
  Start-Sleep -Milliseconds 250
}}
Start-Sleep -Milliseconds 300
Copy-Item -LiteralPath '{EscapePs(newExePath)}' -Destination '{EscapePs(exe)}' -Force
Start-Process -FilePath '{EscapePs(exe)}'
Start-Sleep -Milliseconds 300
Remove-Item -LiteralPath '{EscapePs(newExePath)}' -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath '{EscapePs(scriptPath)}' -Force -ErrorAction SilentlyContinue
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
