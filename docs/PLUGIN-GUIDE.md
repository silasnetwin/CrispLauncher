# CrispSuite Plugin Guide (First-Try Perfect)

Diese Anleitung ist der verbindliche Standard, damit ein CrispSuite-Plugin **beim ersten Versuch** sauber funktioniert.

## 1. Ziel

Ein Plugin ist erst "fertig", wenn alle Punkte erfüllt sind:
- Code in der Ziel-App implementiert (nicht nur Manifest)
- Manifest korrekt
- In CrispLauncher sichtbar
- In der Ziel-App ausführbar
- Build erfolgreich
- GitHub Commit/Push gemacht

## 2. Unterstützte Ziel-Apps

- `CrispRun` (Commands/Launcher-Aktionen)
- `CrispShot` (Capture/Workflow/Preset-Aktionen)
- `CrispDock` (Shelf/Drop-Workflows)
- `CrispLauncher` (Themes/Launcher-Integrationen)

## 3. Manifest (plugin.json) – Pflicht

```json
{
  "id": "crisprun-clipboard-history",
  "name": "Clipboard History (clip)",
  "targetApp": "CrispRun",
  "version": "1.0.0",
  "author": "silasnetwin",
  "category": "Produktivität",
  "description": "Kurze, konkrete Beschreibung.",
  "entryType": "command",
  "triggerPrefix": "clip",
  "scriptOrPayload": "{\"action\":\"clipboardHistory\"}",
  "enabled": true
}
```

### Regeln
- `id`: lowercase, stabil, eindeutig (`a-z0-9-_.`)
- `targetApp`: exakt eine der 4 Apps
- `entryType`: `command | workflow | preset | theme | action`
- `scriptOrPayload`: JSON-String (kein Objekt direkt, sondern String)
- `enabled`: `true`

## 4. Lokale Registrierung (damit CrispLauncher es sofort sieht)

Pfad:
`%AppData%\CrispSuite\active-plugins.json`

Eintrag hinzufügen/aktualisieren (Array):

```json
[
  {
    "id": "crisprun-example",
    "name": "Example",
    "targetApp": "CrispRun",
    "version": "1.0.0",
    "author": "silasnetwin",
    "category": "Produktivität",
    "description": "Beispiel",
    "entryType": "command",
    "triggerPrefix": "ex",
    "scriptOrPayload": "{\"action\":\"example\"}",
    "enabled": true
  }
]
```

**Wichtig:** CrispLauncher synchronisiert `active-plugins.json` in die lokale Plugin-Registry beim Laden.

## 5. Implementierung in der Ziel-App (First-Try)

### CrispRun (command/action)
- Command/Trigger im PluginRuntime/Command-Handling registrieren
- Prefix matchen (z. B. `clip`, `gh `)
- UI-Ergebnisliste/Action sauber anzeigen
- Enter-Aktion ausführen
- Fehlerfall anzeigen (Toast/Status), nicht crashen

### CrispShot (workflow/preset)
- Action im Workflow/Pipeline-Hook registrieren
- Settings/Toggle in UI falls sinnvoll
- Export/Capture-Pfad nicht blockieren
- Ergebnis sichtbar (Overlay/Toast/Status)

### CrispDock (workflow/drop)
- Drop/Action-Hook registrieren
- Dateitypen prüfen
- Output-Datei erzeugen und Nutzer informieren
- Keine UI-Blockierung bei längeren Tasks

### CrispLauncher (theme)
- Theme-Payload als valides JSON
- Sofort anwendbar
- Dark/Light-Kontrast beachten

## 6. Qualitätsregeln (CrispSuite)

- **Stabilität:** try/catch an externen Grenzen, keine GDI+-Crashes, keine Zero-Size-Rects/Brushes
- **Performance:** kein unnötiger Dauer-Timer, kein UI-Thread-Block
- **UI:** CrispSuite Unified Fluent (Light/Dark, gleiche Geometrie)
- **Code:** kleine Methoden, klare Namen, bestehende Architektur respektieren
- **Keine Fake-Plugins:** nur Manifest ohne App-Implementierung ist nicht fertig

## 7. Smoke-Test (Pflicht)

1. App starten
2. Plugin-Eintrag in `active-plugins.json` vorhanden
3. CrispLauncher zeigt Plugin als aktiv/installiert
4. Trigger/Action ausführen
5. Ergebnis korrekt (und Fehlerfall getestet)
6. App schließen/neu starten -> Plugin bleibt aktiv

## 8. Build & Release (wenn App-Code geändert wurde)

```powershell
dotnet publish <App>.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o C:\Users\silas\<App>
```

Danach:
- EXE prüfen
- Commit + Push
- Tag/Release wenn gewünscht

## 9. Marketplace-Veröffentlichung (Repo)

Im Repo ablegen:
- `marketplace/plugins/<id>/plugin.json`
- `marketplace/plugins/<id>/README.md`
- optional Screenshot/Icon

PR-Checkliste:
- Schema gültig
- ID eindeutig
- Beschreibung klar
- Trigger dokumentiert
- Smoke-Test dokumentiert
