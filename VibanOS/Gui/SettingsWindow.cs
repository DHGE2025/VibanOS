using System.Collections.Generic;
using VibanOS.Core;
using VibanOS.FileSystem;
using VibanOS.Graphics;
using VibanOS.Platform;
using T = VibanOS.Design.Tokens;

namespace VibanOS.Gui
{
    /// <summary>
    /// Systemeinstellungen: links die Seiten, rechts ihr Inhalt in Gruppen. Alles gilt sofort.
    /// Anzeige, Erscheinungsbild, Tastatur und Maus sowie das Hintergrundbild.
    /// </summary>
    public class SettingsWindow : Window
    {
        private const int Display = 0, Appearance = 1, Input = 2;
        internal const int BackgroundPage = 3;
        private static readonly string[] Pages = { "Anzeige", "Erscheinungsbild", "Tastatur & Maus", "Hintergrund" };
        private static readonly uint[] PageColors = { T.Color.WallBlob4, T.Color.WallBlob1, T.Color.Raised, T.Color.AuroraBlob4 };
        private static readonly uint[] Accents = Settings.Accents;
        private static readonly WallpaperStyle[] Backgrounds =
            { WallpaperStyle.Abendrot, WallpaperStyle.Nordlicht, WallpaperStyle.Tiefsee };
        private readonly Surface[] previews = new Surface[Backgrounds.Length];

        // Was klickbar ist, merkt sich DrawContent, relativ zum Inhaltsbereich. So stimmt es auch, wenn eine Animation
        // das Fenster an anderer Stelle in ein Standbild zeichnet. Seiten 0..3, sonst Bereich plus Index.
        internal const int PickMode = 100, PickAccent = 200, ToggleSeconds = 300, ToggleCursor = 301, PickGerman = 400, PickUs = 401;

        internal const int PickWallpaper = 500;

        private const int ModeColumns = 3;
        private const int SegmentWidth = 72;  // ein Feld der Auswahl Deutsch/US
        internal const int PickSaver = 600;
        private const int RowHeight = T.Size.Field + T.Space.M;

        private struct Hot { public int X, Y, W, H, Action; }

        private readonly List<Hot> hot = new List<Hot>();
        private int originX, originY; // linke obere Ecke des Inhalts beim Zeichnen
        private readonly List<Resolution> modes = new List<Resolution>();
        private int page;
        private string error = "";   // etwas ist gescheitert
        private string note = "";    // Hinweis, kein Fehler
        private VibanOS.Users.User owner; // wem die Meldung gilt

        private const int StartWidth = T.Size.Sidebar + 460, StartHeight = T.Size.TitleBar + 380;

        public SettingsWindow()
        {
            Title = "Systemeinstellungen";
            Width = StartWidth;
            Height = StartHeight;
            List<Resolution> all = Hardware.ScreenModes();
            // Kann die Grafik nicht umschalten, steht hier nur die eine Auflösung. Die zeigen wir immer.
            for (int i = 0; i < all.Count; i++)
            {
                Resolution r = all[i];
                if (all.Count == 1 || Settings.Usable(r)) modes.Add(r);
            }
        }

        // Die Gruppen werden mit dem Fenster breiter, die Seitenleiste länger. Kleiner als zu Beginn passen Farben und Auflösungen nicht.
        public override bool CanZoom { get { return true; } }
        public override int MinWidth { get { return StartWidth; } }
        public override int MinHeight { get { return StartHeight; } }

        public override void OnClick(int px, int py)
        {
            for (int i = 0; i < hot.Count; i++)
            {
                Hot h = hot[i];
                h.X += X;
                h.Y += Y + T.Size.TitleBar;
                if (px < h.X || py < h.Y || px >= h.X + h.W || py >= h.Y + h.H) continue;
                Do(h.Action);
                OS.Changed = true;
                return;
            }
        }

        private void Do(int action)
        {
            error = note = "";
            owner = OS.Users.Current; // was jetzt gemeldet wird, gilt ihm
            if (action < Pages.Length) { page = action; return; }
            if (action >= PickAccent && action < PickAccent + Accents.Length) T.Color.Accent = Accents[action - PickAccent];
            else if (action >= PickMode && action < PickMode + modes.Count)
            {
                Resolution r = modes[action - PickMode];
                // Nichts speichern, was die Grafikkarte abgelehnt hat: Sonst versuchte es jede Anmeldung wieder.
                if (!Hardware.SetScreenMode(r.Width, r.Height)) { error = "Diese Auflösung schafft die Grafikkarte nicht."; return; }
                Settings.Width = r.Width;
                Settings.Height = r.Height;
            }
            else if (action >= PickWallpaper && action < PickWallpaper + Backgrounds.Length)
                Settings.Background = Backgrounds[action - PickWallpaper];
            else if (action == ToggleSeconds) Settings.ShowSeconds = !Settings.ShowSeconds;
            else if (action == ToggleCursor) Settings.LargeCursor = !Settings.LargeCursor;
            else if (action >= PickSaver && action < PickSaver + Settings.SaverChoices.Length)
                Settings.SaverMinutes = Settings.SaverChoices[action - PickSaver];
            else if (action == PickGerman || action == PickUs)
            {
                Settings.GermanKeyboard = action == PickGerman;
                Settings.ApplyKeyboard();
            }
            else return;
            if (Settings.Save(OS.Users.Current)) return;
            if (Vfs.Available) error = "Die Einstellungen ließen sich nicht speichern.";
            else note = "Ohne Festplatte gelten die Einstellungen nur bis zur Abmeldung.";
        }

