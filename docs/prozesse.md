---
layout: default
title: Prozesse und Scheduler
---

# Prozesse und Scheduler

Aufgaben: VIB-3 (Multitasking), VIB-15 (Scheduling) · Code: [`VibanOS/Processes/`](https://github.com/DHGE2025/VibanOS/tree/development/VibanOS/Processes)

## Worum es geht

Ein Prozess ist ein Programm in Ausführung, mit eigenem Zustand: Befehlszähler, Register, Stack und Speicher. Das Betriebssystem führt dazu einen Prozesskontrollblock (PID, Zustand, Priorität, Besitzer). Weil es meist mehr Prozesse als CPUs gibt, wechselt das System zwischen ihnen hin und her (Multitasking). Beim Kontextwechsel sichert es die Register des einen und lädt die des nächsten. Wer als Nächster drankommt, entscheidet der Scheduler, etwa reihum (Round Robin) oder nach Priorität. Ein Prozess ist bereit, läuft, ist blockiert (wartet auf etwas) oder beendet.

## So ist es in VibanOS umgesetzt

Jeder Prozess ist eine Klasse, die von `Process` ableitet, sein Programm steht in `Run()`. Er läuft in einem eigenen `Context`: einem Thread von COSMOS mit eigenem Stack (256 KB) und eigenen Registern. Den Wechsel der Register erledigt COSMOS in seiner Interrupt-Routine, wer dran ist, bestimmt VibanOS. Es läuft immer genau einer: der Kernel (Schleife, Shell, Oberfläche) oder ein Prozess. In jedem Durchlauf der Kernel-Schleife wählt `ProcessManager.Tick()` mit dem Scheduler einen bereiten Prozess und gibt ihm die CPU, bis er sie mit `Yield()` zurückgibt, sich blockiert oder endet.

Auch jedes offene Fenster steht als Prozess in der Liste (`AppProcess`, etwa `terminal`). Es hat kein eigenes Programm, der Scheduler zählt es aber mit. Beim Start bekommt jeder Prozess eine Speicherseite (siehe [Speicherverwaltung](speicherverwaltung.html)).

| Klasse | Datei | Aufgabe |
| -- | -- | -- |
| `Process` | [`Processes/Process.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Processes/Process.cs) | Prozesskontrollblock: PID, Zustand, Priorität, Besitzer, Modus, Mailbox, Statistik |
| `ProcessManager` | [`Processes/ProcessManager.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Processes/ProcessManager.cs) | Starten, Beenden, Blockieren, Wecken, `Tick`, höchstens 64 Prozesse |
| `Context` | [`Processes/Context.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Processes/Context.cs) | Eigener Thread mit Stack, Übergabe der CPU (`SwitchTo`) |
| `IScheduler`, `RoundRobinScheduler` | [`Processes/Scheduler.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Processes/Scheduler.cs) | Austauschbare Strategien: FCFS, SJF, Round Robin und Prioritäten mit Alterung |
| `CounterProcess`, `ClockProcess`, `BusyProcess` | [`Processes/DemoProcesses.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Processes/DemoProcesses.cs) | Beispielprozesse für `start` |
| `AppProcess` | [`Processes/AppProcess.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Processes/AppProcess.cs) | Ein Fenster als Prozess ohne eigenes Programm |

Die App **Aktivitätsanzeige** im Dock zeigt dieselbe Prozessliste, den belegten Speicher und den Namen des Schedulers.

## Befehle

| Befehl | Was er tut |
| -- | -- |
| `ps` | Alle Prozesse mit Zustand, Priorität, Besitzer, Schritten und letzter Ausgabe |
| <code>start counter&#124;clock&#124;busy [prio]</code> | Beispielprozess starten: zählt hoch, zeigt die Uhrzeit, sucht Primzahlen |
| `kill <pid>` | Prozess beenden |
| `block <pid>`, `unblock <pid>` | Prozess blockieren und wieder wecken |
| `context <pid>` | Thread, Stack und gesicherte Register eines Prozesses |
| <code>signal &lt;pid&gt; TERM&#124;STOP&#124;CONT&#124;USR1</code> | Signal schicken (siehe [Treiber und Interrupts](treiber-und-interrupts.html)) |
| <code>sched [fcfs&#124;sjf&#124;rr&#124;prio]</code> | Strategie anzeigen oder wechseln |
| `quantum <ticks>` | Zahl aufeinanderfolgender Auswahlen für Round Robin |
| `nice <pid> <priorität>` | Priorität eines Prozesses setzen |
| `schedstat`, `schedtest` | Prozesskennzahlen anzeigen oder Strategien mit gleicher fester Last vergleichen |
| `slice [0-10]` | Zeitscheibe in Timer-Interrupts |

Fremde Prozesse darf nur anfassen, wer das Recht ProcessKillAny hat (root, oder ein Administrator mit `sudo`).

## So führt man es vor

```
root@VibanOS /mnt/home/root> start counter
Prozess 2 (counter) gestartet.
root@VibanOS /mnt/home/root> start clock
Prozess 3 (clock) gestartet.
root@VibanOS /mnt/home/root> start busy
Prozess 4 (busy) gestartet.
root@VibanOS /mnt/home/root> ps
PID  NAME      ZUSTAND     PRIO  NUTZER            SCHRITTE  AUSGABE
1    terminal  bereit      5     root              27        Fenster offen
2    counter   bereit      5     root              13        Zähler 13
3    clock     bereit      5     root              13        11:34:42
4    busy      bereit      5     root              12        6 Primzahlen bis 13
root@VibanOS /mnt/home/root> block 2
Prozess 2 blockiert, 'unblock 2' lässt ihn weiterlaufen.
root@VibanOS /mnt/home/root> ps
...
2    counter   blockiert   5     root              13        Zähler 13
...
root@VibanOS /mnt/home/root> unblock 2
Prozess 2 ist wieder bereit.
root@VibanOS /mnt/home/root> context 2
root@VibanOS /mnt/home/root> kill 3
Prozess 3 beendet.
```

Dabei zeigen: Mehrmals `ps` hintereinander, die Schritte und Ausgaben wachsen bei allen gleichmäßig (Round Robin). Ein blockierter Prozess bleibt stehen, nach `unblock` läuft er weiter. `context 2` zeigt in der VM den eigenen Stack und die beim letzten Wechsel gesicherten Register (RIP, RSP, RBP, RFLAGS, RAX und so weiter). Nebenbei die Aktivitätsanzeige öffnen. Die PIDs hängen davon ab, wie viele Fenster schon offen sind.

## Bekannte Einschränkungen

- **Kooperativ statt präemptiv:** Ein Prozess behält die CPU, bis er `Yield()` aufruft. `slice` verlängert nur die Zeit, die er über `Yield` hinweg weiterläuft, es unterbricht ihn nicht.
- `schedstat` und `schedtest` messen Schritte der Scheduler-Schleife. Mit aktivem `slice` kann eine Auswahl mehrere `Yield`-Aufrufe umfassen. `quantum` zählt die Auswahlen, `slice` die Timer-Interrupts innerhalb einer Auswahl.
- Nur die Beispielprozesse lassen sich starten, es gibt keine Programme von der Platte.
- Der Wechsel zu einem Prozess dauert bis zu 10 ms, weil COSMOS ihn erst beim nächsten Interrupt vollzieht. Höchstens 64 Prozesse zugleich, beendete bleiben in der Liste, bis `kill` sie wegräumt.
- `context` zeigt die Register nur unter COSMOS, im Selbsttest (`tools/Preview`) nicht.
- **Nur ein CPU-Kern.** Mehrere Kerne zu nutzen (VIB-36) haben wir nach einer Recherche abgebrochen: COSMOS 3.0.99 zählt die Kerne zwar, startet aber nur den ersten. Es weckt die anderen nicht auf, sein Kontextwechsel und seine Speicherbereinigung kennen nur einen Kern. Selbst gestartete Kerne könnten deshalb keinen C#-Code ausführen. Das geht erst, wenn COSMOS selbst mehrere Kerne kann.

## Weiterlesen

- [Architektur](architektur.html): Abschnitt „Prozesse und Kontextwechsel“ mit allen Grenzen
