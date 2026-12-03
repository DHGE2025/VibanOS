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
text Ein eigenes Betriebssystem in C#, gebaut auf COSMOS 3.0 und übersetzt mit NativeAOT. Es startet in QEMU über den
text Bootloader Limine. Diese Vorführung bedient es selbst, mit der Leertaste geht es weiter.
notiz Kurz vorstellen: Wir sind fünf, jeder zeigt seinen Teil selbst.
notiz Alles läuft live in QEMU, nichts ist ein Video. Der Autopilot bedient Maus und Tastatur wie ein Mensch.
notiz Leertaste oder Eingabe: weiter. Escape beendet die Vorführung.

schritt Grundlage auf COSMOS 3
text COSMOS liefert Start, Treiber und Speicher, alles darüber ist VibanOS. Nur zwei Dateien sprechen mit COSMOS:
text Kernel.cs und Hardware.cs. Der Rest ist normales C#.
notiz COSMOS 3.0: C# wird mit NativeAOT direkt zu Maschinencode, ohne das alte IL2CPU.
notiz Nur Kernel.cs und Hardware.cs kennen COSMOS. Alles andere ist normales C# und läuft auch ohne VM.
notiz Gerade offen: das Fenster Über VibanOS.

schritt Selbsttest und Werkstatt
text Weil der Rest normales C# ist, prüft ein Selbsttest mit über 700 Prüfungen VibanOS auf jedem Rechner, ganz ohne VM.
text Die Werkstatt holt, baut und startet jeden Branch mit einem Klick.
notiz Selbsttest (tools/Preview): startet VibanOS ohne VM, die Hardware ist durch Attrappen ersetzt.
notiz Er tippt Befehle, klickt Fenster und macht Bildschirmfotos. Jeder Pull Request muss ihn bestehen.
notiz Werkstatt: lokale Web-App, holt jeden Branch, baut ihn und startet ihn in QEMU. Auch diese Vortragsansicht kommt aus ihr.

# -- Oberfläche --

schritt Schreibtisch und Fenster
text Fenster, Dock und Menüleiste zeichnet VibanOS selbst, nach einem Designsheet im Stil von macOS. Öffnen, Minimieren
text ins Dock und Zoomen sind animiert, jedes Bild rechnet aus der Uhr, wie weit die Bewegung ist.
notiz Alles selbst gezeichnet: Fenster, Dock, Menüleiste, Schrift. Farben und Abstände kommen aus einem Designsheet.
notiz Gerade: Aktivitätsanzeige öffnen, ins Dock minimieren, zurückholen, zoomen.
notiz Animationen rechnen aus der Uhr: Ein langsames Bild lässt die Bewegung nicht nachhinken.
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
text Ein Fenster am Bildschirmrand dockt an und füllt die Hälfte. So stehen Terminal und Aktivitätsanzeige ab jetzt
text nebeneinander.
notiz Fenster an den linken oder rechten Rand ziehen: Es füllt die Hälfte des Bildschirms.
notiz Ab jetzt links das Terminal, rechts die Aktivitätsanzeige.
ziehe titel aktivitaet nach rand rechts
warte 0.4
ziehe titel terminal nach rand links
warte 0.4

schritt Bildschirm und Einstellungen
text Die Auflösung lässt sich zur Laufzeit ändern, auf Retina-Bildschirmen zeichnet VibanOS doppelt so fein. Neu
text gezeichnet wird nur, was sich ändert: 71 statt 5 Bilder je Sekunde.
notiz Auflösung zur Laufzeit wählbar. Auf Retina zeichnet VibanOS in doppelter Auflösung, die Schrift bleibt scharf.
notiz Neuzeichnen in Teilen: nur die Stellen, die sich geändert haben. In QEMU auf dem Mac 71 statt 5 Bilder je Sekunde.
klick dock einstellungen
warte 2.5
klick schliessen einstellungen

# -- Dateien, Rechte, Pipes --

