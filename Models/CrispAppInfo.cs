namespace CrispLauncher.Models;

public sealed class CrispAppInfo
{
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Hotkey { get; init; } = string.Empty;
    public string AccentColor { get; init; } = "#00E5FF";
    public string GitHubRepo { get; init; } = string.Empty; // silasnetwin/CrispShot
    public string ExeName => Name + ".exe";
    public string[] Tags { get; init; } = Array.Empty<string>();
}

public sealed class CrispAppEntry
{
    public CrispAppInfo Info { get; init; } = new();
    public bool IsInstalled { get; set; }
    public string? InstalledPath { get; set; }
    public string? InstalledVersion { get; set; }
    public string StatusText => IsInstalled ? (IsRunning ? "Aktiv" : "Installiert") : "Verfügbar";
    public bool IsRunning { get; set; }
    public DateTime? LastLaunched { get; set; }
    public string Subtitle => Info.Description;
    public string HotkeyText => string.IsNullOrWhiteSpace(Info.Hotkey) ? "" : Info.Hotkey;
    public bool HasHotkey => !string.IsNullOrWhiteSpace(Info.Hotkey);
}
