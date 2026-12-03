---
layout: default
title: Treiber, Systemaufrufe und Interrupts
---

# Treiber, Systemaufrufe und Interrupts

Aufgaben: VIB-9 (Ports), VIB-10 (Senden und Empfangen), VIB-11 (Systemaufrufe), VIB-12 (Syscall-Berechtigungen), VIB-14 (Interrupts) · Code: [`VibanOS/Drivers/`](https://github.com/DHGE2025/VibanOS/tree/development/VibanOS/Drivers), [`VibanOS/Syscalls/`](https://github.com/DHGE2025/VibanOS/tree/development/VibanOS/Syscalls), [`VibanOS/Interrupts/`](https://github.com/DHGE2025/VibanOS/tree/development/VibanOS/Interrupts)

## Worum es geht

Ein **Treiber** kapselt ein Gerät: Er kennt dessen Register und I/O-Ports und bietet dem übrigen System einfache Funktionen wie „Byte senden“. **Systemaufrufe** sind die einzige Tür von Programmen in den Kern. Die CPU unterscheidet dabei Usermode und Kernelmode, und heikle Aufrufe (Gerät ansprechen, ausschalten) sind nur im Kernelmode erlaubt. **Interrupts** sind Signale der Hardware an die CPU, etwa vom Timer alle paar Millisekunden oder von der Tastatur. Die CPU unterbricht dann, was sie tut, und springt in eine kurze Behandlungsroutine. Der Timer-Interrupt ist der Takt, an dem ein Betriebssystem Zeit misst und Zeitscheiben verteilt. **Signale** sind das Gegenstück für Prozesse: eine kurze Nachricht des Systems wie „beende dich“ oder „halt an“.

## So ist es in VibanOS umgesetzt

**Treiber:** Jeder Treiber leitet von `Driver` ab und wird in `OS.Boot()` beim `DriverManager` angemeldet. Ports liest und schreibt nur `Hardware.In` und `Hardware.Out`. Der Treiber `com1` richtet die serielle Schnittstelle über ihre Ports ein (115200 Baud 8N1, dieselben Werte, die COSMOS für sein Protokoll benutzt) und sendet Zeilen Byte für Byte. Was `send` schickt, erscheint im Terminal des Rechners, auf dem `cosmos run` läuft. Der Treiber `speaker` spielt Töne über den PC-Speaker: Kanal 2 des Zeitgebers (PIT, Ports 0x42 und 0x43) zählt mit 1193182 Hz, der Teiler 1193182 / Frequenz ergibt die Tonhöhe, Bit 0 und 1 von Port 0x61 schalten den Ton an. Den Timer-Interrupt auf Kanal 0 berührt das nicht. `beep` wartet nicht, sondern startet einen Job wie `sleep`, der den Ton nach der Dauer wieder abschaltet. Hörbar ist er in QEMU nur mit einem Audio-Ausgang für den Speaker (`-audiodev <treiber>,id=snd0 -machine pcspk-audiodev=snd0`), den `cosmos run` nicht setzt. `driver start|stop` schaltet jeden Treiber über den `DriverManager`, ein gestoppter `com1` sendet nichts. `inb` und `outb` greifen roh auf Ports zu und laufen über die Systemaufrufe `inb` und `outb`, die nur der Kernelmode darf. Den Treiber `net0` beschreibt die Seite [Netzwerk](netzwerk.html).

**Systemaufrufe:** `Syscall.Invoke(nummer, argumente)` sucht den Eintrag in der `SyscallTable`, prüft den Modus des Aufrufers und ruft den Handler auf. Aufrufe mit `KernelOnly` lehnt es für Prozesse im Usermode mit einem Fehlercode ab und protokolliert das. Die Shell läuft im Kernelmode, Prozesse im Usermode. `echo`, `time`, `shutdown`, `reboot` und `cat` gehen über Systemaufrufe. `cat` öffnet die Datei mit `open`, bekommt einen Dateideskriptor (ab 3, wie unter Unix nach Eingabe, Ausgabe und Fehler), liest mit `read` und schließt mit `close`. Die offenen Dateien stehen in der `FileTable`. Mit `strace on` erscheint jeder Aufruf sofort grau im Terminal, etwa `[strace] pid 0: [3] open = 0`, also Prozess-ID, Nummer, Name und Fehlercode (0 heißt Erfolg). `syscall <nr> [args]` löst einen Aufruf direkt aus, Zahlen gehen als Zahl, alles andere als Text.

**Interrupts:** `OS.Boot` meldet über `Hardware.StartTimer` beim Timer von COSMOS einen Rückruf alle 10 ms an, der nur `TimerTicks` erhöht. Verschluckt QEMU Interrupts, weil der Gast nicht nachkommt, zählt der Rückruf sie an der Uhr der CPU nach. `uptime`, `sleep` und `slice` rechnen damit. Tastendrücke zählt die Kernel-Schleife, COM1 wird abgefragt.

| Klasse | Datei | Aufgabe |
| -- | -- | -- |
| `Driver`, `DriverManager` | [`Drivers/Driver.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Drivers/Driver.cs) | Basisklasse mit Status, zentrale Verwaltung |
| `SerialDriver` | [`Drivers/SerialDriver.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Drivers/SerialDriver.cs) | COM1 über die Ports 0x3F8 bis 0x3FD: einrichten, Byte senden und lesen, Zeile senden |
| `SpeakerDriver` | [`Drivers/SpeakerDriver.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Drivers/SpeakerDriver.cs) | PC-Speaker über PIT-Kanal 2 und Port 0x61: Ton an, Ton aus |
| `Hardware.In`, `Out` | [`Platform/Hardware.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Platform/Hardware.cs) | Portzugriff, die einzige Stelle mit COSMOS |
| `SyscallNumber`, `SyscallTable`, `Syscall`, `SyscallResult` | [`Syscalls/Syscall.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Syscalls/Syscall.cs) | Nummern, Tabelle mit Modus je Aufruf, Aufruf mit Prüfung und Protokoll |
| `FileTable`, `OpenFile` | [`Syscalls/FileTable.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Syscalls/FileTable.cs) | Offene Dateien mit Dateideskriptor für `open`, `read`, `close` |
| `ProcessMode` | [`Processes/Process.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Processes/Process.cs) | Simulierter Modus Kernel oder User je Prozess |
| `InterruptManager`, `InterruptEntry`, `Signal` | [`Interrupts/InterruptManager.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Interrupts/InterruptManager.cs) | Verzeichnis der Interrupts mit Zählern, Timer, Signale |
| `Process.OnSignal` | [`Processes/Process.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Processes/Process.cs) | Reaktion auf TERM, STOP, CONT. `counter` setzt bei USR1 seinen Zähler zurück. |

## Befehle

| Befehl | Was er tut |
| -- | -- |
| `drivers` | Alle Treiber mit Status |
| `send <text>` | Zeile über COM1 senden |
| <code>driver start&#124;stop &lt;name&gt;</code> | Treiber starten oder stoppen |
| `inb <port>`, `outb <port> <wert>` | Rohe Portzugriffe zum Testen, nur im Kernelmode |
| `beep <frequenz> <ms>` | Ton über den PC-Speaker |
| `syscalls` | Tabelle aller Systemaufrufe mit Modus |
| <code>strace [on&#124;off]</code> | Systemaufrufe mitprotokollieren, ohne Argument die letzten Einträge |
| `syscall <nr> [args]` | Einen Systemaufruf direkt auslösen (zum Testen) |
| `interrupts` | Interrupts mit Zähler und Quelle |
| `uptime` | Laufzeit, gezählt vom Timer-Interrupt |
| <code>signal &lt;pid&gt; TERM&#124;STOP&#124;CONT&#124;USR1</code> | Signal an einen Prozess, auch als Nummer (15, 19, 18, 10) oder mit `SIG` davor |
| `slice [0-10]` | Zeitscheibe der Prozesse in Timer-Interrupts |
| `sleep <sekunden>` | Warten, gezählt am Timer |

## So führt man es vor

```
root@VibanOS /mnt/home/root> drivers
com1    läuft     Serielle Schnittstelle COM1, 115200 Baud 8N1
speaker läuft     PC-Speaker über PIT-Kanal 2, still
net0    läuft     Netzwerkkarte e1000e, IPv4 10.0.2.15
root@VibanOS /mnt/home/root> send Hallo vom Gast
root@VibanOS /mnt/home/root> outb 0x3F8 65
0x41 (65) auf Port 0x3f8 geschrieben.
root@VibanOS /mnt/home/root> inb 0x3FD
Port 0x3fd: 0x60 (96)
root@VibanOS /mnt/home/root> beep 440 500
root@VibanOS /mnt/home/root> driver stop com1
com1 ist gestoppt.
root@VibanOS /mnt/home/root> driver start com1
com1 läuft.
root@VibanOS /mnt/home/root> syscalls
NR  NAME      MODUS   BESCHREIBUNG
1   write     User    Text im Terminal ausgeben
2   read      User    Inhalt einer geöffneten Datei lesen
3   open      User    Datei öffnen, liefert einen Dateideskriptor
4   alloc     User    Eine Speicherseite anfordern
5   free      User    Eine Speicherseite freigeben
6   gettime   User    Datum und Uhrzeit lesen
7   exit      User    Den aufrufenden Prozess beenden
8   shutdown  Kernel  System ausschalten
9   reboot    Kernel  System neu starten
10  inb       Kernel  Ein Byte von einem I/O-Port lesen
11  outb      Kernel  Ein Byte auf einen I/O-Port schreiben
12  close     User    Geöffnete Datei schließen
root@VibanOS /mnt/home/root> write notiz.txt Hallo
root@VibanOS /mnt/home/root> strace on
strace an: Jeder Systemaufruf erscheint als [strace]-Zeile.
root@VibanOS /mnt/home/root> cat notiz.txt
[strace] pid 0: [3] open = 0
[strace] pid 0: [2] read = 0
[strace] pid 0: [12] close = 0
Hallo
root@VibanOS /mnt/home/root> time
[strace] pid 0: [6] gettime = 0
Mo. 30. Nov. 2026, 14:02:17
root@VibanOS /mnt/home/root> strace off
strace aus.
root@VibanOS /mnt/home/root> syscall 6
= 0  Wert: Mo. 30. Nov. 2026, 14:02:17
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

### Nachrichten mit dem Host austauschen

`cosmos run` verbindet COM1 selbst mit dem Terminal (`-serial stdio`). Für eine Gegenstelle über TCP startet man QEMU deshalb direkt, im Ordner `VibanOS/` nach `cosmos build`:

```powershell
qemu-system-x86_64 -M q35 -cpu max -m 512M -drive "file=output-x64/VibanOS.iso,if=none,id=cd,format=raw,readonly=on" -device "ide-cd,drive=cd,bootindex=0" -boot d -no-reboot -no-shutdown -device "ich9-ahci,id=ahci0" -drive "file=disk.img,if=none,id=d0,format=raw" -device "ide-hd,drive=d0,bus=ahci0.0" -vga vmware -netdev "user,id=net0" -device "e1000e,netdev=net0" -serial "tcp:127.0.0.1:4444,server,nowait"
```

Meldet QEMU `could not load PC BIOS`, fehlt ihm der Pfad zu seinen Dateien: `-L <ordner mit bios-256k.bin>` anhängen. Dann im Hauptordner in einem zweiten Terminal:

```powershell
python tools/serial-echo.py --host 127.0.0.1 --echo
```

In VibanOS:

```
root@VibanOS /mnt/> send Hallo vom Gast
root@VibanOS /mnt/> receive
Echo: Hallo vom Gast
Grüße vom Host
root@VibanOS /mnt/> chat
Chat über COM1. 'exit' beendet ihn.
chat> servus host grüße
Gegenstelle: Echo: servus host grüße
chat> exit
Chat beendet.
```

„Grüße vom Host“ ist im Terminal des Skripts getippt. Das Skript zeigt nur Zeilen mit gültiger Prüfsumme und übergeht so das Protokoll von COSMOS. Mit PuTTY (Raw, Port 4444) geht es auch, dort stehen die Nachrichten aber zwischen den Meldungen von COSMOS.

## Bekannte Einschränkungen

- Der Modus Kernel/User ist **simuliert**: COSMOS führt alles im Ring 0 der CPU aus, die Prüfung macht `Syscall.Invoke` in Software. Die Befehle `mode`, `runas` und `seclog` (VIB-12) gibt es noch nicht.
- Über Systemaufrufe laufen bisher `echo`, `time`, `shutdown`, `reboot` und `cat`. Die übrigen Dateibefehle (`write`, `ls`, `cp` …) greifen noch direkt auf das Dateisystem zu. `read` liefert die ganze Datei auf einmal, Schreiben über einen Deskriptor gibt es nicht. Beendet sich ein Prozess, ohne `close` aufzurufen, bleiben seine Dateien in der `FileTable` offen.
- COM1 wird nur abgefragt, nicht über IRQ4 bedient: COSMOS 3.0.99 lässt über seine öffentliche Schnittstelle keinen eigenen Interrupt für COM1 anmelden. Empfangen (`receive`, Empfangspuffer, `chat`, Prüfsumme aus VIB-10) ist offen.
- Treiber lassen sich nicht per Befehl starten oder stoppen, `inb`, `outb` und `beep` (PC-Speaker) fehlen noch (VIB-9). Die Ports greifen über `UnsafeAccessor` auf interne Teile von COSMOS zu und können mit einer neuen Version brechen.
- Die Tastatur meldet COSMOS selbst, VibanOS zählt nur die abgeholten Tasten.
- Signale sind nur vier, eigene Handler hat bisher nur `counter` (USR1).

## Weiterlesen

- [Architektur](architektur.html): Abschnitte „Prozesse und Kontextwechsel“ (Timer) und „Was unter COSMOS zu beachten ist“ (Ports)
