# CrispLauncher

**Sleek, ultra-fast Windows 11 game & app launcher inspired by the modern Epic Games library.**

CrispLauncher brings your games and apps into one clean, cover-first library. It scans your installed launchers automatically, renders beautiful 3:4 cover cards, and lets you launch anything in one click — with a fast, native WPF UI built for Windows 11.

---

## Highlights

- **Modern Epic-inspired UI** — clean library layout with a responsive 3:4 cover grid, fast search, and native Windows 11 title bar styling.
- **Apple-inspired Light Mode** — warm off-white surfaces (`#F5F5F7`), white cards, subtle borders/shadows, crisp typography, and system-blue accent (`#007AFF`), plus **Dark** and **System** theme modes.
- **Unified library** — one place for games, apps, and your CrispSuite tools.
- **Automatic game detection** — scans local installs from:
  - **Steam** (`libraryfolders.vdf` + `appmanifest_*.acf`, including local 600×900 library covers)
  - **Epic Games** (`.item` manifests + local metadata)
  - **Riot Games** (Riot Client titles)
  - **Minecraft**
  - **Xbox / Start Menu game shortcuts**
- **CrispSuite integration** — automatically detects installed Crisp tools like `CrispShot`, `CrispDock`, and `CrispRun`.
- **Smart cover generation** — apps without a native 3:4 cover get a polished generated cover card based on the app icon's dominant color.
- **Search, filter & sort** — filter by **All / Games / Apps**, live search, and sort by **Recently launched**, **Alphabetical**, or **Platform**.
- **Favorites & recents** — pin what you use most and jump back in from the bottom quick-launch bar.
- **Manual entries** — add any `.exe` or `.lnk` with **+ Add manually**.
- **Built-in GitHub auto-updater** — checks the latest GitHub release on startup (optional) or on demand, shows release notes, downloads the update, and safely self-replaces the app on Windows.
- **Clean uninstaller** — uninstall from Settings, via `--uninstall`, or from Windows *Installed Apps* (per-user uninstall registration). You can choose whether to remove local settings/favorites/caches in `%AppData%\CrispLauncher`.
- **Native Windows integration** — Win32 tray icon/menu, dark/light DWM title bar, rounded corners, Start Menu shortcut, optional autostart.

## Architecture

See [ARCHITECTURE.md](ARCHITECTURE.md) for clean-room notes on how CrispLauncher discovers Epic/Steam libraries and how Windows integration is implemented.

## Privacy & safety

- Scanning is **local**. No account login is required.
- CrispLauncher does **not** bundle or copy proprietary Epic/Steam/Riot binaries or assets.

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
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o C:\Users\silas\CrispLauncher
```

## Project structure

```text
CrispLauncher/
├─ assets/icon/            # App icon (SVG + PNG/ICO)
├─ Models/                 # Library and settings models
├─ Services/               # Scanner, covers, theme, updates, install, tray
├─ Views/                  # Settings / update / uninstall dialogs
├─ MainWindow.xaml         # Main launcher UI
└─ ARCHITECTURE.md         # Clean-room architecture notes
```

## Tech

- C# / .NET 10
- WPF (Windows desktop)
- Native Windows integration (DWM, Shell_NotifyIcon tray, registry, GitHub Releases API)

## License

[MIT](LICENSE)
