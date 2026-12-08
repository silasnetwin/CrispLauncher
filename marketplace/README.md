# CrispSuite Plugin Marketplace

Dieses Verzeichnis ist die **Single Source of Truth** für CrispSuite-Plugins (Manifest + Doku + Paketstruktur).

## Struktur

```text
marketplace/
  index.json                     # Live-Index für CrispLauncher (GitHub Sync)
  schema/plugin.schema.json      # JSON-Schema für plugin.json
  plugins/<plugin-id>/
    plugin.json                  # Manifest (Source of Truth)
    README.md                    # Kurzbeschreibung / Nutzung
    run.ps1 / assets/ (optional) # Zusätzliche Skripte/Assets
docs/
  PLUGIN-GUIDE.md                # Vollständige Anleitung
  plugin-guide.html              # Druckbare Anleitung (als PDF speichern)
```

## Live-GitHub-Sync (CrispLauncher)

CrispLauncher lädt den Marketplace-Katalog live von GitHub:

- Index: `https://raw.githubusercontent.com/silasnetwin/CrispLauncher/main/marketplace/index.json`
- Manifest/Dateien: `https://raw.githubusercontent.com/silasnetwin/CrispLauncher/main/<manifestPath|plugin-files>`

Der Remote-Katalog wird mit dem eingebauten Katalog gemerged. Bei neuerer `version` zeigt CrispLauncher einen **Update**-Button an. Offline nutzt CrispLauncher den letzten Cache (`%AppData%\CrispSuite\marketplace-cache.json`) bzw. den eingebauten Katalog.

## Neues Plugin veröffentlichen (damit es live erscheint)

1. Ordner anlegen: `marketplace/plugins/<plugin-id>/`
2. `plugin.json` (Schema-konform) und `README.md` ablegen.
3. Optional zusätzliche Dateien ablegen (z. B. `run.ps1`, Icons, Assets).
4. Eintrag in `marketplace/index.json` ergänzen:

```json
{
  "id": "my-plugin-id",
  "manifestPath": "marketplace/plugins/my-plugin-id/plugin.json",
  "files": [
    "plugin.json",
    "README.md",
    "run.ps1"
  ]
}
```

5. **Wichtig:** Alle Dateien, die CrispLauncher beim Installieren herunterladen soll, müssen im `files`-Array stehen.
6. `updatedAt` in `marketplace/index.json` aktualisieren.
7. Commit + Push nach `main` – CrispLauncher zeigt das Plugin nach „Aktualisieren“ sofort an (kein App-Update nötig).

## Plugin-Manifest (Pflichtfelder)

```json
{
  "id": "crisprun-example",
  "name": "Example Plugin",
  "targetApp": "CrispRun",
  "version": "1.0.0",
  "author": "silasnetwin",
  "category": "Produktivität",
  "description": "Was macht das Plugin?",
  "entryType": "command",
  "triggerPrefix": "ex",
  "scriptOrPayload": "{\"action\":\"example\"}",
  "enabled": true
}
```

## First-Try-Checkliste (muss grün sein)

1. `plugin.json` ist valides JSON und erfüllt das Schema.
2. `id` ist eindeutig (lowercase, `a-z0-9-_.`).
3. `targetApp` passt wirklich zur implementierten App.
4. Plugin ist in der Ziel-App implementiert (Logik + UI + Settings falls nötig).
5. Plugin ist in `%AppData%\CrispSuite\active-plugins.json` registriert (`enabled: true`).
6. Build/Publish der Ziel-App erfolgreich.
7. Manueller Smoke-Test: Trigger/Action ausführen, Ergebnis prüfen.
8. Manifest in `marketplace/plugins/<id>/plugin.json` abgelegt.
9. Eintrag in `marketplace/index.json` vorhanden (inkl. aller Dateien im `files`-Array).
10. Commit + Push + Release (wenn App-Code geändert wurde).

## Installation (Lokal / CrispLauncher)

- CrispLauncher liest `%AppData%\CrispSuite\active-plugins.json` und die lokale Registry.
- Agenten sollen nach der Implementierung den Plugin-Eintrag in `active-plugins.json` schreiben/aktualisieren.
- CrispLauncher zeigt das Plugin dann als aktiv/installiert an (Sync beim Laden).

## Paketformat (.crispplugin)

Ein `.crispplugin` ist eine ZIP-Datei mit mindestens:

- `plugin.json`
- `README.md` (empfohlen)
