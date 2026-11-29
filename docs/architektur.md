# Architektur von VibanOS

VibanOS ist ein Kernel in C# auf COSMOS 3.0 (Generation 3: .NET 10, übersetzt mit NativeAOT, Start über den Bootloader Limine per BIOS oder UEFI). Dieses Dokument zeigt, welche Teile es gibt, wie sie zusammenhängen und wo welche Aufgabe aus Linear ihren Platz hat.

## Überblick

```mermaid
flowchart TD
    K[Kernel.cs<br>COSMOS-Einstieg] --> D[Gui/Desktop<br>Fenster, Dock, Anmeldung]
    K --> OS[Core/OS<br>Boot und Tick]
    D --> T[Gui/TerminalWindow]
    T --> SH[Shell<br>Befehle als Klassen]
    SH --> SC[Syscalls<br>Schnittstelle mit Modusprüfung]
    SH --> FS[FileSystem/Vfs]
    SH --> U[Users<br>Nutzer, Gruppen, Rechte]
    OS --> P[Processes<br>Prozesse und Scheduler]
    OS --> I[Interrupts<br>Timer, Signale]
    P --> M[Memory<br>Rahmen und Seitentabellen]
    P --> IPC[Ipc und Sync<br>Mailbox, Mutex, Semaphore]
    SC --> M
    SC --> HW[Platform/Hardware<br>Festplatte, Ports, Ein und Aus]
    SH --> HW
    DR[Drivers<br>Treiberverwaltung, COM1] --> HW
    D --> G[Graphics/Surface<br>Zeichenfläche]
    G --> DT[Design/Tokens]
```

## Die Kernel-Schleife

COSMOS ruft erst `Kernel.BeforeRun()` auf (Festplatte einhängen, Teilsysteme starten, Bildschirm holen) und dann `Kernel.Run()`. Darin läuft die Schleife von VibanOS, bis das System stoppt. Ein Durchlauf (`Kernel.Frame`) macht drei Dinge:

