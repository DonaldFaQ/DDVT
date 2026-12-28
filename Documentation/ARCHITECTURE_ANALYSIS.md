# DDVT-Toolset – Architektur- und Skriptanalyse (Arbeitsstand)

## Zielbild
Die neun bisherigen CMD-Module werden nicht 1:1 als neun unabhängige C#-Implementierungen nachgebaut. Wiederkehrende technische Fähigkeiten werden in `Core` zentralisiert und von den Modulen aufgerufen. Die Moduloberflächen bleiben getrennt, ihre Dienste werden geteilt.

## Verifizierte Überschneidungen in den Originalskripten

| Gemeinsamer Ablauf | Nachweis in Originalskripten | Konsequenz für C# |
|---|---|---|
| Active-Area-Abgleich/-Editor | `DDVT_HYBRID.cmd`: `:AA_AREA` / `:AA_AREA_BASE`; `DDVT_INJECTOR.cmd`: `:AA_AREA` / `:AA_AREA_BASE`; `DDVT_GENERATOR.cmd`: `:AA_AREA` | Ein gemeinsames Active-Area-Modell und ein zentraler Editor/Validator. Die bisherigen Werte LEFT/TOP/RIGHT/BOTTOM und die Unterscheidung zwischen nicht gefundenen Video-Borders und RPU-Borders müssen erhalten bleiben. |
| RPU extrahieren / RPU-Daten bereitstellen | `DDVT_DEMUXER.cmd`: `:RPU_EXTRACT`; `DDVT_FILEINFO.cmd`: `:RPU_EXTRACT`; Hybrid und Injector enthalten RPU-Extraktions-/Verarbeitungsabläufe | Gemeinsamer RPU-Service mit klar getrennten Operationen: RPU aus Videostream extrahieren, RPU-Metadaten exportieren/konvertieren und Analyseergebnis cachen. Diese Operationen dürfen nicht als ein und derselbe Schritt behandelt werden. |
| Stream-Analyse | `:ANALYSESTREAMS` in DEMUXER (Zeilen 1627–1649), FILEINFO (1967–1989) und MEDIAINFO (786–808) ist bytegleich (gleicher SHA-1 des extrahierten Blocks). | Diesen Ablauf einmal nativ implementieren und aus allen drei Modulen aufrufen. Modul-spezifische Validierungen bleiben im jeweiligen Modul. |
| FPS-Änderung | `:FPS_CHANGE` in HYBRID, INJECTOR und GENERATOR | Gemeinsamer FPS-Service mit identischen Parametern/Regeln, nachdem die drei Originalblöcke vollständig abgeglichen wurden. |
| Muxing | `:MUXINCONT` in HYBRID, INJECTOR und GENERATOR; Muxing außerdem in REMOVER und MKVTOMP4 | Gemeinsamer Muxing-Service mit expliziten Profilen/Optionen pro Modul. Kein blindes Vereinheitlichen unterschiedlicher Container-/Track-Szenarien. |
| HDR10+-Extraktion / Bearbeitung | FILEINFO `:HDR10P_EXTRACT`; weitere HDR10+-Abläufe in DEMUXER, HYBRID, INJECTOR, REMOVER und MKVTOMP4 | Gemeinsame HDR10+-Werkzeugadapter und Ergebnisobjekte. Extrahieren, Verzögern, Injizieren und Entfernen bleiben unterschiedliche Operationen. |
| Prozessausführung und Protokollierung | In allen Modulen externe EXE-Aufrufe und Logausgaben | Ein gemeinsamer ProcessRunner mit getrennten stdout/stderr-Ereignissen, Exitcode, Laufzeit, Cancellation und zentralem UI-Statusfeed. |

## Vorläufige Werkzeugzuordnung aus den EXE-Aufrufen

Die folgende Liste wurde aus den direkten EXE-Referenzen der Skripte extrahiert. Sie ist eine Inventarliste, noch keine finale Entscheidung, welche Werkzeuge in jeder Option zwingend erforderlich sind.

