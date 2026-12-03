using System;
using System.Collections.Generic;
using System.IO;
using VibanOS.Core;
using VibanOS.FileSystem;
using VibanOS.Graphics;
using T = VibanOS.Design.Tokens;

namespace VibanOS.Gui
{
    /// <summary>
    /// Texteditor (VIB-29), wie TextEdit: oben der Name der Datei mit „Neu“ und „Sichern“, darunter der Text in Fonts.Mono,
    /// lange Zeilen umbrochen wie im Terminal, unten eine Statuszeile. Pfeiltasten, Pos1, Ende und Bild auf/ab bewegen die
    /// Einfügemarke, Strg+S sichert. Geöffnet wird eine Datei per Doppelklick in der App Dateien oder mit 'edit' im Terminal,
    /// beide melden sie über Request an, der Schreibtisch reicht sie in OpenPath weiter. Gelesen wird höchstens MaxBytes
    /// (Vfs.ReadStart), eine größere Datei zeigt der Editor nur an. Gesichert wird über Vfs.CanAccess wie bei 'write'.
    /// Ungesicherte Änderungen gehen nicht still verloren: Schließen, „Neu“ und eine andere Datei fragen vorher nach.
    /// </summary>
    public class EditorWindow : Window
    {
        // Klickflächen, wie in Dateien relativ zum Inhalt gemerkt.
        internal const int NewFile = 1, SaveFile = 2, NameField = 3, Discard = 4, Cancel = 5, ConfirmSave = 6, TextArea = 7;

        /// <summary>So viel einer Datei liest und fasst der Editor, wie ein Skript für 'sh'. Mehr füllte bald den Speicher.</summary>
        public const int MaxBytes = 64 * 1024;

        private const string Untitled = "Ohne Titel";

        // Was nach der Rückfrage zu ungesicherten Änderungen geschieht.
        private const int AfterClose = 1, AfterNew = 2, AfterOpen = 3;

        private struct Hot { public int X, Y, W, H, Action; }

        private readonly List<Hot> hot = new List<Hot>();
        private int originX, originY;

        private readonly List<string> lines = new List<string>();
        private string path;          // Datei auf der Platte, null: neu und noch ohne Namen
        private int row, col;         // Einfügemarke: Zeile und Zeichen in der Zeile, vor dem sie steht
        private int goal = -1;        // Spalte im Umbruch, die hoch und runter halten. -1: neu bestimmen
        private int top;              // erste sichtbare Bildschirmzeile (nach dem Umbruch)
        private int columns = 80, visibleRows = 1; // beim Zeichnen bestimmt
        private int textX, textY;     // linke obere Ecke des Texts beim letzten Zeichnen, für Klicks
        private int bytes;            // Größe des Texts in UTF-8, so wie er gesichert würde
        private bool dirty;           // seit dem Öffnen oder Sichern geändert
        private bool cut;             // nur der Anfang einer zu großen Datei ist geladen: nur lesen
        private bool locked;          // ohne Schreibrecht geöffnet: nur lesen
        private bool crlf;            // die Datei hatte Windows-Zeilenenden, beim Sichern bleiben sie
        private string message = "";
        private bool success;         // message meldet Erfolg (Gesichert) statt eines Fehlers
        private string naming;        // Sichern unter: Name im Feld der Leiste, sonst null
        private int nameCaret;
        private bool asking;          // Rückfrage zu ungesicherten Änderungen ist offen
        private int after;            // was danach geschieht (After*), 0: nichts
        private string afterPath;     // AfterOpen: diese Datei

        // Fenster überleben die Abmeldung, ihr Inhalt darf das nicht (wie in Dateien).
        private VibanOS.Users.User owner;

        private static string requested;

        public EditorWindow()
        {
            Title = "Texteditor";
            Width = 640;
            Height = T.Size.TitleBar + 400;
            owner = OS.Users.Current;
            Reset(null);
        }

        public override bool CanZoom { get { return true; } }

        /// <summary>
        /// Meldet eine Datei zum Öffnen an ('edit', Doppelklick in Dateien). Der Schreibtisch holt sie im nächsten Durchlauf ab,
        /// öffnet den Editor und reicht sie an OpenPath weiter. So muss die Shell den Schreibtisch nicht kennen.
        /// </summary>
        public static void Request(string file)
        {
            requested = file;
            OS.Changed = true;
        }

