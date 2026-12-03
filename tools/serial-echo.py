#!/usr/bin/env python3
"""Gegenstelle für VibanOS an COM1 (VIB-10).

QEMU muss COM1 als TCP-Server anbieten: -serial tcp::4444,server,nowait

    python tools/serial-echo.py          zeigt Nachrichten, getippte Zeilen gehen an VibanOS
    python tools/serial-echo.py --echo   beantwortet zusätzlich jede Nachricht mit "Echo: ..."

Eine Nachricht ist eine Zeile in UTF-8 mit Prüfsumme: "ping*10" (XOR aller Bytes vor dem Stern, zwei Hex-Stellen).
Auf COM1 schreibt auch COSMOS sein Protokoll. Alles ohne gültige Prüfsumme wird deshalb übergangen.
"""
import argparse
import re
import socket
import sys
import threading


def checksum(data):
    total = 0
    for byte in data:
        total ^= byte
    return total


def pack(text):
    data = text.encode("utf-8")
    return data + b"*%02X\n" % checksum(data)


def unpack(line):
    """Text der Nachricht oder None, wenn die Zeile keine (heile) Nachricht ist."""
    match = re.fullmatch(rb"(.*)\*([0-9A-F]{2})", line.rstrip(b"\r"), re.DOTALL)
    if not match or checksum(match[1]) != int(match[2], 16):
        return None
    return match[1].decode("utf-8", "replace")


def receive(connection, echo):
    rest = b""
    while True:
        try:
            data = connection.recv(4096)
        except OSError:
            return
        if not data:
            print("Verbindung beendet.", flush=True)
            return
        *lines, rest = (rest + data).split(b"\n")
        for line in lines:
            text = unpack(line)
            if text is None:
                continue
            print("VibanOS: " + text, flush=True)
            if echo:
                connection.sendall(pack("Echo: " + text))


def main():
    parser = argparse.ArgumentParser(description="Gegenstelle für VibanOS an COM1")
    parser.add_argument("--host", default="localhost")
    parser.add_argument("--port", type=int, default=4444)
    parser.add_argument("--echo", action="store_true", help="jede Nachricht beantworten")
    options = parser.parse_args()
    try:
        connection = socket.create_connection((options.host, options.port))
    except OSError as error:
        sys.exit(f"Keine Verbindung zu {options.host}:{options.port} ({error}). Läuft QEMU mit -serial tcp::4444,server,nowait?")
    print("Verbunden. Zeilen tippen und mit Eingabe senden, Strg+C beendet.", flush=True)
    reader = threading.Thread(target=receive, args=(connection, options.echo), daemon=True)
    reader.start()
    try:
        for line in sys.stdin:
            if line.strip():
                connection.sendall(pack(line.rstrip("\r\n")))
        reader.join()  # ohne Tastatur (Eingabe umgeleitet) weiter zuhören
    except (KeyboardInterrupt, OSError):
        pass


if __name__ == "__main__":
    main()
