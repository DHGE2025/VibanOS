using System;
using System.Collections.Generic;
using VibanOS.Processes;

namespace VibanOS.Core
{
    /// <summary>Eine Mitteilung (VIB-34), wie sie oben rechts erscheint und in der Mitteilungszentrale steht.</summary>
    public class Notification
    {
        public string Title, Text;
        public DateTime Time;

        /// <summary>Laufende Nummer ab 1. Daran erkennt die Oberfläche, was neu ist.</summary>
        public int Number;

        /// <summary>Nur dieser Nutzer sieht sie. null: jeder.</summary>
        public string User;
    }

    /// <summary>
    /// Kurze Mitteilungen (VIB-34) aus Shell, Prozessen, Apps und vom System. Hier stehen nur die Daten, gezeichnet werden
    /// sie von Gui/NotificationCenter. Läuft ohne Sperren, weil immer nur der Kernel oder ein Prozess die CPU hat.
    /// </summary>
    public static class Notifications
    {
        /// <summary>So viele bleiben in der Mitteilungszentrale, die älteste fällt heraus.</summary>
        public const int Capacity = 20;

        /// <summary>So viele Zeichen behalten Titel und Text höchstens.</summary>
        public const int MaxLength = 200;

        /// <summary>Unter diesem Anteil freien Platzes gilt die Platte als fast voll, in Prozent.</summary>
        public const int DiskLowPercent = 10;

        /// <summary>Die letzten Mitteilungen, die neueste am Ende.</summary>
        public static readonly List<Notification> Items = new List<Notification>();

        private static int count;
        private static bool diskLow;

        /// <summary>Zeigt eine Mitteilung: aus einem Prozess seinem Besitzer, sonst dem angemeldeten Nutzer.</summary>
        public static void Show(string title, string text)
        {
            Process p = OS.Processes.Current;
            Add(title, text, p != null ? p.Owner : OS.Users.Current != null ? OS.Users.Current.Name : null);
        }

        /// <summary>Zeigt jedem eine Mitteilung des Systems. Nichts hinein, was nur einen Nutzer angeht.</summary>
        public static void ShowAll(string title, string text) { Add(title, text, null); }

        private static void Add(string title, string text, string user)
        {
            Items.Add(new Notification { Title = Clean(title), Text = Clean(text), Time = DateTime.Now, Number = ++count, User = user });
            if (Items.Count > Capacity) Items.RemoveAt(0);
        }

        // Eine Zeile ohne Steuerzeichen, begrenzt: Die Oberfläche bricht sie selbst um.
        private static string Clean(string s)
        {
            if (s == null) return "";
            if (s.Length > MaxLength) s = s.Substring(0, MaxLength);
            return s.Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ');
        }

        /// <summary>Darf der angemeldete Nutzer sie sehen?</summary>
        public static bool Visible(Notification n)
        {
            return OS.Users.Current != null && (n.User == null || n.User == OS.Users.Current.Name);
        }

        /// <summary>
        /// Wer den freien Platz der Platte gerade abgefragt hat, meldet ihn hier. Wird er knapp, kommt eine Mitteilung,
        /// die nächste erst, wenn zwischendurch wieder genug frei war.
        /// </summary>
        public static void CheckDisk(ulong total, ulong free)
        {
            bool low = total > 0 && free < total / 100 * DiskLowPercent;
            if (low && !diskLow) ShowAll("Festplatte fast voll", "Nur noch " + Text.Bytes(free) + " von " + Text.Bytes(total) + " frei.");
            diskLow = low;
        }
    }
}
