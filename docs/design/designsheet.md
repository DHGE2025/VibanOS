# VibanOS Designsheet

Dieses Blatt legt fest, wie VibanOS aussieht. Es gilt für alles, was auf dem Bildschirm erscheint.
Die Werte stehen als Konstanten in [`VibanOS/Design/Tokens.cs`](../../VibanOS/Design/Tokens.cs). Code und Blatt müssen übereinstimmen.

![Designsheet](designsheet.png)

So sieht es zusammengesetzt aus:

![Schreibtisch](schreibtisch.png)

![Anmeldebildschirm](anmeldung.png)

![Nutzerwahl auf dem Anmeldebildschirm](nutzerwahl.png)

![Gesperrte Sitzung](sperrbildschirm.png)

![Sperren über das V-Menü](sperrmenue.png)

![Mitteilungen](mitteilungen.png)

![Mitteilungszentrale](mitteilungszentrale.png)

![Bildschirmschoner in den Systemeinstellungen](bildschirmschoner-einstellungen.png)

![Systemeinstellungen](einstellungen.png)

![Hintergrundauswahl](einstellungen-hintergrund.png)

![Dateien](dateien.png)

![Texteditor](editor.png)

![Rückfrage im Texteditor bei ungesicherten Änderungen](editor-frage.png)

![Philosophen](philosophen.png)

![Deadlock am Tisch der Philosophen](philosophen-deadlock.png)

![Schlange](schlange.png)

![Vorführung mit Autopilot](vorfuehrung.png)

![Suche (Spotlight)](spotlight.png)

## Regeln

1. **Nur Tokens.** In `VibanOS/Gui/` stehen keine rohen Farbwerte. Abstände, Radien und Maße kommen aus `T.Space.…`, `T.Radius.…` und `T.Size.…` (`using T = VibanOS.Design.Tokens;`). Maße, die nur ein einzelner Baustein kennt (etwa die Kästchengröße der Speicherkarte), stehen dort als benannte Konstante.
2. **Fehlt ein Wert, kommt ein neues Token dazu**, erst in `Tokens.cs`, dann in diesem Blatt. Kein Einzelwert im Fenstercode.
3. **Farbe hat Bedeutung.** Blau (`Accent`) markiert, womit man gerade arbeitet. Rot, Gelb und Grün stehen für Fehler, Warnung und Erfolg. Alles andere ist grau abgestuft.
4. **Ruhe vor Schmuck.** Dunkle, ruhige Flächen, viel Abstand, runde Ecken, weiche Schatten. Text ist linksbündig, Zahlen und Beschriftungen stehen in einer Flucht.
5. **Abstände kommen aus dem 4-px-Raster.** Innen in Fenstern `L` (16), zwischen zusammengehörigen Dingen `S` oder `M`, zwischen Abschnitten `L` oder `XL`.

## Farben

Alle Farben sind `0xAARRGGBB`. Werte mit Deckkraft unter `FF` scheinen durch.

### Akzent und Status

| Token | Wert | Einsatz |
| -- | -- | -- |
| `Accent` | eine der Akzentfarben, anfangs `AccentBlue` | Einfügemarke, Hauptknopf, Hervorhebung. Als einzige Farbe veränderlich: Die Systemeinstellungen setzen sie |
| `AccentBlue`, `AccentPurple`, `AccentPink` | `#0A84FF`, `#BF5AF2`, `#FF375F` | zur Wahl in den Systemeinstellungen |
| `AccentOrange`, `AccentGreen`, `AccentGraphite` | `#FF9F0A`, `#32D74B`, `#8E8E93` | zur Wahl in den Systemeinstellungen |
| `Success` | `#30D158` | läuft, bereit, erfolgreich |
| `Warning` | `#FFD60A` | blockiert, Achtung |
| `Danger` | `#FF453A` | Fehler, abgelehnt |

### Flächen

| Token | Wert | Einsatz |
| -- | -- | -- |
| `Window` | `#1E1E20` | Fensterinhalt |
| `TitleBar` | `#2C2C2F` | Titelleiste |
| `Sunken` | `#161618` | vertiefte Flächen: Terminal, Eingabefelder |
| `Raised` | `#3A3A3D` | erhöhte Flächen: Kacheln, freie Speicherrahmen, gewähltes Feld einer Auswahl |
| `Grouped` | `#2A2A2D` | Gruppen und nicht gewählte Auflösungen in den Systemeinstellungen |
| `Track` | `#48484C` | ausgeschalteter Schalter |
| `MenuBar` | `#161618`, 55 % | Menüleiste, durchscheinend |
| `Dock` | `#303034`, 45 % | Dock, Avatar und Feld auf dem Anmeldebildschirm |
| `Scrim` | `#000000`, 40 % | Abdunklung des Hintergrunds beim Anmelden und des Schreibtischs hinter der Suche |
| `Border` | `#FFFFFF`, 14 % | 1-px-Rahmen um Fenster, Dock, Symbole, Felder |
| `Separator` | `#FFFFFF`, 8 % | Trennlinien in Fenstern |

