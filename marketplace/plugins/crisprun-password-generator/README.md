# Passwort- & Secret-Generator (CrispRun)

Generiert kryptografisch sichere Secrets direkt in CrispRun.

## Nutzung
- `pw` → erzeugt Secrets mit Standardlänge 20
- `pw 32` → erzeugt Passwörter mit Länge 32 (8–128)

## Ausgabe
- Starkes Passwort (Groß-/Kleinbuchstaben, Zahlen, Sonderzeichen)
- Alphanumerisches Passwort
- 32-Byte API-Key (Base64URL)
- 24-Byte Secret (Hex)
- UUID v4

Das starke Passwort wird zusätzlich in die Zwischenablage kopiert.
