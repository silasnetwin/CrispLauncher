using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using CrispLauncher.Models;
using Microsoft.Win32;

namespace CrispLauncher.Services;

public static class LibraryScanner
{
    private static readonly string[] NoiseTokens =
    [
        "uninstall", "unins000", "unins001", "setup", "installer", "updater", "update",
        "helper", "crashpad", "crash reporter", "crashhandler", "redist", "vcredist",
        "directx", "dxsetup", "vc_redist", "webhelper", "repair", "modify", "readme",
        "license", "eula", "changelog", "release notes"
    ];

    public static List<LibraryItem> ScanAll()
    {
        var items = new List<LibraryItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddRange(IEnumerable<LibraryItem> source)
        {
            foreach (var item in source)
            {
                if (string.IsNullOrWhiteSpace(item.Title)) continue;
                if (IsNoiseName(item.Title) || IsNoisePath(item.ExecutablePath)) continue;
                var title = CleanDisplayName(item.Title);
                if (string.IsNullOrWhiteSpace(title)) continue;

                // clone with cleaned title
                var clean = new LibraryItem
                {
                    Id = item.Id,
                    Title = title,
                    ExecutablePath = item.ExecutablePath,
                    LaunchArguments = item.LaunchArguments,
                    WorkingDirectory = item.WorkingDirectory,
                    Platform = item.Platform,
                    Kind = item.Kind,
                    InstallPath = item.InstallPath,
                    CoverImagePath = item.CoverImagePath,
                    IconImage = item.IconImage,
                    CoverImage = item.CoverImage,
                    LastLaunched = item.LastLaunched,
                    IsFavorite = item.IsFavorite,
                    IsManual = item.IsManual
                };

                var key = !string.IsNullOrWhiteSpace(clean.ExecutablePath)
                    ? clean.ExecutablePath.ToLowerInvariant() + "|" + clean.Title.ToLowerInvariant()
                    : clean.Platform.ToLowerInvariant() + "|" + clean.Title.ToLowerInvariant();
                if (seen.Add(key)) items.Add(clean);
            }
        }

        AddRange(ScanSteam());
        AddRange(ScanEpic());
        AddRange(ScanRiot());
        AddRange(ScanMinecraft());
        AddRange(ScanXboxAndStartMenuGames());
        AddRange(ScanCrispSuite());
        AddRange(ScanDesktopAndStartMenuApps());

        return items
            .OrderBy(i => i.Kind switch { LibraryKind.CrispSuite => 0, LibraryKind.Game => 1, _ => 2 })
            .ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static IEnumerable<LibraryItem> ScanSteam()
    {
        var results = new List<LibraryItem>();
        var steamRoot = GetSteamInstallPath();
        if (string.IsNullOrWhiteSpace(steamRoot) || !Directory.Exists(steamRoot)) return results;

        var libraryFolders = new List<string> { steamRoot };
        var vdfPath = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdfPath))
        {
            try
            {
                var text = File.ReadAllText(vdfPath);
                foreach (Match m in Regex.Matches(text, "\"path\"\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase))
                {
                    var p = m.Groups[1].Value.Replace("\\\\", "\\");
                    if (Directory.Exists(p)) libraryFolders.Add(p);
                }
            }
            catch { }
        }

        foreach (var lib in libraryFolders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var steamApps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(steamApps)) continue;
            string[] manifests;
            try { manifests = Directory.GetFiles(steamApps, "appmanifest_*.acf"); } catch { continue; }

            foreach (var manifest in manifests)
            {
                try
                {
                    var text = File.ReadAllText(manifest);
                    var appId = MatchVdf(text, "appid");
                    var name = MatchVdf(text, "name");
                    var installDir = MatchVdf(text, "installdir");
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(appId)) continue;
                    if (IsNoiseName(name)) continue;
                    if (name.Contains("Redistributable", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Contains("Proton", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Contains("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase)) continue;

                    var fullInstall = !string.IsNullOrWhiteSpace(installDir) ? Path.Combine(steamApps, "common", installDir) : null;
                    var exe = ResolveBestExe(fullInstall, name);
                    var cover = FindSteamCover(steamRoot, appId);

                    results.Add(new LibraryItem
                    {
                        Title = name,
                        Platform = "Steam",
                        Kind = LibraryKind.Game,
                        ExecutablePath = exe ?? $"steam://rungameid/{appId}",
                        WorkingDirectory = fullInstall ?? string.Empty,
                        InstallPath = fullInstall,
                        CoverImagePath = cover
                    });
                }
                catch { }
            }
        }

        return results;
    }

    private static string? FindSteamCover(string steamRoot, string appId)
    {
        var cacheRoot = Path.Combine(steamRoot, "appcache", "librarycache");
        var candidates = new[]
        {
            Path.Combine(cacheRoot, $"{appId}_library_600x900.jpg"),
            Path.Combine(cacheRoot, $"{appId}_library_600x900x2.jpg"),
            Path.Combine(cacheRoot, appId, "library_600x900.jpg"),
            Path.Combine(cacheRoot, appId, "library_600x900x2.jpg"),
        };
        foreach (var c in candidates) if (File.Exists(c)) return c;
        try
        {
            var dir = Path.Combine(cacheRoot, appId);
            if (Directory.Exists(dir))
            {
                var match = Directory.GetFiles(dir, "*600x900*.jpg").FirstOrDefault();
                if (match is not null) return match;
            }
        }
        catch { }
        return null;
    }

    private static IEnumerable<LibraryItem> ScanEpic()
    {
        var results = new List<LibraryItem>();
        var manifestDir = @"C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests";
        if (!Directory.Exists(manifestDir)) return results;

        string[] files;
        try { files = Directory.GetFiles(manifestDir, "*.item"); } catch { return results; }

        foreach (var file in files)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var root = doc.RootElement;
                var name = GetJsonString(root, "DisplayName");
                if (string.IsNullOrWhiteSpace(name) || IsNoiseName(name)) continue;
                var installLocation = GetJsonString(root, "InstallLocation");
                var launchExe = GetJsonString(root, "LaunchExecutable");
                var appName = GetJsonString(root, "AppName");
                var catalogNamespace = GetJsonString(root, "CatalogNamespace");
                var catalogItemId = GetJsonString(root, "CatalogItemId");

                var isApp = root.TryGetProperty("bIsApplication", out var bApp) && bApp.ValueKind == JsonValueKind.True;
                if (!isApp && string.IsNullOrWhiteSpace(launchExe)) continue;

                string exePath = string.Empty;
                if (!string.IsNullOrWhiteSpace(installLocation) && !string.IsNullOrWhiteSpace(launchExe))
                    exePath = Path.Combine(installLocation, launchExe);

                string launchUri = string.Empty;
                if (!string.IsNullOrWhiteSpace(catalogNamespace) && !string.IsNullOrWhiteSpace(catalogItemId) && !string.IsNullOrWhiteSpace(appName))
                    launchUri = $"com.epicgames.launcher://apps/{catalogNamespace}%3A{catalogItemId}%3A{appName}?action=launch&silent=true";

                results.Add(new LibraryItem
                {
                    Title = name,
                    Platform = "Epic Games",
                    Kind = LibraryKind.Game,
                    ExecutablePath = !string.IsNullOrWhiteSpace(launchUri) ? launchUri : exePath,
                    WorkingDirectory = installLocation ?? string.Empty,
                    InstallPath = installLocation,
                    CoverImagePath = null
                });
            }
            catch { }
        }

        return results;
    }

    private static IEnumerable<LibraryItem> ScanRiot()
    {
        var results = new List<LibraryItem>();
        var riotClient = FindRiotClientServices();
        if (string.IsNullOrWhiteSpace(riotClient) || !File.Exists(riotClient)) return results;

        var known = new (string Product, string Name, string Folder)[]
        {
            ("valorant", "VALORANT", "VALORANT"),
            ("bacon", "League of Legends", "League of Legends"),
            ("league_of_legends", "League of Legends", "League of Legends"),
        };
        var roots = new[] { @"C:\Riot Games", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Riot Games") };

        bool anyFound = false;
        foreach (var (product, name, folder) in known)
        {
            bool present = roots.Any(r => Directory.Exists(Path.Combine(r, folder)));
            if (!present) continue;
            anyFound = true;
            results.Add(new LibraryItem
            {
                Title = name,
                Platform = "Riot Games",
                Kind = LibraryKind.Game,
                ExecutablePath = riotClient,
                LaunchArguments = $"--launch-product={product} --launch-patchline=live",
                WorkingDirectory = Path.GetDirectoryName(riotClient) ?? string.Empty,
                InstallPath = Path.GetDirectoryName(riotClient)
            });
        }

        if (!anyFound)
        {
            // Only show Riot Client if we can confirm it's installed (exists)
            // but avoid generic clutter; skip.
        }

        return results.DistinctBy(r => r.Title);
    }

    private static IEnumerable<LibraryItem> ScanMinecraft()
    {
        var results = new List<LibraryItem>();
        var candidates = new List<string?>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Minecraft Launcher\MinecraftLauncher.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Minecraft Launcher\MinecraftLauncher.exe"),
        };
        var exe = candidates.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p));
        if (!string.IsNullOrWhiteSpace(exe))
        {
            results.Add(new LibraryItem
            {
                Title = "Minecraft",
                Platform = "Minecraft",
                Kind = LibraryKind.Game,
                ExecutablePath = exe,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? string.Empty,
                InstallPath = Path.GetDirectoryName(exe)
            });
        }
        return results;
    }

    private static IEnumerable<LibraryItem> ScanXboxAndStartMenuGames()
    {
        // Conservative: don't guess random apps as games. Real games come from Steam/Epic/Riot/Minecraft manifests.
        return Array.Empty<LibraryItem>();
    }

    private static IEnumerable<LibraryItem> ScanCrispSuite()
    {
        var results = new List<LibraryItem>();
        var names = new[] { "CrispShot", "CrispDock", "CrispRun" };
        var userRoot = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        foreach (var name in names)
        {
            var candidates = new[]
            {
                Path.Combine(userRoot, name, $"{name}.exe"),
                Path.Combine(userRoot, "AppData", "Local", name, $"{name}.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name, $"{name}.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), name, $"{name}.exe"),
            };

            var exe = candidates.FirstOrDefault(File.Exists);
            if (exe is null)
            {
                var sm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", $"{name}.lnk");
                if (File.Exists(sm)) exe = sm;
                var smCommon = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs", $"{name}.lnk");
                if (exe is null && File.Exists(smCommon)) exe = smCommon;
            }
            if (exe is null) continue;

            results.Add(new LibraryItem
            {
                Title = name,
                Platform = "CrispSuite",
                Kind = LibraryKind.CrispSuite,
                ExecutablePath = exe,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? string.Empty,
                InstallPath = Path.GetDirectoryName(exe)
            });
        }

        return results;
    }

    private static IEnumerable<LibraryItem> ScanDesktopAndStartMenuApps()
    {
        var results = new List<LibraryItem>();
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu)
        };

        var skipNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "CrispShot", "CrispDock", "CrispRun", "CrispLauncher" };

        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(root, "*.*", SearchOption.TopDirectoryOnly)
                    .Where(f => f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)); }
            catch { continue; }

            foreach (var file in files)
            {
                try
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if (skipNames.Contains(name)) continue;
                    if (IsNoiseName(name) || IsNoisePath(file)) continue;
                    var lower = name.ToLowerInvariant();
                    if (lower is "desktop" or "downloads") continue;

                    results.Add(new LibraryItem
                    {
                        Title = name,
                        Platform = "Windows",
                        Kind = LibraryKind.App,
                        ExecutablePath = file,
                        WorkingDirectory = Path.GetDirectoryName(file) ?? string.Empty
                    });
                }
                catch { }
            }
        }

        return results;
    }

    private static bool IsNoiseName(string name)
    {
        var lower = name.ToLowerInvariant();
        if (NoiseTokens.Any(t => lower.Contains(t))) return true;
        if (lower.StartsWith("~")) return true;
        return false;
    }

    private static bool IsNoisePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var lower = path.ToLowerInvariant();
        if (lower.Contains("\\uninstall") || lower.Contains("\\installer")) return true;
        return false;
    }

    private static string CleanDisplayName(string name)
    {
        var n = name.Trim();
        // Remove common trailing arch/version clutter like "2.3.10 Windows 64-bit", "1.2.3 (x64)", "x64", "win64"
        n = Regex.Replace(n, @"\s*\b(windows\s*)?(64[- ]?bit|32[- ]?bit|x64|x86|win64|win32|amd64)\b", "", RegexOptions.IgnoreCase).Trim();
        n = Regex.Replace(n, @"\s*v?\d+(\.\d+){1,3}(\s+[A-Za-z]+)?$", m =>
        {
            // keep version only if the whole name would become empty or it's clearly just a versioned app name like "Blender 4.2"
            var candidate = n[..m.Index].Trim();
            if (candidate.Length < 2) return m.Value; // keep
            // drop long version+platform tails like "arduino-ide 2.3.10" when followed by platform tokens removed above -> already removed; this catches remaining
            // but keep simple "App 2" style? better keep if single number
            return m.Value; // be conservative
        }, RegexOptions.IgnoreCase).Trim();
        // Collapse whitespace
        n = Regex.Replace(n, @"\s{2,}", " ").Trim(' ', '-', '_');
        return n;
    }

    private static string? GetSteamInstallPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            var path = key?.GetValue("SteamPath") as string;
            if (!string.IsNullOrWhiteSpace(path))
            {
                path = path.Replace('/', '\\');
                if (Directory.Exists(path)) return path;
            }
        }
        catch { }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam");
            var path = key?.GetValue("InstallPath") as string;
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path)) return path;
        }
        catch { }

        var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        return Directory.Exists(fallback) ? fallback : null;
    }

    private static string? FindRiotClientServices()
    {
        var candidates = new[]
        {
            @"C:\Riot Games\Riot Client\RiotClientServices.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Riot Games\RiotClientInstalls.json")
        };
        if (File.Exists(candidates[0])) return candidates[0];
        var jsonPath = candidates[1];
        if (File.Exists(jsonPath))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
                var root = doc.RootElement;
                foreach (var prop in new[] { "rc_default", "rc_live" })
                {
                    if (root.TryGetProperty(prop, out var v))
                    {
                        var p = v.GetString();
                        if (!string.IsNullOrWhiteSpace(p) && File.Exists(p)) return p;
                    }
                }
            }
            catch { }
        }
        return null;
    }

    private static string? ResolveBestExe(string? installDir, string gameName)
    {
        if (string.IsNullOrWhiteSpace(installDir) || !Directory.Exists(installDir)) return null;
        try
        {
            var exes = Directory.GetFiles(installDir, "*.exe", SearchOption.TopDirectoryOnly);
            if (exes.Length == 0) exes = Directory.GetFiles(installDir, "*.exe", SearchOption.AllDirectories);
            if (exes.Length == 0) return null;

            string[] bad = ["unins", "crash", "handler", "helper", "redist", "setup", "launcher", "unitycrash", "dxsetup", "vcredist", "installer", "updater"];
            var filtered = exes.Where(e => { var n = Path.GetFileName(e).ToLowerInvariant(); return !bad.Any(b => n.Contains(b)); }).ToList();
            var pool = filtered.Count > 0 ? filtered : exes.ToList();
            var nameTokens = Regex.Split(gameName.ToLowerInvariant(), @"[^a-z0-9]+").Where(t => t.Length >= 3).ToList();
            var scored = pool.Select(e =>
            {
                var n = Path.GetFileNameWithoutExtension(e).ToLowerInvariant();
                int score = 0;
                foreach (var t in nameTokens) if (n.Contains(t)) score += 10;
                if (n.Contains("game")) score += 2;
                if (n.Contains("win64") || n.Contains("x64")) score += 1;
                score -= e.Count(c => c == '\\' || c == '/') / 2;
                return (Path: e, Score: score);
            }).OrderByDescending(x => x.Score).ThenBy(x => x.Path.Length).ToList();
            return scored.First().Path;
        }
        catch { return null; }
    }

    private static string MatchVdf(string text, string key)
    {
        var m = Regex.Match(text, "\"" + Regex.Escape(key) + "\"\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : string.Empty;
    }

    private static string? GetJsonString(JsonElement el, string name)
    {
        if (el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String) return v.GetString();
        return null;
    }
}