        internal static string TakeRequest()
        {
            string file = requested;
            requested = null;
            return file;
        }

        /// <summary>Für den Selbsttest.</summary>
        internal string FilePath { get { return path; } }
        internal List<string> Lines { get { return lines; } }
        internal int Row { get { return row; } }
        internal int Column { get { return col; } }
        internal int Top { get { return top; } }
        internal bool Dirty { get { return dirty; } }
        internal bool ReadOnly { get { return cut || locked; } }
        internal string Message { get { return message; } }
        internal bool Asking { get { return asking; } }
        internal bool Naming { get { return naming != null; } }
        internal int Bytes { get { return bytes; } }
        internal string Content { get { return string.Join("\n", lines); } }

        /// <summary>Text der Statuszeile ohne Meldung: wo die Marke steht und wie lang der Text ist.</summary>
        internal string Info
        {
            get
            {
                if (cut) return "Nur die ersten " + VibanOS.Core.Text.Bytes(MaxBytes) + ", zu groß zum Bearbeiten";
                string info = "Zeile " + (row + 1) + ", Spalte " + (col + 1) + " von " + lines.Count + (lines.Count == 1 ? " Zeile" : " Zeilen");
                return locked ? info + ", nur lesen" : info;
            }
        }

        private void Sync()
        {
            if (owner == OS.Users.Current) return;
            owner = OS.Users.Current;
            Reset(null);
            asking = false;
            after = 0;
        }

        // Leerer Text, der zu file gehört (null: ohne Namen).
        private void Reset(string file)
        {
            lines.Clear();
            lines.Add("");
            path = file;
            row = col = top = bytes = 0;
            goal = -1;
            dirty = cut = locked = crlf = false;
            naming = null;
            message = "";
        }

        /// <summary>Öffnet eine Datei. Sind Änderungen noch nicht gesichert, fragt der Editor vorher nach.</summary>
        public void OpenPath(string file)
        {
            Sync();
            if (dirty) { Ask(AfterOpen, file); return; }
            Load(file);
        }

        private void Load(string file)
        {
            message = "";
            success = false;
            naming = null;
            if (!Vfs.Available) { message = "Kein Dateisystem: Im Terminal einmal 'format' ausführen."; return; }
            if (!Vfs.CanAccess(OS.Users.Current, file, Access.Read)) { message = "Zugriff verweigert: " + file; return; }
            if (Directory.Exists(file)) { message = "Das ist ein Ordner: " + file; return; }
            // 'edit neu.txt': Die Datei entsteht erst beim Sichern, wie bei vi.
            if (!File.Exists(file)) { Reset(file); return; }
            string content;
            bool more;
            try { content = Vfs.ReadStart(file, MaxBytes, out more); }
            catch (Exception e) { message = "Datei lässt sich nicht lesen: " + e.Message; return; }
            Reset(file);
            crlf = content.IndexOf("\r\n") >= 0;
            if (crlf) content = content.Replace("\r\n", "\n");
            lines.Clear();
            lines.AddRange(content.Split('\n'));
            bytes = SizeOf(content) + (crlf ? lines.Count - 1 : 0);
            cut = more;
            locked = !Vfs.CanAccess(OS.Users.Current, file, Access.Modify);
        }

        // Bytes eines Zeichens in UTF-8, so wie File.WriteAllText es schreibt.
        private static int SizeOf(char c) { return c < 0x80 ? 1 : c < 0x800 ? 2 : 3; }

        private static int SizeOf(string s)
        {
            int n = 0;
            for (int i = 0; i < s.Length; i++) n += SizeOf(s[i]);
            return n;
        }

        private int NewlineSize { get { return crlf ? 2 : 1; } }

        // Darf der Text gerade geändert werden? Sonst steht der Grund in der Statuszeile.
        private bool Editable()
        {
            if (cut) message = "Die Datei ist zu groß zum Bearbeiten, gezeigt wird nur ihr Anfang.";
            else if (locked) message = "Nur lesen: Zum Ändern dieser Datei fehlt das Schreibrecht.";
            else return true;
            success = false;
            return false;
        }