### Text

| Token | Wert | Einsatz |
| -- | -- | -- |
| `TextPrimary` | `#F5F5F7` | Inhalt, Titel |
| `TextSecondary` | `#EBEBF5`, 65 % | Beschriftungen, Nebeninformation |
| `TextTertiary` | `#EBEBF5`, 35 % | inaktiv, Platzhalter, leere Zustände |
| `TextOnAccent` | `#FFFFFF` | Text und Zeichen auf farbigen Flächen |

### Fensterknöpfe

| Token | Wert | Einsatz |
| -- | -- | -- |
| `Close` | `#FF5F57` | Schließen |
| `Minimize` | `#FEBC2E` | Verkleinern |
| `Zoom` | `#28C840` | Vergrößern |
| `ControlInactive` | `#4E4E52` | alle drei Knöpfe in inaktiven Fenstern |

### Hintergrundbild, Symbole, Schatten, Mauszeiger

| Token | Wert | Einsatz |
| -- | -- | -- |
| `WallBase1`, `WallBase2` | `#140F3D`, `#2A1B6B` | Grundverlauf von oben nach unten |
| `WallBlob1` bis `WallBlob4` | `#7B3FE4`, `#E4477E`, `#FF9552`, `#2A7BEA` | weiche Farbflecken. `WallBlob1` → `WallBlob2` ist auch der Verlauf des Logos |
| `AuroraBase1`, `AuroraBase2` | `#091F27`, `#133B44` | Grundverlauf Nordlicht |
| `AuroraBlob1` bis `AuroraBlob4` | `#11B59E`, `#20496D`, `#4D7A80`, `#197E74` | Farbflecken Nordlicht |
| `OceanBase1`, `OceanBase2` | `#0D1734`, `#17325B` | Grundverlauf Tiefsee |
| `OceanBlob1` bis `OceanBlob4` | `#237CC6`, `#395387`, `#75B9E0`, `#22346D` | Farbflecken Tiefsee |
| `Folder`, `FolderBack` | `#5AB4F5`, `#3A8FDB` | Ordnersymbol in der App Dateien und im Dock: vorn die Mappe, dahinter Reiter und Rückseite |
| `Shadow` | `#000000` | Schattenfarbe, die Deckkraft kommt aus `T.Shadow` |
| `SnapAlpha` | 64 von 255 | Vorschau beim Andocken: `Accent` mit dieser Deckkraft, Rahmen in `Border` |
| `TintAlpha` | 51 von 255 | Statusfarbe als Fläche: Statusanzeige der App Philosophen, Leuchten um einen Platz, an dem gegessen wird |
| `RippleAlpha` | 112 von 255 | Kreis um einen Klick der Vorführung: `Accent`, wächst und blendet von dieser Deckkraft aus |
| `CursorFill`, `CursorEdge` | `#111113`, `#FFFFFF` | Mauszeiger, auch die Doppelpfeile über einem Fensterrand |

## Schrift

Zwei Schriftfamilien, fünf Rollen. Andere Größen gibt es nicht.

| Rolle | Schrift | Einsatz |
| -- | -- | -- |
| `Fonts.Display` | Inter Display SemiBold 26 | große Zahlen, Namen, Uhr auf dem Anmeldebildschirm, Eingabe im Suchfeld |
| `Fonts.Strong` | Inter SemiBold 13 | Fenstertitel, Menüleiste, hervorgehobene Werte |
| `Fonts.Body` | Inter Regular 13 | normaler Text |
| `Fonts.Caption` | Inter Medium 11 | Spaltenköpfe und Kachel-Beschriftungen, in Großbuchstaben |
| `Fonts.Mono` | JetBrains Mono Regular 13 | Terminal |

Die Schriften sind als geglättete Atlanten in `VibanOS/Graphics/FontData.cs` einkompiliert und decken Latin-1 ab (also auch ä, ö, ü, ß).
Jede Rolle gibt es zusätzlich doppelt so groß für Retina-Bildschirme. Alle Größen und Maße in diesem Blatt sind Punkte: Auf einem Retina-Bildschirm zeichnet VibanOS jeden Punkt mit 2x2 Pixeln, die Oberfläche bleibt gleich groß und wird schärfer.
Wer eine Größe ändert, passt `tools/make-fonts.py` an und führt es aus, das Skript schreibt die Datei neu. Inter und JetBrains Mono stehen unter der SIL Open Font License.

## Abstände, Radien, Maße

