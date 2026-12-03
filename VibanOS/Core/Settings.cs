using System;
using System.Collections.Generic;
using System.IO;
using VibanOS.Drivers;
using VibanOS.FileSystem;
using VibanOS.Platform;
using VibanOS.Users;
using T = VibanOS.Design.Tokens;

namespace VibanOS.Core
{
    /// <summary>Eine Bildschirmauflösung in Pixeln.</summary>
    public struct Resolution
    {
        public int Width, Height;

        public Resolution(int width, int height)
        {
            Width = width;
            Height = height;
        }
    }

    public enum WallpaperStyle { Abendrot, Nordlicht, Tiefsee }

    /// <summary>
    /// Einstellungen, die die Oberfläche zur Laufzeit liest. Die Einstellungen-App setzt sie.
    /// Die Akzentfarbe steht direkt in Tokens.Color.Accent, die Auflösung kennt nur der Bildschirm selbst.
    /// Jeder Nutzer hat seine eigenen, gespeichert in home/name/settings.txt als Zeilen "schlüssel=wert".
    /// </summary>
    public static class Settings
    {
        /// <summary>Uhr in der Menüleiste mit Sekunden.</summary>
        public static bool ShowSeconds;

        /// <summary>Mauszeiger in doppelter Größe.</summary>
        public static bool LargeCursor;

        /// <summary>true: deutsche Tastaturbelegung, false: US.</summary>
        public static bool GermanKeyboard = true;

        public static WallpaperStyle Background = WallpaperStyle.Abendrot;

        /// <summary>Die Auflösung, die der Nutzer in den Einstellungen gewählt hat. 0: keine Wahl, der Bildschirm bleibt, wie er ist.</summary>
        public static int Width, Height;

        /// <summary>Die Akzentfarben zur Wahl. Nur diese nimmt Load aus der Datei an.</summary>
        public static readonly uint[] Accents =
        {
            T.Color.AccentBlue, T.Color.AccentPurple, T.Color.AccentPink, T.Color.AccentOrange, T.Color.AccentGreen, T.Color.AccentGraphite
        };

        public const int DefaultSaverMinutes = 5;
        public static int SaverMinutes = DefaultSaverMinutes;
        public static readonly int[] SaverChoices = { 0, 1, 5, 10, 30 };

        private static bool lockKeyboard;
        internal static void SetLockKeyboard(bool locked)
        {
            lockKeyboard = locked;
            ApplyKeyboard();
        }

        public const string FileName = "settings.txt";

        // Auswahl der Auflösungen: kleiner passen die Fenster nicht, größer wird das Zeichnen ohne Grafikbeschleunigung zäh.
        private const int MinWidth = 800, MinHeight = 600, MaxPixels = 1920 * 1200;

        // Mehr liest Load nicht. Die Datei ist winzig, und im Home-Ordner könnte jemand eine riesige ablegen.
        private const int MaxFileBytes = 1024;

        /// <summary>Eine Auflösung, mit der die Oberfläche etwas anfangen kann. Nur solche stehen zur Wahl und werden geladen.</summary>
        public static bool Usable(Resolution r)
        {
            return r.Width >= MinWidth && r.Height >= MinHeight && r.Width * r.Height <= MaxPixels;
        }

        // So weit darf das Seitenverhältnis einer Auflösung von dem des Bildschirms abweichen (in Promille), damit sie
        // noch als passend gilt. 16:10 neben einem MacBook mit Kamera-Aussparung (1512x982) weicht um 39 Promille ab,
        // 16:9 neben 16:10 um 100.
        private const int AspectTolerance = 50;

        /// <summary>
        /// Die Auflösung für den Start. host ist der Bildschirm des Rechners, auf dem QEMU läuft (0x0: unbekannt).
        /// Gewählt wird die größte Auflösung, die auf host passt und dasselbe Seitenverhältnis hat. Im Vollbild vergrößert
        /// QEMU sie dann gleichmäßig und ohne Streifen, auf einem Retina-Bildschirm fast genau auf das Doppelte.
        /// Ohne host die Entwurfsgröße, falls angeboten. Width 0: nichts Passendes, der Bildschirm bleibt, wie er ist.
        /// </summary>
        public static Resolution StartMode(List<Resolution> modes, Resolution host)
        {
            Resolution best = new Resolution(0, 0);
            long bestOff = 0;
            for (int i = 0; i < modes.Count; i++)
            {
                Resolution m = modes[i];
                if (!Usable(m)) continue;
                if (host.Width <= 0 || host.Height <= 0)
                {
                    if (m.Width == T.Size.ScreenWidth && m.Height == T.Size.ScreenHeight) return m;
                    continue;
                }
                if (m.Width > host.Width || m.Height > host.Height) continue;
                // Abweichung des Seitenverhältnisses in Promille. Alles innerhalb der Toleranz zählt als gleich gut.
                long off = Math.Abs((long)m.Width * host.Height - (long)host.Width * m.Height) * 1000 / ((long)m.Height * host.Width);
                if (off <= AspectTolerance) off = 0;
                bool better = best.Width == 0 || off < bestOff || (off == bestOff && (long)m.Width * m.Height > (long)best.Width * best.Height);
                if (!better) continue;
                best = m;
                bestOff = off;
            }
            return best;
        }