        // Passt noch so viel hinein? Die Grenze gilt auch beim Tippen, nicht nur beim Öffnen.
        private bool Fits(int more)
        {
            if (bytes + more <= MaxBytes) return true;
            message = "Mehr als " + VibanOS.Core.Text.Bytes(MaxBytes) + " fasst der Editor nicht.";
            success = false;
            return false;
        }

        private void Insert(string s)
        {
            int size = SizeOf(s);
            if (!Editable() || !Fits(size)) return;
            lines[row] = lines[row].Insert(col, s);
            col += s.Length;
            bytes += size;
            dirty = true;
        }

        private void Break()
        {
            if (!Editable() || !Fits(NewlineSize)) return;
            string line = lines[row];
            lines[row] = line.Substring(0, col);
            lines.Insert(row + 1, line.Substring(col));
            row++;
            col = 0;
            bytes += NewlineSize;
            dirty = true;
        }

        // Löscht das Zeichen vor der Marke, am Zeilenanfang das Zeilenende davor.
        private void Backspace()
        {
            if (col == 0 && row == 0) return;
            if (!Editable()) return;
            if (col > 0)
            {
                bytes -= SizeOf(lines[row][col - 1]);
                lines[row] = lines[row].Remove(col - 1, 1);
                col--;
            }
            else
            {
                col = lines[row - 1].Length;
                lines[row - 1] += lines[row];
                lines.RemoveAt(row);
                row--;
                bytes -= NewlineSize;
            }
            dirty = true;
        }

        // Entf: löscht das Zeichen hinter der Marke, am Zeilenende das Zeilenende.
        private void DeleteForward()
        {
            if (col == lines[row].Length && row == lines.Count - 1) return;
            if (!Editable()) return;
            if (col < lines[row].Length)
            {
                bytes -= SizeOf(lines[row][col]);
                lines[row] = lines[row].Remove(col, 1);
            }
            else
            {
                lines[row] += lines[row + 1];
                lines.RemoveAt(row + 1);
                bytes -= NewlineSize;
            }
            dirty = true;
        }

        // So viele Bildschirmzeilen braucht eine Zeile im Umbruch, auch eine leere braucht eine.
        private int Rows(int line)
        {
            int n = lines[line].Length;
            return n == 0 ? 1 : (n + columns - 1) / columns;
        }

        // Bildschirmzeile innerhalb ihrer Zeile, in der die Marke vor Zeichen at steht. Am Ende einer Zeile, die die letzte
        // Bildschirmzeile genau füllt, bleibt sie hinter dem letzten Zeichen statt allein in einer leeren Zeile darunter.
        private int RowOf(int line, int at)
        {
            int r = at / columns, rows = Rows(line);
            return r >= rows ? rows - 1 : r;
        }

        // Hoch und runter um so viele Bildschirmzeilen (negativ: hoch). Die Spalte bleibt, wo es geht, wie in TextEdit.
        private void Vertical(int steps)
        {
            int r = RowOf(row, col);
            if (goal < 0) goal = col - r * columns;
            for (; steps < 0; steps++)
            {
                if (r > 0) r--;
                else if (row > 0) { row--; r = Rows(row) - 1; }
                else { col = 0; return; } // ganz oben: an den Anfang
            }
            for (; steps > 0; steps--)
            {
                if (r < Rows(row) - 1) r++;
                else if (row < lines.Count - 1) { row++; r = 0; }
                else { col = lines[row].Length; return; } // ganz unten: an das Ende
            }
            col = r * columns + goal;
            // Nicht über das Ende der Bildschirmzeile hinaus, sonst stünde die Marke schon in der nächsten.
            int last = r < Rows(row) - 1 ? (r + 1) * columns - 1 : lines[row].Length;
            if (col > last) col = last;
        }

        /// <summary>
        /// Roter Knopf: Ist alles gesichert, darf das Fenster zu. Sonst fragt der Editor nach und schließt sich nach der
        /// Antwort selbst (CloseRequested).
        /// </summary>
        public override bool AskClose()
        {
            Sync();
            if (!dirty) return true;
            Ask(AfterClose, null);
            return false;
        }