| Abstand | px | | Radius | px | Einsatz |
| -- | -- | -- | -- | -- | -- |
| `Space.XS` | 4 | | `Radius.XS` | 2 | Kleinteile: Balken, Kästchen der Speicherkarte |
| `Space.S` | 8 | | `Radius.S` | 6 | Knöpfe, Farbfelder |
| `Space.M` | 12 | | `Radius.M` | 10 | Fenster, Kacheln |
| `Space.L` | 16 | | `Radius.L` | 18 | Dock |
| `Space.XL` | 24 | | `Radius.Icon` | 11 | App-Symbole bei 48 px, skaliert mit der Größe |
| `Space.XXL` | 32 | | | | |

Eingabefelder sind Pillen: Der Radius ist die halbe Höhe.

| Maß | px | Einsatz |
| -- | -- | -- |
| `Size.ScreenWidth` × `Size.ScreenHeight` | 1280 × 720 | Entwurfsgröße: Wunschauflösung beim Start und Größe der Vorschaubilder. Bietet die Grafikkarte sie nicht, richtet sich die Oberfläche nach der echten Größe. Die Systemeinstellungen bieten 800 × 600 bis 1920 × 1200 an |
| `Size.MenuBar` | 28 | Höhe der Menüleiste |
| `Size.TitleBar` | 34 | Höhe der Titelleiste |
| `Size.Control`, `Size.ControlGap` | 12, 8 | Durchmesser und Abstand der Fensterknöpfe |
| `Size.DockIcon`, `Size.DockIndicator` | 48, 4 | Symbol im Dock und der Punkt „App läuft“ |
| `Size.Field` | 30 | Höhe von Eingabefeldern und Knöpfen |
| `Size.SaverOptionWidth` | 48 | Breite je Feld in der Auswahl für die Wartezeit des Bildschirmschoners |
| `Size.Caret` | 2 | Breite der Einfügemarke im Eingabefeld, hoch wie eine Zeile `Fonts.Body` |
| `Size.Row` | 24 | Zeilenhöhe in Listen und Tabellen |
| `Size.Avatar` | 88 | Nutzerbild auf dem Anmeldebildschirm |
| `Size.AvatarSmall` | 64 | Nutzerbild in der Nutzerwahl des Anmeldebildschirms, der gewählte Nutzer hat einen Ring in `Accent` |
| `Size.Sidebar` | 180 | Seitenleiste der Systemeinstellungen und der App Dateien |
| `Size.ToggleWidth`, `Size.ToggleHeight` | 38, 22 | Schalter an/aus, die Höhe gilt auch für die Auswahl Deutsch/US |
| `Size.WallpaperThumbWidth` × `Size.WallpaperThumbHeight` | 112 × 64 | Vorschau eines Hintergrundbilds in den Einstellungen |
| `Size.Swatch` | 20 | Farbpunkt der Akzentfarbe und Symbol in der Seitenleiste |
| `Size.CursorScale` | 2 | Vergrößerung des großen Mauszeigers |
| `Size.ResizeGrab` | 4 | So weit greift ein Fensterrand zum Größerziehen, innen wie außen |
| `Size.ResizeCorner` | 12 | So weit reicht eine Ecke an beiden Rändern entlang |
| `Size.SnapEdge` | 4 | So nah am Bildschirmrand dockt ein gezogenes Fenster an |
| `Size.SnapCorner` | 48 | So weit reicht eine Ecke beim Andocken an den Rändern entlang |
| `Size.Notification` | 320 | Breite einer Mitteilung und der Mitteilungszentrale |
| `Size.Seat`, `Size.Plate` | 56, 30 | Platz eines Philosophen und sein Teller in der App Philosophen |
| `Size.Fork` | 26 | Länge einer Gabel, breit ist sie `Space.XS` |
| `Size.Caption` | 880 | Tafel der Vorführung: so breit höchstens, sonst Bildschirmbreite minus 2 × `Space.XXL` |
| `Size.Spotlight` | 600 | Tafel der Suche: so breit höchstens, sonst Bildschirmbreite minus 2 × `Space.XXL` |
| `Size.SearchField` | 56 | Höhe des Suchfelds |
| `Size.WindowMinWidth`, `Size.WindowMinHeight` | 480, 280 | Kleinste Fenstergröße beim Ziehen. Dateien braucht neben der Seitenleiste mehr Platz und bleibt mindestens 560 breit, Einstellungen, Aktivität und Info werden nicht kleiner als beim Öffnen (die Aktivität nur niedriger, bis zwei Zeilen der Tabelle) |

## Schatten

| Token | Unschärfe | Versatz | Deckkraft |
| -- | -- | -- | -- |
| Fenster, aktiv | 30 | 12 | 130 von 255 |
| Fenster, inaktiv | 30 | 12 | 70 von 255 |
| Dock | 20 | 6 | 80 von 255 |

Der Schatten zeigt, was vorn liegt. Das aktive Fenster hat den kräftigsten. Gezeichnet wird er nur außerhalb der Form, durch das durchscheinende Dock scheint er also nicht hindurch.

## Bewegung

Fenster bewegen sich kurz und ruhig, nie verspielt. Die Werte stehen in `T.Motion`.

