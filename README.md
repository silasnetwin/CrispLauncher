<p align="center">
  <img src="assets/icon/logo.png" width="128" height="128" alt="CrispLauncher logo">
</p>

<h1 align="center">CrispLauncher</h1>

<p align="center">
  <strong>Sleek, ultra-fast Windows 11 game &amp; app launcher inspired by the modern Epic Games library.</strong>
</p>

<p align="center">
  <a href="https://github.com/silasnetwin/CrispLauncher/releases/latest"><img src="https://img.shields.io/github/v/release/silasnetwin/CrispLauncher?style=flat-square&color=4CC9F0&label=release" alt="Release"></a>
  <a href="https://github.com/silasnetwin/CrispLauncher/blob/main/LICENSE"><img src="https://img.shields.io/github/license/silasnetwin/CrispLauncher?style=flat-square&color=4CC9F0" alt="License"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2011-4CC9F0?style=flat-square" alt="Platform">
  <img src="https://img.shields.io/badge/.NET-10.0-4CC9F0?style=flat-square" alt=".NET 10">
  <img src="https://img.shields.io/badge/UI-WPF%20%7C%20Dark%20%26%20Light-4CC9F0?style=flat-square" alt="WPF UI">
</p>

<p align="center">
  CrispLauncher brings your games, apps, and CrispSuite tools into one clean, cover-first library.<br>
  Native WPF. Local scanning. Instant launch. No accounts, no bloat.
</p>

---

## Why CrispLauncher?

Your games are split across Steam, Epic, Riot, Minecraft, Xbox shortcuts, and random desktop folders. CrispLauncher pulls them into one fast, beautiful library:

- **One library for everything** - games, apps, and CrispSuite tools in a single place
- **Cover-first, Epic-inspired UI** - a modern 3:4 card grid that feels familiar and fast
- **Local & private** - scans installed launchers and shortcuts on your PC, no login required
- **Native Windows app** - built with C# / WPF on .NET 10 (not Electron, not a web wrapper)
- **Looks right in light or dark** - Apple-inspired Light Mode, Dark Mode, or follow Windows

## Features

### Unified Library
- **3:4 cover grid** with responsive layout, smooth hover glow, and one-click launch
- **Tabs:** *Bibliothek*, *Favoriten*, *CrispSuite*
- **Filters:** *Alle / Spiele / Apps*
- **Live search** across your whole library
- **Sorting:** *Recently launched*, *Alphabetical*, *Platform*
- **Favorites** with a quick star toggle on every card
- **Quick launch bar** for the last launched game/app
- **Manual add** for any `.exe` or `.lnk`

### Automatic Game & App Detection
CrispLauncher scans local launcher metadata and shortcuts automatically:

| Source | What CrispLauncher reads |
|---|---|
| **Steam** | `libraryfolders.vdf` + `appmanifest_*.acf`, plus local `librarycache/*_library_600x900.jpg` covers |
| **Epic Games** | Local `.item` manifests from `C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests` |
| **Riot Games** | Riot Client installs (e.g. VALORANT / League of Legends) via local install paths |
| **Minecraft** | Local Minecraft Launcher install |
| **Xbox / Start Menu** | Game shortcuts from Start Menu locations |
| **Desktop / Start Menu apps** | Local app shortcuts (`.lnk` / `.exe`) |
| **CrispSuite** | Auto-detects installed `CrispShot`, `CrispDock`, and `CrispRun` |

> Scanning is local-only. CrispLauncher does not log into your accounts and does not bundle third-party binaries or assets.

### Smart 3:4 Cover Generator
Not every app has a beautiful vertical cover. CrispLauncher fixes that:

- Uses real local Steam 600×900 covers when available
- Generates elegant **3:4 cover cards** for apps/games without artwork
- Builds covers from the app icon's **dominant color** with a clean gradient and centered icon
- Keeps the library visually consistent (no broken/missing tiles)

### Apple-Inspired Light Mode (and Dark)
- **Light Mode:** warm off-white surfaces (`#F5F5F7`), white cards, subtle `#E5E5EA` borders, crisp `#1D1D1F` typography, and Apple-blue accent (`#007AFF`)
- **Dark Mode:** deep matte-black library look inspired by modern game launchers
- **System mode:** follows Windows automatically
- **Native DWM title bar** switches dynamically with the active theme

