using System;
using System.Collections.Generic;
using System.IO;
using VibanOS.Cli;
using VibanOS.Core;
using VibanOS.FileSystem;
using VibanOS.Graphics;
using VibanOS.Users;
using T = VibanOS.Design.Tokens;

namespace VibanOS.Gui
{
    /// <summary>Was ein Treffer der Suche ist.</summary>
    internal enum HitKind { Result, App, File, Command }

    /// <summary>Ein Treffer. Value: Ergebnis, Pfad oder Befehlszeile. Icon: Nummer der App.</summary>
    internal class Hit
    {
        public HitKind Kind;
        public string Title = "", Detail = "", Value = "";
        public int Icon;
    }

    /// <summary>
    /// Die Suche wie Spotlight (VIB-33): ein Feld über dem abgedunkelten Schreibtisch. Sie findet Apps, Dateien im
    /// Home-Ordner und Befehle und rechnet. Desktop reicht Tasten und Klicks herein, solange sie offen ist.
    /// </summary>
    public class Spotlight
    {
        private const int MaxHits = 8;
        private const int MaxQuery = 100;

        // So viele Dateien und Ordner nimmt der Index höchstens auf, damit er den Speicher nicht füllt.
        private const int MaxEntries = 2000;

        private readonly Desktop desktop;
        private User user;           // für ihn ist die Suche offen, null: zu
        private string query = "", message = "";
        private int selected;
        private long typedAt;        // letzte Taste, ab da blinkt die Einfügemarke
        private bool caretOn;
        private readonly List<Hit> hits = new List<Hit>();

        // Dateien im Home-Ordner, beim Öffnen einmal gelesen: je Bild ein Ordner, folders sind die noch offenen.
        private readonly List<string> files = new List<string>();
        private readonly List<string> folders = new List<string>();
        private int listed;

        public Spotlight(Desktop desktop) { this.desktop = desktop; }

        public bool IsOpen { get { return user != null; } }

        /// <summary>Für den Selbsttest.</summary>
        internal List<Hit> Hits { get { return hits; } }
        internal string Query { get { return query; } }
        internal string Message { get { return message; } }
        internal int Selected { get { return selected; } }
        internal bool Indexing { get { return IsOpen && listed < folders.Count; } }

        public void Open()
        {
            user = OS.Users.Current;
            files.Clear();
            folders.Clear();
            listed = 0;
            if (Vfs.Available) folders.Add(user.HomeDirectory);
            SetQuery("");
            OS.Changed = true;
        }

        public void Close()
        {
            user = null;
            hits.Clear();
            files.Clear();
            folders.Clear();
            OS.Changed = true;
        }

        /// <summary>Einmal je Bild: liest den nächsten Ordner und lässt die Marke blinken. true: Es muss neu gezeichnet werden.</summary>
        internal bool Tick(long ms)
        {
            if (!IsOpen) return false;
            // Der Nutzer hat gewechselt (ein Skript mit su): Die Dateien seines Vorgängers gehen ihn nichts an.
            if (user != OS.Users.Current) { Close(); return true; }
            bool changed = false;
            if (Indexing)
            {
                ReadFolder(folders[listed++]);
                if (query != "")
                {
                    // Neue Treffer dürfen die Auswahl nicht unter dem Finger wegschieben.
                    Hit keep = selected > 0 && selected < hits.Count ? hits[selected] : null;
                    Search();
                    for (int i = 0; keep != null && i < hits.Count; i++)
                        if (hits[i].Kind == keep.Kind && hits[i].Value == keep.Value && hits[i].Icon == keep.Icon) selected = i;
                    changed = true;
                }
            }
            long t = ms - typedAt;
            bool on = t < 0 || t / T.Motion.Blink % 2 == 0;
            if (on != caretOn) { caretOn = on; changed = true; }
            return changed;
        }