        private void Ask(int what, string file)
        {
            naming = null;
            asking = true;
            after = what;
            afterPath = file;
            OS.Changed = true;
        }

        // Was nach der Rückfrage oder nach dem Sichern unter einem neuen Namen noch zu tun ist.
        private void Continue()
        {
            int what = after;
            after = 0;
            if (what == AfterClose) { Reset(null); CloseRequested = true; }
            else if (what == AfterNew) Reset(null);
            else if (what == AfterOpen) Load(afterPath);
        }

        private void Answer(int action)
        {
            asking = false;
            if (action == Discard) { dirty = false; Continue(); }
            else if (action == ConfirmSave)
            {
                if (Save()) Continue();
                else if (naming == null) after = 0; // gescheitert: Der Text bleibt offen, die Meldung sagt warum
            }
            else after = 0;
        }

        private void New()
        {
            if (dirty) { Ask(AfterNew, null); return; }
            Reset(null);
        }

        /// <summary>Strg+S. Eine neue Datei bekommt erst einen Namen in der Leiste. true: gesichert.</summary>
        private bool Save()
        {
            message = "";
            success = false;
            if (cut) { Editable(); return false; }
            if (path == null)
            {
                naming = Untitled + ".txt";
                nameCaret = Untitled.Length; // vor der Endung, wie unter macOS
                return false;
            }
            return WriteTo(path);
        }

        // Schreibt den Text nach file. Dieselben Rechte wie bei 'write': Eine bestehende Datei braucht w an ihr selbst,
        // eine neue w am Ordner. Geprüft wird erst jetzt, denn seit dem Öffnen kann sich im Terminal etwas geändert haben.
        private bool WriteTo(string file)
        {
            if (!Vfs.Available) { message = "Kein Dateisystem: Im Terminal einmal 'format' ausführen."; return false; }
            if (Directory.Exists(file)) { message = "Das ist ein Ordner: " + file; return false; }
            bool exists = File.Exists(file);
            if (!Vfs.CanAccess(OS.Users.Current, file, exists ? Access.Modify : Access.Write)) { message = "Zugriff verweigert: " + file; return false; }
            try { File.WriteAllText(file, string.Join(crlf ? "\r\n" : "\n", lines)); }
            catch (Exception e) { message = "Sichern ging nicht: " + e.Message; return false; }
            if (!exists) FileModes.Created(file, false);
            path = file;
            dirty = locked = false;
            message = "Gesichert: " + Vfs.NameOf(file);
            success = true;
            return true;
        }

        // Sichern unter: Name aus dem Feld, im eigenen Ordner. Dieselben Regeln wie beim Umbenennen in Dateien.
        private void FinishNaming()
        {
            string name = naming.Trim().TrimEnd('.', ' ');
            string problem = name == "" ? "Der Name darf nicht leer sein."
                : name.IndexOfAny(new[] { '\\', ':', '*', '?', '"', '<', '>', '|' }) >= 0 ? "Diese Zeichen gehen in Namen nicht: \\ : * ? \" < > |"
                : name.IndexOf('~') >= 0 ? "Namen mit ~ gehen nicht, FAT verwechselt sie mit Kurznamen."
                : null;
            success = false;
            if (problem != null) { message = problem; return; }
            string home = OS.Users.Current != null ? OS.Users.Current.HomeDirectory : Vfs.Root;
            string file = Vfs.Resolve(home, name);
            // Sichern unter überschreibt nichts, wie cp und mv.
            if (File.Exists(file) || Directory.Exists(file)) { message = "Gibt es schon: " + file; return; }
            if (!WriteTo(file)) return;
            naming = null;
            Continue();
        }

