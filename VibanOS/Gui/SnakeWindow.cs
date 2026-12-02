using System;
using System.Collections.Generic;
using VibanOS.Core;
using VibanOS.Games;
using VibanOS.Graphics;
using VibanOS.Processes;
using VibanOS.Users;
using T = VibanOS.Design.Tokens;

namespace VibanOS.Gui
{
    /// <summary>
    /// Die App Schlange (VIB-35): links das Spielfeld, rechts Punkte, Länge, Bestenliste und der Knopf. Die Regeln und der
    /// Prozess stehen in Games/SnakeGame.cs. Liegt das Fenster nicht mehr vorn, macht das Spiel Pause.
    /// </summary>
    public class SnakeWindow : Window
    {
        private const int Cell = 20;        // ein Feld in der Startgröße, im größeren Fenster wächst es mit
        private const int SideWidth = 200;

        /// <summary>Name des Knopfs für Target und die Vorführung.</summary>
        public const string StartButton = "start";

        private readonly SnakeGame game = new SnakeGame();
        private User user;
        private List<Score> scores;
        private int place = -1;      // Platz des letzten Spiels in der Bestenliste
        private bool recorded;       // das beendete Spiel ist schon eingetragen
        private bool unsaved;        // die Bestenliste ließ sich nicht schreiben
        private int version = -1;    // zuletzt gezeichneter Stand des Spiels

        public SnakeWindow()
        {
            Title = "Schlange";
            Width = MinWidth;
            Height = MinHeight;
            user = OS.Users.Current;
            scores = HighScores.Load(user);
        }

        /// <summary>Spiel und Bestenliste, für den Selbsttest.</summary>
        public SnakeGame Game { get { return game; } }
        public List<Score> Scores { get { return scores; } }

        public override bool CanZoom { get { return true; } }
        public override int MinWidth { get { return 3 * T.Space.L + SnakeGame.Columns * Cell + SideWidth; } }
        public override int MinHeight { get { return T.Size.TitleBar + 2 * T.Space.L + SnakeGame.Rows * Cell; } }

        public override Process CreateProcess(string name) { return game; }

        public override void Deactivated() { game.Pause(); }

        public override bool Tick(long ms)
        {
            // Fenster bleiben bei einer Abmeldung offen: Der Nächste spielt sein eigenes Spiel mit seiner Bestenliste.
            if (OS.Users.Current != user)
            {
                user = OS.Users.Current;
                scores = HighScores.Load(user);
                place = -1;
                unsaved = false;
                game.Reset();
            }
            if (game.Phase != GameState.Over) recorded = false;
            else if (!recorded)
            {
                recorded = true;
                place = HighScores.Add(scores, game.Points, HighScores.Today());
                if (place >= 0) unsaved = !HighScores.Save(user, scores);
            }
            bool changed = game.Version != version;
            version = game.Version;
            return changed;
        }

        // ---- Eingabe ----

        public override void OnKey(Key key, char c)
        {
            int direction = key == Key.Up ? SnakeGame.Up : key == Key.Right ? SnakeGame.Right
                : key == Key.Down ? SnakeGame.Down : key == Key.Left ? SnakeGame.Left : -1;
            if (direction >= 0)
            {
                // Eine Pfeiltaste startet auch. Nach dem Ende nicht: Da tippt man oft noch weiter und sähe das Ergebnis nie.
                if (game.Phase == GameState.Over) return;
                game.Turn(direction);
                Start();
            }
            else if (key == Key.Escape) game.Pause();
            else if (key == Key.Enter || c == ' ') Toggle();
        }

        public override void OnClick(int px, int py)
        {
            int x, y, w, h;
            ButtonRect(out x, out y, out w, out h);
            if (px >= x && py >= y && px < x + w && py < y + h) Toggle();
        }

        private void Toggle()
        {
            if (game.Phase == GameState.Running) game.Pause();
            else Start();
        }

        private void Start()
        {
            if (Process == null) return; // beim Öffnen war kein Prozess frei
            if (game.Phase == GameState.Over) place = -1;
            game.Play();
        }

        private void ButtonRect(out int x, out int y, out int w, out int h)
        {
            w = SideWidth;
            h = T.Size.Field;
            x = X + Width - T.Space.L - w;
            y = Y + Height - T.Space.L - h;
        }

