using System.Windows.Media;

namespace CrispLauncher.Models;

public enum LibraryKind
{
    Game,
    App,
    CrispSuite
}

public sealed class LibraryItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Title { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public string LaunchArguments { get; init; } = string.Empty;
    public string WorkingDirectory { get; init; } = string.Empty;
    public string Platform { get; init; } = "Windows";
    public LibraryKind Kind { get; init; } = LibraryKind.App;
    public string? InstallPath { get; init; }
    public string? CoverImagePath { get; init; }
    public ImageSource? IconImage { get; set; }
    public ImageSource? CoverImage { get; set; }
    public DateTime? LastLaunched { get; set; }
    public bool IsFavorite { get; set; }
    public bool IsManual { get; init; }

    public string KindLabel => Kind switch
    {
        LibraryKind.Game => "Spiele",
        LibraryKind.CrispSuite => "CrispSuite",
        _ => "Apps"
    };

    public string SearchKey => $"{Title} {Platform} {KindLabel}".ToLowerInvariant();
}
