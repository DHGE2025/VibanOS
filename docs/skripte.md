---
layout: default
title: Skripte
---

# Skripte

Aufgabe: VIB-28 · Code: [`VibanOS/Shell/Commands/ScriptCommands.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Shell/Commands/ScriptCommands.cs)

## Worum es geht

Ein Shell-Skript ist eine Textdatei mit Befehlen, die die Shell Zeile für Zeile so ausführt, als hätte man sie getippt. Damit lassen sich wiederkehrende Abläufe automatisieren, etwa das Einrichten nach der Anmeldung oder eine Vorführung. Damit ein Skript mehr kann als eine feste Liste, kennen Shells Variablen, Bedingungen und Schleifen. Unter Unix ist das `sh` mit seinen Nachfolgern wie `bash`.

## So ist es in VibanOS umgesetzt

`sh <datei>` liest das Skript (höchstens 64 KB) und startet einen `ScriptJob`: Je Durchlauf der Kernel-Schleife führt er eine Zeile aus, die Oberfläche bleibt also bedienbar. Startet eine Zeile selbst Arbeit in Schritten (`rm -r`, `sleep`, ein weiteres `sh`) oder fragt nach (`rm -r`, `sudo`), geht das Skript erst danach weiter. Vor der ersten Zeile prüft es, ob `if`/`fi` und `for`/`done` zusammenpassen. Meldet eine Zeile einen Fehler, bricht es mit der Nummer dieser Zeile ab. Escape bricht von Hand ab.

| Klasse | Datei | Aufgabe |
| -- | -- | -- |
| `ShCommand` | [`ScriptCommands.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Shell/Commands/ScriptCommands.cs) | Befehl `sh`: Datei lesen oder eingebautes Skript nehmen, `autostart.sh` nach der Anmeldung |
| `ScriptJob` | ebenda | Führt das Skript in Schritten aus: Kommentare, `if`, `for`, `set -x`, Abbruch bei Fehlern |
| `BuiltInScripts` | ebenda | Eingebaute Skripte, bisher `demo.sh` für die [Vorführung](vorfuehrung.html) |
| `SleepCommand`, `SleepJob` | ebenda | `sleep`, gezählt am Timer-Interrupt |
| `Shell.Expand` | [`Shell/Shell.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Shell/Shell.cs) | Ersetzt `$name` vor dem Zerlegen der Zeile |

Was ein Skript kann:

| Zeile | Bedeutung |
| -- | -- |
| `# text` | Kommentar |
| `name=wert`, `$name`, `${name}` | Variable setzen und lesen. Variablen gehören der Shell und gelten auch nach dem Skript im Terminal. |
| `if a == b`, `if a != b`, `if exists name` | Bedingung, mit `!` davor das Gegenteil, dann `else` (wahlweise) und `fi` |
| `for x in a b c` … `done` | Schleife über eine feste Liste von Werten |
| `set -x`, `set +x` | Befehle wie getippt anzeigen, wieder aus. `sh -x datei` schaltet es von Anfang an ein. |
| `sleep 2`, `sleep 0.5` | Warten, höchstens 600 Sekunden |

`demo.sh` ist eingebaut und läuft auch ohne Festplatte. `sh -p demo.sh` zeigt seinen Text. Liegt im aktuellen Ordner eine eigene Datei gleichen Namens, nimmt `sh` diese. `home/<name>/autostart.sh` läuft nach der Anmeldung, aber nicht für root und andere Nutzer mit Systemrechten.

## Befehle

| Befehl | Was er tut |
| -- | -- |
| <code>sh [-x&#124;-p] &lt;skript&gt;</code> | Skript ausführen, `-x` zeigt jede Zeile, `-p` zeigt nur den Text |
| `sleep <sekunden>` | Warten, auch mit Nachkommastellen |
| `set` | Alle Variablen anzeigen |

## So führt man es vor

Ein Skript lässt sich direkt in VibanOS mit `echo` und `>>` schreiben. `\$x` schreibt ein echtes Dollarzeichen in die Datei, sonst würde `$x` schon beim Schreiben ersetzt:

```
root@VibanOS /mnt/home/root> echo "for x in eins zwei drei" > runde.sh
root@VibanOS /mnt/home/root> echo "echo Runde \$x" >> runde.sh
root@VibanOS /mnt/home/root> echo done >> runde.sh
root@VibanOS /mnt/home/root> cat runde.sh
for x in eins zwei drei
echo Runde $x
done
root@VibanOS /mnt/home/root> sh runde.sh
Runde eins
Runde zwei
Runde drei
root@VibanOS /mnt/home/root> echo unsinn >> runde.sh
root@VibanOS /mnt/home/root> sh runde.sh
Runde eins
Runde zwei
Runde drei
Unbekannter Befehl: unsinn. 'help' zeigt alle Befehle.
sh runde.sh: abgebrochen nach dem Fehler in Zeile 4.
```

Danach `sh demo.sh`: Es zählt herunter und führt Nutzer, Dateisystem, Prozesse, Speicher, Treiber, Systemaufrufe und Interrupts vor, jeden Befehl mit `set -x` sichtbar. Während es läuft, steht in der Eingabezeile „sh demo.sh: Zeile … von …, Escape bricht ab“.

## Bekannte Einschränkungen

- Kein Rechnen (`$((x+1))`), kein `while`, keine Funktionen, keine Ausgabe eines Befehls in einer Variablen (`$(befehl)`). `for` läuft nur über eine feste Liste.
- Ein Skript bricht beim ersten Fehler ab, es gibt kein `|| true` und keinen Rückgabewert.
- Kommentarzeilen lassen sich mit dem deutschen Layout von COSMOS nicht tippen (`#` fehlt), in Dateien von außen gehen sie.
- Nach einem Nutzerwechsel endet ein laufendes Skript, die Variablen sind dann leer.
- `autostart.sh` läuft für Nutzer mit Systemrechten nicht, auch nicht seit es Dateirechte gibt (VIB-18).

## Weiterlesen

- [Architektur](architektur.html): Abschnitt „Skripte (VIB-28)“
- [Vorführung](vorfuehrung.html)
