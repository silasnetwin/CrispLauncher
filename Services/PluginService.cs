using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using CrispLauncher.Models;

namespace CrispLauncher.Services;

public static class PluginService
{
    private static readonly string SuiteDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispSuite");
    private static readonly string PluginsDir = Path.Combine(SuiteDir, "plugins");
    private static readonly string RegistryPath = Path.Combine(SuiteDir, "installed-plugins.json");
    private static readonly string ActivePath = Path.Combine(SuiteDir, "active-plugins.json");
    private static readonly string ThemePath = Path.Combine(SuiteDir, "theme.json");
    private static readonly string MarketplaceCachePath = Path.Combine(SuiteDir, "marketplace-cache.json");
    private static readonly string ConsentPath = Path.Combine(SuiteDir, "plugin-consent.json");
    private const string RawBase = "https://raw.githubusercontent.com/silasnetwin/CrispLauncher/main/";
    private const string MarketplaceIndexUrl = RawBase + "marketplace/index.json";
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string LastMarketplaceStatus { get; private set; } = "Lokaler Katalog";

    public static List<CrispPlugin> GetMarketplacePlugins()
    {
        var installed = LoadRegistry();
        SyncExternalActivePlugins(installed);
        var catalog = GetCuratedCatalog();
        foreach (var p in catalog)
        {
            var match = installed.FirstOrDefault(i => i.Id.Equals(p.Id, StringComparison.OrdinalIgnoreCase));
            if (match is not null) { p.IsInstalled = true; p.IsEnabled = match.IsEnabled; p.InstalledVersion = match.Version; p.ScriptOrPayload = string.IsNullOrWhiteSpace(p.ScriptOrPayload) ? match.ScriptOrPayload : p.ScriptOrPayload; p.Version = FirstNonEmpty(match.Version, p.Version); p.Description = FirstNonEmpty(match.Description, p.Description); }
            else if (Directory.Exists(Path.Combine(PluginsDir, p.Id))) { p.IsInstalled = true; p.IsEnabled = true; p.InstalledVersion = p.Version; }
        }
        foreach (var i in installed)
        {
            if (!catalog.Any(c => c.Id.Equals(i.Id, StringComparison.OrdinalIgnoreCase)))
            {
                i.IsInstalled = true;
                i.InstalledVersion = i.Version;
                catalog.Add(i);
            }
        }
        return catalog;
    }

    public static async Task<List<CrispPlugin>> GetMarketplacePluginsAsync() => await RefreshMarketplaceCatalogAsync();

    public static async Task<List<CrispPlugin>> RefreshMarketplaceCatalogAsync()
    {
        var list = GetMarketplacePlugins();
        try
        {
            var remote = await FetchRemoteMarketplaceAsync();
            if (remote.Count > 0)
            {
                MergeRemotePlugins(list, remote);
                SaveMarketplaceCache(remote);
                LastMarketplaceStatus = $"GitHub Sync · {list.Count} Plugins";
                return list;
            }
        }
        catch { /* fall through to cache/offline */ }

        var cached = LoadMarketplaceCache();
        if (cached.Count > 0)
        {
            MergeRemotePlugins(list, cached);
            LastMarketplaceStatus = $"Offline-Katalog · {list.Count} Plugins";
            return list;
        }

        LastMarketplaceStatus = $"Offline-Katalog · {list.Count} Plugins";
        return list;
    }

    public static void Install(CrispPlugin plugin)
    {
        Normalize(plugin);
        Validate(plugin);
        Directory.CreateDirectory(PluginsDir);
        var dir = Path.Combine(PluginsDir, plugin.Id);
        Directory.CreateDirectory(dir);
        plugin.IsInstalled = true;
        plugin.IsEnabled = true;
        File.WriteAllText(Path.Combine(dir, "plugin.json"), JsonSerializer.Serialize(plugin, JsonOpts));
        SaveRegistryUpsert(plugin);
        SaveActivePlugins();
        ApplyThemePluginIfNeeded(plugin);
    }

