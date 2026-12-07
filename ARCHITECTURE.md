# CrispLauncher Architecture (Clean-Room Notes)

## Scope and safety

This document is a **clean-room architecture summary** created for CrispLauncher.
It is based on:

- local Windows/Epic launcher *artifact locations* observed on this machine (`C:\ProgramData\Epic\EpicGamesLauncher\Data\...`, `%LocalAppData%\EpicGamesLauncher\Saved\...`)
- the public, observable shape of Epic `.item` manifest files used by CrispLauncher
- CrispLauncher's own implementation decisions in C# / .NET 10

**Not used / not copied:**

- no Epic Games binaries, proprietary assets, or decompiled source were copied into this repository
- no protected code was reused
- no Ghidra/decompiler output is included

> Note: On this machine the Epic launcher executable (`EpicGamesLauncher.exe`) was not present at the common install path, so binary-level analysis was limited to artifact/metadata observation. The implementation below is an independent clean-room design.

## Observed local Epic artifact layout (high level)

- `C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests\` — install/item manifests (`*.item`, JSON). CrispLauncher reads these.
- `C:\ProgramData\Epic\EpicGamesLauncher\Data\` also contains launcher data folders (catalog/download/update metadata).
- `%LocalAppData%\EpicGamesLauncher\Saved\` — local launcher state (config/logs/webcache/etc.).

CrispLauncher only reads local manifest metadata needed for library display and launch.

## Clean-room findings applied to CrispLauncher

### 1. Epic manifest-driven library discovery

Epic-installed titles can be discovered from local `.item` JSON manifests. The fields relevant for a launcher are:

- `DisplayName` — user-facing title
- `InstallLocation` — install directory
- `LaunchExecutable` — relative executable (fallback)
- `AppName`, `CatalogNamespace`, `CatalogItemId` — identifiers used to construct an Epic launch URI
- `bIsApplication` — distinguishes launchable apps from non-launchable items/DLC

**CrispLauncher design:** `LibraryScanner.ScanEpic()` reads manifests defensively, skips non-launchable entries, and prefers an Epic protocol launch URI (`com.epicgames.launcher://apps/...`) when identifiers are present. It falls back to the local executable path when needed. No Epic binary is invoked except through the normal OS protocol/installed executable path.

### 2. Steam manifest/cache discovery

Steam libraries are discovered from `libraryfolders.vdf`; installed titles from `appmanifest_*.acf`.
Steam local cover art is commonly cached as `appcache/librarycache/<appid>_library_600x900.jpg` (or nested variants).

**CrispLauncher design:** `LibraryScanner.ScanSteam()` parses VDF/ACF key-value data with tolerant regex parsing, resolves install folders, and uses local 600x900 cover art when present.

### 3. Cover art fallback (no proprietary assets)

When a title has no local 3:4 cover, CrispLauncher generates one at runtime:

- extracts dominant color from the app icon
- renders a 600x900 WPF bitmap (gradient + centered icon/title/platform badge)
- caches generated images in memory

This avoids bundling any third-party artwork.

### 4. Native Windows integration

- **Theme/DWM:** dark/light title bar and rounded corners via `DwmSetWindowAttribute` (`DWMWA_USE_IMMERSIVE_DARK_MODE`, `DWMWA_WINDOW_CORNER_PREFERENCE`, caption/border colors).
- **Tray:** native Win32 tray icon using `Shell_NotifyIcon` and a popup menu via `CreatePopupMenu` / `TrackPopupMenuEx`.
- **Install/uninstall:** per-user Start Menu shortcut, optional HKCU Run autostart, HKCU Uninstall registration (visible in Windows Installed Apps), and clean uninstall routine with optional `%AppData%\CrispLauncher` data removal.
- **Updates:** GitHub Releases API check (`/repos/silasnetwin/CrispLauncher/releases/latest`) with `System.Version` comparison, download to `CrispLauncher.exe.new`, and a delayed PowerShell self-replace/restart script (safe because the running EXE cannot be overwritten in place).

## Project layout

- `Models/` — `LibraryItem`, `AppSettings`
- `Services/LibraryScanner.cs` — Steam/Epic/Riot/Minecraft/StartMenu/CrispSuite scanning
- `Services/CoverService.cs` — icon extraction and 3:4 cover loading/generation
- `Services/ThemeService.cs` — Dark/Light/System theme + DWM title bar
- `Services/UpdateManager.cs` — GitHub update check/download/self-replace
- `Services/InstallService.cs` — shortcuts, autostart, uninstall registration/cleanup
- `Services/NativeTrayIcon.cs` — Win32 tray icon/menu
- `Views/` — settings, update, uninstall dialogs
- `MainWindow.*` — launcher UI

## Security/licensing boundary

CrispLauncher is an independent launcher UI. It reads local install metadata and uses standard OS launch mechanisms. It does not ship or embed Epic/Steam/Riot proprietary binaries or assets.
