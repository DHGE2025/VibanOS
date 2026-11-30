using System;
using VibanOS.Platform;

namespace VibanOS.Drivers
{
    /// <summary>
    /// Netzwerkkarte mit fester IPv4-Adresse (VIB-23). Karte, Ethernet, ARP, IPv4 und ICMP bringt COSMOS 3.0.99 mit
    /// (Treiber für Intel e1000/e1000e und virtio-net), dieser Treiber sucht die Karte und gibt ihr die Adresse.
    /// Die Adressen passen zum Netz, das QEMU ohne weitere Angaben aufbaut (user-Netz): Dort ist der Gast 10.0.2.15
    /// und QEMU selbst das Gateway 10.0.2.2, das auf ping antwortet.
    /// Adressen sind hier Zahlen mit dem ersten Byte vorn: 10.0.2.15 ist 0x0A00020F.
    /// </summary>
    public class NetworkDriver : Driver
    {
        public const uint Address = 0x0A00020F, Mask = 0xFFFFFF00, Gateway = 0x0A000202;

        /// <summary>Name der Karte, wie COSMOS sie nennt (etwa "e1000e"), und ihre MAC. null: keine Karte gefunden.</summary>
        public string Card, Mac;

        /// <summary>
        /// Gesendete Pings und empfangene Antworten seit dem Start. Die Pakete der Karte selbst zählt COSMOS 3.0.99
        /// nicht öffentlich, ifconfig zeigt deshalb diese.
        /// </summary>
        public int Sent, Received;

        public override string Name { get { return "net0"; } }

        public override string Description
        {
            get { return Card == null ? "Netzwerkkarte, keine gefunden" : "Netzwerkkarte " + Card + ", IPv4 " + Format(Address); }
        }

        protected override void Init()
        {
            if (!Hardware.NetworkCard(out Card, out Mac)) throw new InvalidOperationException("Keine Netzwerkkarte");
            if (!Hardware.SetAddress(Address, Mask, Gateway)) throw new InvalidOperationException("Adresse abgelehnt");
        }

        /// <summary>"10.0.2.2" als Zahl. false: keine IPv4-Adresse aus vier Zahlen bis 255.</summary>
        public static bool Parse(string text, out uint address)
        {
            address = 0;
            string[] parts = text.Split('.');
            if (parts.Length != 4) return false;
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length == 0 || parts[i].Length > 3) return false;
                uint part = 0;
                for (int k = 0; k < parts[i].Length; k++)
                {
                    char c = parts[i][k];
                    if (c < '0' || c > '9') return false;
                    part = part * 10 + (uint)(c - '0');
                }
                if (part > 255) return false;
                address = address << 8 | part;
            }
            return true;
        }

        public static string Format(uint address)
        {
            return (address >> 24) + "." + (address >> 16 & 0xFF) + "." + (address >> 8 & 0xFF) + "." + (address & 0xFF);
        }
    }
}