1. Tastatur und Maus lesen und an `Desktop` weiterreichen.
2. `Desktop.Frame()`: Hat sich etwas geändert, werden die geänderten Bereiche neu gezeichnet und angezeigt.
3. `OS.Tick()`: Timer-Tick zählen, dann bekommt ein bereiter Prozess die CPU, bis er sie abgibt (siehe [Prozesse und Kontextwechsel](#prozesse-und-kontextwechsel)).

Danach pausiert die Schleife 10 ms, damit sie die CPU nicht ständig voll auslastet. Hat der Durchlauf selbst schon so lange gebraucht, weil er ein großes Stück neu gezeichnet hat, entfällt die Pause. Sie entfällt auch, wenn ein Prozess dran war und der Wechsel zu ihm schon gedauert hat: COSMOS vollzieht ihn erst beim nächsten Interrupt, spätestens nach 10 ms. Scheitert ein Durchlauf mit einer Ausnahme, steht die Meldung im Terminal und im seriellen Protokoll, und es geht weiter. Erst nach drei Fehlern in Folge gibt der Kernel auf, COSMOS zeigt den Fehler dann an und hält an.

Daraus folgt die wichtigste Regel für alles, was im Kernel läuft (Shell-Befehle, Fenster, Treiber): **Nichts darf blockieren.** Kein `Console.ReadLine`, keine Warteschleifen. Ein Befehl, der eine Antwort braucht, nutzt `shell.Ask(...)`. Ein Befehl, der lange arbeiten kann (`rm -r`, `cp -r`), startet mit `shell.Start(...)` einen `Job` (`Shell/Shell.cs`): `OS.Tick` macht je Durchlauf einen Schritt davon, höchstens eine Dateioperation. Bis er fertig ist, steht sein Fortschritt in der Eingabezeile, die Shell nimmt keine Befehle an und Escape bricht ab. Prozesse dürfen dagegen Schleifen haben und mitten im Programm warten, sie haben einen eigenen Stack. Ein Prozess, der lange rechnet, gibt aber regelmäßig mit `Yield()` die CPU ab, sonst steht die Oberfläche.

## Prozesse und Kontextwechsel

Jeder Prozess läuft in einem eigenen Kontext (`Processes/Context.cs`): einem eigenen Thread mit eigenem Stack (256 KB) und eigenen Registern. Sein Programm steht in `Process.Run()` und ist gewöhnlicher Code mit Schleifen, Unterprogrammen und lokalen Variablen. Gibt der Prozess die CPU ab, bleibt er mitten darin stehen. Den Wechsel selbst erledigt COSMOS: Seine Interrupt-Routine legt alle Register des Threads auf dessen Stack, merkt sich den Stackzeiger und lädt die des nächsten. Der Befehl `context <pid>` zeigt den Stack und die gesicherten Register eines Prozesses.

Wer wann läuft, bestimmt weiter VibanOS. **Es läuft immer genau einer:** der Kernel (Schleife, Shell, Oberfläche) oder ein Prozess. `ProcessManager.Tick()` lässt den Scheduler (`IScheduler.PickNext`) einen bereiten Prozess wählen und übergibt ihm die CPU wie einen Staffelstab (`Context.SwitchTo`). Der Kernel steht so lange, bis der Prozess sie zurückgibt. Deshalb braucht der übrige Code keine Sperren gegen gleichzeitige Zugriffe, und der Ablauf ist auf dem PC (`tools/Preview`) derselbe wie unter COSMOS.

Ein Prozess gibt die CPU auf drei Wegen ab:

- `Yield()`: Er bleibt bereit und läuft hinter dem Aufruf weiter, sobald der Scheduler ihn wieder wählt.
- `OS.Processes.Block(p)`: Er ist blockiert, bis ihn `OS.Processes.Unblock(p)` weckt. Blockiert sich der laufende Prozess selbst, kehrt `Block` erst nach dem Wecken zurück. Von außen (Befehl `block`) bekommt der Prozess nur keine CPU mehr.
- Ende von `Run()` oder ein Fehler: Der Prozess ist beendet, in `Output` steht bei einem Fehler `Abbruch: ...`.

Wer auf etwas wartet (VIB-8, VIB-13), blockiert sich und prüft nach dem Wecken erneut, ob es da ist: `while (!mutex.Lock(Id)) Yield();`. `Mutex.Lock` und `Semaphore.Wait` setzen den Zustand `Blocked` schon selbst, `Unlock` und `Signal` wecken den ersten Wartenden. Ein blockierendes `Receive` (VIB-13, noch offen) geht genauso: `Block` aufrufen, solange die Mailbox leer ist. `Send` muss den Empfänger dann mit `Unblock` wecken, das tut es heute noch nicht. `Block` gibt die CPU auch ab, wenn der Prozess schon blockiert war, die Schleife dreht sich also nie leer.

Wird ein Prozess beendet, während er wartet (`kill`, Signal Term, Systemaufruf `exit`), bekommt er die CPU beim nächsten `Tick` ein letztes Mal: `Yield` wirft dort `ProcessKilled`, seine `finally`-Blöcke laufen, sein Stack ist abgebaut. Prozesse fangen `ProcessKilled` nicht ab. Tut es einer doch und wartet weiter, bleibt sein Thread für immer stehen, das System läuft weiter. Der frei gewordene Kontext geht an den nächsten neuen Prozess, weil COSMOS 3.0.99 den Stack eines beendeten Threads nicht freigibt. Mehr als 64 Prozesse gibt es nicht zugleich (`ProcessManager.MaxProcesses`).

Das Fenster einer App (`AppProcess`) hat kein eigenes Programm (`Process.Passive`). Es steht in der Prozessliste, und der Scheduler zählt ihm seinen Anteil, einen Kontext bekommt es aber nicht: `Tick` überspringt den Wechsel und meldet `false`.

Den Timer zählt der echte Timer-Interrupt (VIB-14): `OS.Boot` meldet über `Hardware.StartTimer` bei `TimerManager` von COSMOS einen Rückruf alle 10 ms an, der nur `InterruptManager.TimerTicks` erhöht. Der Rückruf läuft im Interrupt, er darf nichts ausgeben, nichts anlegen und keine Liste anfassen. `uptime`, `sleep` und `slice` rechnen mit `TimerTicks`, nicht mit den Durchläufen der Kernel-Schleife (`OS.Ticks`). Meldet COSMOS keinen Timer, zählt `OS.Tick` ihn wie früher je Durchlauf, und die drei Befehle sagen, dass es ohne Timer nicht geht.

COM1 wird weiter abgefragt. Eine eigene IRQ-Leitung wie IRQ4 lässt sich über die öffentliche Schnittstelle von COSMOS 3.0.99 nicht anmelden: Interrupt-Quellen bekommt nur ein Treiber für ein Gerät, das COSMOS beim Start meldet (PS/2, PCI, virtio), COM1 gehört nicht dazu, und die Klassen dafür (`PlatformBus`, `IoApicLineRouting`) sind `internal`. Denkbar wäre ein `UnsafeAccessor` darauf wie bei den Ports (VIB-9), dafür bräuchte es aber auch den internen Handler-Typ `IrqDelegate`, und prüfen ließe es sich nur in der VM.

Grenzen, die man kennen muss:

- **Die Zeitscheibe endet nur freiwillig.** Ein Prozess behält die CPU, bis er sie abgibt. Erzwungene Zeitscheiben hießen, einen Thread mitten in einem Kernaufruf anzuhalten. Dafür muss erst jeder Zugriff auf gemeinsame Daten geschützt sein (VIB-11, VIB-14). Ein Scheduler aus VIB-15 entscheidet deshalb, wer als Nächster drankommt und wie viele Abgaben lang (`Quantum`), nicht wie viele Millisekunden. Mit `slice` (VIB-14) zählt der Timer mit: `Yield` kehrt dann sofort zurück, bis der Prozess so viele Timer-Interrupts lang dran war. Wer blockiert, gibt trotzdem sofort ab.
- **Der Wechsel zu einem Prozess dauert bis zu 10 ms.** Der Kernel läuft im Leerlauf-Thread von COSMOS, und der gibt die CPU erst beim nächsten Interrupt ab. Zurück zum Kernel geht es sofort. Solange Prozesse mit eigenem Programm bereit sind, braucht ein Durchlauf der Kernel-Schleife also bis zu 10 ms länger, auch beim Ziehen eines Fensters. Ein Fenster ohne eigenes Programm kostet keinen Wechsel, belegt aber wie bisher seinen Platz in der Reihe: Ist es dran, macht der Kernel seine Pause von 10 ms, auch wenn ein Prozess mit Programm bereit ist. Bei Round Robin kommt ein Prozess neben drei Fenstern also nur in jedem vierten Durchlauf dran.
- **Jeder Wechsel schreibt ins serielle Protokoll.** COSMOS 3.0.99 meldet jedes Warten und Wecken mit einer Zeile `[LowLevelMonitor]`, mit laufenden Prozessen sind das über tausend Zeilen je Sekunde. Abschalten lässt sich das nicht, die Werkstatt blendet die Zeilen aus.
- **Kein eigener Wechsel in Assembler.** Der Garbage Collector durchsucht nur Stacks, die bei COSMOS angemeldet sind.
- `Hardware.InspectThread` liest dafür den Scheduler von COSMOS aus. Der ist dort als experimentell markiert (`COSMOS0001`), nach einem Update von COSMOS zuerst hier nachsehen.

## Zwei Schichten

- **COSMOS-abhängig** sind nur `Kernel.cs` und `Platform/Hardware.cs`.
- **Alles andere** ist normales C# und läuft auch auf einem gewöhnlichen PC. `tools/Preview` nutzt das: Es fährt das System ohne VM hoch, prüft die Grundfunktionen und speichert Bildschirmfotos.

Wer neue Hardware anspricht, ergänzt eine Methode in `Hardware` (und in der Attrappe in `tools/Preview/Program.cs`), statt COSMOS-Klassen quer durch den Code zu verwenden.

## Festplatte und Dateien

`Hardware.MountDisk()` hängt beim Start die erste FAT-Partition unter `/mnt` ein. Danach arbeitet der ganze Code mit den normalen .NET-Klassen `File` und `Directory`, `Vfs` kümmert sich um Pfade und Rechte. Auf der Platte liegen `system/` (die Nutzerdatei, nur für Administratoren) und `home/<name>/`.

Zwei Eigenheiten von FAT prägen die Rechteprüfung in `Vfs.CanAccess`: Groß- und Kleinschreibung zählt nicht, und jeder lange Name hat einen zweiten, kurzen (aus `system` wird `SYSTEM~1`), unter dem dieselbe Datei erreichbar ist. Deshalb vergleicht die Prüfung ohne Rücksicht auf die Schreibweise, und Pfade mit `~` sind Administratoren vorbehalten. Wer die Prüfung für VIB-18 ausbaut, muss beides erhalten.

Die Nutzerdatei wird nie an Ort und Stelle überschrieben. `UserManager.Save()` schreibt sie vollständig nach `users.txt.new` und benennt sie dann um. Scheitert das Schreiben, bleibt die bisherige Datei gültig. Eine leere Nutzerdatei hieße beim nächsten Start Ersteinrichtung, also `root` ohne Passwort. Aus demselben Grund führt ein Lesefehler nicht zur Ersteinrichtung: `UserManager.LoadError` bleibt gesetzt, die Datei wird nicht überschrieben, und der Anmeldebildschirm lässt niemanden hinein.

`mv` und `rm` fassen nichts an, auf dessen festen Pfad sich das System verlässt (`Vfs.IsFixed`: die Wurzel, `system` samt der Nutzerdatei darin, `home` und die Home-Ordner der Nutzer). Das gilt auch für Administratoren: Ohne die Nutzerdatei begänne der nächste Start mit der Ersteinrichtung. Andere Ordner in `home`, etwa ein dort mit „Neuer Ordner“ angelegter, sind nicht fest, sonst würde sie niemand wieder los. Dasselbe gilt für eine Datei, die an der Stelle eines Home-Ordners liegt. `mv` verschiebt außerdem keinen Ordner in sich selbst und nicht den Ordner, in dem die Shell steht. Die Dateibefehle nehmen genau so viele Namen, wie sie brauchen (`rm` einen, `cp` und `mv` zwei): Ein Name mit Leerzeichen ohne Anführungszeichen zerfiele sonst still in mehrere, und `rm Neuer Ordner` löschte „Neuer“. `cp` und `mv` überschreiben nichts und lehnen ab, wenn Quelle und Ziel derselbe Pfad sind. Dabei zählt die Schreibweise nicht, weil sie auf FAT nicht zählt: `mv a.txt A.txt` träfe dieselbe Datei. Einen Ordner verschiebt `mv` auch nicht über einen Pfad mit `~`: Unter seinem Kurznamen (`daten` ist auch `DATEN~1`) erkennen diese Prüfungen denselben Ordner nicht wieder, und der Treiber ließe einen Ordner, der in sich selbst geschoben wird, verschwinden. Pfade setzt `Vfs.Combine` zusammen, denn die Wurzel endet als einziger Ordner schon mit dem Trenner.

`rm -r` und `cp -r` arbeiten in Schritten (`RemoveJob`, `CopyJob` in `Shell/Commands/FileCommands.cs`), weil ein großer Ordner die Kernel-Schleife sonst lange anhielte: je Durchlauf einen Ordner einlesen, eine Datei oder einen leeren Ordner löschen, einen Ordner anlegen oder 64 KB einer Datei kopieren. Jeder Schritt kostet also einen Durchlauf, mindestens 10 ms, 1000 Dateien brauchen gut zehn Sekunden, die Oberfläche bleibt dabei bedienbar. Erst wird der ganze Ordner eingelesen (`FolderTree`, höchstens 2000 Einträge, damit die Listen den Speicher nicht füllen), dann jeder Eintrag einzeln geprüft, mit `Vfs.CanAccess` und `Vfs.IsFixed`. Ist auch nur einer nicht erlaubt, passiert gar nichts. `rm -r` fragt danach, wie viel es löscht, und prüft vor jedem Löschen noch einmal, denn in der App Dateien kann inzwischen etwas passiert sein. Ordner löscht es nur leer, was inzwischen hineingekommen ist, bleibt mit seinem Ordner stehen. Escape hält es an, was schon gelöscht ist, bleibt gelöscht. `cp -r` überschreibt nichts, kopiert keinen Ordner in sich selbst und nichts Festes: keinen Home-Ordner und nicht den Systemordner, dessen Nutzerdatei sonst jeder lesen könnte. Scheitert ein Schritt oder bricht Escape ab, entfernt es in weiteren Schritten wieder, was es selbst angelegt hat, und nur das. Beide nehmen wie `mv` bei Ordnern keinen Pfad mit `~`, denn unter seinem Kurznamen erkennt `Vfs.IsFixed` den Systemordner nicht. Eine Systemdatei (`Vfs.SystemFile`) löscht `rm` wie die App Dateien erst nach einer Warnung und einem „ja“.

Die App Dateien (`Gui/FilesWindow.cs`) fragt für jeden Ordner und jede Datei dieselbe Prüfung `Vfs.CanAccess` wie das Terminal. Fenster bleiben bei einer Abmeldung offen, deshalb setzt sich Dateien zurück, sobald ein anderer Nutzer angemeldet ist: Sonst sähe er, was sein Vorgänger offen hatte. Die Liste liest sie beim Wechseln des Ordners, bei einem Klick auf die freie Fläche, beim Schließen einer Vorschau, nach „Neuer Ordner“ und wenn sich ein Eintrag nicht öffnen lässt. Nicht bei jedem Zeichnen und nicht bei jedem Klick auf eine Zeile: Der FAT-Treiber von COSMOS merkt sich keine Ordner, jede Dateigröße kostet dort einen eigenen Suchlauf über alle Ordner des Pfads. Aus demselben Grund fragt sie den freien Platz für die Statuszeile nur beim Wechseln des Ordners und nach „Neuer Ordner“ ab, dafür liest der Treiber die ganze Belegungstabelle. Die Vorschau liest höchstens die ersten 8 KB einer Datei (`Vfs.ReadStart`), damit eine riesige Datei nicht den Arbeitsspeicher füllt. Die Statuszeile nennt dann statt der Zeilenzahl den gelesenen Anfang, denn mehr kennt die Vorschau nicht. Lange Zeilen bricht sie um wie das Terminal. Liste und Vorschau blättern getrennt, nach dem Schließen einer Datei steht die Liste, wo sie war. Zur gewählten Zeile blättert die Liste erst beim Zeichnen, denn erst dort steht fest, wie viele Zeilen ins Fenster passen. Ist der gezeigte Ordner inzwischen im Terminal verschoben oder gelöscht worden, geht Dateien nach Hause und sagt es, statt den alten Pfad mit „Neuer Ordner“ wieder anzulegen.

Umbenennen (Knopf „Umbenennen“ oder F2) öffnet ein Eingabefeld in der gewählten Zeile. Pfeil links und rechts bewegen die Einfügemarke, hoch und runter springen an Anfang und Ende, Entf löscht rechts von ihr. Eingabe oder ein Klick daneben übernimmt den Namen, Escape bricht ab. Löschen (Knopf „Löschen“ oder Entf) fragt in der Statuszeile nach, Eingabe bestätigt. Beides prüft dasselbe wie `mv` und `rm`: `Vfs.CanAccess` mit Schreibrecht, nichts aus `Vfs.IsFixed` (Home-Ordner, `system`, die Nutzerdatei), nicht den Ordner, in dem das Terminal steht, und Ordner werden nur leer gelöscht. Ein neuer Name darf kein `~` enthalten, weil FAT ihn mit einem Kurznamen verwechselt, keine Zeichen, die FAT nicht kennt, und nicht nur in der Schreibweise abweichen, denn die zählt auf FAT nicht. Punkte und Leerzeichen am Ende fallen weg wie in `Vfs.Resolve`. Danach liest Dateien die Liste einmal neu, die Auswahl bleibt auf dem neuen Namen oder rückt nach dem Löschen auf die nächste Zeile. Bestätigt wird erst nach einer zweiten Prüfung, denn zwischen Frage und Antwort kann im Terminal etwas passiert sein. Systemdateien, die nicht fest sind, aber vom System gelesen werden (`Vfs.SystemFile`, bisher die `settings.txt` eines Nutzers), lassen sich ändern, aber erst nach einer Warnung mitten im Fenster, die sagt, was ohne sie passiert. Beim Umbenennen kommt sie vor dem Eingabefeld.

Die Einstellungen (`Core/Settings.cs`) stehen je Nutzer in `home/<name>/settings.txt` als Zeilen `schlüssel=wert`. Die Einstellungen-App schreibt die Datei nach jeder Änderung, `Desktop.OnKey` lädt sie direkt bei der Anmeldung und bei jedem Nutzerwechsel mit `su` oder `login` und stellt bei der Abmeldung die Grundwerte wieder her, damit niemand sein Passwort mit der Tastaturbelegung des Vorgängers tippt. Das geschieht bewusst dort und nicht beim Zeichnen: Eine gespeicherte Auflösung schaltet den Bildschirm um, und der bekommt dabei einen neuen Puffer. Fehlt die Datei oder ein Eintrag, gilt der Grundwert. Die Auflösung steht nur in der Datei, wenn der Nutzer eine gewählt hat. Die Tastatur stellt allein `Settings.ApplyKeyboard` um: auf die Belegung des Nutzers, aber auf die deutsche, solange das Terminal ein Passwort abfragt. Am Anmeldebildschirm gilt immer die deutsche, und ein mit US-Belegung gesetztes Passwort passte dort sonst nicht mehr.

Im Home-Ordner darf bisher jeder schreiben (Dateirechte kommen mit VIB-18), die Datei ist also keine vertrauenswürdige Quelle. `Settings.Load` liest deshalb höchstens 1 KB, wirft nie und übernimmt nur, was auch die Einstellungen-App zur Wahl stellt: eine Akzentfarbe aus `Settings.Accents` und eine Auflösung, die die Grafikkarte gerade anbietet und die `Settings.Usable` zulässt. Eine andere Zahl aus der Datei erreicht die Grafikkarte nie.

Eine neue, leere Platte hat weder Partitionstabelle noch Dateisystem. Der Befehl `format` ruft `Hardware.FormatDisk()` auf: MBR-Partitionstabelle, eine Partition, FAT (COSMOS wählt je nach Größe FAT12, FAT16 oder FAT32), einhängen. Er arbeitet nur, wenn das erste Megabyte der Platte leer ist, und überschreibt deshalb keine vorhandenen Daten. `shutdown` und `reboot` hängen die Platte vorher aus, erst das sichert alle Schreibvorgänge.

## Wo liegt was

| Aufgabe | Ordner | Steht schon | Offen |
| -- | -- | -- | -- |
| VIB-1 Shell-Befehle | `Shell/` | `Command`, `Shell`, `CommandList`, alle sechs Grundbefehle | Fertig bis auf Feinschliff |
| VIB-2 Dateisystem | `FileSystem/`, `Shell/Commands/FileCommands.cs`, `Platform/` | `Vfs` (Pfade, Rechteprüfung), Einhängen der Festplatte unter `/mnt`, `format` für eine leere Platte, `ls`, `cd`, `pwd`, `mkdir`, `touch`, `cat`, `write`, `rm`, `cp`, `mv`, `df`, `rm -r` und `cp -r` in Schritten, Verzeichnis im Prompt, die App Dateien (`Gui/FilesWindow.cs`) mit Umbenennen und Löschen, Einstellungen je Nutzer in `home/<name>/settings.txt`, Anleitung im README | Duplizieren in der App Dateien |
| VIB-3 Multitasking | `Processes/` | `Process`, `ProcessManager`, `Context` (echter Kontextwechsel: eigener Stack und eigene Register je Prozess), Round Robin, `counter`/`clock`/`busy`, `ps` mit Ausgabe, `start`, `kill`, `block`, `unblock`, `context` | Erzwungene Zeitscheiben (braucht VIB-11 und VIB-14) |
| VIB-4 Dokumentation | `docs/` | dieses Dokument, Designsheet | Themenseiten, `befehle.md`, Vorführ-Skript |
| VIB-5 Rahmentabellen | `Memory/` | `PhysicalMemory`, `FrameTable`, `PageTable`, Übersetzung, Page Fault, `mem`, `frames`, `alloc`, `pagetable`, `free`, `translate` | Fertig |
| VIB-6 Fragmentierung | `Memory/` | gemeinsamer simulierter RAM | Blockverwaltung, First/Best/Worst Fit, Kennzahlen, Befehle |
| VIB-7 Speicherschutz | `Memory/` | Rechte pro Seite, geprüftes `ReadByte`/`WriteByte`, Protokoll, Prozess endet bei Verstoß | `protect`, `peek`, `poke`, `memlog`, `memdemo`, gemeinsamer Speicher |
| VIB-8 Deadlocks | `Sync/` | `Mutex`, `Semaphore` mit Warteschlange und Blockieren, beendete Prozesse werden übersprungen | Verzeichnis aller Sperren (Freigabe beim Beenden), Ressourcenverwaltung, Erkennung, Banker, Demos, Befehle |
| VIB-9 Ports | `Drivers/`, `Platform/` | `Driver`, `DriverManager`, `Hardware.In`/`Out`, COM1-Treiber (115200 Baud wie das Protokoll von COSMOS), `drivers` | PC-Speaker, `driver start/stop`, `inb`, `outb`, `beep` |
| VIB-10 Senden und Empfangen | `Drivers/SerialDriver.cs` | `SendMessage`, `ReadByte`, `send` | Empfangspuffer, `receive`, `chat`, Prüfsumme |
| VIB-11 Systemaufrufe | `Syscalls/` | `SyscallNumber`, `SyscallTable`, `Syscall.Invoke`, Protokoll, neun Aufrufe, `syscalls`; `echo`, `time`, `shutdown`, `reboot` laufen darüber | `strace`, `syscall`, `Read`, `OpenFile` |
| VIB-12 Syscall-Berechtigungen | `Syscalls/`, `Processes/` | `ProcessMode`, `KernelOnly` je Aufruf, Ablehnung mit Fehlercode und Protokoll | `mode`, `runas`, `seclog` |
| VIB-13 Kommunikation | `Ipc/` | `Message`, `Mailbox` je Prozess, asynchrones `Send`, `TryReceive` | `SendSync`, blockierendes `Receive`, Demos, Befehle |
| VIB-14 Interrupts | `Interrupts/` | `InterruptManager` mit Zählern, echter Timer-Interrupt (IRQ0 über `TimerManager`, alle 10 ms), `Signal`, `Process.OnSignal` (Stop, Cont, Term, eigener Handler für USR1 beim Zähler), Zeitscheiben über Yield hinweg, `interrupts`, `uptime`, `sleep`, `signal`, `slice` | IRQ4 für COM1 (geht nicht über die öffentliche Schnittstelle von COSMOS 3.0.99, siehe unten) |
| VIB-15 Scheduling | `Processes/Scheduler.cs` | `IScheduler`, Round Robin mit Quantum, Statistikfelder am Prozess | FCFS, SJF, Prioritäten, Befehle, Vergleich |
| VIB-16 Mehrere Anwender | `Users/`, `Gui/LoginScreen.cs` | `User`, `UserManager`, Hash mit Salt, `users.txt`, Anmeldebildschirm mit Ersteinrichtung (Passwort zweimal) und Sperre nach drei Fehlversuchen, Nutzerwahl per Klick auf das Nutzerbild, dort legt jeder ohne Bestätigung einen normalen Nutzer (Gruppe `users`) an, Home-Verzeichnis, `whoami`, `users`, `useradd`, `userdel`, `passwd`, `su`, `login`, `logout` | Fertig bis auf Feinschliff |
| VIB-17 Rechteverwaltung | `Users/`, `Shell/Commands/GroupCommands.cs` | `Group`, `Permission`, `HasPermission`, `Allowed`, `Command.Required`, `system/groups.txt`, Standardgruppen `admin` und `users`, abgesichert: `shutdown`, `reboot`, `useradd`, `userdel`, `format`, `kill` und `alloc` bei fremden Prozessen, der Systemordner; `groups`, `groupadd`, `groupdel`, `usermod -aG/-rG`, `perms`, `sudo` | Rechte einer Gruppe per Befehl ändern |
| VIB-18 Zugriffsbeschränkung | `FileSystem/Vfs.cs` | `Vfs.CanAccess` als zentrale Prüfung, alle Dateibefehle rufen sie auf. Der Ordner `system/` ist schon Administratoren vorbehalten, alles andere steht noch jedem offen | Metadaten, `chmod`, `chown`, `ls -l` |

## So fügst du etwas hinzu

**Einen Shell-Befehl:** Klasse von `Command` ableiten, `Name`, `Description` und `Execute` schreiben, in `Shell/CommandList.cs` eine Zeile ergänzen. Ausgaben gehen über `shell.WriteLine(...)` und `shell.Error(...)`. Braucht der Befehl ein Systemrecht, `Required` überschreiben. Beispiele stehen in `Shell/Commands/`.

**Einen Prozess:** Klasse von `Process` ableiten und `Run()` schreiben: das ganze Programm, mit `Yield()` an den Stellen, an denen der nächste Prozess drankommen darf. Für einfache Fälle reicht `Step()`, ein kleiner Arbeitsschritt, den der Prozess in einer Schleife wiederholt. Was der Prozess zeigen will, schreibt er in `Output`. Zum Starten in `StartCommand` eintragen.

**Einen Systemaufruf:** Nummer in `SyscallNumber`, Eintrag in `SyscallTable.RegisterDefaults()` mit der Angabe, ob er nur im Kernelmode erlaubt ist.

**Einen Treiber:** Klasse von `Driver` ableiten, in `OS.Boot()` registrieren. Portzugriffe laufen über `Hardware.In` und `Hardware.Out`.

**Bildschirm (VIB-37):** Beim Start liest `Settings.HostScreen` über `Drivers/FwCfg.cs` die Größe des Bildschirms, auf dem QEMU läuft (fw_cfg-Datei `opt/vibanos/screen`, die Werkstatt setzt sie auf dem Mac). `Settings.StartMode` wählt daraus die größte angebotene Auflösung im selben Seitenverhältnis, ohne Angabe 1280x720. Eine in den Einstellungen gewählte Auflösung gilt nach der Anmeldung weiter vorrangig. Im Vollbild auf einem Mac mit Kamera-Aussparung meldet QEMU der Grafik mehr Zeilen, als sein Fenster hat, und staucht das Bild. Die Werkstatt gibt deshalb die echte Größe des Fensters mit, `Settings.Rows` rechnet daraus die sichtbaren Zeilen, und `Hardware.CropScreen` lässt die Grafik nur diese zeigen. Geht das nicht, oder passt die Auflösung aus anderem Grund nicht genau (`Settings.Stretched`), lässt `Hardware.Present` QEMU jedes Mal das ganze Bild neu zeichnen, weil ein Ausschnitt sonst um Bruchteile eines Pixels versetzt erscheint.

**Neuzeichnen in Teilen (VIB-37):** `OS.Changed = true` heißt nur „es könnte sich etwas geändert haben“. `Desktop.Frame` lässt dann alles einmal zum Vermessen zeichnen (`Surface.Measure`): Kein Pixel wird geschrieben, jeder Zeichenbefehl merkt sich nur in jeder Kachel von 32 Punkten, die er berührt, was er dort zeichnen würde. `Surface.Damage` vergleicht das mit dem zuletzt gezeigten Bild und liefert bis zu sechs Rechtecke um die Kacheln, die anders aussehen (bei mehr eines um alle). Nur diese werden aus dem Hintergrundbild wiederhergestellt, mit `Surface.Limit` begrenzt neu gezeichnet und über `Desktop.Dirty`/`DirtyCount` von `Hardware.Present` an die Grafikkarte geschickt. Ein getippter Buchstabe kostet so einen Bruchteil eines ganzen Bildes, eine reine Mausbewegung nur den kleinen Ausschnitt um die alte und die neue Stelle des Zeigers. Wer zeichnet, muss dafür nichts tun, solange er die Befehle von `Surface` benutzt (`FillRect`, `DrawText`, …). Zwei Dinge sieht das Vermessen nicht: was jemand direkt in `Pixels` der Zeichenfläche schreibt, und einen geänderten Inhalt der Quelle von `DrawScaled` bei sonst gleichen Angaben. Wer einen neuen Zeichenbefehl in `Surface` baut, ruft darin zuerst `Skip` mit allem auf, was das Ergebnis bestimmt. `Desktop.Redraw()` erzwingt ein ganzes Bild. Einmal je Sekunde steht im seriellen Protokoll, wie viele Bilder es gab und wie lange das langsamste brauchte (`[VibanOS] 12 Bilder, das langsamste 9 ms`), ohne neues Bild keine Zeile.

**Retina:** Hat der Bildschirm gut doppelt so viele Pixel, wie der Rechner Punkte meldet (`Settings.ScaleFor`, mit der Werkstatt auf einem Mac im Vollbild), setzt `Kernel.cs` `Surface.DefaultScale = 2`. Die ganze Oberfläche rechnet weiter in Punkten (Fenster, Maus, Klickflächen, Tokens), nur jede `Surface` hat dann `Scale` 2 und doppelt so viele Pixel je Richtung (`PixelWidth`, `PixelHeight`). Die Zeichenbefehle rechnen die Punkte selbst um, Rahmen werden zwei Pixel dick, und `DrawText` nimmt die doppelt so große Schrift (`Font.Double`, Atlanten `…2x` aus `tools/make-fonts.py`) mit den Abständen der einfachen, damit Text genauso breit bleibt. Wer direkt in `Pixels` schreibt, rechnet mit `PixelWidth`. `Hardware.Present` bekommt den Ausschnitt in Punkten und rechnet ihn in Pixel um. Kosten: Ein ganzes Neuzeichnen braucht rund viermal so lange wie bei einfacher Auflösung, eine Mausbewegung nicht. Schatten liest `Surface.Shadow` aus einer Tabelle je Abstand, weil QEMU Kommazahlen ohne Hilfe des Prozessors nachrechnet.

**Rechte (VIB-17):** Rechte hängen an Gruppen (`system/groups.txt`, Zeilen `id;name;recht1,recht2`), wer in welcher Gruppe ist, steht beim Nutzer in `users.txt`. `admin` hat immer alle Rechte, egal was in der Datei steht, `users` keine. Beide lassen sich nicht löschen, und root bleibt in `admin`. Es gibt zwei Fragen: `HasPermission` sagt, ob ein Nutzer ein Recht über eine Gruppe hat (das zeigt `perms`). `Allowed` sagt, ob es gerade gilt: für root immer, für alle anderen nur, während `sudo` einen Befehl für sie ausführt (`UserManager.Elevated`). Ein Admin ohne `sudo` darf also so wenig wie ein normaler Nutzer, wie unter macOS und Linux. Wer prüft, ob jemand etwas darf, fragt `Allowed`, nicht `HasPermission`. `sudo` fragt jedes Mal nach dem eigenen Passwort und hebt die Rechte nur für den einen Aufruf von `Shell.Run`. Startet der Befehl darin einen `Job`, gelten sie auch für dessen Schritte (`Job.Elevated`), sonst bekäme `sudo rm -r` sie nur für den ersten. Was ein Befehl später über `shell.Ask` erledigt (etwa das Passwort bei `useradd`), läuft schon ohne sie, deshalb prüft ein Befehl seine Rechte in `Execute` und nicht erst in der Antwort. `Save` schreibt Nutzer- und Gruppendatei auf dieselbe sichere Art.

**Ein Fenster:** Klasse von `Window` ableiten und `DrawContent` schreiben, Symbol in `Gui/Icons.cs`, Eintrag in `Desktop.Open`. Wächst der Inhalt mit der Fenstergröße, `CanZoom` auf `true` setzen, dann vergrößert der grüne Knopf das Fenster, und es lässt sich an Rändern und Ecken größer und kleiner ziehen (`CanResize`, Mindestgröße über `MinWidth` und `MinHeight`). Das Ziehen erledigt `Desktop`: `Window.EdgeAt` sagt, welcher Rand unter der Maus liegt, `Desktop.ResizeTo` setzt Lage und Größe, der gegenüberliegende Rand bleibt stehen. Ein von Hand gezogenes Fenster gilt nicht mehr als vergrößert. An der Titelleiste an einen Bildschirmrand gezogen dockt es an (`Desktop.Snap`, `Window.Snapped` mit denselben `Edge*`-Werten): ein Rand füllt die Hälfte der Zoom-Fläche, eine Ecke ein Viertel (`Desktop.SnapArea`). Die Größe davor steht wie beim Zoom in `Normal*`. Ist die Hälfte schon von einem Fenster belegt (`Desktop.SnappedTo`), teilen sich beide sie in zwei Viertel. Öffnen, Schließen und Minimieren sind automatisch animiert (`Gui/Transition.cs`). Für das Aussehen gilt das [Designsheet](design/designsheet.md).

## Was unter COSMOS zu beachten ist

COSMOS 3.0 übersetzt den Kernel mit NativeAOT, dem Compiler von .NET selbst. Viele Einschränkungen der älteren Generation (IL2CPU) sind damit weggefallen. Diese Regeln bleiben:

- **Keine Reflection.** Der Kernel kennt sie nicht. Deshalb werden Befehle von Hand in `CommandList` eingetragen, und die Schriften sind als C#-Daten einkompiliert (`Graphics/FontData.cs`) statt als eingebettete Ressource.
- **Keine Sprach- und Ländereinstellungen.** Der Kernel läuft ohne Kulturdaten, Zahlen und Daten werden immer neutral formatiert. Deutsche Datumsangaben und feste Spaltenbreiten liefert `Core/Text.cs`.
- **COSMOS nur in `Kernel.cs` und `Platform/Hardware.cs`.** Alles andere muss ohne COSMOS bauen, sonst läuft `tools/Preview` nicht mehr.
- **Interne Teile von COSMOS meiden.** `Hardware.In`, `Hardware.Out` und `Hardware.Out16` greifen über `UnsafeAccessor` auf die internen I/O-Ports zu, weil COSMOS sie nicht öffentlich anbietet. `Hardware.CropScreen` setzt auf demselben Weg die Höhe im Treiber von virtio-gpu. Das sind die zwei dokumentierten Sonderfälle. Sie gelten nur auf x64 und können mit einer neuen COSMOS-Version brechen: Die Ports werfen dann beim ersten Aufruf, `CropScreen` meldet `false` und das Bild bleibt ungekürzt. `Hardware.Present` nutzt die öffentliche, aber als Vorabversion gekennzeichnete Treiber-Schnittstelle (`IDisplay`, Warnung COSMOS0003 gezielt abgeschaltet).
- **Interrupt-Handler kurz halten:** nur zählen oder in einen Puffer schreiben.
- **Neues gegen die Doku von COSMOS 3.0 prüfen** (https://cosmosos.github.io/). Beispiele im Netz zu `Cosmos.System2` gelten für die alte Generation.

## Prüfen ohne VM

```sh
dotnet run --project tools/Preview
```

Das Programm spielt eine Sitzung durch (Ersteinrichtung, Festplatte einrichten, Befehle, Prozesse, Speicher, Sperren, Nutzerwechsel, Maus) und bricht mit einer Meldung ab, wenn eine Grundfunktion nicht mehr stimmt. Wer ein Teilsystem erweitert, ergänzt dort eine Prüfung. Es ersetzt nicht den Start mit `cosmos run`: Ob COSMOS den Code übersetzt und die Hardware mitspielt, zeigt nur die VM.
