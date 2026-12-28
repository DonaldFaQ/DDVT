# Vor jeder Tätigkeit zuerst REGELN.md lesen

Vor jeder Prüfung, Änderung oder Build-Aktion REGELN.md vollständig lesen und befolgen.

# Gestaltung und Sprache für alle DDVT-Module

Globale Abstandsregel für Bedienflächen: Buttons erhalten rundum 5 WPF-DIPs Margin, Rahmen rundum 5 WPF-DIPs Padding. Dadurch liegen benachbarte Elemente bei jeweils 5 DIPs Abstand insgesamt 10 DIPs auseinander. Dekorative Template-Elemente und bewusst abweichende Speziallayouts separat behandeln.

Bei zusammengehörigen YES/NO-Optionen und Mehrfachauswahlen einen gemeinsamen DDVT-Wippschalter verwenden. Eingabemasken des jeweiligen Moduls bleiben auch vor der Quellvideoanalyse sichtbar. Optionen und zugehörige Dropdowns erst anzeigen, wenn die jeweils erforderliche Eingabe vorliegt oder der zugehörige Schalter aktiviert ist. Größe und Abstände am Demuxer orientieren.

## Sprachregel

Neue oder geänderte Anwendungstexte einschließlich Statusmeldungen, Warnungen und Fehlern mit englischem Originaltext über `T(...)` ausgeben. Im selben Schritt die deutsche Übersetzung in `languages/de.localized_text` ausschließlich unter `Strings` pflegen. Den englischen Schlüssel einschließlich Platzhaltern exakt übernehmen und pro Datei nur einmal führen. Beim Release das deutsche Paket neben der EXE in `dist/languages` mit aktualisieren. Siehe [Sprachpakete](Documentation/LANGUAGES.md).

Die beiden Dateien `languages/de.localized_text` und `languages/de.png` gehören dauerhaft zum Quellprojekt und ins Quellarchiv. `Build.cmd` muss bei jedem Build beide Dateien aus dem Projekt nach `dist/languages` kopieren und prüfen. Weitere installierte Sprachpakete und die manuelle Sprachwahl bleiben erhalten.

Inline-Warnhinweise im Tool verwenden das orangefarbene Warndreieck `⚠` vor dem Text, wie im MediaInfo-Modul. Diese Schreibweise gilt für alle Module und neue Warnhinweise; den Warntext zweisprachig über `T(...)` und `languages/de.localized_text` pflegen.

Vor jedem neuen oder geänderten T(...)-Text projektweit in languages/de.localized_text nach dem exakten englischen Schlüssel und passenden vorhandenen Texten suchen. Vorhandene Schlüssel wiederverwenden, bei variablen Namen bestehende Platzhalter nutzen. Übersetzungen nur einmal pro Sprachdatei führen. Unterschiede in Großschreibung, Satzzeichen oder Symbolen nur zusammenführen, wenn die Darstellung und Bedeutung gleich bleiben.

## Dateieingaben

Für alle Module neben der Dateiauswahl den gemeinsamen `FileResetButton` mit `DdvtFileResetButton` verwenden. Der Papierkorb bricht laufende Analysen sofort ab, lässt deren temporäre Dateien beim Aufräumen löschen, setzt den Status zurück und leert ausschließlich das zugehörige Feld. Laufende Exporte bleiben geschützt. Auswahlbutton und Papierkorb bleiben unabhängig von der Höhe des Analysebereichs oben ausgerichtet.

## Speicher und Abbruch

Vor Operationen den freien Speicher für Temp und Ausgabe prüfen. Videostreamgrößen aus MediaInfo verwenden, bei fehlenden Werten die Dateigröße als Schätzung nutzen. Für Temp mindestens 110 % der Videostreamgröße reservieren und gemeinsame Volumes zusammenrechnen. Warnungen im DDVT-Stil mit OK anzeigen. Laufende Operationen erhalten einen roten Abbruchbutton in der Statusleiste. Video-, RPU- und Letterbox-Analysen erhalten keinen Abbruchbutton.

## Globale Analysewarteschlange

