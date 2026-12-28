# DDVT-Toolset – Entwicklungsstand

## Globale UI- und Sprachregeln

- Alle vom Tool selbst angezeigten Hinweise, Warnungen, Fehler und Bestätigungsdialoge verwenden das DDVT-Design und bieten deutsche sowie englische Texte an. Für Dialoge `ToolMessageDialog` oder einen passenden thematischen WPF-Dialog verwenden; keine systemeigenen `MessageBox`-Fenster neu einführen.
- Neue und geänderte Texte in der WPF-Oberfläche mit `T("English text")` abrufen und die deutsche Übersetzung gleichzeitig in `languages/de.localized_text` im passenden Abschnitt pflegen. Die Details stehen in [LANGUAGES.md](LANGUAGES.md).
- Die manuelle Sprachwahl in `DDVT-Toolset.settings` neben der EXE hat Vorrang. Sonst die Windows-Anzeigesprache verwenden, falls das Sprachpaket vorhanden ist. Englisch ist fest eingebaut.
- Die Statusleiste des MediaInfo-Moduls ist der globale Layout-Standard. Weitere Module übernehmen dieses Design und passen nur die benötigten Arbeitsschritte an.
- Alle nativen Module verwenden für den Zielordner `OutputFolderPreference.GetInitialDirectory(sourceFile)`. Nur nach bestätigter manueller Auswahl `RememberSelectedDirectory` für Ordner oder `RememberSelectedPath` für Dateinamen aufrufen. Der globale Schlüssel `OutputFolder` in `DDVT-Toolset.settings` enthält den festen Zielordner. Ein leerer Wert folgt dem Quellordner. Die manuelle Auswahl des aktuellen Quellordners aktiviert dieses Verhalten wieder. Das Öffnen einer Quelldatei oder Abbrechen eines Dialogs ändert die Einstellung nicht.

## Demuxer · 15.12.2026

Der Demuxer arbeitet nativ in WPF. Die Menüpfade, Werkzeugaufrufe und Tests sind in [DEMUXER.md](DEMUXER.md) dokumentiert.

Video-, RPU- und Letterbox-Analyse sind für alle Module gemeinsame Funktionen. Vorliegende Ergebnisse für dieselbe Datei über die gemeinsame Sitzung weiterverwenden. Zusätzliche Analysen nur für tatsächlich benötigte Daten über die zentralen Dienste anfordern. Die Crop-Option des Demuxers benötigt keine Letterbox-Erkennung.

## Frühere Entwicklungsstände

Stand: 13.12.2026

## Ziel der aktuellen Etappe

Die technische Funktionsbasis hat Vorrang. Die endgültige GUI wird erst nach Implementierung und Funktionstests der Module erstellt.

## In diesem Arbeitsschritt umgesetzt

- Gemeinsamer `ProcessRunner` mit direktem EXE-Start, ArgumentList, stdout/stderr-Erfassung, Laufzeit, Exitcode und Prozessbaum-Abbruch.
- `ToolLocator` für den separat updatebaren `tools`-Ordner; `cecho_x64.exe` und `sfk.exe` werden nicht aufgelöst.
- Erste native Umsetzung der gemeinsamen `:ANALYSESTREAMS`-Logik als `StreamAnalyzer`, einschließlich MediaInfo-VideoCount und ffprobe-Streamdaten.
- Streamanalyse kann über `SharedAnalysisService` in SQLite zwischengespeichert werden.
- Anwendungssymbol `DDVT.ico` in der Projektdatei registriert.
- Funktionsinventar und Werkzeugmanifest aus den Originalskripten erzeugt.
- SQLite-Verbindungen erzwingen jetzt Foreign Keys auch außerhalb der Initialisierungsverbindung.
- Dateiidentität wird verworfen, wenn sich die Mediendatei während der Fingerprint-Berechnung ändert.

## Noch nicht fertig

- Die Streamanalyse muss mit echten Single-Layer-, Dual-Layer-, BL-/EL- und Sonderfall-Dateien gegen die Batch-Ausgabe verglichen werden.
- RPU-Analyse, RPU-Export, FPS-Verarbeitung, Muxing, HDR10+-Verarbeitung und die neun Modul-Workflows sind noch nicht vollständig nativ implementiert.
- Die bestehende WPF-Oberfläche ist weiterhin ein früher Scaffold und startet derzeit noch Original-CMD-Dateien. Sie ist nicht die fertige Anwendung und wird erst nach den Funktionsmodulen ersetzt.
- Kein .NET SDK / Windows Buildsystem ist in der aktuellen Arbeitsumgebung vorhanden. Daher wurde kein erfolgreicher C#-Build behauptet oder bestätigt.

## Verbindliche Qualitätsregel

Ein Modul gilt erst als fertig, wenn seine relevanten Optionen, Parameter, Fehlerpfade und Ausgaben aus dem Originalskript nachvollzogen und mit geeigneten Testmedien verglichen wurden. Die Original-CMD-Dateien bleiben bis zur erfolgreichen Verifikation Referenzmaterial.

## RPU core implementation update