        public override void OnKey(Key key, char c)
        {
            Sync();
            if (asking)
            {
                if (key == Key.Enter) Answer(ConfirmSave);
                else if (key == Key.Escape) Answer(Cancel);
                return;
            }
            if (naming != null)
            {
                if (key == Key.Enter || key == Key.Save) FinishNaming();
                else if (key == Key.Escape) { naming = null; after = 0; message = ""; }
                else if (key == Key.Left) { if (nameCaret > 0) nameCaret--; }
                else if (key == Key.Right) { if (nameCaret < naming.Length) nameCaret++; }
                else if (key == Key.Home || key == Key.Up) nameCaret = 0;
                else if (key == Key.End || key == Key.Down) nameCaret = naming.Length;
                else if (key == Key.Backspace) { if (nameCaret > 0) { naming = naming.Remove(nameCaret - 1, 1); nameCaret--; } }
                else if (key == Key.Delete) { if (nameCaret < naming.Length) naming = naming.Remove(nameCaret, 1); }
                else if (key == Key.None && c >= ' ' && c <= 255) { naming = naming.Insert(nameCaret, c.ToString()); nameCaret++; }
                return;
            }
            if (key == Key.Save) { Save(); return; }
            message = ""; // jede andere Taste räumt eine alte Meldung weg
            int page = visibleRows > 1 ? visibleRows - 1 : 1; // eine Seite, eine Zeile bleibt als Anschluss
            if (key == Key.Up) Vertical(-1);
            else if (key == Key.Down) Vertical(1);
            else if (key == Key.PageUp) { Vertical(-page); top -= page; }
            else if (key == Key.PageDown) { Vertical(page); top += page; }
            else
            {
                goal = -1;
                if (key == Key.Left) { if (col > 0) col--; else if (row > 0) { row--; col = lines[row].Length; } }
                else if (key == Key.Right) { if (col < lines[row].Length) col++; else if (row < lines.Count - 1) { row++; col = 0; } }
                else if (key == Key.Home) col = 0;
                else if (key == Key.End) col = lines[row].Length;
                else if (key == Key.Enter) Break();
                else if (key == Key.Backspace) Backspace();
                else if (key == Key.Delete) DeleteForward();
                else if (key == Key.Tab) Insert("    ");
                else if (key == Key.None && c >= ' ' && c <= 255) Insert(c.ToString());
            }
            if (top < 0) top = 0; // das untere Ende begrenzt DrawContent, erst dort steht der Umbruch fest
        }

        /// <summary>Knöpfe für die Vorführung (Autopilot): „neu“ und „sichern“, wie zuletzt gezeichnet.</summary>
        public const string NewTarget = "neu", SaveTarget = "sichern";

        public override bool Target(string name, out int x, out int y)
        {
            x = y = 0;
            int action = name == NewTarget ? NewFile : name == SaveTarget ? SaveFile : 0;
            for (int i = hot.Count - 1; i >= 0 && action != 0; i--)
            {
                if (hot[i].Action != action) continue;
                x = X + hot[i].X + hot[i].W / 2;
                y = Y + T.Size.TitleBar + hot[i].Y + hot[i].H / 2;
                return true;
            }
            return false;
        }

        public override void OnClick(int px, int py)
        {
            Sync();
            OS.Changed = true;
            // Während der Rückfrage zählen nur ihre Knöpfe, ein Klick daneben bricht sie ab.
            if (asking)
            {
                int action = HitAt(px, py);
                Answer(action == Discard || action == ConfirmSave ? action : Cancel);
                return;
            }
            int hit = HitAt(px, py);
            if (naming != null && hit != NameField && hit != SaveFile) { naming = null; after = 0; message = ""; return; }
            if (hit == NewFile) New();
            else if (hit == SaveFile) { if (naming != null) FinishNaming(); else Save(); }
            else if (hit == TextArea) Place(px, py);
        }

        // Die zuletzt gezeichnete Fläche liegt oben: Die Rückfrage liegt über dem Text.
        private int HitAt(int px, int py)
        {
            for (int i = hot.Count - 1; i >= 0; i--)
            {
                Hot h = hot[i];
                int hx = X + h.X, hy = Y + T.Size.TitleBar + h.Y;
                if (px >= hx && py >= hy && px < hx + h.W && py < hy + h.H) return h.Action;
            }
            return 0;
        }