        public override bool Target(string name, out int x, out int y)
        {
            int w, h;
            ButtonRect(out x, out y, out w, out h);
            x += w / 2;
            y += h / 2;
            return name == StartButton;
        }

        // ---- Zeichnen ----

        protected override void DrawContent(Surface s, int x, int y, int w, int h)
        {
            // Das Feld füllt die Fläche links, so groß es mit quadratischen Kästchen geht.
            int areaW = w - 3 * T.Space.L - SideWidth, areaH = h - 2 * T.Space.L;
            int cell = Math.Max(1, Math.Min(areaW / SnakeGame.Columns, areaH / SnakeGame.Rows));
            int bw = cell * SnakeGame.Columns, bh = cell * SnakeGame.Rows;
            DrawBoard(s, x + T.Space.L + (areaW - bw) / 2, y + T.Space.L + (areaH - bh) / 2, bw, bh, cell);
            DrawSide(s, x + w - T.Space.L - SideWidth, y + T.Space.L);
        }

        private void DrawBoard(Surface s, int x, int y, int w, int h, int cell)
        {
            s.FillRoundRect(x, y, w, h, T.Radius.S, T.Color.Sunken);
            if (game.Page >= 0)
                Icons.Document(s, x + game.Page % SnakeGame.Columns * cell + cell / 8, y + game.Page / SnakeGame.Columns * cell + cell / 8, cell * 3 / 4);
            if (game.Free >= 0)
            {
                // Der Punkt schrumpft auf die Hälfte, bis das free verschwindet.
                int size = cell / 2 + cell / 2 * game.FreeLeft / SnakeGame.FreeMoves;
                DrawFree(s, x + game.Free % SnakeGame.Columns * cell + cell / 2, y + game.Free / SnakeGame.Columns * cell + cell / 2, size);
            }

            uint head = game.Phase == GameState.Over ? T.Color.Danger : T.Color.Accent;
            uint body = Surface.Mix(head, T.Color.Sunken, 80);
            for (int i = game.Body.Count - 1; i >= 0; i--)
            {
                int cx = x + game.Body[i] % SnakeGame.Columns * cell, cy = y + game.Body[i] / SnakeGame.Columns * cell;
                s.FillRoundRect(cx + 1, cy + 1, cell - 2, cell - 2, cell / 4, i == 0 ? head : body);
                if (i == 0) DrawEyes(s, cx + cell / 2, cy + cell / 2, cell);
            }

            if (game.Phase != GameState.Running)
            {
                string title = "Schlange", text = "Pfeiltasten steuern, Leertaste startet";
                if (Process == null) text = "Kein Prozess frei: Beende einen und öffne das Spiel neu";
                else if (game.Phase == GameState.Paused) { title = "Pause"; text = "Leertaste oder eine Pfeiltaste: weiter"; }
                else if (game.Phase == GameState.Over) { title = game.Points + " Punkte"; text = game.Reason; }
                s.FillRoundRect(x, y, w, h, T.Radius.S, T.Color.Scrim);
                int ty = y + (h - Fonts.Display.LineHeight - T.Space.S - Fonts.Body.LineHeight) / 3;
                s.DrawTextCentered(Fonts.Display, title, x + w / 2, ty, T.Color.TextPrimary);
                s.DrawTextCentered(Fonts.Body, text, x + w / 2, ty + Fonts.Display.LineHeight + T.Space.S, T.Color.TextPrimary);
            }
            s.StrokeRoundRect(x, y, w, h, T.Radius.S, T.Color.Border);
        }

        // Zwei Augen quer zur Richtung, ein Stück nach vorn gerückt.
        private void DrawEyes(Surface s, int mx, int my, int cell)
        {
            int side = cell / 5, eye = cell / 6 + 1;
            bool vertical = game.Direction == SnakeGame.Up || game.Direction == SnakeGame.Down;
            int ahead = game.Direction == SnakeGame.Right || game.Direction == SnakeGame.Down ? side / 2 : -side / 2;
            if (vertical) my += ahead; else mx += ahead;
            int dx = vertical ? side : 0, dy = vertical ? 0 : side;
            s.FillCircle(mx - dx, my - dy, eye, T.Color.TextOnAccent);
            s.FillCircle(mx + dx, my + dy, eye, T.Color.TextOnAccent);
        }