Implemented:
- Shared RPU extraction from elementary HEVC files.
- Shared RPU extraction from container streams via FFmpeg-to-dovi_tool stdin/stdout pipeline, implemented directly with Process APIs.
- Optional `dovi_tool -m <mode>` conversion mode and `-c` crop switch.
- Shared RPU summary and first-frame analysis using the exact `info -s` and `info -i ... -f 01` command forms found in the source scripts.
- Typed extraction of Profile, DM version, frame count, shot count, mastering display, L6 metadata, L2 trims, Active Area offsets and source-primary index, while retaining raw source output.
- Optional SQLite cache integration for extracted RPU files.
- Process pipeline output/error handling and cancellation.

Not yet implemented: full per-module export, plot, editor, generate, inject-rpu and mux workflows. These are separately documented in ARCHITECTURE_ANALYSIS.md.

Build/test status: not compiled in this environment because `dotnet`, `csc`, `msbuild` and Mono are unavailable. dovi_tool output parsing has not yet been compared against an actual RPU fixture.


## Native RPU Editor UI integration (2026-12-13)

- The Injector module now exposes a native WPF RPU editor instead of launching its batch file.
- Operations wired to `Core/Analysis/RpuEditor`: active-area crop, frame delay, scene-cut correction, Level 6 metadata, and custom editor JSON.
- `dovi_tool.exe` is resolved from the independent `tools` directory and started directly through `ProcessRunner`; no `cmd.exe` or batch file is used by this RPU editor path.
- Input/output validation and separate output path are enforced by the core service.
- The other modules still use the legacy script launcher at this stage. Full batch independence has NOT yet been achieved.
- Windows compilation and processing against real RPU samples remain unverified in this environment.


## RPU-Fortschrittsanzeige

- Native WPF-Fortschrittsanzeige im RPU-Editor ergänzt.
- `ProcessRunner.OutputReceived` wird während FFmpeg-/dovi_tool-Ausführung ausgewertet.
- Explizite Prozentwerte sowie Frame-Zähler (`aktuell/gesamt`) werden in einen determinierten Balken umgerechnet.
- Wenn die jeweilige dovi_tool-Version keine maschinenlesbaren Fortschrittswerte ausgibt, bleibt ein animierter, indeterminierter Balken sichtbar und die letzte Statuszeile wird angezeigt.
- Kein künstlicher prozentualer Fortschritt wird behauptet. Windows-Build und Test mit der tatsächlich verwendeten dovi_tool-Version stehen noch aus.

## Injector – native C# workflow (initial port)
- The Injector UI now takes the target MKV/MP4 as the video input and separate optional RPU BIN / HDR10+ JSON inputs.
- Active Area and frame delay are applied to the supplied RPU before `dovi_tool inject-rpu`.
- Positive delay duplicates the initial RPU frames and applies the legacy scene-cut correction; negative delay removes the corresponding leading range. HDR10+ JSON delay uses the matching `hdr10plus_tool editor` JSON schema.
- HDR10+ SEI is injected with `hdr10plus_tool inject` after the RPU injection stage.
- The resulting HEVC stream is remuxed into the original MKV/MP4 container using mkvmerge or MP4Box.
- Original source remains untouched. Tools remain external in `tools/`; this workflow invokes executables directly from C#.
- This is an initial vertical-slice port. Validate with representative single-layer Profile 5/7/8 files, files with multiple video tracks, MKV/MP4 audio/subtitle combinations, and HDR10+ only / RPU only / combined inputs before treating it as production-complete. Dual-layer EL/XML injection and advanced legacy options are not yet covered by this native workflow.


## Injector / CHECK / Build update (2026-12-13)

- Build.cmd publishes directly to `bin\Release\net8.0-windows\win-x64` and copies the external `tools` directory beside the EXE (rather than into a `publish` subdirectory).
- Injector RPU BIN and HDR10+ JSON fields support drag-and-drop.
- Default output is created in the source video's directory. Suffixes: `[RPU injected]`, `[HDR10+ injected]`, and `[RPU_HDR10+] injected`; a manually edited output path is preserved.
- Analysis currently reads the first video stream and is not yet connected as a mandatory preflight stage to every processing module. Dual-layer handling and Windows/media fixture validation remain outstanding.
- Environment used for this update has no .NET SDK/compiler; only XAML XML/event-handler checks and archive integrity checks can be performed here.


## Analyse-Modul – Korrektur MediaInfo-Ausgabe
- Ursache der wörtlich angezeigten Feldnamen: Die C#-Aufrufe übergaben `VideoCount`, `Width` usw. ohne MediaInfo-Formatplatzhalter.
- Korrektur: `--output=General;%VideoCount%` und `--output=Video;%Field%` gemäß der originalen `DDVT_INJECTOR.cmd`-Routine `:CHECK`.
- Kombinierte Codec-Ausgabe verwendet nun die einzelnen MediaInfo-Platzhalter `%Format%-%BitDepth%Bit-%ColorSpace%-%ChromaSubsampling%`.
- Dolby-Vision-Profilparser erkennt nun u. a. `dvhe.08.06` und `dvh1.08.06`; `dvhe.05` wird als IPT-PQ-C2 eingeordnet.
- Noch erforderlich: Windows-Test mit derselben HDR10.mkv-Datei und Kontrolle der tatsächlichen MediaInfo-/dovi_tool-Ausgaben.