### Built-in Auto Updater
- Checks the latest GitHub release on startup (optional, in the background)
- Manual **"Check for updates"** in Settings and the tray menu
- Shows release notes before installing
- Downloads the new `CrispLauncher.exe` and performs a **safe Windows self-replace** (rename/replace + restart via a small helper script)

### Clean Uninstaller
- Uninstall from **Settings**, via `--uninstall`, or from Windows **Installed Apps**
- Clear confirmation dialog with a data-removal choice:
  - *"Also delete saved settings, favorites, cover caches and app data (%AppData%\CrispLauncher)?"* (enabled by default)
- Removes Start Menu shortcut, autostart entry, uninstall registration, and (optionally) local app data
- Cleans up the installed executable/folder after exit

### Native Windows Integration
- **Win32 system tray** icon & menu (`Shell_NotifyIcon` + `TrackPopupMenuEx`)
- **Dark/light title bar** and rounded corners (DWM)
- **Start Menu shortcut** (`CrispLauncher.lnk`)
- **Optional autostart** (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`)
- **Per-user install footprint** (no admin required)

## Workflow

1. Launch CrispLauncher.
2. Let it scan your installed games and apps automatically.
3. Browse the **Library**, pin favorites, or open the **CrispSuite** tab.
4. Search, filter, or sort - then hit **Play / Launch**.
5. CrispLauncher can minimize to tray and stay ready for the next launch.

## Install

### Option 1 - Download (recommended)

1. Download the latest `CrispLauncher.exe` from the [Releases](https://github.com/silasnetwin/CrispLauncher/releases/latest) page.
2. Place it somewhere permanent (for example `C:\Users\<you>\CrispLauncher\CrispLauncher.exe`).
3. Launch it - CrispLauncher will scan your library and appear ready to use.

> Requires the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (Windows x64) for the framework-dependent release build.

### Option 2 - Build from source

**Requirements**
- Windows 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download)

```powershell
git clone https://github.com/silasnetwin/CrispLauncher.git
cd CrispLauncher
dotnet build -c Release
```

Run locally:

```powershell
dotnet run -c Release
```

Publish a framework-dependent single-file executable (same as release):

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o C:\Users\silas\CrispLauncher
```

## Settings

CrispLauncher stores settings locally in:

```text
%AppData%\CrispLauncher\settings.json
```

Available options include:
- Theme: **Dark / Light / System**
- Minimize to tray on close
- Minimize to tray after launching a game/app
- Start minimized
- Auto-check for updates on startup
- Start with Windows (autostart)

## Project Structure

```text
CrispLauncher/
├─ assets/icon/                 # App icon (SVG / PNG / ICO)
├─ Models/                      # Library item + settings models
├─ Services/
│  ├─ LibraryScanner.cs         # Steam/Epic/Riot/Minecraft/Start Menu/CrispSuite scanning
│  ├─ CoverService.cs           # Icon extraction + 3:4 cover loading/generation
│  ├─ ThemeService.cs           # Dark/Light/System theme + DWM title bar
│  ├─ UpdateManager.cs          # GitHub release check + safe self-update
│  ├─ InstallService.cs         # Shortcut/autostart/uninstall registration & cleanup
│  ├─ NativeTrayIcon.cs         # Win32 tray icon + popup menu
│  └─ SettingsService.cs        # JSON settings persistence
├─ Views/                       # Settings / update / uninstall dialogs
├─ MainWindow.xaml              # Launcher UI
├─ ARCHITECTURE.md              # Clean-room architecture notes
└─ tools/make-icon.ps1          # Icon generation helper
```

## Notes

- CrispLauncher is an independent launcher UI. It reads local install metadata and uses normal OS launch mechanisms.
- Epic/Steam/Riot artwork and binaries remain the property of their respective owners; CrispLauncher does not ship or embed them.
- See [ARCHITECTURE.md](ARCHITECTURE.md) for clean-room implementation notes.

## License

[MIT](LICENSE)
