# Referenzrahmen für Dateieingaben

Referenz ist Hybrid → Metadaten-Quellvideo (HybridSourceHeaderFrameGrid).
Die Referenz gilt für die gemeinsamen Quelleingaben und zusätzliche Dateieingaben
in Hybrid, Injector und Generator.

- Eingabetextfeld 40 WPF-DIPs hoch, Rahmen 1 DIP, Eckenradius 8 DIPs.
- Eingaberahmen außen 42 DIPs hoch, Margin 5,5,5,0 und Padding 0.
- Beschriftung links mit Margin 10,5,5,5.
- Buttonreihe in der vorhandenen Aktionsspalte unten ausrichten.
- Buttonreihe mit Margin 0,0,20,0.
- Dateiauswahlbuttons 40 DIPs hoch und mindestens 112 DIPs breit, Padding 0.
- Erster Button mit Margin 0,0,5,0, weitere Auswahlbuttons mit 5,0,5,0.
- Papierkorb 40 × 40 DIPs, Padding 0 und Margin 5,0,0,0.
- Zwischen sichtbaren Auswahlbuttons und Papierkorb entstehen 10 DIPs Abstand.
- Die obere rechte Außenkontur folgt der tatsächlichen Kante der vorhandenen
  Buttonreihe über UpperRightTarget. UpperRightOffset ist 0.
- Keine neuen Container oder negativen Layoutwerte hinzufügen.
- Änderungen nur lokal an den betroffenen Eingaben vornehmen.
- Der Informationsbereich darf entsprechend seinem Inhalt höher werden.
