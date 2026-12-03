using VibanOS.Graphics;
using T = VibanOS.Design.Tokens;

namespace VibanOS.Gui
{
    /// <summary>App-Symbole, aus Formen gezeichnet statt aus Bilddateien. So bleiben sie in jeder Größe scharf.</summary>
    public static class Icons
    {
        public const int Files = 0;
        public const int Terminal = 1;
        public const int Editor = 2;
        public const int Activity = 3;
        public const int Settings = 4;
        public const int About = 5;
        public const int Philosophers = 6;
        public const int Snake = 7;
        public const int Count = 8;

        // Namen der Apps, wie die Vorführung (Autopilot) sie schreibt. Reihenfolge wie die Nummern oben.
        private static readonly string[] Names = { "dateien", "terminal", "editor", "aktivitaet", "einstellungen", "info", "philosophen", "schlange" };

        // Titel der Apps, wie die Suche (Spotlight) sie zeigt und findet. Dieselbe Reihenfolge, gleich dem Titel des Fensters.
        private static readonly string[] Titles =
        {
            "Dateien", "Terminal", "Texteditor", "Aktivitätsanzeige", "Systemeinstellungen", "Über VibanOS", "Philosophen", "Schlange",
        };

        public static string Name(int icon) { return Names[icon]; }
        public static string Title(int icon) { return Titles[icon]; }

        /// <summary>Nummer der App mit diesem Namen (klein, ä als ae geschrieben geht auch), -1: keine.</summary>
        public static int Named(string name)
        {
            string n = name.ToLowerInvariant().Replace("ä", "ae");
            for (int i = 0; i < Names.Length; i++)
                if (Names[i] == n) return i;
            return -1;
        }

        // Richtungen der acht Zähne des Zahnrads, mal 100 (Kosinus und Sinus in 45°-Schritten).
        private static readonly int[] ToothX = { 100, 71, 0, -71, -100, -71, 0, 71 };
        private static readonly int[] ToothY = { 0, 71, 100, 71, 0, -71, -100, -71 };

        // Fünf Plätze um den Tisch, mal 100 (Kosinus und Sinus in 72°-Schritten, oben beginnend).
        private static readonly int[] SeatX = { 0, 95, 59, -59, -95 };
        private static readonly int[] SeatY = { -100, -31, 81, 81, -31 };

