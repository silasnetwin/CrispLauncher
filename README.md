# CrispLauncher

**Sleek, ultra-fast Windows 11 game & app launcher inspired by the modern Epic Games library.**

CrispLauncher brings your games and apps into one clean, dark, cover-first library. It scans your installed launchers automatically, renders beautiful 3:4 cover cards, and lets you launch anything in one click — with a fast, native WPF UI built for Windows 11.

---

## Highlights

- **Modern Epic-inspired dark UI** — matte-black surface (`#121212`), soft card layers, subtle borders, and a native Windows 11 dark title bar with rounded corners.
- **Unified library** — one place for games, apps, and your CrispSuite tools.
- **Automatic game detection** — scans local installs from:
  - **Steam** (`libraryfolders.vdf` + `appmanifest_*.acf`, including local 600×900 library covers)
  - **Epic Games** (`.item` manifests)
  - **Riot Games** (Riot Client titles)
  - **Minecraft**
  - **Xbox / Start Menu game shortcuts**
- **CrispSuite integration** — automatically detects installed Crisp tools like `CrispShot`, `CrispDock`, and `CrispRun` for one-click launch and status visibility.
- **Smart cover generation** — apps without a native 3:4 cover get a polished generated cover card based on the app icon's dominant color.
- **Fast cover grid** — responsive 3:4 cards with hover glow, play action, and favorite star.
- **Search, filter & sort** — filter by **All / Games / Apps**, live search, and sort by **Recently launched**, **Alphabetical**, or **Platform**.
- **Favorites & recents** — pin what you use most and jump back in from the bottom quick-launch bar.
- **Manual entries** — add any `.exe` or `.lnk` with the built-in **+ Add manually** action.
- **System tray support** — optionally minimize to tray on close or after launching a game.
- **Persistent settings** — preferences are saved to `%AppData%\CrispLauncher\settings.json`.

## Screens

CrispLauncher is designed around a simple flow:

1. **Library** — browse everything in a 3:4 cover grid.
2. **Favorites** — your pinned games and apps.
3. **CrispSuite** — your installed Crisp tools, ready to launch.

## How scanning works

CrispLauncher reads local launcher metadata and shortcuts on your machine:

- **Steam:** parses Steam library folders and app manifests, then uses local Steam library cache artwork when available (`appcache/librarycache/*_library_600x900.jpg`).
- **Epic Games:** reads local Epic manifest files from `C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests`.
- **Riot / Minecraft / Xbox / Start Menu:** checks known install locations and shortcuts.
- **Apps:** picks up desktop and Start Menu apps, with safe filtering for uninstallers/helpers.

No account login is required. Scanning is local.

## Build from source

### Requirements

- Windows 11
- [.NET 10 SDK](https://dotnet.microsoft.com/) (`net10.0-windows`)

### Build

```powershell
dotnet build -c Release
```

### Publish (single-file)

```powershell
dotnet publish -c Release -o .\publish
```

The project is configured for a self-contained single-file Windows x64 build.

## Project structure

```text
CrispLauncher/
├─ assets/icon/            # App icon (SVG + PNG/ICO)
├─ Models/                 # Library and settings models
├─ Services/               # Scanner, cover generation, settings
├─ Views/                  # Settings window
├─ MainWindow.xaml         # Main launcher UI
└─ MainWindow.xaml.cs      # UI logic and app behavior
```

## Tech

- C# / .NET 10
- WPF (Windows desktop)
- Native Windows integration (DWM dark title bar, rounded corners, tray icon)

## License

[MIT](LICENSE)
