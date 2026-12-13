# CrispLauncher

<p align="center">
  <img src="assets/icon/logo.png" width="128" height="128" alt="CrispLauncher logo">
</p>

<p align="center">
  <strong>The official CrispSuite hub & plugin marketplace for Windows.</strong>
</p>

<p align="center">
  <a href="https://github.com/silasnetwin/CrispLauncher/releases/latest"><img src="https://img.shields.io/github/v/release/silasnetwin/CrispLauncher?style=flat-square&color=4CC9F0&label=release" alt="Release"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/silasnetwin/CrispLauncher?style=flat-square&color=4CC9F0" alt="License"></a>
  <a href="https://github.com/silasnetwin/CrispLauncher/actions/workflows/ci.yml"><img src="https://github.com/silasnetwin/CrispLauncher/actions/workflows/ci.yml/badge.svg?branch=main" alt="CI"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2011-4CC9F0?style=flat-square" alt="Platform">
  <img src="https://img.shields.io/badge/.NET-10.0-4CC9F0?style=flat-square" alt=".NET 10">
  <img src="https://img.shields.io/badge/CrispSuite-Hub%20%2B%20Marketplace-4CC9F0?style=flat-square" alt="CrispSuite">
</p>

<p align="center">
  CrispLauncher is the command center for the CrispSuite ecosystem.<br>
  Manage Crisp apps, install updates, discover plugins, and build your own - all in one native .NET 10 WinForms app.
</p>

---

## Highlights

- **CrispSuite-focused hub** for Crisp apps (no unrelated app/game scanning)
- **One-click install/update** for CrispShot, CrispDock, and CrispRun from GitHub releases
- **Crisp Marketplace** with curated plugins for Crisp apps
- **Plugin Builder** to create, validate, install locally, export `.crispplugin`, or submit to GitHub
- **Modern sidebar UI** with Dark/Light/System appearance

## Features

### My CrispSuite
- Detects installed Crisp apps (`CrispShot`, `CrispDock`, `CrispRun`, `CrispLauncher`)
- Shows status (**Installed / Available / Active**), version, description, and hotkey
- **One-click install** downloads the latest release EXE from GitHub into `C:\Users\<you>\<AppName>\`
- **Start / Open folder / Uninstall** actions
- Suite status widget + quick refresh

### Crisp Marketplace
- Curated built-in catalog for CrispRun, CrispShot, CrispDock, and CrispLauncher
- Filter by target app + search
- **Install / Export / Remove** plugins
- Import `.crispplugin` packages

### Plugin Format (`.crispplugin`)

A `.crispplugin` file is a ZIP containing `plugin.json` (and optional README/assets). Installed plugins are stored in:

```text
%AppData%\CrispSuite\plugins\<plugin-id>\plugin.json
%AppData%\CrispSuite\installed-plugins.json
```

Example manifest:

```json
{
  "id": "crisprun-snippets",
  "name": "Quick Snippets & Textbausteine",
  "targetApp": "CrispRun",
  "version": "1.0.0",
  "author": "silasnetwin",
  "category": "Produktivität",
  "description": "Adds custom text snippets directly in CrispRun.",
  "entryType": "command",
  "triggerPrefix": "snip ",
  "scriptOrPayload": "{...}"
}
```

### Plugin Submission Workflow

The built-in **Submit plugin** view lets you:
- build a plugin from templates (CrispRun/CrispShot/CrispDock/CrispLauncher)
- validate the manifest
- install locally for testing
- export as `.crispplugin`
- open a prefilled GitHub issue for submission to `silasnetwin/CrispLauncher`

## Installation

Download from the [latest release](https://github.com/silasnetwin/CrispLauncher/releases/latest):

- **`CrispLauncher.exe`** (empfohlen) – Framework-dependent, kleiner Download. Benötigt [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64).
- **`CrispLauncher-vX.Y.Z-win-x64-self-contained.exe`** – Self-contained, läuft ohne installierte .NET Runtime.

> Benötigt Windows 11. Der eingebaute Auto-Updater verwendet weiterhin das `CrispLauncher.exe`-Asset.

## Build from Source

```powershell
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o .\publish
```

## Settings & Data

```text
%AppData%\CrispLauncher\settings.json
%AppData%\CrispSuite\plugins\...
%AppData%\CrispSuite\installed-plugins.json
```

### Portable mode

Create a `portable.flag` file next to `CrispLauncher.exe` (or place a `settings.json` next to the EXE). CrispLauncher will then store data in:

```text
.\data\settings.json
.\data\CrispSuite\...
```

## Tech Stack

- **C# / .NET 10**
- **WinForms** desktop UI (native Windows 11 styling)
- Native Windows integration for app discovery/launch workflows

## License

[MIT](LICENSE)
