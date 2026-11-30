---
layout: default
title: Dateisystem und Dateirechte
---

# Dateisystem und Dateirechte

Aufgaben: VIB-2 (Dateisystem), VIB-18 (Zugriffsbeschränkung), VIB-26 (`cp -r`, `rm -r`) · Code: [`VibanOS/FileSystem/`](https://github.com/DHGE2025/VibanOS/tree/development/VibanOS/FileSystem), [`Shell/Commands/FileCommands.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Shell/Commands/FileCommands.cs)

## Worum es geht

Ein Dateisystem legt fest, wie Dateien und Ordner auf einem Datenträger abgelegt werden: Namen, Größe, wo die Daten liegen und welche Blöcke frei sind. Das Betriebssystem versteckt diese Einzelheiten hinter einfachen Operationen wie Anlegen, Lesen, Schreiben, Verschieben und Löschen, damit Programme nicht selbst Sektoren zählen müssen. In einem Mehrbenutzersystem kommt der Zugriffsschutz dazu: Jede Datei hat einen Besitzer und eine Gruppe, und Rechte wie rwx (lesen, schreiben, ausführen) legen fest, wer was darf. Unix schreibt sie oktal, `640` heißt etwa: Besitzer rw, Gruppe r, andere nichts.

## So ist es in VibanOS umgesetzt

Die Festplatte ist die Datei `disk.img`, die QEMU als Platte einbindet. COSMOS bringt einen FAT-Treiber mit. `Hardware.MountDisk()` hängt die erste FAT-Partition beim Start unter `/mnt/` ein, danach arbeitet der Code mit den normalen .NET-Klassen `File` und `Directory`. Eine neue, leere Platte richtet `format` ein (Partitionstabelle und FAT). Auf der Platte liegen `system/` (Nutzer, Gruppen, Rechte, nur für Administratoren) und `home/<name>/` je Nutzer.

FAT kennt keine Rechte. Deshalb stehen sie in einer eigenen Datei `system/permissions.txt`, eine Zeile je Eintrag (`rechte;besitzer;gruppe;pfad`). Ein Eintrag ohne eigene Zeile erbt die Rechte des nächsten Ordners darüber, ohne w für Gruppe und andere. Home-Ordner haben 700, Neues bekommt 644 (Dateien) und 755 (Ordner). Jeder Zugriff, im Terminal wie in der App Dateien, geht durch dieselbe Prüfung `Vfs.CanAccess`: x an jedem Ordner auf dem Weg, r zum Lesen, w am Ordner zum Anlegen, Löschen und Umbenennen. root und Administratoren mit `sudo` dürfen alles.

| Klasse | Datei | Aufgabe |
| -- | -- | -- |
| `Vfs` | [`FileSystem/Vfs.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/FileSystem/Vfs.cs) | Pfade auflösen, zentrale Rechteprüfung `CanAccess`, feste Pfade schützen (`IsFixed`) |
| `FileModes`, `FileRights` | [`FileSystem/FileModes.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/FileSystem/FileModes.cs) | Rechte, Besitzer und Gruppe aus `system/permissions.txt`, Vererbung, Anzeige wie `-rw-r--r--` |
| `FileCommand` und Unterklassen | [`Shell/Commands/FileCommands.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Shell/Commands/FileCommands.cs) | Alle Dateibefehle, gemeinsame Prüfung in `Target` |
| `RemoveJob`, `CopyJob` | ebenda | `rm -r` und `cp -r` in Schritten, mit Abbruch und Aufräumen |
| `Hardware.MountDisk`, `FormatDisk`, `DiskSpace` | [`Platform/Hardware.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Platform/Hardware.cs) | Einhängen und Einrichten über COSMOS |
| `FilesWindow` | [`Gui/FilesWindow.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Gui/FilesWindow.cs) | Die App Dateien: blättern, ansehen, neuer Ordner, umbenennen, löschen |

## Befehle

| Befehl | Was er tut |
| -- | -- |
| `ls [-l] [ordner]` | Inhalt anzeigen, mit `-l` Rechte, Besitzer und Gruppe |
| `cd <ordner>`, `pwd` | Ordner wechseln, aktuellen Ordner zeigen |
| `mkdir`, `touch` | Ordner oder leere Datei anlegen |
| `cat`, `write` | Datei anzeigen, Text in eine Datei schreiben |
| `cp [-r]`, `mv`, `rm [-r]` | Kopieren, verschieben oder umbenennen, löschen |
| `chmod <rechte> <name>` | Rechte ändern (nur der Besitzer) |
| `chown <nutzer>[:<gruppe>] <name>` | Besitzer ändern, braucht das Recht UserManage |
| `df` | Platz auf der Platte |
| `format` | Leere Platte einrichten, braucht das Recht DriverManage |

## So führt man es vor

```
root@VibanOS /mnt/home/root> mkdir projekt
root@VibanOS /mnt/home/root> cd projekt
root@VibanOS /mnt/home/root/projekt> write notiz.txt Hallo aus VibanOS
root@VibanOS /mnt/home/root/projekt> cat notiz.txt
Hallo aus VibanOS
root@VibanOS /mnt/home/root/projekt> cp notiz.txt kopie.txt
root@VibanOS /mnt/home/root/projekt> chmod 600 notiz.txt
-rw------- root admin /mnt/home/root/projekt/notiz.txt
root@VibanOS /mnt/home/root/projekt> ls -l
-rw-r--r-- root     admin    kopie.txt
-rw------- root     admin    notiz.txt
root@VibanOS /mnt/home/root/projekt> cd ..
root@VibanOS /mnt/home/root> df
/mnt/  64 MB gesamt, 4 MB belegt, 60 MB frei
```

Den Schutz zeigt man mit einem zweiten Nutzer (siehe [Nutzer und Rechte](nutzer-und-rechte.html)): Als `anna` meldet `ls /home/root` „Zugriff verweigert“, weil fremde Home-Ordner 700 haben. Außerdem die App Dateien im Dock öffnen und denselben Ordner zeigen. Zahlen bei `df` hängen von der Platte ab.

## Bekannte Einschränkungen

- Nur FAT, und nur die erste Partition. Groß- und Kleinschreibung zählt nicht, und jeder lange Name hat einen Kurznamen wie `SYSTEM~1`. Pfade mit `~` sind deshalb Administratoren vorbehalten, und `cp -r`, `mv` und `rm -r` nehmen bei Ordnern keine.
- Die Rechte stehen in einer Datei neben FAT. Wer die Platte außerhalb von VibanOS einhängt, sieht alles.
- `cp` und `mv` überschreiben nichts, es gibt keine Platzhalter wie `*`.
- `rm -r` und `cp -r` brauchen je Schritt einen Durchlauf der Kernel-Schleife (mindestens 10 ms), 1000 Dateien also gut zehn Sekunden, höchstens 2000 Einträge.
- Die Vorschau in der App Dateien liest nur die ersten 8 KB. Duplizieren gibt es dort noch nicht (offen in VIB-2).
- Ohne `--disk` gibt es kein Dateisystem. Dateibefehle melden das, Nutzer gelten nur bis zum Ausschalten.
- Vor dem Beenden `shutdown` tippen, sonst sind Schreibvorgänge eventuell nicht auf der Platte.

## Weiterlesen

- [Architektur](architektur.html): Abschnitt „Festplatte und Dateien“ mit allen Regeln zu `mv`, `rm`, `cp -r` und den Dateirechten
- [README](https://github.com/DHGE2025/VibanOS#readme): Abschnitt „Die Festplatte“