        // Ein Klick in den Text setzt die Marke an die nächste Stelle zwischen zwei Zeichen.
        private void Place(int px, int py)
        {
            int cw = Fonts.Mono.Measure("M"), lh = Fonts.Mono.LineHeight;
            int wanted = top + (py - (Y + T.Size.TitleBar + textY)) / lh;
            int x = (px - (X + textX) + cw / 2) / cw;
            if (x < 0) x = 0;
            if (x > columns) x = columns;
            int visual = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                int n = Rows(i);
                if (wanted < visual + n || i == lines.Count - 1)
                {
                    int r = wanted - visual;
                    if (r >= n) r = n - 1;
                    if (r < 0) r = 0;
                    row = i;
                    col = r * columns + x;
                    int last = r < n - 1 ? (r + 1) * columns - 1 : lines[i].Length;
                    if (col > last) col = last;
                    goal = -1;
                    message = "";
                    return;
                }
                visual += n;
            }
        }

        /// <summary>Für den Selbsttest: Mitte der Klickfläche einer Aktion beim letzten Zeichnen, oder null.</summary>
        internal int[] CenterOf(int action)
        {
            for (int i = 0; i < hot.Count; i++)
                if (hot[i].Action == action) return new[] { X + hot[i].X + hot[i].W / 2, Y + T.Size.TitleBar + hot[i].Y + hot[i].H / 2 };
            return null;
        }

        /// <summary>Für den Selbsttest: Bildschirmpunkt vor Zeichen at der sichtbaren Bildschirmzeile visual (ab 0 oben im Text).</summary>
        internal int[] PointAt(int visual, int at)
        {
            int cw = Fonts.Mono.Measure("M");
            return new[] { X + textX + at * cw, Y + T.Size.TitleBar + textY + visual * Fonts.Mono.LineHeight + Fonts.Mono.LineHeight / 2 };
        }

        private void AddHot(int x, int y, int w, int h, int action)
        {
            hot.Add(new Hot { X = x - originX, Y = y - originY, W = w, H = h, Action = action });
        }

        protected override void DrawContent(Surface s, int x, int y, int w, int h)
        {
            Sync();
            hot.Clear();
            originX = x;
            originY = y;
            int barH = T.Size.Field + 2 * T.Space.S;
            int status = Fonts.Body.LineHeight + 2 * T.Space.S;
            int bottom = y + h - status;
            DrawToolbar(s, x, y, w, barH);
            DrawText(s, x, y + barH, w, bottom);
            if (asking) DrawQuestion(s, x, y + barH, w, bottom);

            // Statuszeile wie in Dateien: wo die Marke steht, oder eine Meldung.
            s.FillRect(x, bottom, w, 1, T.Color.Separator);
            int textLine = bottom + (status - Fonts.Body.LineHeight) / 2;
            if (message != "")
                s.DrawText(Fonts.Body, ActivityWindow.Fit(Fonts.Body, message, w - 2 * T.Space.L), x + T.Space.L, textLine, success ? T.Color.Success : T.Color.Danger);
            else s.DrawTextCentered(Fonts.Body, Info, x + w / 2, textLine, T.Color.TextSecondary);
        }

        private void DrawToolbar(Surface s, int x, int y, int w, int h)
        {
            int by = y + T.Space.S;
            int buttons = Button(s, x + w - T.Space.M, by, "Sichern", SaveFile);
            buttons = Button(s, buttons - T.Space.S, by, "Neu", NewFile);
            int left = x + T.Space.L, room = buttons - T.Space.M - left;
            if (naming != null) DrawNameField(s, left, by, room);
            else if (room > 0)
            {
                // Der Name, dahinter grau, ob etwas ungesichert ist, wie in der Titelleiste von TextEdit.
                int textY = by + (T.Size.Field - Fonts.Strong.LineHeight) / 2;
                string name = path != null ? Vfs.NameOf(path) : Untitled;
                string state = dirty ? " · bearbeitet" : ""; // Die Schriften kennen nur Latin-1, also kein Gedankenstrich
                int stateW = Fonts.Body.Measure(state);
                int end = s.DrawText(Fonts.Strong, ActivityWindow.Fit(Fonts.Strong, name, room - stateW), left, textY, T.Color.TextPrimary);
                if (dirty && room > stateW) s.DrawText(Fonts.Body, state, end, by + (T.Size.Field - Fonts.Body.LineHeight) / 2, T.Color.TextSecondary);
            }
            s.FillRect(x, y + h - 1, w, 1, T.Color.Separator);
        }