Automatische Quellenanalysen modulübergreifend parallel ausführen. Neue Quellen und Modulwechsel unterbrechen laufende Analysen nicht. Expliziter Papierkorb-Abbruch bleibt möglich. Ergebnisse nur auf passende aktuelle Eingaben anwenden. Die Statusleiste zeigt die Analyse des Quellvideos. Metadatenanalysen aktualisieren ihre eigenen Ergebnisfelder.

## Container-Extraktion

Vollständige Streams aus MKV mit mkvextract und aus MP4 mit MP4Box extrahieren. FFmpeg-Tunneling direkt in ein nachgelagertes Tool bleibt zulässig. FFmpeg darf weiterhin für Analyse und Bearbeitung bereits extrahierter Streams genutzt werden.

## Temporäre Dateien

Temporäre Arbeitsordner und Dateien global mit GUID eindeutig benennen. Arbeitsordner atomar reservieren und nur eigene oder nachweislich verwaiste Ordner aufräumen. Bei parallelen Instanzen dürfen keine temporären Dateien überschrieben werden.

## Demuxer: Base Layer und RPU

Sind BL und RPU ausgewählt, den vollständigen Videostream zuerst einmal demuxen und für RPU-Extraktion und BL-Verarbeitung wiederverwenden. Bei getrennten BL-/EL-Streams die RPU aus dem EL lesen und beide extrahierten Streams wiederverwenden. MKV über mkvextract, MP4 über MP4Box, übrige Container bei Bedarf über FFmpeg.

## Startseite und Quellvideo

Die Startseite zeigt das gemeinsame Quellvideo-Feld über den Modulkacheln und keinen Statusfooter. Ein gewähltes Quellvideo beim Modulwechsel und bei Sprachwechseln beibehalten. Änderungen am Quellvideo gelten modulübergreifend.

Bei gemeinsam ausgewähltem BL, EL und RPU zuerst die Layer fertig extrahieren und die RPU anschließend aus der erzeugten EL-Datei lesen.

## Session-Log und Optionen

Alle Module verwenden das gemeinsame Session-Log. Schalter und Dropdowns erhalten kurze, über T(...) übersetzbare Tooltips. Deutsche Texte in languages/de.localized_text pflegen.

## Analyseanzeige
Eine einzelne laufende Dateianalyse ohne Tabs im Statusfeld anzeigen. Die Schritte an die jeweilige Analyse anpassen. Bei mehreren parallelen Dateianalysen Tabs anzeigen und im Statusfeld bevorzugt die Quellvideoanalyse darstellen. Nach Abschluss die temporäre Fortschrittsanzeige bereinigen.


## Standard-Badge
Das Status-Badge zeigt global im Ruhezustand standardmäßig „Bereit“ über T("● Ready"). Laufende Vorgänge und Fehler behalten ihre spezifischen Meldungen.


## Manuelle Active Area
Die Eingabefelder für „Active Area manuell einstellen“ verwenden in allen Modulen den DDVT-Hintergrund. Ausgangswerte sind 0. Nach der Analyse werden die ermittelten Werte übernommen. Übereinstimmungen sind grün, Abweichungen orange mit Warndreieck und übersetztem Hinweis. Die Letterbox-Grafik behält ihr ursprüngliches Layout.
Während der Letterbox-Analyse bleibt das Badge auf dem übersetzten Analysetext. Zahlenfortschritt wird im Fortschrittsbalken angezeigt.
## Analyse-Tabs
Bei parallelen Analysen zeigen Tabs nur Dateinamen. Die Auswahl steuert die einzige Progressbar im gemeinsamen Statusfeld. Fertige Tabs werden geschlossen und die nächste laufende Analyse ausgewählt.

## Letterbox-Messung
Container verwenden 60 Messpunkte mit bis zu 20 parallelen FFmpeg-Prozessen. RAW verwendet einen gemeinsamen Durchlauf mit 10 Messpunkten. Gegenüberliegende Balken dürfen höchstens 3 % voneinander abweichen.
Die Letterbox-Logdatei enthält je Messpunkt die Paarschlüssel Links/Rechts und Oben/Unten, ihre prozentuale Abweichung, das Prüfergebnis und die Toleranz.

Die Paarprüfung wird als kompakter Logblock mit einer Zeile pro Messpunkt protokolliert.

