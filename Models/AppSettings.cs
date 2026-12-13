namespace CrispLauncher.Models;

public sealed class AppSettings
{
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool MinimizeToTrayAfterLaunch { get; set; } = false;
    public bool StartMinimized { get; set; } = false;
    public string SortMode { get; set; } = "Recent";
    public string FilterMode { get; set; } = "All";
    public string Theme { get; set; } = "Dark"; // Dark | Light | System
    public bool AutoCheckUpdates { get; set; } = true;
    public DateTime? LastUpdateCheckUtc { get; set; } = null;
    public string? LastSeenVersion { get; set; } = null;
    public DateTime? LastSuiteAppsUpdateCheckUtc { get; set; } = null;
    public bool AutoStart { get; set; } = false;
    public List<string> Favorites { get; set; } = new();
    public Dictionary<string, string> LastLaunched { get; set; } = new();
    public List<ManualEntry> ManualEntries { get; set; } = new();
}

public sealed class ManualEntry
{
    public string Title { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string Kind { get; set; } = "App";
}
