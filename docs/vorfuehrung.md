---
layout: default
title: Vorführung
---

# Vorführung

Ablauf für die Präsentation, etwa 13 Minuten. Jeder Block nennt die Befehle in der Reihenfolge, in der man sie tippt, was man dabei zeigt und was man sagt. Hintergrund zu jedem Teil steht auf den [Themenseiten](index.html#themen), alle Befehle unter [Befehle](befehle.html).

Wer nicht tippen will oder wenn die Zeit knapp wird: `sh demo.sh` führt Nutzer, Dateisystem, Prozesse, Speicher, Treiber, Systemaufrufe und Interrupts in weniger als einer Minute selbst vor (siehe Block 8).

Ganz ohne Tippen geht es mit `vorfuehrung`: Ein Autopilot bedient VibanOS wie eine Präsentation, die Leertaste startet den nächsten Schritt, unten steht die Erklärung dazu (siehe [Autopilot](#autopilot)).

## Vorbereitung

1. Im Ordner `VibanOS/` bauen und mit Netzwerkkarte und umschaltbarer Grafik starten:
   ```sh
   cosmos build
   cosmos run --disk disk.img --nic e1000e -- -vga vmware
   ```
   Oder in der Werkstatt „Bauen und starten“. Das Terminal mit der seriellen Ausgabe danebenlegen, dort erscheint in Block 7 die Zeile von `send`.
2. Die Platte vorher einrichten, damit die Vorführung nicht mit der Ersteinrichtung beginnt: einmal anmelden, als `root` `format` und `ja` tippen, `shutdown`. Einen Nutzer `anna` **nicht** vorher anlegen, das passiert in Block 3. Gibt es ihn schon, Block 3 ohne `useradd` beginnen.
3. Kurz üben: Mit dem deutschen Layout liegen `|`, `<` und `>` auf der Taste `#` (AltGr, allein, mit Umschalt). Die Num-Taste bleibt aus.
4. Die Prozessnummern (PIDs) hängen davon ab, welche Fenster offen sind. Deshalb merken sich die Befehle unten die PIDs in Variablen (`zaehler=$!`). Wo eine PID aus einer Ausgabe abgelesen werden muss, steht das dabei.

## 1. Start und Oberfläche (1,5 Minuten)

Zeigen: Anmeldebildschirm, als `root` anmelden. Das Terminal öffnet sich. Im Dock die Aktivitätsanzeige öffnen und rechts neben das Terminal ziehen, bis sie andockt.

Sagen: VibanOS ist ein eigenes Betriebssystem in C# auf COSMOS 3.0. Es bootet in QEMU über den Bootloader Limine. Die ganze Oberfläche zeichnet VibanOS selbst, im Stil von macOS, und es zeichnet nur neu, was sich ändert. Alles läuft in einer einzigen Kernel-Schleife: Eingaben lesen, Bild zeichnen, einem Prozess die CPU geben. Nur zwei Dateien sprechen COSMOS direkt an, alles andere ist normales C# und lässt sich ohne VM testen.

## 2. Shell und Dateisystem (2 Minuten)

```
help | wc
help | grep Speicher
mkdir projekt
cd projekt
write notiz.txt Hallo aus VibanOS
cp notiz.txt kopie.txt
chmod 600 notiz.txt
ls -l
cd ..
df
```

Zeigen: `help` kennt 84 Befehle, eine Pipe filtert sie. Datei anlegen, kopieren, Rechte setzen, `ls -l` zeigt Besitzer und Rechte. Danach im Dock „Dateien“ öffnen und in `projekt` die Notiz ansehen.

Sagen: Jeder Befehl ist eine eigene Klasse. Die Festplatte ist FAT, das bringt COSMOS mit. FAT kennt keine Rechte, deshalb führt VibanOS sie in einer eigenen Datei und prüft jeden Zugriff, im Terminal wie in der App Dateien, an einer zentralen Stelle (`Vfs.CanAccess`). → [Shell](shell.html), [Dateisystem](dateisystem.html)

## 3. Nutzer und Rechte (2 Minuten)

```
useradd anna
usermod -aG admin anna
users
su anna
ls /home/root
shutdown
sudo ls /system
su
```

Nach `useradd` ein Passwort für anna tippen, nach `sudo` dasselbe noch einmal, nach dem letzten `su` das Passwort von root.

Zeigen: anna darf nicht in den Home-Ordner von root („Zugriff verweigert“). Obwohl sie in `admin` ist, darf sie `shutdown` nicht: Die Meldung sagt „Keine Berechtigung ohne sudo“. Mit `sudo` und ihrem Passwort darf sie für genau einen Befehl in den Systemordner.

Sagen: Passwörter stehen nur als Hash mit Salt auf der Platte. Rechte hängen an Gruppen, und wie unter Linux und macOS gelten sie für Administratoren erst mit `sudo`. → [Nutzer und Rechte](nutzer-und-rechte.html)

## 4. Prozesse und Scheduler (2 Minuten)

```
start counter
zaehler=$!
start clock
uhr=$!
ps
ps
block $zaehler
ps
unblock $zaehler
signal $zaehler USR1
ps
context $zaehler
```

Zeigen: Zweimal `ps`, die Schritte wachsen bei allen gleich (Round Robin), die Prozesse stehen auch in der Aktivitätsanzeige. Ein blockierter Prozess bleibt stehen. Nach dem Signal USR1 beginnt `counter` wieder bei 1. `context` zeigt den eigenen Stack (256 KB) und die gesicherten Register.

Sagen: Jeder Prozess hat einen eigenen Thread mit eigenem Stack, sein Zähler ist eine lokale Variable und übersteht jeden Wechsel. Wer drankommt, entscheidet VibanOS, den Austausch der Register macht COSMOS. Die Prozesse geben die CPU freiwillig ab (kooperativ). → [Prozesse](prozesse.html)

## 5. Speicher (2,5 Minuten)

```
mem
alloc $zaehler 2
pagetable $zaehler
translate $zaehler 0x1010
translate $zaehler 20000
fragtest
memdemo
memlog
```

Zeigen: Die Seitentabelle von `counter`, die Übersetzung einer Adresse in vier Schritten, ein Page Fault bei einer Seite, die der Prozess nicht hat. `fragtest` vergleicht First, Best und Worst Fit an derselben Folge, die Buchstaben sind die Blöcke, Punkte die Lücken. `memdemo` spielt erlaubte und verbotene Zugriffe durch, Prozess B wird bei seiner Schutzverletzung beendet.

Sagen: Der Speicher ist ein simuliertes RAM von 1 MB in 256 Rahmen. Darauf laufen Paging, Blöcke variabler Größe mit Fragmentierung und Speicherschutz mit Rechten je Seite und gemeinsamem Speicher. → [Speicherverwaltung](speicherverwaltung.html)

## 6. Deadlocks und Nachrichten (2 Minuten)

```
deadlock demo
locks
deadlock check
kill <zweite PID aus deadlock demo>
deadlock check
ipcdemo sync
```

Zeigen: Nach `deadlock demo` hält jeder Prozess ein Betriebsmittel und wartet auf das andere, `locks` zeigt Besitzer und Warteschlange. `deadlock check` findet den Zyklus. `kill` beendet einen, VibanOS gibt seine Betriebsmittel frei, der andere läuft weiter. Bei `ipcdemo sync` scheitert das asynchrone Senden an der vollen Mailbox, das synchrone wartet, bis Pong abholt.

Sagen: Gefunden wird der Deadlock mit der Reduktion des Betriebsmittelgraphen. Mit `banker on` ließe der Banker-Algorithmus ihn gar nicht erst entstehen. → [Synchronisation](synchronisation.html)

Wenn Zeit ist: `banker on`, `deadlock demo`, ein paarmal `ps` (der zweite wartet, bis der erste fertig ist), `banker off`.

Anschaulicher zeigt es die App Philosophen im Dock: fünf Prozesse an einem Tisch, die Gabeln sind Betriebsmittel. „Deadlock erzwingen“ lässt jeden zur linken Gabel greifen, der Tisch wird rot, und `deadlock check` im Terminal findet denselben Zyklus. „Auflösen“ beendet einen, die anderen essen weiter. Mit dem Schalter „Banker-Algorithmus“ entsteht beim nächsten „Deadlock erzwingen“ keiner: Einer bekommt seine Gabel nicht, obwohl sie frei ist.

![Deadlock am Tisch der Philosophen](design/philosophen-deadlock.png)

## 7. Treiber, Systemaufrufe, Interrupts, Netzwerk (1,5 Minuten)

```
drivers
send Hallo vom Gast
syscalls
interrupts
interrupts
ifconfig
ping 10.0.2.2
```

Zeigen: Die Zeile von `send` erscheint im Terminal neben QEMU. `syscalls` zeigt, welche Aufrufe nur im Kernelmode gehen. Der Zähler des Timers wächst zwischen den beiden `interrupts` um rund 100 je Sekunde. `ping` bekommt Antwort von QEMU.

Sagen: Der COM1-Treiber spricht die Ports der seriellen Schnittstelle direkt an. Alle Kernfunktionen gehen über eine Tabelle von Systemaufrufen mit Modusprüfung. Der Timer-Interrupt kommt alle 10 ms und ist die Uhr für `sleep`, `uptime` und Zeitscheiben. → [Treiber und Interrupts](treiber-und-interrupts.html), [Netzwerk](netzwerk.html)

## 8. Skripte und Abschluss (1 Minute)

```
kill $zaehler
kill $uhr
sh demo.sh
```

Zeigen: Das eingebaute Skript zählt herunter und führt die Teile von vorn noch einmal selbst vor, jeder Befehl erscheint wie getippt. In der Eingabezeile steht, in welcher Zeile es ist. Danach F8 drücken (Sitzung sperren), entsperren, zum Schluss `shutdown`.

Sagen: Skripte kennen Variablen, `if`, `for` und `sleep`, und sie laufen in Schritten, sodass die Oberfläche bedienbar bleibt. Escape bricht ab. `sh -p demo.sh` zeigt den Text. → [Skripte](skripte.html)

## Autopilot

`vorfuehrung` startet die eingebaute Vorführung für den Vortrag. Der Mauszeiger fährt flüssig zu seinen Zielen und klickt, Befehle erscheinen im Terminal, als würden sie getippt. Unten steht eine Tafel mit Überschrift, Erklärung und Fortschritt.

Der Ablauf hat 46 Schritte in fünf Teilen und ein Danke:

| Schritte | Sprecher | Teil |
| -- | -- | -- |
| 1 bis 3 | Antonio | Willkommen, Grundlage auf COSMOS 3 (App Info), Selbsttest und Werkstatt |
| 4 bis 6 | Antonio | Schreibtisch und Fenster mit Animationen, Fenster andocken, Bildschirm und Einstellungen |
| 7 bis 9 | Antonio | App Dateien, Dateirechte wie Unix, Pipes und Umleitung |
| 10 bis 14 | Antonio | Prozesse mit eigenem Stack, Kontextwechsel, Timer-Interrupt, Signale, Netzwerk |
| 15 bis 19 | Antonio | Die speisenden Philosophen: Deadlock, Auflösen, Banker-Algorithmus, Zusammenfassung mit Aufräumen |
| 20 bis 25 | Niclas | Fenstergröße, Ordner kopieren und löschen, Umbenennen und Löschen in Dateien, Skripte, Nutzer und Gruppen, Nutzer anlegen und löschen |
| 26 bis 35 | Basti | Texteditor, Speicher, Seitentabelle, Blöcke variabler Größe, externe Fragmentierung, Kompaktieren, First/Best/Worst Fit, Speicherschutz, Protokoll der Verstöße, automatische Prüfung |
| 36 bis 41 | Finn | Treiber und Ports (`drivers`, `inb`, `beep`), serielle Schnittstelle (`send`), Systemaufrufe (`strace`), Mitteilungen (`notify`), Suche mit Strg+Leertaste (rechnet, öffnet die Schlange), eine kurze Runde Schlange |
| 42 bis 45 | Vicken | Scheduling (`sched`, `schedtest`), Kommunikation zwischen Prozessen (`ipcdemo async`), Rechte der Systemaufrufe (`syscalls`), Sperre und Hintergrund |
| 46 | alle | Danke und Fragen |

Neue Teile kommen vor das Danke in `Autopilot.Show` (`Gui/Autopilot.cs`), die Stelle ist dort markiert. Jeder Teil beginnt mit einem Kommentar und `sprecher <Name>` und räumt am Ende auf (Apps zu, gestartete Prozesse beendet, Dateien gelöscht), damit der nächste auf einem sauberen Schreibtisch beginnt. Deshalb lässt sich auch mitten in einem Teil einsteigen: `vorfuehrung 20` beginnt bei Niclas, `vorfuehrung 26` bei Basti, `vorfuehrung 36` bei Finn, `vorfuehrung 42` bei Vicken.

![Vorführung mit Autopilot](design/vorfuehrung.png)

| Taste | Wirkung |
| -- | -- |
| Leertaste, Pfeil rechts oder runter, Bild ab, Eingabe | nächster Schritt. Mitten in einem Schritt: den Rest sofort erledigen |
| Escape | Vorführung beenden |
| Maus bewegen | Solange der Autopilot auf die Leertaste wartet, übernimmt die echte Maus. Der nächste Schritt fährt von dort los |

Ein Presenter mit Weiter-Taste funktioniert also auch. `vorfuehrung 15` beginnt beim 15. Schritt (den Philosophen), `vorfuehrung mein.txt` liest einen eigenen Ablauf. Liegt im aktuellen Ordner eine Datei `vorfuehrung.txt`, geht sie dem eingebauten Ablauf vor. Mit dem Netzwerk-Schritt am besten mit `--nic e1000e` starten, sonst meldet `ping` nur, dass es keine Karte gibt.

Eine Ablaufdatei hat eine Anweisung je Zeile, `#` leitet einen Kommentar ein:

| Anweisung | Wirkung |
| -- | -- |
| `schritt <Überschrift>` | neuer Schritt. Alles darunter gehört zu ihm |
| `text <Erklärung>` | Erklärung auf der Tafel, mehrere Zeilen werden verbunden. Es passen zwei Zeilen |
| `zeige <ziel>` | Zeiger zum Ziel fahren |
| `klick <ziel>` | hinfahren und klicken |
| `ziehe <ziel> nach <ziel>` | mit gedrückter Taste von einem Ziel zum anderen |
| `tippe <text>` | Text tippen, wohin gerade die Tastatur geht |
| `befehl <text>` | Terminal nach vorn holen, Befehl tippen, Eingabe drücken und warten, bis er fertig ist |
| `taste <name>` | eine Taste: `enter`, `escape`, `tab`, `leertaste`, `links`, `rechts`, `hoch`, `runter`, `entf`, `suche` (wie Strg+Leertaste) |
| `warte <sekunden>` | warten, auch `0.5` |
| `sprecher <Name>` | wer ab dem nächsten Schritt vorträgt, nur in der Vortragsansicht zu sehen |
| `notiz <Stichpunkt>` | ein Stichpunkt zum Schritt für die Vortragsansicht, eine Zeile je Stichpunkt |

Ziele: `dock <app>`, `titel <app>`, `schliessen <app>`, `minimieren <app>`, `zoomen <app>`, `ecke <app>` (unten rechts, zum Größerziehen), `knopf <app> <name>`, `rand links|rechts|oben|unten`, `mitte`, `uhr` (Uhr in der Menüleiste, öffnet und schließt die Mitteilungszentrale). Apps heißen wie im Dock, klein und ohne Umlaute: `dateien`, `terminal`, `editor`, `aktivitaet`, `einstellungen`, `info`, `philosophen`, `schlange`. Knöpfe der App Philosophen: `deadlock`, `aufloesen`, `banker`. Knopf der App Schlange: `start`. Knöpfe des Texteditors: `neu`, `sichern`. In der App Dateien: `umbenennen`, `loeschen` und jede sichtbare Zeile mit ihrem Namen (`knopf dateien notiz.txt`). Die Knöpfe erscheinen erst nach der Wahl einer Zeile, eine Zeile außerhalb der Liste blättert die App erst her. Auf so ein Ziel wartet der Autopilot bis zu einer Sekunde, erst dann überspringt er es. Ein Fehler in der Datei meldet die Zeile, bevor etwas passiert.

```
schritt Prozesse
text Jeder Prozess hat einen eigenen Stack. Die Aktivitätsanzeige zählt mit.
klick dock aktivitaet
ziehe titel aktivitaet nach rand rechts
befehl start counter
warte 1
```

## Vortrag mit Beamer und Vortragsansicht

VibanOS läuft auf dem Beamer, auf dem Mac stehen Sprecher, Stichpunkte und was als Nächstes kommt.

1. Beamer als zweiten Bildschirm anschließen (nicht spiegeln).
2. In der Werkstatt den Haken „Vortrag mit Beamer“ setzen und den Branch starten. Die Werkstatt startet VibanOS im Fenster in der Größe des Beamers (VMware-Grafik) und öffnet auf dem Mac die Vortragsansicht (http://127.0.0.1:5099/vortrag, oben rechts in der Werkstatt verlinkt).
3. Das Fenster von QEMU auf den Beamer ziehen und dort Cmd+F drücken (Vollbild).
4. In VibanOS als root anmelden und `vorfuehrung` tippen.

Weiter geht es mit Leertaste oder Eingabe, wahlweise im Fenster von QEMU oder in der Vortragsansicht: Die schickt die Taste über QMP an QEMU (`send-key`), der Mac kann also vorn bleiben. „Beenden“ in der Vortragsansicht schickt Escape. Die Ansicht zeigt den Schritt mit Sprecher und Stichpunkten groß, daneben, wer als Nächstes dran ist (beim Wechsel gelb hervorgehoben), den Text auf dem Beamer und zwei Uhren: seit Beginn und in diesem Schritt.

So kommt das zusammen: Zu jedem Schritt schreibt VibanOS eine Zeile `[Vortrag] {"schritt":3,"von":36,"titel":…,"sprecher":…,"notizen":[…],"weiter":…}` auf die serielle Schnittstelle (`Hardware.Log`, nur ASCII, Umlaute als `\u00fc`), am Ende `[Vortrag] {"ende":true}`. QEMU gibt sie über `-serial stdio` an die Werkstatt, die sie aus dem Log nimmt und unter `/api/vortrag` bereitstellt. Ohne Werkstatt geht es auch: Die Zeilen stehen dann in der seriellen Ausgabe von `cosmos run`.

## Wenn etwas schiefgeht

- **Ein Befehl meldet einen Fehler:** Die Meldung sagt meist, was fehlt (`Aufruf: …`). Mit Pfeil auf zurückholen und korrigieren.
- **Ein Prozess hängt oder es laufen zu viele:** `ps`, dann `kill <pid>`.
- **Keine Antwort auf `ping` oder `net0` gestoppt:** Ohne `--nic e1000e` gestartet. Block 7 ohne Netzwerk zeigen.
- **Das System hängt:** Die serielle Ausgabe neben QEMU zeigt den Fehler. QEMU neu starten und mit `sh demo.sh` weitermachen.
- **Die Zeit wird knapp:** Blöcke 2 bis 5 durch `sh demo.sh` ersetzen und nur Block 6 von Hand zeigen, den deckt das Skript nicht ab.