        // Nur was der Nutzer sehen darf, kommt in den Index. Ein Ordner ohne Leserecht wird gar nicht erst gelesen.
        private void ReadFolder(string folder)
        {
            if (!Vfs.CanAccess(user, folder, Access.Read)) return;
            try
            {
                string[] names = Directory.GetFiles(folder);
                for (int i = 0; i < names.Length && files.Count + folders.Count < MaxEntries; i++)
                {
                    string path = Vfs.Combine(folder, Vfs.NameOf(names[i]));
                    if (Vfs.CanAccess(user, path, Access.Read)) files.Add(path);
                }
                names = Directory.GetDirectories(folder);
                for (int i = 0; i < names.Length && files.Count + folders.Count < MaxEntries; i++)
                    folders.Add(Vfs.Combine(folder, Vfs.NameOf(names[i])));
            }
            catch (Exception) { } // inzwischen gelöscht oder nicht lesbar: Seine Dateien fehlen dann in der Suche
        }

        // ---- Eingabe ----

        internal void OnKey(Key key, char c)
        {
            typedAt = desktop.Clock();
            caretOn = true;
            if (key == Key.Escape) Close();
            else if (key == Key.Up) { if (selected > 0) selected--; }
            else if (key == Key.Down) { if (selected < hits.Count - 1) selected++; }
            else if (key == Key.Enter) Launch(selected);
            else if (key == Key.Backspace) { if (query != "") SetQuery(query.Substring(0, query.Length - 1)); }
            else if (key == Key.None && c >= ' ' && c <= 255 && query.Length < MaxQuery) SetQuery(query + c);
        }

        /// <summary>Ein Klick: auf einen Treffer öffnet ihn, neben die Tafel schließt die Suche.</summary>
        internal void OnClick(int px, int py)
        {
            if (px < X || px >= X + Width || py < Y || py >= Y + Height) { Close(); return; }
            int row = py - RowY(0);
            if (row >= 0 && row / T.Size.Field < hits.Count) Launch(row / T.Size.Field);
        }

        private void SetQuery(string text)
        {
            query = text;
            message = "";
            typedAt = desktop.Clock();
            caretOn = true;
            Search();
        }

        private void Launch(int index)
        {
            if (index < 0 || index >= hits.Count) return;
            Hit hit = hits[index];
            if (hit.Kind == HitKind.Result) { SetQuery(hit.Value); return; } // weiterrechnen
            if (hit.Kind == HitKind.App)
            {
                Close();
                desktop.Open(hit.Icon);
            }
            else if (hit.Kind == HitKind.File)
            {
                // Inzwischen gelöscht: Der Editor finge sonst still eine neue, leere Datei an. Die Rechte prüft er selbst.
                if (!File.Exists(hit.Value)) { message = "Datei nicht gefunden: " + hit.Title; return; }
                Close();
                EditorWindow.Request(hit.Value);
            }
            else if (hit.Value != query.Trim())
            {
                // Erst ein Anfang des Namens: ergänzen statt ausführen. Sonst schaltete "shu" und Eingabe den Rechner aus.
                SetQuery(hit.Value);
            }
            else if (OS.Shell.Asking || OS.Shell.Busy)
            {
                // Die Zeile ginge sonst als Antwort an eine Rückfrage, etwa nach dem Passwort.
                message = "Das Terminal ist beschäftigt, der Befehl geht gerade nicht.";
            }
            else
            {
                string line = hit.Value;
                Close();
                desktop.Open(Icons.Terminal);
                desktop.Active.OnKey(Key.None, '\0'); // zurück zur Eingabezeile, falls nach oben geblättert war
                OS.Shell.Submit(line);
            }
        }

        // ---- Treffer ----

        private static bool Starts(string text, string wanted) { return Text.HasPrefix(text.ToLowerInvariant(), wanted); }
        private static bool Has(string text, string wanted) { return text.ToLowerInvariant().IndexOf(wanted, StringComparison.Ordinal) >= 0; }