    public static void Uninstall(CrispPlugin plugin)
    {
        var dir = Path.Combine(PluginsDir, plugin.Id);
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        var installed = LoadRegistry();
        installed.RemoveAll(p => p.Id.Equals(plugin.Id, StringComparison.OrdinalIgnoreCase));
        SaveRegistry(installed);
        plugin.IsInstalled = false;
        plugin.IsEnabled = false;
        SaveActivePlugins();
        // if it was a theme plugin, clear override
        if (plugin.TargetApp.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase) && plugin.EntryType.Equals("theme", StringComparison.OrdinalIgnoreCase))
        {
            var activeTheme = LoadRegistry().FirstOrDefault(p => p.IsEnabled && p.TargetApp.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase) && p.EntryType.Equals("theme", StringComparison.OrdinalIgnoreCase));
            if (activeTheme is null) { try { if (File.Exists(ThemePath)) File.Delete(ThemePath); } catch { } }
            else ApplyThemePluginIfNeeded(activeTheme);
        }
    }

    public static void SetEnabled(CrispPlugin plugin, bool enabled)
    {
        plugin.IsEnabled = enabled;
        var dir = Path.Combine(PluginsDir, plugin.Id);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "plugin.json"), JsonSerializer.Serialize(plugin, JsonOpts));
        SaveRegistryUpsert(plugin);
        SaveActivePlugins();
        if (plugin.TargetApp.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase) && plugin.EntryType.Equals("theme", StringComparison.OrdinalIgnoreCase))
        {
            if (enabled) ApplyThemePluginIfNeeded(plugin);
            else
            {
                var other = LoadRegistry().FirstOrDefault(p => p.IsEnabled && p.Id != plugin.Id && p.TargetApp.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase) && p.EntryType.Equals("theme", StringComparison.OrdinalIgnoreCase));
                if (other is null) { try { if (File.Exists(ThemePath)) File.Delete(ThemePath); } catch { } }
                else ApplyThemePluginIfNeeded(other);
            }
        }
    }

    public static void ApplyThemePluginIfNeeded(CrispPlugin plugin)
    {
        if (!plugin.TargetApp.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase)) return;
        if (!plugin.EntryType.Equals("theme", StringComparison.OrdinalIgnoreCase)) return;
        if (string.IsNullOrWhiteSpace(plugin.ScriptOrPayload)) return;
        try
        {
            Directory.CreateDirectory(SuiteDir);
            // normalize payload into theme.json
            using var doc = JsonDocument.Parse(plugin.ScriptOrPayload);
            var root = doc.RootElement;
            var obj = new Dictionary<string, object?>();
            foreach (var prop in root.EnumerateObject()) obj[prop.Name] = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() : prop.Value.ToString();
            obj["name"] = obj.TryGetValue("name", out var n) && n is string s && !string.IsNullOrWhiteSpace(s) ? s : plugin.Name;
            obj["sourcePluginId"] = plugin.Id;
            File.WriteAllText(ThemePath, JsonSerializer.Serialize(obj, JsonOpts));
        }
        catch { }
    }

    public static ThemePalette? GetActiveLauncherThemePalette()
    {
        try
        {
            if (!File.Exists(ThemePath)) return null;
            var json = File.ReadAllText(ThemePath);
            return ThemeService.PaletteFromPayload(json);
        }
        catch { return null; }
    }

    public static bool IsPluginExecutionAllowed(string pluginId)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(pluginId)) return false;
            var allowed = LoadConsent();
            return allowed.Contains(pluginId, StringComparer.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public static void AllowPluginExecution(string pluginId)
    {
        if (string.IsNullOrWhiteSpace(pluginId)) return;
        var allowed = LoadConsent();
        if (!allowed.Contains(pluginId, StringComparer.OrdinalIgnoreCase)) allowed.Add(pluginId);
        SaveConsent(allowed);
    }

    public static void RevokePluginExecution(string pluginId)
    {
        var allowed = LoadConsent();
        allowed.RemoveAll(x => x.Equals(pluginId, StringComparison.OrdinalIgnoreCase));
        SaveConsent(allowed);
    }

    private static List<string> LoadConsent()
    {
        try
        {
            if (!File.Exists(ConsentPath)) return new List<string>();
            return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(ConsentPath), JsonOpts) ?? new List<string>();
        }
        catch { return new List<string>(); }
    }

    private static void SaveConsent(List<string> ids)
    {
        Directory.CreateDirectory(SuiteDir);
        File.WriteAllText(ConsentPath, JsonSerializer.Serialize(ids.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList(), JsonOpts));
    }

    public static bool PluginRequiresExecutionConsent(CrispPlugin plugin)
    {
        var payload = (plugin.ScriptOrPayload ?? "").Trim();
        if (payload.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)) return true;

        if (payload.StartsWith("{") && payload.EndsWith("}"))
        {
            try
            {
                using var doc = JsonDocument.Parse(payload);
                var root = doc.RootElement;
                string action = "";
                foreach (var prop in root.EnumerateObject())
                    if (prop.Name.Equals("action", StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.String)
                        action = (prop.Value.GetString() ?? "").Trim().ToLowerInvariant();

                return action switch
                {
                    "powershell" or "ps1" or "script" or "run" or "process" or "openpath" => true,
                    // openurl/copytext are lower risk; treat as no extra script/process consent
                    _ => false
                };
            }
            catch { return true; }
        }

        // Plain URL or declarative non-script payload: no script/process execution.
        return false;
    }

    public static string DescribePluginAction(CrispPlugin plugin)
    {
        var payload = (plugin.ScriptOrPayload ?? "").Trim();
        if (payload.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
            return $"PowerShell-Skript ausführen: {payload}";

        if (payload.StartsWith("{") && payload.EndsWith("}"))
        {
            try
            {
                using var doc = JsonDocument.Parse(payload);
                var root = doc.RootElement;
                string action = ""; string detail = "";
                foreach (var prop in root.EnumerateObject())
                {
                    if (prop.Name.Equals("action", StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.String)
                        action = prop.Value.GetString() ?? "";
                    if ((prop.Name.Equals("scriptFile", StringComparison.OrdinalIgnoreCase) || prop.Name.Equals("file", StringComparison.OrdinalIgnoreCase) || prop.Name.Equals("path", StringComparison.OrdinalIgnoreCase)) && prop.Value.ValueKind == JsonValueKind.String)
                        detail = prop.Value.GetString() ?? detail;
                }
                if (!string.IsNullOrWhiteSpace(action)) return $"Aktion: {action}" + (string.IsNullOrWhiteSpace(detail) ? "" : $" ({detail})");
            }
            catch { }
            return "JSON-Payload ausführen/verarbeiten";
        }

        if (payload.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || payload.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return $"URL öffnen: {payload}";
        return "Plugin-Aktion ausführen";
    }

    public static void SaveActivePlugins()
    {
        var active = LoadRegistry().Where(p => p.IsEnabled).Select(p => new {
            id = p.Id,
            name = p.Name,
            targetApp = p.TargetApp,
            version = p.Version,
            author = string.IsNullOrWhiteSpace(p.Author) ? "silasnetwin" : p.Author,
            category = string.IsNullOrWhiteSpace(p.Category) ? "Plugin" : p.Category,
            description = p.Description ?? "",
            entryType = p.EntryType,
            triggerPrefix = p.TriggerPrefix ?? "",
            scriptOrPayload = p.ScriptOrPayload ?? "",
            enabled = true
        }).ToList();
        Directory.CreateDirectory(SuiteDir);
        File.WriteAllText(ActivePath, JsonSerializer.Serialize(active, JsonOpts));
    }

    // Sync plugins that were written directly into active-plugins.json by agents.
    // This makes "first try" agent installs visible in CrispLauncher immediately.
    public static void SyncExternalActivePlugins(List<CrispPlugin>? registry = null)
    {
        try
        {
            if (!File.Exists(ActivePath)) return;
            var list = registry ?? LoadRegistry();
            using var doc = JsonDocument.Parse(File.ReadAllText(ActivePath));
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return;
            bool changed = false;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                try
                {
                    var p = PluginFromJsonElement(el);
                    if (p is null || string.IsNullOrWhiteSpace(p.Id)) continue;
                    Normalize(p);
                    if (!IsValid(p)) continue;
                    var existing = list.FirstOrDefault(x => x.Id.Equals(p.Id, StringComparison.OrdinalIgnoreCase));
                    if (existing is null)
                    {
                        p.IsInstalled = true;
                        p.IsEnabled = p.IsEnabled;
                        list.Add(p);
                        var dir = Path.Combine(PluginsDir, p.Id);
                        Directory.CreateDirectory(dir);
                        File.WriteAllText(Path.Combine(dir, "plugin.json"), JsonSerializer.Serialize(p, JsonOpts));
                        changed = true;
                    }
                    else
                    {
                        // Merge missing fields (do not downgrade enabled if already installed)
                        bool localChanged = false;
                        if (string.IsNullOrWhiteSpace(existing.Name) && !string.IsNullOrWhiteSpace(p.Name)) { existing.Name = p.Name; localChanged = true; }
                        if (string.IsNullOrWhiteSpace(existing.Description) && !string.IsNullOrWhiteSpace(p.Description)) { existing.Description = p.Description; localChanged = true; }
                        if (string.IsNullOrWhiteSpace(existing.ScriptOrPayload) && !string.IsNullOrWhiteSpace(p.ScriptOrPayload)) { existing.ScriptOrPayload = p.ScriptOrPayload; localChanged = true; }
                        if (string.IsNullOrWhiteSpace(existing.TriggerPrefix) && !string.IsNullOrWhiteSpace(p.TriggerPrefix)) { existing.TriggerPrefix = p.TriggerPrefix; localChanged = true; }
                        if (string.IsNullOrWhiteSpace(existing.Author) && !string.IsNullOrWhiteSpace(p.Author)) { existing.Author = p.Author; localChanged = true; }
                        if (string.IsNullOrWhiteSpace(existing.Category) && !string.IsNullOrWhiteSpace(p.Category)) { existing.Category = p.Category; localChanged = true; }
                        if (!existing.IsEnabled && p.IsEnabled) { existing.IsEnabled = true; localChanged = true; }
                        if (localChanged)
                        {
                            var dir = Path.Combine(PluginsDir, existing.Id);
                            Directory.CreateDirectory(dir);
                            File.WriteAllText(Path.Combine(dir, "plugin.json"), JsonSerializer.Serialize(existing, JsonOpts));
                            changed = true;
                        }
                    }
                }
                catch { }
            }
            if (changed) SaveRegistry(list);
        }
        catch { }
    }

    private static CrispPlugin? PluginFromJsonElement(JsonElement el)
    {
        try
        {
            // Support both CrispLauncher format and agent-written format.
            string Get(string name)
            {
                foreach (var prop in el.EnumerateObject())
                    if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.String)
                        return prop.Value.GetString() ?? "";
                return "";
            }
            bool GetBool(string name, bool defVal)
            {
                foreach (var prop in el.EnumerateObject())
                    if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    {
                        if (prop.Value.ValueKind == JsonValueKind.True) return true;
                        if (prop.Value.ValueKind == JsonValueKind.False) return false;
                    }
                return defVal;
            }
            return new CrispPlugin
            {
                Id = Get("id"),
                Name = Get("name"),
                TargetApp = Get("targetApp"),
                Version = FirstNonEmpty(Get("version"), "1.0.0"),
                Author = FirstNonEmpty(Get("author"), "community"),
                Category = FirstNonEmpty(Get("category"), "Plugin"),
                Description = Get("description"),
                EntryType = FirstNonEmpty(Get("entryType"), "command"),
                TriggerPrefix = Get("triggerPrefix"),
                ScriptOrPayload = Get("scriptOrPayload"),
                IsInstalled = true,
                IsEnabled = GetBool("enabled", true)
            };
        }
        catch { return null; }
    }

    public static string ExportPlugin(CrispPlugin plugin, string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        var safe = Sanitize(plugin.Id);
        var outPath = Path.Combine(outputDir, safe + ".crispplugin");
        if (File.Exists(outPath)) File.Delete(outPath);
        using var zip = ZipFile.Open(outPath, ZipArchiveMode.Create);
        var manifest = zip.CreateEntry("plugin.json");
        using (var s = manifest.Open()) using (var w = new StreamWriter(s)) w.Write(JsonSerializer.Serialize(new {
            id = plugin.Id,
            name = plugin.Name,
            targetApp = plugin.TargetApp,
            version = plugin.Version,
            author = string.IsNullOrWhiteSpace(plugin.Author) ? "silasnetwin" : plugin.Author,
            category = plugin.Category,
            description = plugin.Description,
            entryType = plugin.EntryType,
            triggerPrefix = plugin.TriggerPrefix,
            scriptOrPayload = plugin.ScriptOrPayload,
            enabled = true
        }, JsonOpts));
        var readme = zip.CreateEntry("README.md");
        using (var s = readme.Open()) using (var w = new StreamWriter(s)) w.Write($"# {plugin.Name}\n\n{plugin.Description}\n\n- ID: `{plugin.Id}`\n- Target: `{plugin.TargetApp}`\n- Version: `{plugin.Version}`\n- Author: `{plugin.Author}`\n- Entry type: `{plugin.EntryType}`\n- Trigger: `{plugin.TriggerPrefix}`\n");
        return outPath;
    }

    public static CrispPlugin ImportPlugin(string crispPluginPath)
    {
        if (string.IsNullOrWhiteSpace(crispPluginPath) || !File.Exists(crispPluginPath))
            throw new InvalidOperationException("Plugin-Datei nicht gefunden.");

        var fileInfo = new FileInfo(crispPluginPath);
        if (fileInfo.Length > 10 * 1024 * 1024)
            throw new InvalidOperationException("Plugin-Paket ist zu groß (max. 10 MB).");

        using var zip = ZipFile.OpenRead(crispPluginPath);
        if (zip.Entries.Count > MaxPluginZipEntries)
            throw new InvalidOperationException($"Plugin-Paket enthält zu viele Dateien (max. {MaxPluginZipEntries}).");

        long totalUncompressed = 0;
        foreach (var e in zip.Entries)
        {
            var fullName = (e.FullName ?? "").Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(fullName)) continue;
            if (fullName.StartsWith("/") || fullName.Contains("..") || Path.IsPathRooted(fullName))
                throw new InvalidOperationException($"Ungültiger ZIP-Eintrag: {e.FullName}");
            if (e.Length > MaxPluginFileBytes)
                throw new InvalidOperationException($"ZIP-Eintrag zu groß: {e.FullName}");
            totalUncompressed += e.Length;
            if (totalUncompressed > 10 * 1024 * 1024)
                throw new InvalidOperationException("Plugin-Paket entpackt zu groß (max. 10 MB).");
        }

        var entry = zip.GetEntry("plugin.json") ?? throw new InvalidOperationException("plugin.json fehlt im Paket.");
        if (entry.Length > 256 * 1024) throw new InvalidOperationException("plugin.json ist zu groß.");

        using var s = entry.Open();
        using var doc = JsonDocument.Parse(s);
        var plugin = PluginFromJsonElement(doc.RootElement) ?? throw new InvalidOperationException("Ungültiges plugin.json.");
        Normalize(plugin);
        Validate(plugin);
        Install(plugin);
        return plugin;
    }

    public static void Normalize(CrispPlugin plugin)
    {
        plugin.Id = (plugin.Id ?? "").Trim().ToLowerInvariant();
        plugin.Name = (plugin.Name ?? "").Trim();
        plugin.TargetApp = (plugin.TargetApp ?? "").Trim();
        plugin.Version = string.IsNullOrWhiteSpace(plugin.Version) ? "1.0.0" : plugin.Version.Trim();
        plugin.Author = string.IsNullOrWhiteSpace(plugin.Author) ? "silasnetwin" : plugin.Author.Trim();
        plugin.Category = string.IsNullOrWhiteSpace(plugin.Category) ? "Plugin" : plugin.Category.Trim();
        plugin.Description = (plugin.Description ?? "").Trim();
        plugin.EntryType = string.IsNullOrWhiteSpace(plugin.EntryType) ? "command" : plugin.EntryType.Trim();
        plugin.TriggerPrefix = (plugin.TriggerPrefix ?? "").Trim();
        plugin.ScriptOrPayload = (plugin.ScriptOrPayload ?? "").Trim();
        if (string.IsNullOrWhiteSpace(plugin.Id) && !string.IsNullOrWhiteSpace(plugin.Name))
            plugin.Id = Slugify($"{plugin.TargetApp}-{plugin.Name}");
    }

    public static void Validate(CrispPlugin plugin)
    {
        if (string.IsNullOrWhiteSpace(plugin.Id)) throw new InvalidOperationException("ID fehlt.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(plugin.Id, "^[a-z0-9\\-_.]+$")) throw new InvalidOperationException("ID darf nur Kleinbuchstaben, Zahlen, -, _ und . enthalten.");
        if (string.IsNullOrWhiteSpace(plugin.Name)) throw new InvalidOperationException("Name fehlt.");
        if (string.IsNullOrWhiteSpace(plugin.TargetApp)) throw new InvalidOperationException("Ziel-App fehlt.");
        var allowed = new[] { "CrispRun", "CrispShot", "CrispDock", "CrispLauncher" };
        if (!allowed.Contains(plugin.TargetApp)) throw new InvalidOperationException("Ziel-App muss CrispRun, CrispShot, CrispDock oder CrispLauncher sein.");
        var allowedTypes = new[] { "command", "workflow", "preset", "theme", "action" };
        if (!allowedTypes.Contains(plugin.EntryType, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("EntryType muss command, workflow, preset, theme oder action sein.");
        if (string.IsNullOrWhiteSpace(plugin.Version)) plugin.Version = "1.0.0";
    }

    private static bool IsValid(CrispPlugin plugin)
    {
        try { Validate(plugin); return true; } catch { return false; }
    }

    public static List<CrispPlugin> GetActivePluginsForApp(string targetApp)
    {
        var list = LoadRegistry();
        SyncExternalActivePlugins(list);
        return list.Where(p => p.IsEnabled && p.TargetApp.Equals(targetApp, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public static List<CrispPlugin> LoadRegistry()
    {
        try { if (!File.Exists(RegistryPath)) return new List<CrispPlugin>(); return JsonSerializer.Deserialize<List<CrispPlugin>>(File.ReadAllText(RegistryPath), JsonOpts) ?? new List<CrispPlugin>(); }
        catch { return new List<CrispPlugin>(); }
    }

    private static void SaveRegistry(List<CrispPlugin> plugins)
    {
        Directory.CreateDirectory(SuiteDir);
        File.WriteAllText(RegistryPath, JsonSerializer.Serialize(plugins, JsonOpts));
    }

    private static void SaveRegistryUpsert(CrispPlugin plugin)
    {
        var list = LoadRegistry();
        var idx = list.FindIndex(p => p.Id.Equals(plugin.Id, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) list[idx] = plugin; else list.Add(plugin);
        SaveRegistry(list);
    }

    private const long MaxPluginFileBytes = 2 * 1024 * 1024; // 2 MB per file
    private const int MaxPluginZipEntries = 50;

    private static string Sanitize(string name) { foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_'); return name; }

    private static string? ResolvePathInsidePluginDir(string pluginDir, string relativePath)
    {
        try
        {
            var baseDir = Path.GetFullPath(pluginDir);
            var full = Path.GetFullPath(Path.Combine(baseDir, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            var baseWithSep = baseDir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (full.StartsWith(baseWithSep, StringComparison.OrdinalIgnoreCase)) return full;
            return null;
        }
        catch { return null; }
    }
    private static string FirstNonEmpty(params string[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";
    private static string Slugify(string value)
    {
        var chars = value.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray();
        var s = new string(chars);
        while (s.Contains("--")) s = s.Replace("--", "-");
        return s.Trim('-');
    }

    private static async Task<List<CrispPlugin>> FetchRemoteMarketplaceAsync()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("CrispLauncher/" + UpdateManager.CurrentVersion);
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var idxResp = await http.GetAsync(MarketplaceIndexUrl);
        if (!idxResp.IsSuccessStatusCode) return new List<CrispPlugin>();
        var idxJson = await idxResp.Content.ReadAsStringAsync();
        using var idxDoc = JsonDocument.Parse(idxJson);
        if (!idxDoc.RootElement.TryGetProperty("plugins", out var pluginsEl) || pluginsEl.ValueKind != JsonValueKind.Array)
            return new List<CrispPlugin>();

        var result = new List<CrispPlugin>();
        foreach (var entry in pluginsEl.EnumerateArray())
        {
            try
            {
                var id = entry.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
                var manifestPath = entry.TryGetProperty("manifestPath", out var mpEl) ? mpEl.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(manifestPath)) continue;

                // collect files list
                var files = new List<string>();
                if (entry.TryGetProperty("files", out var filesEl) && filesEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var f in filesEl.EnumerateArray())
                    {
                        var fn = f.GetString();
                        if (!string.IsNullOrWhiteSpace(fn)) files.Add(fn.Trim());
                    }
                }
                if (!files.Contains("plugin.json", StringComparer.OrdinalIgnoreCase)) files.Insert(0, "plugin.json");

                var manifestUrl = RawBase.TrimEnd('/') + "/" + manifestPath.TrimStart('/');
                using var mResp = await http.GetAsync(manifestUrl);
                if (!mResp.IsSuccessStatusCode) continue;
                var mJson = await mResp.Content.ReadAsStringAsync();
                using var mDoc = JsonDocument.Parse(mJson);
                var plugin = PluginFromJsonElement(mDoc.RootElement);
                if (plugin is null) continue;
                Normalize(plugin);
                if (!IsValid(plugin)) continue;
                if (string.IsNullOrWhiteSpace(plugin.Id)) plugin.Id = id;
                plugin.ManifestPath = manifestPath;
                plugin.RemoteFiles = files;
                result.Add(plugin);
            }
            catch { /* skip broken entry */ }
        }
        return result;
    }

    private static void MergeRemotePlugins(List<CrispPlugin> list, List<CrispPlugin> remote)
    {
        var installed = LoadRegistry();
        foreach (var rp in remote)
        {
            Normalize(rp);
            if (!IsValid(rp)) continue;
            var local = list.FirstOrDefault(x => x.Id.Equals(rp.Id, StringComparison.OrdinalIgnoreCase));
            var inst = installed.FirstOrDefault(x => x.Id.Equals(rp.Id, StringComparison.OrdinalIgnoreCase));
            var isInstalled = inst is not null || (local?.IsInstalled ?? false) || Directory.Exists(Path.Combine(PluginsDir, rp.Id));
            var isEnabled = inst?.IsEnabled ?? local?.IsEnabled ?? false;
            var installedVersion = inst?.Version ?? (local?.InstalledVersion ?? (isInstalled ? local?.Version ?? "" : ""));

            if (local is not null)
            {
                local.Name = FirstNonEmpty(rp.Name, local.Name);
                local.Description = FirstNonEmpty(rp.Description, local.Description);
                local.Author = FirstNonEmpty(rp.Author, local.Author);
                local.Category = FirstNonEmpty(rp.Category, local.Category);
                local.TargetApp = FirstNonEmpty(rp.TargetApp, local.TargetApp);
                local.EntryType = FirstNonEmpty(rp.EntryType, local.EntryType);
                local.TriggerPrefix = string.IsNullOrWhiteSpace(rp.TriggerPrefix) ? local.TriggerPrefix : rp.TriggerPrefix;
                local.ScriptOrPayload = FirstNonEmpty(rp.ScriptOrPayload, local.ScriptOrPayload);
                local.ManifestPath = FirstNonEmpty(rp.ManifestPath, local.ManifestPath);
                if (rp.RemoteFiles.Count > 0) local.RemoteFiles = rp.RemoteFiles;
                local.InstalledVersion = installedVersion;
                local.IsInstalled = isInstalled;
                local.IsEnabled = isEnabled;
                local.UpdateAvailable = isInstalled && IsNewerVersion(rp.Version, installedVersion);
                // display remote version when newer or when remote is source of truth
                if (IsNewerVersion(rp.Version, local.Version) || !string.IsNullOrWhiteSpace(rp.Version))
                    local.Version = rp.Version;
                // keep installed flag consistent
                if (isInstalled && string.IsNullOrWhiteSpace(local.InstalledVersion)) local.InstalledVersion = installedVersion;
            }
            else
            {
                rp.IsInstalled = isInstalled;
                rp.IsEnabled = isEnabled;
                rp.InstalledVersion = installedVersion;
                rp.UpdateAvailable = isInstalled && IsNewerVersion(rp.Version, installedVersion);
                list.Add(rp);
            }
        }
    }

    private static bool IsNewerVersion(string? remote, string? installed)
    {
        var r = UpdateManager.NormalizeVersion(remote);
        var i = UpdateManager.NormalizeVersion(installed);
        if (string.IsNullOrWhiteSpace(r) || string.IsNullOrWhiteSpace(i)) return false;
        if (Version.TryParse(r, out var rv) && Version.TryParse(i, out var iv))
        {
            rv = new Version(rv.Major, Math.Max(0, rv.Minor), Math.Max(0, rv.Build));
            iv = new Version(iv.Major, Math.Max(0, iv.Minor), Math.Max(0, iv.Build));
            return rv > iv;
        }
        return false;
    }

    private static void SaveMarketplaceCache(List<CrispPlugin> plugins)
    {
        try
        {
            Directory.CreateDirectory(SuiteDir);
            var payload = new { updatedAt = DateTime.UtcNow.ToString("o"), plugins = plugins };
            File.WriteAllText(MarketplaceCachePath, JsonSerializer.Serialize(payload, JsonOpts));
        }
        catch { }
    }

    private static List<CrispPlugin> LoadMarketplaceCache()
    {
        try
        {
            if (!File.Exists(MarketplaceCachePath)) return new List<CrispPlugin>();
            using var doc = JsonDocument.Parse(File.ReadAllText(MarketplaceCachePath));
            if (!doc.RootElement.TryGetProperty("plugins", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return new List<CrispPlugin>();
            var list = new List<CrispPlugin>();
            foreach (var el in arr.EnumerateArray())
            {
                var p = PluginFromJsonElement(el);
                if (p is null) continue;
                // restore remote files/manifestPath if present
                if (el.TryGetProperty("manifestPath", out var mp) && mp.ValueKind == JsonValueKind.String) p.ManifestPath = mp.GetString() ?? "";
                if (el.TryGetProperty("remoteFiles", out var rf) && rf.ValueKind == JsonValueKind.Array)
                    p.RemoteFiles = rf.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
                Normalize(p);
                if (IsValid(p)) list.Add(p);
            }
            return list;
        }
        catch { return new List<CrispPlugin>(); }
    }

    public static async Task InstallFromMarketplaceAsync(CrispPlugin plugin)
    {
        Normalize(plugin);
        Validate(plugin);

        // If we have remote files, download the full package
        if (plugin.RemoteFiles.Count > 0 && !string.IsNullOrWhiteSpace(plugin.Id))
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("CrispLauncher/" + UpdateManager.CurrentVersion);

            Directory.CreateDirectory(PluginsDir);
            var dir = Path.Combine(PluginsDir, plugin.Id);
            Directory.CreateDirectory(dir);

            var files = plugin.RemoteFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (files.Count > 50) throw new InvalidOperationException("Plugin enthält zu viele Dateien (Limit: 50).");

            foreach (var file in files)
            {
                var rel = (file ?? string.Empty).Replace('\\', '/').Trim();
                if (string.IsNullOrWhiteSpace(rel)) continue;
                if (rel.StartsWith("/") || rel.Contains("..") || Path.IsPathRooted(rel))
                    throw new InvalidOperationException($"Ungültiger Plugin-Dateipfad: {rel}");

                var dest = ResolvePathInsidePluginDir(dir, rel);
                if (dest is null)
                    throw new InvalidOperationException($"Ungültiger Plugin-Dateipfad: {rel}");

                var url = RawBase + $"marketplace/plugins/{plugin.Id}/{rel.TrimStart('/')}";
                using var resp = await http.GetAsync(url);
                if (!resp.IsSuccessStatusCode)
                {
                    // fallback: try manifestPath for plugin.json
                    if (string.Equals(Path.GetFileName(rel), "plugin.json", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(plugin.ManifestPath))
                    {
                        using var resp2 = await http.GetAsync(RawBase.TrimEnd('/') + "/" + plugin.ManifestPath.TrimStart('/'));
                        if (!resp2.IsSuccessStatusCode) throw new InvalidOperationException($"Download fehlgeschlagen: {rel}");
                        var bytes2 = await resp2.Content.ReadAsByteArrayAsync();
                        if (bytes2.LongLength > MaxPluginFileBytes) throw new InvalidOperationException($"Plugin-Datei zu groß: {rel}");
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        await File.WriteAllBytesAsync(dest, bytes2);
                        continue;
                    }
                    throw new InvalidOperationException($"Download fehlgeschlagen: {rel}");
                }

                var bytes = await resp.Content.ReadAsByteArrayAsync();
                if (bytes.LongLength > MaxPluginFileBytes) throw new InvalidOperationException($"Plugin-Datei zu groß: {rel}");
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                await File.WriteAllBytesAsync(dest, bytes);
            }

            // Ensure plugin.json exists locally (source of truth for installed state)
            var manifestPathLocal = Path.Combine(dir, "plugin.json");
            if (!File.Exists(manifestPathLocal))
                File.WriteAllText(manifestPathLocal, JsonSerializer.Serialize(plugin, JsonOpts));

            // Read back manifest to keep payload accurate
            try
            {
                var local = JsonSerializer.Deserialize<CrispPlugin>(File.ReadAllText(manifestPathLocal), JsonOpts);
                if (local is not null)
                {
                    Normalize(local);
                    if (IsValid(local))
                    {
                        local.RemoteFiles = plugin.RemoteFiles;
                        local.ManifestPath = plugin.ManifestPath;
                        plugin = local;
                    }
                }
            }
            catch { }

            plugin.IsInstalled = true;
            plugin.IsEnabled = true;
            plugin.InstalledVersion = plugin.Version;
            plugin.UpdateAvailable = false;
            SaveRegistryUpsert(plugin);
            SaveActivePlugins();
            ApplyThemePluginIfNeeded(plugin);
            return;
        }

        // fallback to local install (built-in catalog)
        Install(plugin);
    }

    private static async Task<List<CrispPlugin>> FetchCommunityPluginsAsync()
    {
        var result = new List<CrispPlugin>();
        var repos = new[] { "silasnetwin/CrispRun", "silasnetwin/CrispShot", "silasnetwin/CrispDock", "silasnetwin/CrispLauncher" };
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CrispLauncher", UpdateManager.CurrentVersion));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        foreach (var repo in repos)
        {
            try
            {
                using var resp = await http.GetAsync($"https://api.github.com/repos/{repo}/issues?labels=plugin-submission&state=open&per_page=20");
                if (!resp.IsSuccessStatusCode) continue;
                var json = await resp.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array) continue;
                foreach (var issue in doc.RootElement.EnumerateArray())
                {
                    var body = issue.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
                    var plugin = TryExtractPluginFromIssueBody(body);
                    if (plugin is not null)
                    {
                        plugin.Author = string.IsNullOrWhiteSpace(plugin.Author) ? "community" : plugin.Author;
                        plugin.Category = string.IsNullOrWhiteSpace(plugin.Category) ? "Community" : plugin.Category;
                        result.Add(plugin);
                    }
                }
            }
            catch { }
        }
        return result;
    }

    private static CrispPlugin? TryExtractPluginFromIssueBody(string body)
    {
        try
        {
            const string marker = "```json";
            var start = body.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (start < 0) return null;
            start += marker.Length;
            var end = body.IndexOf("```", start, StringComparison.OrdinalIgnoreCase);
            if (end < 0) return null;
            var json = body[start..end].Trim();
            var plugin = JsonSerializer.Deserialize<CrispPlugin>(json, JsonOpts);
            if (plugin is null) return null;
            Normalize(plugin);
            Validate(plugin);
            return plugin;
        }
        catch { return null; }
    }

    public static List<CrispPlugin> GetCuratedCatalog() => new()
    {
        new CrispPlugin { Id="crisprun-clipboard-history", Name="Clipboard History (clip)", TargetApp="CrispRun", Version="1.0.0", Author="silasnetwin", Category="Produktivität", Description="Merkt sich die letzten 25 kopierten Texte. Tippe 'clip' oder 'clip <suchwort>' in CrispRun, Enter kopiert und fügt per Ctrl+V ein.", EntryType="command", TriggerPrefix="clip", ScriptOrPayload="{\"action\":\"clipboardHistory\",\"maxItems\":25,\"maxChars\":2048}" },
        new CrispPlugin { Id="crisprun-process-manager", Name="Process Manager (kill)", TargetApp="CrispRun", Version="1.0.0", Author="silasnetwin", Category="System", Description="Listet laufende Prozesse inkl. RAM-Verbrauch. Tippe 'kill <prozessname>' in CrispRun und beende Prozesse sauber per Enter.", EntryType="command", TriggerPrefix="kill", ScriptOrPayload="{\"action\":\"processManager\"}" },
        new CrispPlugin { Id="crispshot-studio-frame-blur", Name="Studio Frame & Privacy Blur", TargetApp="CrispShot", Version="1.0.0", Author="silasnetwin", Category="Design", Description="Privacy-Blur/Schwärzen für sensible Daten und Studio Frame mit abgerundeten Ecken, Shadow und elegantem Hintergrund beim Export.", EntryType="workflow", TriggerPrefix="", ScriptOrPayload="{\"actions\":[\"privacyBlur\",\"studioFrame\"],\"frame\":{\"radius\":18,\"shadow\":28,\"padding\":56}}" },
        new CrispPlugin { Id="crispdock-image-compressor-pdf", Name="Smart Image Compressor & PDF Studio", TargetApp="CrispDock", Version="1.0.0", Author="silasnetwin", Category="Medien", Description="Komprimiert abgelegte PNG/JPG-Bilder web-optimiert und fügt Bilder/Seiten zu einem mehrseitigen PDF direkt im Shelf zusammen.", EntryType="workflow", TriggerPrefix="", ScriptOrPayload="{\"actions\":[\"compressImages\",\"mergePdf\"],\"jpegQuality\":82,\"maxDimension\":1920}" },
        new CrispPlugin { Id="crisprun-github-quick-open", Name="GitHub Repo Quick Open", TargetApp="CrispRun", Version="1.0.0", Author="silasnetwin", Category="Entwicklung", Description="Öffnet GitHub-Repos direkt aus CrispRun (z. B. 'gh silasnetwin/CrispShot').", EntryType="command", TriggerPrefix="gh ", ScriptOrPayload="{\"action\":\"openUrl\",\"url\":\"https://github.com/{query}\"}" },
        new CrispPlugin { Id="crisprun-port-killer", Name="Port Killer & Dev Tools", TargetApp="CrispRun", Version="1.0.0", Author="silasnetwin", Category="Entwicklung", Description="Findet und beendet Prozesse auf Ports (z. B. 'port 3000' / 'port kill 3000').", EntryType="command", TriggerPrefix="port ", ScriptOrPayload="{\"action\":\"ports\"}" },
        new CrispPlugin { Id="crisprun-color-picker", Name="Color Picker & HEX/RGB", TargetApp="CrispRun", Version="1.0.0", Author="silasnetwin", Category="Design", Description="Konvertiert Farben zwischen HEX/RGB/HSL direkt in CrispRun (z. B. '#00E5FF' oder 'rgb(0,229,255)').", EntryType="command", TriggerPrefix="color ", ScriptOrPayload="{\"action\":\"color\"}" },
        new CrispPlugin { Id="crisprun-snippets", Name="Quick Snippets & Textbausteine", TargetApp="CrispRun", Version="1.0.0", Author="silasnetwin", Category="Produktivität", Description="Speichert Textbausteine und fügt sie per Prefix ein (z. B. 'snip mail').", EntryType="command", TriggerPrefix="snip ", ScriptOrPayload="{\"snippets\":{\"mail\":\"Hallo,\\n\\nvielen Dank für deine Nachricht.\\n\\nBeste Grüße\\nSilas\",\"sig\":\"Beste Grüße\\nSilas\",\"date\":\"{date}\",\"time\":\"{time}\"}}" },
        new CrispPlugin { Id="crisprun-system-cleanup", Name="System Cleanup & DNS Flush", TargetApp="CrispRun", Version="1.0.0", Author="silasnetwin", Category="System", Description="Schnellbefehle für DNS-Flush, Temp-Cleanup und Papierkorb leeren (clean / dns / trash).", EntryType="workflow", TriggerPrefix="clean", ScriptOrPayload="{\"actions\":[\"dns\",\"temp\",\"trash\"]}" },

        new CrispPlugin { Id="crispshot-macos-frame", Name="macOS Window Frame Wrapper", TargetApp="CrispShot", Version="1.0.0", Author="silasnetwin", Category="Design", Description="Legt abgerundete Ecken, macOS-Titelleiste und Schatten um Screenshots.", EntryType="preset", TriggerPrefix="", ScriptOrPayload="{\"frame\":\"macos\",\"shadow\":28,\"radius\":14,\"padding\":56,\"background\":\"linear:#1e1f29:#0f1118\"}" },
        new CrispPlugin { Id="crispshot-markdown-link", Name="Auto-Upload & Markdown Link", TargetApp="CrispShot", Version="1.0.0", Author="silasnetwin", Category="Produktivität", Description="Kopiert den Screenshot als Markdown-Bildlink in die Zwischenablage.", EntryType="workflow", TriggerPrefix="", ScriptOrPayload="{\"afterCapture\":\"copyMarkdownLink\",\"template\":\"![Screenshot]({url})\"}" },
        new CrispPlugin { Id="crispshot-qr-text-extract", Name="QR-Code & Text-Extractor", TargetApp="CrispShot", Version="1.0.0", Author="silasnetwin", Category="Produktivität", Description="Scannt QR-Codes/Links aus dem Screenshot und kopiert den Inhalt in die Zwischenablage.", EntryType="workflow", TriggerPrefix="", ScriptOrPayload="{\"action\":\"qrTextExtract\"}" },

        new CrispPlugin { Id="crispdock-webp-convert", Name="Auto WebP/PNG Converter", TargetApp="CrispDock", Version="1.0.0", Author="silasnetwin", Category="Medien", Description="Konvertiert abgelegte Bilder in WebP oder PNG direkt im Shelf.", EntryType="workflow", TriggerPrefix="", ScriptOrPayload="{\"onDrop\":\"convertImage\",\"targetFormat\":\"webp\",\"quality\":82}" },
        new CrispPlugin { Id="crispdock-pdf-merge", Name="PDF Merger & Komprimierer", TargetApp="CrispDock", Version="1.0.0", Author="silasnetwin", Category="Dateien", Description="Fasst abgelegte PDFs/Bilder zu einem PDF oder ZIP zusammen.", EntryType="workflow", TriggerPrefix="", ScriptOrPayload="{\"onDrop\":\"collectPdf\",\"action\":\"mergeAndCompress\"}" },
        new CrispPlugin { Id="crispdock-base64-hash", Name="Instant Base64 & Hash Tool", TargetApp="CrispDock", Version="1.0.0", Author="silasnetwin", Category="Entwicklung", Description="Erzeugt SHA256-Hash oder Base64-Data-URI für abgelegte Dateien/Texte.", EntryType="workflow", TriggerPrefix="", ScriptOrPayload="{\"action\":\"hashBase64\"}" },

        new CrispPlugin { Id="crisplauncher-midnight-oled", Name="Midnight OLED Theme Pack", TargetApp="CrispLauncher", Version="1.0.0", Author="silasnetwin", Category="Themes", Description="Tiefschwarzes OLED-Theme mit Neon-Akzenten für CrispLauncher.", EntryType="theme", TriggerPrefix="", ScriptOrPayload="{\"name\":\"Midnight OLED\",\"bg\":\"#000000\",\"bg2\":\"#050505\",\"surface\":\"#0A0A0A\",\"border\":\"#1E1E1E\",\"accent\":\"#00E5FF\",\"text\":\"#F5F5F5\",\"muted\":\"#8A8A8A\"}" },
        new CrispPlugin { Id="crisplauncher-arctic-frost", Name="Arctic Frost Theme", TargetApp="CrispLauncher", Version="1.0.0", Author="silasnetwin", Category="Themes", Description="Helles Frost-Theme mit kühlen Blau-Akzenten für CrispLauncher.", EntryType="theme", TriggerPrefix="", ScriptOrPayload="{\"name\":\"Arctic Frost\",\"bg\":\"#EEF5FB\",\"bg2\":\"#F7FBFF\",\"surface\":\"#FFFFFF\",\"border\":\"#D5E6F5\",\"accent\":\"#0A84D6\",\"text\":\"#152033\",\"muted\":\"#6C819A\"}" },
    };
}
