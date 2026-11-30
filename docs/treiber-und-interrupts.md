---
layout: default
title: Treiber, Systemaufrufe und Interrupts
---

# Treiber, Systemaufrufe und Interrupts

Aufgaben: VIB-9 (Ports), VIB-10 (Senden und Empfangen), VIB-11 (Systemaufrufe), VIB-12 (Syscall-Berechtigungen), VIB-14 (Interrupts) · Code: [`VibanOS/Drivers/`](https://github.com/DHGE2025/VibanOS/tree/development/VibanOS/Drivers), [`VibanOS/Syscalls/`](https://github.com/DHGE2025/VibanOS/tree/development/VibanOS/Syscalls), [`VibanOS/Interrupts/`](https://github.com/DHGE2025/VibanOS/tree/development/VibanOS/Interrupts)

## Worum es geht

Ein **Treiber** kapselt ein Gerät: Er kennt dessen Register und I/O-Ports und bietet dem übrigen System einfache Funktionen wie „Byte senden“. **Systemaufrufe** sind die einzige Tür von Programmen in den Kern. Die CPU unterscheidet dabei Usermode und Kernelmode, und heikle Aufrufe (Gerät ansprechen, ausschalten) sind nur im Kernelmode erlaubt. **Interrupts** sind Signale der Hardware an die CPU, etwa vom Timer alle paar Millisekunden oder von der Tastatur. Die CPU unterbricht dann, was sie tut, und springt in eine kurze Behandlungsroutine. Der Timer-Interrupt ist der Takt, an dem ein Betriebssystem Zeit misst und Zeitscheiben verteilt. **Signale** sind das Gegenstück für Prozesse: eine kurze Nachricht des Systems wie „beende dich“ oder „halt an“.

## So ist es in VibanOS umgesetzt

**Treiber:** Jeder Treiber leitet von `Driver` ab und wird in `OS.Boot()` beim `DriverManager` angemeldet. Ports liest und schreibt nur `Hardware.In` und `Hardware.Out`. Der Treiber `com1` richtet die serielle Schnittstelle über ihre Ports ein (115200 Baud 8N1, dieselben Werte, die COSMOS für sein Protokoll benutzt) und sendet Zeilen Byte für Byte. Was `send` schickt, erscheint im Terminal des Rechners, auf dem `cosmos run` läuft. Den Treiber `net0` beschreibt die Seite [Netzwerk](netzwerk.html).

**Systemaufrufe:** `Syscall.Invoke(nummer, argumente)` sucht den Eintrag in der `SyscallTable`, prüft den Modus des Aufrufers und ruft den Handler auf. Aufrufe mit `KernelOnly` lehnt es für Prozesse im Usermode mit einem Fehlercode ab und protokolliert das. Die Shell läuft im Kernelmode, Prozesse im Usermode. `echo`, `time`, `shutdown` und `reboot` gehen schon über Systemaufrufe.

**Interrupts:** `OS.Boot` meldet über `Hardware.StartTimer` beim Timer von COSMOS einen Rückruf alle 10 ms an, der nur `TimerTicks` erhöht. Verschluckt QEMU Interrupts, weil der Gast nicht nachkommt, zählt der Rückruf sie an der Uhr der CPU nach. `uptime`, `sleep` und `slice` rechnen damit. Tastendrücke zählt die Kernel-Schleife, COM1 wird abgefragt.

| Klasse | Datei | Aufgabe |
| -- | -- | -- |
| `Driver`, `DriverManager` | [`Drivers/Driver.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Drivers/Driver.cs) | Basisklasse mit Status, zentrale Verwaltung |
| `SerialDriver` | [`Drivers/SerialDriver.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Drivers/SerialDriver.cs) | COM1 über die Ports 0x3F8 bis 0x3FD: einrichten, Byte senden und lesen, Zeile senden |
| `Hardware.In`, `Out` | [`Platform/Hardware.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Platform/Hardware.cs) | Portzugriff, die einzige Stelle mit COSMOS |
| `SyscallNumber`, `SyscallTable`, `Syscall`, `SyscallResult` | [`Syscalls/Syscall.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Syscalls/Syscall.cs) | Nummern, Tabelle mit Modus je Aufruf, Aufruf mit Prüfung und Protokoll |
| `ProcessMode` | [`Processes/Process.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Processes/Process.cs) | Simulierter Modus Kernel oder User je Prozess |
| `InterruptManager`, `InterruptEntry`, `Signal` | [`Interrupts/InterruptManager.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Interrupts/InterruptManager.cs) | Verzeichnis der Interrupts mit Zählern, Timer, Signale |
| `Process.OnSignal` | [`Processes/Process.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Processes/Process.cs) | Reaktion auf TERM, STOP, CONT. `counter` setzt bei USR1 seinen Zähler zurück. |

## Befehle

| Befehl | Was er tut |
| -- | -- |
| `drivers` | Alle Treiber mit Status |
| `send <text>` | Zeile über COM1 senden |
| `syscalls` | Tabelle aller Systemaufrufe mit Modus |
| `interrupts` | Interrupts mit Zähler und Quelle |
| `uptime` | Laufzeit, gezählt vom Timer-Interrupt |
| <code>signal &lt;pid&gt; TERM&#124;STOP&#124;CONT&#124;USR1</code> | Signal an einen Prozess, auch als Nummer (15, 19, 18, 10) oder mit `SIG` davor |
| `slice [0-10]` | Zeitscheibe der Prozesse in Timer-Interrupts |
| `sleep <sekunden>` | Warten, gezählt am Timer |

## So führt man es vor

```
root@VibanOS /mnt/home/root> drivers
com1    läuft     Serielle Schnittstelle COM1, 115200 Baud 8N1
net0    läuft     Netzwerkkarte e1000e, IPv4 10.0.2.15
root@VibanOS /mnt/home/root> send Hallo vom Gast
root@VibanOS /mnt/home/root> syscalls
NR  NAME      MODUS   BESCHREIBUNG
1   write     User    Text im Terminal ausgeben
4   alloc     User    Eine Speicherseite anfordern
5   free      User    Eine Speicherseite freigeben
6   gettime   User    Datum und Uhrzeit lesen
7   exit      User    Den aufrufenden Prozess beenden
8   shutdown  Kernel  System ausschalten
9   reboot    Kernel  System neu starten
10  inb       Kernel  Ein Byte von einem I/O-Port lesen
11  outb      Kernel  Ein Byte auf einen I/O-Port schreiben
root@VibanOS /mnt/home/root> interrupts
IRQ0  Timer     65        Timer-Interrupt, alle 10 ms
IRQ1  Tastatur  0         COSMOS, gezählt je abgeholter Taste
IRQ4  COM1      0         nicht angeschlossen, COM1 wird abgefragt
root@VibanOS /mnt/home/root> uptime
Läuft seit 0:00:00, 65 Ticks je 10 ms, davon 0 für verschluckte Timer-Interrupts nachgezählt.
root@VibanOS /mnt/home/root> start counter
Prozess 2 (counter) gestartet.
root@VibanOS /mnt/home/root> signal 2 STOP
SIGSTOP an Prozess 2 (counter), er ist jetzt angehalten.
root@VibanOS /mnt/home/root> signal 2 CONT
SIGCONT an Prozess 2 (counter), er ist jetzt bereit.
root@VibanOS /mnt/home/root> signal 2 USR1
SIGUSR1 an Prozess 2 (counter), er ist jetzt bereit.
root@VibanOS /mnt/home/root> signal 2 TERM
SIGTERM an Prozess 2 (counter), er ist jetzt beendet.
```

Dabei zeigen: Nach `send` steht die Zeile im Terminal des Rechners neben QEMU (zwischen den Meldungen von COSMOS). `interrupts` zweimal hintereinander, der Zähler des Timers wächst um rund 100 je Sekunde, der der Tastatur mit jeder Taste. Nach `signal 2 USR1` zeigt `ps`, dass der Zähler von vorn beginnt. Die Zahlen oben stammen aus dem Selbsttest, in der VM sind sie größer.

## Bekannte Einschränkungen

- Der Modus Kernel/User ist **simuliert**: COSMOS führt alles im Ring 0 der CPU aus, die Prüfung macht `Syscall.Invoke` in Software. Die Befehle `mode`, `runas` und `seclog` (VIB-12) gibt es noch nicht, ebenso wenig `strace` und `syscall` (VIB-11). Die Nummern 2 (`Read`) und 3 (`OpenFile`) sind reserviert, aber nicht umgesetzt.
- COM1 wird nur abgefragt, nicht über IRQ4 bedient: COSMOS 3.0.99 lässt über seine öffentliche Schnittstelle keinen eigenen Interrupt für COM1 anmelden. Empfangen (`receive`, Empfangspuffer, `chat`, Prüfsumme aus VIB-10) ist offen.
- Treiber lassen sich nicht per Befehl starten oder stoppen, `inb`, `outb` und `beep` (PC-Speaker) fehlen noch (VIB-9). Die Ports greifen über `UnsafeAccessor` auf interne Teile von COSMOS zu und können mit einer neuen Version brechen.
- Die Tastatur meldet COSMOS selbst, VibanOS zählt nur die abgeholten Tasten.
- Signale sind nur vier, eigene Handler hat bisher nur `counter` (USR1).

## Weiterlesen

- [Architektur](architektur.html): Abschnitte „Prozesse und Kontextwechsel“ (Timer) und „Was unter COSMOS zu beachten ist“ (Ports)