schritt App Dateien
text Die App Dateien zeigt die FAT-Festplatte mit Ordnern und Spalten. Im Terminal kommen cp, mv, pwd und df dazu.
notiz Die Platte ist FAT, den Treiber bringt COSMOS mit. Die App Dateien zeigt sie in Spalten wie der Finder.
notiz pwd zeigt den aktuellen Ordner, df den belegten und freien Platz.
befehl clear
befehl pwd
befehl df
klick dock dateien
warte 2.5
klick schliessen dateien

schritt Dateirechte wie Unix
text FAT kennt keine Rechte, deshalb führt VibanOS sie in einer eigenen Datei und prüft jeden Zugriff an einer Stelle,
text im Terminal wie in der App Dateien. Besitzer, Gruppe und drei Ziffern wie unter Linux.
notiz FAT hat keine Rechte: Besitzer, Gruppe und Modus stehen in einer eigenen Datei von VibanOS.
notiz Eine Stelle prüft jeden Zugriff, für das Terminal und die App Dateien gleich.
notiz 640 heißt: Besitzer liest und schreibt, die Gruppe liest, alle anderen nichts.
befehl clear
befehl write notiz.txt Hallo aus VibanOS
befehl chmod 640 notiz.txt
befehl ls -l

schritt Pipes und Umleitung
text Pipes und Umleitungen verbinden Befehle wie unter Linux. Kein Befehl musste dafür umgebaut werden: Die Shell
text schneidet die Ausgabe mit und reicht sie als Eingabe weiter.
notiz help | wc zählt die Zeilen der Hilfe, help | grep filtert sie.
notiz > schreibt die Ausgabe in eine Datei, < liest die Eingabe aus einer Datei.
notiz Kein Befehl kennt Pipes: Die Shell fängt die Ausgabe ab und gibt sie dem nächsten als Eingabe.
befehl clear
befehl help | wc
befehl help | grep Rechte
befehl ls -l > liste.txt
befehl grep notiz < liste.txt

# -- Prozesse und Kontextwechsel --

schritt Prozesse mit eigenem Stack
text Jeder Prozess läuft in einem eigenen Kontext mit eigenem Stack. Auch offene Apps sind Prozesse, die
text Aktivitätsanzeige rechts zählt alle mit.
notiz start counter und start clock starten zwei Prozesse. $! ist die Nummer des zuletzt gestarteten.
notiz ps zeigt alle Prozesse, auch die offenen Apps. Rechts zählt die Aktivitätsanzeige mit.
befehl clear
befehl start counter
befehl zaehler=$!
befehl start clock
befehl uhr=$!
befehl ps

schritt Kontextwechsel
text Ein blockierter Prozess bekommt keine CPU, bis er geweckt wird. Wer die CPU abgibt, bleibt mitten im Programm
text stehen: context zeigt seinen Stack und die gesicherten Register.
notiz block nimmt den Zähler aus dem Scheduler, ps zeigt ihn als blockiert. unblock weckt ihn wieder.
notiz Echter Kontextwechsel: Jeder Prozess läuft auf einem eigenen Thread mit eigenem Stack, immer nur einer zur Zeit.
notiz context zeigt, wo der Prozess stehen geblieben ist: Stack und gesicherte Register.
befehl clear
befehl block $zaehler
befehl ps | grep counter
befehl unblock $zaehler
befehl context $zaehler

# -- Interrupts, Signale, Netzwerk --

schritt Timer-Interrupt
text Alle 10 ms kommt ein echter Timer-Interrupt. Verschluckt QEMU welche, zählt VibanOS sie an der CPU-Uhr nach.
text Darauf bauen sleep, uptime und die Zeitscheiben.
notiz interrupts zeigt, wie oft jeder Interrupt kam. Der Timer kommt alle 10 ms.
notiz QEMU verschluckt auf dem Mac Ticks. VibanOS misst an der CPU-Uhr nach und holt sie nach.
notiz sleep 1 wartet eine Sekunde, ohne die CPU festzuhalten. uptime zählt seit dem Start.
befehl clear
befehl interrupts
befehl sleep 1
befehl uptime