Active-Area-Werte benötigen mindestens drei identische Messungen. Die ausgewählten Gegenpaare müssen weiterhin die 3-%-Toleranz erfüllen. Ohne ausreichende Messungen wird das Paar als N/A protokolliert und die Analyse als nicht bestätigt beendet.

IMAX-Warnung bei mindestens zwei unterschiedlichen bestätigten Paaren auf derselben Achse (Links/Rechts oder Oben/Unten). Jedes Paar muss mindestens 3x identisch vorkommen und die 3-%-Toleranz erfüllen. 0/0 kann als Vollbild-Paar mitgezählt werden.

Bei manueller Active Area wird nur das jeweils abweichende oder ungültige Eingabefeld orange. Die gemeinsame Letterbox-Grafik zeigt bei Abweichungen Orange und einen übersetzten Warnhinweis. Dies gilt für alle Module.
Die Pixelbeschriftungen der Letterbox-Grafik werden einzeln verglichen. Abweichende Werte sind orange, übereinstimmende grün.
Die Letterbox-Grafik zeigt immer die gemessenen Videowerte. Manuelle Eingaben steuern ausschließlich Warnzustand und Einzelfarben der Pixelangaben.

## Gemeinsame Active Area
Gemessene Active-Area-Ergebnisse werden je unveränderter Quelldatei global wiederverwendet und in MediaInfo angezeigt. Manuelle Eingaben bleiben im jeweiligen Editor und verändern den gemeinsamen Analyse-Cache nicht.

Hybrid-Optionen nach Video, Dolby Vision, HDR10+ und Ausgabe gruppieren. Gemeinsamen DDVT-Gruppentitel und Wippschalterstil verwenden.

## Active-Area-Voreinstellung
Global nach Analyse voreinstellen. Identische Video- und RPU-Werte schalten den Wippschalter aus. Bei abweichenden Werten mit Videorändern erkannte Videoränder auswählen. Ohne Videoränder manuelle Eingabe mit vier Nullen aktivieren. Manuelle Änderungen anschließend erhalten.


## Metadatendateien

Dolby-Vision-Eingaben auf .bin, .hevc, .h265 und .xml begrenzen. HDR10+- und Custom-JSON-Eingaben projektweit auf .json begrenzen. Dateiauswahl entsprechend filtern und Drag-and-drop sowie Verarbeitung prüfen.

## Numerische Eingaben

Frame-Delay-Eingabefelder aller Module mit dem gemeinsamen dunklen Stil DdvtNumericInput gestalten. Bei weiteren numerischen Eingaben diesen Stil wiederverwenden.
Mastering-Display-Primärfarben werden in Standardtextfarbe dargestellt, ohne Warnsymbol oder Hervorhebung.

MediaInfo zeigt vorhandene Kapitel als Zeit-/Titelliste. Ohne Kapitel wird der Block ausgeblendet.

Kapitel in MediaInfo mit Sprachmarkern anzeigen. Mehrere Sprachfassungen desselben Kapitels nebeneinander ausgeben. Matroska-Kapitel mit mkvextract vollständig lesen.
Die gemeinsame Letterbox-Grafik zeigt eine 16:9-Illustration mit den vorhandenen Rand- und Warnfarben. Die Illustration wird als WPF-Ressource eingebettet.

## Globale Statusbox

