using System;
using System.Collections.Generic;
using System.Text;
using VibanOS.Cli.Commands;
using VibanOS.Core;
using VibanOS.Graphics;
using VibanOS.Platform;
using T = VibanOS.Design.Tokens;

namespace VibanOS.Gui
{
    /// <summary>
    /// Ein Schritt der Vorführung: Überschrift, Erklärung und was der Autopilot dabei tut. Wer ihn vorträgt und die
    /// Stichpunkte dazu sieht nur die Vortragsansicht der Werkstatt, nicht der Bildschirm von VibanOS.
    /// </summary>
    public class Slide
    {
        public string Title = "", Text = "", Speaker = "";
        public readonly List<string> Notes = new List<string>();
        public readonly List<Move> Moves = new List<Move>();
    }

    public enum Act { Point, Click, Drag, Type, Command, Press, Wait }

    /// <summary>Eine Handlung des Autopiloten. Target und To sind Ziele wie "dock terminal" (siehe Desktop.Locate).</summary>
    public class Move
    {
        public Act Act;
        public string[] Target, To;
        public string Text = "";
        public Key Key;
        public char Char;
        public long Ms;
    }

    /// <summary>
    /// Vorführung mit Autopilot (VIB-40), wie eine Präsentation: Die Leertaste startet den nächsten Schritt, unten steht
    /// zu jedem eine Erklärung. In einem Schritt fährt der Mauszeiger flüssig zu seinen Zielen und klickt, Befehle erscheinen
    /// im Terminal, als würden sie getippt. Der Autopilot bedient den Schreibtisch dabei über dieselben Wege wie Maus und
    /// Tastatur (Desktop.Pointer, Desktop.Input), es gibt keine Abkürzung an der Oberfläche vorbei.
    /// Leertaste mitten in einem Schritt: Der Rest geschieht sofort. Escape beendet die Vorführung.
    /// </summary>
    public class Autopilot
    {
        /// <summary>Eine eigene Datei mit diesem Namen im aktuellen Ordner geht dem eingebauten Ablauf vor.</summary>
        public const string FileName = "vorfuehrung.txt";

        /// <summary>So groß darf ein Ablauf höchstens sein, in Bytes.</summary>
        public const int MaxSize = 64 * 1024;

        /// <summary>So viele Zeilen Erklärung zeigt die Tafel, mehr wird abgeschnitten.</summary>
        public const int TextLines = 2;

        public readonly List<Slide> Slides = new List<Slide>();

        /// <summary>Der Schritt, der gerade zu sehen ist.</summary>
        public int Index;

        /// <summary>Escape oder Leertaste nach dem letzten Schritt: Der Schreibtisch beendet die Vorführung.</summary>
        public bool Finished;

        /// <summary>Ziele, die es beim Ausführen nicht gab (App geschlossen, unbekannter Knopf). Sie werden übersprungen.</summary>
        public int Missed;

        private int next;           // nächste Handlung im Schritt
        private int stage;          // wie weit die laufende Handlung ist
        private long stageStart;    // seit wann sie auf dieser Stufe steht
        private bool hurry;         // Leertaste im laufenden Schritt: den Rest ohne Bewegung
        private int fromX, fromY, toX, toY, endX, endY, travel;
        private int typed, retries;
        private long seekStart = -1; // seit wann ein Ziel fehlt, -1: keins
        private long now, shownAt;
        private bool begun;
        private long rippleAt = long.MinValue / 2;
        private int rippleX, rippleY;
        private int told = -1;      // der zuletzt gemeldete Schritt, siehe Tell

        private static Autopilot requested;

        /// <summary>Der Befehl vorfuehrung meldet einen Ablauf an, der Schreibtisch startet ihn im nächsten Bild.</summary>
        public static void Request(Autopilot pilot) { requested = pilot; }

        internal static Autopilot TakeRequest()
        {
            Autopilot pilot = requested;
            requested = null;
            return pilot;
        }

        /// <summary>Wartet auf die Leertaste: Alle Handlungen des Schritts sind getan.</summary>
        public bool Waiting { get { return next >= Slides[Index].Moves.Count; } }

        // ---- Ablauf lesen ----

        /// <summary>
        /// Liest einen Ablauf, eine Anweisung je Zeile, # leitet einen Kommentar ein:
        /// schritt Überschrift · text Erklärung (mehrere Zeilen werden verbunden) · zeige Ziel · klick Ziel ·
        /// ziehe Ziel nach Ziel · tippe Text · befehl Text (tippt ins Terminal und drückt Eingabe) · taste Name · warte Sekunden.
        /// Für die Vortragsansicht: sprecher Name (gilt ab dem nächsten Schritt) · notiz Stichpunkt (je Zeile einer).
        /// Ziele: dock App, titel App, schliessen App, minimieren App, zoomen App, ecke App (unten rechts, zum Größerziehen),
        /// knopf App Name, rand links|rechts|oben|unten, mitte, uhr (in der Menüleiste, öffnet und schließt die Mitteilungen).
        /// null mit error, wenn eine Zeile nicht passt.
        /// </summary>
        public static Autopilot Parse(string text, out string error)
        {
            error = null;
            Autopilot pilot = new Autopilot();
            Slide slide = null;
            string speaker = "";
            string[] lines = text.Replace("\r", "").Split('\n');
            for (int n = 0; n < lines.Length; n++)
            {
                string line = lines[n].Trim();
                if (line == "" || line[0] == '#') continue;
                int space = line.IndexOf(' ');
                string word = (space < 0 ? line : line.Substring(0, space)).ToLowerInvariant();
                string rest = space < 0 ? "" : line.Substring(space + 1).Trim();
                string where = "Zeile " + (n + 1) + ": ";
                if (word == "schritt")
                {
                    slide = new Slide();
                    slide.Title = rest;
                    slide.Speaker = speaker;
                    pilot.Slides.Add(slide);
                    continue;
                }
                if (word == "sprecher")
                {
                    speaker = rest;
                    continue;
                }
                if (slide == null) { error = where + "Zuerst kommt 'schritt <Überschrift>'."; return null; }
                if (word == "text")
                {
                    slide.Text = slide.Text == "" ? rest : slide.Text + " " + rest;
                    continue;
                }
                if (word == "notiz")
                {
                    if (rest != "") slide.Notes.Add(rest);
                    continue;
                }
                Move m = new Move();
                string problem = null;
                if (word == "zeige" || word == "klick")
                {
                    m.Act = word == "zeige" ? Act.Point : Act.Click;
                    m.Target = Words(rest);
                    problem = CheckTarget(m.Target);
                }
                else if (word == "ziehe")
                {
                    int to = (" " + rest + " ").IndexOf(" nach ");
                    if (to < 0) problem = "Aufruf: ziehe <ziel> nach <ziel>.";
                    else
                    {
                        m.Act = Act.Drag;
                        m.Target = Words(rest.Substring(0, Math.Max(0, to - 1)));
                        m.To = Words(rest.Substring(Math.Min(rest.Length, to + 4)));
                        problem = CheckTarget(m.Target) ?? CheckTarget(m.To);
                    }
                }
                else if (word == "tippe" || word == "befehl")
                {
                    m.Act = word == "tippe" ? Act.Type : Act.Command;
                    m.Text = rest;
                    if (rest == "") problem = "Es fehlt der Text.";
                }
                else if (word == "taste")
                {
                    m.Act = Act.Press;
                    if (!KeyNamed(rest.ToLowerInvariant(), out m.Key, out m.Char))
                        problem = "Unbekannte Taste '" + rest + "'. Bekannt: enter, escape, tab, leertaste, links, rechts, hoch, runter, entf, suche.";
                }
                else if (word == "warte")
                {
                    m.Act = Act.Wait;
                    if (!SleepCommand.Parse(rest, out m.Ms)) problem = "Aufruf: warte <sekunden>, etwa warte 1.5.";
                }
                else problem = "Unbekannte Anweisung '" + word + "'.";
                if (problem != null) { error = where + problem; return null; }
                slide.Moves.Add(m);
            }
            if (pilot.Slides.Count == 0) { error = "Der Ablauf hat keinen Schritt."; return null; }
            return pilot;
        }

        private static string[] Words(string text)
        {
            List<string> words = new List<string>();
            string[] parts = text.ToLowerInvariant().Split(' ');
            for (int i = 0; i < parts.Length; i++)
                if (parts[i] != "") words.Add(parts[i]);
            return words.ToArray();
        }

        // null: Das Ziel ist richtig geschrieben. Ob es beim Ausführen da ist (offenes Fenster), zeigt sich erst dann.
        private static string CheckTarget(string[] t)
        {
            if (t.Length == 1 && (t[0] == "mitte" || t[0] == "uhr")) return null;
            if (t.Length == 2 && t[0] == "rand")
                return t[1] == "links" || t[1] == "rechts" || t[1] == "oben" || t[1] == "unten" ? null : "Rand ist links, rechts, oben oder unten.";
            bool app = t.Length == 2 && (t[0] == "dock" || t[0] == "titel" || t[0] == "schliessen" || t[0] == "minimieren" || t[0] == "zoomen" || t[0] == "ecke");
            if (app || (t.Length == 3 && t[0] == "knopf"))
                return Icons.Named(t[1]) >= 0 ? null : "Unbekannte App '" + t[1] + "'.";
            return "Unbekanntes Ziel '" + string.Join(" ", t) + "'. Ziele: dock, titel, schliessen, minimieren, zoomen, ecke, knopf, rand, mitte, uhr.";
        }

        private static bool KeyNamed(string name, out Key key, out char c)
        {
            c = '\0';
            key = Key.None;
            switch (name)
            {
                case "enter": key = Key.Enter; return true;
                case "escape": key = Key.Escape; return true;
                case "tab": key = Key.Tab; return true;
                case "leertaste": c = ' '; return true;
                case "links": key = Key.Left; return true;
                case "rechts": key = Key.Right; return true;
                case "hoch": key = Key.Up; return true;
                case "runter": key = Key.Down; return true;
                case "entf": key = Key.Delete; return true;
                case "suche": key = Key.Spotlight; return true; // wie Strg+Leertaste
                default: return false;
            }
        }

        // ---- Tastatur ----

        /// <summary>
        /// Die echte Tastatur, solange die Vorführung läuft. Leertaste, Pfeil rechts und runter, Bild ab und Eingabe: weiter
        /// (wie die Knöpfe eines Presenters). Escape: Ende. Alle anderen Tasten bleiben ohne Wirkung.
        /// </summary>
        public void OnKey(Key key, char c)
        {
            if (key == Key.Escape) { Finished = true; return; }
            bool forward = (key == Key.None && c == ' ') || key == Key.Right || key == Key.Down || key == Key.PageDown || key == Key.Enter;
            if (!forward) return;
            if (!Waiting) { hurry = true; return; }
            if (Index + 1 >= Slides.Count) { Finished = true; return; }
            Index++;
            next = 0;
            stage = 0;
            hurry = false;
            shownAt = now;
        }

        // ---- Ausführen ----

        /// <summary>Ein Bild: tut, was bis jetzt dran ist. true: Die Tafel blendet noch ein oder ein Klick-Kreis läuft.</summary>
        internal bool Run(Desktop d, long ms)
        {
            now = ms;
            if (told != Index) Tell();
            if (!begun)
            {
                begun = true;
                shownAt = ms;
            }
            for (int guard = 0; guard < 256 && !Waiting; guard++)
                if (!Advance(d)) break;
            return now - shownAt < T.Motion.Fade || now - rippleAt < T.Motion.Ripple;
        }

        private void Begin(int s)
        {
            stage = s;
            stageStart = now;
        }

        private bool Elapsed(long ms) { return hurry || now - stageStart >= ms; }

        // Fährt den Zeiger vom aktuellen Punkt zum Ziel: kurze Wege schneller als lange, beschleunigt und bremst.
        private void Aim(Desktop d, int x, int y)
        {
            fromX = d.PointerX;
            fromY = d.PointerY;
            toX = x;
            toY = y;
            int dist = Math.Abs(toX - fromX) + Math.Abs(toY - fromY), span = Math.Max(1, d.Width + d.Height);
            travel = T.Motion.PointerMin + (T.Motion.PointerMax - T.Motion.PointerMin) * Math.Min(dist, span) / span;
            stageStart = now;
        }

        // Ein Bild der Fahrt. true: angekommen.
        private bool Glide(Desktop d, bool pressed)
        {
            long t = now - stageStart;
            if (hurry || t >= travel)
            {
                d.Pointer(toX, toY, pressed);
                return true;
            }
            float e = (float)t / travel;
            e = e < 0.5f ? 4 * e * e * e : 1 - 4 * (1 - e) * (1 - e) * (1 - e);
            d.Pointer(fromX + (int)((toX - fromX) * e), fromY + (int)((toY - fromY) * e), pressed);
            return false;
        }

        private void Press(Desktop d, bool down)
        {
            d.Pointer(d.PointerX, d.PointerY, down);
            if (!down) return;
            rippleAt = now;
            rippleX = d.PointerX;
            rippleY = d.PointerY;
        }

        // Ein Schritt der laufenden Handlung. true: Sie ist fertig, die nächste ist dran.
        private bool Advance(Desktop d)
        {
            Move m = Slides[Index].Moves[next];
            bool done = false;
            int x, y;
            switch (m.Act)
            {
                case Act.Wait:
                    if (stage == 0) Begin(1);
                    done = Elapsed(m.Ms);
                    break;
                case Act.Press:
                    d.Input(m.Key, m.Char);
                    done = true;
                    break;
                case Act.Point:
                case Act.Click:
                case Act.Drag:
                    if (stage == 0)
                    {
                        if (!d.Locate(m.Target, out x, out y) || (m.Act == Act.Drag && !d.Locate(m.To, out endX, out endY)))
                        {
                            // Manches Ziel erscheint erst ein Bild später (der Knopf nach der Wahl einer Zeile, eine Zeile, zu
                            // der die Liste erst blättert). Kurz warten, dann überspringen.
                            if (seekStart < 0) seekStart = now;
                            if (now - seekStart < T.Motion.Seek) break;
                            seekStart = -1;
                            Missed++;
                            done = true;
                            break;
                        }
                        seekStart = -1;
                        Aim(d, x, y);
                        stage = 1;
                    }
                    if (stage == 1)
                    {
                        if (!Glide(d, false)) break;
                        if (m.Act == Act.Point) { done = true; break; }
                        Begin(2);
                    }
                    if (stage == 2)
                    {
                        if (!Elapsed(T.Motion.Click)) break;
                        Press(d, true);
                        Begin(3);
                        if (m.Act == Act.Drag) { Aim(d, endX, endY); stage = 4; }
                    }
                    if (stage == 4)
                    {
                        if (!Glide(d, true)) break;
                        Begin(3);
                    }
                    if (stage == 3)
                    {
                        if (!Elapsed(T.Motion.Click)) break;
                        Press(d, false);
                        done = true;
                    }
                    break;
                case Act.Type:
                case Act.Command:
                    done = Typing(d, m);
                    break;
            }
            if (done)
            {
                next++;
                stage = 0;
            }
            return done;
        }

