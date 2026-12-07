using System.IO;
using System.IO.Compression;
using System.Text.Json;
using CrispLauncher.Models;

namespace CrispLauncher.Services;

public static class PluginService
{
    private static readonly string SuiteDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispSuite");
    private static readonly string PluginsDir = Path.Combine(SuiteDir, "plugins");
    private static readonly string RegistryPath = Path.Combine(SuiteDir, "installed-plugins.json");
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static List<CrispPlugin> GetMarketplacePlugins()
    {
        var installed = LoadRegistry();
        var catalog = GetCuratedCatalog();
        // merge installed state
        foreach (var p in catalog)
        {
            var match = installed.FirstOrDefault(i => i.Id.Equals(p.Id, StringComparison.OrdinalIgnoreCase));
            if (match is not null) { p.IsInstalled = true; p.IsEnabled = match.IsEnabled; p.ScriptOrPayload = match.ScriptOrPayload; }
            else if (Directory.Exists(Path.Combine(PluginsDir, p.Id))) { p.IsInstalled = true; p.IsEnabled = true; }
        }
        // also include custom installed plugins not in catalog
        foreach (var i in installed)
        {
            if (!catalog.Any(c => c.Id.Equals(i.Id, StringComparison.OrdinalIgnoreCase)))
            {
                i.IsInstalled = true;
                catalog.Add(i);
            }
        }
        return catalog;
    }

