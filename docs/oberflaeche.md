---
layout: default
title: Oberfläche
---

# Oberfläche

Aufgaben: VIB-16 (Anmeldung), VIB-27 (Sperrbildschirm), VIB-33 (Suche), VIB-37 (Bildschirm und Neuzeichnen) und die Apps · Code: [`VibanOS/Gui/`](https://github.com/DHGE2025/VibanOS/tree/development/VibanOS/Gui), [`VibanOS/Graphics/`](https://github.com/DHGE2025/VibanOS/tree/development/VibanOS/Graphics), [`Design/Tokens.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Design/Tokens.cs)

![Der Schreibtisch von VibanOS](design/schreibtisch.png)

## Worum es geht

Eine grafische Oberfläche zeigt Programme in Fenstern, die man mit der Maus verschiebt, öffnet und schließt. Darunter liegt ein Fenstermanager: Er weiß, welches Fenster vorn liegt, leitet Tastatur und Maus an das aktive weiter und lässt jedes Fenster seinen Inhalt in einen Puffer zeichnen. Weil ein ganzes Bild teuer ist, zeichnet man nur neu, was sich geändert hat, und schickt nur diese Ausschnitte an die Grafikkarte.

## So ist es in VibanOS umgesetzt

`Kernel.cs` holt in jedem Durchlauf der Kernel-Schleife Tastatur und Maus von COSMOS und reicht sie an `Desktop` weiter. `Desktop.Frame()` vermisst zuerst, welche Kacheln von 32 Punkten sich ändern würden, zeichnet nur diese neu und gibt sie über `Hardware.Present` an die Grafikkarte. Gezeichnet wird in Software auf eine `Surface` (Rechtecke mit Rundungen, Schatten, Text aus einkompilierten Schrift-Atlanten). Alle Farben, Abstände und Maße kommen aus den Tokens des [Designsheets](design/designsheet.html), der Stil ist dunkel und an macOS angelehnt. Auf einem Retina-Bildschirm (Werkstatt auf dem Mac im Vollbild) zeichnet VibanOS alles in doppelter Auflösung.

Jedes Fenster leitet von `Window` ab und zeichnet nur seinen Inhalt. Es steht zugleich als Prozess in `ps` (siehe [Prozesse](prozesse.html)).

| Klasse | Datei | Aufgabe |
| -- | -- | -- |
| `Desktop` | [`Gui/Desktop.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Gui/Desktop.cs) | Menüleiste, Dock, Fensterverwaltung, Ziehen, Andocken an Ränder, Sperren, Mauszeiger, Neuzeichnen in Teilen |
| `Window` | [`Gui/Window.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Gui/Window.cs) | Rahmen, Titelleiste, Schließen, Minimieren, Zoomen, Größe ändern |
| `LoginScreen` | [`Gui/LoginScreen.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Gui/LoginScreen.cs) | Anmeldung, Ersteinrichtung, Nutzerwahl, Entsperren |
| `TerminalWindow` | [`Gui/TerminalWindow.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Gui/TerminalWindow.cs) | Die [Shell](shell.html) im Fenster |
| `FilesWindow` | [`Gui/FilesWindow.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Gui/FilesWindow.cs) | App Dateien (siehe [Dateisystem](dateisystem.html)) |
| `ActivityWindow` | [`Gui/ActivityWindow.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Gui/ActivityWindow.cs) | Aktivitätsanzeige: Prozesse, Scheduler, Speicherrahmen |
| `SettingsWindow`, `Settings` | [`Gui/SettingsWindow.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Gui/SettingsWindow.cs), [`Core/Settings.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Core/Settings.cs) | Auflösung, Akzentfarbe, Bildschirmschoner, Tastatur, großer Mauszeiger, je Nutzer in `home/<name>/settings.txt` |
| `SnakeWindow`, `SnakeGame`, `HighScores` | [`Gui/SnakeWindow.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Gui/SnakeWindow.cs), [`Games/`](https://github.com/DHGE2025/VibanOS/tree/development/VibanOS/Games) | Das Spiel Schlange: Fenster, Regeln und Prozess, Bestenliste |
| `AboutWindow` | [`Gui/AboutWindow.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Gui/AboutWindow.cs) | „Über VibanOS“ |
| `Spotlight`, `Calculator` | [`Gui/Spotlight.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Gui/Spotlight.cs), [`Core/Calculator.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Core/Calculator.cs) | Suche über allem: Apps, Dateien im Home-Ordner, Befehle, kleiner Rechner |
| `Transition` | [`Gui/Transition.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Gui/Transition.cs) | Animationen beim Öffnen, Schließen und Minimieren |
| `NotificationCenter`, `Notifications` | [`Gui/NotificationCenter.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Gui/NotificationCenter.cs), [`Core/Notifications.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Core/Notifications.cs) | Mitteilungen oben rechts und Mitteilungszentrale (VIB-34) |
| `Surface`, `Font` | [`Graphics/`](https://github.com/DHGE2025/VibanOS/tree/development/VibanOS/Graphics) | Zeichenfläche, Schrift, Vermessen der geänderten Kacheln |

## Bedienung

Für die Oberfläche gibt es keine Shell-Befehle, man bedient sie mit Maus und Tastatur:

- Fenster an der Titelleiste ziehen, an einen Bildschirmrand gezogen docken sie an (Hälfte oder Viertel). Rot schließt, Gelb minimiert ins Dock, Grün vergrößert. Fenster, die mitwachsen, lassen sich an Rändern und Ecken ziehen.
- Das Dock öffnet Dateien, Terminal, Texteditor, Aktivitätsanzeige, Systemeinstellungen, „Über VibanOS“, die Philosophen (siehe [Synchronisation](synchronisation.html)) und das Spiel Schlange.
- `vorfuehrung` im Terminal lässt einen Autopiloten die Oberfläche bedienen, Schritt für Schritt mit der Leertaste (siehe [Vorführung](vorfuehrung.html#autopilot)).
- Strg+Leertaste öffnet die Suche, dasselbe Kürzel, Escape oder ein Klick daneben schließt sie. Sie findet Apps, Dateien im eigenen Home-Ordner samt Unterordnern und Befehle. Pfeil auf und ab wählen, Eingabe oder ein Klick öffnet. Ein ganz getippter Befehl (auch mit Argumenten, `echo hallo`) läuft im Terminal, ein angefangener wird erst ergänzt. `12*7` zeigt sofort `84` (`+ - * /`, Klammern, Kommazahlen), Eingabe übernimmt das Ergebnis ins Feld.
- Schlange: Pfeiltasten steuern, Leertaste startet und macht Pause. Eine Speicherseite bringt 10 Punkte und macht die Schlange länger. Nach je fünf Seiten erscheint kurz ein grünes `free`: 30 Punkte, und sie wird kürzer. Die besten fünf Ergebnisse stehen je Nutzer in `home/<name>/schlange.txt`.
- F8 oder das V-Menü links in der Menüleiste sperren die Sitzung.
- In Dateien: ein Klick wählt, ein zweiter öffnet, F2 benennt um, Entf löscht.

## So führt man es vor

1. Anmeldebildschirm zeigen, mit `root` anmelden. Das Terminal öffnet sich.
2. Im Dock die Aktivitätsanzeige öffnen, im Terminal `start counter` tippen: Der Prozess erscheint sofort in der Liste.
3. Ein Fenster an den linken Rand ziehen, ein zweites an den rechten, dann eines minimieren und aus dem Dock zurückholen.
4. Systemeinstellungen: Akzentfarbe ändern (gilt sofort), Tastatur auf US und zurück.
5. Dateien öffnen, in den eigenen Ordner gehen und eine Datei ansehen.
6. F8 drücken, mit dem Passwort entsperren.
7. `start busy` tippen, Schlange öffnen und spielen. Zurück im Terminal zeigt `ps` den Prozess `schlange` in der Pause, `kill <pid>` schließt das Spiel.

Mehr Bilder (Anmeldung, Nutzerwahl, Sperrbildschirm, Einstellungen, Dateien) stehen im [Designsheet](design/designsheet.html).

## Bekannte Einschränkungen

- Die Auflösung lässt sich nur mit der VMware-Grafik von QEMU umschalten (`cosmos run --disk disk.img --nic e1000e -- -vga vmware`), sonst bleibt es bei 1280 × 720 vom Bootloader.
- Alles wird von der CPU gezeichnet. Ein ganzes Bild kostet spürbar Zeit, deshalb das Neuzeichnen in Teilen. Laufen Prozesse, braucht jeder Durchlauf bis zu 10 ms länger, auch beim Ziehen eines Fensters.
- Das deutsche Tastaturlayout von COSMOS 3.0.99 hat Lücken (`#` und `'` fehlen). Die Num-Taste bleibt am besten aus.
- Kein Kopieren und Einfügen, keine Apps außer den eingebauten.
- Schlange hat keinen Ton. Den PC-Speaker gibt es inzwischen (`beep`, VIB-9), das Spiel nutzt ihn noch nicht.
- Die Uhr zeigt die Zeit der VM, also Weltzeit (UTC).

## Weiterlesen

- [Designsheet](design/designsheet.html)
- [Architektur](architektur.html): Abschnitte „Bildschirm (VIB-37)“, „Neuzeichnen in Teilen (VIB-37)“, „Retina“ und „Ein Fenster“
