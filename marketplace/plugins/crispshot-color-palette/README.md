# Screenshot-Farbpalette extrahieren (CrispShot)

Extrahiert die 5 dominanten Farben aus einem Screenshot.

## Was passiert
- Screenshot wird auf 100x100 px skaliert (schnell)
- Farben werden pro Kanal in 4-Bit-Buckets quantisiert
- Die 5 häufigsten Farben werden als `#RRGGBB` ausgegeben
- Die Palette wird in die Zwischenablage kopiert

## Nutzung
Im CrispShot-Workflow als Plugin auf einen Screenshot anwenden.
