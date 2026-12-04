---
layout: default
title: Speicherverwaltung
---

# Speicherverwaltung

Aufgaben: VIB-5 (Rahmentabellen), VIB-6 (Fragmentierung), VIB-7 (Speicherschutz) · Code: [`VibanOS/Memory/`](https://github.com/DHGE2025/VibanOS/tree/development/VibanOS/Memory)

## Worum es geht

Das Betriebssystem teilt den Arbeitsspeicher unter den Prozessen auf. Beim **Paging** ist der physische Speicher in gleich große Rahmen (Frames) zerlegt, der Adressraum eines Prozesses in Seiten derselben Größe. Eine Seitentabelle je Prozess sagt, welche Seite in welchem Rahmen liegt. Jede virtuelle Adresse wird so übersetzt: Seite = Adresse / Seitengröße, Offset = Adresse mod Seitengröße, physisch = Rahmen · Seitengröße + Offset. Fehlt die Seite, gibt es einen **Page Fault**.

Vergibt man dagegen Blöcke **variabler Größe**, entstehen Lücken: **externe Fragmentierung** heißt, es ist genug frei, aber nicht am Stück. **Interne Fragmentierung** ist der Verschnitt, wenn auf feste Größen aufgerundet wird. Strategien wie First Fit, Best Fit und Worst Fit wählen die Lücke unterschiedlich, Kompaktieren schiebt die Blöcke zusammen.

**Speicherschutz** sorgt dafür, dass ein Prozess nur auf seine eigenen Seiten zugreift und nur so, wie es die Rechte der Seite erlauben (lesen, schreiben, ausführen). Ein Verstoß beendet den Prozess. Gemeinsamer Speicher blendet denselben Rahmen bewusst bei zwei Prozessen ein.

## So ist es in VibanOS umgesetzt

Der Speicher ist **simuliert**: `PhysicalMemory` ist ein Byte-Feld von 1 MB, aufgeteilt in 256 Rahmen zu 4096 Byte. Die echte Hardware-Seitenverwaltung der CPU fasst VibanOS nicht an, die gehört COSMOS. Auf diesem simulierten Speicher arbeiten alle drei Teile:

- **Rahmen und Seiten (VIB-5):** Die `FrameTable` merkt sich je Rahmen den Besitzer. Jeder Prozess bekommt beim Start eine Seite und weitere mit `alloc`. Beim Beenden gibt `ProcessManager.Release` alles frei.
- **Blöcke variabler Größe (VIB-6):** Der `BlockAllocator` verwaltet 32 KB in acht eigenen Rahmen, die erst beim ersten `malloc` belegt werden. Blöcke werden auf 16 Byte aufgerundet, beim Freigeben verschmelzen benachbarte Lücken.
- **Schutz (VIB-7):** Jede Seite hat Rechte (`r`, `w`, `x`). `ReadByte` und `WriteByte` übersetzen die Adresse, prüfen die Rechte und werfen sonst eine `MemoryAccessException`. Abgelehnte Zugriffe stehen in einem Protokoll. `SharePage` blendet einen Rahmen bei einem zweiten Prozess ein, er bleibt belegt, solange ihn einer eingeblendet hat.

| Klasse | Datei | Aufgabe |
| -- | -- | -- |
| `PhysicalMemory`, `FrameTable`, `PageTable`, `PageEntry`, `PageAccess` | [`Memory/Memory.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Memory/Memory.cs) | Simulierter RAM, Rahmentabelle, Seitentabelle mit Rechten |
| `MemoryManager` | [`Memory/MemoryManager.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Memory/MemoryManager.cs) | Seiten vergeben und freigeben, Übersetzung, geprüfte Zugriffe, gemeinsamer Speicher, Protokoll, Blockbereich |
| `BlockAllocator`, `MemoryBlock`, `FitStrategy` | [`Memory/BlockAllocator.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Memory/BlockAllocator.cs) | Blöcke variabler Größe, First/Best/Worst Fit, Zusammenfassen, Kompaktieren, Kennzahlen |
| Befehle | [`MemoryCommands.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Shell/Commands/MemoryCommands.cs), [`FragmentationCommands.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Shell/Commands/FragmentationCommands.cs), [`ProtectionCommands.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Shell/Commands/ProtectionCommands.cs) | Je Teilaufgabe eine Datei |

## Entscheidungen und warum

- **Simulierter Speicher statt echter MMU.** Die Seitentabellen der CPU umzuprogrammieren ist unter COSMOS riskant: Ein Fehler lässt das ganze System abstürzen und ist schwer zu finden. Auf dem simulierten Speicher gilt dasselbe Prinzip, man kann es aber in der Shell sichtbar machen und gefahrlos ausprobieren.
- **`translate` rechnet nicht selbst.** Der Befehl zeigt die Schritte, die physische Adresse holt er aber aus derselben Methode, die echte Lese- und Schreibzugriffe nutzen. So kann die Anzeige nie etwas anderes behaupten, als das System tut. Ein Page Fault bei `translate` landet nicht in `memlog`, weil nur nachgeschaut und nicht zugegriffen wird.
- **Freigegebene Seiten bleiben als „nicht vorhanden“ stehen.** Würden wir sie löschen, rutschten die Seitennummern dahinter nach vorn, und die virtuellen Adressen eines Prozesses änderten sich.
- **Ein eigener Blockbereich in 8 Rahmen.** Seiten und Blöcke teilen sich denselben simulierten RAM. Damit sie sich nicht in die Quere kommen, holt sich `malloc` beim ersten Aufruf 8 zusammenhängende Rahmen und gibt sie zurück, wenn kein Block mehr existiert. Vorher bleibt der Speicher frei für Prozesse.
- **Aufrunden auf 16 Byte.** Echte Speicherverwaltungen runden auch auf. So entsteht interne Fragmentierung, die `fragstat` messen kann, zum Vergleich mit dem Verschnitt ganzer 4-KB-Seiten.
- **`malloc` sagt, warum es scheitert:** „zu wenig frei“ oder „genug frei, aber nicht am Stück“. Das zweite ist genau externe Fragmentierung. Gemessen wird sie als 1 − größte Lücke / freier Speicher, die Formel aus der Aufgabe.
- **`fragtest` auf eigenen Kopien.** Der Vergleich der Strategien läuft auf drei gedachten Bereichen. Er fasst den echten Speicher nicht an und liefert jedes Mal dasselbe Ergebnis. Bei dieser Folge gewinnt Best Fit, das ist aber nicht immer so: Bei anderen Folgen hinterlässt Best Fit viele winzige Reste.
- **Gemeinsamer Speicher über denselben Rahmen.** Zwei Seitentabellen zeigen auf denselben Rahmen, so machen es auch echte Systeme. Man sieht dabei, dass Schutz pro Eintrag gilt: Derselbe Speicher ist für A beschreibbar und für B nur lesbar. Der Rahmen wird erst frei, wenn ihn keiner mehr eingeblendet hat, sonst könnte ein dritter Prozess ihn bekommen, während B noch darauf zugreift.
- **`peek` und `poke` beenden den Prozess nicht.** Dort greift der Mensch an der Shell zu, nicht der Prozess. Der Zugriff wird trotzdem abgelehnt und protokolliert. In `memdemo` dagegen löst der Prozess die Verletzung selbst aus und wird beendet.
- **Rechte in Unix-Schreibweise (`rwx`).** Das kennt man von `ls -l`.

## Befehle

| Befehl | Was er tut |
| -- | -- |
| `mem`, `frames` | Rahmen frei und belegt, als Zahl und als Karte (`#` belegt, `.` frei) |
| `alloc <pid> <seiten>`, `free <pid> <seite>` | Einem Prozess Seiten geben oder eine wegnehmen |
| `pagetable <pid>` | Seitentabelle mit Rahmen, Rechten und Adressbereich |
| `translate <pid> <adresse>` | Adresse Schritt für Schritt übersetzen, dezimal oder mit `0x` |
| `malloc <größe>`, `mfree <id>` | Block belegen (`3000`, `4K`) und freigeben |
| `memmap`, `fragstat` | Blockbereich als Karte, Kennzahlen zur Fragmentierung |
| <code>strategy first&#124;best&#124;worst</code> | Vergabestrategie zeigen oder umschalten |
| `compact`, `fragtest` | Zusammenschieben, die drei Strategien an derselben Folge vergleichen |
| <code>protect &lt;pid&gt; &lt;seite&gt; r&#124;rw&#124;rwx</code> | Rechte einer Seite setzen |
| `peek <pid> <adresse>`, `poke <pid> <adresse> <wert>` | Ein Byte als Prozess lesen oder schreiben, mit Prüfung |
| <code>share &lt;pid&gt; &lt;seite&gt; &lt;ziel&gt; r&#124;rw</code> | Seite bei einem anderen Prozess einblenden |
| `memlog`, `memdemo` | Abgelehnte Zugriffe, fertige Vorführung des Schutzes |

## So führt man es vor

**Paging:**

```
root@VibanOS /mnt/home/root> start counter
Prozess 2 (counter) gestartet.
root@VibanOS /mnt/home/root> alloc 2 2
2 Seite(n) für Prozess 2 belegt.
root@VibanOS /mnt/home/root> pagetable 2
SEITE  RAHMEN  VORHANDEN  RECHTE  VIRTUELLE ADRESSEN
0      1       ja         rw-     0 bis 4095
1      2       ja         rw-     4096 bis 8191
2      3       ja         rw-     8192 bis 12287
root@VibanOS /mnt/home/root> translate 2 0x1010
Virtuelle Adresse 4112 (0x00001010)
1. Seite  = 4112 / 4096 = 1
2. Offset = 4112 mod 4096 = 16
3. Seitentabelle: Seite 1 liegt in Rahmen 2 (rw-)
4. Physisch = 2 * 4096 + 16 = 8208 (0x00002010)
root@VibanOS /mnt/home/root> translate 2 20000
...
3. Seite 4 ist Prozess 2 nicht zugeordnet: Page Fault.
```

**Fragmentierung:** `fragtest` vergleicht die drei Strategien an derselben Folge von Anfragen, ohne den echten Blockbereich anzufassen:

```
root@VibanOS /mnt/home/root> fragtest
32 KB füllen mit 4, 2, 6, 1, 3, 5, 2, 4 KB, dann die Blöcke mit 2, 1 und 5 KB freigeben.
Danach anfragen: 1, 2, 4, 5, 3 KB. Ein Zeichen = 512 Byte.

First Fit  [AAAAAAAAII..CCCCCCCCCCCC..EEEEEEJJJJLLLLLLGGGGHHHHHHHHKKKKKKKK..]
           abgelehnt: 1   frei: 3 KB   größte Lücke: 1 KB   extern: 67 %
Best Fit   [AAAAAAAAJJJJCCCCCCCCCCCCIIEEEEEEKKKKKKKK..GGGGHHHHHHHHLLLLLLLLLL]
           abgelehnt: 1   frei: 1 KB   größte Lücke: 1 KB   extern: 0 %
Worst Fit  [AAAAAAAA....CCCCCCCCCCCC..EEEEEEIIKKKKKKKKGGGGHHHHHHHHJJJJLLLLLL]
           abgelehnt: 1   frei: 3 KB   größte Lücke: 2 KB   extern: 34 %
```

Von Hand geht es mit `malloc 4K`, `malloc 2K`, `malloc 6K`, `mfree 2`, `memmap`, `fragstat`, dann `compact` und noch einmal `memmap`: Die Lücke in der Mitte ist weg.

**Speicherschutz:** `memdemo` startet zwei Prozesse A und B und probiert erlaubte und verbotene Zugriffe durch, darunter einen Page Fault, Schreiben auf eine schreibgeschützte Seite und gemeinsamen Speicher, den B nur lesen darf. B wird bei seiner Schutzverletzung beendet. Danach zeigt `memlog` alle abgelehnten Zugriffe:

```
root@VibanOS /mnt/home/root> memdemo
Prozess 4 (A) und 5 (B) gestartet, jeder hat Seite 0.
erlaubt    A schreibt 42 in seine Seite 0
erlaubt    A liest es wieder
erlaubt    B liest Adresse 7: seine eigene Seite, nicht die von A
abgelehnt  B liest Adresse 4096: gehört B nicht: Page Fault: Prozess 5, Adresse 4096 ist nicht zugeordnet
A setzt seine Seite 0 auf nur lesen (r--).
abgelehnt  A schreibt in Seite 0: Schutzverletzung: Prozess 4, Seite 0 erlaubt diesen Zugriff nicht
A teilt Seite 0 mit B, B darf nur lesen. Bei B ist es Seite 1.
erlaubt    B liest den gemeinsamen Speicher
erlaubt    A schreibt 43, B sieht es sofort
abgelehnt  B schreibt in den gemeinsamen Speicher: Schutzverletzung: Prozess 5, Seite 1 erlaubt diesen Zugriff nicht
B hat eine Schutzverletzung ausgelöst und wurde beendet.
Die abgelehnten Zugriffe stehen in memlog.
```

Rahmen- und Prozessnummern hängen davon ab, was vorher lief.

## Bekannte Einschränkungen

- Alles läuft auf einem simulierten Speicher von 1 MB. Die Prozesse von VibanOS sind C#-Code und nutzen für ihre eigenen Variablen den Speicher von .NET, nicht diese Seiten. Die echte MMU der CPU richtet COSMOS ein.
- Kein Auslagern auf die Platte (Swapping), keine Seitenersetzung wie LRU. Ein Page Fault ist immer ein Fehler.
- Die Rechte werden nur bei `ReadByte`/`WriteByte` geprüft. `x` (ausführen) lässt sich setzen, es wird aber nichts ausgeführt.
- Der Blockbereich ist ein einziger, gemeinsamer Bereich von 32 KB, nicht einer je Prozess. Nach `compact` ändern sich die Adressen der Blöcke.

## Weiterlesen

- [Architektur](architektur.html): Tabelle „Wo liegt was“, Zeilen VIB-5 bis VIB-7
