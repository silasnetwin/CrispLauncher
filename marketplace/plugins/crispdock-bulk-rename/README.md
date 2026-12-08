# Bulk-Umbenennen & Web-Sanitizer (CrispDock)

Benennt abgelegte Dateien in web-freundliche Namen um.

## Was passiert
- Umlaute werden ersetzt (`ä->ae`, `ö->oe`, `ü->ue`, `ß->ss`)
- Leerzeichen werden zu `-`
- Sonderzeichen werden entfernt
- Aktuelles Datum wird als Präfix vorangestellt (`yyyy-MM-dd_`)
- Doppelte Datums-Präfixe werden vermieden
- Namenskollisionen werden mit `_01`, `_02`, ... aufgelöst

## Nutzung
Dateien im CrispDock-Shelf ablegen und das Plugin ausführen.
