---
layout: default
title: Shell
---

# Shell

Aufgaben: VIB-1 (Befehle), VIB-24 (Pipes und Umleitung), VIB-32 (Tab) · Code: [`VibanOS/Shell/`](https://github.com/DHGE2025/VibanOS/tree/development/VibanOS/Shell)

## Worum es geht

Die Shell ist die Kommandozeile eines Betriebssystems: Sie liest eine Zeile, zerlegt sie in Befehl und Argumente, ruft den passenden Befehl auf und zeigt seine Ausgabe. Sie ist selbst kein Teil des Kerns, sondern ein Programm, das die Dienste des Kerns benutzt (Dateien, Prozesse, Nutzer). Unix-Shells können außerdem Befehle verketten: Bei einer Pipe `a | b` wird die Ausgabe von `a` zur Eingabe von `b`, mit `>` landet sie in einer Datei. So entstehen aus kleinen Werkzeugen größere.

## So ist es in VibanOS umgesetzt

Jeder Befehl ist eine eigene Klasse, die von `Command` ableitet (`Name`, `Usage`, `Description`, `Execute`). Weil der Kernel keine Reflection kennt, trägt `CommandList` jeden Befehl von Hand ein. Die Shell hält nur Text, das Fenster `TerminalWindow` zeigt ihn an.

Die Kernel-Schleife darf nie blockieren. Deshalb wartet kein Befehl auf Eingaben: Rückfragen (Passwort, „ja“) laufen über `shell.Ask(...)`, und lange Arbeit (`cp -r`, `rm -r`, `ping`, `sleep`, `sh`) läuft als `Job` in Schritten, je Durchlauf der Schleife einer. Solange ein Job läuft, steht sein Fortschritt in der Eingabezeile, und Escape bricht ab.

| Klasse | Datei | Aufgabe |
| -- | -- | -- |
| `Command` | [`Shell/Command.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Shell/Command.cs) | Basisklasse aller Befehle, mit dem nötigen Systemrecht (`Required`) |
| `CommandList` | [`Shell/CommandList.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Shell/CommandList.cs) | Liste aller Befehle, gruppiert nach Aufgabe |
| `Shell` | [`Shell/Shell.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Shell/Shell.cs) | Zeile zerlegen (Anführungszeichen, <code>&#124;</code>, `<`, `>`, `>>`), Variablen ersetzen, Befehl suchen, Rechte prüfen, Rückfragen und Jobs |
| `Job` | [`Shell/Shell.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Shell/Shell.cs) | Arbeit in Schritten, die die Kernel-Schleife nicht anhält |
| `FilterCommand` | [`Shell/Commands/FilterCommands.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Shell/Commands/FilterCommands.cs) | `grep`, `wc`, `head`, `tail`, `sort`: lesen aus der Pipe oder mit `<` |
| `TerminalWindow` | [`Gui/TerminalWindow.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Gui/TerminalWindow.cs) | Eingabezeile, Verlauf, Blättern, Tab-Ergänzung |

Bedienung im Terminal:

- Pfeil auf und ab holen frühere Eingaben zurück, Bild auf und ab blättern.
- Tab ergänzt Befehle und Datei- und Ordnernamen, nach `|` wieder Befehle. Bei mehreren Treffern zeigt ein zweites Tab alle.
- Namen mit Leerzeichen stehen in doppelten Anführungszeichen: `mkdir "Neuer Ordner"`. Einfache Anführungszeichen sind normale Zeichen.
- Variablen: `name=wert` setzt, `$name` oder `${name}` liest, `\$` ist ein echtes Dollarzeichen. `$USER`, `$HOME` und `$PWD` kommen vom System, `$!` ist der zuletzt mit `start` gestartete Prozess. Mehr dazu unter [Skripte](skripte.html).

## Befehle

| Befehl | Was er tut |
| -- | -- |
| `help` | Alle Befehle mit Aufruf und Beschreibung |
| `echo <text>` | Text ausgeben (über den Systemaufruf `write`) |
| `clear` | Terminal leeren |
| `time` | Datum und Uhrzeit |
| `grep <text>` | Nur Zeilen mit dem Text, Groß- und Kleinschreibung zählt |
| `wc` | Zeilen, Wörter und Zeichen zählen |
| `head [anzahl]`, `tail [anzahl]` | Erste oder letzte Zeilen, ohne Angabe 10 (auch `-n 5`) |
| `sort` | Zeilen nach Zeichencode sortieren |
| `set` | Variablen anzeigen |

Alle Befehle mit Beispielen stehen unter [Befehle](befehle.html).

## So führt man es vor

```
root@VibanOS /mnt/home/root> help | grep Prozess
ps                        Alle Prozesse anzeigen
kill <pid>                Prozess beenden
block <pid>               Prozess blockieren, bis unblock ihn weckt
...
root@VibanOS /mnt/home/root> help | wc
84 Zeilen, 632 Wörter, 5582 Zeichen
root@VibanOS /mnt/home/root> ls / > liste.txt
root@VibanOS /mnt/home/root> echo Zweite Zeile >> liste.txt
root@VibanOS /mnt/home/root> cat liste.txt
home/
system/
Zweite Zeile
root@VibanOS /mnt/home/root> sort < liste.txt
Zweite Zeile
home/
system/
root@VibanOS /mnt/home/root> name=Welt
root@VibanOS /mnt/home/root> echo Hallo $name, ich bin $USER in $HOME
Hallo Welt, ich bin root in /mnt/home/root
```

Dabei zeigen: `help` als Einstieg, eine Pipe aus zwei Befehlen, Umleitung in eine Datei, ein Filter liest mit `<` aus der Datei. Danach mit Pfeil auf einen früheren Befehl zurückholen und mit Tab einen Namen ergänzen. `sort` sortiert nach Zeichencode, deshalb steht „Zweite Zeile“ (großes Z) vor „home/“.

## Bekannte Einschränkungen

- Pipes laufen nacheinander, nicht gleichzeitig: Der erste Befehl schreibt alles in eine Liste, dann bekommt der nächste sie. Fehlermeldungen gehen immer ins Terminal, nie in die Pipe.
- Befehle mit Rückfrage (`shell.Ask`) oder mit Arbeit in Schritten (`rm -r`, `ping`, `sleep`, auch `sudo` für andere als root) gehen nicht in einer Pipe oder mit Umleitung, die Shell lehnt das ab.
- `<` geht nur beim ersten Befehl einer Pipe, `>` und `>>` nur beim letzten, jeweils einmal.
- Kein `&` für Hintergrundbefehle (dafür gibt es Prozesse mit `start`), keine Platzhalter wie `*.txt`, keine einfachen Anführungszeichen.
- Mit dem deutschen Tastaturlayout von COSMOS 3.0.99 lassen sich `#` und `'` nicht tippen, `<`, `>` und `|` liegen auf der Taste `#` (allein, mit Umschalt, mit AltGr), siehe [README](https://github.com/DHGE2025/VibanOS#bedienung).

## Weiterlesen

- [Architektur](architektur.html): Abschnitte „Die Kernel-Schleife“ und „Umleitung und Pipes (VIB-24)“
- [README](https://github.com/DHGE2025/VibanOS#readme): Abschnitt „So fügst du einen neuen Befehl hinzu“