## Analyse-Modul – Active Area und Erkennungsstatus
- Die Profil-Erkennungsregex wurde korrigiert, damit `dvhe.08.06` / `dvh1.08.06` tatsächlich als Dolby Vision Profile 8 erkannt werden.
- Nach einer Analyse zeigt die globale Statusleiste auffällig `ERKANNT: HDR10+ | Dolby Vision Profile X` oder eine deutliche Nicht-erkannt-Meldung.



- RPU-Sample-Extraktion in `Core/Analysis/RpuSampleAnalyzer.cs` ausgelagert.
- Extraktion erfolgt dateibasiert über FFmpeg-HEVC-Sample und `dovi_tool extract-rpu`; zuerst eine Sekunde, bei Bedarf vollständiger Stream.
- RPU-Metadaten werden anschließend zentral über `RpuAnalyzer` gelesen.
- JSON-Ausgabe von `dovi_tool info -i` wird aus stdout oder stderr übernommen und als JSON-Payload isoliert.
- `Crop.txt` wird wie im Originalskript ausgewertet, sofern die Datei erzeugt wurde; der Exit-Code allein verwirft die Logdatei nicht.
- Bei Parse-/Extraktionsproblemen werden aussagekräftigere Diagnosemeldungen ausgegeben.

## Analyse-Modul – HDR10+-Profil und RPU-Level (2026-12-13)
- Die Ergebniszeile `HDR Format` wurde aus der sichtbaren Analyseausgabe entfernt; `Erkanntes Format` ist die maßgebliche Formatzeile.
- HDR10+ wird anhand von MediaInfo `HDR_Format_Profile` nach Möglichkeit als `HDR10+ Profile A` oder `HDR10+ Profile B (SMPTE ST 2094 App 4)` ausgegeben. Wenn MediaInfo keinen Buchstaben liefert, bleibt die App-Angabe ohne erfundenes A/B erhalten.
- Ein realer Windows-Build und Abgleich mit den konkreten MediaInfo-/dovi_tool-Ausgaben stehen noch aus.

## Analyse-Modul – kombinierte HDR/Dolby-Vision-Erkennung und Reset (13.12.2026)
- `Erkanntes Format` kombiniert nun HDR-Basisformat und Dolby Vision, wenn beides erkannt wird (z. B. `HDR10 & Dolby Vision` oder `HDR10+ Profile B (SMPTE ST 2094 App 4) & Dolby Vision`).
- Dolby Vision Profile 5 wird ausdrücklich nicht mit einem HDR-Basisformat kombiniert.
- `Zurücksetzen` leert im Analyse-Modul Dateipfad, Ergebnistext, Erkennungsstatus, Active-Area-Anzeige/Warnung und Status-/Fortschrittsanzeige.
- Prüfung: XAML-XML und ZIP-Integrität; kein .NET-Compiler in dieser Umgebung, daher Windows-Build und Prüfung mit echten RPU-/Videodateien ausstehend.

## RPU summary display update
- The standalone `RPU Level` and `RPU Source Primaries` rows have been removed.
- RPU summary information is read from `dovi_tool info -s RPU.bin`: Profile, DM version, scene/shot count, mastering display, content light level (L1), L5 offsets, L6 metadata and L2 trims.
- `RPU Frames` continues to use the complete video's MediaInfo frame count, not the extracted sample's frame count.
- Scene/shot count is explicitly labelled as sample-derived because the Analyzer currently extracts a short RPU sample.
- The bottom status area was reduced from 208 px to 198 px.

## Build packaging correction (2026-12-14)
- `Build.cmd` now copies the original CMD and INI files from `Scripts` into the output root next to the executable. The WPF launcher resolves scripts from `AppContext.BaseDirectory`, so omitting those files made every legacy module fail with "Script not found" after publishing.
- The German README now documents the actual `dist` output and distinguishes the native Injector/MediaInfo paths from modules still backed by CMD scripts.
- At the time of this update no .NET SDK was available; the current .NET 11 build result is documented below.

## MediaInfo status footer redesign (2026-12-14)
- The footer now presents Video, RPU and Active Area as three visual stages, with a concise current status and a progress indicator.
- The Active Area diagram and mismatch notice were moved into the MediaInfo result panel so they no longer compete with progress information.
- The 10 crop samples display their real count; video and RPU phases use an indeterminate bar when no reliable percentage is available.
- Build succeeded with .NET SDK 11.0.101. The updated UI was run against `P7_HDR10+_MEL.mkv`; the stages completed and cropdetect reached 10/10. No source media was changed.
- Refinement: the MediaInfo footer minimum height was increased to 142 px, with more padding and larger phase chips for a roomier layout. The other views retain their compact footer.
- After all stages complete, the footer now retains a concise Letterbox summary (detected top/bottom offsets or no bars), plus an RPU mismatch note when applicable. Verified on `P7_HDR10+_MEL.mkv`; the footer showed 276 px top and bottom.