        // Das Wahrscheinlichste zuerst: Rechnung, App am Anfang ihres Namens, genau getippter Befehl, Datei am Anfang ihres
        // Namens, dann alles, was die Eingabe irgendwo enthält, zuletzt Befehle, die so anfangen.
        private void Search()
        {
            hits.Clear();
            selected = 0;
            string line = query.Trim(), wanted = line.ToLowerInvariant();
            if (wanted == "") return;

            string result = Calculator.Evaluate(line);
            if (result != null) Add(new Hit { Kind = HitKind.Result, Title = result, Value = result, Detail = line });
            AddApps(wanted, true);
            int space = line.IndexOf(' ');
            Command exact = OS.Shell.Find(space < 0 ? line : line.Substring(0, space));
            if (exact != null) Add(new Hit { Kind = HitKind.Command, Title = line, Value = line, Detail = exact.Description });
            AddFiles(wanted, true);
            AddApps(wanted, false);
            AddFiles(wanted, false);
            for (int i = 0; i < OS.Shell.Commands.Count; i++)
            {
                Command c = OS.Shell.Commands[i];
                if (c != exact && Starts(c.Name, wanted)) Add(new Hit { Kind = HitKind.Command, Title = c.Name, Value = c.Name, Detail = c.Description });
            }
        }

        private void Add(Hit hit) { if (hits.Count < MaxHits) hits.Add(hit); }

        // start: die am Anfang passen, sonst die übrigen, in denen die Eingabe weiter hinten steht.
        private void AddApps(string wanted, bool start)
        {
            for (int i = 0; i < Icons.Count; i++)
            {
                string title = Icons.Title(i);
                bool starts = Starts(title, wanted) || Starts(Icons.Name(i), wanted);
                if (start ? starts : !starts && Has(title, wanted)) Add(new Hit { Kind = HitKind.App, Title = title, Icon = i });
            }
        }

        private void AddFiles(string wanted, bool start)
        {
            for (int i = 0; i < files.Count && hits.Count < MaxHits; i++)
            {
                string name = Vfs.NameOf(files[i]);
                bool starts = Starts(name, wanted);
                if (start ? starts : !starts && Has(name, wanted))
                    Add(new Hit { Kind = HitKind.File, Title = name, Value = files[i], Detail = files[i].Substring(0, files[i].Length - name.Length - 1) });
            }
        }

        // ---- Zeichnen ----

        private int Width { get { return Math.Min(T.Size.Spotlight, desktop.Width - 2 * T.Space.XXL); } }
        private int X { get { return (desktop.Width - Width) / 2; } }

        // Mittig für die volle Liste. Die Oberkante bleibt stehen, die Tafel wächst mit den Treffern nach unten.
        private int Y { get { return (desktop.Height - HeightFor(MaxHits)) / 2; } }
        private int Height { get { return HeightFor(hits.Count > 0 ? hits.Count + (message != "" ? 1 : 0) : query.Trim() != "" ? 1 : 0); } }

        private static int HeightFor(int rows) { return T.Size.SearchField + (rows > 0 ? rows * T.Size.Field + 2 * T.Space.S : 0); }
        private int RowY(int row) { return Y + T.Size.SearchField + T.Space.S + row * T.Size.Field; }

        /// <summary>Mitte eines Treffers, für den Selbsttest.</summary>
        internal int[] CenterOf(int row) { return new[] { X + Width / 2, RowY(row) + T.Size.Field / 2 }; }

        internal void Draw(Surface s)
        {
            if (!IsOpen) return;
            s.FillRect(0, 0, s.Width, s.Height, T.Color.Scrim);
            s.Shadow(X, Y, Width, Height, T.Radius.M, T.Shadow.WindowBlur, T.Shadow.WindowOffset, T.Shadow.WindowAlpha, T.Color.Shadow);
            s.FillRoundRect(X, Y, Width, Height, T.Radius.M, T.Color.TitleBar);
            s.StrokeRoundRect(X, Y, Width, Height, T.Radius.M, T.Color.Border);
            DrawField(s);
            if (Height == T.Size.SearchField) return;
            s.FillRect(X + 1, Y + T.Size.SearchField - 1, Width - 2, 1, T.Color.Separator);
            for (int i = 0; i < hits.Count; i++) DrawHit(s, i);
            int textY = RowY(hits.Count) + (T.Size.Field - Fonts.Body.LineHeight) / 2, room = Width - 2 * T.Space.L;
            if (message != "") s.DrawText(Fonts.Body, ActivityWindow.Fit(Fonts.Body, message, room), X + T.Space.L, textY, T.Color.Danger);
            else if (hits.Count == 0) s.DrawText(Fonts.Body, "Keine Treffer", X + T.Space.L, textY, T.Color.TextTertiary);
        }