| Token | Wert | Bewegung |
| -- | -- | -- |
| `Motion.Open` | 200 ms | Öffnen: wächst von `StartScale` auf volle Größe und blendet ein, bremst sanft ab |
| `Motion.Close` | 150 ms | Schließen: schrumpft auf `StartScale` und blendet aus |
| `Motion.Minimize` | 300 ms | Gelber Knopf: das Fenster zieht sich auf sein Dock-Symbol zusammen und wird dabei blasser, ein Klick auf das Symbol holt es auf demselben Weg zurück. Beschleunigt und bremst |
| `Motion.Zoom` | 250 ms | Grüner Knopf: das Fenster wächst auf die Fläche zwischen Menüleiste und Dock (Rand `S`), ein zweiter Klick stellt die alte Größe her |
| `Motion.StartScale` | 90 % | Größe am Anfang des Öffnens und am Ende des Schließens |
| `Motion.DockAlpha` | 90 von 255 | Deckkraft, wenn das Fenster im Dock ankommt |
| `Motion.Appear` | 300 ms | Anmeldebildschirm nach dem Abmelden oder Nutzerwechsel mit Tab: Bild, Name und Feld blenden ein und steigen um `Space.L` nach oben |
| `Motion.Picker` | 280 ms | Nutzerwahl: Die Bilder fächern sich aus dem großen Nutzerbild in ihre Felder auf und werden dabei kleiner, Namen blenden erst in der zweiten Hälfte ein. Beim Schließen fallen sie in das gewählte Bild zurück, das wieder groß wird |
| `Motion.Shake` | 400 ms | Falsches Passwort oder Eingabe: Das Feld schüttelt sich dreimal um höchstens `Space.S`, immer schwächer, wie bei macOS |
| `Motion.Hover` | 120 ms | Nutzerbild unter der Maus: In der Nutzerwahl wächst es um `Space.XS` je Seite und bekommt den Ring in `Accent`, auf der Anmeldung zeigt ein Ring in `TextTertiary`, dass es klickbar ist |
| `Motion.Fade` | 150 ms | Neuer Platzhalter im Feld (nächster Schritt beim Anlegen, Passwort wiederholen) blendet ein |
| `Motion.Notify` | 300 ms | Mitteilung: gleitet von rechts herein und blendet ein, rückt auf, wenn eine kommt oder geht, und gleitet wieder hinaus. Bremst zum Ende |
| `Motion.NotifyStay` | 5000 ms | So lange steht eine Mitteilung dazwischen |
| `Motion.Fork` | 250 ms | Philosophen: Eine Gabel wandert zum Teller dessen, der sie nimmt, und zurück in die Mitte, bremst zum Ende |
| `Motion.PointerMin`, `Motion.PointerMax` | 300 ms, 800 ms | Vorführung: Der Zeiger fährt zum Ziel, beschleunigt und bremst. Ein kurzer Weg dauert `PointerMin`, einer über den ganzen Bildschirm `PointerMax` |
| `Motion.Click` | 110 ms | Vorführung: Pause vor dem Klick, so lange bleibt die Taste gedrückt |
| `Motion.Type` | 45 ms | Vorführung: je getipptem Zeichen |
| `Motion.Settle` | 400 ms | Vorführung: Pause nach einem Befehl, bevor es weitergeht |
| `Motion.Seek` | 1000 ms | Vorführung: So lange wartet der Zeiger auf ein Ziel, das erst noch erscheint (ein Knopf nach der Wahl einer Zeile, eine Zeile, zu der die Liste blättert). Danach wird es übersprungen |
| `Motion.Ripple` | 400 ms | Vorführung: Kreis um einen Klick wächst und blendet aus |
| `Motion.Blink` | 500 ms | Einfügemarke im Eingabefeld: so lange an, dann so lange aus. Jede Taste fängt den Takt von vorn an, beim Tippen steht sie also still. Neu gezeichnet wird dabei nur die Marke |

![Minimieren, auf halbem Weg ins Dock](minimieren.png)

Öffnen, Schließen und Minimieren zeichnen ein Standbild des Fensters, das einmal am Anfang entsteht, gestreckt und durchscheinend. Der Inhalt bleibt so lange stehen. Zoom verändert das echte Fenster, der Inhalt wächst mit. Die Dauer richtet sich nach der Uhr, nicht nach der Bildrate: Ist die VM langsam, zeigt sie weniger Zwischenbilder, die Animation dauert aber gleich lang.

## Bausteine

