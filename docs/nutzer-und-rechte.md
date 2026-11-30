---
layout: default
title: Nutzer und Rechte
---

# Nutzer und Rechte

Aufgaben: VIB-16 (Mehrere Anwender), VIB-17 (Rechteverwaltung), VIB-27 (Sperrbildschirm) · Code: [`VibanOS/Users/`](https://github.com/DHGE2025/VibanOS/tree/development/VibanOS/Users), [`Gui/LoginScreen.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Gui/LoginScreen.cs)

## Worum es geht

Ein Mehrbenutzersystem muss wissen, wer gerade arbeitet, und jedem nur erlauben, was ihm zusteht. Dazu gehören Konten mit Passwort, die nie im Klartext gespeichert werden, sondern als Hash mit Salt, damit gleiche Passwörter verschieden aussehen. Rechte hängen meist an **Gruppen**: Wer in der Gruppe `admin` ist, darf verwalten. Unix trennt dabei das Haben vom Benutzen: Auch ein Administrator arbeitet normalerweise mit einfachen Rechten und hebt sie mit `sudo` nur für einen Befehl an, nach erneuter Eingabe seines Passworts. `root` ist der Nutzer, der immer alles darf. Wer welche Dateien lesen und ändern darf, regeln die Dateirechte (siehe [Dateisystem](dateisystem.html)).

## So ist es in VibanOS umgesetzt

Nutzer stehen in `system/users.txt` (`id;name;salt;hash;home;gruppen`), Gruppen und ihre Systemrechte in `system/groups.txt`. Beide Dateien schreibt `UserManager.Save` erst vollständig unter neuem Namen und benennt sie dann um, damit ein Fehler beim Schreiben nie alle Nutzer löscht. Beim allerersten Start vergibt man am Anmeldebildschirm das Passwort für `root`. Nach drei Fehlversuchen sperrt der Anmeldebildschirm kurz.

Es gibt fünf Systemrechte: `UserManage`, `Shutdown`, `DriverManage`, `ProcessKillAny` und `ChangePermissions`. Die Gruppe `admin` hat immer alle, `users` keine, beide lassen sich nicht löschen. Ein Befehl nennt sein nötiges Recht in `Command.Required`, die Shell prüft es vor dem Aufruf. Dabei gilt: `HasPermission` sagt, ob jemand ein Recht über eine Gruppe hat (`perms`), `Allowed`, ob es gerade gilt: für root immer, für alle anderen nur während `sudo`.

Die Sitzung lässt sich sperren (Taste F8 oder das V-Menü links in der Menüleiste). Der Bildschirmschoner sperrt nach der Wartezeit aus den Systemeinstellungen.

| Klasse | Datei | Aufgabe |
| -- | -- | -- |
| `User`, `Group`, `Permission` | [`Users/Users.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Users/Users.cs) | Nutzer mit Gruppen, Gruppe mit Rechten, die fünf Systemrechte |
| `UserManager` | [`Users/UserManager.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Users/UserManager.cs) | Laden und sicheres Speichern, Passwort-Hash, Anmelden, Gruppen, `HasPermission`, `Allowed` |
| `Command.Required`, `Shell.Denied` | [`Shell/Command.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Shell/Command.cs), [`Shell/Shell.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Shell/Shell.cs) | Recht je Befehl, Meldung mit Hinweis auf `sudo` |
| `LoginScreen` | [`Gui/LoginScreen.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Gui/LoginScreen.cs) | Anmeldung, Ersteinrichtung, Nutzerwahl, Sperre nach Fehlversuchen, Entsperren |

## Befehle

| Befehl | Was er tut | Recht |
| -- | -- | -- |
| `whoami`, `users` | Angemeldeter Nutzer, alle Nutzer mit Gruppen | |
| `useradd <name>`, `userdel <name>` | Nutzer anlegen (fragt nach dem Passwort) oder löschen (der Ordner bleibt) | UserManage |
| `passwd` | Eigenes Passwort ändern | |
| `su [name]`, `login [name]`, `logout` | Nutzer wechseln, neu anmelden, abmelden | |
| `groups [nutzer]`, `perms [nutzer]` | Gruppen und Systemrechte anzeigen | |
| `groupadd`, `groupdel`, <code>usermod -aG&#124;-rG &lt;gruppe&gt; &lt;nutzer&gt;</code> | Gruppen anlegen, löschen, Mitglieder ändern | ChangePermissions |
| `sudo <befehl>` | Befehl mit den Rechten der eigenen Gruppen, nur für Mitglieder von `admin` | |

Außerdem brauchen `shutdown` und `reboot` Shutdown, `format` DriverManage, `chown` UserManage, und `kill` und die anderen Prozessbefehle bei fremden Prozessen ProcessKillAny.

## So führt man es vor

```
root@VibanOS /mnt/home/root> useradd anna
Passwort für anna: 
Nutzer anna angelegt.
root@VibanOS /mnt/home/root> usermod -aG admin anna
anna ist jetzt in admin.
root@VibanOS /mnt/home/root> users
0   root              admin
1   anna              users, admin
root@VibanOS /mnt/home/root> su anna
Jetzt angemeldet als anna.
anna@VibanOS /mnt/home/root> shutdown
Keine Berechtigung ohne sudo. Mit 'sudo shutdown' geht es.
anna@VibanOS /mnt/home/root> ls /home/root
Zugriff verweigert: /mnt/home/root
anna@VibanOS /mnt/home/root> perms
RECHT               HERKUNFT
UserManage          über admin
Shutdown            über admin
DriverManage        über admin
ProcessKillAny      über admin
ChangePermissions   über admin
Diese Rechte gelten nur mit sudo.
anna@VibanOS /mnt/home/root> sudo ls /system
[sudo] Passwort für anna: 
users.txt
groups.txt
permissions.txt
anna@VibanOS /mnt/home/root> su
Passwort für root: 
Jetzt angemeldet als root.
```

Dabei zeigen: Ein Admin ohne `sudo` darf so wenig wie ein normaler Nutzer. Fremde Home-Ordner sind auch für ihn zu. Mit `sudo` und dem eigenen Passwort gilt das Recht für genau einen Befehl. root wechselt mit `su` ohne Passwort, alle anderen brauchen das Passwort des Ziels. Zum Schluss mit F8 sperren und mit dem Passwort entsperren, dann `logout` und am Anmeldebildschirm per Klick auf das Nutzerbild einen anderen Nutzer wählen.

## Bekannte Einschränkungen

- Der Passwort-Hash ist ein eigener FNV-1a mit 4096 Runden, **nicht kryptografisch sicher**: Die Kryptobibliothek von .NET stützt sich auf das Wirtssystem und fehlt im COSMOS-Kernel.
- Am Anmeldebildschirm kann jeder ohne Bestätigung einen normalen Nutzer (Gruppe `users`) anlegen.
- Welche Rechte eine Gruppe hat, lässt sich nicht per Befehl ändern, nur über `system/groups.txt` (offen in VIB-17).
- `sudo` fragt jedes Mal nach dem Passwort, es merkt sich nichts. In einer Pipe geht es für andere als root nicht.
- Passwörter tippt man immer mit dem deutschen Tastaturlayout, auch wenn der Nutzer US eingestellt hat.

## Weiterlesen

- [Architektur](architektur.html): Abschnitte „Rechte (VIB-17)“, „Sperrbildschirm (VIB-27)“ und „Festplatte und Dateien“