        private void DrawField(Surface s)
        {
            // Lupe: ein Ring, der Griff ist eine Reihe kleiner Kreise wie bei den Gabeln der App Philosophen.
            int size = T.Size.Swatch, left = X + T.Space.L, top = Y + (T.Size.SearchField - size) / 2, ring = size * 7 / 10;
            uint gray = Surface.Mix(T.Color.TitleBar, T.Color.TextPrimary, 160); // deckend, die Kreise überlappen sich
            for (int i = ring * 7 / 8; i < size - T.Size.Caret; i++) s.FillCircle(left + i, top + i, T.Size.Caret + 1, gray);
            s.FillCircle(left + ring / 2, top + ring / 2, ring, gray);
            s.FillCircle(left + ring / 2, top + ring / 2, ring - 2 * T.Size.Caret, T.Color.TitleBar);

            Font font = Fonts.Display;
            int x = left + size + T.Space.M, y = Y + (T.Size.SearchField - font.LineHeight) / 2, room = X + Width - T.Space.L - x - T.Size.Caret;
            string shown = query;
            while (font.Measure(shown) > room) shown = shown.Substring(1); // beim Tippen zählt das Ende
            int end = query == "" ? x : s.DrawText(font, shown, x, y, T.Color.TextPrimary);
            if (query == "") s.DrawText(font, "Suchen", x + T.Space.XS, y, T.Color.TextSecondary);
            if (caretOn) s.FillRect(end, y, T.Size.Caret, font.LineHeight, T.Color.Accent);
        }

        private void DrawHit(Surface s, int index)
        {
            Hit hit = hits[index];
            bool active = index == selected;
            int x = X + T.Space.S, y = RowY(index), w = Width - 2 * T.Space.S, size = T.Size.Swatch;
            if (active) s.FillRoundRect(x, y, w, T.Size.Field, T.Radius.S, T.Color.Accent);
            uint first = active ? T.Color.TextOnAccent : T.Color.TextPrimary, second = active ? T.Color.TextOnAccent : T.Color.TextSecondary;

            int iconX = x + T.Space.S, iconY = y + (T.Size.Field - size) / 2;
            if (hit.Kind == HitKind.App) Icons.Draw(s, hit.Icon, iconX, iconY, size);
            else if (hit.Kind == HitKind.File) Icons.Document(s, iconX, iconY, size);
            else s.DrawTextCentered(Fonts.Mono, hit.Kind == HitKind.Result ? "=" : ">", iconX + size / 2, y + (T.Size.Field - Fonts.Mono.LineHeight) / 2, second);

            string kind = hit.Kind == HitKind.App ? "APP" : hit.Kind == HitKind.File ? "DATEI" : hit.Kind == HitKind.Command ? "BEFEHL" : "RECHNER";
            int right = x + w - T.Space.S - Fonts.Caption.Measure(kind);
            s.DrawText(Fonts.Caption, kind, right, y + (T.Size.Field - Fonts.Caption.LineHeight) / 2, second);

            int textX = iconX + size + T.Space.M, textY = y + (T.Size.Field - Fonts.Body.LineHeight) / 2;
            int end = s.DrawText(Fonts.Strong, ActivityWindow.Fit(Fonts.Strong, hit.Title, right - T.Space.M - textX), textX, textY, first) + T.Space.M;
            if (hit.Detail != "" && right - T.Space.M - end > T.Space.XXL)
                s.DrawText(Fonts.Body, ActivityWindow.Fit(Fonts.Body, hit.Detail, right - T.Space.M - end), end, textY, second);
        }
    }
}
