# DDVT-Toolset – Changelog

Stand 27.12.2026

## L5-Editor
- RPU- und HDR10+-Scene-Cuts lassen sich getrennt auslesen und nach Metadatentyp vergleichen.
- Gekoppelte Monitore berücksichtigen den eingestellten Delay. Messpunkte bleiben für identische Quellen innerhalb der Sitzung erhalten.
- Delay-Berechnung und TXT-Export einschließlich Active Area und IMAX-Hinweisen überarbeitet.
- Kompatible Quellen können samt Active Area und Delay an Hybrid übergeben werden.

## Active Area und Vorschau
- IMAX-Variationen werden berücksichtigt. Erzeugte Bildränder werden gekennzeichnet.
- Monitor 2 skaliert anhand der MediaInfo-Abmessungen ohne eigene Active-Area-Analyse.

## Screenshots
- Screenshot-Verarbeitung beschleunigt und SDR-Tone-Mapping für Dolby Vision Profil 5 optional gemacht.
- Bitraten-Badge zeigt nach Möglichkeit die Bitrate des gewählten Frames.

## Analyse und Werkzeuge
- Stream-Auswahl bei mehreren Videospuren und Frame-Ermittlung verbessert.
- Analysen und Ergebnisse werden bei identischen Quellen wiederverwendet.
- Fortschrittsanzeigen für dovi_tool, FFmpeg und MKV-Werkzeuge überarbeitet.
- Direkte MKV-Verarbeitung für unterstützte dovi_tool-Operationen ergänzt.
- Archiv-Entpackung zentralisiert. 7-Zip hat Vorrang, UnRAR dient als Rückfall.

## Wartung
- Bereinigung temporärer Arbeitsordner verbessert. Bei fehlgeschlagener Bereinigung bleibt die Besitzerkennung für einen späteren Versuch erhalten.

Die Änderungen sind aus den verfügbaren Projektständen zusammengefasst. Nicht alle Funktionen wurden live geprüft.