- **DEMUXER:** ffmpeg, ffprobe, MP4Box, MediaInfo, dovi_tool, dovi_meta, hdr10plus_tool, jq, MKVToolNix.
- **REMOVER:** MP4Box, MediaInfo, ffmpeg, dovi_tool, hdr10plus_tool, MKVToolNix.
- **MEDIAINFO:** PowerShell, ffmpeg, ffprobe, MediaInfo, dovi_tool, MKVToolNix.
- **MKVTO MP4:** ffmpeg, ffprobe, native C# MP4 frame-rate editor, MP4Box, mp4muxer, MediaInfo, dovi_tool, hdr10plus_tool, MKVToolNix.
- **OPTIONS:** mkvextract und ein LAV Filters Installer-Verweis. Registry-/Shell-Integration wird gemäß Projektentscheidung nicht übernommen.

`cecho_x64.exe` und `sfk.exe` werden nicht als Laufzeitabhängigkeiten übernommen. Ihre reine Konsolenformatierung wird durch WPF ersetzt.

## Wichtige Unterschiede trotz gleicher Funktionsnamen

- `:FPS_CHANGE` ist nicht identisch: HYBRID 39 Zeilen, INJECTOR 70 Zeilen, GENERATOR 28 Zeilen. Die drei Abläufe müssen fachlich verglichen werden, bevor ein gemeinsamer Dienst entworfen wird.
- `:MUXINCONT` ist ebenfalls unterschiedlich: HYBRID 128 Zeilen, INJECTOR 110 Zeilen, GENERATOR 56 Zeilen. Gemeinsame Low-Level-Muxing-Funktionen sind sinnvoll, aber die Modulprofile müssen separat bleiben.
- `:RPU_EXTRACT` unterscheidet sich: DEMUXER exportiert RPU-XML und JSON über `dovi_meta`/`dovi_tool`/`jq`; FILEINFO extrahiert bei Bedarf den RPU-Binärstrom zur weiteren Analyse. Das sind verwandte, aber nicht identische Aufgaben.
- `:AA_AREA` in HYBRID und INJECTOR ist identisch (gleicher SHA-1 des extrahierten Blocks); GENERATOR hat einen abweichenden Editor-/Rücksprungablauf. Ein gemeinsames Active-Area-Datenmodell ist sicher, die UI-Abläufe können unterschiedliche Modul-Policies haben.

## Erste native Implementierungsschritte (13.12.2026)

### Stream-Analyse

`Core/Media/StreamAnalysis.cs` implementiert den gemeinsamen Ablauf aus `:ANALYSESTREAMS`:

- VideoCount wird wie im Batchskript über MediaInfo (`--output=General;VideoCount`) gelesen.
- ffprobe liefert Streamindex, Codecname/-beschreibung und Auflösung als JSON.
- HEVC/H.265-Streams werden betrachtet.
- 3840×2160 wird als BL-Kandidat und 1920×1080 als EL-Kandidat klassifiziert; bei mehreren Treffern gewinnt wie bei den Batchvariablen der letzte Treffer.
- Bei `VideoCount != 1` wird `IsDualLayer` gesetzt.
- `AnalyzeCachedAsync` speichert das Ergebnis unter `Media.Streams`, Schema 1, in der gemeinsamen Datenbank.

Die ursprüngliche Routine sucht in der kompakten ffprobe-Ausgabe nach den benachbarten Feldern `hevc|H.265`, `3840|2160` und `1920|1080`. Die C#-Fassung bildet dieselbe fachliche Erkennung über strukturierte JSON-Felder ab. Das muss mit realen BL/EL-Testdateien verifiziert werden, bevor der alte Ablauf entfernt wird.

### Active Area


Der Active-Area-Editor in HYBRID und INJECTOR ist identisch; GENERATOR besitzt einen abweichenden Editorablauf (eigene Menü-/Rücksprunglogik). Die gemeinsame Engine liefert daher nur Erkennungs- und Vergleichsdaten; Modulentscheidungen wie „leave untouched“, „discard“ und „save“ bleiben getrennt.

