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
    public const string LauncherRepo = "syphon161/CrispLauncher";
    private const string LatestReleaseApi = "https://api.github.com/repos/" + LauncherRepo + "/releases/latest";

    private static readonly HashSet<string> TrustedDownloadHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.com",
        "objects.githubusercontent.com",
        "github-releases.githubusercontent.com",
        "raw.githubusercontent.com",
        "release-assets.githubusercontent.com"
    };

    public static void EnsureTrustedDownloadUrl(string? url, bool allowRawGithub = false)
    {
        if (string.IsNullOrWhiteSpace(url)) throw new InvalidOperationException("Download-URL fehlt.");
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) throw new InvalidOperationException("Download-URL ist ungültig.");
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Nur HTTPS-Downloads sind erlaubt.");

        var host = uri.Host;
        bool trusted = TrustedDownloadHosts.Contains(host)
            || host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase)
            || (!allowRawGithub ? false : host.Equals("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase));
        if (!trusted)
            throw new InvalidOperationException($"Download-Host nicht vertrauenswürdig: {host}");
    }

    public static async Task EnsureGitHubApiSuccessAsync(HttpResponseMessage resp, CancellationToken ct = default)
    {
        if (resp.IsSuccessStatusCode) return;

        string body = string.Empty;
        try { body = (await resp.Content.ReadAsStringAsync(ct)).Trim(); } catch { }

        if ((int)resp.StatusCode == 429 || ((int)resp.StatusCode == 403 && (body.Contains("rate limit", StringComparison.OrdinalIgnoreCase) || resp.Headers.Contains("X-RateLimit-Remaining"))))
        {
            string resetInfo = "";
            try
            {
                if (resp.Headers.TryGetValues("X-RateLimit-Reset", out var vals))
                {
                    var raw = vals.FirstOrDefault();
                    if (long.TryParse(raw, out var unix))
                    {
                        var reset = DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime();
                        resetInfo = $" (Reset ca. {reset:HH:mm:ss})";
                    }
                }
            }
            catch { }
            throw new InvalidOperationException($"GitHub API Rate-Limit erreicht{resetInfo}. Bitte später erneut versuchen oder in GitHub anmelden.");
        }

        if ((int)resp.StatusCode == 403)
            throw new InvalidOperationException("GitHub-Zugriff verweigert (HTTP 403). Möglicherweise Rate-Limit oder Netzwerk-Policy.");

        if ((int)resp.StatusCode == 404)
            throw new InvalidOperationException("Release nicht gefunden (HTTP 404).");

        throw new InvalidOperationException($"GitHub-Anfrage fehlgeschlagen (HTTP {(int)resp.StatusCode}).");
    }

    public static async Task<string?> TryGetSha256ForAssetAsync(string repo, string assetName, CancellationToken ct = default)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CrispLauncher", CurrentVersion));
            http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            using var resp = await http.GetAsync($"https://api.github.com/repos/{repo}/releases/latest", ct);
            if (!resp.IsSuccessStatusCode) return null;
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = doc.RootElement;

            // 1) Look for a checksum asset (e.g. CrispLauncher.exe.sha256 / SHA256SUMS.txt)
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var n) ? (n.GetString() ?? "") : "";
                    if (name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase) ||
                        name.EndsWith(".sha256.txt", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("checksums.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        var url = asset.TryGetProperty("browser_download_url", out var d) ? d.GetString() : null;
                        if (string.IsNullOrWhiteSpace(url)) continue;
                        EnsureTrustedDownloadUrl(url);
                        using var sumResp = await http.GetAsync(url, ct);
                        if (!sumResp.IsSuccessStatusCode) continue;
                        var content = await sumResp.Content.ReadAsStringAsync(ct);
                        var hash = ParseSha256FromChecksumText(content, assetName);
                        if (!string.IsNullOrWhiteSpace(hash)) return hash;
                    }
                }

                // 2) Check release body for a hash line
                var body = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
                var fromBody = ParseSha256FromChecksumText(body, assetName);
                if (!string.IsNullOrWhiteSpace(fromBody)) return fromBody;
            }

            return null;
        }
        catch { return null; }
    }

    public static string? ParseSha256FromChecksumText(string text, string assetName)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var lines = text.Replace("\r", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var line in lines)
        {
            // formats: "<hash>  filename" or "<hash> *filename" or "filename: <hash>"
            var parts = line.Split(new[] { ' ', '\t', '*' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length >= 2)
            {
                var hash = parts.FirstOrDefault(p => System.Text.RegularExpressions.Regex.IsMatch(p, "^[a-fA-F0-9]{64}$"));
                if (hash is null) continue;
                if (line.Contains(assetName, StringComparison.OrdinalIgnoreCase) || parts.Length == 2)
                    return hash.ToLowerInvariant();
            }
            else if (parts.Length == 1 && System.Text.RegularExpressions.Regex.IsMatch(parts[0], "^[a-fA-F0-9]{64}$"))
            {
                // single hash only (assume it's for the asset)
                return parts[0].ToLowerInvariant();
            }
        }
        return null;
    }

    public static async Task<string> ComputeSha256Async(string filePath, CancellationToken ct = default)
    {
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        using var sha = System.Security.Cryptography.SHA256.Create();
        var hash = await sha.ComputeHashAsync(stream, ct);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static async Task VerifyDownloadedFileAsync(string filePath, string? downloadUrl, string? repoForChecksum = null, string? assetNameForChecksum = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            throw new InvalidOperationException("Heruntergeladene Datei fehlt.");

        var fi = new FileInfo(filePath);
        if (fi.Length < 1024) throw new InvalidOperationException("Heruntergeladene Datei ist ungültig (zu klein).");

        if (!string.IsNullOrWhiteSpace(downloadUrl))
            EnsureTrustedDownloadUrl(downloadUrl);

        if (!string.IsNullOrWhiteSpace(repoForChecksum) && !string.IsNullOrWhiteSpace(assetNameForChecksum))
        {
            var expected = await TryGetSha256ForAssetAsync(repoForChecksum, assetNameForChecksum, ct);
            if (!string.IsNullOrWhiteSpace(expected))
            {
                var actual = await ComputeSha256Async(filePath, ct);
                if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"SHA256-Prüfung fehlgeschlagen. Erwartet: {expected}, erhalten: {actual}.");
            }
            // If no checksum is published, we still proceed (domain was validated).
        }
    }
    public static string CurrentVersion
    {
        get
        {
            try
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                if (v is null) return "5.3.0";
                return $"{v.Major}.{v.Minor}.{v.Build}";
            }
            catch { return "5.3.0"; }
        }
    }

    public static async Task<UpdateCheckResult?> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CrispLauncher", CurrentVersion));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        using var resp = await http.GetAsync(LatestReleaseApi, ct);
        await EnsureGitHubApiSuccessAsync(resp, ct);

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = doc.RootElement;

        var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? string.Empty : string.Empty;
        var notes = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() ?? string.Empty : string.Empty;
        var htmlUrl = root.TryGetProperty("html_url", out var htmlEl) ? htmlEl.GetString() ?? $"https://github.com/{LauncherRepo}/releases/latest" : $"https://github.com/{LauncherRepo}/releases/latest";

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

        if (!string.IsNullOrWhiteSpace(downloadUrl))
            EnsureTrustedDownloadUrl(downloadUrl);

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
        EnsureTrustedDownloadUrl(downloadUrl);

        var exe = Environment.ProcessPath ?? InstallService.ExePath;
        var dir = Path.GetDirectoryName(exe) ?? InstallService.InstallDir;
        Directory.CreateDirectory(dir);
        var newPath = Path.Combine(dir, "CrispLauncher.exe.new");

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CrispLauncher", CurrentVersion));
            using var resp = await http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode)
                throw new InvalidOperationException($"Download fehlgeschlagen (HTTP {(int)resp.StatusCode}).");

            var total = resp.Content.Headers.ContentLength ?? -1L;
            await using var input = await resp.Content.ReadAsStreamAsync(ct);
            await using (var output = new FileStream(newPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[81920];
                long readTotal = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    readTotal += read;
                    if (total > 0) progress?.Report((double)readTotal / total);
                }
            }

            await VerifyDownloadedFileAsync(newPath, downloadUrl, LauncherRepo, "CrispLauncher.exe", ct);
            return newPath;
        }
        catch
        {
            try { if (File.Exists(newPath)) File.Delete(newPath); } catch { }
            throw;
        }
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
$bak = '{EscapePs(exe)}' + '.bak'
try {{ if (Test-Path -LiteralPath $bak) {{ Remove-Item -LiteralPath $bak -Force -ErrorAction SilentlyContinue }} }} catch {{}}
try {{ if (Test-Path -LiteralPath '{EscapePs(exe)}') {{ Copy-Item -LiteralPath '{EscapePs(exe)}' -Destination $bak -Force -ErrorAction SilentlyContinue }} }} catch {{}}
Copy-Item -LiteralPath '{EscapePs(newExePath)}' -Destination '{EscapePs(exe)}' -Force
Start-Process -FilePath '{EscapePs(exe)}'
Start-Sleep -Milliseconds 300
Remove-Item -LiteralPath '{EscapePs(newExePath)}' -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $bak -Force -ErrorAction SilentlyContinue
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
