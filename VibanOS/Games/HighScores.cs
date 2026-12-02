using System;
using System.Collections.Generic;
using System.IO;
using VibanOS.Core;
using VibanOS.FileSystem;
using VibanOS.Users;

namespace VibanOS.Games
{
    public struct Score
    {
        public int Points;
        public string Date; // 02.12.2026
    }

    /// <summary>
    /// Die Bestenliste des Spiels Schlange (VIB-35), je Nutzer in home/name/schlange.txt, eine Zeile je Ergebnis: punkte;datum.
    /// Die Datei gehört dem Nutzer, er kann sie also ändern. Gelesen wird deshalb nur der Anfang und nur, was ein Ergebnis ist.
    /// </summary>
    public static class HighScores
    {
        public const string FileName = "schlange.txt";
        public const int Count = 5;
        private const int MaxFileBytes = 1024, DateLength = 10;

        private static string PathOf(User user) { return Vfs.Combine(user.HomeDirectory, FileName); }

        /// <summary>Die Ergebnisse des Nutzers, das beste zuerst. Wirft nie, ohne lesbare Datei ist die Liste leer.</summary>
        public static List<Score> Load(User user)
        {
            List<Score> list = new List<Score>();
            try
            {
                if (user == null || !Vfs.Available || !File.Exists(PathOf(user))) return list;
                bool more;
                string[] lines = Vfs.ReadStart(PathOf(user), MaxFileBytes, out more).Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string[] parts = lines[i].Trim().Split(';');
                    int points;
                    if (parts.Length == 2 && int.TryParse(parts[0], out points) && parts[1].Length == DateLength)
                        Add(list, points, parts[1]);
                }
            }
            catch (Exception) { }
            return list;
        }

        /// <summary>Reiht ein Ergebnis ein, bei Gleichstand hinter das ältere. Rückgabe: sein Platz ab 0, -1: nicht unter den besten.</summary>
        public static int Add(List<Score> list, int points, string date)
        {
            int i = 0;
            while (i < list.Count && list[i].Points >= points) i++;
            if (i >= Count || points <= 0) return -1;
            list.Insert(i, new Score { Points = points, Date = date });
            if (list.Count > Count) list.RemoveAt(Count);
            return i;
        }

        /// <summary>Schreibt die Liste. false: keine Platte oder Schreibfehler, dann gilt sie nur, solange das Fenster offen ist.</summary>
        public static bool Save(User user, List<Score> list)
        {
            if (user == null || !Vfs.Available) return false;
            string text = "";
            for (int i = 0; i < list.Count; i++) text += list[i].Points + ";" + list[i].Date + "\n";
            try
            {
                if (!Directory.Exists(user.HomeDirectory)) Directory.CreateDirectory(user.HomeDirectory);
                File.WriteAllText(PathOf(user), text);
                return true;
            }
            catch (Exception) { return false; }
        }

        public static string Today()
        {
            DateTime now = DateTime.Now;
            return Text.Two(now.Day) + "." + Text.Two(now.Month) + "." + now.Year;
        }
    }
}