- **Fenster** (`Gui/Window.cs`): Radius `M`, Titelleiste in `TitleBar` mit zentriertem Titel in `Fonts.Strong`, links die drei Knöpfe mit Abstand `M` zum Rand. 1-px-Rahmen in `Border`, darunter der Schatten. Inaktive Fenster: Knöpfe grau, Titel in `TextTertiary`, schwächerer Schatten. Der grüne Knopf ist auch im aktiven Fenster grau, wenn der Inhalt nicht mitwächst (zurzeit wachsen alle Apps mit). Alle Fenster, die der grüne Knopf vergrößert, lassen sich auch an allen Rändern und Ecken größer und kleiner ziehen, über einem solchen Rand wird der Mauszeiger zum Doppelpfeil (waagerecht, senkrecht oder schräg), die Maus liegt in seiner Mitte. Zieht man so ein Fenster an der Titelleiste an einen Bildschirmrand, zeigt eine durchscheinende Fläche in der Akzentfarbe, wohin es beim Loslassen andockt: an einem Rand die Hälfte der Fläche zwischen Menüleiste und Dock, in einer Ecke ein Viertel, mit Abstand `S` zum Rand und dazwischen. Liegt in der Hälfte schon ein Fenster, teilen sich beide sie: Das neue kommt in das Viertel auf der Seite der Maus, das alte rückt in das andere. Weggezogen bekommt ein Fenster seine alte Größe zurück. In einem größeren Fenster steht fester Inhalt (Info) in der Mitte, Listen und Gruppen werden breiter, die Aktivitätsanzeige zeigt mehr Prozesse und mehr Rahmen je Zeile.
- **Menüleiste**: volle Breite, durchscheinend. Links Logo und Titel des aktiven Fensters, rechts Nutzer (`TextSecondary`), Datum und Uhrzeit.
- **Dock**: mittig am unteren Rand, Abstand `S` zum Rand, Radius `L`, durchscheinend mit Rahmen. Symbole 48 px mit Abstand `M`. Ein kleiner Punkt zeigt, dass die App offen ist.
- **App-Symbol** (`Gui/Icons.cs`): abgerundetes Quadrat mit senkrechtem Verlauf, 1-px-Rahmen, ein einfaches helles Zeichen. Symbole werden gezeichnet, nicht als Bild geladen.
- **Kachel**: Fläche `Raised`, Radius `M`, innen `M`. Oben die Beschriftung in `Fonts.Caption`, darunter der Wert in `Fonts.Display`.
- **Tabelle**: Kopfzeile in `Fonts.Caption` und `TextSecondary`, darunter eine Linie in `Separator`. Zeilen in `Size.Row`. Ein farbiger Punkt vor dem Zustand.
- **Terminal**: Fläche `Sunken`, Schrift `Fonts.Mono`, Rand `M`. Ausgaben in `TextPrimary`, frühere Eingaben und Hinweise in `TextSecondary`, Fehler in `Danger`, Einfügemarke in `Accent`.
- **Eingabefeld**: Höhe `Size.Field`, Pillenform, 1-px-Rahmen. Platzhalter in `TextSecondary`. Die Einfügemarke in `Accent` wie im Terminal, `Size.Caret` breit, blinkt im Takt `Motion.Blink`. Im leeren Feld steht sie direkt vor dem Platzhalter, sonst hinter dem letzten Zeichen oder Punkt. Nimmt das Feld gerade nichts an (Nutzerwahl offen, Sperre nach Fehlversuchen), fehlt sie.
- **Systemeinstellungen** (`Gui/SettingsWindow.cs`): links eine Seitenleiste in `TitleBar`, Breite `Size.Sidebar`, die gewählte Seite als Fläche in `Accent` mit Radius `S`. Rechts der Seitentitel in `Fonts.Display`, darunter Gruppen in `Grouped` mit Radius `M` und Rahmen, Zeilen von `Size.Field` + `Space.M`, getrennt durch `Separator`. Beschriftung links in `Fonts.Body`, das Bedienelement rechtsbündig mit Abstand `L`. Eine Meldung steht unter dem Inhalt der Seite: ein Fehler in `Danger`, ein Hinweis in `Warning`.
- **Hintergrundauswahl**: Drei Karten in `Grouped` mit Radius `M`, Abstand und Innenrand `Space.S`. Die Vorschau nutzt Radius `S`, darunter steht der Name in einer Zeile von `Size.Row`. Die gewählte Karte steht in `Accent` mit Text in `TextOnAccent`.
- **Dateien** (`Gui/FilesWindow.cs`): dieselbe Seitenleiste mit den Orten. Rechts oben eine Leiste von `Size.Field` + 2 × `Space.S` mit Zurück-Knopf und „Neuer Ordner“ in `Raised`, Radius `S`. Ist eine Zeile gewählt, stehen links davon „Umbenennen“ und „Löschen“, so breit wie ihre Beschriftung plus 2 × `Space.M`, mit Abstand `Space.S`. Beim Umbenennen steht an der Stelle des Namens ein Feld in `Sunken` mit Rahmen in `Border`, Radius `S`, `Space.XS` niedriger als die Zeile, die Einfügemarke in `Accent` steht still wie im Terminal und lässt sich mit den Pfeiltasten verschieben. Passt der Name nicht hinein, zeigt das Feld den Ausschnitt um die Marke. Die Rückfrage vor dem Löschen ersetzt die Statuszeile: links die Frage in `TextPrimary`, rechts „Abbrechen“ in `Raised` und „Löschen“ in `Danger` mit Text in `TextOnAccent`, beide `Size.Row` hoch. Rot, weil sich Löschen nicht rückgängig machen lässt. Bei einer Systemdatei (etwa `settings.txt`) kommt stattdessen eine Warnung: Die Liste wird mit `Scrim` abgedunkelt, darüber mittig eine Tafel in `TitleBar` mit Rahmen in `Border`, Radius `M`, Fensterschatten, höchstens 340 breit, Innenrand `Space.L`. Oben „ACHTUNG: SYSTEMDATEI“ in `Fonts.Caption` und `Warning`, darunter die Frage in `Fonts.Strong`, die Erklärung umbrochen in `TextSecondary`, unten rechts „Abbrechen“ in `Raised` und „Löschen“ in `Danger` oder „Umbenennen“ in `Accent`, beide `Size.Field` hoch. Darunter die Liste in Zeilen von `Size.Row`, jede zweite in `Grouped`, die gewählte in `Accent`. Ein Doppelklick oder Eingabe öffnet eine Datei im Texteditor, die Leertaste zeigt sie wie Quick Look in der Vorschau. Die Vorschau einer Datei steht in `Fonts.Mono` auf `Sunken` wie im Terminal und bricht lange Zeilen genauso um. Die Spalte „Art“ nennt nur Endungen bis vier Zeichen, damit sie in ihre Breite passt. Unten eine Statuszeile in `TextSecondary`, Meldungen dort in `Danger`. Ein leerer Ordner und eine leere Datei sagen das mittig in `TextTertiary`.
- **Texteditor** (`Gui/EditorWindow.cs`): oben eine Leiste wie in Dateien (`Size.Field` + 2 × `Space.S`), links der Dateiname in `Fonts.Strong`, dahinter „· bearbeitet“ in `TextSecondary`, solange etwas ungesichert ist. Rechts „Neu“ und „Sichern“ in `Raised` mit Rahmen, Radius `S`, so breit wie ihre Beschriftung plus 2 × `Space.M`, Abstand `Space.S`. Beim Sichern einer neuen Datei steht links „Sichern als“ in `TextSecondary` und ein Eingabefeld als Pille in `Sunken` mit Rahmen, die Einfügemarke in `Accent` steht still. Darunter der Text in `Fonts.Mono` auf `Sunken` wie im Terminal, Rand `L` seitlich und `M` oben, lange Zeilen brechen um, die Einfügemarke ist ein Strich von `Size.Caret` in `Accent`. Unten die Statuszeile wie in Dateien: Zeile, Spalte und Zahl der Zeilen in `TextSecondary`, „Gesichert“ in `Success`, Fehler in `Danger`. Vor dem Verwerfen ungesicherter Änderungen kommt eine Tafel wie die Warnung in Dateien: Text mit `Scrim` abgedunkelt, oben „UNGESICHERTE ÄNDERUNGEN“ in `Fonts.Caption` und `Warning`, links „Nicht sichern“, rechts „Abbrechen“ in `Raised` und „Sichern“ in `Accent`. Im Dock ein Blatt mit Textzeilen und einer Einfügemarke in `Accent`.
- **Philosophen** (`Gui/PhilosophersWindow.cs`): links eine Bühne in `Sunken` mit Rahmen und Radius `M`, rechts eine Seitenleiste von 248 Breite, dazwischen und außen `Space.L`. Auf der Bühne oben links eine Statusanzeige als Pille, `Size.Row` hoch: Fläche in der Statusfarbe mit `TintAlpha`, Punkt in der Statusfarbe, Text in `TextPrimary` („Läuft“ in `Success`, „Banker greift ein“ in `Warning`, „Deadlock“ in `Danger`). Oben rechts die Legende in `Fonts.Caption`. In der Mitte ein runder Tisch mit dem Schatten des Docks, Verlauf von `Raised` nach `Grouped` und Rahmen, so groß, wie es die Bühne erlaubt. Darauf fünf Teller in `TitleBar` mit Rahmen, auf dem Teller dessen, der isst, ein Punkt in `Success`. Gabeln sind Pillen von `Size.Fork` × `Space.XS`, die zur Tischmitte zeigen (eine Reihe kleiner Kreise, damit sie auch schräg liegen können): frei in `TextTertiary` zwischen zwei Tellern, gehalten in `TextPrimary` neben dem Teller, im Deadlock in `Danger`. Eine Gabel wandert in `Motion.Fork`. In der Tischmitte die Mahlzeiten in `Fonts.Display` mit „MAHLZEITEN“ darunter, im Deadlock die Zahl der Prozesse im Zyklus in `Danger`. Rundherum die Plätze, `Size.Seat` mit einem Ring von `Space.XS` in der Farbe des Zustands (`Track` denkt, `Warning` wartet, `Success` isst, `Danger` im Deadlock, `ControlInactive` beendet), innen ein Verlauf von `Raised` nach `TitleBar` mit den ersten zwei Buchstaben des Namens in `Fonts.Display`. Wer isst, leuchtet: ein Kreis, je Seite `Space.S` größer, in `Success` mit `TintAlpha`. Im Deadlock verbindet ein gepunkteter Kreis in `Danger` die Plätze, Punkte `Space.XS` im Abstand `Space.S`. Unter dem Tisch zwei zentrierte Zeilen Erklärung in `TextSecondary`, im Deadlock in `TextPrimary`. Die Seitenleiste ist eine Tabelle: Kopfzeile in `Fonts.Caption`, je Philosoph eine Zeile von 44 mit kleinem Platz (28, Ring in der Zustandsfarbe), Name in `Fonts.Strong`, Zustand in `TextSecondary` (im Deadlock in `Danger`: auf wen er wartet), rechts die Mahlzeiten. Unten eine Gruppe wie in den Systemeinstellungen mit „Banker-Algorithmus“, einem Hinweis in `TextSecondary` und dem Schalter, darunter „Deadlock erzwingen“ in `Raised` und „Auflösen“, das nur im Deadlock in `Accent` steht, sonst ausgegraut, beide so breit wie die Leiste. Im Dock ein runder Tisch mit fünf Plätzen auf einem Verlauf von `WallBlob3` nach `WallBlob2`.
- **Schlange** (`Gui/SnakeWindow.cs`): links das Spielfeld in `Sunken` mit Rahmen und Radius `S`, 24 × 18 quadratische Felder, so groß, wie das Fenster es erlaubt (anfangs 20). Rechts eine Seitenleiste von 200 Breite, dazwischen und außen `Space.L`. Die Schlange ist eine Reihe runder Kästchen, der Kopf in `Accent` mit zwei Augen in `TextOnAccent`, der Körper zu `Sunken` hin abgedunkelt, nach dem Ende in `Danger`. Die Speicherseite ist das Blatt aus Dateien, das `free` ein Punkt in `Success` mit einem Minus, der auf die Hälfte schrumpft, bis er verschwindet. Vor dem Start, in der Pause und am Ende liegt `Scrim` über dem Feld, darauf im oberen Drittel eine Zeile in `Fonts.Display` und eine in `Fonts.Body`. In der Seitenleiste zwei Kacheln (Punkte, Länge), darunter die Bestenliste als Tabelle, das Ergebnis von eben in `Fonts.Strong` und `TextPrimary`, die übrigen in `TextSecondary`. Unten zwei Zeilen Legende und der Knopf: in `Accent`, wenn er startet oder fortsetzt, im laufenden Spiel („Pause“) in `Raised`. Ließ sich die Liste nicht speichern, steht das statt der Legende in `Danger`. Im Dock eine Schlange in S-Form auf einem Verlauf von `AuroraBlob1` nach `AuroraBlob2`.
- **Vorführung** (`Gui/Autopilot.cs`): eine Tafel unten über dem Dock, Abstand `Space.M`, höchstens `Size.Caption` breit, in `TitleBar` mit Rahmen in `Border`, Radius `M` und dem Schatten des Docks, Innenrand `Space.L`. Oben links der Fortschritt „3 / 15“ in `Fonts.Caption` und `TextSecondary`, daneben die Überschrift in `Fonts.Strong`, rechts „LEERTASTE: WEITER“ (im letzten Schritt „LEERTASTE: ENDE“) in `Fonts.Caption`, sobald der Schritt fertig ist. Darunter die Erklärung in zwei Zeilen `Fonts.Body`, die mit jedem Schritt in `Motion.Fade` einblendet, ganz unten ein Balken in `Separator` mit dem Fortschritt in `Accent`. Fenster enden während der Vorführung über der Tafel. Ein Klick des Autopiloten zeigt einen Kreis in `Accent` (`Motion.Ripple`, `RippleAlpha`).
- **Suche** (`Gui/Spotlight.cs`): Der ganze Schreibtisch wird mit `Scrim` abgedunkelt. Darüber eine Tafel in `TitleBar` mit Rahmen in `Border`, Radius `M` und dem Schatten des aktiven Fensters, höchstens `Size.Spotlight` breit. Sie steht so, dass sie mit acht Treffern in der Mitte liegt, die Oberkante bleibt beim Tippen stehen. Oben das Suchfeld, `Size.SearchField` hoch: links eine Lupe in `Size.Swatch`, daneben die Eingabe in `Fonts.Display`, Platzhalter in `TextSecondary`, Einfügemarke wie im Eingabefeld. Darunter, getrennt durch `Separator`, die Treffer in Zeilen von `Size.Field`: Symbol in `Size.Swatch` (Befehle `>`, Rechner `=` in `Fonts.Mono`), Titel in `Fonts.Strong`, Ordner oder Beschreibung in `TextSecondary`, rechts die Art in `Fonts.Caption`. Die gewählte Zeile in `Accent` mit Radius `S` und Text in `TextOnAccent`. „Keine Treffer“ in `TextTertiary`, eine Meldung in `Danger`.
- **Sperrbildschirm**: Der aktuelle Hintergrund wird mit `Scrim` abgedunkelt. Datum und Uhrzeit stehen in `Fonts.Display`. Nutzerbild, Passwortfeld und Fehlermeldungen folgen der Anmeldung.
- **Bildschirmschoner**: Nach der gewählten Zeit deckt `Shadow` den Bildschirm schwarz ab. Eine Eingabe zeigt wieder das Passwortfeld. Die Wartezeit ist eine breite Auswahl im Bereich Erscheinungsbild.
- **V-Menü**: Klick auf das Logo öffnet unter der Menüleiste eine Tafel in `TitleBar` mit Radius `M` und Rahmen in `Border`. In der Zeile stehen die Aktion in `Fonts.Body` und das Kürzel in `Fonts.Caption`.
- **Mitteilungen** (`Gui/NotificationCenter.cs`): oben rechts unter der Menüleiste, Abstand `Space.S` zum Rand und untereinander, `Size.Notification` breit, in `TitleBar` mit Rahmen in `Border`, Radius `M` und dem Schatten des Docks, Innenrand `Space.M`. Titel in `Fonts.Strong`, rechts die Uhrzeit in `Fonts.Caption` und `TextSecondary`, darunter höchstens zwei Zeilen Text in `TextSecondary`, der Rest wird gekürzt. Die neueste steht oben, höchstens drei zugleich. Ein Klick schickt eine weg.
- **Mitteilungszentrale**: Klick auf die Uhr, die dabei auf `Raised` mit Radius `S` steht wie das Logo beim V-Menü. An derselben Stelle wie die Mitteilungen eine Tafel in `TitleBar` mit Rahmen, Radius `M` und Fensterschatten. Oben „MITTEILUNGEN“ in `Fonts.Caption`, darunter die letzten Mitteilungen im selben Aufbau, getrennt durch `Separator`, so viele über das Dock passen. Ist keine da, steht dort „Keine Mitteilungen“ in `TextTertiary`.
- **Schalter**: Pille `Size.ToggleWidth` × `Size.ToggleHeight`, an in `Accent`, aus in `Track`, weißer Knopf (`TextOnAccent`).
- **Auswahl** (zwei Felder, z. B. Deutsch/US): Pille in `Sunken`, das gewählte Feld in `Raised` und `Fonts.Strong`, das andere in `TextSecondary`.
- **Auflösungen**: Felder in drei Spalten, Höhe `Size.Field`, Radius `S`. Die aktuelle Auflösung in `Accent`, die übrigen in `Grouped` mit Rahmen.

