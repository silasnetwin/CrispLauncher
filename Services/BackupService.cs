using System.IO;
using System.IO.Compression;
using System.Text.Json;
using CrispLauncher.Models;

namespace CrispLauncher.Services;

public sealed record BackupPreview(int SettingsIncluded, int PluginCount, int FileCount);

public static class BackupService
{
    public static void Export(string zipPath)
    {
        if (string.IsNullOrWhiteSpace(zipPath)) throw new ArgumentException("ZIP-Pfad fehlt.", nameof(zipPath));

        var temp = zipPath + ".tmp";
        try { if (File.Exists(temp)) File.Delete(temp); } catch { }

        using (var fs = new FileStream(temp, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            // Manifest
            var manifest = new
            {
                format = "crisplauncher-backup",
                version = 1,
                createdUtc = DateTime.UtcNow.ToString("o"),
                appVersion = UpdateManager.CurrentVersion,
                portable = AppPaths.IsPortable
            };
            WriteJsonEntry(zip, "backup.json", manifest);

            // Launcher settings
            var settingsPath = AppPaths.SettingsPath;
            if (File.Exists(settingsPath))
                AddFile(zip, settingsPath, "launcher/settings.json");

            // Suite data (plugins + registry files)
            AddFileIfExists(zip, AppPaths.PluginRegistryPath, "suite/installed-plugins.json");
            AddFileIfExists(zip, AppPaths.ActivePluginsPath, "suite/active-plugins.json");
            AddFileIfExists(zip, AppPaths.PluginConsentPath, "suite/plugin-consent.json");
            AddFileIfExists(zip, AppPaths.ThemePath, "suite/theme.json");
            AddFileIfExists(zip, AppPaths.MarketplaceCachePath, "suite/marketplace-cache.json");

            var pluginsDir = AppPaths.PluginsDir;
            if (Directory.Exists(pluginsDir))
            {
                foreach (var file in Directory.GetFiles(pluginsDir, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(pluginsDir, file).Replace('\\', '/');
                    AddFile(zip, file, "suite/plugins/" + rel);
                }
            }
        }

        if (File.Exists(zipPath)) File.Delete(zipPath);
        File.Move(temp, zipPath);
    }

    public static BackupPreview GetPreview(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        ValidateZip(zip);
        int settings = zip.Entries.Any(e => Norm(e.FullName) == "launcher/settings.json") ? 1 : 0;
        int files = zip.Entries.Count(e => !string.IsNullOrWhiteSpace(e.Name));
        int plugins = zip.Entries
            .Select(e => Norm(e.FullName))
            .Where(n => n.StartsWith("suite/plugins/", StringComparison.OrdinalIgnoreCase) && n.EndsWith("/plugin.json", StringComparison.OrdinalIgnoreCase))
            .Select(n => n.Split('/', StringSplitOptions.RemoveEmptyEntries).Length >= 3 ? n.Split('/', StringSplitOptions.RemoveEmptyEntries)[2] : "")
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        return new BackupPreview(settings, plugins, files);
    }

    public static void Import(string zipPath, bool replace)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        ValidateZip(zip);

        AppPaths.EnsureDataDirs();

        if (replace)
        {
            // Replace only managed CrispLauncher/CrispSuite data (not app installs)
            TryDeleteFile(AppPaths.SettingsPath);
            TryDeleteFile(AppPaths.PluginRegistryPath);
            TryDeleteFile(AppPaths.ActivePluginsPath);
            TryDeleteFile(AppPaths.PluginConsentPath);
            TryDeleteFile(AppPaths.ThemePath);
            TryDeleteFile(AppPaths.MarketplaceCachePath);
            TryDeleteDirectory(AppPaths.PluginsDir);
        }

        foreach (var entry in zip.Entries)
        {
            var name = Norm(entry.FullName);
            if (string.IsNullOrWhiteSpace(name) || name.EndsWith("/")) continue;
            if (name.Equals("backup.json", StringComparison.OrdinalIgnoreCase)) continue;

            string? target = MapTargetPath(name);
            if (target is null) continue; // ignore unknown entries

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }

        // Re-normalize active plugins / registry through PluginService load path by ensuring active file exists.
        // (PluginService will sync on next load; keep files as imported.)
    }

    private static string? MapTargetPath(string normalizedName)
    {
        if (normalizedName.Equals("launcher/settings.json", StringComparison.OrdinalIgnoreCase))
            return AppPaths.SettingsPath;

        if (normalizedName.Equals("suite/installed-plugins.json", StringComparison.OrdinalIgnoreCase))
            return AppPaths.PluginRegistryPath;
        if (normalizedName.Equals("suite/active-plugins.json", StringComparison.OrdinalIgnoreCase))
            return AppPaths.ActivePluginsPath;
        if (normalizedName.Equals("suite/plugin-consent.json", StringComparison.OrdinalIgnoreCase))
            return AppPaths.PluginConsentPath;
        if (normalizedName.Equals("suite/theme.json", StringComparison.OrdinalIgnoreCase))
            return AppPaths.ThemePath;
        if (normalizedName.Equals("suite/marketplace-cache.json", StringComparison.OrdinalIgnoreCase))
            return AppPaths.MarketplaceCachePath;

        const string prefix = "suite/plugins/";
        if (normalizedName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            var rel = normalizedName.Substring(prefix.Length);
            if (string.IsNullOrWhiteSpace(rel)) return null;
            return SafeCombine(AppPaths.PluginsDir, rel);
        }

        return null;
    }

    private static void ValidateZip(ZipArchive zip)
    {
        long total = 0;
        int count = 0;
        foreach (var e in zip.Entries)
        {
            count++;
            if (count > 2000) throw new InvalidOperationException("Backup enthält zu viele Dateien.");
            var name = (e.FullName ?? "").Replace('\\', '/');
            if (name.StartsWith("/") || name.Contains("..") || Path.IsPathRooted(name))
                throw new InvalidOperationException("Ungültiger Backup-Eintrag (Pfad).");
            if (e.Length > 10 * 1024 * 1024) throw new InvalidOperationException($"Backup-Eintrag zu groß: {e.FullName}");
            total += e.Length;
            if (total > 100 * 1024 * 1024) throw new InvalidOperationException("Backup ist zu groß (max. 100 MB entpackt).");
        }
    }

    private static string Norm(string? name) => (name ?? "").Replace('\\', '/').TrimStart('/');

    private static string SafeCombine(string baseDir, string relative)
    {
        var fullBase = Path.GetFullPath(baseDir);
        var full = Path.GetFullPath(Path.Combine(fullBase, relative.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = fullBase.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !string.Equals(full, fullBase, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Ungültiger Backup-Pfad.");
        return full;
    }

    private static void AddFileIfExists(ZipArchive zip, string sourcePath, string entryName)
    {
        if (File.Exists(sourcePath)) AddFile(zip, sourcePath, entryName);
    }

    private static void AddFile(ZipArchive zip, string sourcePath, string entryName)
    {
        zip.CreateEntryFromFile(sourcePath, entryName, CompressionLevel.Optimal);
    }

    private static void WriteJsonEntry(ZipArchive zip, string entryName, object value)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var s = entry.Open();
        JsonSerializer.Serialize(s, value, new JsonSerializerOptions { WriteIndented = true });
    }

    private static void TryDeleteFile(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }
    private static void TryDeleteDirectory(string path) { try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { } }
}