        /// <summary>Für den Selbsttest: Mitte der Klickfläche einer Aktion beim letzten Zeichnen, oder null.</summary>
        internal int[] CenterOf(int action)
        {
            for (int i = 0; i < hot.Count; i++)
                if (hot[i].Action == action) return new[] { X + hot[i].X + hot[i].W / 2, Y + T.Size.TitleBar + hot[i].Y + hot[i].H / 2 };
            return null;
        }

        /// <summary>Für den Selbsttest: Fehlermeldung und Hinweis unter dem Inhalt der Seite.</summary>
        internal string Error { get { return error; } }
        internal string Note { get { return note; } }

        /// <summary>Für den Selbsttest: die angebotenen Auflösungen.</summary>
        internal List<Resolution> Modes { get { return modes; } }

        private void AddHot(int x, int y, int w, int h, int action)
        {
            hot.Add(new Hot { X = x - originX, Y = y - originY, W = w, H = h, Action = action });
        }

        protected override void DrawContent(Surface s, int x, int y, int w, int h)
        {
            // Fenster überleben die Abmeldung, die Meldung des Vorgängers nicht.
            if (owner != OS.Users.Current) { owner = OS.Users.Current; error = note = ""; }
            hot.Clear();
            originX = x;
            originY = y;
            DrawSidebar(s, x, y, h);

            int left = x + T.Size.Sidebar + T.Space.XL, inner = w - T.Size.Sidebar - 2 * T.Space.XL;
            int ty = y + T.Space.XL;
            s.DrawText(Fonts.Display, Pages[page], left, ty, T.Color.TextPrimary);
            ty += Fonts.Display.LineHeight + T.Space.L;

            if (page == Display) ty = DrawDisplay(s, left, ty, inner);
            else if (page == Appearance)
            {
                Group(s, left, ty, inner, 3);
                Label(s, "Akzentfarbe", left, ty);
                DrawAccents(s, left + inner - T.Space.L, ty + RowHeight / 2);
                Label(s, "Sekunden in der Menüleiste", left, ty + RowHeight);
                Toggle(s, left + inner - T.Space.L - T.Size.ToggleWidth, ty + RowHeight, Settings.ShowSeconds, ToggleSeconds);
                Label(s, "Bildschirmschoner", left, ty + 2 * RowHeight);
                DrawSaverOptions(s, left + inner - T.Space.L, ty + 2 * RowHeight);
                ty += RowHeight;
            }
            else if (page == Input)
            {
                Group(s, left, ty, inner, 2);
                Label(s, "Tastaturbelegung", left, ty);
                Segments(s, left + inner - T.Space.L - 2 * SegmentWidth, ty, "Deutsch", "US", Settings.GermanKeyboard);
                Label(s, "Großer Mauszeiger", left, ty + RowHeight);
                Toggle(s, left + inner - T.Space.L - T.Size.ToggleWidth, ty + RowHeight, Settings.LargeCursor, ToggleCursor);
            }
            else ty = DrawBackgrounds(s, left, ty);
            // Meldung unter dem Inhalt der Seite, nie darüber: Fehler rot, Hinweise gelb.
            if (page == Appearance || page == Input) ty += 2 * RowHeight + T.Space.M;
            if (error != "") s.DrawText(Fonts.Body, error, left, ty, T.Color.Danger);
            else if (note != "") s.DrawText(Fonts.Body, note, left, ty, T.Color.Warning);
        }

