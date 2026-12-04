---
layout: default
title: Vorlage für Themenseiten
---

# Vorlage für Themenseiten

Jedes Teilsystem von VibanOS hat eine eigene Seite in `docs/`. Damit alle Seiten gleich aufgebaut sind, kopierst du für ein neues Thema den Block unten in eine neue Datei, etwa `docs/scheduling.md`, und füllst ihn aus. Danach trägst du die Seite in der Liste auf der [Startseite](index.html#themen) ein.

Regeln:

- **Kurz und für Außenstehende.** Mitstudierende und Prüfer sollen das Thema in fünf Minuten verstehen. Einzelheiten zum Code gehören in die [Architektur](architektur.html) oder als Kommentar in den Code.
- **Nur, was es wirklich gibt.** Befehle, Optionen und Ausgaben stammen aus dem Code (`VibanOS/Shell/CommandList.cs` und `VibanOS/Shell/Commands/`). Ausgaben kopierst du aus dem Terminal von VibanOS, nicht aus dem Gedächtnis.
- **Das Warum gehört dazu.** Unter „Entscheidungen und warum“ steht, warum wir es so gebaut haben und wie wir darauf kamen, nicht nur, wie es funktioniert.
- **Ehrlich bei den Grenzen.** Was fehlt oder nur simuliert ist, steht unter „Bekannte Einschränkungen“.
- **Links ins Repo** zeigen auf den Branch `development`: `https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/...`. Links auf andere Doku-Seiten enden auf `.html`, etwa `[Befehle](befehle.html)`.
- Ein `|` in einer Tabellenzelle trennt sonst die Spalten. In Code schreibt man dort `<code>ps &#124; grep counter</code>` statt Backticks, denn auf der Doku-Seite (kramdown) bliebe ein `\|` mit Schrägstrich stehen.
- Wer ein Feature fertigstellt, ergänzt im selben Pull Request die passende Seite und [`befehle.md`](befehle.html).

## Der Block zum Kopieren

````markdown
---
layout: default
title: Name des Themas
---

# Name des Themas

Aufgaben: VIB-… · Code: [`VibanOS/Ordner/`](https://github.com/DHGE2025/VibanOS/tree/development/VibanOS/Ordner)

## Worum es geht

Drei bis sechs Sätze Theorie: Was ist das? Warum braucht ein Betriebssystem das?
Welche Begriffe muss man kennen?

## So ist es in VibanOS umgesetzt

Zwei, drei Sätze zum Aufbau, dann die wichtigsten Klassen:

| Klasse | Datei | Aufgabe |
| -- | -- | -- |
| `Beispiel` | [`Ordner/Beispiel.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Ordner/Beispiel.cs) | Was sie tut, in einem Satz |

## Entscheidungen und warum

- **Die Entscheidung in einem Satz.** Warum wir es so gemacht haben, was die Alternative gewesen wäre und wie wir darauf kamen.

## Befehle

| Befehl | Was er tut |
| -- | -- |
| `befehl <argument>` | Kurz und knapp |

Alle Befehle mit Beispielen stehen unter [Befehle](befehle.html).

## So führt man es vor

Ein kurzer Ablauf, den man im Terminal abtippen kann, mit echter Ausgabe:

```
root@VibanOS /mnt/home/root> befehl
Ausgabe
```

Was man dabei zeigt und erklärt, in ein paar Sätzen.

## Bekannte Einschränkungen

- Was fehlt, was nur simuliert ist, was COSMOS nicht hergibt.

## Weiterlesen

- [Architektur](architektur.html#passender-abschnitt)
````
