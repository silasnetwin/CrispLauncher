# CrispLauncher Architecture (v2.0.0)

## Scope

CrispLauncher is the **CrispSuite hub & plugin marketplace** for Windows 11.
It is intentionally **CrispSuite-only** (no Steam/Epic/Riot/desktop app scanning).

## Core components

- `Services/CrispSuiteService.cs` — official CrispSuite catalog, local install detection, GitHub release download/install/update, process status, uninstall.
- `Services/PluginService.cs` — curated marketplace catalog, local plugin registry, install/enable/remove, `.crispplugin` import/export.
- `Services/UpdateManager.cs` — CrispLauncher self-update via GitHub releases (safe self-replace).
- `Services/InstallService.cs` — Start Menu shortcut, autostart, Windows uninstall registration, clean uninstall.
- `Services/NativeTrayIcon.cs` — Win32 tray icon/menu (`Shell_NotifyIcon`, `TrackPopupMenuEx`).
- `Services/ThemeService.cs` — Dark/Light/System theme + DWM title bar.
- `MainWindow.*` — sidebar hub UI (My CrispSuite / Marketplace / Plugin submission).

## CrispSuite app model

Official apps: CrispShot, CrispDock, CrispRun, CrispLauncher.
For each app CrispLauncher detects install path (common user install locations + Start Menu shortcut target), running process, and version. Missing apps can be installed 1-click from the latest GitHub release asset.

## Plugin model

Plugins are stored per-user:

```text
%AppData%\CrispSuite\plugins\<plugin-id>\plugin.json
%AppData%\CrispSuite\installed-plugins.json
```

`.crispplugin` is a ZIP package containing `plugin.json` (and optional README). The built-in builder validates manifests, installs locally, exports packages, and opens a prefilled GitHub submission issue.

## Safety

- No third-party proprietary binaries/assets are bundled.
- Downloads come from configured GitHub release assets.
- Clean uninstall can optionally remove `%AppData%\CrispLauncher` data.