schritt Signale
text Signale halten Prozesse an, setzen sie fort oder beenden sie. kill schickt TERM: Der Prozess endet, gibt alle
text Sperren frei, und sein Stack geht an den nächsten Prozess.
notiz STOP hält die Uhr an, CONT setzt sie fort, kill schickt TERM und beendet sie.
notiz Beim Ende gibt der Prozess alle Sperren frei, sein Stack wird für den nächsten wiederverwendet.
befehl clear
befehl signal $uhr STOP
befehl ps | grep clock
befehl signal $uhr CONT
befehl kill $uhr
befehl kill $zaehler

schritt Netzwerk
text Die Netzwerkkarte und das Protokoll bis ICMP bringt COSMOS mit. VibanOS gibt ihr eine feste Adresse und fragt
text QEMU mit ping.
notiz Karte und Protokolle bis ICMP kommen von COSMOS. VibanOS stellt die Adresse ein und schickt die Pings.
notiz Im Netz von QEMU ist VibanOS 10.0.2.15, der Rechner dahinter ist 10.0.2.2.
befehl clear
befehl ifconfig
befehl ping 10.0.2.2

# -- Deadlocks: die speisenden Philosophen --

schritt Die speisenden Philosophen
text Fünf Philosophen, fünf Gabeln. Jeder Philosoph ist ein Prozess, jede Gabel ein Betriebsmittel. Essen darf nur,
text wer beide Gabeln neben sich hat. Grün isst, gelb wartet, grau denkt.
notiz Klassisches Problem von Dijkstra zu Deadlocks.
notiz Jeder Philosoph ist ein echter Prozess, jede Gabel ein Betriebsmittel in der Sperrverwaltung von VibanOS.
notiz Grün isst, gelb wartet auf eine Gabel, grau denkt.
klick dock philosophen
warte 3

schritt Deadlock
text Jetzt greifen alle zugleich zu ihrer linken Gabel. Jeder hält eine und wartet auf die seines Nachbarn. VibanOS
text findet den Zyklus im Wartet-auf-Graphen.
notiz Alle nehmen zugleich die linke Gabel und warten auf die rechte: Keiner kommt weiter.
notiz Alle vier Bedingungen nach Coffman gelten: exklusiv, halten und warten, kein Entzug, zyklisches Warten.
notiz VibanOS findet den Kreis im Wartet-auf-Graphen und zeichnet ihn gepunktet.
klick knopf philosophen deadlock
warte 3

schritt Auflösen
text VibanOS beendet einen Prozess aus dem Zyklus und gibt seine Gabeln frei. Die anderen essen weiter.
notiz Erkennen und Auflösen: Ein Prozess aus dem Kreis wird beendet, seine Gabeln werden frei.
notiz Die anderen essen weiter, der Kreis ist weg.
klick knopf philosophen aufloesen
warte 3

schritt Banker-Algorithmus
text Mit dem Banker-Algorithmus gibt es eine Gabel nur, wenn danach noch jeder fertig werden kann. Der Deadlock entsteht
text gar nicht erst, einer wartet etwas länger.
notiz Vermeiden statt Auflösen: Vor jeder Vergabe prüft VibanOS, ob danach noch jeder fertig werden kann.
notiz Wenn nicht, wartet der Prozess. Derselbe Knopf Deadlock erzeugt jetzt keinen Kreis mehr.
klick knopf philosophen banker
warte 0.6
klick knopf philosophen deadlock
warte 4