        /// <summary>
        /// Zeichenfaktor für den Bildschirm screen (in Pixeln) auf dem Rechner host (in Punkten, 0x0: unbekannt).
        /// 2 (Retina), wenn screen gut doppelt so groß ist wie host und auch in Punkten noch groß genug, sonst 1.
        /// So bekommt VibanOS auf einem Mac die Grafik in voller Bildschirmgröße (siehe Werkstatt) und zeichnet scharf.
        /// </summary>
        public static int ScaleFor(Resolution screen, Resolution host)
        {
            bool twice = host.Width > 0 && host.Height > 0 && screen.Width * 10 >= host.Width * 19 && screen.Height * 10 >= host.Height * 19;
            return twice && screen.Width / 2 >= MinWidth && screen.Height / 2 >= MinHeight ? 2 : 1;
        }

        /// <summary>
        /// So viele Pixelzeilen von screen zeigt VibanOS. Im Vollbild auf einem Mac mit Kamera-Aussparung meldet QEMU der
        /// Grafik einen Punkt mehr Höhe, als sein Fenster hat (gemessen: 1470x924 gemeldet, 1470x923 Fenster), und staucht
        /// das Bild dann um diese Zeilen. Die Werkstatt gibt die Größe des Fensters mit. Stimmt die Breite und ist nur die
        /// Höhe zu groß, endet das Bild nach den Zeilen, die ins Fenster passen (Hardware.CropScreen).
        /// </summary>
        public static int Rows(Resolution screen, Resolution host, int scale)
        {
            bool tooTall = host.Width * scale == screen.Width && host.Height * scale < screen.Height && host.Height >= MinHeight;
            return tooTall ? host.Height * scale : screen.Height;
        }

        /// <summary>
        /// true: QEMU zeigt das Bild nicht Pixel für Pixel, sondern streckt es auf den Bildschirm des Rechners, weil
        /// width x rows nicht genau dessen Größe ist. Dann muss jedes Mal das ganze Bild angezeigt werden (Hardware.Present).
        /// </summary>
        public static bool Stretched(int width, int rows, Resolution host, int scale)
        {
            return host.Width > 0 && host.Height > 0 && (width != host.Width * scale || rows != host.Height * scale);
        }

        /// <summary>Der Bildschirm des Rechners, wie ihn die Werkstatt QEMU mitgibt ("1512x945"). 0x0: unbekannt.</summary>
        public static Resolution HostScreen()
        {
            // Wirft nie: Ohne Port-I/O (andere COSMOS-Version) soll der Start trotzdem gelingen.
            try { return ParseSize(FwCfg.Read(FwCfg.ScreenFile)); }
            catch (Exception) { return new Resolution(0, 0); }
        }

        /// <summary>"BreitexHöhe" als Auflösung, 0x0 bei allem anderen.</summary>
        public static Resolution ParseSize(string text)
        {
            int width, height;
            int x = text != null ? text.IndexOf('x') : -1;
            if (x < 0 || !int.TryParse(text.Substring(0, x), out width) || !int.TryParse(text.Substring(x + 1).Trim(), out height)
                || width <= 0 || height <= 0)
                return new Resolution(0, 0);
            return new Resolution(width, height);
        }

        private static string PathOf(User user) { return Vfs.Combine(user.HomeDirectory, FileName); }

        /// <summary>
        /// Stellt die Tastatur auf die Belegung des Nutzers. Beim Entsperren und solange das Terminal ein Passwort abfragt, gilt die deutsche wie
        /// am Anmeldebildschirm: Sonst passte ein Passwort, das jemand mit US-Belegung setzt, bei der nächsten Anmeldung
        /// nicht mehr, denn y, z und die Sonderzeichen liegen dort anders.
        /// </summary>
        public static void ApplyKeyboard() { Hardware.SetKeyboardLayout(lockKeyboard || OS.Users.Current == null || GermanKeyboard || OS.Shell.Masked); }