        // Knopf in der Leiste, rechtsbündig an right und so breit wie die Beschriftung. Gibt seinen linken Rand zurück.
        private int Button(Surface s, int right, int y, string label, int action)
        {
            int width = Fonts.Body.Measure(label) + 2 * T.Space.M, bx = right - width;
            s.FillRoundRect(bx, y, width, T.Size.Field, T.Radius.S, T.Color.Raised);
            s.StrokeRoundRect(bx, y, width, T.Size.Field, T.Radius.S, T.Color.Border);
            s.DrawTextCentered(Fonts.Body, label, bx + width / 2, y + (T.Size.Field - Fonts.Body.LineHeight) / 2, T.Color.TextPrimary);
            AddHot(bx, y, width, T.Size.Field, action);
            return bx;
        }

        // Sichern unter: „Sichern als“ und ein Eingabefeld in Pillenform, die Marke steht still wie beim Umbenennen in Dateien.
        private void DrawNameField(Surface s, int x, int y, int room)
        {
            string label = "Sichern als";
            int labelW = Fonts.Body.Measure(label), textY = y + (T.Size.Field - Fonts.Body.LineHeight) / 2;
            s.DrawText(Fonts.Body, label, x, textY, T.Color.TextSecondary);
            int fx = x + labelW + T.Space.S, fw = room - labelW - T.Space.S;
            if (fw < T.Size.Field) return;
            s.FillRoundRect(fx, y, fw, T.Size.Field, T.Size.Field / 2, T.Color.Sunken);
            s.StrokeRoundRect(fx, y, fw, T.Size.Field, T.Size.Field / 2, T.Color.Border);
            int tx = fx + T.Space.M, inner = fw - 2 * T.Space.M;
            // Passt der Name nicht ganz, zeigt das Feld den Teil bis zur Marke.
            int start = 0;
            while (start < nameCaret && Fonts.Body.Measure(naming.Substring(start, nameCaret - start)) > inner) start++;
            string shown = ActivityWindow.Fit(Fonts.Body, naming.Substring(start), inner);
            s.DrawText(Fonts.Body, shown, tx, textY, T.Color.TextPrimary);
            int at = tx + Fonts.Body.Measure(naming.Substring(start, nameCaret - start));
            s.FillRect(at, textY, T.Size.Caret, Fonts.Body.LineHeight, T.Color.Accent);
            AddHot(fx, y, fw, T.Size.Field, NameField);
        }

        private void DrawText(Surface s, int x, int y, int w, int bottom)
        {
            s.FillRect(x, y, w, bottom - y, T.Color.Sunken);
            AddHot(x, y, w, bottom - y, TextArea);
            Font font = Fonts.Mono;
            int lh = font.LineHeight, cw = font.Measure("M");
            textX = x + T.Space.L - originX;
            textY = y + T.Space.M - originY;
            columns = (w - 2 * T.Space.L) / cw;
            if (columns < 1) columns = 1;
            visibleRows = (bottom - y - 2 * T.Space.M) / lh;
            if (visibleRows < 1) visibleRows = 1;

            // Die Marke ist immer zu sehen. Geblättert wird hier, erst jetzt steht der Umbruch fest.
            int total = 0, caretRow = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                if (i == row) caretRow = total + RowOf(i, col);
                total += Rows(i);
            }
            if (top > total - visibleRows) top = total - visibleRows;
            if (top < 0) top = 0;
            if (caretRow < top) top = caretRow;
            if (caretRow >= top + visibleRows) top = caretRow - visibleRows + 1;

