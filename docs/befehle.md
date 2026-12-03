---
layout: default
title: Befehle
---

# Befehle

Alle Befehle der Shell, in derselben Reihenfolge wie in [`Shell/CommandList.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Shell/CommandList.cs) und in `help`. `<…>` muss angegeben werden, `[…]` kann, `a|b` heißt „eins davon“. Namen mit Leerzeichen gehören in doppelte Anführungszeichen.

**Rechte:** Steht in der Spalte „Recht“ etwas, braucht der Befehl dieses Systemrecht (`Command.Required`). root hat alle, ein Mitglied der Gruppe `admin` nur mit `sudo` davor, alle anderen gar nicht (siehe [Nutzer und Rechte](nutzer-und-rechte.html)). Die mit **(P)** markierten Befehle greifen in einen Prozess ein: Bei eigenen Prozessen darf das jeder, bei fremden braucht es ProcessKillAny.

Lange Arbeit (`cp -r`, `rm -r`, `ping`, `sleep`, `sh`) läuft in Schritten, die Oberfläche bleibt bedienbar, Escape bricht ab.

## System

Mehr dazu: [Shell](shell.html)

| Aufruf | Was er tut | Beispiel | Recht |
| -- | -- | -- | -- |
| `help` | Alle Befehle mit Aufruf und Beschreibung | <code>help &#124; grep Prozess</code> | |
| `echo <text>` | Text ausgeben, über den Systemaufruf `write` | `echo Hallo $USER` | |
| `clear` | Terminal leeren | `clear` | |
| `notify <text>` | Mitteilung oben rechts zeigen, sie verschwindet nach fünf Sekunden (siehe [Oberfläche](oberflaeche.html)) | `notify Hallo` | |
| `time` | Datum und Uhrzeit der VM (Weltzeit) | `time` | |
| `reboot` | Platte aushängen und neu starten | `reboot` | Shutdown |
| `shutdown` | Platte aushängen und ausschalten | `sudo shutdown` | Shutdown |

## Dateisystem

Mehr dazu: [Dateisystem und Dateirechte](dateisystem.html). Ohne Festplatte melden diese Befehle „Kein Dateisystem gefunden“.

| Aufruf | Was er tut | Beispiel | Recht |
| -- | -- | -- | -- |
| `ls [-l] [ordner]` | Inhalt anzeigen, Ordner mit `/` am Ende. `-l` zeigt Rechte, Besitzer und Gruppe. | `ls -l /home` | |
| `cd <ordner>` | Ordner wechseln, `cd ..` eine Ebene hoch, `cd /` zur Wurzel | `cd projekt` | |
| `pwd` | Aktuellen Ordner anzeigen | `pwd` | |
| `mkdir <name>` | Ordner anlegen | `mkdir "Neuer Ordner"` | |
| `touch <name>` | Leere Datei anlegen | `touch leer.txt` | |
| `cat <datei>` | Datei anzeigen | `cat notiz.txt` | |
| `write <datei> <text>` | Text in eine Datei schreiben: legt sie an oder ersetzt ihren Inhalt | `write notiz.txt Hallo aus VibanOS` | |
| `edit <datei>` | Datei im Texteditor öffnen, eine neue entsteht erst beim Sichern (siehe [Oberfläche](oberflaeche.html)) | `edit notiz.txt` | |
| `rm [-r] <name>` | Datei oder leeren Ordner löschen, mit `-r` samt Inhalt (fragt nach) | `rm -r sicherung` | |
| `cp [-r] <quelle> <ziel>` | Datei kopieren, mit `-r` einen Ordner. Überschreibt nichts. | `cp -r projekt sicherung` | |
| `mv <name> <ziel>` | Verschieben oder umbenennen. Überschreibt nichts. | `mv kopie.txt zweite.txt` | |
| `chmod <rechte> <name>` | Rechte oktal setzen (r=4, w=2, x=1), nur für den Besitzer | `chmod 640 notiz.txt` | |
| `chown <nutzer>[:<gruppe>] <name>` | Besitzer und Gruppe ändern | `chown anna:team zweite.txt` | UserManage |
| `df` | Platz der Festplatte | `df` | |
| `format` | Leere Platte einrichten (MBR und FAT), fragt nach „ja“. Fasst keine Platte mit Daten an. | `format` | DriverManage |

Beispiel:

```
root@VibanOS /mnt/home/root/projekt> chmod 600 notiz.txt
-rw------- root admin /mnt/home/root/projekt/notiz.txt
root@VibanOS /mnt/home/root/projekt> cd ..
root@VibanOS /mnt/home/root> cp -r projekt sicherung
Kopiert nach /mnt/home/root/sicherung mit 3 Dateien.
root@VibanOS /mnt/home/root> rm -r sicherung
Ordner /mnt/home/root/sicherung mit 3 Dateien löschen? Zum Bestätigen 'ja' eingeben: ja
Gelöscht: /mnt/home/root/sicherung mit 3 Dateien.
```

## Filter für Pipes und Umleitung

Mehr dazu: [Shell](shell.html). Filter lesen aus einer Pipe (`a | b`) oder mit `<` aus einer Datei. Jede Ausgabe lässt sich mit `>` in eine Datei schreiben oder mit `>>` anhängen.

| Aufruf | Was er tut | Beispiel | Recht |
| -- | -- | -- | -- |
| `grep <text>` | Nur Zeilen mit dem Text, Groß- und Kleinschreibung zählt | <code>ps &#124; grep counter</code> | |
| `wc` | Zeilen, Wörter und Zeichen zählen | <code>help &#124; wc</code> | |
| `head [anzahl]` | Erste Zeilen, ohne Angabe 10, auch `-n 5` | <code>help &#124; head 3</code> | |
| `tail [anzahl]` | Letzte Zeilen, ohne Angabe 10, auch `-n 5` | <code>help &#124; tail -n 2</code> | |
| `sort` | Nach Zeichencode sortieren (Großbuchstaben vor kleinen) | `sort < liste.txt` | |

## Prozesse

Mehr dazu: [Prozesse und Scheduler](prozesse.html)

| Aufruf | Was er tut | Beispiel | Recht |
| -- | -- | -- | -- |
| `ps` | Alle Prozesse mit PID, Zustand, Priorität, Besitzer, Schritten und Ausgabe | `ps` | |
| `start <name> [prio]` | Beispielprozess starten: `counter`, `clock` oder `busy`. Setzt `$!`. | `start counter` | |
| `kill <pid>` | Prozess beenden, gibt Speicher und Sperren frei | `kill 2` | (P) |
| `block <pid>` | Prozess blockieren | `block 2` | (P) |
| `unblock <pid>` | Blockierten Prozess wecken | `unblock 2` | (P) |
| `context <pid>` | Thread, Stack und gesicherte Register | `context 2` | (P) |
| <code>sched [fcfs&#124;sjf&#124;rr&#124;prio]</code> | Scheduling-Strategie anzeigen oder wechseln | `sched prio` | |
| `quantum <ticks>` | Zeitscheibe für Round Robin setzen | `quantum 3` | |
| `nice <pid> <priorität>` | Priorität setzen, höhere Zahl hat Vorrang | `nice 2 8` | (P) |
| `schedstat` | Warte-, Durchlauf- und Antwortzeiten der Prozesse | `schedstat` | |
| `schedtest` | Alle Strategien mit denselben drei Aufträgen vergleichen | `schedtest` | |

## Synchronisation und Deadlocks

Mehr dazu: [Synchronisation, Deadlocks und Nachrichten](synchronisation.html)

| Aufruf | Was er tut | Beispiel | Recht |
| -- | -- | -- | -- |
| `locks` | Betriebsmittel, Mutexe und Semaphoren mit Besitzer und Warteschlange | `locks` | |
| <code>deadlock demo&#124;check</code> | Zwei Prozesse in einen Deadlock schicken, Deadlock suchen | `deadlock check` | |
| <code>banker on&#124;off</code> | Banker-Algorithmus ein- oder ausschalten, ohne Angabe den Stand zeigen | `banker on` | |
| `prodcons` | Zwei Erzeuger und ein Verbraucher mit Semaphoren und Mutex | `prodcons` | |

## Nachrichten

| Aufruf | Was er tut | Beispiel | Recht |
| -- | -- | -- | -- |
| <code>msg send&#124;sendsync &lt;pid&gt; &lt;text&gt;</code> | Nachricht in die Mailbox eines Prozesses, `sendsync` startet einen Sendeprozess, der auf die Abholung wartet | `msg send 3 Hallo Prozess` | (P) |
| `mailbox <pid>` | Nachrichten in der Mailbox (höchstens 8) | `mailbox 3` | (P) |
| <code>ipcdemo sync&#124;async</code> | Ping, Pong und Logger tauschen Nachrichten aus | `ipcdemo sync` | |

## Speicher (Rahmen und Seiten)

Mehr dazu: [Speicherverwaltung](speicherverwaltung.html). Adressen gehen dezimal oder mit `0x`.

| Aufruf | Was er tut | Beispiel | Recht |
| -- | -- | -- | -- |
| `mem` | Rahmen gesamt, belegt und frei | `mem` | |
| `frames` | Rahmentabelle als Karte, `#` belegt, `.` frei | `frames` | |
| `alloc <pid> <seiten>` | Einem Prozess Seiten geben | `alloc 2 3` | (P) |
| `pagetable <pid>` | Seitentabelle: Rahmen, vorhanden, Rechte, Adressen | `pagetable 2` | (P) |
| `free <pid> <seite>` | Eine Seite freigeben | `free 2 1` | (P) |
| `translate <pid> <adresse>` | Adresse Schritt für Schritt übersetzen, zeigt einen Page Fault | `translate 2 0x1010` | (P) |

## Fragmentierung

| Aufruf | Was er tut | Beispiel | Recht |
| -- | -- | -- | -- |
| `malloc <größe>` | Block belegen, in Byte oder mit `K`. Die Blocknummer steht danach in `$!` | `malloc 4K` | |
| `mfree <id>` | Block freigeben | `mfree 2` | |
| `memmap` | Blockbereich als Karte und Liste | `memmap` | |
| <code>strategy first&#124;best&#124;worst</code> | Vergabestrategie zeigen oder umschalten | `strategy best` | |
| `fragstat` | Externe und interne Fragmentierung | `fragstat` | |
| `compact` | Blöcke zusammenschieben | `compact` | |
| `fragtest` | First, Best und Worst Fit an derselben Folge vergleichen | `fragtest` | |

## Speicherschutz

| Aufruf | Was er tut | Beispiel | Recht |
| -- | -- | -- | -- |
| <code>protect &lt;pid&gt; &lt;seite&gt; r&#124;rw&#124;rwx</code> | Rechte einer Seite setzen (auch `-` für keine) | `protect 2 1 r` | (P) |
| `peek <pid> <adresse>` | Ein Byte als Prozess lesen | `peek 2 4100` | (P) |
| `poke <pid> <adresse> <wert>` | Ein Byte (0 bis 255) als Prozess schreiben | `poke 2 5 42` | (P) |
| `memlog` | Abgelehnte Zugriffe | `memlog` | |
| <code>share &lt;pid&gt; &lt;seite&gt; &lt;ziel&gt; r&#124;rw</code> | Seite eines Prozesses bei einem zweiten einblenden | `share 2 0 3 r` | (P) |
| `memdemo` | Erlaubte und verbotene Zugriffe vorführen | `memdemo` | |

Beispiel:

```
root@VibanOS /mnt/home/root> protect 2 1 r
Seite 1 von Prozess 2: r--
root@VibanOS /mnt/home/root> poke 2 4100 7
Schutzverletzung: Prozess 2, Seite 1 erlaubt diesen Zugriff nicht. Steht in memlog.
root@VibanOS /mnt/home/root> poke 2 5 42
Adresse 5 von Prozess 2 ist jetzt 42.
root@VibanOS /mnt/home/root> share 2 0 3 r
Seite 0 von Prozess 2 ist bei Prozess 3 Seite 1 (r--), Adresse 4096.
root@VibanOS /mnt/home/root> peek 3 4101
Adresse 4101 von Prozess 3: 42 (0x2a)
```

## Nutzer

Mehr dazu: [Nutzer und Rechte](nutzer-und-rechte.html)

| Aufruf | Was er tut | Beispiel | Recht |
| -- | -- | -- | -- |
| `whoami` | Angemeldeten Nutzer anzeigen | `whoami` | |
| `users` | Alle Nutzer mit ID und Gruppen | `users` | |
| `useradd <name>` | Nutzer anlegen, fragt nach dem Passwort. Name: a-z, 0-9, `-`, `_`, höchstens 16 Zeichen. | `useradd anna` | UserManage |
| `userdel <name>` | Nutzer löschen, fragt nach „ja“, der Ordner bleibt | `userdel anna` | UserManage |
| `passwd` | Eigenes Passwort ändern, fragt nach altem und neuem | `passwd` | |
| `su [name]` | Nutzer wechseln, ohne Namen zu root. root braucht kein Passwort. | `su anna` | |
| `login [name]` | Neu anmelden: leeres Terminal, eigener Ordner | `login anna` | |
| `logout` | Abmelden, zurück zum Anmeldebildschirm | `logout` | |

## Gruppen und Rechte

| Aufruf | Was er tut | Beispiel | Recht |
| -- | -- | -- | -- |
| `groups [nutzer]` | Gruppen eines Nutzers | `groups anna` | |
| `groupadd <name>` | Gruppe anlegen | `groupadd team` | ChangePermissions |
| `groupdel <name>` | Gruppe löschen, `admin` und `users` bleiben | `groupdel team` | ChangePermissions |
| <code>usermod -aG&#124;-rG &lt;gruppe&gt; &lt;nutzer&gt;</code> | Nutzer in eine Gruppe aufnehmen oder aus ihr entfernen | `usermod -aG admin anna` | ChangePermissions |
| `perms [nutzer]` | Systemrechte und über welche Gruppe | `perms anna` | |
| `sudo <befehl>` | Befehl mit den Rechten der eigenen Gruppen, fragt nach dem eigenen Passwort. Nur für Mitglieder von `admin`. | `sudo ls /system` | |

## Treiber, Systemaufrufe, Interrupts

Mehr dazu: [Treiber, Systemaufrufe und Interrupts](treiber-und-interrupts.html)

| Aufruf | Was er tut | Beispiel | Recht |
| -- | -- | -- | -- |
| `drivers` | Treiber mit Status | `drivers` | |
| `send <text>` | Zeile über COM1 senden, erscheint im Terminal von `cosmos run` | `send Hallo vom Gast` | |
| `receive` | Über COM1 empfangene Nachrichten anzeigen | `receive` | |
| `chat` | Chat mit der Gegenstelle an COM1, `exit` beendet ihn | `chat` | |
| <code>driver start&#124;stop &lt;name&gt;</code> | Treiber starten oder stoppen | `driver stop speaker` | DriverManage |
| `inb <port>` | Ein Byte von einem I/O-Port lesen, dezimal oder mit `0x`. Systemaufruf, nur im Kernelmode | `inb 0x3FD` | DriverManage |
| `outb <port> <wert>` | Ein Byte auf einen I/O-Port schreiben. Systemaufruf, nur im Kernelmode | `outb 0x3F8 65` | DriverManage |
| `beep <frequenz> <ms>` | Ton über den PC-Speaker, 20 bis 20000 Hz, bis 10000 ms. Escape bricht ab | `beep 440 500` | |
| `syscalls` | Systemaufrufe mit Nummer und Modus | `syscalls` | |
| <code>strace [on&#124;off]</code> | Systemaufrufe mitprotokollieren, ohne Argument die letzten Einträge | `strace on` | |
| `syscall <nr> [args]` | Einen Systemaufruf direkt auslösen (zum Testen) | `syscall 6` | |
| `interrupts` | Interrupts mit Zähler | `interrupts` | |
| `uptime` | Laufzeit, gezählt vom Timer-Interrupt | `uptime` | |
| <code>signal &lt;pid&gt; TERM&#124;STOP&#124;CONT&#124;USR1</code> | Signal an einen Prozess, auch als Nummer (15, 19, 18, 10) | `signal 2 STOP` | (P) |
| `slice [0-10]` | Zeitscheibe in Timer-Interrupts zeigen oder setzen, 0 aus | `slice 3` | |

## Skripte

Mehr dazu: [Skripte](skripte.html)

| Aufruf | Was er tut | Beispiel | Recht |
| -- | -- | -- | -- |
| <code>sh [-x&#124;-p] &lt;skript&gt;</code> | Skript Zeile für Zeile ausführen, `-x` zeigt jede Zeile, `-p` nur den Text. `demo.sh` ist eingebaut. | `sh demo.sh` | |
| `sleep <sekunden>` | Warten, auch `0.5`, höchstens 600 | `sleep 2` | |
| `set` | Variablen anzeigen. Setzen mit `name=wert`, lesen mit `$name`. | `set` | |
| `vorfuehrung [schritt] [datei]` | Vorführung mit Autopilot, Leertaste: nächster Schritt, Escape: Ende. Ohne Datei `vorfuehrung.txt` im aktuellen Ordner oder der eingebaute Ablauf. Mehr unter [Vorführung](vorfuehrung.html#autopilot) | `vorfuehrung 22` | |

## Netzwerk

Mehr dazu: [Netzwerk](netzwerk.html). Braucht eine Netzwerkkarte (`cosmos run --disk disk.img --nic e1000e`).

| Aufruf | Was er tut | Beispiel | Recht |
| -- | -- | -- | -- |
| `ifconfig` | Karte, Adresse, Gateway, gezählte Pings | `ifconfig` | |
| `ping <adresse> [anzahl]` | Echos an eine IPv4-Adresse, ohne Angabe 4, höchstens 100 | `ping 10.0.2.2` | |

## Kein Befehl, aber nützlich

| Eingabe | Wirkung |
| -- | -- |
| `name=wert` | Variable setzen, gilt bis zum Nutzerwechsel |
| Pfeil auf / ab | Frühere Eingaben |
| Bild auf / ab | Im Terminal blättern |
| Tab | Befehl oder Namen ergänzen |
| Escape | Laufende Arbeit (`cp -r`, `rm -r`, `ping`, `sleep`, `sh`) abbrechen |