        private void DrawSidebar(Surface s, int x, int y, int h)
        {
            // Unten links rund wie das Fenster, rechts gerade. Der obere Teil liegt außerhalb des Ausschnitts.
            int r = T.Radius.M, bar = T.Size.Sidebar;
            s.FillRoundRect(x, y - r, bar, h + r, r, T.Color.TitleBar);
            s.FillRect(x + bar - r, y, r, h, T.Color.TitleBar);
            s.FillRect(x + bar, y, 1, h, T.Color.Separator);

            int rowX = x + T.Space.S, rowW = bar - 2 * T.Space.S, ty = y + T.Space.S;
            for (int i = 0; i < Pages.Length; i++)
            {
                bool selected = i == page;
                if (selected) s.FillRoundRect(rowX, ty, rowW, T.Size.Field, T.Radius.S, T.Color.Accent);
                int icon = T.Size.Swatch;
                s.FillRoundRect(rowX + T.Space.S, ty + (T.Size.Field - icon) / 2, icon, icon, T.Radius.S, PageColors[i]);
                s.StrokeRoundRect(rowX + T.Space.S, ty + (T.Size.Field - icon) / 2, icon, icon, T.Radius.S, T.Color.Border);
                s.DrawText(Fonts.Body, Pages[i], rowX + 2 * T.Space.S + icon, ty + (T.Size.Field - Fonts.Body.LineHeight) / 2,
                    selected ? T.Color.TextOnAccent : T.Color.TextPrimary);
                AddHot(rowX, ty, rowW, T.Size.Field, i);
                ty += T.Size.Field + T.Space.XS;
            }
        }

        // Gibt zurück, wo der Inhalt endet.
        private int DrawDisplay(Surface s, int left, int ty, int inner)
        {
            s.DrawText(Fonts.Caption, "AUFLÖSUNG", left, ty, T.Color.TextSecondary);
            ty += Fonts.Caption.LineHeight + T.Space.S;

            // Nicht die Zeichenfläche fragen: Beim Öffnen zeichnet die Animation das Fenster in ein Standbild seiner Größe.
            Resolution screen = Hardware.ScreenSize();
            int chipW = (inner - (ModeColumns - 1) * T.Space.S) / ModeColumns;
            for (int i = 0; i < modes.Count; i++)
            {
                Resolution r = modes[i];
                int cx = left + i % ModeColumns * (chipW + T.Space.S), cy = ty + i / ModeColumns * (T.Size.Field + T.Space.S);
                bool current = r.Width == screen.Width && r.Height == screen.Height;
                string label = r.Width + " × " + r.Height;
                int textY = cy + (T.Size.Field - Fonts.Body.LineHeight) / 2;
                if (current)
                {
                    s.FillRoundRect(cx, cy, chipW, T.Size.Field, T.Radius.S, T.Color.Accent);
                    s.DrawTextCentered(Fonts.Strong, label, cx + chipW / 2, textY, T.Color.TextOnAccent);
                }
                else
                {
                    s.FillRoundRect(cx, cy, chipW, T.Size.Field, T.Radius.S, T.Color.Grouped);
                    s.StrokeRoundRect(cx, cy, chipW, T.Size.Field, T.Radius.S, T.Color.Border);
                    s.DrawTextCentered(Fonts.Body, label, cx + chipW / 2, textY, T.Color.TextPrimary);
                    AddHot(cx, cy, chipW, T.Size.Field, PickMode + i);
                }
            }
            ty += (modes.Count + ModeColumns - 1) / ModeColumns * (T.Size.Field + T.Space.S) + T.Space.S;

            s.DrawText(Fonts.Body, "Grafik: " + Hardware.ScreenName(), left, ty, T.Color.TextSecondary);
            ty += Fonts.Body.LineHeight + T.Space.XS;
            if (modes.Count <= 1)
            {
                s.DrawText(Fonts.Body, "Diese Grafikkarte kann die Auflösung nicht umschalten.", left, ty, T.Color.TextSecondary);
                ty += Fonts.Body.LineHeight;
                s.DrawText(Fonts.Body, "Dazu VibanOS mit -vga vmware starten (siehe README).", left, ty, T.Color.TextSecondary);
                ty += Fonts.Body.LineHeight + T.Space.XS;
            }
            return ty;
        }

        private int DrawBackgrounds(Surface s, int left, int top)
        {
            int thumbW = T.Size.WallpaperThumbWidth, thumbH = T.Size.WallpaperThumbHeight;
            int width = thumbW + 2 * T.Space.S;
            int height = thumbH + T.Space.S + T.Size.Row;
            for (int i = 0; i < Backgrounds.Length; i++)
            {
                WallpaperStyle style = Backgrounds[i];
                if (previews[i] == null || previews[i].Scale != s.Scale)
                {
                    previews[i] = new Surface(thumbW, thumbH, s.Scale);
                    Wallpaper.Render(previews[i], style);
                }
                int x = left + i * (width + T.Space.S);
                bool selected = Settings.Background == style;
                s.FillRoundRect(x, top, width, height, T.Radius.M, selected ? T.Color.Accent : T.Color.Grouped);
                s.StrokeRoundRect(x, top, width, height, T.Radius.M, T.Color.Border);
                s.DrawScaled(previews[i], x + T.Space.S, top + T.Space.S, thumbW, thumbH, T.Radius.S, byte.MaxValue);
                int labelY = top + T.Space.S + thumbH + (T.Size.Row - Fonts.Body.LineHeight) / 2;
                s.DrawTextCentered(selected ? Fonts.Strong : Fonts.Body, style.ToString(), x + width / 2, labelY,
                    selected ? T.Color.TextOnAccent : T.Color.TextPrimary);
                AddHot(x, top, width, height, PickWallpaper + i);
            }
            return top + height + T.Space.M;
        }