        // Tippen: Ein Befehl gehört ins Terminal. Ist es nicht vorn, klickt der Autopilot es erst an. Arbeitet die Shell noch
        // (ping, sleep, sh), wartet er, sonst gingen die Tasten verloren. Dann Zeichen für Zeichen, beim Befehl mit Eingabe.
        private bool Typing(Desktop d, Move m)
        {
            int x, y;
            if (stage == 0)
            {
                if (m.Act == Act.Command && d.TerminalTarget(retries > 0, out x, out y))
                {
                    Aim(d, x, y);
                    stage = 1;
                }
                else stage = 4;
            }
            if (stage == 1)
            {
                if (!Glide(d, false)) return false;
                Begin(2);
            }
            if (stage == 2)
            {
                if (!Elapsed(T.Motion.Click)) return false;
                Press(d, true);
                Begin(3);
            }
            if (stage == 3)
            {
                if (!Elapsed(T.Motion.Click)) return false;
                Press(d, false);
                stage = 4;
            }
            if (stage == 4)
            {
                if (OS.Shell.Busy && !OS.Shell.Asking) return false;
                // Hat der Klick das Terminal nicht nach vorn geholt (etwas lag darüber), noch einmal, dann über das Dock. Sonst
                // gingen die Tasten an ein anderes Fenster.
                if (m.Act == Act.Command && !(d.Active is TerminalWindow))
                {
                    if (++retries > 2) { Missed++; return true; }
                    stage = 0;
                    return false;
                }
                retries = 0;
                Begin(5);
                typed = 0;
            }
            if (stage == 5)
            {
                long due = hurry ? m.Text.Length : (now - stageStart) / T.Motion.Type;
                while (typed < m.Text.Length && typed < due) d.Input(Key.None, m.Text[typed++]);
                if (typed < m.Text.Length) return false;
                if (m.Act == Act.Type) return true;
                Begin(6);
            }
            if (stage == 6)
            {
                if (!Elapsed(T.Motion.Click)) return false;
                d.Input(Key.Enter, '\0');
                Begin(7);
            }
            return Elapsed(T.Motion.Settle);
        }

        // ---- Zeichnen ----

        /// <summary>Höhe der Tafel mit der Erklärung. Der Schreibtisch hält sie während der Vorführung frei.</summary>
        public static int PanelHeight
        {
            get { return 2 * T.Space.M + Fonts.Strong.LineHeight + T.Space.XS + TextLines * Fonts.Body.LineHeight + T.Space.S + T.Space.XS; }
        }

        /// <summary>Der Kreis um den letzten Klick: wächst und blendet aus. Liegt unter dem Mauszeiger.</summary>
        internal void DrawRipple(Surface s)
        {
            long t = now - rippleAt;
            if (t < 0 || t >= T.Motion.Ripple) return;
            int size = T.Space.XL + (int)(T.Space.XL * t / T.Motion.Ripple);
            int alpha = (int)(T.Color.RippleAlpha * (T.Motion.Ripple - t) / T.Motion.Ripple);
            s.FillCircle(rippleX, rippleY, size, Surface.WithAlpha(T.Color.Accent, alpha));
        }

        /// <summary>
        /// Die Tafel unten: Schrittzähler und Überschrift, die Erklärung, rechts der Hinweis auf die Leertaste, sobald der
        /// Schritt fertig ist, unten der Fortschritt. Ein neuer Schritt blendet seinen Text ein.
        /// </summary>
        internal void DrawPanel(Surface s, int x, int y, int w)
        {
            int h = PanelHeight;
            s.Shadow(x, y, w, h, T.Radius.M, T.Shadow.DockBlur, T.Shadow.DockOffset, T.Shadow.DockAlpha, T.Color.Shadow);
            s.FillRoundRect(x, y, w, h, T.Radius.M, T.Color.TitleBar);
            s.StrokeRoundRect(x, y, w, h, T.Radius.M, T.Color.Border);

            Slide slide = Slides[Index];
            long t = now - shownAt;
            int fade = t >= T.Motion.Fade || t < 0 ? 255 : (int)(255 * t / T.Motion.Fade);
            int left = x + T.Space.L, inner = w - 2 * T.Space.L, ty = y + T.Space.M;

            string counter = (Index + 1) + " / " + Slides.Count;
            s.DrawText(Fonts.Caption, counter, left, ty + (Fonts.Strong.LineHeight - Fonts.Caption.LineHeight) / 2, T.Color.TextSecondary);
            int titleX = left + Fonts.Caption.Measure(counter) + T.Space.M;
            string hint = !Waiting ? "" : Index + 1 >= Slides.Count ? "LEERTASTE: ENDE" : "LEERTASTE: WEITER";
            int hintW = hint == "" ? 0 : Fonts.Caption.Measure(hint) + T.Space.M;
            s.DrawText(Fonts.Strong, ActivityWindow.Fit(Fonts.Strong, slide.Title, left + inner - hintW - titleX), titleX, ty, Faded(T.Color.TextPrimary, fade));
            if (hint != "")
                s.DrawText(Fonts.Caption, hint, left + inner - Fonts.Caption.Measure(hint), ty + (Fonts.Strong.LineHeight - Fonts.Caption.LineHeight) / 2, T.Color.TextSecondary);
            ty += Fonts.Strong.LineHeight + T.Space.XS;

            List<string> lines = FilesWindow.Wrap(Fonts.Body, slide.Text, inner);
            for (int i = 0; i < lines.Count && i < TextLines; i++)
                s.DrawText(Fonts.Body, lines[i], left, ty + i * Fonts.Body.LineHeight, Faded(T.Color.TextPrimary, fade));

            int barY = y + h - T.Space.M - T.Space.XS;
            s.FillRoundRect(left, barY, inner, T.Space.XS, T.Radius.XS, T.Color.Separator);
            s.FillRoundRect(left, barY, inner * (Index + 1) / Slides.Count, T.Space.XS, T.Radius.XS, T.Color.Accent);
        }

        private static uint Faded(uint color, int fade)
        {
            return Surface.WithAlpha(color, (int)(color >> 24) * fade / 255);
        }

        // ---- Vortragsansicht ----

        /// <summary>So beginnt jede Zeile, mit der VibanOS einen Schritt über die serielle Schnittstelle meldet.</summary>
        public const string Tag = "[Vortrag] ";

        // Meldet den Schritt, der gerade beginnt, als eine Zeile JSON über die serielle Schnittstelle. Die Werkstatt liest sie
        // aus der Ausgabe von QEMU und zeigt daraus auf dem zweiten Bildschirm Sprecher und Stichpunkte (docs/vorfuehrung.md).
        private void Tell()
        {
            told = Index;
            Slide s = Slides[Index];
            StringBuilder b = new StringBuilder(Tag);
            b.Append("{\"schritt\":" + (Index + 1) + ",\"von\":" + Slides.Count);
            Field(b, "titel", s.Title);
            Field(b, "sprecher", s.Speaker);
            Field(b, "text", s.Text);
            b.Append(",\"notizen\":[");
            for (int i = 0; i < s.Notes.Count; i++)
            {
                if (i > 0) b.Append(',');
                Json(b, s.Notes[i]);
            }
            b.Append(']');
            if (Index + 1 < Slides.Count)
            {
                Field(b, "weiter", Slides[Index + 1].Title);
                Field(b, "weiterSprecher", Slides[Index + 1].Speaker);
            }
            b.Append("}\n");
            Hardware.Log(b.ToString());
        }

        /// <summary>Die Vorführung ist vorbei, die Vortragsansicht zeigt das.</summary>
        internal static void TellEnd() { Hardware.Log(Tag + "{\"ende\":true}\n"); }

        private static void Field(StringBuilder b, string name, string value)
        {
            b.Append(",\"" + name + "\":");
            Json(b, value);
        }

        // Ein Text als JSON-Zeichenkette, nur mit ASCII: Die serielle Schnittstelle überträgt Bytes, Umlaute kämen sonst
        // je nach Weg verstümmelt an.
        internal static void Json(StringBuilder b, string text)
        {
            b.Append('"');
            foreach (char c in text)
            {
                if (c == '"' || c == '\\') b.Append('\\').Append(c);
                else if (c < ' ' || c > '~') b.Append("\\u" + Text.Hex(c, 4));
                else b.Append(c);
            }
            b.Append('"');
        }

        // ---- Der eingebaute Ablauf ----