            int visual = 0, ty = y + T.Space.M, end = top + visibleRows;
            for (int i = 0; i < lines.Count && visual < end; i++)
            {
                int n = Rows(i);
                if (visual + n <= top) { visual += n; continue; } // ganz über dem Ausschnitt
                string line = lines[i];
                for (int k = 0; k < n && visual < end; k++, visual++)
                {
                    if (visual < top) continue;
                    int at = k * columns, count = Math.Min(columns, line.Length - at);
                    // Tabulatoren bleiben in der Datei, gezeigt werden sie als ein Leerzeichen: So passt jede Spalte zu einem Zeichen.
                    if (count > 0) s.DrawText(font, line.Substring(at, count).Replace('\t', ' '), x + T.Space.L, ty, T.Color.TextPrimary);
                    if (i == row && k == RowOf(i, col) && !asking && naming == null)
                        s.FillRect(x + T.Space.L + (col - k * columns) * cw, ty, T.Size.Caret, lh, T.Color.Accent);
                    ty += lh;
                }
            }
        }

        // Rückfrage vor dem Verwerfen ungesicherter Änderungen, aufgebaut wie die Warnung in Dateien: oben gelb, worum es
        // geht, darunter die Frage und die Knöpfe. Links „Nicht sichern“, rechts „Abbrechen“ und „Sichern“ wie unter macOS.
        private void DrawQuestion(Surface s, int x, int top, int w, int bottom)
        {
            s.FillRect(x, top, w, bottom - top, T.Color.Scrim);
            int pad = T.Space.L, pw = Math.Min(w - 2 * T.Space.XL, FilesWindow.SheetWidth), textW = pw - 2 * pad;
            if (textW < 1) return;
            string name = path != null ? Vfs.NameOf(path) : Untitled;
            List<string> body = FilesWindow.Wrap(Fonts.Body, "Ohne Sichern gehen sie verloren.", textW);
            int ph = pad + Fonts.Caption.LineHeight + T.Space.XS + Fonts.Strong.LineHeight + T.Space.S
                + body.Count * Fonts.Body.LineHeight + T.Space.L + T.Size.Field + pad;
            int px = x + (w - pw) / 2, py = top + (bottom - top - ph) / 2;
            if (py < top + T.Space.S) py = top + T.Space.S;
            s.Shadow(px, py, pw, ph, T.Radius.M, T.Shadow.WindowBlur, T.Shadow.WindowOffset, T.Shadow.WindowAlpha, T.Color.Shadow);
            s.FillRoundRect(px, py, pw, ph, T.Radius.M, T.Color.TitleBar);
            s.StrokeRoundRect(px, py, pw, ph, T.Radius.M, T.Color.Border);

            int tx = px + pad, ty = py + pad;
            s.DrawText(Fonts.Caption, "UNGESICHERTE ÄNDERUNGEN", tx, ty, T.Color.Warning);
            ty += Fonts.Caption.LineHeight + T.Space.XS;
            s.DrawText(Fonts.Strong, ActivityWindow.Fit(Fonts.Strong, "Änderungen an \"" + name + "\" sichern?", textW), tx, ty, T.Color.TextPrimary);
            ty += Fonts.Strong.LineHeight + T.Space.S;
            for (int i = 0; i < body.Count; i++, ty += Fonts.Body.LineHeight) s.DrawText(Fonts.Body, body[i], tx, ty, T.Color.TextSecondary);

            int by = py + ph - pad - T.Size.Field, textY = by + (T.Size.Field - Fonts.Body.LineHeight) / 2;
            int sw = Fonts.Body.Measure("Sichern") + 2 * T.Space.M, cw = Fonts.Body.Measure("Abbrechen") + 2 * T.Space.M;
            int dw = Fonts.Body.Measure("Nicht sichern") + 2 * T.Space.M;
            int sx = px + pw - pad - sw, cx = sx - T.Space.S - cw;
            s.FillRoundRect(sx, by, sw, T.Size.Field, T.Radius.S, T.Color.Accent);
            s.DrawTextCentered(Fonts.Body, "Sichern", sx + sw / 2, textY, T.Color.TextOnAccent);
            AddHot(sx, by, sw, T.Size.Field, ConfirmSave);
            Plain(s, cx, by, cw, "Abbrechen", Cancel);
            if (tx + dw + T.Space.S <= cx) Plain(s, tx, by, dw, "Nicht sichern", Discard);
        }

        private void Plain(Surface s, int x, int y, int w, string label, int action)
        {
            s.FillRoundRect(x, y, w, T.Size.Field, T.Radius.S, T.Color.Raised);
            s.StrokeRoundRect(x, y, w, T.Size.Field, T.Radius.S, T.Color.Border);
            s.DrawTextCentered(Fonts.Body, label, x + w / 2, y + (T.Size.Field - Fonts.Body.LineHeight) / 2, T.Color.TextPrimary);
            AddHot(x, y, w, T.Size.Field, action);
        }
    }
}