Für alle Module und künftigen Projektchats gilt die feste Höhe von 150 px. Die Statusbox darf nicht scrollbar sein. Im Infomodus nur relevante Inhalte anzeigen. Überschreiten Inhalte den verfügbaren Platz, einen orangefarbenen, zweisprachigen Warnhinweis mit Warndreieck anzeigen. Die Darstellung anschließend kompakter formatieren. Laufende Operationen behalten ihre benötigten Anzeigen.
## SceneCut-Analyse
Zuerst die RPU-Szenenwechsel exportieren oder die HDR10+-Szenenwechsel einlesen. Den ersten und letzten Referenz-Cut überspringen, dann jeweils bis zu fünf nutzbare Szenenwechsel vorne und hinten auswählen. Mindestens zwei pro Seite sind erforderlich. Die Umgebung dieser Cuts mit maximal zwei parallelen FFmpeg-Prüfungen untersuchen. Den Suchradius bei Bedarf in 100-Frame-Schritten bis zur eingestellten Grenze erweitern. Die Delay- und Übereinstimmungsprüfung für beide Seiten getrennt durchführen. Ohne ausreichende oder eindeutige Szenenwechsel keinen konstanten Delay ausgeben.
## MediaInfo als Standard für alle Statusboxen
Die MediaInfo-Statusbox ist die globale Referenz für Ausrichtung, Abstände, Schriftgrößen, Farben, Badges, Fortschritt, Warnhinweise und DE/EN-Übersetzungen. Alle Module verwenden den gemeinsamen Footer und ihre übersetzten Modulüberschriften. Im Infomodus nur relevante Inhalte anzeigen. Die Höhe bleibt fest bei 150 px, ohne Scrollen oder automatisches Erweitern. Bei Platzmangel erscheint der gemeinsame übersetzte Warnhinweis.
Die Kopfzeile mit Badge, die zweite Statuszeile und der Fortschrittsbalken werden global gleichmäßig über die Höhe der Statusbox verteilt. Alle drei Zeilen vertikal zentrieren.
## Kompakte MediaInfo-Ansicht
Der MediaInfo-Ansichtsbutton verkleinert das Hauptfenster auf den scrollbaren Bericht. Derselbe Button stellt beim erneuten Klick die vorherige Fenstergröße und Ansicht wieder her.
In der kompakten MediaInfo-Ansicht steht der blaue MediaInfo-Titel links auf Höhe des Umschaltbuttons. Die kompakte Höhe beträgt 1000 px. Der Rückweg stellt die zuletzt gespeicherte Größe der Vollansicht wieder her.
## Start und Kommandozeile
Die Startseite heißt übersetzt Willkommen. Der Projektlink steht unten links in der Navigation. `/?` zeigt die verfügbaren Kommandozeilenoptionen mit übersetzten Erklärungen. `-mediainfo` öffnet die kompakte MediaInfo-Ansicht und übernimmt eine optional angegebene Quelldatei.
## Scrollleisten
Alle Scrollleisten verwenden das gemeinsame glänzende DDVT-Design nach Windows-7-Vorbild. MediaInfo-Berichte bleiben in der Vollansicht und kompakten Ansicht ohne automatischen Zeilenumbruch. Lange Zeilen sind horizontal scrollbar.
## Dunkle Scrollleisten und SceneCut-Fortschritt
Scrollleisten verwenden das extra dunkle DDVT-Glasdesign mit dunklem Petrol und dezenter Glanzkante. FFmpeg-SceneCut-Schritte zeigen messbaren Fortschritt im Fortschrittsbalken. Container-Endbereiche möglichst per Seek prüfen, bei Bedarf auf den gezählten Durchlauf zurückfallen.
## Erkennungs-Badges
Grüne erkannte Werte in den Modul-Zusammenfassungen verwenden gemeinsame DDVT-Badges. Vorhandene Bedeutungsfarben bleiben erhalten, insbesondere orange Warnungen und die Standardfarbe der Mastering-Primärfarben.
## Standard für Dateiauswahl
Für Ausgabeziele den gemeinsamen DDVT-Speicherdialog wie beim HDR-Plot verwenden. Dateiname, Erweiterung und Filter passend zur Operation setzen. Den gemerkten Ausgabeordner und die gemeinsame Überschreibprüfung nutzen. Laufende SceneCut-Exporte zeigen messbaren FFmpeg-Fortschritt und während weiterer Schritte einen animierten Balken.

## Abstände der Dateifelder

Zwischen Dateirahmen und nächster Feldbeschriftung sowie zwischen Feldbeschriftung und Eingabefeld 10 WPF-DIPs Abstand verwenden. Zusätzliche Außenabstände an den umgebenden Grids vermeiden. Analysezeilen innerhalb der Rahmen behalten ihre eigene Formatierung.

## Button-Abstände

Für Aktionsbuttons und Dateiauswahlbuttons modulübergreifend 10 WPF-DIPs Abstand verwenden. Bei umbrechenden Button-Gruppen auch den Zeilenabstand auf 10 setzen.

## DDVT-Release und laufende EXE