schritt Zusammenfassung
text Grundlage, Oberfläche, Dateien und Rechte, Pipes, Kontextwechsel, Timer-Interrupt, Netzwerk und Deadlocks.
text Zum Schluss räumt VibanOS auf: der Tisch, der Banker-Algorithmus und die Dateien vom Anfang.
notiz Ein Satz je Teil, dann Übergabe an Niclas: Fenstergröße, Dateien, Skripte und Nutzer.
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
text Jedes Fenster lässt sich an Rändern und Ecken größer und kleiner ziehen, dort wird der Zeiger zum Doppelpfeil.
text Der grüne Knopf vergrößert es ganz, ein zweiter Klick holt die alte Größe zurück.
notiz An einem Rand oder einer Ecke ziehen: Der Zeiger wird zum Doppelpfeil, das Fenster wächst oder schrumpft.
notiz Grüner Knopf: ganz groß. Zweiter Klick: die alte Größe kommt zurück.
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
text cp -r kopiert einen Ordner samt Inhalt, rm -r löscht ihn nach einer Rückfrage. Beides arbeitet in kleinen Schritten,
text damit die Oberfläche bedienbar bleibt, und Escape bricht ab.
notiz cp -r kopiert einen Ordner mit allem darin, rm -r löscht ihn erst nach einer Rückfrage.
notiz Beides läuft in kleinen Schritten, die Oberfläche bleibt dabei bedienbar. Escape bricht ab.
notiz cp -r projekt projekt/innen zeigt: Ein Ordner lässt sich nicht in sich selbst kopieren.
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
text Die App Dateien benennt um und löscht, mit denselben Prüfungen wie mv und rm im Terminal. Vor dem Löschen
text fragt sie nach, denn einen Papierkorb gibt es nicht.
notiz Zeile wählen, Umbenennen, Name ändern, Eingabe. Dieselben Prüfungen wie mv im Terminal.
notiz Löschen fragt vorher nach, denn einen Papierkorb gibt es nicht.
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
text sh führt eine Textdatei Zeile für Zeile aus, mit Variablen, if, for und sleep, ohne das System anzuhalten.
text Eine autostart.sh im eigenen Ordner läuft bei jeder Anmeldung.
notiz Das Skript runde.sh entsteht mit echo und Umleitung, dann führt sh es aus: eine for-Schleife über drei Wörter.
notiz Das Skript läuft neben der Oberfläche, das System hält dabei nicht an.
notiz Danach kommt eine Zeile unsinn dazu: sh meldet den unbekannten Befehl.
notiz Eine autostart.sh im eigenen Ordner läuft bei jeder Anmeldung.
befehl clear
befehl echo ""for x in eins zwei drei"" > runde.sh
befehl echo ""echo Runde \$x"" >> runde.sh
befehl echo done >> runde.sh
befehl cat runde.sh
befehl sh runde.sh
befehl echo unsinn >> runde.sh
befehl sh runde.sh

schritt Nutzer und Gruppen
text Mehrere Nutzer mit Passwort als Hash mit Salt. Rechte hängen an Gruppen, Administratoren brauchen wie unter Linux sudo.
text Am Anmeldebildschirm wählt man seinen Nutzer per Klick auf das Bild oder legt sich selbst an.
notiz Passwörter stehen nur als Hash mit Salt auf der Platte, nie im Klartext.
notiz Rechte hängen an Gruppen. Wer in admin ist, braucht trotzdem sudo, wie unter Linux.
notiz Falls jemand fragt: Der Hash ist FNV-1a mit 4096 Runden, nicht kryptografisch sicher. COSMOS hat keine Kryptobibliothek.
befehl clear
befehl whoami
befehl users
befehl groups
befehl perms

