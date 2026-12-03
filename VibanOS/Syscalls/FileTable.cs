using System.Collections.Generic;
using System.IO;

namespace VibanOS.Syscalls
{
    /// <summary>Eine geöffnete Datei: Dateideskriptor, Pfad und der Prozess, der sie geöffnet hat.</summary>
    public class OpenFile
    {
        public int Descriptor;
        public string Path = "";
        public int Owner;
    }

    /// <summary>
    /// Tabelle der offenen Dateien für OpenFile, Read und Close (VIB-11). Wie unter Unix bekommt
    /// jede geöffnete Datei eine kleine Zahl, den Dateideskriptor. 0 bis 2 sind dort für Eingabe,
    /// Ausgabe und Fehler vergeben, deshalb fängt VibanOS bei 3 an.
    /// </summary>
    public static class FileTable
    {
        public const int First = 3;
        public static readonly List<OpenFile> Open = new List<OpenFile>();

        /// <summary>Öffnet eine Datei zum Lesen. path ist ein vollständiger Pfad, die Rechte prüft der Aufrufer.</summary>
        public static int Add(string path, int owner)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("Datei nicht gefunden: " + path);
            OpenFile f = new OpenFile();
            f.Descriptor = Free();
            f.Path = path;
            f.Owner = owner;
            Open.Add(f);
            return f.Descriptor;
        }

        public static OpenFile Get(int descriptor)
        {
            for (int i = 0; i < Open.Count; i++)
                if (Open[i].Descriptor == descriptor) return Open[i];
            throw new IOException("Ungültiger Dateideskriptor: " + descriptor);
        }

        public static string Read(int descriptor) { return File.ReadAllText(Get(descriptor).Path); }

        public static void Close(int descriptor) { Open.Remove(Get(descriptor)); }

        // Die kleinste freie Nummer, wie bei Unix: Ein geschlossener Deskriptor wird wieder vergeben.
        private static int Free()
        {
            int d = First;
            while (true)
            {
                bool used = false;
                for (int i = 0; i < Open.Count; i++)
                    if (Open[i].Descriptor == d) { used = true; break; }
                if (!used) return d;
                d++;
            }
        }
    }
}
