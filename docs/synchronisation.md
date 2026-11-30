---
layout: default
title: Synchronisation, Deadlocks und Nachrichten
---

# Synchronisation, Deadlocks und Nachrichten

Aufgaben: VIB-8 (Deadlocks), VIB-13 (Kommunikation) · Code: [`VibanOS/Sync/`](https://github.com/DHGE2025/VibanOS/tree/development/VibanOS/Sync), [`VibanOS/Ipc/`](https://github.com/DHGE2025/VibanOS/tree/development/VibanOS/Ipc)

## Worum es geht

Prozesse, die gemeinsame Daten oder Geräte benutzen, müssen sich abstimmen, sonst kommen sie sich in die Quere. Ein **Mutex** lässt immer nur einen in einen kritischen Abschnitt, eine **Semaphore** ist ein Zähler, an dem man wartet, bis er größer als null ist (klassisch: Erzeuger und Verbraucher mit einem Puffer). Warten Prozesse im Kreis aufeinander, entsteht ein **Deadlock**: A hält den Drucker und will die Datei, B hält die Datei und will den Drucker. Man kann ihn erkennen (Zyklus im Wartet-auf-Graphen) und auflösen, oder vermeiden, etwa mit dem **Banker-Algorithmus**: Er teilt nur zu, wenn danach noch jeder Prozess mit seinem angemeldeten Höchstbedarf fertig werden kann.

Prozesse können auch Nachrichten austauschen (**IPC**). Beim **asynchronen** Senden legt der Sender die Nachricht in die Mailbox des Empfängers und arbeitet weiter, beim **synchronen** Senden wartet er, bis der Empfänger sie abgeholt hat.

## So ist es in VibanOS umgesetzt

Wartet ein Prozess, blockiert er sich und gibt die CPU ab (siehe [Prozesse](prozesse.html)). `Mutex.Lock` und `Semaphore.Wait` setzen den Zustand `blockiert` selbst, `Unlock` und `Signal` wecken den ersten Wartenden. Alle Sperren, Semaphoren und Betriebsmittel (`drucker`, `datei`) stehen in `OS.Locks`. Endet ein Prozess, auf welchem Weg auch immer, gibt `LockTable.ReleaseAll` seine Sperren und Betriebsmittel frei und weckt die Nächsten.

`deadlock check` reduziert den Betriebsmittelgraphen (wer seinen Bedarf aus dem freien Rest decken kann, wird in Gedanken fertig und gibt alles zurück) und folgt bei den übrig gebliebenen Prozessen den Kanten bis zum Zyklus. Mit `banker on` prüft `Request` dieselbe Reduktion vor jeder Zuteilung mit dem angemeldeten Höchstbedarf (`Claim`).

Jeder Prozess hat eine `Mailbox` mit acht Plätzen. `Send` reiht ein und meldet bei voller Mailbox einen Fehler, `Receive` blockiert bei leerer Mailbox, `SendSync` wartet erst auf Platz und dann auf die Abholung.

| Klasse | Datei | Aufgabe |
| -- | -- | -- |
| `Mutex`, `Semaphore`, `Resource` | [`Sync/Locks.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Sync/Locks.cs) | Sperre, Zähler, Betriebsmittel mit fester Zahl von Einheiten |
| `LockTable` | ebenda | Verzeichnis `OS.Locks`: Freigabe beim Beenden, Deadlock-Suche (`FindDeadlock`), Banker |
| `GrabberProcess`, `ProdCons`, `ProducerProcess`, `ConsumerProcess` | [`Processes/DemoProcesses.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Processes/DemoProcesses.cs) | Prozesse für `deadlock demo` und `prodcons` |
| `Mailbox`, `Message` | [`Ipc/Mailbox.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Ipc/Mailbox.cs) | `Send`, `SendSync`, `Receive`, `TryReceive` |
| `DiningTable`, `Philosopher` | [`Sync/Philosophers.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Sync/Philosophers.cs) | Die speisenden Philosophen der App Philosophen, Gabeln `gabel1` bis `gabel5` in `OS.Locks` |
| `PingProcess`, `PongProcess`, `LoggerProcess` | [`Ipc/DemoProcesses.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Ipc/DemoProcesses.cs) | Prozesse für `ipcdemo` |

## Befehle

| Befehl | Was er tut |
| -- | -- |
| `locks` | Sperren, Semaphoren und Betriebsmittel mit Besitzer und Warteschlange |
| <code>deadlock demo&#124;check</code> | Zwei Prozesse in einen Deadlock laufen lassen, Deadlock suchen |
| <code>banker on&#124;off</code> | Deadlock-Vermeidung ein- und ausschalten, ohne Angabe den Stand zeigen |
| `prodcons` | Zwei Erzeuger und ein Verbraucher mit Puffer für vier Werte |
| <code>msg send&#124;sendsync &lt;pid&gt; &lt;text&gt;</code> | Nachricht an einen Prozess, asynchron oder synchron |
| `mailbox <pid>` | Mailbox eines Prozesses anzeigen |
| <code>ipcdemo sync&#124;async</code> | Ping, Pong und Logger tauschen Nachrichten aus |

## So führt man es vor

**Deadlock erkennen und auflösen:**

```
root@VibanOS /mnt/home/root> deadlock demo
Prozess 6 holt erst drucker, dann datei. Prozess 7 holt erst datei, dann drucker.
Ohne Schutz hält gleich jeder eins und wartet auf das andere. 'deadlock check' findet das, 'banker on' verhindert es.
root@VibanOS /mnt/home/root> locks
NAME      ART             STAND                      WARTEND
drucker   Betriebsmittel  0 von 1 frei, hält 6       7
datei     Betriebsmittel  0 von 1 frei, hält 7       6
Banker-Algorithmus aus. 'deadlock check' sucht einen Deadlock.
root@VibanOS /mnt/home/root> deadlock check
Deadlock zwischen 2 Prozessen:
  Prozess 6 (deadlock1) wartet auf datei, gehalten von Prozess 7 (deadlock2)
  Prozess 7 (deadlock2) wartet auf drucker, gehalten von Prozess 6 (deadlock1)
'kill <pid>' beendet einen davon und gibt frei, was er hält.
root@VibanOS /mnt/home/root> kill 7
Prozess 7 beendet.
root@VibanOS /mnt/home/root> deadlock check
Kein Deadlock: Jeder wartende Prozess kann irgendwann weitermachen.
```

**Deadlock vermeiden:** `banker on`, dann `deadlock demo` und ein paarmal `ps`. Der zweite Prozess wartet („will datei“), bis der erste beide Betriebsmittel hatte und fertig ist, danach stehen beide auf „fertig“. Am Ende `banker off`.

**Erzeuger und Verbraucher:** `prodcons`, dann `locks` (Mutex `puffer`, Semaphoren `frei` und `belegt` mit ihren Zählern) und `ps` (wie viele Werte erzeugt und empfangen sind).

**Nachrichten:**

```
root@VibanOS /mnt/home/root> ipcdemo sync
IPC sync: Ping 4, Pong 3, Logger 2.
Ping: Asynchron abgewiesen, Mailbox voll.
Ping: Wartet synchron auf Platz und Abholung.
Pong: Vor dem Abholen ist Ping blockiert.
Pong: Empfangen: Ping
Ping: Nach Abholung läuft der Sender weiter.
Ping: Antwort: Pong
Logger: PID 3: Pong hat empfangen.
Logger: PID 4: Ping hat gesendet.
root@VibanOS /mnt/home/root> msg send 2 Hallo Logger
Nachricht eingereiht.
Logger: Shell: Hallo Logger
```

Bei `ipcdemo sync` füllt Ping erst die Mailbox von Pong, ein weiteres asynchrones Senden scheitert, das synchrone wartet blockiert, bis Pong abholt. `ipcdemo async` zeigt den Unterschied: Ping läuft nach dem Einreihen sofort weiter. Der Logger empfängt alles, was man ihm mit `msg send` schickt, und schreibt es ins Terminal. `mailbox <pid>` zeigt Nachrichten, die ein Prozess noch nicht abgeholt hat, etwa bei einem `counter`, der keine abholt. Die PIDs und die Reihenfolge der Zeilen hängen davon ab, was vorher lief.

**Die speisenden Philosophen:** Die App Philosophen im Dock setzt fünf Prozesse an einen Tisch. Zwischen je zwei Plätzen liegt eine Gabel, ein Betriebsmittel mit einer Einheit. Jeder denkt eine Weile, nimmt dann die linke und die rechte Gabel, isst und legt beide zurück. Grau denkt, gelb wartet, grün isst, die Liste rechts zählt die Mahlzeiten. Von allein essen sie abwechselnd. „Deadlock erzwingen“ lässt alle zugleich zur linken Gabel greifen: Jeder hält eine und wartet auf die seines Nachbarn, ein roter Kreis verbindet die Plätze, und die Liste zeigt, wer auf wen wartet. Dieselben Gabeln zeigt `locks`, und `deadlock check` findet denselben Zyklus aus fünf Prozessen. „Auflösen“ beendet einen Philosophen, seine Gabeln werden frei, die anderen essen weiter. Mit dem Schalter „Banker-Algorithmus“ (derselbe wie `banker on`) entsteht beim nächsten „Deadlock erzwingen“ keiner: Der Letzte bekommt seine linke Gabel nicht, obwohl sie frei ist, und die App sagt, warum.

![Die App Philosophen](design/philosophen.png)

## Bekannte Einschränkungen

- Mutex und Semaphoren benutzen nur die Vorführprozesse, eigene lassen sich nicht per Befehl anlegen. Die Betriebsmittel sind fest `drucker` und `datei` mit je einer Einheit, dazu die Gabeln `gabel1` bis `gabel5` der App Philosophen.
- Weil die Prozesse kooperativ wechseln (siehe [Prozesse](prozesse.html)), braucht der übrige Kern keine Sperren. Echte Gleichzeitigkeit auf mehreren CPUs gibt es nicht.
- Der Banker-Algorithmus kennt nur Betriebsmittel. Für Sperren meldet niemand einen Höchstbedarf an, Semaphoren zählen bei der Deadlock-Suche nicht mit, weil sie keinen Besitzer haben.
- Prozesse im Deadlock und der Logger aus `ipcdemo` bleiben stehen, bis man sie mit `kill` beendet.
- Eine Mailbox fasst acht Nachrichten, Nachrichten sind nur Text.

## Weiterlesen

- [Architektur](architektur.html): Abschnitt „Prozesse und Kontextwechsel“ (Warten, Mailbox, Banker)