### Tool-Auflösung und Prozessausführung

- `Core/Tools/ToolLocator.cs` löst EXE-Dateien aus dem externen `tools`-Verzeichnis auf, bevorzugt den von den Batchdateien erwarteten Pfad direkt unter `tools\` und erlaubt für gebündelte Komponenten Unterordner.
- `cecho_x64.exe` und `sfk.exe` werden explizit ausgeschlossen.
- `Core/Processes/ProcessRunner.cs` startet EXE-Dateien direkt, erfasst stdout und stderr vollständig, liefert Exitcode und Laufzeit und beendet bei Abbruch den gesamten Prozessbaum.
- Das Anwendungsicon `DDVT.ico` ist in der WPF-Projektdatei als `ApplicationIcon` eingetragen.

### Verifizierter Werkzeugabgleich

`TOOL_DEPENDENCY_MANIFEST.json` wurde aus den expliziten `%~dp0tools\...exe`-Variablen der neun Originalskripte erzeugt und gegen die ZIP-Einträge geprüft. Alle dort explizit referenzierten Werkzeuge (außer den bewusst entfernten Konsolenformatierern `cecho_x64.exe` und `sfk.exe`) sind im gelieferten Archiv vorhanden. Dynamisch aufgelöste Programme, Installer, PATH-Abhängigkeiten und optionale Laufzeitkomponenten müssen bei der vollständigen Workflow-Analyse zusätzlich geprüft werden.

## Gemeinsame Analyse-Datenbank

- SQLite-Datei unter `%LOCALAPPDATA%\\DDVT Toolset\\analysis.db`.
- Datensätze werden je Quelldatei und Analyzer geführt.
- Identität: normalisierter vollständiger Pfad, Dateigröße, UTC-Änderungszeit und SHA-256-Stichprobe aus Datei-Anfang/-Ende plus Dateigröße.
- Ergebnisse werden als JSON mit Analyzer- und Schema-Version gespeichert.
- Ein Modul fragt über `SharedAnalysisService.GetOrAnalyzeAsync<T>` ein Ergebnis an. Bei passender Identität und Version wird der Cache verwendet; andernfalls wird neu analysiert und gespeichert.
- Ein Analyzer kann seine Schema-Version erhöhen, wenn sich Bedeutung oder Format seiner Ergebnisse ändert.
- Ändert sich die erkannte Dateiidentität an einem bestehenden Pfad, werden alle alten Analyseergebnisse dieser Datei invalidiert, damit kein Modul veraltete Daten übernimmt.
- Die Datenbank enthält Analyseinformationen, keine Videodaten. Originalmedien werden dadurch nicht verändert.

**Hinweis zur Identität:** Der Stichprobenhash ist eine schnelle Cache-Identität, kein kryptografischer Vollhash der gesamten Videodatei. Für besonders kritische Workflows kann später ein optionaler vollständiger SHA-256-Prüflauf angeboten werden.

## Bereits angelegte technische Grundlage

- `Core/Analysis/AnalysisDatabase.cs`: SQLite-Schema und CRUD für Datei-/Analyseresultate.
- `Core/Analysis/MediaFileIdentityProvider.cs`: Dateiidentität und Stichprobenhash.
- `Core/Analysis/SharedAnalysisService.cs`: Cache-or-Analyze-Orchestrierung.
- `Core/Processes/ProcessRunner.cs`: direkter Start externer Programme über `ProcessStartInfo.ArgumentList`, ohne `cmd.exe` oder Batch-Zwischenschritt; stdout/stderr-Ereignisse, vollständige Ausgabeerfassung, Exitcode, Laufzeit und Abbruchtoken.
- `Core/Tools/ToolLocator.cs`: zentraler EXE-Resolver für den separaten Tools-Ordner.
- `Core/Media/StreamAnalysis.cs`: gemeinsame Streamanalyse für Demuxer, FileInfo und MediaInfo.

## Noch offen / nächste technische Schritte

1. Die vollständigen Blöcke `:ANALYSESTREAMS`, `:RPU_EXTRACT`, `:FPS_CHANGE` und `:MUXINCONT` modulübergreifend zeilenweise vergleichen und Parameterunterschiede dokumentieren.
3. RPU-Exportformate und dovi_tool/dovi_meta-Versionen aus dem Tools-Archiv ermitteln; erst dann konkrete DTOs für RPU-Analyse definieren.
4. Modul-Workflows und Parameter vollständig aus jedem Skript extrahieren, einschließlich Fehlerpfaden und Batch-/Ordnerverarbeitung.
5. Statusfenster an ProcessRunner-Ereignisse anbinden und Modul-Workflows schrittweise implementieren.
6. Build und Funktionstests auf Windows mit .NET 8 durchführen. In dieser Arbeitsumgebung ist derzeit kein `dotnet`-SDK verfügbar; daher ist hier noch kein erfolgreicher Windows-Build bestätigt.

## RPU Core – implementation step

A shared RPU service has now been added:

- `Core/Analysis/RpuExtractor.cs` handles direct elementary-HEVC extraction and container-stream extraction. Container extraction reproduces the source-script pipeline (`ffmpeg -map 0:<stream> -c:v copy -bsf:v hevc_mp4toannexb -f hevc -` into `dovi_tool extract-rpu -o <file> -`) using redirected process streams in C#, not a shell or CMD process.
- Optional dovi_tool conversion mode and crop switch are exposed because the scripts use `-m` for source-profile conversion in Hybrid and `-c` in Demuxer.
- `Core/Analysis/RpuAnalyzer.cs` performs the two recurring source-script information calls (`dovi_tool info -s <RPU>` and `dovi_tool info -i <RPU> -f 01`). It normalizes profile, DM version, frame count, shot count, mastering display, L6 metadata, L2 trims, first-frame Active Area offsets and source-primary index. Full raw summary and first-frame JSON are retained to avoid losing metadata not yet modeled.
- RPU analysis can use the existing SQLite `SharedAnalysisService`; the cache identity is the extracted `.bin` file's identity. A changed RPU file invalidates its cached analysis.
- `ProcessRunner.RunPipelineAsync` now supports direct stdout-to-stdin process pipelines, with output/error capture and cancellation, without invoking `cmd.exe`.

### RPU workflows identified in the original scripts

- Extract RPU from a selected elementary stream (`dovi_tool extract-rpu <stream> -o ...`).
- Extract RPU from a container stream via FFmpeg HEVC bitstream piping and `dovi_tool extract-rpu ... -`.
- Sample extraction of the first second is used as a presence/profile probe in Hybrid, Injector, Generator, Demuxer and FileInfo.
- Analyze summary and first-frame metadata (`info -s`, `info -i/--input ... -f 01/1`).
- Export frame metadata and scene cuts (`export -i ...`, including `-d scenes=...` and `-o ...`).
- Plot L1/L2/L8 metadata at selected target-nits values.
- Edit existing RPU with JSON instructions (`editor -i ... -j ... -o ...`) for crop, delay, scene-cut and custom edits.
- Generate RPU from XML or HDR10+ JSON (`generate --xml ... --rpu-out ...`, `generate -j ... --hdr10plus-json ... -o ...`).
- Inject RPU into BL or EL streams and mux BL+EL (`inject-rpu`, `mux`).

The first two extraction paths and the shared information-analysis path are implemented as core services. Export, plot, editor, generate, inject and mux are documented as separate operation families and remain to be implemented with their original per-module options preserved. No claim is made that RPU module workflows are complete yet.

Validation note: the current execution environment has no .NET SDK or Windows runtime, and no representative extracted RPU sample file was supplied for golden-output comparison. The C# build and exact dovi_tool output parsing therefore still require validation on Windows with the user's tools folder and test media.
