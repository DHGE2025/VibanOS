---
layout: default
title: Netzwerk
---

# Netzwerk

Aufgabe: VIB-23 · Code: [`Drivers/NetworkDriver.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Drivers/NetworkDriver.cs), [`Shell/Commands/NetworkCommands.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Shell/Commands/NetworkCommands.cs)

## Worum es geht

Damit Rechner Daten austauschen, stapelt ein Betriebssystem mehrere Schichten: Die Netzwerkkarte schickt Rahmen (Ethernet), ARP findet zu einer IP-Adresse die Hardware-Adresse (MAC), IPv4 adressiert Rechner und leitet über ein Gateway in andere Netze weiter. Darüber liegen Protokolle wie ICMP, UDP und TCP. `ping` ist der einfachste Test: Es schickt eine ICMP-Echo-Anfrage und misst, wie lange die Antwort braucht.

## So ist es in VibanOS umgesetzt

COSMOS 3.0.99 bringt Kartentreiber (Intel e1000e und e1000, virtio-net) und den Netzwerkstapel bis ICMP, UDP und TCP mit. Ein eigener Kartentreiber über Ports ist deshalb nicht nötig. Der VibanOS-Treiber `net0` sucht beim Start die Karte und gibt ihr eine feste Adresse passend zum eingebauten Netz von QEMU: 10.0.2.15/24, Gateway 10.0.2.2 (QEMU selbst). `ping` läuft als `Job` in Schritten: ein Echo je Sekunde, und jeder Schritt fragt nur nach, ob die Antwort schon da ist, ohne zu warten.

| Klasse | Datei | Aufgabe |
| -- | -- | -- |
| `NetworkDriver` | [`Drivers/NetworkDriver.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Drivers/NetworkDriver.cs) | Treiber `net0`: Karte finden, feste Adresse setzen, Pings zählen |
| `IfconfigCommand`, `PingCommand`, `PingJob` | [`Shell/Commands/NetworkCommands.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Shell/Commands/NetworkCommands.cs) | Befehle, `ping` in Schritten |
| `Hardware.NetworkCard`, `SetAddress`, `SendPing`, `PingReply` | [`Platform/Hardware.cs`](https://github.com/DHGE2025/VibanOS/blob/development/VibanOS/Platform/Hardware.cs) | Brücke zum Netzwerkstapel von COSMOS |

VibanOS braucht dafür eine Netzwerkkarte in QEMU: `cosmos run --disk disk.img --nic e1000e` (siehe [README](https://github.com/DHGE2025/VibanOS#readme)). Ohne sie bleibt `net0` gestoppt.

## Befehle

| Befehl | Was er tut |
| -- | -- |
| `ifconfig` | Karte, MAC, Adresse, Maske, Gateway und gezählte Pings |
| `ping <adresse> [anzahl]` | Echos an eine IPv4-Adresse, ohne Angabe vier, höchstens 100. Escape bricht ab. |

## So führt man es vor

```
root@VibanOS /mnt/home/root> ifconfig
net0    e1000e, verbunden
        MAC 52:54:00:12:34:56
        IPv4 10.0.2.15, Maske 255.255.255.0, Gateway 10.0.2.2
        Pings gesendet 0, Antworten 0
root@VibanOS /mnt/home/root> ping 10.0.2.2
Antwort von 10.0.2.2: Nr. 1, 10 ms
Antwort von 10.0.2.2: Nr. 2, 10 ms
Antwort von 10.0.2.2: Nr. 3, 10 ms
Antwort von 10.0.2.2: Nr. 4, 10 ms
4 gesendet, 4 empfangen, 0 % verloren
root@VibanOS /mnt/home/root> ifconfig
...
        Pings gesendet 4, Antworten 4
```

Die Ausgabe stammt aus dem Selbsttest (`tools/Preview`), dort antwortet eine Attrappe nach einem Schritt der Kernel-Schleife. In der VM hängen die Zeiten vom Rechner ab. Während `ping` läuft, steht der Fortschritt in der Eingabezeile, und die Oberfläche bleibt bedienbar.

## Bekannte Einschränkungen

- Feste Adresse, kein DHCP: `DhcpClient` von COSMOS wartet blockierend bis zu fünf Sekunden und hielte die Kernel-Schleife an.
- `ping` lehnt im eigenen Netz alles außer dem Gateway ab (etwa `ping 10.0.2.99`): COSMOS wartet beim ersten Paket an ein Ziel auf die ARP-Antwort und hielte das System so lange an. Ob ein Ping an Rechner außerhalb von QEMU durchkommt, hängt vom Host ab.
- Die Pakete der Karte zählt COSMOS nicht öffentlich, `ifconfig` zeigt nur die eigenen Pings.
- UDP, ein Chat zwischen zwei VMs und DHCP sind offen.

## Weiterlesen

- [Architektur](architektur.html): Abschnitt „Netzwerk (VIB-23)“
