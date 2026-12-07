namespace CrispLauncher.Models;

public sealed class CrispPlugin
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string TargetApp { get; set; } = "CrispRun"; // CrispRun/CrispShot/CrispDock/CrispLauncher
    public string Version { get; set; } = "1.0.0";
    public string Author { get; set; } = "";
    public string Category { get; set; } = "Produktivität";
    public string Description { get; set; } = "";
    public string EntryType { get; set; } = "command"; // command|workflow|preset|theme
    public string TriggerPrefix { get; set; } = "";
    public string ScriptOrPayload { get; set; } = "";
    public bool IsInstalled { get; set; }
    public bool IsEnabled { get; set; }
    public string TargetBadgeColor => TargetApp switch
    {
        "CrispRun" => "#4CC9F0",
        "CrispShot" => "#7C5CFF",
        "CrispDock" => "#00C896",
        "CrispLauncher" => "#FFB020",
        _ => "#8A8A93"
    };
}