Die Bilder der Sitzungssperre schreibt Preview als `sperrbildschirm.png`, `sperrmenue.png` und `bildschirmschoner-einstellungen.png`.

## Nicht vorgesehen

- Ein helles Erscheinungsbild. Die Flächen- und Text-Tokens sind so benannt, dass man sie dafür später austauschen kann.
- Echte Unschärfe hinter durchscheinenden Flächen und aufwendige Animationen wie der verbogene „Flaschengeist“ beim Minimieren. Beides ist unter COSMOS ohne Grafikbeschleunigung zu langsam.

## Bilder neu erzeugen

```sh
dotnet run --project tools/Preview
```

Das schreibt die Bilder nach `preview/`. Nach einer Änderung am Design `designsheet.png`, `4-schreibtisch.png` (als `schreibtisch.png`), `1-anmeldung.png` (als `anmeldung.png`), `5-minimieren.png` (als `minimieren.png`), `6-einstellungen.png` (als `einstellungen.png`), `einstellungen-hintergrund.png`, `9-dateien.png` (als `dateien.png`), `9-editor.png` (als `editor.png`), `9-editor-frage.png` (als `editor-frage.png`), `philosophen.png`, `philosophen-deadlock.png`, `vorfuehrung.png` und `spotlight.png` von dort nach `docs/design/` kopieren.
Das schreibt die Bilder nach `preview/`. Nach einer Änderung am Design `designsheet.png`, `4-schreibtisch.png` (als `schreibtisch.png`), `1-anmeldung.png` (als `anmeldung.png`), `5-minimieren.png` (als `minimieren.png`), `6-einstellungen.png` (als `einstellungen.png`), `einstellungen-hintergrund.png`, `9-dateien.png` (als `dateien.png`), `9-editor.png` (als `editor.png`), `9-editor-frage.png` (als `editor-frage.png`), `philosophen.png`, `philosophen-deadlock.png`, `schlange.png` und `vorfuehrung.png` von dort nach `docs/design/` kopieren.