Vor dem Überschreiben einer DDVT-Toolset.exe prüfen, ob genau die zu ersetzende EXE läuft. Die Instanz zuerst regulär schließen, bei Bedarf beenden. Danach kompilieren, die EXE speichern und den Zielpfad prüfen.

## Verbindlicher Projektpfad
Alle DDVT-Module aus E:\DDVT NEU\DDVT-Toolset bearbeiten und bauen. Release-Ziel ist E:\DDVT NEU\DDVT-Toolset\dist\DDVT-Toolset.exe. Quellcode-ZIP unter E:\DDVT NEU ablegen.

## DDVT-Plot-Header
Bei Plot-Design DDVT den Dolby-Vision-Header nativ in C# mit WPF rendern. Dateiname und Plot-Titel mittig, RPU-Profil, DM-Version, Frames, SceneCuts, L1, L2, L5, L6 und L9 links in getrennten Zeilen. Standard-Plot-Titel ebenfalls nativ rendern. ImageMagick für diese Header nicht verwenden.

## Globale Videoeingaberegel

Quellvideos zuerst gegen die Formatliste des Moduls und anschließend mit der gemeinsamen Videoanalyse prüfen. Bei unzulässigen Formaten oder fehlendem Videostream den eingegebenen Pfad im Feld behalten, den passenden Warnhinweis anzeigen und die Ausführung sperren. Dies gilt für Auswahl, Drag-and-drop, Texteingabe und wiederhergestellte Eingaben. Nur der explizite Papierkorb leert das Feld.

Erkennt DDVT das Video, lehnt aber das Modul dessen Format oder Eigenschaften ab, bleibt der Pfad erhalten. Den modulspezifischen Hinweis im Eingabefeld anzeigen und die Ausführung sperren. Fehlende Tools und Analysefehler allein gelten als kein Nachweis einer ungültigen Datei. Andere Eingaben und laufende Analysen bleiben unberührt.

## Globale RPU-Anzeige

Ohne erkannte RPU bleibt das RPU-Badge neutral und erhält keinen Haken. Orange nur bei erkannter, nicht lesbarer RPU anzeigen. Erfolgreich gelesene RPU erhält einen grünen Haken. Gilt für alle Module und die kompakte Ansicht.

## Globale Ausgabefelder
Bei möglichen mehreren Ausgabedateien DdvtOutputListFrame und DdvtOutputPathFrame verwenden. Zielpfad 40 px hoch, cyan und abgerundet anzeigen. Ausgabedateien untereinander im selben Rahmen darstellen. Zielauswahl rechts mit 10 px Abstand ausrichten.


## Vorschau-Builds ohne Toolabfrage
Für Screenshots und Layoutvorschauen die Start-Toolprüfung und die modulbezogene Toolprüfung im temporären Vorschau-Build überspringen. Das gewünschte Modul direkt öffnen. Im regulären Release bleiben beide Prüfungen aktiv. Temporäre Vorschau-Hooks vor dem Release entfernen.

## Plot-Texte

Alle Beschriftungen in exportierten Plots sind festes Englisch und werden über PlotText oder feste Literale ausgegeben. Keine Plot-Beschriftungen über T(...) übersetzen oder in Sprachpaketen pflegen. Bedienoberfläche, Tooltips und Fehlermeldungen bleiben übersetzbar.

## Globale Eingabewarnungen

Für unzulässige Eingabeformate projektweit den gemeinsamen Schlüssel
T("Please select a supported input ({0}).") verwenden. Im Platzhalter die
für das Feld erlaubten Formate angeben. Die deutsche Übersetzung einmal
unter Strings in languages/de.localized_text pflegen. Warnungen direkt
am betroffenen Eingabefeld mit dem gemeinsamen Warndreieck anzeigen.

Ungültige Videodateien ohne erkennbaren Videostream verwenden weiterhin
den globalen Hinweis „This file is not supported by DDVT and is not a valid video file.“
und bleiben im betroffenen Feld sichtbar. Modulgrenzen lassen die Eingabe ebenfalls bestehen und sperren die Ausführung. Für andere
Anforderungen wie PQ oder Profilkompatibilität vorhandene spezifische
Warntexte wiederverwenden.

## Erlaubte Eingabeformate