schritt Nutzer anlegen und löschen
text Neue Nutzer kommen in die Gruppe users und haben keine Systemrechte. Auch in admin gelten sie erst mit sudo.
text root lässt sich nicht löschen, vor dem Löschen eines Nutzers fragt VibanOS nach, sein Ordner bleibt.
notiz useradd gast fragt nach dem Passwort. Der neue Nutzer ist in users und hat keine Systemrechte.
notiz usermod -aG admin gast nimmt ihn in admin auf, die Rechte gelten aber erst mit sudo.
notiz userdel root wird abgelehnt. userdel gast fragt nach, sein Ordner bleibt. Dann Übergabe an Basti.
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
text Eine App zum Schreiben, öffnet per Doppelklick in Dateien oder mit edit im Terminal. Sichern mit Strg+S oder dem
text Knopf, die Rechte prüft der Editor erst beim Sichern.
notiz edit vortrag.txt öffnet den Texteditor, in der App Dateien geht es per Doppelklick.
notiz Sichern mit Strg+S oder dem Knopf. Die Rechte prüft der Editor erst beim Sichern.
notiz Danach zeigt cat den Inhalt, rm räumt die Datei wieder weg.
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
text Ein simuliertes RAM von 1 MB in 256 Rahmen mit Seitentabellen. Eine Adresse wird in Schritten übersetzt, eine Seite,
text die der Prozess nicht hat, löst einen Page Fault aus.
notiz Simuliertes RAM: 1 MB in 256 Rahmen zu je 4 KB, jeder Prozess hat eine eigene Seitentabelle.
notiz Ein Zähler als Prozess, alloc gibt ihm 2 Seiten.
notiz translate übersetzt eine Adresse: Seite, Versatz, Rahmen. 20000 liegt in keiner seiner Seiten: Page Fault.
befehl clear
befehl start counter
befehl p=$!
befehl alloc $p 2
befehl translate $p 0x1010
befehl translate $p 20000

schritt Seitentabelle und Freigeben
text pagetable zeigt, welche Seite in welchem Rahmen liegt. free gibt eine Seite zurück, sie bleibt als nicht vorhanden
text stehen, damit sich die Adressen der anderen Seiten nicht verschieben.
notiz pagetable: welche Seite in welchem Rahmen liegt.
notiz free gibt Seite 0 zurück. Sie bleibt als nicht vorhanden stehen, die anderen Adressen bleiben gleich.
notiz frames zeigt, welche Rahmen belegt sind.
befehl clear
befehl pagetable $p
befehl free $p 0
befehl pagetable $p
befehl frames

schritt Blöcke variabler Größe
text Neben festen Seiten gibt es Blöcke beliebiger Größe in einem eigenen Bereich von 32 KB. Wir füllen ihn mit fünf
text Blöcken und geben zwei davon wieder frei.
notiz Ein eigener Bereich von 32 KB für Blöcke beliebiger Größe: malloc und mfree.
notiz Fünf Blöcke mit 8, 4, 8, 4 und 8 KB, dann werden die beiden 4-KB-Blöcke frei.
notiz memmap zeigt die Belegung als Karte.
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
text 8 KB sind frei, aber in zwei Lücken zu 4 KB. Ein Block von 6 KB passt nicht, obwohl genug frei ist. Das ist
text externe Fragmentierung, malloc sagt es selbst.
notiz 8 KB sind frei, aber verteilt auf zwei Lücken zu 4 KB.
notiz malloc 6K scheitert und sagt, warum. fragstat misst, wie zerstückelt der Bereich ist.
befehl clear
befehl memmap
befehl malloc 6K
befehl fragstat

schritt Kompaktieren
text compact schiebt die belegten Blöcke samt Inhalt zusammen. Aus zwei kleinen Lücken wird eine große, jetzt passt
text der Block.
notiz compact schiebt alle belegten Blöcke samt Inhalt nach vorn.
notiz Aus zwei Lücken zu 4 KB wird eine zu 8 KB, jetzt klappt malloc 6K.
befehl clear
befehl compact
befehl malloc 6K
befehl f=$!
befehl memmap

schritt First, Best und Worst Fit
text fragtest lässt alle drei Strategien dieselbe Folge von Anfragen abarbeiten. Hier gewinnt Best Fit, aber keine
text Strategie ist immer die beste. Danach geben wir alle Blöcke wieder frei.
notiz First Fit nimmt die erste passende Lücke, Best Fit die kleinste, Worst Fit die größte.
notiz fragtest spielt dieselbe Folge mit allen drei durch. Hier gewinnt Best Fit, aber nicht immer.
notiz Danach sind alle Blöcke wieder frei.
befehl clear
befehl fragtest
befehl mfree $a
befehl mfree $c
befehl mfree $e
befehl mfree $f

