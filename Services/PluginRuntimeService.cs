using System.Diagnostics;
using System.IO;
using System.Text.Json;
using CrispLauncher.Models;

namespace CrispLauncher.Services;

public static class PluginRuntimeService
{
    private static readonly string SuiteDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispSuite");
    private static readonly string PluginsDir = Path.Combine(SuiteDir, "plugins");

    public static string Execute(CrispPlugin plugin)
    {
        PluginService.Normalize(plugin);
        PluginService.Validate(plugin);

        // Theme plugins are applied by PluginService; "execute" just reapplies.
        if (plugin.TargetApp.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase) &&
            plugin.EntryType.Equals("theme", StringComparison.OrdinalIgnoreCase))
        {
            PluginService.ApplyThemePluginIfNeeded(plugin);
            return "Theme angewendet.";
        }

        var payload = (plugin.ScriptOrPayload ?? "").Trim();
        var pluginDir = Path.Combine(PluginsDir, plugin.Id);
        Directory.CreateDirectory(pluginDir);

        // If payload is a .ps1 file path/name, run it from plugin folder.
        if (payload.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
            return RunPowerShellScript(pluginDir, payload);

        // Try JSON payload
        if (payload.StartsWith("{") && payload.EndsWith("}"))
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            var action = GetString(root, "action").ToLowerInvariant();

            switch (action)
            {
                case "openurl":
                case "url":
                case "open":
                {
                    var url = GetString(root, "url");
                    if (string.IsNullOrWhiteSpace(url)) throw new InvalidOperationException("URL fehlt (payload.url).");
                    Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
                    return "URL geöffnet.";
                }
                case "copytext":
                case "copy":
                {
                    var text = GetString(root, "text");
                    if (string.IsNullOrWhiteSpace(text)) throw new InvalidOperationException("Text fehlt (payload.text).");
                    System.Windows.Forms.Clipboard.SetText(text);
                    return "Text kopiert.";
                }
                case "openpath":
                {
                    var path = ResolvePluginPath(pluginDir, GetString(root, "path"));
                    if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException("Pfad fehlt (payload.path).");
                    Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
                    return "Pfad geöffnet.";
                }
                case "run":
                case "process":
                {
                    var file = ResolvePluginPath(pluginDir, FirstNonEmpty(GetString(root, "file"), GetString(root, "path")));
                    var args = GetString(root, "args");
                    if (string.IsNullOrWhiteSpace(file)) throw new InvalidOperationException("Datei fehlt (payload.file).");
                    Process.Start(new ProcessStartInfo { FileName = file, Arguments = args, UseShellExecute = true, WorkingDirectory = pluginDir });
                    return "Prozess gestartet.";
                }
                case "powershell":
                case "ps1":
                case "script":
                {
                    var script = FirstNonEmpty(GetString(root, "scriptFile"), GetString(root, "file"), GetString(root, "path"));
                    if (string.IsNullOrWhiteSpace(script)) throw new InvalidOperationException("Script-Datei fehlt (payload.scriptFile).");
                    return RunPowerShellScript(pluginDir, script);
                }
                default:
                    // Declarative/no-op payloads are valid for target apps; in launcher we just confirm.
                    return string.IsNullOrWhiteSpace(action)
                        ? "Plugin ist installiert/aktiv (kein lokaler Launcher-Action-Typ)."
                        : $"Plugin ist aktiv. Aktion '{action}' wird von der Ziel-App '{plugin.TargetApp}' verarbeitet.";
            }
        }

        // Plain URL payload
        if (payload.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || payload.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            Process.Start(new ProcessStartInfo { FileName = payload, UseShellExecute = true });
            return "URL geöffnet.";
        }

        return "Plugin ist installiert/aktiv. (Kein lokaler Launcher-Action-Payload erkannt; Ziel-App führt es aus.)";
    }

    private static string RunPowerShellScript(string pluginDir, string script)
    {
        var full = ResolvePluginPath(pluginDir, script);
        if (string.IsNullOrWhiteSpace(full) || !File.Exists(full))
            throw new InvalidOperationException($"PowerShell-Script nicht gefunden: {script}");
        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{full}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = pluginDir
        });
        return "Script gestartet.";
    }

    internal static string ResolvePluginPath(string pluginDir, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        value = value.Trim().Replace('/', Path.DirectorySeparatorChar);

        if (Path.IsPathRooted(value))
            throw new InvalidOperationException("Absolute Pfade sind in Plugins nicht erlaubt.");

        var baseDir = Path.GetFullPath(pluginDir);
        var full = Path.GetFullPath(Path.Combine(baseDir, value));
        var baseWithSep = baseDir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(baseWithSep, StringComparison.OrdinalIgnoreCase) && !string.Equals(full, baseDir, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Plugin-Pfad verlässt das Plugin-Verzeichnis (Path Traversal blockiert).");

        return full;
    }

    private static string GetString(JsonElement root, string name)
    {
        foreach (var prop in root.EnumerateObject())
            if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.String)
                return prop.Value.GetString() ?? "";
        return "";
    }

    private static string FirstNonEmpty(params string[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";
}