    public static void Install(CrispPlugin plugin)
    {
        Directory.CreateDirectory(PluginsDir);
        var dir = Path.Combine(PluginsDir, plugin.Id);
        Directory.CreateDirectory(dir);
        var manifestPath = Path.Combine(dir, "plugin.json");
        plugin.IsInstalled = true;
        plugin.IsEnabled = true;
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(plugin, JsonOpts));
        SaveRegistryUpsert(plugin);
        SaveActivePlugins();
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
    }

    public static void SetEnabled(CrispPlugin plugin, bool enabled)
    {
        plugin.IsEnabled = enabled;
        var dir = Path.Combine(PluginsDir, plugin.Id);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "plugin.json"), JsonSerializer.Serialize(plugin, JsonOpts));
        SaveRegistryUpsert(plugin);
        SaveActivePlugins();
    }

    public static void SaveActivePlugins()
    {
        var active = LoadRegistry().Where(p => p.IsEnabled).Select(p => new {
            id = p.Id,
            name = p.Name,
            targetApp = p.TargetApp,
            version = p.Version,
            entryType = p.EntryType,
            triggerPrefix = p.TriggerPrefix,
            scriptOrPayload = p.ScriptOrPayload,
            category = p.Category,
            author = p.Author
        }).ToList();
        Directory.CreateDirectory(SuiteDir);
        File.WriteAllText(Path.Combine(SuiteDir, "active-plugins.json"), JsonSerializer.Serialize(active, JsonOpts));
    }

    public static string ExportPlugin(CrispPlugin plugin, string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        var safe = Sanitize(plugin.Id);
        var outPath = Path.Combine(outputDir, safe + ".crispplugin");
        if (File.Exists(outPath)) File.Delete(outPath);
        using var zip = ZipFile.Open(outPath, ZipArchiveMode.Create);
        var manifest = zip.CreateEntry("plugin.json");
        using (var s = manifest.Open())
        using (var w = new StreamWriter(s))
            w.Write(JsonSerializer.Serialize(plugin, JsonOpts));
        var readme = zip.CreateEntry("README.md");
        using (var s = readme.Open())
        using (var w = new StreamWriter(s))
            w.Write($"# {plugin.Name}\n\n{plugin.Description}\n\n- Target: {plugin.TargetApp}\n- Version: {plugin.Version}\n- Author: {plugin.Author}\n");
        return outPath;
    }

    public static CrispPlugin ImportPlugin(string crispPluginPath)
    {
        using var zip = ZipFile.OpenRead(crispPluginPath);
        var entry = zip.GetEntry("plugin.json") ?? throw new InvalidOperationException("plugin.json fehlt im Paket.");
        using var s = entry.Open();
        var plugin = JsonSerializer.Deserialize<CrispPlugin>(s, JsonOpts) ?? throw new InvalidOperationException("Ungültiges plugin.json.");
        Validate(plugin);
        Install(plugin);
        return plugin;
    }

    public static void Validate(CrispPlugin plugin)
    {
        if (string.IsNullOrWhiteSpace(plugin.Id)) throw new InvalidOperationException("ID fehlt.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(plugin.Id, "^[a-z0-9\\-_.]+$")) throw new InvalidOperationException("ID darf nur Kleinbuchstaben, Zahlen, -, _ und . enthalten.");
        if (string.IsNullOrWhiteSpace(plugin.Name)) throw new InvalidOperationException("Name fehlt.");
        if (string.IsNullOrWhiteSpace(plugin.TargetApp)) throw new InvalidOperationException("Ziel-App fehlt.");
        var allowed = new[] { "CrispRun", "CrispShot", "CrispDock", "CrispLauncher" };
        if (!allowed.Contains(plugin.TargetApp)) throw new InvalidOperationException("Ziel-App muss CrispRun, CrispShot, CrispDock oder CrispLauncher sein.");
        if (string.IsNullOrWhiteSpace(plugin.Version)) plugin.Version = "1.0.0";
    }

    public static List<CrispPlugin> GetActivePluginsForApp(string targetApp)
        => LoadRegistry().Where(p => p.IsEnabled && p.TargetApp.Equals(targetApp, StringComparison.OrdinalIgnoreCase)).ToList();
    public static List<CrispPlugin> LoadRegistry()
    {
        try
        {
            if (!File.Exists(RegistryPath)) return new List<CrispPlugin>();
            return JsonSerializer.Deserialize<List<CrispPlugin>>(File.ReadAllText(RegistryPath), JsonOpts) ?? new List<CrispPlugin>();
        }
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

    private static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name;
    }

    public static List<CrispPlugin> GetCuratedCatalog() => new()
    {
        new CrispPlugin { Id="crisprun-github-quick-open", Name="GitHub Repo Quick Open", TargetApp="CrispRun", Version="1.0.0", Author="silasnetwin", Category="Entwicklung", Description="Öffnet GitHub-Repos direkt aus CrispRun (z. B. 'gh silasnetwin/CrispShot').", EntryType="command", TriggerPrefix="gh ", ScriptOrPayload="Open https://github.com/{query} in default browser." },
        new CrispPlugin { Id="crisprun-port-killer", Name="Port Killer & Dev Tools", TargetApp="CrispRun", Version="1.0.0", Author="silasnetwin", Category="Entwicklung", Description="Findet und beendet Prozesse auf Ports (z. B. 'port 3000 kill') und zeigt aktive Dev-Ports.", EntryType="command", TriggerPrefix="port ", ScriptOrPayload="netstat -ano | findstr :{port}; taskkill /PID {pid} /F" },
        new CrispPlugin { Id="crisprun-color-picker", Name="Color Picker & HEX/RGB", TargetApp="CrispRun", Version="1.0.0", Author="silasnetwin", Category="Design", Description="Konvertiert Farben zwischen HEX/RGB/HSL direkt in CrispRun (z. B. '#00E5FF to rgb').", EntryType="command", TriggerPrefix="color ", ScriptOrPayload="Convert color formats and copy to clipboard." },
        new CrispPlugin { Id="crisprun-snippets", Name="Quick Snippets & Textbausteine", TargetApp="CrispRun", Version="1.0.0", Author="silasnetwin", Category="Produktivität", Description="Speichert Textbausteine und fügt sie per Prefix in jede App ein.", EntryType="command", TriggerPrefix="snip ", ScriptOrPayload="{\"snippets\":{\"mail\":\"Hallo,\\n\\nvielen Dank...\",\"sig\":\"Beste Grüße\\nSilas\"}}" },
        new CrispPlugin { Id="crisprun-system-cleanup", Name="System Cleanup & DNS Flush", TargetApp="CrispRun", Version="1.0.0", Author="silasnetwin", Category="System", Description="Schnellbefehle für DNS-Flush, Temp-Cleanup und Papierkorb leeren.", EntryType="workflow", TriggerPrefix="clean ", ScriptOrPayload="ipconfig /flushdns; clean temp; empty recycle bin" },
        new CrispPlugin { Id="crispshot-macos-frame", Name="macOS Window Frame Wrapper", TargetApp="CrispShot", Version="1.0.0", Author="silasnetwin", Category="Design", Description="Legt Schatten und einen macOS-ähnlichen Frame um Screenshots für schöne Shares.", EntryType="preset", TriggerPrefix="", ScriptOrPayload="{\"frame\":\"macos\",\"shadow\":24,\"radius\":12,\"padding\":48,\"background\":\"#0F1218\"}" },
        new CrispPlugin { Id="crispshot-markdown-link", Name="Auto-Upload & Markdown Link", TargetApp="CrispShot", Version="1.0.0", Author="silasnetwin", Category="Produktivität", Description="Kopiert nach dem Export automatisch einen fertigen Markdown-Bildlink in die Zwischenablage.", EntryType="workflow", TriggerPrefix="", ScriptOrPayload="{\"afterCapture\":\"copyMarkdownLink\",\"template\":\"![]({url})\"}" },
        new CrispPlugin { Id="crispdock-webp-convert", Name="Auto WebP/PNG Converter", TargetApp="CrispDock", Version="1.0.0", Author="silasnetwin", Category="Medien", Description="Konvertiert abgelegte Bilder automatisch in WebP oder PNG.", EntryType="workflow", TriggerPrefix="", ScriptOrPayload="{\"onDrop\":\"convertImage\",\"targetFormat\":\"webp\",\"quality\":82}" },
        new CrispPlugin { Id="crispdock-pdf-merge", Name="PDF Merger & Komprimierer", TargetApp="CrispDock", Version="1.0.0", Author="silasnetwin", Category="Dateien", Description="Fasst abgelegte PDFs zusammen und bietet Komprimierung als Shelf-Aktion.", EntryType="workflow", TriggerPrefix="", ScriptOrPayload="{\"onDrop\":\"collectPdf\",\"action\":\"mergeAndCompress\"}" },
        new CrispPlugin { Id="crisplauncher-midnight-oled", Name="Midnight OLED Theme Pack", TargetApp="CrispLauncher", Version="1.0.0", Author="silasnetwin", Category="Themes", Description="Tiefschwarzes OLED-Theme mit Neon-Akzenten für CrispLauncher.", EntryType="theme", TriggerPrefix="", ScriptOrPayload="{\"bg\":\"#000000\",\"surface\":\"#0A0A0A\",\"accent\":\"#00E5FF\",\"text\":\"#F5F5F5\"}" }
    };
}



