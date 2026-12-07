using System.Drawing;

namespace CrispLauncher.Models;

public sealed class CrispAppInfo
{
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Hotkey { get; init; } = string.Empty;
    public string AccentColor { get; init; } = "#00E5FF";
    public string GitHubRepo { get; init; } = string.Empty;
    public string ExeName => Name + ".exe";
    public string[] Tags { get; init; } = Array.Empty<string>();
}

public sealed class CrispAppEntry
{
    public CrispAppInfo Info { get; init; } = new();
    public bool IsInstalled { get; set; }
    public string? InstalledPath { get; set; }
    public string? InstalledVersion { get; set; }
    public string? LatestVersion { get; set; }
    public bool UpdateAvailable { get; set; }
    public bool IsRunning { get; set; }
    public long WorkingSetBytes { get; set; }
    public Bitmap? IconBitmap { get; set; }
    public Icon? AppIcon { get; set; }
    public DateTime? LastLaunched { get; set; }

    public string StatusText => !IsInstalled ? "Nicht installiert" : (IsRunning ? $"Aktiv · {RamText}" : "Installiert");
    public string RamText => WorkingSetBytes > 0 ? $"{Math.Max(1, WorkingSetBytes / 1024 / 1024)} MB RAM" : "0 MB RAM";
    public string VersionText => !string.IsNullOrWhiteSpace(InstalledVersion) ? $"v{InstalledVersion}" : (IsInstalled ? "installiert" : "nicht installiert");
    public string PrimaryActionText => !IsInstalled ? "Installieren" : (UpdateAvailable ? $"Update v{LatestVersion}" : "Öffnen");
    public bool CanOpenFolder => IsInstalled && !string.IsNullOrWhiteSpace(InstalledPath);
    public string HotkeyText => string.IsNullOrWhiteSpace(Info.Hotkey) ? "Kein globaler Hotkey" : Info.Hotkey;
    public string[] HotkeyParts => string.IsNullOrWhiteSpace(Info.Hotkey) ? Array.Empty<string>() : Info.Hotkey.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}
