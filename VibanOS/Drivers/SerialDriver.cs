using System;
using System.Collections.Generic;
using System.Text;
using VibanOS.Platform;

namespace VibanOS.Drivers
{
    /// <summary>
    /// Serielle Schnittstelle COM1 über I/O-Ports (VIB-9) mit zeilenweisen Nachrichten (VIB-10).
    /// Testen: 'cosmos run' zeigt die serielle Ausgabe im Terminal des Hosts, zwischen den Meldungen von COSMOS.
    /// COSMOS schreibt sein eigenes Protokoll auf denselben Anschluss. Deshalb stellt Init genau die
    /// Werte ein, die COSMOS selbst benutzt (115200 Baud 8N1), und verstellt so nichts.
    /// Eine Nachricht ist eine Zeile in UTF-8 mit Prüfsumme am Ende: "ping*10", dahinter ein Zeilenumbruch. Die Prüfsumme
    /// ist das XOR aller Bytes vor dem Stern, zwei Hex-Stellen. Beim Empfang darf sie fehlen (telnet, PuTTY).
    /// </summary>
    public class SerialDriver : Driver
    {
        private const int Base = 0x3F8;
        private const int LineStatus = Base + 5;
        private const int BufferSize = 1024;  // so lang darf eine Nachricht höchstens sein
        private const int MaxMessages = 32;   // mehr ungelesene hebt der Treiber nicht auf
        private const int MaxPerPoll = 256;   // Bytes je Abfrage, damit ein Dauersender die Kernel-Schleife nicht anhält

        // Ringpuffer: ab first liegen count Bytes, hinter dem Ende geht es vorn weiter.
        private readonly byte[] buffer = new byte[BufferSize];
        private int first, count;
        private bool skipping; // Rest einer zu langen Nachricht bis zum Zeilenende überlesen

        /// <summary>Empfangene, noch nicht gelesene Nachrichten, die älteste zuerst.</summary>
        public readonly List<string> Messages = new List<string>();

        /// <summary>Verworfen: falsche Prüfsumme, zu lang oder zu viele ungelesene.</summary>
        public int Dropped;

        /// <summary>Bekommt jede Nachricht sofort (chat). false: Er will keine mehr, sie bleibt in Messages.</summary>
        public Func<string, bool> Listener;

        public override string Name { get { return "com1"; } }
        public override string Description { get { return "Serielle Schnittstelle COM1, 115200 Baud 8N1"; } }

        protected override void Init()
        {
            Hardware.Out(Base + 1, 0x00); // Interrupts aus
            Hardware.Out(Base + 3, 0x80); // DLAB an: Teiler einstellen
            Hardware.Out(Base + 0, 0x01); // Teiler 1 = 115200 Baud
            Hardware.Out(Base + 1, 0x00);
            Hardware.Out(Base + 3, 0x03); // 8 Datenbits, keine Parität, 1 Stoppbit
            Hardware.Out(Base + 2, 0xC7); // FIFO an und leeren
            Hardware.Out(Base + 4, 0x0B); // DTR, RTS, OUT2
            first = count = 0;
            skipping = false;
        }

        public bool WriteByte(byte value)
        {
            if (Status != DriverStatus.Running) return false;
            // Begrenzt warten, bis das Senderegister frei ist. Ohne Gegenstelle soll nichts hängen bleiben.
            for (int i = 0; i < 100000; i++)
            {
                if ((Hardware.In(LineStatus) & 0x20) == 0) continue;
                Hardware.Out(Base, value);
                return true;
            }
            return false;
        }

        /// <summary>Liest ein Byte, falls eines angekommen ist. Rückgabe -1: nichts da.</summary>
        public int ReadByte()
        {
            if (Status != DriverStatus.Running) return -1;
            byte status = Hardware.In(LineStatus);
            if (status == 0xFF || (status & 0x01) == 0) return -1; // 0xFF: Es gibt keinen Anschluss
            return Hardware.In(Base);
        }

        /// <summary>Sendet eine Nachricht mit Prüfsumme, abgeschlossen mit einem Zeilenumbruch.</summary>
        public bool SendMessage(string text)
        {
            byte[] data = Encoding.UTF8.GetBytes(text);
            byte[] end = Encoding.UTF8.GetBytes("*" + Checksum(data, data.Length).ToString("X2") + "\n");
            return Write(data) && Write(end);
        }

        private bool Write(byte[] data)
        {
            for (int i = 0; i < data.Length; i++)
                if (!WriteByte(data[i])) return false;
            return true;
        }

        private static int Checksum(byte[] data, int length)
        {
            int sum = 0;
            for (int i = 0; i < length; i++) sum ^= data[i];
            return sum;
        }

        /// <summary>Sammelt angekommene Bytes im Ringpuffer und macht aus jeder vollständigen Zeile eine Nachricht.</summary>
        public override void Poll()
        {
            for (int i = 0; i < MaxPerPoll; i++)
            {
                int value = ReadByte();
                if (value < 0) break;
                // telnet und PuTTY schicken \r\n oder nur \r. Die leere Zeile dazwischen zählt nicht.
                if (value == '\n' || value == '\r')
                {
                    if (!skipping && count > 0) Finish();
                    first = (first + count) % BufferSize;
                    count = 0;
                    skipping = false;
                }
                else if (skipping) continue;
                else if (count == BufferSize)
                {
                    Dropped++;
                    count = 0;
                    skipping = true;
                }
                else buffer[(first + count++) % BufferSize] = (byte)value;
            }
            while (Listener != null && Messages.Count > 0)
            {
                if (!Listener(Messages[0])) { Listener = null; break; }
                Messages.RemoveAt(0);
            }
        }

        // Der Puffer enthält eine ganze Zeile ohne ihr Ende.
        private void Finish()
        {
            byte[] data = new byte[count];
            for (int i = 0; i < count; i++) data[i] = buffer[(first + i) % BufferSize];
            int length = count;
            if (length >= 3 && data[length - 3] == '*')
            {
                int high = Hex(data[length - 2]), low = Hex(data[length - 1]);
                if (high >= 0 && low >= 0)
                {
                    length -= 3;
                    if (Checksum(data, length) != high * 16 + low) { Dropped++; return; }
                }
            }
            // Steuerzeichen kennt das Terminal nicht.
            for (int i = 0; i < length; i++)
                if (data[i] < ' ' || data[i] == 127) data[i] = (byte)' ';
            if (Messages.Count == MaxMessages) { Messages.RemoveAt(0); Dropped++; }
            Messages.Add(Encoding.UTF8.GetString(data, 0, length));
        }

        private static int Hex(byte c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            return -1;
        }
    }
}
