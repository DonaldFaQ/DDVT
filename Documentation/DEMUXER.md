# DDVT Demuxer · Portierung vom 15.12.2026

## Bedienung

Eine MKV-, MP4-, M2TS-, HEVC-, H265- oder RPU-BIN-Datei auswählen oder ablegen. Nach der Analyse erscheinen die passenden Optionen und eine Vorschau der Zieldateien. „Extrahieren“ startet die ausgewählten Exporte. „Abbrechen“ beendet laufende Werkzeugprozesse. Bei einer Namenskollision einen anderen Zielordner wählen. Die Originaldatei bleibt unverändert.

## Zuordnung zum Skript

Grundlage ist `Scripts/DDVT_DEMUXER.cmd` mit 1.763 Zeilen. Der ältere Stand unter `dist` verwendete für die Stichprobe eine Sekunde. Die Quellfassung und der gemeinsame Container-Analyzer verwenden ein Bild.

| Abschnitt | Verhalten der WPF-Fassung |
| --- | --- |
| 1–197, 1719–1763 | Dateiauswahl, Drag & Drop, Prüfung der benötigten EXE-Dateien, eindeutiges Arbeitsverzeichnis. Dialoge über ToolMessageDialog in DE/EN. |
| CHECK 198–468, ANALYSESTREAMS 1627–1649 | VideoAnalysisSession nutzt VideoAnalyzer mit RpuSampleAnalyzer und RpuAnalyzer. StreamAnalyzer liefert die absoluten HEVC-Indizes für getrennte BL und EL. Die Dateikennung enthält Pfad, Größe, Schreibzeit und Stichprobenhash. |
| START und STARTRPU 469–536 | Das erkannte Profil bestimmt die Auswahl. Eine BIN läuft über RpuAnalyzer direkt zur Vorschau für XML und JSON. |
| HDR10Plus 537–652 | BL speichern, HDR10+ aus BL entfernen, JSON speichern, Validierung überspringen, RPU mit CM 4.0 oder 2.9 erzeugen. |
| DV8 653–832 | BL und RPU, Profil beibehalten oder 8.1/8.4. Standard ist das Quellprofil, bei HLG 8.1. Die HDR10+-Optionen erscheinen bei entsprechender Quelle. |
| DV7 833–1039 | BL, EL, RPU und gegebenenfalls HDR10+. EL aktiviert zunächst die separate EL-Ausgabe und schaltet die RPU ab. Die RPU kann anschließend wieder zugeschaltet werden. Bei einer reinen EL entfallen die Videospurschalter. |
| DV5 1040–1108 | Feste RPU-Ausgabe mit Profilwahl und Crop. |
| SWITCHES 1109–1139 | 8.1 verwendet Modus 2, aus Profil 5 Modus 3. 8.4 verwendet Modus 4. Crop setzt über `-c` die RPU-Ränder auf null. Die gemeinsame Letterbox-Erkennung ist dafür nicht erforderlich. |
| DEMUX und DEMUX_BLEL 1140–1411 | FFmpeg kopiert den gewählten HEVC-Stream ohne Neukodierung. Bei einer kombinierten Spur trennt dovi_tool BL und EL. Für getrennte Spuren unterstützt der Demuxer auch nicht aufeinanderfolgende Indizes. |
| RPU_DEMUX 1412–1454 | RpuExtractor verarbeitet RAW direkt und Container über die FFmpeg-Pipeline. |
| RPU_EXTRACT 1455–1515 | dovi_meta konvertiert BIN nach XML, dovi_tool exportiert alle RPUs. System.Text.Json formatiert das JSON bildweise. |
| SAVE_HDR10P und CHG_HDR10P 1516–1626 | hdr10plus_tool extrahiert das JSON einmal. dovi_tool generate übernimmt CM-Version sowie Mastering-, MaxCLL- und MaxFALL-Werte aus dem gemeinsamen Ergebnis. |
| LOGFILESTART bis EXIT 1650–1718 | Das DDVT-Sitzungsprotokoll in `logs` erfasst Befehle und Rückgabewerte. Ausgaben werden vor der Freigabe auf Existenz und Größe geprüft. |

