# CrispSuite Plugin Marketplace

Dieses Verzeichnis ist die **Single Source of Truth** für CrispSuite-Plugins (Manifest + Doku + Paketstruktur).

## Struktur

```text
marketplace/
  schema/plugin.schema.json      # JSON-Schema für plugin.json
  plugins/<plugin-id>/
    plugin.json                  # Manifest (Source of Truth)
    README.md                    # Kurzbeschreibung / Nutzung
    icon.png (optional)
    assets/ (optional)
docs/
  PLUGIN-GUIDE.md                # Vollständige Anleitung
  plugin-guide.html              # Druckbare Anleitung (als PDF speichern)
```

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
9. Commit + Push + Release (wenn App-Code geändert wurde).

## Installation (Lokal / CrispLauncher)

- CrispLauncher liest `%AppData%\CrispSuite\active-plugins.json` und die lokale Registry.
- Agenten sollen nach der Implementierung den Plugin-Eintrag in `active-plugins.json` schreiben/aktualisieren.
- CrispLauncher zeigt das Plugin dann als aktiv/installiert an (Sync beim Laden).

## Paketformat (.crispplugin)

Ein `.crispplugin` ist eine ZIP-Datei mit mindestens:

- `plugin.json`
- `README.md` (empfohlen)