- Hybrid: Quellvideo und Metadaten-Quellvideo MKV / MP4.
- Demuxer: MKV / MP4 / M2TS / HEVC / H265 / BIN.
- Injector: Quellvideo MKV / MP4 / HEVC / H265, Dolby Vision BIN / HEVC / H265 / XML, HDR10+ JSON und Custom JSON ausschließlich JSON.
- SEI Generator: MKV / MP4 / HEVC / H265 für RPU und HDR10+.
- Remover: MKV / MP4 / HEVC / H265.
- MKV to MP4: MKV.
- MediaInfo: alle durch die Videoanalyse lesbaren Formate.

Bei falscher Eingabe den Pfad behalten, am Feld warnen und Start sperren. Auswahl, Drag-and-drop und Texteingabe gleich behandeln.

## Globale Abschlussanzeige
Eine Abschlussanzeige je Modul bis zur ersten sichtbaren Darstellung vormerken. Modulwechsel und Abschluss im Hintergrund dürfen ungesehene Anzeigen nicht löschen. Erst nach sichtbarer Darstellung darf sie beim nächsten Wechsel oder Zurücksetzen verschwinden.

## Demuxer: direkte dovi_tool-Verarbeitung
Unterstützte direkte MKV-Aufrufe von dovi_tool auch bei aktiviertem FFmpeg-Force bevorzugen. Bei nicht unterstützten Eingaben oder nicht eindeutig auswählbaren Spuren den bisherigen Extraktionsweg verwenden. Fortschritt aus der Toolausgabe erfassen, sofern verfügbar.

## Demuxer-Schalter
Schalter ändern keine anderen Benutzerauswahlen automatisch. Untergeordnete Eingaben werden nur bei erfüllten fachlichen Voraussetzungen angewendet und angezeigt. Gespeicherte Schalterzustände beim Ausblenden erhalten.

## Logdateien und Plot-Texte ausschließlich Englisch
Alle Protokolldateien, maschinenlesbaren Logdaten und Texte in exportierten Plots verwenden projektweit ausschließlich fest codierte englische Meldungen. Plot-Texte mit PlotText.Format und invariantem Zahlenformat ausgeben. In Log-Schreibstellen kein T(...) und keine Sprachpakete verwenden. Log-spezifische Übersetzungsschlüssel aus den Sprachdateien entfernen, sofern sie nicht von der Oberfläche benötigt werden. Die Benutzeroberfläche bleibt übersetzbar.

## Ausnahme: MP4-Audiowarnungen
Im Modul MKV to MP4 bleiben das kleine Badge „Audio conversion required“ bei Einzeldateien und der ausführliche Hinweis „Selected files contain audio codecs unsupported by MP4. Audio conversion to a compatible codec is recommended.“ als zwei eigenständige Anzeigen erhalten. Sie beschreiben denselben Audiocodec-Zustand in unterschiedlicher Detailtiefe und dürfen bei einer Warntext-Bereinigung nicht zusammengeführt oder entfernt werden.


## Schneller Modus und Container-Extraktion

Bei eingeschaltetem schnellem Modus gemeinsam benötigte Videostreams nach Möglichkeit einmal nativ extrahieren und für RPU, HDR10+ und Layer-Ausgaben wiederverwenden. Bei ausgeschaltetem Modus direkte Zugriffe und kurzlebige Einzelstreams bevorzugen, um temporären Speicher zu sparen.

Für BL- und EL-Extraktion in beiden Modi nach Möglichkeit dovi_tool, mkvextract oder MP4Box verwenden. FFmpeg zum Demuxen nur einsetzen, wenn kein geeigneter nativer Containerweg verfügbar ist. Spurauswahl und vorhandene Zeitstempel berücksichtigen.
## Feste Plot-Farben
Plot-Farben sind in FixedPlotColors.cs fest vorgegeben. Design-JSONs dürfen keine Plot-Farben enthalten und können die Darstellung exportierter Plots nicht ändern.

## Globale Farbgestaltung

Das Standard-Design definiert verbindlich die 48 erlaubten Farbschlüssel. Keine weiteren Farbschlüssel, zusätzlichen Farbwerte oder separaten Farbgruppen anlegen. Neue UI-Elemente direkt an einen vorhandenen Schlüssel binden. Bestehende Designwerte dürfen bearbeitet werden. Keine zusätzliche Farbauflösung über Gruppen oder Sonderregeln einführen.
## Globale Statusleisten-Zustände

