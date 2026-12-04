---
layout: default
---

# VibanOS

VibanOS ist ein eigenes Betriebssystem, geschrieben in C# mit [COSMOS](https://github.com/CosmosOS/Cosmos) 3.0. Es startet in einer virtuellen Maschine (QEMU) und hat eine dunkle Oberfläche, die an macOS angelehnt ist: Anmeldebildschirm, Schreibtisch mit Menüleiste und Dock, Fenster, Terminal und Dateien.

![Der Schreibtisch von VibanOS](design/schreibtisch.png)

## Was VibanOS schon kann

| Bereich | Was es gibt |
| -- | -- |
| Oberfläche | Schreibtisch, Fenster zum Ziehen, Vergrößern und Schließen, Dock, Menüleiste mit Uhr, Suche mit Strg+Leertaste, Mitteilungen, Sperrbildschirm und Bildschirmschoner |
| Apps | Terminal, Dateien, Texteditor, Aktivitätsanzeige, Systemeinstellungen, Philosophen, das Spiel Schlange, „Über VibanOS“ |
| Shell | 99 Befehle, Pipes und Umleitung, Tab-Vervollständigung, Skripte mit `sh` |
| Nutzer | Anmeldung mit Passwort, Nutzer und Gruppen, Rechte, `sudo` |
| Festplatte | FAT-Dateisystem auf `disk.img`, eigener Ordner je Nutzer, Dateirechte |
| Kern | Prozesse und vier Scheduling-Strategien, Speicherverwaltung mit Seiten, Blöcken und Speicherschutz, Systemaufrufe, Mailbox, Mutex, Semaphore, Deadlock-Erkennung |
| Hardware | Treiber für COM1, PC-Speaker und Netzwerkkarte, Timer-Interrupt, `ping` |
| Einstellungen | Auflösung, Akzentfarbe, Hintergrundbild, Tastatur Deutsch/US, großer Mauszeiger, je Nutzer gespeichert |
| Vortrag | Vorführung mit Autopilot (`vorfuehrung`) und Vortragsansicht in der Werkstatt |

Wie die Teile zusammenhängen, steht in der [Architektur](architektur.html). Wie alles aussieht, legt das [Designsheet](design/designsheet.html) fest.

## Themen

Jedes Teilsystem hat eine eigene Seite: kurz die Theorie, wie es in VibanOS umgesetzt ist, welche Befehle es gibt, wie man es vorführt und was noch fehlt.

| Thema | Aufgaben |
| -- | -- |
| [Shell](shell.html): Befehle, Pipes, Umleitung | VIB-1, VIB-24, VIB-32 |
| [Skripte](skripte.html): `sh`, Variablen, `if`, `for` | VIB-28 |
| [Dateisystem und Dateirechte](dateisystem.html) | VIB-2, VIB-18, VIB-26 |
| [Prozesse und Scheduler](prozesse.html) | VIB-3, VIB-15 (VIB-36 Multicore abgebrochen) |
| [Speicherverwaltung](speicherverwaltung.html): Rahmen, Fragmentierung, Speicherschutz | VIB-5, VIB-6, VIB-7 |
| [Synchronisation, Deadlocks und Nachrichten](synchronisation.html) | VIB-8, VIB-13 |
| [Treiber, Systemaufrufe und Interrupts](treiber-und-interrupts.html) | VIB-9 bis VIB-11, VIB-14 (VIB-12 abgebrochen) |
| [Netzwerk](netzwerk.html) | VIB-23 |
| [Nutzer und Rechte](nutzer-und-rechte.html) | VIB-16, VIB-17, VIB-27 |
| [Oberfläche](oberflaeche.html) | VIB-27, VIB-37 und die Apps |
| [Automatische Prüfung](pruefen.html): GitHub Actions | VIB-31 |

Dazu: [alle Befehle mit Beispielen](befehle.html), der [Ablauf der Vorführung](vorfuehrung.html) für die Präsentation und die [Vorlage](vorlage-thema.html) für neue Themenseiten. Bauen und starten steht im [README](https://github.com/DHGE2025/VibanOS#readme).

## Wie wir arbeiten

- Der Code liegt auf [GitHub](https://github.com/DHGE2025/VibanOS), gearbeitet wird auf dem Branch `development`.
- Die Aufgaben stehen in Linear im Team **VIB**, jede hat eine Kennung wie `VIB-23`.
- Mit der **Werkstatt** holt, baut und startet man jeden Branch per Klick.
- Jede Änderung kommt als Pull Request gegen `development` und wird von Antonio geprüft. Vorher prüft GitHub Actions jeden PR von selbst ([Automatische Prüfung](pruefen.html)).

Wie das Schritt für Schritt geht, steht unter [Implementierung](implementierung.html).

## Team

| Name | Rolle | GitHub |
| -- | -- | -- |
| Antonio | Lead Developer | [TheScoutSky](https://github.com/TheScoutSky) |
| Basti | Entwickler | [Sebastian69479](https://github.com/Sebastian69479) |
| Niclas | Entwickler | [Reso0007](https://github.com/Reso0007) |
| Vicken | Entwickler | |
| Finn | Entwickler | [honigkuchenpferd64](https://github.com/honigkuchenpferd64) |

Antonio leitet das Projekt, übernimmt die schwersten Aufgaben im Kern und prüft jeden Pull Request.