        /// <summary>
        /// Die Vorführung für den Vortrag. Sie setzt eine eingerichtete Platte voraus und läuft als root am besten (Rechte,
        /// Prozesse anderer). 'vorfuehrung 15' beginnt bei den Philosophen, 'vorfuehrung 20' bei Niclas, 'vorfuehrung 26'
        /// bei Basti, 'vorfuehrung 36' bei Finn, 'vorfuehrung 42' bei Vicken. Jeder Teil räumt hinter sich auf.
        /// </summary>
        public const string Show =
@"# Vorführung von VibanOS (VIB-40). Start mit 'vorfuehrung', Leertaste: weiter, Escape: Ende.
# Eine Datei vorfuehrung.txt im aktuellen Ordner geht vor. Aufbau steht in docs/vorfuehrung.md.
# sprecher und notiz sieht nur die Vortragsansicht der Werkstatt (auf dem Mac), nicht der Beamer.
# Teile: Antonio, Niclas, Basti, Finn, Vicken, dann das Danke.

# ==== Teil Antonio: Grundlage, Oberfläche, Dateien, Prozesse, Interrupts, Netzwerk, Deadlocks ====
sprecher Antonio

# -- Grundlage --

schritt Willkommen bei VibanOS
notiz Auf dem Beamer läuft VibanOS live in QEMU, nichts ist ein Video. Unten steht die Tafel mit Schrittzähler, Titel, zwei Zeilen Erklärung und einem Fortschrittsbalken über alle Schritte.
notiz Kurz vorstellen: Wir sind fünf, jeder zeigt seinen Teil selbst. Leertaste, Pfeil rechts oder Eingabe gehen weiter, mitten in einem Schritt erledigt die Leertaste den Rest sofort. Escape beendet.
notiz Der Autopilot bedient den Schreibtisch über dieselben Wege wie Maus und Tastatur. Er fährt den Zeiger, klickt und tippt Zeichen für Zeichen, eine Abkürzung an der Oberfläche vorbei gibt es nicht.
notiz Konzept Bootvorgang: Die Firmware startet einen Bootloader, der den Kernel in den Speicher lädt und in seinen Einstiegspunkt springt. Ab dort gehört die Maschine dem Betriebssystem.
notiz Unser Bootloader ist Limine. Laut limine.conf wartet er 0 Sekunden, lädt boot/VibanOS.elf und wünscht sich 1280x720 bei 32 Bit. Dann hängt BeforeRun die Platte ein und OS.Boot startet die Teilsysteme.
notiz Danach läuft in Kernel.cs eine einzige Schleife: Tastatur und Maus lesen, nur Geändertes zeichnen, dann bekommt ein Prozess die CPU. War der Durchlauf schnell, folgen 10 ms Pause.
notiz Frage: Was passiert, wenn ein Befehl abstürzt? Die Shell fängt den Fehler und meldet ihn im Terminal. Andere Fehler fängt die Kernel-Schleife, erst nach drei Fehlern in Folge gibt der Kernel auf.
text Ein eigenes Betriebssystem in C#, gebaut auf COSMOS 3.0 und übersetzt mit NativeAOT. Es startet in QEMU über den
text Bootloader Limine. Diese Vorführung bedient es selbst, mit der Leertaste geht es weiter.

schritt Grundlage auf COSMOS 3
notiz Der Autopilot tut hier nichts, es steht nur die Tafel. Die Eckdaten zeigt das Fenster Über VibanOS aus dem Dock: Kernel COSMOS 3 (C#), Auflösung, 1024 KB simulierter RAM und Dateisystem.
notiz Konzept Schichtenmodell: Unten kapselt eine Hardware-Abstraktionsschicht die Geräte, darüber liegt das eigentliche System. Wer oben programmiert, spricht die Hardware nie direkt an.
notiz COSMOS liefert den Start, Treiber für Tastatur, Maus, Grafik, Netzwerkkarte und FAT, dazu Timer, Threads und den Garbage Collector. Alles darüber, von Shell bis Fenstern, ist VibanOS.
notiz COSMOS 3.0.99 übersetzt C# mit NativeAOT, dem Compiler von .NET 10, vorab in Maschinencode für x64. Das alte IL2CPU der früheren COSMOS-Generation fällt damit weg.
notiz Reflection kennt der Kernel nicht. Deshalb stehen die 99 Befehle von Hand in CommandList.cs, und die Schriften sind als Bytes in FontData.cs einkompiliert statt als Datei geladen.
notiz Nur Kernel.cs und Platform/Hardware.cs benutzen COSMOS. Die I/O-Ports bietet COSMOS nicht öffentlich an, Hardware.cs erreicht sie per UnsafeAccessor. Das gilt nur auf x64 und kann mit Updates brechen.
notiz Frage: Gibt es Benutzer- und Kernelmodus? COSMOS führt alles im Ring 0 aus. VibanOS simuliert ihn: Die Shell gilt als Kernelmode, Prozesse als Usermode, Syscall.Invoke prüft bei jedem Aufruf den Modus.
text COSMOS liefert Start, Treiber und Speicher, alles darüber ist VibanOS. Nur zwei Dateien sprechen mit COSMOS:
text Kernel.cs und Hardware.cs. Der Rest ist normales C#.

schritt Selbsttest und Werkstatt
notiz Auch hier tut der Autopilot nichts. Diese Vortragsansicht kommt aus der Werkstatt: VibanOS meldet jeden Schritt als Zeile JSON über die serielle Schnittstelle, Tasten gehen über QMP zurück.
notiz Konzept Hardware-Abstraktion beim Testen: Ersetzt man die unterste Schicht durch eine Attrappe, läuft der ganze Rest als gewöhnliches Programm auf jedem Rechner.
notiz tools/Preview übersetzt alle Dateien von VibanOS außer Kernel.cs und dem Ordner Platform. Hardware ist dort eine Attrappe: Die Platte ist ein Ordner, den Timer-Interrupt löst der Test selbst aus.
notiz Der Test spielt eine ganze Sitzung durch: Ersteinrichtung, format, Befehle, Fenster, Prozesse, Speicher, Sperren, Nutzerwechsel, Maus. Das sind über 900 Prüfungen und 42 Bildschirmfotos.
notiz Bei jedem Zeichnen vergleicht er das stückweise neu gezeichnete Bild mit einem ganz neu gezeichneten. Die CI lässt ihn bei jedem Pull Request gegen development laufen.
notiz Die Werkstatt ist eine lokale Web-App auf 127.0.0.1, Port 5099. Sie legt je Branch einen eigenen git worktree an, baut mit cosmos build und startet QEMU.
notiz Frage: Reicht der Selbsttest? Nein, ob COSMOS den Code übersetzt und die Hardware mitspielt, zeigt nur die VM. Deshalb baut die CI auch mit cosmos build, und jedes Feature probieren wir in QEMU aus.
text Weil der Rest normales C# ist, prüft ein Selbsttest mit über 700 Prüfungen VibanOS auf jedem Rechner, ganz ohne VM.
text Die Werkstatt holt, baut und startet jeden Branch mit einem Klick.

# -- Oberfläche --

schritt Schreibtisch und Fenster
notiz Der Zeiger öffnet die Aktivitätsanzeige aus dem Dock, schickt sie mit dem gelben Knopf ins Dock und holt sie per Klick zurück. Dann vergrößert der grüne Knopf sie, ein zweiter Klick stellt sie zurück.
notiz Konzept Fenstermanager: Er weiß, welches Fenster wo liegt und welches vorn ist. Gezeichnet wird von hinten nach vorn, das vorderste Fenster bekommt die Tastatur.
notiz In Desktop.cs ist das eine Liste von hinten nach vorn, das letzte Fenster ist aktiv. Ein Klick sucht das Fenster von vorn nach hinten und hängt es ans Ende, so kommt es nach vorn.
notiz Alles zeichnet VibanOS selbst: Menüleiste, Dock mit acht Apps, Fenster und Schrift. Inter und JetBrains Mono liegen vorab gerastert in FontData.cs, Farben und Maße kommen aus Design/Tokens.cs.
notiz Öffnen dauert 200 ms, Schließen 150 ms, Minimieren 300 ms, Zoomen 250 ms. Fortschritt ist vergangene Zeit geteilt durch die Dauer, ein langsames Bild überspringt nur Zwischenstufen.
notiz Öffnen, Schließen und Minimieren zeichnen das Fenster einmal in ein Standbild und strecken nur dieses. Zoom bewegt dagegen das echte Fenster, damit der Inhalt mitwächst.
notiz Frage: Lebt die App im Dock weiter? Ja, Minimieren nimmt nur das Fenster aus der Liste der sichtbaren. Ihr Prozess bleibt, der Punkt unter dem Symbol im Dock zeigt das. Erst Schließen beendet ihn.
text Fenster, Dock und Menüleiste zeichnet VibanOS selbst, nach einem Designsheet im Stil von macOS. Öffnen, Minimieren
text ins Dock und Zoomen sind animiert, jedes Bild rechnet aus der Uhr, wie weit die Bewegung ist.
klick dock aktivitaet
warte 0.8
klick minimieren aktivitaet
warte 0.8
klick dock aktivitaet
warte 0.8
klick zoomen aktivitaet
warte 1
klick zoomen aktivitaet
warte 0.6

schritt Fenster andocken
notiz Der Autopilot zieht die Aktivitätsanzeige an der Titelleiste an den rechten Rand und das Terminal an den linken. Beide füllen danach je eine Hälfte des Schreibtischs.
notiz Konzept Kacheln: Der Fenstermanager legt Fenster selbst nebeneinander, statt sie frei überlappen zu lassen. Man muss nichts mehr hinter anderen Fenstern suchen.
notiz Angedockt wird, wenn die Maus beim Ziehen weniger als 4 Punkte vom Bildschirmrand entfernt ist. Bis zum Loslassen zeigt eine durchscheinende Fläche in der Akzentfarbe, wo das Fenster landet.
notiz Ein Rand ergibt die Hälfte der Fläche zwischen Menüleiste und Dock, eine Ecke ein Viertel. Die Ecke greift 48 Punkte weit am Rand entlang. Während der Vorführung endet die Fläche über der Tafel.
notiz Andocken nutzt dieselbe Bewegung wie der grüne Knopf. Die Größe davor merkt sich das Fenster, zieht man es wieder weg, bekommt es sie zurück. Nur Fenster mit änderbarer Größe docken an.
notiz Ab jetzt steht links das Terminal und rechts die Aktivitätsanzeige. So sieht das Publikum bei jedem Befehl, was im System passiert.
notiz Frage: Was passiert, wenn in der Hälfte schon ein Fenster steht? Dann teilen sich beide die Hälfte. Das gezogene kommt in das Viertel auf der Seite der Maus, das andere rückt in das zweite Viertel.
text Ein Fenster am Bildschirmrand dockt an und füllt die Hälfte. So stehen Terminal und Aktivitätsanzeige ab jetzt
text nebeneinander.
ziehe titel aktivitaet nach rand rechts
warte 0.4
ziehe titel terminal nach rand links
warte 0.4

schritt Bildschirm und Einstellungen
notiz Der Autopilot öffnet die Systemeinstellungen aus dem Dock. Die erste Seite Anzeige zeigt die wählbaren Auflösungen, die aktuelle hervorgehoben, darunter die Grafikkarte. Dann schließt er sie.
notiz Konzept Framebuffer und geänderte Rechtecke: Das Bild liegt als Pixelfeld im Speicher der Grafik. Statt es ganz zu kopieren, schickt man nur die Rechtecke, die sich geändert haben.
notiz VibanOS zeichnet jedes Bild zweimal. Beim ersten Mal wird nur vermessen: Jeder Zeichenbefehl mischt eine Prüfsumme in die Kacheln von 32 Punkten, die er berührt.
notiz Kacheln mit derselben Summe wie im letzten Bild bleiben stehen. Aus dem Rest werden höchstens sechs Rechtecke, sonst eins um alle, und Hardware.Present kopiert nur diese in den Framebuffer.
notiz Ein Klick auf eine Auflösung ruft Hardware.SetScreenMode, umschalten kann nur die VMware-Grafik. Zur Wahl stehen Modi ab 800x600 bis zur Pixelzahl von 1920x1200, gespeichert je Nutzer.
notiz Retina: Hat die Grafik in Breite und Höhe mindestens 1,9 mal so viele Pixel, wie der Rechner Punkte hat, zeichnet VibanOS mit Faktor 2 und doppelt großer Schrift. Fenster und Maus rechnen in Punkten.
notiz Frage: Wie misst man die Bilder je Sekunde? Der Kernel schreibt einmal je Sekunde ins serielle Protokoll, wie viele Bilder es gab und wie lange das langsamste brauchte.
text Die Auflösung lässt sich zur Laufzeit ändern, auf Retina-Bildschirmen zeichnet VibanOS doppelt so fein. Neu
text gezeichnet wird nur, was sich ändert: 71 statt 5 Bilder je Sekunde.
klick dock einstellungen
warte 2.5
klick schliessen einstellungen

# -- Dateien, Rechte, Pipes --

schritt App Dateien
notiz Im Terminal laufen clear, pwd und df. Dann öffnet der Autopilot die App Dateien aus dem Dock, zeigt sie kurz und schließt sie wieder.
notiz Konzept Dateisystem: Es ordnet die Blöcke einer Platte zu Dateien und Ordnern. FAT führt dafür eine Tabelle, die für jeden Cluster den nächsten der Datei nennt.
notiz Den FAT-Treiber bringt COSMOS mit. Hardware.MountDisk hängt beim Start die erste FAT-Partition unter /mnt ein, danach arbeitet VibanOS mit den normalen .NET-Klassen File und Directory.
notiz pwd zeigt den Ordner der Shell, nach der Anmeldung den eigenen Home-Ordner unter /mnt/home. df holt über COSMOS Blockzahl und Blockgröße und zeigt gesamt, belegt und frei.
notiz cp und mv nehmen genau zwei Namen und überschreiben nichts. Weil FAT Groß- und Kleinschreibung nicht unterscheidet, lehnt mv a.txt A.txt ab: Das wäre dieselbe Datei.
notiz Dateien zeigt links unter Orte den Home-Ordner und die Platte VIBANOS, rechts Name, Größe und Art. Sie prüft jeden Zugriff wie das Terminal, ein Doppelklick öffnet den Texteditor.
notiz Frage: Warum ist der freie Platz in Dateien nicht ständig aktuell? Der FAT-Treiber liest dafür jedes Mal die ganze Belegungstabelle. Dateien fragt nur beim Ordnerwechsel, Anlegen und Löschen.
text Die App Dateien zeigt die FAT-Festplatte mit Ordnern und Spalten. Im Terminal kommen cp, mv, pwd und df dazu.
befehl clear
befehl pwd
befehl df
klick dock dateien
warte 2.5
klick schliessen dateien

schritt Dateirechte wie Unix
notiz Im Terminal legt write die Datei notiz.txt mit Text an. chmod 640 setzt ihre Rechte und meldet sie als Zeile, ls -l zeigt danach für jeden Eintrag Rechte, Besitzer und Gruppe.
notiz Konzept Zugriffskontrolle wie Unix: Jede Datei hat Besitzer, Gruppe und je drei Bits r, w, x für Besitzer, Gruppe und andere. 640 heißt rw für den Besitzer, r für die Gruppe, nichts für andere.
notiz Zentrale Prüfstelle: Dateibefehle, Umleitungen, Texteditor und die App Dateien fragen alle Vfs.CanAccess. Weil es nur diese eine Stelle gibt, kommt kein Weg an der Prüfung vorbei.
notiz FAT kennt keine Rechte, deshalb stehen sie in system/permissions.txt, eine Zeile je Eintrag: Rechte, Besitzer, Gruppe, Pfad. Neue Dateien bekommen 644, neue Ordner 755, Home-Ordner 700.
notiz Ohne eigene Zeile erbt ein Eintrag vom nächsten Ordner darüber, aber ohne w für Gruppe und andere, wie mit umask 022. Gespeichert wird sicher: erst in eine .new-Datei, dann umbenennen.
notiz Geprüft wird wie unter Unix: x an jedem Ordner auf dem Weg, r zum Lesen, w am Ordner zum Anlegen. Strenger als Unix braucht Löschen auch w am Eintrag selbst. chmod darf nur der Besitzer.
notiz Frage: Kann root die Datei trotz 640 lesen? Ja. root und Administratoren mit sudo dürfen in Vfs.CanAccess alles, auch chmod an fremden Dateien. Die Bits gelten für alle anderen.
text FAT kennt keine Rechte, deshalb führt VibanOS sie in einer eigenen Datei und prüft jeden Zugriff an einer Stelle,
text im Terminal wie in der App Dateien. Besitzer, Gruppe und drei Ziffern wie unter Linux.
befehl clear
befehl write notiz.txt Hallo aus VibanOS
befehl chmod 640 notiz.txt
befehl ls -l

schritt Pipes und Umleitung
notiz Im Terminal zählt help | wc die Zeilen der Hilfe, help | grep Rechte filtert sie. Dann schreibt ls -l > liste.txt die Liste in eine Datei, und grep notiz < liste.txt sucht darin.
notiz help gibt für jeden der 99 Befehle eine Zeile aus und am Ende einen Hinweis, wc meldet also 100 Zeilen. grep unterscheidet Groß- und Kleinschreibung, Rechte trifft ls, chmod, sudo, peek und poke.
notiz Konzept Pipes und Umleitung: Die Ausgabe eines Programms wird zur Eingabe des nächsten, ohne dass eines das andere kennt. Unter Unix verbindet der Kernel beide über einen Puffer.
notiz In VibanOS zerlegt Shell.Execute die Zeile an |, <, > und >> außerhalb von Anführungszeichen. Während ein Befehl läuft, landet alles aus shell.WriteLine in einer Liste statt im Terminal.
notiz Diese Liste bekommt der nächste Befehl als shell.Input. Kein Befehl musste umgebaut werden, nur die Filter grep, wc, head, tail und sort lesen shell.Input.
notiz Fehler über shell.Error gehen nie in die Pipe, sondern immer ins Terminal, wie stderr. Eine fehlende Zieldatei legt die Shell vorher leer an, deshalb steht liste.txt selbst in der Liste.
notiz Frage: Laufen die Befehle einer Pipe gleichzeitig wie unter Unix? Nein, nacheinander: Der erste läuft ganz durch, dann bekommt der nächste seine Zeilen. Befehle mit Rückfrage lehnt die Pipe ab.
text Pipes und Umleitungen verbinden Befehle wie unter Linux. Kein Befehl musste dafür umgebaut werden: Die Shell
text schneidet die Ausgabe mit und reicht sie als Eingabe weiter.
befehl clear
befehl help | wc
befehl help | grep Rechte
befehl ls -l > liste.txt
befehl grep notiz < liste.txt

# -- Prozesse und Kontextwechsel --

schritt Prozesse mit eigenem Stack
notiz Im Terminal starten start counter und start clock zwei Beispielprozesse, zaehler=$! und uhr=$! merken sich ihre Nummern. ps zeigt PID, Name, Zustand, Priorität, Nutzer, Schritte und Ausgabe.
notiz Rechts in der Aktivitätsanzeige steigen die Zahl der Prozesse und der belegte Speicher. Die Tabelle zeigt Zustand und Ausgabe, in der Speicherkarte färbt sich für jeden neuen Prozess ein Rahmen.
notiz Konzept Prozess und Prozesskontrollblock: Zu jedem Prozess gehören Nummer, Zustand, Besitzer und sein Kontext aus Stack und Registern. Die Zustände sind bereit, läuft, blockiert und beendet.
notiz Die Klasse Process ist der Kontrollblock. Context gibt jedem Prozess einen eigenen Thread mit 256 KiB Stack, die Register sichert die Interrupt-Routine von COSMOS beim Wechsel.
notiz counter zählt in einer lokalen Variable und ruft dann Yield. Die Variable liegt auf seinem Stack und übersteht jeden Wechsel. clock schreibt bei jedem Schritt die Uhrzeit in seine Ausgabe.
notiz Standard ist Round Robin, und zwar kooperativ: Ein Prozess behält die CPU, bis er Yield ruft, blockiert oder endet. Höchstens 64 Prozesse gibt es, jeder bekommt beim Start einen Rahmen von 4 KB.
notiz Frage: Warum stehen terminal und aktivität in ps? Jedes offene Fenster ist ein Prozess ohne eigenes Programm. Der Scheduler zählt ihn mit, einen Stack und einen Kontextwechsel braucht er nicht.
text Jeder Prozess läuft in einem eigenen Kontext mit eigenem Stack. Auch offene Apps sind Prozesse, die
text Aktivitätsanzeige rechts zählt alle mit.
befehl clear
befehl start counter
befehl zaehler=$!
befehl start clock
befehl uhr=$!
befehl ps

schritt Kontextwechsel
notiz Auf dem Beamer: block legt den Zähler still, und ps | grep counter zeigt ihn als blockiert. unblock macht ihn wieder bereit. Dann zeigt context seinen Thread, seinen Stack und die gesicherten Register.
notiz Ein Prozess ist bereit, laufend, blockiert oder beendet. Der Scheduler wählt nur unter den bereiten. Beim Kontextwechsel werden Register und Stackzeiger des alten gesichert und die des neuen geladen.
notiz Jeder Prozess hat in VibanOS einen Context mit eigenem Thread und 256 KB Stack. Es läuft immer genau einer, Kernel oder Prozess, wie bei einem Staffelstab. Deshalb braucht der übrige Code keine Sperren.
notiz Die Register legt die Interrupt-Routine von COSMOS beim Wechsel auf dem Stack des Threads ab. context liest dort mit Hardware.InspectThread 18 Werte, von RIP bis R15. Bei RIP macht er weiter.
notiz block setzt nur den Zustand Blocked, und ProcessManager.Tick wählt nur bereite Prozesse. Der Zählerstand ist eine lokale Variable auf seinem Stack und übersteht das. unblock macht ihn wieder bereit.
notiz Einen eigenen Wechsel in Assembler gibt es nicht, denn der Garbage Collector kennt nur bei COSMOS angemeldete Stacks. Der Kernel läuft im Leerlauf-Thread, deshalb dauert der Wechsel zu einem Prozess bis zu 10 ms.
notiz Frage: Wird ein Prozess mitten im Code unterbrochen? Nein, er behält die CPU bis Yield, Block oder Ende. Erzwungene Zeitscheiben bräuchten einen Schutz für alle gemeinsamen Daten des Kerns.
text Ein blockierter Prozess bekommt keine CPU, bis er geweckt wird. Wer die CPU abgibt, bleibt mitten im Programm
text stehen: context zeigt seinen Stack und die gesicherten Register.
befehl clear
befehl block $zaehler
befehl ps | grep counter
befehl unblock $zaehler
befehl context $zaehler

# -- Interrupts, Signale, Netzwerk --

schritt Timer-Interrupt
notiz Auf dem Beamer: interrupts zeigt für Timer, Tastatur und COM1 je IRQ, Zähler und Quelle. COM1 wird nur abgefragt und bleibt bei 0. Dann wartet sleep 1 eine Sekunde, und uptime zeigt die Laufzeit in Ticks.
notiz Ein Timerbaustein löst in festen Abständen einen Interrupt aus. Die CPU unterbricht, was sie gerade tut, und springt in eine kurze Behandlungsroutine. Darauf bauen Uhr, Wartezeiten und Zeitscheiben auf.
notiz VibanOS meldet beim Start über Hardware.StartTimer bei COSMOS einen Rückruf alle 10 ms an, also 100 Mal je Sekunde. Der PIT liefert dafür IRQ0. Die Tastatur zählt VibanOS je abgeholter Taste.
notiz Der Rückruf InterruptManager.OnTimer läuft im Interrupt. Er darf nichts ausgeben, nichts anlegen und keine Liste anfassen, sonst stürzt COSMOS ab. Deshalb rechnet er nur Zähler hoch.
notiz Kommt der Gast nicht nach, verschluckt QEMU Interrupts. Auf dem Mac kamen rund 78 statt 100 je Sekunde, die Uhr ging 22 Prozent nach. OnTimer zählt die fehlenden Ticks an der CPU-Uhr nach.
notiz sleep 1 ist ein Job und wartet bis 100 Ticks nach jetzt, ohne die Kernel-Schleife anzuhalten. uptime nennt auch die nachgezählten Ticks. slice gibt Prozessen bis zu 10 Ticks Zeitscheibe.
notiz Frage: Geht die Uhr vor, wenn QEMU verschluckte Interrupts später im Schwall nachliefert? Nein, ein Interrupt zählt höchstens einen Tick über die CPU-Uhr hinaus. Das kommt etwa unter KVM vor.
text Alle 10 ms kommt ein echter Timer-Interrupt. Verschluckt QEMU welche, zählt VibanOS sie an der CPU-Uhr nach.
text Darauf bauen sleep, uptime und die Zeitscheiben.
befehl clear
befehl interrupts
befehl sleep 1
befehl uptime

schritt Signale
notiz Auf dem Beamer: signal STOP hält die Uhr an, ps zeigt sie als angehalten, CONT setzt sie fort. Dann beendet kill erst die Uhr und dann den Zähler, für jedes Ende erscheint eine Mitteilung.
notiz Signale sind kurze Nachrichten des Systems an einen Prozess. Wie unter Unix hält STOP an, CONT setzt fort und TERM beendet. Ein Prozess kann für ein Signal einen eigenen Handler haben.
notiz VibanOS kennt TERM, STOP, CONT und USR1, auch mit SIG davor oder als Linux-Nummern 15, 19, 18 und 10. Die Standardreaktion steht in Process.OnSignal. Der Zähler fängt USR1 ab und beginnt wieder bei 1.
notiz Angehalten ist nur ein Merker Stopped, kein eigener Zustand. So kann ein Prozess angehalten sein und zugleich auf eine Sperre warten. ProcessManager.Tick überspringt angehaltene Prozesse.
notiz Nach signal TERM steht ein Prozess als beendet in ps, kill nimmt ihn auch aus der Liste. ProcessManager.Release gibt seinen Speicher frei, LockTable.ReleaseAll seine Sperren und Plätze in Warteschlangen.
notiz Wartet er noch mitten im Programm, bekommt er beim nächsten Tick die CPU ein letztes Mal. Yield wirft dann ProcessKilled, sein Stack wird abgebaut, und seine finally-Blöcke räumen noch auf.
notiz Frage: Warum wird der Stack weitergegeben? COSMOS 3.0.99 gibt den Stack eines beendeten Threads nicht frei, jeder neue Thread kostete sonst 256 KB für immer. Darum übernimmt ihn der nächste Prozess.
text Signale halten Prozesse an, setzen sie fort oder beenden sie. kill schickt TERM: Der Prozess endet, gibt alle
text Sperren frei, und sein Stack geht an den nächsten Prozess.
befehl clear
befehl signal $uhr STOP
befehl ps | grep clock
befehl signal $uhr CONT
befehl kill $uhr
befehl kill $zaehler

schritt Netzwerk
notiz Auf dem Beamer: ifconfig zeigt Karte, MAC, Adresse, Maske, Gateway und die gezählten Pings. ping 10.0.2.2 schickt vier Echos, eins je Sekunde, und meldet jede Antwort mit ihrer Zeit in ms.
notiz Netzwerk ist in Schichten gebaut. Die Karte schickt Ethernet-Rahmen, ARP findet zur IP-Adresse die MAC, IPv4 adressiert die Pakete. Ein ICMP Echo Request mit seinem Echo Reply ist der Ping.
notiz COSMOS 3.0.99 bringt Treiber für e1000, e1000e und virtio-net mit, dazu Ethernet, ARP, IPv4, ICMP, UDP, TCP, DHCP und DNS. Einen eigenen Kartentreiber braucht VibanOS deshalb nicht.
notiz Der Treiber net0 gibt der Karte beim Start fest 10.0.2.15 mit Maske 255.255.255.0 und Gateway 10.0.2.2, passend zum Netz von QEMU. Die Pakete zählt COSMOS nicht öffentlich, ifconfig zählt eigene Pings.
notiz ping ist ein Job wie sleep. Jeder Schritt fragt ohne Warten nach, ob die Antwort mit genau dieser Nummer da ist. Nach einer Sekunde ohne Antwort gilt das Echo als verloren, verspätete Antworten fallen weg.
notiz Eine Grenze hat COSMOS beim ersten Paket an ein Ziel: Es wartet auf die ARP-Antwort und hält so lange alles an. Im eigenen Netz lässt ping deshalb nur das Gateway zu, nur das antwortet in QEMU.
notiz Frage: Warum keine Adresse per DHCP? Der DhcpClient von COSMOS wartet blockierend bis zu fünf Sekunden je Antwort. In der Kernel-Schleife darf aber nichts blockieren, sonst stünde die Oberfläche still.
text Die Netzwerkkarte und das Protokoll bis ICMP bringt COSMOS mit. VibanOS gibt ihr eine feste Adresse und fragt
text QEMU mit ping.
befehl clear
befehl ifconfig
befehl ping 10.0.2.2

# -- Deadlocks: die speisenden Philosophen --

schritt Die speisenden Philosophen
notiz Auf dem Beamer: Die App Philosophen geht auf. Links steht der runde Tisch mit fünf Plätzen und Gabeln, in der Mitte zählt er die Mahlzeiten. Rechts stehen die Liste, der Banker-Schalter und zwei Knöpfe.
notiz Das Problem stammt von Dijkstra. Fünf Prozesse teilen sich fünf Betriebsmittel, und jeder braucht zwei davon zugleich. Es zeigt, wie aus harmlosem Teilen ein Deadlock werden kann.
notiz Jeder Philosoph ist ein echter Prozess mit eigenem Stack, von Platon über Sokrates, Kant und Hegel bis Konfuzius. Die Gabeln sind die Betriebsmittel gabel1 bis gabel5 mit je einer Einheit in OS.Locks.
notiz Jeder nimmt erst die linke, dann die rechte Gabel. Ist eine belegt, blockiert ihn OS.Locks.Request, er gibt mit Yield ab und fragt nach dem Wecken erneut. Nach dem Essen legt er beide zurück.
notiz Gewartet wird am Timer-Interrupt: Denken dauert 0,8 bis knapp 2,4 Sekunden, Essen 1 bis knapp 2 Sekunden. So isst jeder gleich schnell, egal wie viele Prozesse laufen.
notiz Grau denkt, gelb ist hungrig und wartet, grün isst, rot steckt im Deadlock. Eine gehaltene Gabel wandert neben den Teller ihres Halters. Die Gabeln zeigt auch der Befehl locks im Terminal.
notiz Frage: Ist das nur eine Animation? Nein, es sind fünf Prozesse, ps zeigt sie von platon bis konfuzius. Das Fenster liest nur ab, wer welche Gabel hält, und zeichnet neu, wenn sich am Tisch etwas ändert.
text Fünf Philosophen, fünf Gabeln. Jeder Philosoph ist ein Prozess, jede Gabel ein Betriebsmittel. Essen darf nur,
text wer beide Gabeln neben sich hat. Grün isst, gelb wartet, grau denkt.
klick dock philosophen
warte 3

schritt Deadlock
notiz Auf dem Beamer: Nach dem Klick auf Deadlock erzwingen steht oben Alle greifen zu, und jeder nimmt seine linke Gabel. Dann werden die Plätze rot, und ein gepunkteter Kreis verbindet sie.
notiz Nach Coffman braucht ein Deadlock vier Bedingungen zugleich: wechselseitigen Ausschluss, Halten und Warten, keinen Entzug und zyklisches Warten. Fehlt eine davon, kann keiner entstehen.
notiz Hier gelten alle vier. Eine Gabel hat nur eine Einheit, jeder hält die linke und wartet auf die rechte, niemand nimmt ihm eine weg, und Konfuzius wartet auf die Gabel von Platon.
notiz DiningTable.ForceDeadlock besetzt leere Plätze und zählt eine Runde hoch. Wer sie nicht mitgemacht hat, bricht Denken oder Essen ab, nimmt die linke Gabel und wartet bis zu 150 Ticks auf die anderen.
notiz LockTable.FindDeadlock reduziert zuerst den Betriebsmittelgraphen. Wer seine Anforderung aus dem freien Rest decken kann, wird in Gedanken fertig und gibt alles zurück. Sperren zählen mit, Semaphoren nicht.
notiz Wer übrig bleibt, wird nie fertig. Von ihm aus folgt VibanOS im Wartet-auf-Graphen den Kanten, bis ein Prozess zum zweiten Mal kommt. Das ist der Zyklus, die Tischmitte zählt seine Glieder.
notiz Frage: Sucht VibanOS ständig? Nein, das Fenster sucht nur, wenn sich am Tisch etwas ändert, denn die Suche geht über alle Betriebsmittel und Sperren. Im Terminal tut deadlock check dasselbe.
text Jetzt greifen alle zugleich zu ihrer linken Gabel. Jeder hält eine und wartet auf die seines Nachbarn. VibanOS
text findet den Zyklus im Wartet-auf-Graphen.
klick knopf philosophen deadlock
warte 3

schritt Auflösen
notiz Auf dem Beamer: Der Knopf Auflösen ist nur im Deadlock blau. Ein Klick beendet einen Philosophen aus dem Zyklus, sein Platz wird grau und zeigt beendet. Sein Nachbar bekommt die freie Gabel und isst.
notiz Nach dem Erkennen gibt es zwei Wege aus dem Deadlock. Entweder man beendet Prozesse aus dem Zyklus, oder man entzieht ihnen Betriebsmittel und setzt sie auf einen früheren Stand zurück.
notiz VibanOS beendet einen Prozess. DiningTable.Resolve nimmt den ersten Philosophen im gefundenen Zyklus und ruft OS.Processes.Kill auf, also denselben Weg wie der Befehl kill im Terminal.
notiz Beim Beenden ruft ProcessManager.Release LockTable.ReleaseAll auf. Seine Gabel und sein angemeldeter Bedarf verschwinden, und jeder, der auf ein Betriebsmittel wartet, wird geweckt und fragt erneut an.
notiz Ein Kreis bricht, wenn ein Glied fehlt. Der Nachbar, der auf die frei gewordene Gabel wartete, bekommt sie und isst. Danach legt er beide ab, und die Kette löst sich Platz für Platz.
notiz Der leere Platz bleibt leer, bis Deadlock erzwingen ihn mit DiningTable.Fill neu besetzt. Das Ende meldet wie bei kill eine Mitteilung, und ps zeigt den Prozess nicht mehr.
notiz Frage: Welcher Prozess wird beendet? Der erste im gefundenen Zyklus. Kosten wie Laufzeit, Priorität oder Fortschritt wägt VibanOS dabei nicht ab, anders als manche Lehrbuchverfahren.
text VibanOS beendet einen Prozess aus dem Zyklus und gibt seine Gabeln frei. Die anderen essen weiter.
klick knopf philosophen aufloesen
warte 3

schritt Banker-Algorithmus
notiz Auf dem Beamer: Der Schalter Banker-Algorithmus geht an, dann kommt wieder Deadlock erzwingen, und der leere Platz wird neu besetzt. Diesmal bleibt der Kreis aus, oben steht Banker greift ein.
notiz Der Banker-Algorithmus von Dijkstra vermeidet Deadlocks, statt sie zu erkennen. Er vergibt nur, wenn der Zustand danach sicher ist. Sicher heißt, es gibt eine Reihenfolge, in der jeder fertig wird.
notiz Dafür meldet jeder Prozess vorher seinen Höchstbedarf an. Jeder Philosoph ruft am Anfang OS.Locks.Claim für seine linke und seine rechte Gabel mit je einer Einheit auf.
notiz Ist die Gabel frei, vergibt LockTable.Safe sie probeweise. Dann läuft dieselbe Reduktion wie bei der Erkennung, nur mit Höchstbedarf minus Gehaltenem als Bedarf. Bleibt einer hängen, wartet der Anfragende.
notiz Halten vier ihre linke Gabel, bekommt der Fünfte seine nicht, obwohl sie frei ist, sonst hielte jeder eine. In der Liste steht Banker hält ihn zurück. Sein Nachbar nimmt sie als rechte Gabel und isst.
notiz Der Schalter weckt alle Wartenden, sie fragen neu an. Wer mehr anfordert, als er angemeldet hat, bricht mit einem Fehler ab, denn darauf verlässt sich der Algorithmus. Sperren kennt der Banker nicht.
notiz Frage: Warum nicht immer Banker? Jeder muss seinen Höchstbedarf vorher kennen, jede Anforderung kostet eine Prüfung über alle Prozesse, und manche harmlose Vergabe wird abgelehnt.
text Mit dem Banker-Algorithmus gibt es eine Gabel nur, wenn danach noch jeder fertig werden kann. Der Deadlock entsteht
text gar nicht erst, einer wartet etwas länger.
klick knopf philosophen banker
warte 0.6
klick knopf philosophen deadlock
warte 4

schritt Zusammenfassung
notiz Auf dem Beamer: Der Banker-Algorithmus geht wieder aus, das Fenster Philosophen schließt sich, und rm löscht notiz.txt und liste.txt aus den Schritten zu Rechten und Pipes.
notiz Beim Schließen beendet DiningTable.Clear alle fünf Philosophen still, ohne Mitteilung. ReleaseAll gibt ihre Gabeln frei, die Gabeln selbst bleiben in OS.Locks stehen.
notiz COSMOS liefert Start, Treiber und Speicher, nur Kernel.cs und Hardware.cs sprechen mit ihm. Fenster, Dock und Menüleiste zeichnet VibanOS selbst, nach einem Designsheet im Stil von macOS.
notiz FAT kennt keine Rechte, deshalb stehen sie in system/permissions.txt und werden an einer Stelle geprüft. Bei Pipes fängt die Shell die Ausgabe ab und reicht sie weiter, nur Filter wie grep und wc lesen sie.
notiz Bei den Prozessen gibt es einen echten Kontextwechsel mit eigenem Stack, einen Timer-Interrupt alle 10 ms mit nachgezählten Ticks, Signale wie unter Unix und ping über den Netzwerkstapel von COSMOS.
notiz Bei den Deadlocks zeigen die Philosophen die vier Bedingungen nach Coffman, das Erkennen im Wartet-auf-Graphen, das Auflösen durch Beenden und das Vermeiden mit dem Banker-Algorithmus.
notiz Dann übergebe ich an Niclas. Er zeigt Fenstergröße, Ordner kopieren und löschen, Umbenennen in Dateien, Skripte sowie Nutzer mit Gruppen.
text Grundlage, Oberfläche, Dateien und Rechte, Pipes, Kontextwechsel, Timer-Interrupt, Netzwerk und Deadlocks.
text Zum Schluss räumt VibanOS auf: der Tisch, der Banker-Algorithmus und die Dateien vom Anfang.
klick knopf philosophen banker
warte 0.4
klick schliessen philosophen
warte 0.6
befehl clear
befehl rm notiz.txt
befehl rm liste.txt
befehl clear

# ==== Teil Niclas: Fenstergröße, Dateien, Skripte, Nutzer ====
sprecher Niclas

schritt Fenstergröße
notiz Dateien geht auf, dann packt der Autopilot die Ecke unten rechts und zieht sie zur Bildschirmmitte. Der Zeiger wird zum schrägen Doppelpfeil, linker und oberer Rand bleiben stehen, die Breite stößt an die Mindestbreite.
notiz Danach vergrößert der grüne Knopf das Fenster mit einer Animation auf die Fläche zwischen Menüleiste und Dock, in der Vorführung bis über die Tafel. Ein zweiter Klick stellt Lage und Größe von vorher her, dann schließt es sich.
notiz Konzept: Eine Oberfläche ist ereignisgesteuert. Der Fenstermanager kennt die Stapelreihenfolge der Fenster und prüft bei jedem Klick von vorn nach hinten, welches Fenster getroffen ist. Nur dieses bekommt das Ereignis.
notiz In VibanOS liest die Kernel-Schleife in jedem Durchlauf Tastatur und Maus und gibt sie an den Desktop. Der prüft erst Menüleiste und Dock, dann die Fenster von vorn nach hinten: zuerst den Rand, dann die Knöpfe, dann Titelleiste und Inhalt.
notiz Window.EdgeAt sagt, welcher Rand unter der Maus liegt. Ein Rand greift 4 Punkte nach innen und außen, eine Ecke 12 Punkte an beiden Rändern entlang, sonst träfe man die runden Ecken kaum. Daraus wählt der Desktop einen von vier Doppelpfeilen.
notiz Desktop.ResizeTo hält den gegenüberliegenden Rand fest, Dateien wird nie kleiner als 560 mal 280 Punkte. Vor dem Zoom merkt sich das Fenster Lage und Größe in NormalX bis NormalHeight. Wer danach von Hand zieht, hebt den Zoom auf.
notiz Frage: Wird beim Ziehen jedes Bild ganz neu gezeichnet? Nein. Jeder Zeichenbefehl hinterlässt in Kacheln von 32 Punkten eine Prüfsumme. Neu gezeichnet und an die Grafikkarte geschickt werden nur Kacheln, deren Summe sich geändert hat.
text Jedes Fenster lässt sich an Rändern und Ecken größer und kleiner ziehen, dort wird der Zeiger zum Doppelpfeil.
text Der grüne Knopf vergrößert es ganz, ein zweiter Klick holt die alte Größe zurück.
klick dock dateien
warte 0.6
ziehe ecke dateien nach mitte
warte 0.6
klick zoomen dateien
warte 0.8
klick zoomen dateien
warte 0.6
klick schliessen dateien

schritt Ordner kopieren und löschen
notiz Im Terminal entsteht der Ordner projekt mit der Datei notiz.txt. cp -r kopiert ihn samt Inhalt nach sicherung, und ls sicherung zeigt, dass notiz.txt auch in der Kopie liegt.
notiz cp -r projekt projekt/innen wird abgelehnt: Ein Ordner passt nicht in sich selbst, die Kopie würde endlos weiter kopiert. Danach löscht rm -r erst sicherung, dann projekt. Beide Male nennt die Rückfrage den Inhalt, und ja bestätigt.
notiz Konzept: Ein Kernel darf nie lange am Stück arbeiten, sonst reagieren Maus und Bildschirm nicht mehr. Lange Arbeit wird in kleine Schritte zerlegt, wie beim kooperativen Multitasking. Dazu gilt alles oder nichts: erst alles prüfen, bei Abbruch aufräumen.
notiz cp -r und rm -r starten einen Job der Shell, CopyJob und RemoveJob. In jedem Durchlauf der Kernel-Schleife ruft OS.Tick die Shell auf, und der Job macht einen Schritt mit höchstens einer Dateioperation. Dateien kopiert cp -r in Stücken von 64 KB.
notiz Zuerst liest FolderTree den Ordner ein, je Schritt einen Ordner, höchstens 2000 Einträge. Dann wird jeder Eintrag geprüft: Leserecht bei cp, Schreibrecht bei rm, und nichts aus Vfs.IsFixed. Ist nur einer nicht erlaubt, passiert gar nichts.
notiz rm -r löscht erst die Dateien, dann die Ordner von innen nach außen. Vor jedem Eintrag prüfen beide Jobs die Rechte neu. Solange ein Job läuft, steht sein Fortschritt statt des Prompts in der Eingabezeile, neue Befehle gehen erst danach.
notiz Frage: Was passiert bei Escape mitten im Kopieren? cp -r entfernt in weiteren Schritten genau das, was es selbst angelegt hat, das Neueste zuerst. Bei rm -r bleibt schon Gelöschtes gelöscht, die Meldung sagt, wie viele Einträge es waren.
text cp -r kopiert einen Ordner samt Inhalt, rm -r löscht ihn nach einer Rückfrage. Beides arbeitet in kleinen Schritten,
text damit die Oberfläche bedienbar bleibt, und Escape bricht ab.
befehl clear
befehl mkdir projekt
befehl write projekt/notiz.txt Hallo
befehl cp -r projekt sicherung
befehl ls sicherung
befehl cp -r projekt projekt/innen
befehl rm -r sicherung
befehl ja
befehl rm -r projekt
befehl ja

schritt Umbenennen und Löschen in Dateien
notiz Im Terminal entsteht notiz.txt. In der App Dateien wählt der Autopilot die Zeile und klickt Umbenennen. Im Feld springt er mit Pfeil hoch an den Anfang des Namens und tippt alt- davor.
notiz Eingabe übernimmt den Namen, die Datei heißt jetzt alt-notiz.txt und bleibt gewählt. Dann klickt er Löschen. Die Statuszeile fragt, ob die Datei wirklich gelöscht werden soll, mit einem roten Knopf Löschen, und Eingabe bestätigt. Einen Papierkorb gibt es nicht.
notiz Konzept: Jeder Zugriff muss durch dieselbe Prüfung, egal ob er aus dem Terminal oder der Oberfläche kommt. Diese eine Stelle heißt in der Vorlesung Referenzmonitor: Sie wird bei jedem Zugriff gefragt und lässt sich nicht umgehen.
notiz Dateien fragt dieselbe Prüfung Vfs.CanAccess wie mv und rm. Umbenennen und Löschen brauchen Schreibrecht am Ordner und, strenger als Unix, auch am Eintrag selbst. root und Administratoren mit sudo lässt CanAccess immer durch.
notiz Auch für root tabu ist alles aus Vfs.IsFixed: die Wurzel, home, jeder Home-Ordner und der Systemordner samt Nutzerdatei. Dazu kommt der Ordner, in dem das Terminal gerade steht. Ordner löscht die App nur, wenn sie leer sind.
notiz Ein neuer Name darf nicht leer sein und kein ~ oder Zeichen wie Schrägstrich, Doppelpunkt oder Fragezeichen enthalten. Nur Groß und klein ändern geht nicht, denn FAT unterscheidet das nicht. Ein vorhandener Name wird nie überschrieben.
notiz Frage: Was, wenn jemand die Datei zwischen Rückfrage und Bestätigung im Terminal ändert? Dateien prüft vor dem Ausführen alles ein zweites Mal. So gilt die Prüfung zum Zeitpunkt der Nutzung und nicht nur zum Zeitpunkt der Frage.
text Die App Dateien benennt um und löscht, mit denselben Prüfungen wie mv und rm im Terminal. Vor dem Löschen
text fragt sie nach, denn einen Papierkorb gibt es nicht.
befehl clear
befehl write notiz.txt Hallo aus VibanOS
klick dock dateien
warte 0.6
klick knopf dateien notiz.txt
warte 0.4
klick knopf dateien umbenennen
warte 0.3
taste hoch
tippe alt-
warte 0.3
taste enter
warte 0.6
klick knopf dateien loeschen
warte 0.8
taste enter
warte 0.6
klick schliessen dateien

schritt Skripte
notiz Mit echo entsteht runde.sh. Das Zeichen > legt die Datei neu an oder überschreibt sie, >> hängt eine Zeile an. Der Rückstrich vor $x sorgt dafür, dass im Skript wirklich $x steht und x erst beim Ausführen eingesetzt wird.
notiz cat zeigt die drei Zeilen, sh runde.sh gibt Runde eins, Runde zwei und Runde drei aus. Dann hängt echo die Zeile unsinn an. Der zweite Lauf zählt wieder drei Runden, meldet den unbekannten Befehl und bricht in Zeile 4 ab.
notiz Konzept: Die Shell ist ein Interpreter für eine Kommandosprache. Ein Skript bündelt Befehle zu einem Ablauf, der ohne Eingriff durchläuft, wie früher die Stapelverarbeitung. Variablen, Bedingungen und Schleifen machen daraus ein kleines Programm.
notiz Ein Skript ist in VibanOS ein ScriptJob der Shell, kein eigener Prozess. Je Durchlauf der Kernel-Schleife führt es eine Zeile aus, deshalb bleibt die Oberfläche bedienbar. Startet eine Zeile selbst Arbeit in Schritten, etwa sleep oder rm -r, wartet das Skript darauf.
notiz Vor dem Start ordnet sh jedem if sein else und fi und jedem for sein done zu und merkt sich die Sprungziele. Ein Zähler pc zeigt dann auf die nächste Zeile, wie ein Befehlszähler. Leere Zeilen und Kommentare überspringt sh, die Zeilennummern der Datei bleiben.
notiz Meldet eine Zeile einen Fehler, bricht das Skript mit ihrer Nummer ab, ähnlich wie set -e in der Bash. Escape bricht es ab, ein Nutzerwechsel beendet es. Grenzen: 64 KB je Skript, 8 Skripte ineinander, 1000 Werte je for.
notiz Frage: Läuft autostart.sh auch für root? Nein. Für root und alle Nutzer mit Systemrechten überspringt VibanOS sie und sagt das im Terminal, sonst könnte jemand einem Administrator Befehle unterschieben.
text sh führt eine Textdatei Zeile für Zeile aus, mit Variablen, if, for und sleep, ohne das System anzuhalten.
text Eine autostart.sh im eigenen Ordner läuft bei jeder Anmeldung.
befehl clear
befehl echo ""for x in eins zwei drei"" > runde.sh
befehl echo ""echo Runde \$x"" >> runde.sh
befehl echo done >> runde.sh
befehl cat runde.sh
befehl sh runde.sh
befehl echo unsinn >> runde.sh
befehl sh runde.sh

schritt Nutzer und Gruppen
notiz whoami zeigt den angemeldeten Nutzer root, users alle Nutzer mit Nummer, Name und Gruppen. groups zeigt die Gruppen von root, darunter admin. perms listet seine fünf Systemrechte, als Herkunft steht dort root selbst und keine Gruppe.
notiz Konzept: Authentifizierung klärt, wer jemand ist, Autorisierung, was er darf. Passwörter speichert man nie im Klartext, sondern als Hash mit Salt. Der Salt macht gleiche Passwörter verschieden und vorberechnete Tabellen nutzlos.
notiz VibanOS schreibt je Nutzer eine Zeile in system/users.txt: Nummer, Name, Salt, Hash, Home-Ordner, Gruppen. Erst entsteht users.txt.new, dann wird umbenannt, so zerstört ein Fehler nichts. Den Systemordner erreichen nur root und Administratoren mit sudo.
notiz Rechte hängen an Gruppen und stehen in system/groups.txt. admin hat immer alle fünf: UserManage, Shutdown, DriverManage, ProcessKillAny und ChangePermissions. users hat keine. Beide Gruppen gehören zum System und lassen sich nicht löschen.
notiz Jeder Befehl nennt das Recht, das er braucht, Shell.Run prüft es vor dem Ausführen. Außer bei root gilt ein Recht nur, solange sudo den Befehl ausführt. sudo dürfen nur Mitglieder von admin, und es fragt jedes Mal nach dem Passwort.
notiz Am Anmeldebildschirm legt sich jeder mit Name und zweimal Passwort selbst einen Nutzer an, aber immer nur in der Gruppe users. Administratoren macht nur ein Administrator. Nach drei falschen Passwörtern sperrt die Anmeldung für 5 Sekunden.
notiz Frage: Warum kein SHA-256? Die Kryptografie von .NET braucht die Kryptobibliothek des Wirtssystems, die gibt es im COSMOS-Kernel nicht. Der Hash ist ein eigenes FNV-1a mit 64 Bit und 4096 Runden, nicht kryptografisch sicher.
text Mehrere Nutzer mit Passwort als Hash mit Salt. Rechte hängen an Gruppen, Administratoren brauchen wie unter Linux sudo.
text Am Anmeldebildschirm wählt man seinen Nutzer per Klick auf das Bild oder legt sich selbst an.
befehl clear
befehl whoami
befehl users
befehl groups
befehl perms

schritt Nutzer anlegen und löschen
notiz useradd gast prüft erst, ob der Name gültig und frei ist, und fragt dann verdeckt nach dem Passwort. Der Autopilot tippt geheim123, zu sehen sind nur Sternchen. Danach meldet perms gast, dass gast keine Systemrechte hat.
notiz usermod -aG admin gast nimmt ihn in admin auf, ab jetzt darf gast sudo benutzen. perms gast zeigt alle fünf Rechte mit der Herkunft admin und darunter den Hinweis, dass sie nur mit sudo gelten.
notiz userdel root wird sofort abgelehnt. userdel gast fragt nach, nach ja ist gast gelöscht, und die Meldung sagt, dass sein Ordner erhalten bleibt. users zeigt die Liste ohne gast, danach übernimmt Basti.
notiz Konzept: Prinzip der minimalen Rechte. Neue Nutzer bekommen nichts, und auch ein Administrator arbeitet ohne Rechte und hebt sie nur für einen einzelnen Befehl an, wie mit sudo unter Linux.
notiz useradd und userdel brauchen UserManage, usermod braucht ChangePermissions. Namen bestehen aus a bis z, Ziffern, Bindestrich und Unterstrich, höchstens 16 Zeichen, denn sie werden Ordnernamen. Die Nummer folgt auf die des letzten Nutzers.
notiz Ein neuer Nutzer kommt in users und bekommt einen Home-Ordner mit Rechten 700, außer ihm kommen nur root und Administratoren mit sudo hinein. root lässt sich nicht löschen und bleibt immer in admin, und niemand löscht sich selbst.
notiz Frage: Was wird aus dem Ordner von gast? Er bleibt wie bei userdel ohne -r unter Linux. Weil gast kein Nutzer mehr ist, gilt der Ordner nicht mehr als fest, und root kann ihn mit rm -r löschen.
text Neue Nutzer kommen in die Gruppe users und haben keine Systemrechte. Auch in admin gelten sie erst mit sudo.
text root lässt sich nicht löschen, vor dem Löschen eines Nutzers fragt VibanOS nach, sein Ordner bleibt.
befehl clear
befehl useradd gast
befehl geheim123
befehl perms gast
befehl usermod -aG admin gast
befehl perms gast
befehl userdel root
befehl userdel gast
befehl ja
befehl users

# ==== Teil Basti: Texteditor, Speicher, automatische Prüfung ====
sprecher Basti

schritt Texteditor
notiz Das Terminal wird geleert, dann öffnet edit vortrag.txt den Texteditor. Der Autopilot tippt einen Satz, klickt Sichern und schließt das Fenster mit dem roten Knopf. Danach zeigt cat den gesicherten Inhalt, und rm löscht die Datei.
notiz Dahinter steckt die Frage, wann ein System Rechte prüft. Zwischen Prüfen und Benutzen kann sich etwas ändern, in der Vorlesung heißt das Time of Check to Time of Use. Je näher die Prüfung am Zugriff liegt, desto kleiner ist die Lücke.
notiz edit prüft vorab das Leserecht und bei einer neuen Datei das Schreibrecht am Ordner. Beim Sichern prüft der Editor mit Vfs.CanAccess noch einmal wie write: Eine bestehende Datei braucht Schreibrecht an sich selbst, eine neue am Ordner.
notiz vortrag.txt gibt es vorher nicht. Wie bei vi entsteht die Datei erst beim ersten Sichern, gehört dann dem angemeldeten Nutzer und bekommt die Standardrechte 644. Die Statuszeile meldet Gesichert mit dem Dateinamen.
notiz Der Editor hält den Text als Liste von Zeilen und fasst höchstens 64 KB, gezählt in Bytes von UTF-8, auch beim Tippen. Eine größere Datei zeigt er nur an, denn Sichern schnitte den Rest ab. Ohne Schreibrecht öffnet er nur zum Lesen.
notiz edit öffnet selbst kein Fenster, es meldet die Datei mit EditorWindow.Request an. Der Schreibtisch holt sie im nächsten Durchlauf ab und öffnet den Editor, ein Doppelklick in Dateien geht denselben Weg. So muss die Shell den Schreibtisch nicht kennen.
notiz Frage: Was passiert beim Schließen mit ungesicherten Änderungen? Antwort: Dann fragt der Editor nach, mit Nicht sichern, Abbrechen und Sichern wie unter macOS. Hier war schon gesichert, also schließt der rote Knopf sofort.
text Eine App zum Schreiben, öffnet per Doppelklick in Dateien oder mit edit im Terminal. Sichern mit Strg+S oder dem
text Knopf, die Rechte prüft der Editor erst beim Sichern.
befehl clear
befehl edit vortrag.txt
warte 1
tippe Hallo aus dem Texteditor von VibanOS.
warte 0.6
klick knopf editor sichern
warte 0.6
klick schliessen editor
befehl cat vortrag.txt
befehl rm vortrag.txt

schritt Speicher
notiz Das Terminal wird geleert, start counter startet einen Zähler als Prozess, und die Variable p merkt sich seine Nummer. alloc gibt ihm zwei weitere Seiten, dann übersetzt translate die Adressen 0x1010 und 20000 Schritt für Schritt.
notiz Paging teilt den RAM in gleich große Rahmen und jeden Adressraum in Seiten derselben Größe, eine Seitentabelle je Prozess sagt, wo welche Seite liegt. Seite ist Adresse durch Seitengröße, Offset der Rest, physisch Rahmen mal Seitengröße plus Offset.
notiz In VibanOS ist das RAM simuliert: PhysicalMemory ist ein Byte-Feld von 1 MB in 256 Rahmen zu 4096 Byte. Die FrameTable speichert je Rahmen die Prozess-ID des Besitzers, minus 1 heißt frei, 0 steht für den Kernel.
notiz ProcessManager.Start gibt jedem Prozess gleich eine erste Seite, nach alloc hat der Zähler also die Seiten 0, 1 und 2. Ist kein Rahmen mehr frei, startet gar kein neuer Prozess, und alloc meldet Speicher voll.
notiz 0x1010 ist 4112, also Seite 1 mit Offset 16, bei 4-KB-Seiten sind das die unteren 12 Bit. translate zeigt die Rechnung in vier Schritten, die physische Adresse rechnet MemoryManager.Translate, dieselbe Methode wie bei ReadByte und WriteByte.
notiz 20000 liegt in Seite 4, die der Zähler nicht hat. Fehlt eine Seite in der Tabelle, ist das ein Page Fault. Ins Protokoll kommt dieser nicht, denn translate schaut nur in der Tabelle nach und greift nicht auf den Speicher zu.
notiz Frage: Ist das die echte MMU der CPU? Antwort: Nein, die richtet COSMOS ein. Unsere Prozesse legen ihre Variablen im Speicher von .NET ab, das simulierte RAM macht die Verfahren sichtbar. Swapping gibt es nicht, ein Page Fault ist immer ein Fehler.
text Ein simuliertes RAM von 1 MB in 256 Rahmen mit Seitentabellen. Eine Adresse wird in Schritten übersetzt, eine Seite,
text die der Prozess nicht hat, löst einen Page Fault aus.
befehl clear
befehl start counter
befehl p=$!
befehl alloc $p 2
befehl translate $p 0x1010
befehl translate $p 20000

schritt Seitentabelle und Freigeben
notiz Das Terminal wird geleert, pagetable zeigt die Tabelle des Zählers mit Seite, Rahmen, vorhanden, Rechten und virtuellem Adressbereich. Dann gibt free die Seite 0 zurück, ein zweites pagetable und frames zeigen das Ergebnis.
notiz Das Betriebssystem führt Buch über freie Rahmen. Weil jede Seite in jedem freien Rahmen liegen kann, braucht ein Prozess keinen zusammenhängenden physischen Speicher, und es entsteht keine externe Fragmentierung.
notiz Technisch ist eine PageTable eine Liste von PageEntry mit Rahmen, dem Merker Present und Rechten. FrameTable.Allocate geht die 256 Rahmen der Reihe nach durch und nimmt den ersten freien, die Seiten eines Prozesses können also verstreut liegen.
notiz pagetable zeigt die Rechte wie bei Unix, etwa rw-, und den virtuellen Bereich jeder Seite, bei Seite 1 etwa 4096 bis 8191. Die virtuellen Adressen sind lückenlos, die Rahmen dahinter müssen es nicht sein.
notiz free meldet, welcher Rahmen wieder frei ist. Seite 0 bleibt mit vorhanden nein in der Tabelle stehen, sonst rutschten die Seiten dahinter nach vorn, und ihre virtuellen Adressen würden sich verschieben.
notiz frames malt alle 256 Rahmen in vier Zeilen zu 64 Zeichen, eine Raute heißt belegt, ein Punkt frei. Belegt sind auch Rahmen anderer Prozesse, denn jedes offene Fenster, auch das Terminal, läuft als Prozess mit eigener Seite.
notiz Frage: Was passiert beim nächsten alloc? Antwort: AllocatePage füllt zuerst die Lücke, der Zähler bekäme wieder Seite 0 im ersten freien Rahmen. Der wird vorher mit Nullen gefüllt und bekommt wieder rw, damit nichts vom Vorgänger übrig bleibt.
text pagetable zeigt, welche Seite in welchem Rahmen liegt. free gibt eine Seite zurück, sie bleibt als nicht vorhanden
text stehen, damit sich die Adressen der anderen Seiten nicht verschieben.
befehl clear
befehl pagetable $p
befehl free $p 0
befehl pagetable $p
befehl frames

schritt Blöcke variabler Größe
notiz Das Terminal wird geleert, strategy first stellt First Fit ein. Dann belegt malloc fünf Blöcke mit 8, 4, 8, 4 und 8 KB, die Variablen a bis e merken sich ihre Nummern. mfree gibt b und d frei, memmap zeigt die Karte.
notiz Neben Seiten fester Größe gibt es Blöcke variabler Größe, wie bei malloc in C oder bei variablen Partitionen. Der Verwalter führt dazu eine Liste belegter Blöcke und eine Liste freier Lücken, jeweils mit Start und Länge.
notiz In VibanOS macht das der BlockAllocator auf 32 KB, das sind 8 eigene Rahmen. Belegt werden sie erst beim ersten malloc, am Stück und mit dem Kernel als Besitzer, und wieder frei, sobald kein Block mehr existiert.
notiz Jeder Block wird auf ein Vielfaches von 16 Byte aufgerundet und nimmt den Anfang einer Lücke. malloc meldet Nummer, Buchstabe, Länge und Adresse im simulierten RAM. Die fünf Blöcke mit zusammen 32 KB füllen den Bereich genau aus.
notiz Beim Freigeben fasst Merge direkt benachbarte Lücken zusammen. Zwischen b und d liegt aber c, also bleiben es zwei getrennte Lücken zu je 4 KB, zusammen 8 KB frei.
notiz memmap zeigt 64 Zeichen zu je 512 Byte, je Block seinen Buchstaben. Hier sind es A, C und E mit je 16 Zeichen und dazwischen zwei Lücken aus je 8 Punkten. Darunter stehen Start und Länge jedes Blocks.
notiz Frage: Hat jeder Prozess so einen Bereich? Antwort: Nein, es ist ein einziger gemeinsamer Bereich von 32 KB. malloc und mfree arbeiten mit Blocknummern, nicht mit Prozessen.
text Neben festen Seiten gibt es Blöcke beliebiger Größe in einem eigenen Bereich von 32 KB. Wir füllen ihn mit fünf
text Blöcken und geben zwei davon wieder frei.
befehl clear
befehl strategy first
befehl malloc 8K
befehl a=$!
befehl malloc 4K
befehl b=$!
befehl malloc 8K
befehl c=$!
befehl malloc 4K
befehl d=$!
befehl malloc 8K
befehl e=$!
befehl mfree $b
befehl mfree $d
befehl memmap

schritt Externe Fragmentierung
notiz Das Terminal wird geleert, memmap zeigt noch einmal die zwei Lücken. malloc 6K scheitert, und die Fehlermeldung nennt den Grund. Danach misst fragstat, wie zerstückelt der Bereich ist.
notiz Externe Fragmentierung heißt, insgesamt ist genug frei, aber nicht am Stück. Interne Fragmentierung ist dagegen der Verschnitt in einem Block, wenn auf eine feste Größe aufgerundet wird. Paging hat nur interne.
notiz malloc meldet: Frei sind 8 KB, aber die größte Lücke hat nur 4 KB. Diese Erklärung kommt nur, wenn der freie Speicher insgesamt reichen würde, sonst heißt es nur, wie wenig frei ist.
notiz fragstat rechnet externe Fragmentierung als 1 minus größte Lücke durch freien Speicher. Hier ist das 1 minus 4 durch 8, also 50 Prozent, bei 3 Blöcken und 2 Lücken. 0 Prozent hieße, alles Freie liegt am Stück.
notiz Die interne Fragmentierung ist hier 0 Byte, denn alle Größen sind Vielfache von 16 Byte. Zum Vergleich zeigt fragstat, was ganze 4-KB-Seiten kosten würden, hier auch 0 Byte, denn 8 KB sind genau zwei Seiten.
notiz Ein Beispiel für den Unterschied: malloc 3000 bekäme 3008 Byte, also 8 Byte Verschnitt. Mit ganzen Seiten wären es 4096 Byte und 1096 Byte Verschnitt. Kleine Einheiten sparen Platz, dafür droht externe Fragmentierung.
notiz Frage: Warum legt man die 6 KB nicht auf zwei Lücken? Antwort: Ein Block muss am Stück liegen, weil er über Startadresse und Versatz angesprochen wird. Genau das umgeht Paging mit seiner Seitentabelle.
text 8 KB sind frei, aber in zwei Lücken zu 4 KB. Ein Block von 6 KB passt nicht, obwohl genug frei ist. Das ist
text externe Fragmentierung, malloc sagt es selbst.
befehl clear
befehl memmap
befehl malloc 6K
befehl fragstat

schritt Kompaktieren
notiz Das Terminal wird geleert, compact schiebt die belegten Blöcke an den Anfang. Danach klappt malloc 6K, die Variable f merkt sich die Nummer, und memmap zeigt die neue Belegung.
notiz Kompaktieren beseitigt externe Fragmentierung, indem es die belegten Blöcke zusammenschiebt, bis alles Freie eine Lücke bildet. Das kostet Kopierzeit und geht nur, wenn sich die Adressen der Blöcke nachträglich ändern dürfen.
notiz BlockAllocator.Compact geht die Blöcke nach Startadresse durch und legt jeden direkt hinter den vorigen. A bleibt bei 0, C rückt von 12 auf 8 KB, E von 24 auf 16 KB. compact meldet zwei verschobene Blöcke und eine Lücke von 8 KB.
notiz Der BlockAllocator kennt nur Start und Länge. Die Bytes kopiert der MemoryManager mit Array.Copy im simulierten RAM mit, der Inhalt geht also nicht verloren. Bewegt werden hier zweimal 8 KB.
notiz Der neue 6-KB-Block F liegt ab 24 KB hinter E, am Ende bleiben 2 KB frei. In memmap stehen jetzt A, C, E und F lückenlos hintereinander, F mit 12 Zeichen, dahinter 4 Punkte.
notiz compact sagt selbst, dass sich die Adressen der verschobenen Blöcke geändert haben. Die Variablen a, c und e bleiben trotzdem gültig, denn sie enthalten Blocknummern, keine Adressen.
notiz Frage: Warum kompaktiert malloc in C nicht? Antwort: Dort hält das Programm rohe Zeiger, die man beim Verschieben nicht findet und nicht nachziehen kann. Kompaktieren braucht Verweise über Nummern oder ein Basisregister.
text compact schiebt die belegten Blöcke samt Inhalt zusammen. Aus zwei kleinen Lücken wird eine große, jetzt passt
text der Block.
befehl clear
befehl compact
befehl malloc 6K
befehl f=$!
befehl memmap

schritt First, Best und Worst Fit
notiz Das Terminal wird geleert, fragtest spielt dieselbe Folge mit allen drei Strategien durch. Danach gibt mfree a, c, e und f frei, ohne Blöcke gehen die 8 Rahmen des Bereichs an die Rahmentabelle zurück.
notiz First Fit nimmt die erste passende Lücke, Best Fit die kleinste passende, Worst Fit die größte. Best Fit hinterlässt oft winzige Reste, Worst Fit will möglichst große Reste behalten, die später noch etwas aufnehmen.
notiz fragtest nimmt je Strategie einen eigenen BlockAllocator von 32 KB, der echte Bereich bleibt unberührt. First Fit bricht die Suche bei der ersten passenden Lücke ab, Best und Worst Fit gehen alle Lücken durch.
notiz Die Folge: 32 KB mit 4, 2, 6, 1, 3, 5, 2 und 4 KB füllen, die Blöcke mit 2, 1 und 5 KB freigeben, dann 1, 2, 4, 5 und 3 KB anfragen. Vor den Anfragen gibt es Lücken zu 2, 1, 5 und 5 KB.
notiz Best Fit legt 1 und 2 KB genau in die kleinen Lücken und behält die großen für 4 und 5 KB. Nur die 3 KB scheitern, übrig bleibt 1 KB am Stück, extern 0 Prozent.
notiz First und Worst Fit verbrauchen die beiden 5-KB-Lücken für kleinere Anfragen, deshalb scheitern die 5 KB. Übrig bleiben je 3 KB, bei First Fit drei Lücken zu 1 KB mit 67 Prozent, bei Worst Fit 2 und 1 KB mit 34 Prozent.
notiz Frage: Ist Best Fit also immer besser? Antwort: Nein, für jede Strategie lässt sich eine Folge von Anfragen bauen, bei der sie schlechter abschneidet. Darum vergleicht fragtest an einer festen Folge.
text fragtest lässt alle drei Strategien dieselbe Folge von Anfragen abarbeiten. Hier gewinnt Best Fit, aber keine
text Strategie ist immer die beste. Danach geben wir alle Blöcke wieder frei.
befehl clear
befehl fragtest
befehl mfree $a
befehl mfree $c
befehl mfree $e
befehl mfree $f

schritt Speicherschutz
notiz Das Terminal wird geleert, memdemo startet zwei passive Prozesse A und B ohne eigenes Programm, jeder bekommt beim Start seine Seite 0. memdemo greift in ihrem Namen zu und zeigt bei jedem Versuch erlaubt oder abgelehnt.
notiz Speicherschutz heißt, ein Prozess greift nur auf seine eigenen Seiten zu und nur so, wie deren Rechte es erlauben. In echter Hardware prüft das die MMU bei jedem Zugriff, ein Verstoß führt in den Kernel.
notiz Jeder PageEntry hat drei Rechtebits für lesen, schreiben und ausführen, angezeigt wie bei Unix, eine neue Seite bekommt rw-. ReadByte und WriteByte laufen immer über Translate, das erst die Zuordnung und dann die Rechte prüft.
notiz Zur Isolation schreibt A 42 an Adresse 7, B liest an derselben Adresse 0. Jeder landet in seinem eigenen Rahmen, und AllocatePage füllt jeden neuen Rahmen mit Nullen, damit niemand Reste seines Vorgängers liest.
notiz Abgelehnt werden drei Zugriffe. B liest Adresse 4096, die er nicht hat, das ist ein Page Fault. A schreibt auf seine Seite, die er auf nur lesen gesetzt hat, und B schreibt in gemeinsamen Speicher, den er nur lesen darf.
notiz Jeder Verstoß wirft eine MemoryAccessException, kommt ins Protokoll und erscheint als Mitteilung Speicherschutz. B wird nach seinem Verstoß beendet, am Ende räumt memdemo auch A weg.
notiz Frage: Was, wenn ein laufender Prozess selbst so zugreift? Antwort: Context fängt die Ausnahme, setzt seine Ausgabe auf Abbruch und beendet nur diesen Prozess, das System läuft weiter.
text Jede Seite hat Rechte wie bei Unix. Jeder Zugriff wird vorher geprüft: fremder Speicher und Schreiben auf eine
text schreibgeschützte Seite werden abgelehnt, der Prozess endet.
befehl clear
befehl memdemo

schritt Protokoll der Verstöße
notiz Das Terminal wird geleert, memlog listet nummeriert alle abgelehnten Zugriffe seit dem Start. Nach einem frischen Start sind das genau die drei aus memdemo, ein Page Fault von B und zwei Schutzverletzungen.
notiz Der Page Fault von translate vorhin steht nicht darin. translate schaut nur in der Tabelle nach und greift nicht auf den Speicher zu, ins Protokoll kommen nur echte Zugriffe über ReadByte und WriteByte.
notiz Gemeinsamer Speicher ist die schnellste Form der Interprozesskommunikation. Zwei Seitentabellen zeigen auf denselben Rahmen, nichts wird kopiert, dafür müssen sich die Prozesse selbst abstimmen, etwa mit Sperren.
notiz In memdemo hat A seine Seite 0 mit SharePage bei B eingeblendet, bei B als Seite 1 mit nur lesen. Dasselbe Byte heißt bei A Adresse 7 und bei B Adresse 4103. A schreibt 43, und B liest sofort denselben Wert.
notiz Jeder Eintrag hat eigene Rechte. Derselbe Rahmen ist für A beschreibbar und für B nur lesbar, deshalb wurde der Schreibversuch von B abgelehnt. memlog nennt dabei Prozess und Seite, beim Page Fault die Adresse.
notiz Gibt der Besitzer eine geteilte Seite frei, bleibt der Rahmen belegt und geht an den anderen Prozess über. Frei wird er erst, wenn ihn kein Prozess mehr eingeblendet hat, sonst läse einer Speicher, den schon ein anderer bekommen hat.
notiz Frage: Kann man gemeinsamen Speicher von Hand einrichten? Antwort: Ja, mit share, etwa share 4 0 5 r. Danach lesen und schreiben peek und poke als der jeweilige Prozess, mit Rechteprüfung, Verstöße landen ebenfalls in memlog.
text memlog listet jeden abgelehnten Zugriff. Gemeinsamer Speicher heißt: zwei Seitentabellen zeigen auf denselben
text Rahmen, jede mit eigenen Rechten.
befehl clear
befehl memlog

schritt Automatische Prüfung
notiz Auf dem Beamer wird das Terminal geleert, und kill beendet den Zähler aus dem Speicherteil. ProcessManager.Release gibt dabei seine restlichen Seiten 1 und 2 und alle seine Sperren frei, seine Seitentabelle verschwindet.
notiz Continuous Integration heißt, jede Änderung wird automatisch gebaut und getestet, bevor sie in den gemeinsamen Stand kommt. Fehler fallen so schon im Pull Request auf. Ein roter Haken heißt bei uns: nicht mergen.
notiz Bei VibanOS ist das der Workflow Prüfen in .github/workflows/check.yml. Er läuft bei jedem Pull Request gegen development und jedem Push auf development, auf einem eigenen Linux-Runner, und lässt sich auch von Hand starten.
notiz Job eins ist der Selbsttest tools/Preview. Er fährt das System ohne VM mit einer leeren Wegwerf-Platte hoch, spielt eine Sitzung durch und bricht bei der ersten fehlgeschlagenen Prüfung ab. Die Bildschirmfotos bleiben 14 Tage abrufbar.
notiz Das geht, weil COSMOS-Klassen nur in Kernel.cs und Platform/Hardware.cs stehen. Alles andere ist normales C#, für die Hardware setzt der Selbsttest Attrappen ein, wie bei einer Abstraktionsschicht.
notiz Job zwei ist der echte COSMOS-Bau mit cosmos build, festgelegt auf COSMOS 3.0.99, .NET SDK 10 und mindestens clang 18. Ein neuer Push auf denselben Pull Request bricht den alten Lauf ab, statt zu warten.
notiz Frage: Prüft das auch, ob alles in der VM läuft? Antwort: Nein, gebaut wird, gestartet nicht. Ob die Hardware mitspielt, zeigt nur cosmos run, das gehört vor jedem Pull Request von Hand dazu.
text Jeder Pull Request bekommt automatisch einen grünen oder roten Haken: der Selbsttest ohne VM und der echte
text COSMOS-Bau. Rot heißt: nicht mergen.
befehl clear
befehl kill $p

# ==== Teil Finn: Treiber, serielle Schnittstelle, Systemaufrufe, Mitteilungen, Schlange ====
sprecher Finn

schritt Treiber und Ports
notiz Der Autopilot ruft drivers auf: com1, speaker und net0, je mit Status und Beschreibung, speaker steht auf still. Dann liest inb 0x61 ein Byte, und beep 440 300 spielt 300 ms lang den Kammerton A.
notiz Ein Treiber versteckt ein Gerät hinter einer festen Schnittstelle, der Rest des Systems kennt nur sie. Ältere Geräte liegen auf x86 in einem eigenen I/O-Adressraum mit 65536 Ports, für in und out.
notiz Jeder Treiber erbt von Driver mit Start, Stop und Poll. Der DriverManager ruft Poll in jeder Runde der Kernel-Schleife. Scheitert der Start, bleibt er gestoppt, net0 läuft also nur mit Netzwerkkarte.
notiz Port 0x61 steuert den Lautsprecher: Bit 0 lässt den Zähler laufen, Bit 1 verbindet ihn mit dem Speaker. Beim Start hat speaker beide gelöscht, deshalb sind sie im gelesenen Byte null.
notiz beep stellt über Port 0x43 Kanal 2 des Timer-Chips PIT auf Rechteck und schreibt den Teiler an 0x42. Der PIT zählt mit 1193182 Hz, durch 440 ergibt das 2711. Kanal 0, der Timer-Interrupt, bleibt unberührt.
notiz Die 300 ms zählt ein Job am Timer-Interrupt mit, 30 Ticks zu 10 ms, der Kernel wartet nie, Escape bricht ab. Hörbar ist der Ton in QEMU nur mit Audio-Ausgang für den Speaker, den die Werkstatt nicht setzt.
notiz Frage: Darf jeder inb benutzen? Antwort: Nein. inb, outb und driver brauchen das Recht DriverManage, root immer, admin nur mit sudo. Der Systemaufruf dahinter geht zudem nur im Kernelmode. beep darf jeder.
text Treiber sprechen über Ports direkt mit der Hardware: COM1 für die serielle Schnittstelle, der PC-Speaker für Töne.
text drivers zeigt alle mit Status, inb liest einen Port, beep spielt einen Ton.
befehl clear
befehl drivers
befehl inb 0x61
befehl beep 440 300

schritt Serielle Schnittstelle
notiz Der Autopilot schickt mit send die Zeile Hallo vom Vortrag über COM1. Im Terminal von VibanOS erscheint bei Erfolg nichts, denn die Nachricht ist auf der anderen Seite der Leitung.
notiz Im Log der Werkstatt, also in der Ausgabe von QEMU auf dem Rechner, steht jetzt Hallo vom Vortrag, dahinter ein Stern und 79. Die 79 ist die Prüfsumme in Hex.
notiz Eine serielle Schnittstelle überträgt Bit für Bit über eine Leitung. Der Baustein heißt UART, seine Register für Daten, Takt und Status liegen bei COM1 ab Port 0x3F8, der Status bei 0x3FD.
notiz Init schaltet die Interrupts des UART aus und stellt 115200 Baud, 8 Datenbits, keine Parität und 1 Stoppbit ein. Genau diese Werte nutzt COSMOS für sein eigenes Protokoll auf demselben Anschluss.
notiz Eine Nachricht ist eine Zeile in UTF-8, am Ende das XOR aller Bytes als zwei Hex-Stellen. Beim Empfang darf die Prüfsumme fehlen, für telnet und PuTTY. Eine falsche wird verworfen und gezählt.
notiz Empfangen wird ohne Interrupts: Poll holt je Runde bis zu 256 Bytes in einen Ringpuffer von 1024 Bytes. receive zeigt bis zu 32 ungelesene Nachrichten, chat zeigt jede sofort, bis man exit tippt.
notiz Frage: Woher kommen diese Stichpunkte? Antwort: Über denselben Anschluss meldet der Autopilot jeden Schritt als JSON-Zeile mit dem Kennzeichen Vortrag. Die Werkstatt liest sie aus der Ausgabe von QEMU.
text send schickt eine Nachricht mit Prüfsumme über COM1. In QEMU kommt sie auf dem Rechner an, receive und chat
text lesen in die andere Richtung.
befehl clear
befehl send Hallo vom Vortrag

schritt Systemaufrufe
notiz Der Autopilot schaltet strace ein, ruft echo Hallo auf und schaltet es wieder ab. Unter Hallo steht eine strace-Zeile: pid 0 für Kernel und Shell, Nummer 1, Name write, Ergebnis 0 für Erfolg.
notiz Ein Systemaufruf ist die einzige Tür von einem Programm in den Kernel. Auf echter Hardware wechselt die CPU dabei in den Kernelmode, der Kernel prüft die Anfrage und führt den Dienst aus.
notiz In VibanOS ist Syscall.Invoke diese Tür. SyscallTable ordnet zwölf Nummern ihren Handler zu, von write bis close. Modusprüfung und Protokoll sitzen dort an einer einzigen Stelle.
notiz Zurück kommt ein Fehlercode mit Wert: 0 Erfolg, 1 unbekannte Nummer, 2 nicht erlaubt, 3 fehlgeschlagen. Wirft der Handler eine Ausnahme, wird daraus Code 3. syscall mit Nummer löst einen Aufruf direkt aus.
notiz echo, time, cat, shutdown, reboot, inb und outb gehen schon darüber. cat prüft erst die Leserechte, öffnet dann mit open, liest mit read und schließt mit close. Das Protokoll behält die letzten 200 Zeilen.
notiz Die Tabelle offener Dateien vergibt Dateideskriptoren ab 3, weil 0 bis 2 unter Unix für Eingabe, Ausgabe und Fehler stehen. Ein geschlossener Deskriptor wird wieder vergeben, immer die kleinste freie Zahl.
notiz Frage: Ist das ein echter Wechsel in den Kernel? Antwort: Nein, COSMOS läuft ganz im Kernelmode. Invoke ist ein normaler Methodenaufruf, den Modus bildet VibanOS nach.
text Befehle wie echo und cat gehen über Systemaufrufe statt direkt an den Kernel. strace zeigt jeden Aufruf mit
text Argumenten und Ergebnis.
befehl clear
befehl strace on
befehl echo Hallo
befehl strace off

schritt Mitteilungen
notiz Der Autopilot schickt mit notify drei Mitteilungen aus dem Terminal. Sie gleiten oben rechts herein und stapeln sich, die neueste steht oben, jede mit dem Titel Terminal und der Uhrzeit.
notiz Dann klickt er auf die Uhr in der Menüleiste: Die Mitteilungszentrale zeigt alle, die neueste oben, darunter ältere wie beendete Prozesse aus den Teilen davor. Ein zweiter Klick auf die Uhr schließt sie.
notiz Mitteilungen sind ein Kanal vom System zum Nutzer. Wer etwas meldet, muss nicht wissen, wie es gezeichnet wird: Erzeuger und Anzeige sind getrennt und nur über eine Liste verbunden.
notiz Core/Notifications hält nur die Daten: Titel, Text, Uhrzeit, laufende Nummer und Empfänger. Gui/NotificationCenter zeichnet sie. Eine steht 5 Sekunden, dazu je 300 ms zum Herein- und Hinausgleiten.
notiz Höchstens drei stehen zugleich auf dem Schreibtisch, kommt eine vierte, geht die älteste früher. Ein Klick schickt eine weg. Die Zentrale behält die letzten 20, Titel und Text bis 200 Zeichen.
notiz notify sieht nur der angemeldete Nutzer. Meldungen des Systems sehen alle: Prozessende, Speicherschutzverletzung und eine Platte mit unter 10 Prozent frei, geprüft alle 5 Minuten und bei df.
notiz Frage: Braucht die Liste keine Sperre, wenn mehrere melden? Antwort: Nein. Es hat immer nur der Kernel oder genau ein Prozess die CPU, also kommt sich niemand in die Quere.
text Mitteilungen erscheinen oben rechts und stapeln sich. Ein Klick auf die Uhr öffnet die Mitteilungszentrale mit
text allen. Auch das System meldet sich so, etwa wenn ein Prozess endet.
befehl clear
befehl notify Hallo vom Vortrag
warte 0.8
befehl notify Mitteilungen stapeln sich oben rechts
warte 0.8
befehl notify Und blenden sich von selbst aus
warte 2.5
klick uhr
warte 3
klick uhr
warte 0.4

schritt Suche
notiz Der Autopilot öffnet mit Strg+Leertaste die Suche und tippt die Rechnung 12 mal 7 plus 6. Als erster Treffer steht sofort 90 da. Escape schließt die Suche wieder.
notiz Dann öffnet er sie erneut, tippt schlange und drückt Eingabe. Der erste Treffer ist die App Schlange, ihr Fenster geht auf, und im nächsten Schritt wird gespielt.
notiz Eine systemweite Suche ist ein Index über Programme, Dateien und Befehle. Statt sich durch Ordner und Menüs zu klicken, tippt man den Anfang eines Namens und startet den Treffer direkt.
notiz Spotlight.cs legt die Suche über den abgedunkelten Schreibtisch. Beim Öffnen liest sie den Home-Ordner ein, je Bild einen Ordner, höchstens 2000 Einträge und nur, was der Nutzer lesen darf.
notiz Reihenfolge: Rechnung, App am Namensanfang, genau getippter Befehl, Datei am Namensanfang, dann alles, was die Eingabe enthält, zuletzt Befehle mit diesem Anfang. Höchstens 8 Treffer.
notiz Core/Calculator kennt Punkt vor Strich, Klammern und Kommazahlen. Er rechnet mit Brüchen aus ganzen Zahlen, 0,1 plus 0,2 ist genau 0,3. Eingabe auf dem Ergebnis rechnet damit weiter.
notiz Frage: Startet die Suche auch Befehle? Antwort: Ja, im Terminal, aber erst, wenn der Befehl ganz getippt ist. Ein Anfang wird nur ergänzt, sonst schaltete shu und Eingabe den Rechner aus.
text Strg+Leertaste öffnet die Suche über allem. Sie rechnet, findet Apps, Befehle und Dateien und startet den Treffer
text mit Eingabe. Hier rechnet sie und öffnet dann das Spiel Schlange.
taste suche
warte 0.8
tippe 12*7+6
warte 2
taste escape
warte 0.5
taste suche
warte 0.6
tippe schlange
warte 1.2
taste enter
warte 1

schritt Schlange
notiz Das Fenster Schlange ist über die Suche schon offen. Der Autopilot klickt auf Spielen, lenkt die Schlange mit den Pfeiltasten eine kleine Runde und schließt das Fenster danach wieder.
notiz Ein Spiel ist hier ein ganz normaler Prozess. Er bekommt die CPU vom Scheduler, macht einen kleinen Schritt und gibt sie wieder ab, wie jeder andere Prozess auch.
notiz SnakeGame erbt von Process und ist selbst der Prozess des Fensters, ps zeigt ihn als schlange mit Zustand und Punkten. SnakeWindow zeichnet nur und reicht die Tasten herein.
notiz Ein Zug dauert anfangs 16 Timer-Ticks zu 10 ms, alle drei gefressenen Seiten einen Tick weniger, bis 7. Ist kein Zug fällig, gibt der Prozess die CPU sofort ab, gewartet wird nie.
notiz In der Pause und nach dem Ende blockiert sich der Prozess und kostet keine CPU. Liegt das Fenster nicht mehr vorn, pausiert das Spiel, Escape ebenso. Leertaste oder eine Pfeiltaste spielt weiter.
notiz Das Feld hat 24 mal 18 Felder. Eine Speicherseite bringt 10 Punkte, nach je fünf liegt kurz ein free für 30 Punkte, das kürzt. Die Wand heißt Speicherschutzverletzung, der eigene Körper Stapelüberlauf.
notiz Die besten fünf stehen je Nutzer in home/name/schlange.txt, eine Zeile mit Punkten und Datum. Eingetragen wird erst am Spielende, beim Schließen beendet der Schreibtisch den Prozess still, ohne Mitteilung.
text Ein Spiel als eigener Prozess: Die Schlange läuft im Scheduler mit, pausiert beim Verlassen des Fensters und
text merkt sich die Bestenliste je Nutzer. Der Autopilot spielt eine kurze Runde.
klick knopf schlange start
warte 1
taste runter
warte 0.8
taste links
warte 1.2
taste hoch
warte 0.8
taste rechts
warte 1.2
taste runter
warte 0.6
klick schliessen schlange
warte 0.4

# ==== Teil Vicken: Scheduling, Kommunikation, Rechte der Systemaufrufe, Sperre und Hintergrund ====
sprecher Vicken

schritt Scheduling
notiz Der Autopilot ruft sched auf: Round Robin mit Quantum 1, so steht es ab dem Start. Danach vergleicht schedtest alle vier Strategien in einer Tabelle mit Warte-, Durchlauf- und Antwortzeit.
notiz Der Scheduler wählt aus den bereiten Prozessen den nächsten. FCFS und SJF lassen ihn bis zum Blockieren oder Ende laufen, Round Robin wechselt nach dem Quantum, Prioritäten nehmen den wichtigsten.
notiz Jede Strategie ist eine Klasse hinter IScheduler mit nur einer Methode, PickNext. sched fcfs, sjf, rr oder prio tauscht sie zur Laufzeit, quantum setzt die Zeitscheibe, nice die Priorität.
notiz schedtest rechnet mit drei festen Aufträgen ab Schritt 0: Dauer 8, 2 und 4, Priorität 1, 2 und 9. Gezählt wird in Schritten, mit derselben Zeiterfassung wie im Scheduler, echte Prozesse bleiben unberührt.
notiz Ergebnis im Schnitt: FCFS wartet 6,0 Schritte, SJF nur 2,6. Round Robin mit Quantum 1 antwortet am schnellsten, nach 1,0 Schritten, braucht aber 9,6 Schritte Durchlauf statt 7,3 wie SJF.
notiz Alterung: Je vier Warteschritte steigt die Priorität um eins, nach 24 geht der Prozess vor jede Priorität. Im Test zieht Auftrag 1 so mit Auftrag 2 gleich und kommt dran, bevor Auftrag 2 fertig ist.
notiz Frage: Welche Strategie ist die beste? Antwort: Keine für alles. SJF hat die kürzeste Wartezeit, muss aber die Dauer kennen. Round Robin antwortet schnell und ist fair, wechselt aber oft.
text Vier Strategien: FCFS, SJF, Round Robin mit Zeitscheibe und Prioritäten mit Alterung. schedtest lässt alle
text dieselben Aufträge abarbeiten und vergleicht die Zeiten.
befehl clear
befehl sched
befehl schedtest

schritt Kommunikation zwischen Prozessen
notiz Der Autopilot startet ipcdemo async. Logger, Pong und Ping entstehen, die erste Zeile nennt ihre PIDs. Ping und Pong enden nach dem Austausch von selbst, ihr Ende erscheint oben rechts als Mitteilung.
notiz Ping legt Ping in das Postfach von Pong und meldet, dass er sofort weiterläuft. Pong meldet Empfangen: Ping und antwortet, Ping meldet Antwort: Pong. Der Logger schreibt beide Schritte mit.
notiz Nachrichten sind neben gemeinsamem Speicher der zweite Weg zwischen Prozessen. Asynchron legt der Sender ab und geht weiter, synchron wartet er, bis der Empfänger abgeholt hat.
notiz Jeder Prozess hat eine Mailbox, eine FIFO-Schlange mit höchstens 8 Nachrichten. Send meldet false, wenn sie voll ist oder der Empfänger fehlt. Receive blockiert den Prozess, bis eine Nachricht ihn weckt.
notiz ipcdemo sync füllt erst die Mailbox von Pong mit 8 Nachrichten, eine neunte wird asynchron abgewiesen. Dann wartet Ping blockiert auf Platz und auf die Abholung, erst danach läuft er weiter.
notiz Von Hand geht es mit msg send oder msg sendsync, PID und Text, mailbox zeigt ein Postfach. Für sendsync startet die Shell einen eigenen Sendeprozess, so wartet nur er und das Terminal bleibt frei.
notiz Frage: Was passiert, wenn der Empfänger endet? Antwort: Seine Mailbox wird geschlossen, wartende Sender werden geweckt, und SendSync meldet, dass nichts abgeholt wurde.
text Prozesse schicken sich Nachrichten in Postfächer, asynchron oder synchron mit Warten auf die Antwort. ipcdemo
text zeigt Ping, Pong und einen Logger.
befehl clear
befehl ipcdemo async
warte 2

schritt Rechte der Systemaufrufe
notiz Der Autopilot ruft syscalls auf. Die Tabelle zeigt alle zwölf Aufrufe mit Nummer, Name, Modus und Beschreibung, von 1 write bis 12 close.
notiz Vier stehen auf Kernel: shutdown, reboot, inb und outb, die Nummern 8 bis 11. Alle anderen, etwa write, open, alloc oder exit, darf auch ein Prozess im Usermode.
notiz Die CPU kennt Privilegstufen. Im Usermode sind Portzugriffe oder das Ausschalten gesperrt, nur der Kernel darf sie. So kann ein fehlerhaftes Programm nicht das ganze System stören.
notiz COSMOS führt alles im Kernelmode aus, deshalb bildet VibanOS den Modus nach. Jeder Prozess trägt einen ProcessMode, neue Prozesse starten als User, die Shell läuft als Kernel.
notiz Die Prüfung sitzt in Syscall.Invoke vor dem Handler. Fehlt der Kernelmode, läuft er nicht, es kommt Fehlercode 2, Nicht erlaubt, und ins Protokoll eine Zeile ABGELEHNT mit PID und Name, auch ohne strace.
notiz Dazu kommt eine zweite Schranke für Nutzer: inb, outb und driver erlaubt die Shell nur mit dem Recht DriverManage. root hat es immer, Mitglieder von admin nur mit sudo.
notiz Frage: Sieht man eine Ablehnung live? Antwort: Hier nicht, die Shell läuft im Kernelmode und kein Befehl schaltet sie um. Die Ablehnung prüft der Selbsttest in tools/Preview mit shutdown.
text Manche Systemaufrufe gehen nur im Kernelmode. Ein Prozess im Usermode wird abgelehnt, mit Fehlercode und
text Eintrag im Protokoll.
befehl clear
befehl syscalls

schritt Sperre und Hintergrund
notiz Der Autopilot öffnet die Einstellungen aus dem Dock und schließt sie wieder. Sie öffnen auf der Seite Anzeige, links stehen außerdem Erscheinungsbild, Tastatur und Maus sowie Hintergrund.
notiz Gesperrt wird in der Vorführung nicht, denn Sperren beendet den Autopilot. Von Hand geht es über das Systemmenü am Logo links oben mit Bildschirm sperren oder mit F8.
notiz Eine Sperre trennt Sitzung und Eingabe. Die Sitzung mit allen Prozessen läuft weiter, nur geht jede Eingabe bis zum richtigen Passwort an den Sperrbildschirm.
notiz Gesperrt zeigt VibanOS denselben Passwortdialog wie die Anmeldung, fest für den Nutzer der Sitzung. Die Kernel-Schleife läuft weiter, Mitteilungen aus der Zeit stehen danach nur in der Zentrale.
notiz Nach 5 Minuten ohne Eingabe sperrt der Bildschirmschoner ebenso, mit dunklem Bild. Unter Erscheinungsbild wählt man 1, 5, 10 oder 30 Minuten oder aus. Während der Vorführung springt er nicht an.
notiz Drei Hintergründe: Abendrot, Nordlicht und Tiefsee, gerechnet aus weichen Farbverläufen. Die Wahl steht je Nutzer in home/name/settings.txt, zusammen mit Akzentfarbe, Tastatur und Auflösung.
notiz Frage: Wird das Passwort gespeichert? Antwort: Nein, nur ein Hash mit Salt. Nach drei falschen Versuchen muss man 5 Sekunden warten.
text Der Bildschirm lässt sich sperren, die Sitzung läuft dahinter weiter. Das Hintergrundbild wählt jeder Nutzer
text selbst in den Einstellungen.
klick dock einstellungen
warte 2.5
klick schliessen einstellungen
befehl clear

# ==== Neue Teile kommen vor das Danke ====
# Jeder Teil fängt mit einem Kommentar und 'sprecher <Name>' an und räumt am Ende auf (Apps zu, gestartete Prozesse
# beendet), damit der nächste auf einem sauberen Schreibtisch beginnt.

sprecher Alle

schritt Danke
notiz Zum Schluss leert der Autopilot das Terminal und ruft ps auf. Auf dem Beamer steht der Link zur Doku, vibanos.cxdex.de. Fragen sammeln, jeder beantwortet die zu seinem Teil.
notiz ps zeigt die Prozesstabelle mit PID, Name, Zustand, Priorität, Nutzer, Schritten und letzter Ausgabe. Terminal und Aktivitätsanzeige stehen selbst darin, mit der Ausgabe Fenster offen.
notiz Hinter jeder Zeile steht ein Prozesskontrollblock mit Zustand, Priorität, Besitzer, Statistik und Mailbox. Ein Fenster ist ein Prozess ohne eigenes Programm, der Scheduler zählt ihn trotzdem mit.
notiz Schlange und Einstellungen fehlen, denn beim Schließen eines Fensters beendet der Schreibtisch seinen Prozess. kill nimmt einen Prozess ganz aus der Liste, mehr als 64 gibt es nie zugleich.
notiz Der Logger aus ipcdemo steht auf blockiert, er wartet auf Post und endet nicht von selbst. Wer aufräumen will, beendet ihn mit kill und seiner PID.
notiz Frage: Warum stehen Ping und Pong als beendet in ps? Antwort: Wer von selbst endet, bleibt in der Liste, bis kill ihn wegräumt, und zählt zu den 64. Speicher und Sperren sind schon frei, wie bei einem Zombie.
text Danke fürs Zuschauen. Die Doku zu jedem Teil steht unter vibanos.cxdex.de. Fragen?
befehl clear
befehl ps
";
    }
}