Alle Module unterscheiden Idle, Arbeitszustand und Prozesszustand.
Idle ohne vorliegende Informationen zeigt ausschließlich rechts das Badge „● Bereit“. Modultitel und Schlangensymbole werden in der Statusleiste nicht angezeigt. Keine Analyseinformationen, Letterbox-Grafik, SceneCuts, Tabs oder Fortschrittsbalken anzeigen.
Im Arbeitszustand dürfen die verfügbaren Analyseinformationen, die Letterbox-Grafik und SceneCuts angezeigt werden.
Im Prozesszustand Analyseinformationen, SceneCuts und Letterbox-Grafik ausblenden. Statusbadge und Abbruchbutton bleiben rechts, der Prozessfortschritt bleibt sichtbar. Active-Area-Badges stehen links am Anfang der Statusleiste.
## Globale Glaseffekte
Alle vorhandenen und zukünftigen Glaseffekte einschließlich Buttons, Kacheln, Statusleisten, Fortschrittsbalken, Abbruchbuttons und Scrollleisten an die globale Option GlassEffects unter Design binden. Bei ausgeschaltetem Schalter flächige Farben des aktiven Designs verwenden. Keine zusätzlichen Design-Farbschlüssel anlegen.

## Fortschrittsbalken
Alle Fortschrittsbalken verwenden projektweit den gemeinsamen DdvtScanProgress-Stil einschließlich Glas und statischem Glanz auf Füllung und Hintergrund. Die Effekte folgen den vorhandenen Designschaltern. Neue Fortschrittsbalken ebenfalls über diesen Stil einbinden.

## Platzhaltertexte
Alle vorhandenen und zukünftigen Eingabeplatzhalter verwenden DdvtPlaceholderTextBase für die gemeinsame Eingabetiefe. Die Textfarbe folgt dem Platzhalter-Designwert und die Tiefenwirkung dem Glas-Schalter samt Intensität. Platzhalter dürfen keine Eingaben abfangen.


## L5-Vorschau-Fallback
Wenn das L5-Rendering fehlschlägt oder der Editor ohne gerendertes Bild geschlossen wird, in allen Modulen das gemeinsame Landscape-Fallbackbild anzeigen. Gemessene Active-Area-Werte, Pixelbeschriftungen und Warnzustände bleiben sichtbar. Ergebnisse nur auf die weiterhin ausgewählte Quelle anwenden.

## Info-Badges: Hover

Alle Info-Badge-Gruppen einschließlich Standard und Klein verwenden den gemeinsamen Hover-Baustein. Beim Überfahren erscheint der Hilfe-Cursor mit Fragezeichen und ein Tooltip mit dem Badge-Text in 14 px fett. Der unsichtbare Hover-Bereich reicht 10 px über die sichtbaren Badge-Kanten hinaus. Sichtbare Maße und Abstände bleiben unverändert. Statusbadges sind ausgenommen.
## Hinweisdialoge: Auswahltext

In allen vorhandenen und zukünftigen Hinweisdialogen verwenden Checkbox-Beschriftungen wie „Diese Meldung künftig nicht mehr anzeigen“ den gemeinsamen Stil DdvtPlaceholderTextBase mit 14 px. Die abgedunkelte Platzhalterfarbe folgt dem aktiven Design. Die Checkbox selbst behält ihren normalen DDVT-Stil.
## Rahmen und Elementabstände
Layout-Rahmen haben 0 px Padding und 5 WPF-DIPs Margin auf allen vier Seiten. Benachbarte Rahmen ergeben dadurch 10 WPF-DIPs Abstand. Die enthaltenen Elemente bestimmen ihren Innenabstand und verwenden standardmäßig 10 WPF-DIPs zur Rahmenkante und zueinander. Zusätzliche Grid-Abstandsspalten und -zeilen zwischen solchen Rahmen entfallen. Interne Textabstände von Buttons und Eingabefeldern bleiben Teil des jeweiligen Kontrollstils.