        /// <summary>
        /// Nach der Anmeldung: die Einstellungen des Nutzers übernehmen. Was in der Datei fehlt oder nicht stimmt,
        /// steht auf dem Grundwert. Die Auflösung bleibt ohne Eintrag, wie sie ist. Nach der Abmeldung (user null)
        /// gelten die Grundwerte.
        /// Wirft nie: Im Home-Ordner darf bisher jeder schreiben, die Datei kann also beliebigen Inhalt haben, und
        /// eine Ausnahme hier landete bei der Anmeldung in der Kernel-Schleife.
        /// </summary>
        public static void Load(User user)
        {
            SaverMinutes = DefaultSaverMinutes;
            ShowSeconds = false;
            LargeCursor = false;
            GermanKeyboard = true;
            Background = WallpaperStyle.Abendrot;
            T.Color.Accent = T.Color.AccentBlue;
            Width = Height = 0;
            int width = 0, height = 0;
            try
            {
                bool more;
                string text = user != null && Vfs.Available && File.Exists(PathOf(user)) ? Vfs.ReadStart(PathOf(user), MaxFileBytes, out more) : "";
                string[] lines = text.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string key = line.Substring(0, eq), value = line.Substring(eq + 1);
                    if (key == "sekunden") ShowSeconds = value == "1";
                    else if (key == "bildschirmschoner")
                    {
                        SaverMinutes = DefaultSaverMinutes;
                        if (int.TryParse(value, out int minutes) && Array.IndexOf(SaverChoices, minutes) >= 0)
                            SaverMinutes = minutes;
                    }
                    else if (key == "grosserzeiger") LargeCursor = value == "1";
                    else if (key == "tastatur") GermanKeyboard = value != "us";
                    else if (key == "akzent") SetAccent(value);
                    else if (key == "hintergrund")
                    {
                        switch (value)
                        {
                            case "Nordlicht": Background = WallpaperStyle.Nordlicht; break;
                            case "Tiefsee": Background = WallpaperStyle.Tiefsee; break;
                            default: Background = WallpaperStyle.Abendrot; break;
                        }
                    }
                    else if (key == "breite") int.TryParse(value, out width);
                    else if (key == "hoehe") int.TryParse(value, out height);
                }
            }
            catch (Exception) { }
            try
            {
                // Auch nach einem Lesefehler: Sonst bliebe die Belegung des Vorgängers an der Tastatur.
                ApplyKeyboard();

                // Nur eine Auflösung, die die Grafikkarte jetzt anbietet und die auch die Einstellungen zur Wahl stellen.
                // Eine andere Zahl aus der Datei erreicht die Grafikkarte nie. Ohne Eintrag wird sie gar nicht erst gefragt.
                if (width <= 0 || height <= 0) return;
                List<Resolution> modes = Hardware.ScreenModes();
                for (int i = 0; i < modes.Count; i++)
                {
                    if (modes[i].Width != width || modes[i].Height != height || !Usable(modes[i])) continue;
                    Resolution now = Hardware.ScreenSize();
                    if ((now.Width != width || now.Height != height) && !Hardware.SetScreenMode(width, height)) return;
                    Width = width;
                    Height = height;
                    return;
                }
            }
            catch (Exception) { }
        }

        /// <summary>Schreibt die Einstellungen des Nutzers. false: keine Platte oder Schreibfehler, dann gelten sie nur bis zur Abmeldung.</summary>
        public static bool Save(User user)
        {
            if (user == null || !Vfs.Available) return false;
            string text = "sekunden=" + (ShowSeconds ? "1" : "0") + "\n"
                + "bildschirmschoner=" + SaverMinutes + "\n"
                + "grosserzeiger=" + (LargeCursor ? "1" : "0") + "\n"
                + "tastatur=" + (GermanKeyboard ? "de" : "us") + "\n"
                + "akzent=" + Text.Hex(T.Color.Accent, 8) + "\n"
                + "hintergrund=" + Background + "\n";
            if (Width > 0) text += "breite=" + Width + "\n" + "hoehe=" + Height + "\n";
            try
            {
                if (!Directory.Exists(user.HomeDirectory)) Directory.CreateDirectory(user.HomeDirectory);
                File.WriteAllText(PathOf(user), text);
                return true;
            }
            catch (Exception) { return false; }
        }

        // Nimmt eine Akzentfarbe als acht Hex-Ziffern an, aber nur eine der Farben zur Wahl.
        private static void SetAccent(string hex)
        {
            for (int i = 0; i < Accents.Length; i++)
                if (Text.Hex(Accents[i], 8) == hex.ToLowerInvariant()) T.Color.Accent = Accents[i];
        }
    }
}