        private void DrawAccents(Surface s, int right, int centerY)
        {
            int d = T.Size.Swatch, step = d + T.Space.S;
            int x0 = right - Accents.Length * step + T.Space.S;
            for (int i = 0; i < Accents.Length; i++)
            {
                int cx = x0 + i * step + d / 2;
                if (Accents[i] == T.Color.Accent)
                {
                    int ring = d + T.Space.S;
                    s.StrokeRoundRect(cx - ring / 2, centerY - ring / 2, ring, ring, ring / 2, T.Color.TextPrimary);
                }
                s.FillCircle(cx, centerY, d, Accents[i]);
                AddHot(cx - step / 2, centerY - step / 2, step, step, PickAccent + i);
            }
        }

        private void DrawSaverOptions(Surface s, int right, int rowY)
        {
            int width = T.Size.SaverOptionWidth, height = T.Size.ToggleHeight;
            int x = right - Settings.SaverChoices.Length * width, y = rowY + (RowHeight - height) / 2;
            s.FillRoundRect(x, y, right - x, height, T.Radius.S, T.Color.Sunken);
            for (int i = 0; i < Settings.SaverChoices.Length; i++)
            {
                int minutes = Settings.SaverChoices[i];
                bool selected = minutes == Settings.SaverMinutes;
                string text = minutes == 0 ? "Aus" : minutes + " min";
                if (selected) s.FillRoundRect(x, y, width, height, T.Radius.S, T.Color.Raised);
                s.DrawTextCentered(selected ? Fonts.Strong : Fonts.Body, text, x + width / 2,
                    y + (height - Fonts.Body.LineHeight) / 2, selected ? T.Color.TextPrimary : T.Color.TextSecondary);
                AddHot(x, y, width, height, PickSaver + i);
                x += width;
            }
        }

        private static void Group(Surface s, int x, int y, int w, int rows)
        {
            s.FillRoundRect(x, y, w, rows * RowHeight, T.Radius.M, T.Color.Grouped);
            s.StrokeRoundRect(x, y, w, rows * RowHeight, T.Radius.M, T.Color.Border);
            for (int i = 1; i < rows; i++) s.FillRect(x + T.Space.L, y + i * RowHeight, w - 2 * T.Space.L, 1, T.Color.Separator);
        }

        private static void Label(Surface s, string text, int left, int rowY)
        {
            s.DrawText(Fonts.Body, text, left + T.Space.L, rowY + (RowHeight - Fonts.Body.LineHeight) / 2, T.Color.TextPrimary);
        }

        private void Toggle(Surface s, int x, int rowY, bool on, int action)
        {
            int w = T.Size.ToggleWidth, h = T.Size.ToggleHeight, y = rowY + (RowHeight - h) / 2, knob = h - T.Space.XS;
            s.FillRoundRect(x, y, w, h, h / 2, on ? T.Color.Accent : T.Color.Track);
            s.FillCircle(on ? x + w - h / 2 : x + h / 2, y + h / 2, knob, T.Color.TextOnAccent);
            AddHot(x, y, w, h, action);
        }

        // Zwei Felder nebeneinander, das gewählte ist erhöht. Links steht für PickGerman, rechts für PickUs.
        private void Segments(Surface s, int x, int rowY, string a, string b, bool first)
        {
            int h = T.Size.ToggleHeight, y = rowY + (RowHeight - h) / 2, textY = y + (h - Fonts.Body.LineHeight) / 2;
            s.FillRoundRect(x, y, 2 * SegmentWidth, h, T.Radius.S, T.Color.Sunken);
            s.FillRoundRect(first ? x : x + SegmentWidth, y, SegmentWidth, h, T.Radius.S, T.Color.Raised);
            s.DrawTextCentered(first ? Fonts.Strong : Fonts.Body, a, x + SegmentWidth / 2, textY, first ? T.Color.TextPrimary : T.Color.TextSecondary);
            s.DrawTextCentered(first ? Fonts.Body : Fonts.Strong, b, x + SegmentWidth * 3 / 2, textY, first ? T.Color.TextSecondary : T.Color.TextPrimary);
            AddHot(x, y, SegmentWidth, h, PickGerman);
            AddHot(x + SegmentWidth, y, SegmentWidth, h, PickUs);
        }
    }
}