## Größenänderungen im Layout
Breiten, Höhen und Größen künftig direkt über Width, Height, MinWidth, MaxWidth, MinHeight, MaxHeight, Grid-Sternbreiten oder die native Streckung ändern. Margin und Padding bleiben ausschließlich für Abstände zuständig. Keine negativen Margins oder Padding-Werte zur Größenkorrektur verwenden.

## Globale Layoutregel für Margins

Margins nur nach ausdrücklicher Rückfrage und Zustimmung ändern. Für reine visuelle Verschiebungen RenderTransform/TranslateTransform verwenden und Margin sowie Padding beibehalten. Bei der Prüfung von Layoutwerten jede Margin abweichend von 5 / 5 / 5 / 5 (links / oben / rechts / unten) dem Nutzer nennen. Bestehende Werte nicht ungefragt vereinheitlichen.

## Frühe Info-Badges

Projektweit bereits verfügbare Info-Badges sofort anzeigen, bevor nachgelagerte Quellen-, Active-Area- oder andere Analysen und der vollständige Quellenaufbau abgewartet werden. Ergebnisse nach Abschluss in die passenden Badge-Zeilen einsortieren. Vergleichsfarben erst bei vorhandenen Vergleichswerten setzen. Veraltete Ergebnisse dürfen nicht auf eine neue Eingabe angewendet werden. Die Verarbeitung bleibt bis zur erforderlichen Validierung gesperrt.
## Injector als Layoutreferenz

Die Willkommensseite gehört nicht zu den Verarbeitungsmodulen. Bei modulübergreifenden Layout-, Margin-, Padding-, Positions-, Scroll- und Statusänderungen die Willkommensseite vollständig ausnehmen. Gemeinsame Ressourcen so ändern, dass die Willkommensseite unverändert bleibt. Nur auf ausdrücklichen Wunsch direkt an der Willkommensseite arbeiten.


Die Modulwurzeln verwenden den gemeinsamen Stil DdvtModuleBaseLayout mit Margin null. Keine lokalen Modul-Margins oder Richtungsversätze hinzufügen. Abstände und Ausrichtung bei Bedarf an den enthaltenen Elementen einstellen. Optionen, Protokolle und Über behalten ihr eigenes Layout.

Der Injector ist die Referenz für das Layout aller Verarbeitungsmodule einschließlich Eingaben, Optionsfeldern, Aktionen, Statusbox und Scrollverhalten. Fensterbreite bestimmt die verfügbare Breite; Inhalte dürfen sie nicht erweitern. Modulspezifische Funktionen und Sichtbarkeit bleiben erhalten. Die kompakte MediaInfo-Berichtsansicht behält ihre eigene horizontale Berichtsscrollleiste.

## Statusleisten-Badge-Hosts

Statusleisten-Info- und Warn-Badges außerhalb von StatusFooterViewport in einem Host mit DdvtStatusBarBadgeHost platzieren. DdvtStatusBarInfoBadge und DdvtStatusBarWarningsBadge bleiben die jeweiligen Badge-Stile. Der Host liegt als Geschwisterelement des Viewports im Statusrahmen, damit dessen ClipToBounds die Badge-Kontur nicht abschneidet. Für Info-Badges StatusLeftInfoBadges oder StatusRightBadges verwenden, für Warnungen StatusLeftWarningBadges. Keine negativen Margins zum Umgehen der Clip-Grenze einsetzen. StatusFooterViewport für den übrigen Statusinhalt weiterhin begrenzt lassen.
## MediaInfo-Teststart

Bei MediaInfo-Teststarts standardmäßig `E:\DDVT NEU\P5_[Custom_Edited].mkv` mit `-mediainfo -i` öffnen, sofern der Nutzer keine andere Datei vorgibt. Die Programmeinstellungen für normale Nutzerstarts bleiben unverändert.

## Kompakte Icon-Buttons

Bei kleinen Icon-Aktionen die gesamte Buttonfläche anklickbar machen. Transparente Trefferfläche verwenden und mindestens 36 × 36 WPF-DIPs vorsehen, sofern das Layout es erlaubt. Die Symbolgröße unabhängig von der Klickfläche beibehalten. Bei weiteren solchen Buttons die gemeinsame Vorlage wiederverwenden.
