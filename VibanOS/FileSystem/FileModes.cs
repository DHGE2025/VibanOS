using System;
using System.Collections.Generic;
using System.IO;
using VibanOS.Core;
using VibanOS.Users;

namespace VibanOS.FileSystem
{
    /// <summary>Besitzer, Gruppe und Rechte eines Eintrags (VIB-18). Bits wie unter Unix: 0b110_100_100 ist 644.</summary>
    public class FileRights
    {
        public readonly string Owner;
        public readonly string Group;
        public readonly int Bits;

        public FileRights(string owner, string group, int bits) { Owner = owner; Group = group; Bits = bits; }
    }

    /// <summary>
    /// Rechte der Dateien und Ordner (VIB-18). FAT kennt keine, deshalb stehen sie in system/permissions.txt, eine Zeile je
    /// Eintrag: "rechte;besitzer;gruppe;pfad", etwa "700;antonio;users;home/antonio". Ein Eintrag ohne eigene Zeile hat die
    /// Rechte des nächsten Ordners darüber, der eine hat, aber wie mit umask 022 ohne w für Gruppe und andere: Sonst öffnete
    /// chmod 777 am Ordner alles darin zum Ändern. Die Wurzel und home gehören root (755). Neu Angelegtes bekommt eine
    /// Zeile, alte Dateien von vor VIB-18 und Dateien, die das System selbst schreibt (settings.txt), erben.
    /// ponytail: Jede Änderung schreibt die ganze Datei neu. Bei vielen tausend Zeilen lieber gesammelt schreiben.
    /// </summary>
    public static class FileModes
    {
        public const int FileBits = 0b110_100_100;   // 644
        public const int FolderBits = 0b111_101_101; // 755
        public const int HomeBits = 0b111_000_000;   // 700
        public const int Read = 4, Write = 2, Execute = 1;

        private static readonly FileRights root = new FileRights(UserManager.Root, UserManager.AdminGroup, FolderBits);

        // Schlüssel ist der Pfad ohne Wurzel, klein geschrieben (FAT unterscheidet die Schreibweise nicht), mit / getrennt.
        private static readonly Dictionary<string, FileRights> modes = new Dictionary<string, FileRights>();
        private static bool loaded;
        private static bool unreadable; // Die Datei war da, ließ sich aber nicht lesen. Dann wird sie nicht überschrieben.

        private static string FilePath { get { return Vfs.SystemDirectory + Vfs.Separator + "permissions.txt"; } }

        /// <summary>Liest die Rechte. Ein Home-Ordner ohne Zeile (etwa von vor VIB-18) bekommt 700 für seinen Nutzer.</summary>
        public static void Load()
        {
            modes.Clear();
            unreadable = false;
            try
            {
                // Wie bei der Nutzerdatei: Wurde das Umbenennen beim Speichern unterbrochen, steht der neue Stand unter .new.
                string path = FilePath;
                if (Vfs.Available && !File.Exists(path)) path += ".new";
                if (Vfs.Available && File.Exists(path))
                {
                    string[] lines = File.ReadAllText(path).Split('\n');
                    for (int i = 0; i < lines.Length; i++)
                    {
                        string[] f = lines[i].TrimEnd('\r').Split(';', 4);
                        int bits;
                        if (f.Length == 4 && ParseBits(f[0], out bits)) modes[f[3].ToLowerInvariant()] = new FileRights(f[1], f[2], bits);
                    }
                }
            }
            catch (Exception) { unreadable = true; }
            loaded = true;
            bool added = false;
            for (int i = 0; i < OS.Users.All.Count; i++)
            {
                User u = OS.Users.All[i];
                if (!modes.ContainsKey(Key(u.HomeDirectory))) { modes[Key(u.HomeDirectory)] = new FileRights(u.Name, GroupOf(u), HomeBits); added = true; }
            }
            if (added) Save();
        }

        /// <summary>false: Es gibt keine Platte, die Datei war unlesbar oder das Schreiben ist gescheitert.</summary>
        public static bool Save()
        {
            if (!loaded || unreadable || !Vfs.Available) return false;
            System.Text.StringBuilder text = new System.Text.StringBuilder();
            foreach (KeyValuePair<string, FileRights> e in modes)
                text.Append(Octal(e.Value.Bits) + ";" + e.Value.Owner + ";" + e.Value.Group + ";" + e.Key + "\n");
            return UserManager.WriteSafely(FilePath, text.ToString());
        }

        /// <summary>Die Rechte, die für den Pfad gelten: seine eigene Zeile oder die des nächsten Ordners darüber.</summary>
        public static FileRights Of(string path) { return Lookup(Key(path)); }

        /// <summary>Die Rechte des Ordners, in dem der Pfad liegt.</summary>
        public static FileRights OfFolder(string path) { return Lookup(Parent(Key(path))); }

        /// <summary>Hat der Nutzer das Recht (Read, Write, Execute)? Es zählt nur eine Klasse: Besitzer vor Gruppe vor anderen.</summary>
        public static bool Has(User user, FileRights mode, int right)
        {
            int shift = user != null && user.Name == mode.Owner ? 6 : user != null && UserManager.InGroup(user, mode.Group) ? 3 : 0;
            return ((mode.Bits >> shift) & right) == right;
        }