schritt Speicherschutz
text Jede Seite hat Rechte wie bei Unix. Jeder Zugriff wird vorher geprüft: fremder Speicher und Schreiben auf eine
text schreibgeschützte Seite werden abgelehnt, der Prozess endet.
notiz Jede Seite hat eigene Rechte: lesen, schreiben, ausführen.
notiz memdemo versucht zwei verbotene Zugriffe: fremden Speicher und Schreiben auf eine schreibgeschützte Seite.
notiz Beide werden abgelehnt, der Prozess endet.
befehl clear
befehl memdemo

schritt Protokoll der Verstöße
text memlog listet jeden abgelehnten Zugriff. Gemeinsamer Speicher heißt: zwei Seitentabellen zeigen auf denselben
text Rahmen, jede mit eigenen Rechten.
notiz memlog listet jeden abgelehnten Zugriff.
notiz Gemeinsamer Speicher: Zwei Seitentabellen zeigen auf denselben Rahmen, jede mit eigenen Rechten.
befehl clear
befehl memlog

schritt Automatische Prüfung
text Jeder Pull Request bekommt automatisch einen grünen oder roten Haken: der Selbsttest ohne VM und der echte
text COSMOS-Bau. Rot heißt: nicht mergen.
notiz GitHub Actions prüft jeden Pull Request: den Selbsttest ohne VM und den echten Bau mit COSMOS.
notiz Rot heißt: nicht mergen.
befehl clear
befehl kill $p

# ==== Teil Finn: Treiber, serielle Schnittstelle, Systemaufrufe, Mitteilungen, Schlange ====
sprecher Finn

schritt Treiber und Ports
text Treiber sprechen über Ports direkt mit der Hardware: COM1 für die serielle Schnittstelle, der PC-Speaker für Töne.
text drivers zeigt alle mit Status, inb liest einen Port, beep spielt einen Ton.
notiz drivers listet die Treiber mit Status, driver start und stop schalten sie.
notiz inb und outb greifen direkt auf Ports zu, nur im Kernelmode.
notiz beep 440 300: Kammerton A über Kanal 2 des Timer-Chips, 300 ms lang.
befehl clear
befehl drivers
befehl inb 0x61
befehl beep 440 300

schritt Serielle Schnittstelle
text send schickt eine Nachricht mit Prüfsumme über COM1. In QEMU kommt sie auf dem Rechner an, receive und chat
text lesen in die andere Richtung.
notiz send hängt eine Prüfsumme an und schreibt über den COM1-Treiber, 115200 Baud.
notiz Die Nachricht steht jetzt in der Ausgabe von QEMU auf dem Mac.
notiz Über denselben Weg bekommt die Vortragsansicht ihre Schritte.
befehl clear
befehl send Hallo vom Vortrag

schritt Systemaufrufe
text Befehle wie echo und cat gehen über Systemaufrufe statt direkt an den Kernel. strace zeigt jeden Aufruf mit
text Argumenten und Ergebnis.
notiz Zwölf Systemaufrufe, darunter open, read und close mit einer Tabelle offener Dateien.
notiz strace on protokolliert jeden Aufruf, strace off schaltet es wieder ab.
befehl clear
befehl strace on
befehl echo Hallo
befehl strace off