## Entscheidungen für den nativen Ablauf

- Die Statusleiste zeigt den Fortschritt **des aktuellen Schritts**. Die Farbgebung bleibt unverändert. Bei direkter HEVC-Eingabe liest DDVT die tatsächlichen Prozentwerte aus der Konsolenausgabe von dovi_tool und hdr10plus_tool über eine unsichtbare Windows-Pseudokonsole. Die ausführbaren Dateien starten direkt ohne Batch und ohne Shell.
- Bei FFmpeg-Pipelines berechnet DDVT den Fortschritt aus dem aktuellen FFmpeg-Frame und der Gesamtframezahl der ausgewählten Videospur. Das Badge zeigt beide Werte. Fehlt die Gesamtzahl, bleibt der Balken animiert und das Badge zeigt nur die laufenden FFmpeg-Werte. Laufzeit und Dateigröße werden nicht zur Schätzung verwendet. Die Formatierung des RPU-JSON meldet die verarbeiteten Bilder. 100 % erscheinen erst nach erfolgreicher Ausgabeprüfung.
- Der Zielordner folgt der aktuellen Quelle, bis ein anderer Ordner manuell ausgewählt wird. Die erneute Auswahl des Quellordners hebt die globale Festlegung auf. Die gemeinsame Einstellung steht in `DDVT-Toolset.settings` unter `OutputFolder`. Die Demuxer-GUI benötigt keine Batch- oder INI-Datei. Temporäre Exporte liegen in einem eigenen Unterordner am Ziel.
- Für Container kommt durchgehend FFmpeg mit expliziter Spurauswahl zum Einsatz. mkvextract, MP4Box, jq, cecho und sfk werden im nativen Demuxer nicht benötigt.
- Das Skript bleibt Referenzmaterial. RPU-BIN wird nach Vorschau und Start exportiert. Bei HDR10+ ist die CM-Auswahl auch mit Dolby Vision verfügbar. Das Abschalten der BL löscht die Option zum Entfernen von HDR10+. Ohne ausgewählte Ausgabe bleibt der Start gesperrt.

## Prüfstand

| Probe | Beobachtung |
| --- | --- |
| P7 MEL mit HDR10+ in MKV | EL mit 15.973.937 Bytes und identischem SHA-256 zur vorhandenen Batch-Referenz. Kombinierter Export von BL, EL, P8.1-RPU, HDR10+-JSON und generierter RPU mit 1.444 Bildern. |
| Dual-Layer-MKV | BL auf Index 0, EL auf Index 9. Profil 7 MEL. BL ohne HDR10+ geprüft. Drei Videospuren werden zurückgewiesen. |
| P5 und P8 | P5 nach P8.1 mit Crop und 1.502 RPU-Bildern. P8 mit Ziel 8.4 und 1.414 Bildern. Erzeugte RPU mit 0,0050/1000 nits und MaxCLL/MaxFALL 366/105. |
| HEVC und BIN | Reine EL, HDR10+ ohne DV, CM 2.9 und 4.0, BIN nach XML und JSON geprüft. |
| MP4 | Kurzer remuxter Ausschnitt mit Dolby Vision und HDR10+ über die WPF-Steuerung exportiert. |
| M2TS mit Profil 7 FEL | Das gekürzte Sample beginnt mit fehlerhaften Bildparametern. MediaInfo meldet 1.439/1.438 Bilder, FFprobe 1.433/1.432 Pakete. FFmpeg liefert ab dem verwendbaren Einstieg 1.423 EL-Bilder. RPU aus der EL und direkter RPU-Export haben identische SHA-256-Werte. Bei abweichenden gemeldeten BL-/EL-Framezahlen warnt die Oberfläche. |
| WPF | DE/EN, Optionen, Vorschau, Zurücksetzen, Abbruch, gemeinsame Analyse und Kollisionsschutz getestet. |

Der bytegenaue Batch-Abgleich bezieht sich auf die P7-MEL-EL-Referenz. Weitere sinnvolle Vergleichsproben sind eine originale HLG-Quelle und eine ungeschnittene Dual-Layer-M2TS.
