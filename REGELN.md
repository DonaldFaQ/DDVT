# Verbindliche Arbeitsregeln für DDVT

Diese Datei vor jeder Tätigkeit am Projekt vollständig lesen, auch vor Prüfungen, Builds und Testbuilds. Vor jeder neuen Tätigkeit und vor der Wiederaufnahme nach einer Unterbrechung erneut vollständig lesen. Es gibt kein zeitgesteuertes Wiederlesen. Zusätzlich AGENTS.md beachten.

## UI nur nach Freigabe

- Vor jeder Änderung an der Benutzeroberfläche ausdrücklich nachfragen und
  die Zustimmung abwarten. Die Freigabe muss die konkrete Änderung abdecken.
- Das gilt für Konturen, Rahmen, Positionen, Margins, Paddings, Größen,
  Farben, Icons, Buttons, Sichtbarkeit und Skalierung.
- Keine benachbarten Felder oder globalen Styles eigenmächtig ändern.
- Bei einer Referenz die genannten Werte und Positionen am genannten Feld
  auslesen und nur im freigegebenen Umfang übertragen.
- Abweichungen vorab benennen. Keine zusätzlichen Layoutkorrekturen ohne
  Freigabe vornehmen.
- Bei reinem „comp“ ausschließlich den vorhandenen Stand kompilieren.

## Projekt und Release

- Aktiver Projektordner ist E:\DDVT NEU\DDVT-Toolset.
- Vor dem Überschreiben der Release-EXE prüfen, ob genau diese Datei läuft.
  Die betreffende Instanz regulär schließen, bei Bedarf beenden.
- Nach dem Build den Zielpfad und das Ergebnis prüfen.
- Weitere Projektregeln und Sprachvorgaben stehen in AGENTS.md.
## Layoutreferenz: Hybrid → Metadaten-Quellvideo

Das Feld Hybrid → Metadaten-Quellvideo ist die verbindliche Layoutreferenz für Dateieingabefelder der Verarbeitungsmodule. Als Referenz dienen in MainWindow.xaml HybridSourceHeaderFrameGrid, HybridSource, HybridMetadataReferenceActions, HybridBrowse, HybridBrowseFolder und der zugehörige FileResetButton sowie die SteppedInputOutline mit TargetGrid HybridSourceHeaderFrameGrid.

Bei „Referenzrahmen anwenden“ Position, Größe, Kontur, Margin, Padding und Buttonpositionen aus genau diesem Feld übernehmen. Die obere gemeinsame Quellvideo-Eingabe gehört nicht zur Referenz. Modulspezifische Funktionen und Anzahl der Buttons erhalten. Abweichungen vor einer UI-Änderung benennen und die konkrete Übertragung freigeben lassen. Die Willkommensseite bleibt ausgenommen.

## Prüfsummen

Für Builds und Releases sind keine zusätzlichen SHA-256-Prüfsummen oder Prüfsummendateien erforderlich.