        /// <summary>Kommt der Nutzer bis zum Pfad durch? Wie unter Unix braucht jeder Ordner darüber das Recht x.</summary>
        public static bool CanReach(User user, string path)
        {
            string key = Key(path);
            if (key == "") return true;
            if (!Has(user, Lookup(""), Execute)) return false;
            for (int i = key.IndexOf('/'); i >= 0; i = key.IndexOf('/', i + 1))
                if (!Has(user, Lookup(key.Substring(0, i)), Execute)) return false;
            return true;
        }

        /// <summary>Neu angelegt: gehört dem angemeldeten Nutzer, mit 644 für Dateien und 755 für Ordner.</summary>
        public static void Created(string path, bool folder) { Put(Key(path), Mine(folder ? FolderBits : FileBits)); }

        /// <summary>
        /// Kopiert: Die Kopie gehört dem, der kopiert, mit den Rechten der Quelle, wenn sie eine eigene Zeile hat, sonst mit den
        /// Standardrechten. always false (Inhalt bei cp -r): nur mit eigener Zeile, der Rest erbt vom kopierten Ordner. Ein
        /// kopierter Ordner bekommt rwx für den Besitzer dazu, sonst ließe sich sein Inhalt nicht hineinkopieren.
        /// </summary>
        public static void Copied(string from, string to, bool folder, bool always)
        {
            FileRights source;
            bool own = modes.TryGetValue(Key(from), out source);
            if (own || always) Put(Key(to), Mine((own ? source.Bits : folder ? FolderBits : FileBits) | (folder ? HomeBits : 0)));
        }

        /// <summary>
        /// Verschoben oder umbenannt: Die Zeilen ziehen mit. Der Eintrag behält die Rechte, die er hatte, auch geerbte: Sonst
        /// gehörte eine Datei aus dem eigenen Home-Ordner nach dem Verschieben dem Besitzer des neuen Ordners.
        /// </summary>
        public static void Moved(string from, string to)
        {
            string a = Key(from), b = Key(to);
            FileRights mode = Lookup(a);
            Drop(b);
            List<string> keys = new List<string>(modes.Keys);
            for (int i = 0; i < keys.Count; i++)
            {
                if (!Under(keys[i], a)) continue;
                FileRights m = modes[keys[i]];
                modes.Remove(keys[i]);
                modes[b + keys[i].Substring(a.Length)] = m;
            }
            Put(b, mode);
        }

        /// <summary>Gelöscht: Die Zeile fällt weg und bei einem Ordner alles darunter.</summary>
        public static void Forget(string path) { if (Drop(Key(path))) Save(); }

        /// <summary>chmod und chown. false: Die Rechte gelten, ließen sich aber nicht speichern.</summary>
        public static bool Set(string path, FileRights mode) { return Put(Key(path), mode); }

        /// <summary>Home-Ordner eines neuen Nutzers: nur für ihn (700).</summary>
        public static void Home(User user) { Put(Key(user.HomeDirectory), new FileRights(user.Name, GroupOf(user), HomeBits)); }

        /// <summary>Für ls -l: "drwxr-xr-x".</summary>
        public static string Show(bool folder, int bits)
        {
            string text = folder ? "d" : "-";
            for (int shift = 6; shift >= 0; shift -= 3)
                text += ((bits >> shift & Read) != 0 ? "r" : "-") + ((bits >> shift & Write) != 0 ? "w" : "-") + ((bits >> shift & Execute) != 0 ? "x" : "-");
            return text;
        }

        /// <summary>Drei Ziffern von 0 bis 7, wie bei chmod 640.</summary>
        public static bool ParseBits(string text, out int bits)
        {
            bits = 0;
            if (text.Length != 3) return false;
            for (int i = 0; i < 3; i++)
            {
                if (text[i] < '0' || text[i] > '7') return false;
                bits = bits * 8 + (text[i] - '0');
            }
            return true;
        }

        public static string Octal(int bits) { return "" + (bits >> 6 & 7) + (bits >> 3 & 7) + (bits & 7); }

        private static bool Put(string key, FileRights mode)
        {
            modes[key] = mode;
            return Save();
        }

        private static bool Drop(string key)
        {
            bool dropped = false;
            List<string> keys = new List<string>(modes.Keys);
            for (int i = 0; i < keys.Count; i++)
                if (Under(keys[i], key)) { modes.Remove(keys[i]); dropped = true; }
            return dropped;
        }

        private static bool Under(string key, string folder) { return key == folder || Text.HasPrefix(key, folder + "/"); }

        private const int GroupOtherWrite = 0b000_010_010;

        private static FileRights Lookup(string key)
        {
            FileRights mode;
            bool inherited = false;
            while (!modes.TryGetValue(key, out mode))
            {
                if (key == "") return root;
                key = Parent(key);
                inherited = true;
            }
            if (!inherited || (mode.Bits & GroupOtherWrite) == 0) return mode;
            return new FileRights(mode.Owner, mode.Group, mode.Bits & ~GroupOtherWrite);
        }

        private static string Key(string path)
        {
            if (path.Length <= Vfs.Root.Length) return "";
            return path.Substring(Vfs.Root.Length).Replace('\\', '/').TrimEnd('/').ToLowerInvariant();
        }

        private static string Parent(string key)
        {
            int cut = key.LastIndexOf('/');
            return cut < 0 ? "" : key.Substring(0, cut);
        }

        private static FileRights Mine(int bits)
        {
            User u = OS.Users.Current;
            return u == null ? new FileRights(UserManager.Root, UserManager.AdminGroup, bits) : new FileRights(u.Name, GroupOf(u), bits);
        }

        private static string GroupOf(User user) { return user.Groups.Count > 0 ? user.Groups[0] : UserManager.UserGroup; }
    }
}