        // Das free: ein grüner Punkt mit einem Minus, denn es macht die Schlange kürzer.
        private static void DrawFree(Surface s, int cx, int cy, int size)
        {
            s.FillCircle(cx, cy, size, T.Color.Success);
            s.FillRect(cx - size / 4, cy - 1, size / 2, 2, T.Color.TextOnAccent);
        }

        private void DrawSide(Surface s, int x, int y)
        {
            int tileW = (SideWidth - T.Space.S) / 2, tileH = 2 * T.Space.M + Fonts.Caption.LineHeight + Fonts.Display.LineHeight;
            DrawTile(s, x, y, tileW, tileH, "PUNKTE", game.Points);
            DrawTile(s, x + tileW + T.Space.S, y, tileW, tileH, "LÄNGE", game.Body.Count);
            y += tileH + T.Space.M;

            s.DrawText(Fonts.Caption, "BESTENLISTE", x, y + (T.Size.Row - Fonts.Caption.LineHeight) / 2, T.Color.TextSecondary);
            s.FillRect(x, y + T.Size.Row - 1, SideWidth, 1, T.Color.Separator);
            y += T.Size.Row;
            int ty = y + (T.Size.Row - Fonts.Body.LineHeight) / 2;
            if (scores.Count == 0) s.DrawText(Fonts.Body, "Noch kein Ergebnis", x, ty, T.Color.TextTertiary);
            for (int i = 0; i < scores.Count; i++)
            {
                // Das Ergebnis von eben steht hervorgehoben da.
                Font font = i == place ? Fonts.Strong : Fonts.Body;
                uint color = i == place ? T.Color.TextPrimary : T.Color.TextSecondary;
                string points = scores[i].Points.ToString();
                s.DrawText(font, (i + 1) + ".", x, ty + i * T.Size.Row, color);
                s.DrawText(font, scores[i].Date, x + T.Space.XL, ty + i * T.Size.Row, color);
                s.DrawText(font, points, x + SideWidth - font.Measure(points), ty + i * T.Size.Row, color);
            }

            int bx, by, bw, bh;
            ButtonRect(out bx, out by, out bw, out bh);
            // Über dem Knopf: was auf dem Feld liegt, oder dass die Liste nicht gespeichert ist.
            int ly = by - T.Space.M - 2 * Fonts.Body.LineHeight;
            if (unsaved) s.DrawText(Fonts.Body, "Liste nicht gespeichert", x, ly, T.Color.Danger);
            else
            {
                int icon = T.Space.M, middle = Fonts.Body.LineHeight / 2;
                Icons.Document(s, x, ly + middle - icon / 2, icon);
                s.DrawText(Fonts.Body, "Seite: +" + SnakeGame.PagePoints + ", länger", x + T.Space.XL, ly, T.Color.TextSecondary);
                DrawFree(s, x + icon / 2, ly + Fonts.Body.LineHeight + middle, icon);
                s.DrawText(Fonts.Body, "free: +" + SnakeGame.FreePoints + ", kürzer", x + T.Space.XL, ly + Fonts.Body.LineHeight, T.Color.TextSecondary);
            }

            // Der Knopf steht in der Akzentfarbe, solange er das Nächste ist, was man tut.
            bool running = game.Phase == GameState.Running, accent = !running && Process != null;
            string label = running ? "Pause" : game.Phase == GameState.Paused ? "Weiter" : game.Phase == GameState.Over ? "Neues Spiel" : "Spielen";
            s.FillRoundRect(bx, by, bw, bh, T.Radius.S, accent ? T.Color.Accent : T.Color.Raised);
            if (!accent) s.StrokeRoundRect(bx, by, bw, bh, T.Radius.S, T.Color.Border);
            s.DrawTextCentered(Fonts.Body, label, bx + bw / 2, by + (bh - Fonts.Body.LineHeight) / 2,
                Process == null ? T.Color.TextTertiary : accent ? T.Color.TextOnAccent : T.Color.TextPrimary);
        }

        private static void DrawTile(Surface s, int x, int y, int w, int h, string label, int value)
        {
            s.FillRoundRect(x, y, w, h, T.Radius.M, T.Color.Raised);
            s.DrawText(Fonts.Caption, label, x + T.Space.M, y + T.Space.M, T.Color.TextSecondary);
            s.DrawText(Fonts.Display, value.ToString(), x + T.Space.M, y + T.Space.M + Fonts.Caption.LineHeight, T.Color.TextPrimary);
        }
    }
}
