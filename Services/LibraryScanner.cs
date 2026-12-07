using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using CrispLauncher.Models;
using Microsoft.Win32;

namespace CrispLauncher.Services;

public static class LibraryScanner
{
    public static List<LibraryItem> ScanAll()
    {
        var items = new List<LibraryItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddRange(IEnumerable<LibraryItem> source)
        {
            foreach (var item in source)
            {
                var key = !string.IsNullOrWhiteSpace(item.ExecutablePath)
                    ? item.ExecutablePath.ToLowerInvariant() + "|" + item.Title.ToLowerInvariant()
                    : item.Platform.ToLowerInvariant() + "|" + item.Title.ToLowerInvariant();
                if (seen.Add(key))
                {
                    items.Add(item);
                }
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
            try { manifests = Directory.GetFiles(steamApps, "appmanifest_*.acf"); }
            catch { continue; }

            foreach (var manifest in manifests)
            {
                try
                {
                    var text = File.ReadAllText(manifest);
                    var appId = MatchVdf(text, "appid");
                    var name = MatchVdf(text, "name");
                    var installDir = MatchVdf(text, "installdir");
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(appId)) continue;
                    if (name.Contains("Redistributable", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Contains("Proton", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Contains("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase)) continue;

                    var fullInstall = !string.IsNullOrWhiteSpace(installDir)
                        ? Path.Combine(steamApps, "common", installDir)
                        : null;
                    var exe = ResolveBestExe(fullInstall, name);
                    var cover = FindSteamCover(steamRoot, appId);

                    results.Add(new LibraryItem
                    {
                        Title = name,
                        Platform = "Steam",
                        Kind = LibraryKind.Game,
                        ExecutablePath = exe ?? $"steam://rungameid/{appId}",
                        LaunchArguments = exe is null ? string.Empty : string.Empty,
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
        // Common local cache locations
        var candidates = new[]
        {
            Path.Combine(steamRoot, "appcache", "librarycache", $"{appId}_library_600x900.jpg"),
            Path.Combine(steamRoot, "appcache", "librarycache", $"{appId}\\library_600x900.jpg"),
            Path.Combine(steamRoot, "appcache", "librarycache", $"{appId}\\library_600x900x2.jpg"),
        };

        foreach (var c in candidates)
        {
            if (File.Exists(c)) return c;
        }

        // Sometimes stored in nested folder
        try
        {
            var cacheRoot = Path.Combine(steamRoot, "appcache", "librarycache");
            if (Directory.Exists(cacheRoot))
            {
                var nested = Path.Combine(cacheRoot, appId, "library_600x900.jpg");
                if (File.Exists(nested)) return nested;
                // fallback: any 600x900 in appid folder
                var dir = Path.Combine(cacheRoot, appId);
                if (Directory.Exists(dir))
                {
                    var match = Directory.GetFiles(dir, "*600x900*.jpg").FirstOrDefault();
                    if (match is not null) return match;
                }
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
        try { files = Directory.GetFiles(manifestDir, "*.item"); }
        catch { return results; }

        foreach (var file in files)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var root = doc.RootElement;
                var name = GetJsonString(root, "DisplayName");
                if (string.IsNullOrWhiteSpace(name)) continue;
                var installLocation = GetJsonString(root, "InstallLocation");
                var launchExe = GetJsonString(root, "LaunchExecutable");
                var appName = GetJsonString(root, "AppName");
                var catalogNamespace = GetJsonString(root, "CatalogNamespace");
                var catalogItemId = GetJsonString(root, "CatalogItemId");

                string exePath = string.Empty;
                if (!string.IsNullOrWhiteSpace(installLocation) && !string.IsNullOrWhiteSpace(launchExe))
                {
                    exePath = Path.Combine(installLocation, launchExe);
                }

                // Prefer epic launch URI when available (handles DRM/updates properly)
                string launchUri = string.Empty;
                if (!string.IsNullOrWhiteSpace(catalogNamespace) && !string.IsNullOrWhiteSpace(catalogItemId) && !string.IsNullOrWhiteSpace(appName))
                {
                    launchUri = $"com.epicgames.launcher://apps/{catalogNamespace}%3A{catalogItemId}%3A{appName}?action=launch&silent=true";
                }

                // Skip DLCs / non-launchable items
                var isApp = root.TryGetProperty("bIsApplication", out var bApp) && bApp.ValueKind == JsonValueKind.True;
                if (!isApp && string.IsNullOrWhiteSpace(launchExe)) continue;

                results.Add(new LibraryItem
                {
                    Title = name,
                    Platform = "Epic Games",
                    Kind = LibraryKind.Game,
                    ExecutablePath = !string.IsNullOrWhiteSpace(launchUri) ? launchUri : exePath,
                    WorkingDirectory = installLocation ?? string.Empty,
                    InstallPath = installLocation,
                    CoverImagePath = null // Epic doesn't store a standard local 3:4 cover; generator will handle it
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

        // Known Riot titles (product-id -> display name)
        var known = new (string Product, string Name)[]
        {
            ("valorant", "VALORANT"),
            ("bacon", "League of Legends"),
            ("league_of_legends", "League of Legends"),
            ("lion", "League of Legends: Wild Rift"),
            ("ares", "2XKO")
        };

        var riotInstalls = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Riot Games");
        // Also check default install locations
        var candidates = new[]
        {
            @"C:\Riot Games",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Riot Games"),
        };

        bool anyFound = false;
        foreach (var (product, name) in known)
        {
            // Heuristic: check common dirs
            bool present = candidates.Any(root => Directory.Exists(Path.Combine(root, name))) ||
                           candidates.Any(root => Directory.Exists(Path.Combine(root, product)));
            // Special cases
            if (!present && product == "valorant") present = candidates.Any(r => Directory.Exists(Path.Combine(r, "VALORANT")));
            if (!present && (product == "bacon" || product == "league_of_legends")) present = candidates.Any(r => Directory.Exists(Path.Combine(r, "League of Legends")));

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

        // Fallback: if RiotClient exists but nothing matched, still show a generic entry
        if (!anyFound)
        {
            results.Add(new LibraryItem
            {
                Title = "Riot Client",
                Platform = "Riot Games",
                Kind = LibraryKind.Game,
                ExecutablePath = riotClient,
                WorkingDirectory = Path.GetDirectoryName(riotClient) ?? string.Empty,
                InstallPath = Path.GetDirectoryName(riotClient)
            });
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
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"WindowsApps\Microsoft.4297127D64EC6_1.0.0.0_x64__8wekyb3d8bbwe\Minecraft.exe")
        };

        // Check registry
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            if (key is not null)
            {
                foreach (var name in key.GetSubKeyNames())
                {
                    using var sub = key.OpenSubKey(name);
                    var dn = sub?.GetValue("DisplayName") as string;
                    if (dn is not null && dn.Contains("Minecraft", StringComparison.OrdinalIgnoreCase))
                    {
                        var loc = sub?.GetValue("InstallLocation") as string;
                        var icon = sub?.GetValue("DisplayIcon") as string;
                        if (!string.IsNullOrWhiteSpace(icon)) candidates.Add(icon.Trim('"'));
                        if (!string.IsNullOrWhiteSpace(loc))
                        {
                            candidates.Add(Path.Combine(loc, "MinecraftLauncher.exe"));
                            candidates.Add(Path.Combine(loc, "Minecraft.exe"));
                        }
                    }
                }
            }
        }
        catch { }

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
        var results = new List<LibraryItem>();
        // Scan common Start Menu locations for game shortcuts
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu)
        };

        var gameHints = new[] { "game", "play", "ubisoft", "ea", "battle.net", "gog", "xbox" };
        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories); }
            catch { continue; }

            foreach (var lnk in files)
            {
                try
                {
                    var name = Path.GetFileNameWithoutExtension(lnk);
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if (name.Contains("uninstall", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Contains("setup", StringComparison.OrdinalIgnoreCase)) continue;
                    var lower = (lnk + " " + name).ToLowerInvariant();
                    bool looksLikeGame = gameHints.Any(h => lower.Contains(h));
                    if (!looksLikeGame) continue;
                    // Avoid duplicates of things we already detect
                    if (name.Equals("Steam", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Contains("Epic Games Launcher", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Contains("Riot Client", StringComparison.OrdinalIgnoreCase)) continue;

                    results.Add(new LibraryItem
                    {
                        Title = name,
                        Platform = DetectPlatformFromPath(lnk),
                        Kind = LibraryKind.Game,
                        ExecutablePath = lnk,
                        WorkingDirectory = Path.GetDirectoryName(lnk) ?? string.Empty
                    });
                }
                catch { }
            }
        }

        return results;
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
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), name, $"{name}.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name, $"{name}.exe"),
            };

            var exe = candidates.FirstOrDefault(File.Exists);
            // Also check start menu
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

        var skipNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CrispShot", "CrispDock", "CrispRun", "CrispLauncher"
        };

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
                    if (name.StartsWith("uninstall", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Contains("uninstall", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Contains("readme", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Contains("help", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Contains("license", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.StartsWith("~")) continue;

                    var lower = name.ToLowerInvariant();
                    // filter obvious non-app entries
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

        // Try RiotClientInstalls.json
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
                if (root.TryGetProperty("associated_client", out var assoc) && assoc.ValueKind == JsonValueKind.Object)
                {
                    foreach (var p in assoc.EnumerateObject())
                    {
                        if (File.Exists(p.Name) && p.Name.EndsWith("RiotClientServices.exe", StringComparison.OrdinalIgnoreCase))
                            return p.Name;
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
            if (exes.Length == 0)
            {
                // try one level deeper
                exes = Directory.GetFiles(installDir, "*.exe", SearchOption.AllDirectories);
            }
            if (exes.Length == 0) return null;

            string[] bad = ["unins", "crash", "handler", "helper", "redist", "setup", "launcher", "unitycrash", "dxsetup", "vcredist"];
            var filtered = exes.Where(e =>
            {
                var n = Path.GetFileName(e).ToLowerInvariant();
                return !bad.Any(b => n.Contains(b));
            }).ToList();
            var pool = filtered.Count > 0 ? filtered : exes.ToList();

            // Prefer exe whose name matches game name
            var nameTokens = Regex.Split(gameName.ToLowerInvariant(), @"[^a-z0-9]+").Where(t => t.Length >= 3).ToList();
            var scored = pool.Select(e =>
            {
                var n = Path.GetFileNameWithoutExtension(e).ToLowerInvariant();
                int score = 0;
                foreach (var t in nameTokens) if (n.Contains(t)) score += 10;
                if (n.Contains("game")) score += 2;
                if (n.Contains("win64") || n.Contains("x64")) score += 1;
                // Prefer shallower paths
                score -= e.Count(c => c == '\\' || c == '/') / 2;
                return (Path: e, Score: score);
            }).OrderByDescending(x => x.Score).ThenBy(x => x.Path.Length).ToList();

            return scored.First().Path;
        }
        catch
        {
            return null;
        }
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

    private static string DetectPlatformFromPath(string path)
    {
        var lower = path.ToLowerInvariant();
        if (lower.Contains("steam")) return "Steam";
        if (lower.Contains("epic")) return "Epic Games";
        if (lower.Contains("riot")) return "Riot Games";
        if (lower.Contains("ubisoft")) return "Ubisoft";
        if (lower.Contains("gog")) return "GOG";
        if (lower.Contains("ea games") || lower.Contains("electronic arts")) return "EA";
        if (lower.Contains("battle.net")) return "Battle.net";
        if (lower.Contains("xbox")) return "Xbox";
        return "Windows";
    }
}