        public static void Draw(Surface s, int icon, int x, int y, int size)
        {
            int r = size * T.Radius.Icon / T.Size.DockIcon;
            if (icon == Files)
            {
                s.FillRoundRect(x, y, size, size, r, T.Color.Raised, T.Color.Sunken);
                Folder(s, x + size / 6, y + size / 5, size * 2 / 3);
            }
            else if (icon == Terminal)
            {
                s.FillRoundRect(x, y, size, size, r, T.Color.Raised, T.Color.Sunken);
                s.DrawText(Fonts.Mono, ">_", x + size / 5, y + size / 5, T.Color.TextPrimary);
            }
            else if (icon == Editor)
            {
                // Ein Blatt mit Textzeilen, hinter der letzten die Einfügemarke in der Akzentfarbe.
                s.FillRoundRect(x, y, size, size, r, T.Color.Raised, T.Color.Sunken);
                int pw = size / 2, ph = size * 5 / 8, left = x + (size - pw) / 2, top = y + (size - ph) / 2;
                s.FillRoundRect(left, top, pw, ph, T.Radius.XS, T.Color.TextPrimary);
                int line = size / 24 + 1, margin = pw / 6, lastY = top;
                int[] widths = { 4, 3, 4, 2 }; // Länge der Zeilen in Vierteln
                for (int i = 0; i < widths.Length; i++)
                {
                    lastY = top + ph / 6 + i * ph / 5;
                    s.FillRect(left + margin, lastY, (pw - 2 * margin) * widths[i] / 4, line, T.Color.Track);
                }
                int caretX = left + margin + (pw - 2 * margin) / 2 + line;
                s.FillRect(caretX, lastY - ph / 12, line, ph / 6, T.Color.Accent);
            }
            else if (icon == Activity)
            {
                s.FillRoundRect(x, y, size, size, r, T.Color.WallBlob4, T.Color.Accent);
                int bar = size / 8, baseY = y + size - size / 4;
                int[] heights = { 3, 5, 2, 4 };
                for (int i = 0; i < heights.Length; i++)
                {
                    int bh = heights[i] * size / 10;
                    s.FillRoundRect(x + size / 5 + i * (bar + bar / 2), baseY - bh, bar, bh, T.Radius.XS, T.Color.TextOnAccent);
                }
            }
            else if (icon == Settings)
            {
                // Zahnrad: acht Zähne auf einem Ring, in der Mitte ein Loch in der Grundfarbe
                s.FillRoundRect(x, y, size, size, r, T.Color.Raised, T.Color.Sunken);
                // Deckende Farben, sonst wären die Stellen dunkler, an denen sich Zahn und Ring überlappen.
                uint gear = Surface.Mix(T.Color.Raised, T.Color.TextPrimary, 190), hole = Surface.Mix(T.Color.Raised, T.Color.Sunken, 128);
                int cx = x + size / 2, cy = y + size / 2, ring = size * 3 / 10, tooth = size / 6;
                for (int i = 0; i < ToothX.Length; i++)
                    s.FillCircle(cx + ToothX[i] * ring / 100, cy + ToothY[i] * ring / 100, tooth, gear);
                s.FillCircle(cx, cy, 2 * ring, gear);
                s.FillCircle(cx, cy, ring, hole);
            }
            else if (icon == Philosophers)
            {
                // Ein runder Tisch, um ihn fünf Plätze, in den Farben des Hintergrundbilds.
                s.FillRoundRect(x, y, size, size, r, T.Color.WallBlob3, T.Color.WallBlob2);
                int cx = x + size / 2, cy = y + size / 2, ring = size * 3 / 10, seat = size / 6;
                s.FillCircle(cx, cy, size * 2 / 5, T.Color.TextOnAccent);
                for (int i = 0; i < SeatX.Length; i++)
                    s.FillCircle(cx + SeatX[i] * ring / 100, cy + SeatY[i] * ring / 100, seat, T.Color.TextOnAccent);
            }
            else if (icon == Snake)
            {
                // Eine Schlange in S-Form, in den Farben des Motivs Nordlicht.
                s.FillRoundRect(x, y, size, size, r, T.Color.AuroraBlob1, T.Color.AuroraBlob2);
                int t = size / 8, w = size / 2, left = x + size / 4, top = y + size / 4, step = (size / 2 - t) / 2;
                s.FillRoundRect(left, top, w, t, t / 2, T.Color.TextOnAccent);
                s.FillRoundRect(left, top, t, step + t, t / 2, T.Color.TextOnAccent);
                s.FillRoundRect(left, top + step, w, t, t / 2, T.Color.TextOnAccent);
                s.FillRoundRect(left + w - t, top + step, t, step + t, t / 2, T.Color.TextOnAccent);
                s.FillRoundRect(left, top + 2 * step, w, t, t / 2, T.Color.TextOnAccent);
                s.FillCircle(left + w, top + t / 2, t * 2, T.Color.TextOnAccent); // der Kopf
            }
            else
            {
                // Das Logo: Verlauf aus den Hintergrundfarben mit einem V
                s.FillRoundRect(x, y, size, size, r, T.Color.WallBlob1, T.Color.WallBlob2);
                Font font = size >= T.Size.DockIcon ? Fonts.Display : Fonts.Caption;
                s.DrawTextCentered(font, "V", x + size / 2, y + (size - font.LineHeight) / 2, T.Color.TextOnAccent);
            }
            s.StrokeRoundRect(x, y, size, size, r, T.Color.Border);
        }

        /// <summary>Ordner: Reiter hinten in dunklerem Blau, vorn die Mappe.</summary>
        public static void Folder(Surface s, int x, int y, int size)
        {
            int r = size / 8 + 1;
            s.FillRoundRect(x, y + size / 8, size * 2 / 5, size / 3, r, T.Color.FolderBack);
            s.FillRoundRect(x, y + size / 4, size, size * 5 / 8, r, T.Color.FolderBack);
            s.FillRoundRect(x, y + size / 3, size, size * 13 / 24, r, T.Color.Folder);
        }

        /// <summary>Datei: ein Blatt mit drei Textzeilen.</summary>
        public static void Document(Surface s, int x, int y, int size)
        {
            int w = size * 3 / 4, left = x + (size - w) / 2, line = size / 8;
            s.FillRoundRect(left, y, w, size, T.Radius.XS, T.Color.TextPrimary);
            for (int i = 0; i < 3; i++)
                s.FillRect(left + line, y + size / 4 + i * size / 5, w - 2 * line, 1, T.Color.Track);
        }

        /// <summary>Festplatte: flaches Gehäuse mit Leuchte.</summary>
        public static void Disk(Surface s, int x, int y, int size)
        {
            int h = size * 5 / 8, top = y + (size - h) / 2;
            s.FillRoundRect(x, top, size, h, T.Radius.XS, T.Color.TextSecondary);
            s.FillRect(x + size / 8, top + h - h / 3, size * 3 / 4, 1, T.Color.Track);
            s.FillCircle(x + size - size / 5, top + h / 3, size / 8 + 1, T.Color.Success);
        }
    }
}
