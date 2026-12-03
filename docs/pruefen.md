---
layout: default
title: Automatische Prüfung
---

# Automatische Prüfung

Aufgabe: VIB-31 · Code: [`.github/workflows/check.yml`](https://github.com/DHGE2025/VibanOS/blob/development/.github/workflows/check.yml) · Läufe: [GitHub Actions](https://github.com/DHGE2025/VibanOS/actions/workflows/check.yml)

## Worum es geht

**Continuous Integration (CI)** heißt: Jede Änderung wird automatisch gebaut und getestet, sobald sie hochgeladen wird, nicht erst, wenn jemand daran denkt. Bei GitHub übernimmt das **GitHub Actions**. Ein Workflow ist eine YAML-Datei im Repo, die sagt, wann er läuft und welche Schritte dabei ausgeführt werden. Die Schritte laufen auf einem **Runner**, einem Rechner, der auf Aufträge von GitHub wartet. Am Ende bekommt der Pull Request einen grünen Haken oder ein rotes Kreuz.

## Warum wir das gebaut haben

Bis dahin musste jeder selbst daran denken, vor dem Pull Request den Selbsttest laufen zu lassen. Antonio sah beim Review nicht, ob das passiert war. Ziel war, dass jeder PR von selbst einen Haken bekommt, bevor ihn jemand anschaut.

## So ist es in VibanOS umgesetzt

Der Workflow `Prüfen` läuft bei jedem Pull Request gegen `development`, bei jedem Push auf `development` und auf Knopfdruck. Er hat zwei Jobs, die gleichzeitig laufen:

| Job | Was er tut |
| -- | -- |
| Selbsttest (`tools/Preview`) | Fährt Kern und Oberfläche ohne VM hoch, prüft die Grundfunktionen und lädt die Bildschirmfotos als Artefakt hoch (14 Tage aufbewahrt) |
| COSMOS-Bau | Installiert die fehlenden Werkzeuge und baut mit `cosmos build` das echte Betriebssystem |

Das Abzeichen oben im [README](https://github.com/DHGE2025/VibanOS#readme) zeigt, ob `development` gerade grün ist.

## Entscheidungen und warum

- **Auch `cosmos build`, nicht nur der Selbsttest.** In der Aufgabe war das nur optional. Wir haben ausprobiert, ob COSMOS unter Linux baut, und es ging. Der Selbsttest prüft die Logik, aber nur der echte Bau zeigt, ob COSMOS den Code übersetzt. Solche Fehler fielen sonst erst in der Werkstatt auf.
- **Zwei getrennte Jobs.** Man sieht sofort, ob die Logik oder der Bau kaputt ist, und beide laufen gleichzeitig.
- **Ein neuer Push bricht den alten Lauf ab.** Sonst laufen bei schnellen Korrekturen mehrere Prüfungen umsonst.
- **Eigener Runner statt der Rechner von GitHub.** Das kam als Wunsch aus dem Review. Der Workflow ist deshalb so gebaut, dass er auf einem Rechner mit Resten vom letzten Lauf nicht abbricht: Er installiert nur nach, was fehlt, und .NET bleibt zwischen den Läufen liegen.
- **Nur Leserechte.** Der Workflow darf das Repo lesen, aber nichts daran ändern.

## Was schiefging und was wir daraus gelernt haben

Bis der erste Lauf grün war, scheiterte er mehrmals. Jeder Fehler zeigte etwas, das auf unseren Rechnern einfach schon da war:

1. `cosmos install` fragt nach einer Bestätigung, und in GitHub Actions tippt niemand „y“. Zum Bauen braucht man es nicht, es reichen `Cosmos.Tools`, `Cosmos.Patcher` und `xorriso` für das ISO-Abbild.
2. Auf dem Runner ist schon .NET 11 installiert. COSMOS 3.0.99 zog dann den Compiler von .NET 11, der seine Optionen nicht kennt. Eine `global.json` legt den Bau auf .NET 10 fest, wie auf unseren Rechnern.
3. Der Linker `lld` fehlte.
4. Auf dem eigenen Runner läuft der Dienst ohne root-Rechte: .NET ließ sich nicht nach `/usr/share/dotnet` installieren, und dotnet scheiterte an Ordnern von root. Jetzt kommt .NET in den Werkzeug-Ordner des Runners.
5. `sudo` wartete auf ein Passwort, bis der Job nach 30 Minuten abbrach. `sudo -n` bricht jetzt sofort mit einer klaren Meldung ab.
6. COSMOS übersetzt seine Assembler-Dateien mit `clang`, das fehlte. Danach scheiterte der Bau trotzdem: COSMOS wertet jede Warnung von clang als Fehler, und clang 14 aus Debian 12 warnt in seiner eigenen Datei `stdint.h`. Erst mit `cosmos build -v` war das überhaupt zu sehen. Der Workflow nimmt jetzt das neueste installierte clang und verlangt mindestens Version 18.

Die Lehre: Eine Umgebung, die man nicht selbst eingerichtet hat, ist nie genau wie die eigene. Der Workflow ist selbst ein Test, und die Fehlermeldungen muss man genau lesen. Lieber früh mit einer klaren Meldung abbrechen als 30 Minuten warten.

## So führt man es vor

1. Auf GitHub einen Pull Request öffnen: Unten erscheinen die beiden Prüfungen, erst gelb, dann grün.
2. Unter [Actions](https://github.com/DHGE2025/VibanOS/actions/workflows/check.yml) einen Lauf öffnen, die Schritte aufklappen und unten die Bildschirmfotos herunterladen.
3. Zeigen, dass ein Fehler auffällt: Wir haben dazu eine Prüfung im Selbsttest absichtlich kaputt gemacht. Der Selbsttest endet dann mit einem Fehlercode, und der Job wird rot.

## Bekannte Einschränkungen

- Der Workflow baut VibanOS nur, er startet es nicht in QEMU. Ob die Hardware mitspielt, zeigt weiter nur die VM in der Werkstatt.
- Beide Jobs brauchen den eigenen Runner. Ist er aus, warten die Prüfungen, bis er wieder läuft.
- Auf dem Runner müssen einmal von Hand `xorriso`, `lld` und clang ab Version 18 installiert werden, ohne root kann der Workflow das nicht.

## Weiterlesen

- [Implementierung](implementierung.html), Schritt 7: Bauen und testen
- [README](https://github.com/DHGE2025/VibanOS#readme): Abschnitt zum Selbsttest