schritt Mitteilungen
text Mitteilungen erscheinen oben rechts und stapeln sich. Ein Klick auf die Uhr öffnet die Mitteilungszentrale mit
text allen. Auch das System meldet sich so, etwa wenn ein Prozess endet.
notiz notify zeigt eine eigene Mitteilung, sie blendet sich nach ein paar Sekunden aus.
notiz Prozessende, Speicherschutz und eine fast volle Platte melden sich von selbst.
notiz Nicht in der Vorführung: die Suche mit Strg+Leertaste, sie findet Apps und Befehle.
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
text Strg+Leertaste öffnet die Suche über allem. Sie rechnet, findet Apps, Befehle und Dateien und startet den Treffer
text mit Eingabe. Hier rechnet sie und öffnet dann das Spiel Schlange.
notiz Strg+Leertaste öffnet die Suche, sie liegt über allen Fenstern. Escape schließt sie wieder.
notiz Eine Rechnung wie 12*7+6 rechnet sie sofort aus, das Ergebnis steht als erster Treffer da.
notiz Sie findet Apps, Befehle und Dateien. Eingabe startet den markierten Treffer, hier die App Schlange.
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
text Ein Spiel als eigener Prozess: Die Schlange läuft im Scheduler mit, pausiert beim Verlassen des Fensters und
text merkt sich die Bestenliste je Nutzer. Der Autopilot spielt eine kurze Runde.
notiz Die Schlange ist ein Prozess mit eigenem Schritt je Takt.
notiz Verlässt man das Fenster, pausiert sie. Die Bestenliste steht in home/<name>/schlange.txt.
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
text Vier Strategien: FCFS, SJF, Round Robin mit Zeitscheibe und Prioritäten mit Alterung. schedtest lässt alle
text dieselben Aufträge abarbeiten und vergleicht die Zeiten.
notiz sched zeigt die aktuelle Strategie, sched rr wechselt sie.
notiz schedtest: dieselben drei Aufträge mit allen Strategien, Warte- und Durchlaufzeiten im Vergleich.
notiz Alterung: Wer lange wartet, steigt in der Priorität, damit niemand verhungert.
befehl clear
befehl sched
befehl schedtest

schritt Kommunikation zwischen Prozessen
text Prozesse schicken sich Nachrichten in Postfächer, asynchron oder synchron mit Warten auf die Antwort. ipcdemo
text zeigt Ping, Pong und einen Logger.
notiz Jeder Prozess hat ein Postfach. Send legt ab, Receive holt ab.
notiz Synchron wartet der Sender, bis die Nachricht abgeholt ist.
notiz ipcdemo async: Ping und Pong schicken sich Nachrichten, der Logger schreibt mit.
befehl clear
befehl ipcdemo async
warte 2

schritt Rechte der Systemaufrufe
text Manche Systemaufrufe gehen nur im Kernelmode. Ein Prozess im Usermode wird abgelehnt, mit Fehlercode und
text Eintrag im Protokoll.
notiz syscalls zeigt alle Aufrufe, die Spalte sagt, ob User oder nur Kernel.
notiz Ein Aufruf aus dem Usermode, der Kernel braucht, wird abgelehnt und protokolliert.
befehl clear
befehl syscalls

schritt Sperre und Hintergrund
text Der Bildschirm lässt sich sperren, die Sitzung läuft dahinter weiter. Das Hintergrundbild wählt jeder Nutzer
text selbst in den Einstellungen.
notiz Sperren über das Menü, entsperren mit dem eigenen Passwort. Programme laufen weiter.
notiz Drei Hintergründe: Abendrot, Nordlicht, Tiefsee. Gespeichert je Nutzer.
klick dock einstellungen
warte 2.5
klick schliessen einstellungen
befehl clear

# ==== Neue Teile kommen vor das Danke ====
# Jeder Teil fängt mit einem Kommentar und 'sprecher <Name>' an und räumt am Ende auf (Apps zu, gestartete Prozesse
# beendet), damit der nächste auf einem sauberen Schreibtisch beginnt.

sprecher Alle

schritt Danke
text Danke fürs Zuschauen. Die Doku zu jedem Teil steht unter vibanos.cxdex.de. Fragen?
notiz Fragen sammeln, jeder beantwortet die Fragen zu seinem Teil.
notiz ps zeigt: Alle Prozesse der Vorführung sind beendet.
befehl clear
befehl ps
";
    }
}
