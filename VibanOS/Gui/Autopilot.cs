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
notiz Willkommen zu VibanOS. Wir sind fünf, und jeder von uns stellt seinen Teil selbst vor.
notiz Alles, was gleich läuft, ist live in QEMU, nichts davon ist ein Video. Der Autopilot bedient das System über dieselben Wege wie Maus und Tastatur.
notiz Beim Start lädt ein Bootloader den Kernel in den Speicher und springt hinein. Ab da gehört die Maschine dem Betriebssystem.
notiz Unser Bootloader heißt Limine. Er wartet keine Sekunde, lädt VibanOS und stellt 1280 mal 720 Pixel ein. Dann wird die Platte eingehängt, und die Teilsysteme starten.
notiz Danach läuft im Kernel eine einzige Schleife: Eingaben lesen, nur Geändertes zeichnen, dann ist ein Prozess dran. Erst nach drei Fehlern in Folge gibt der Kernel auf.
text Ein eigenes Betriebssystem in C#, gebaut auf COSMOS 3.0 und übersetzt mit NativeAOT. Es startet in QEMU über den
text Bootloader Limine. Diese Vorführung bedient es selbst, mit der Leertaste geht es weiter.

schritt Grundlage auf COSMOS 3
notiz VibanOS ist in Schichten gebaut. Unten kapselt COSMOS die Hardware, darüber liegt unser System, das die Geräte nie direkt anspricht.
notiz COSMOS liefert Start, Treiber für Tastatur, Maus, Grafik, Netzwerk und FAT, dazu Timer, Threads und Garbage Collector. Shell, Fenster und alles darüber sind VibanOS.
notiz Übersetzt wird mit NativeAOT aus .NET 10. Unser C# wird also vorab direkt in Maschinencode für x64 übersetzt.
notiz Reflection gibt es im Kernel nicht. Deshalb tragen wir alle 99 Befehle von Hand ein, und die Schriften sind fest ins System einkompiliert.
notiz COSMOS führt alles im Ring 0 aus. Kernel- und Usermodus simulieren wir: Die Shell gilt als Kernel, Prozesse als User, und jeder Systemaufruf prüft den Modus.
text COSMOS liefert Start, Treiber und Speicher, alles darüber ist VibanOS. Nur zwei Dateien sprechen mit COSMOS:
text Kernel.cs und Hardware.cs. Der Rest ist normales C#.

schritt Selbsttest und Werkstatt
notiz Weil nur zwei Dateien COSMOS brauchen, ersetzen wir die Hardware im Test durch eine Attrappe. Die Platte ist dann ein Ordner, den Timer löst der Test selbst aus.
notiz Der Test spielt eine ganze Sitzung durch, von der Ersteinrichtung über Befehle und Fenster bis zum Nutzerwechsel. Inzwischen sind das über 900 Prüfungen und 42 Bildschirmfotos.
notiz Er prüft auch das Zeichnen: Das stückweise aktualisierte Bild muss genau dem komplett neu gezeichneten entsprechen. Bei jedem Pull Request läuft er automatisch.
notiz Was der Test nicht zeigt: ob COSMOS den Code übersetzt und die Hardware mitspielt. Deshalb baut die CI auch mit COSMOS, und jedes Feature probieren wir in QEMU aus.
notiz Dafür gibt es die Werkstatt, eine kleine Web-App auf dem eigenen Rechner. Sie holt jeden Branch in einen eigenen Ordner, baut ihn und startet QEMU.
text Weil der Rest normales C# ist, prüft ein Selbsttest mit über 700 Prüfungen VibanOS auf jedem Rechner, ganz ohne VM.
text Die Werkstatt holt, baut und startet jeden Branch mit einem Klick.

# -- Oberfläche --

schritt Schreibtisch und Fenster
notiz Der Fenstermanager führt eine Liste von hinten nach vorn und zeichnet in dieser Reihenfolge. Ein Klick hängt ein Fenster ans Ende, so kommt es nach vorn und bekommt die Tastatur.
notiz Menüleiste, Dock, Fenster und Schrift zeichnen wir selbst. Inter und JetBrains Mono liegen fertig gerastert im System, Farben und Maße kommen aus dem Designsheet.
notiz Jede Animation hat eine feste Dauer, Öffnen 200 und Minimieren 300 Millisekunden. Der Fortschritt ist vergangene Zeit durch Dauer, ruckelt ein Bild, fallen nur Zwischenstufen weg.
notiz Beim Öffnen und Minimieren strecken wir nur ein Standbild des Fensters. Beim Zoomen bewegt sich das echte Fenster, damit der Inhalt mitwächst.
notiz Minimieren versteckt nur das Fenster, der Prozess der App läuft weiter. Erst Schließen beendet ihn.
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
notiz Fenster lassen sich kacheln, also nebeneinander anordnen, statt sich zu überlappen. So muss man nichts mehr hinter anderen Fenstern suchen.
notiz Angedockt wird, sobald die Maus beim Ziehen weniger als 4 Punkte vom Rand entfernt ist. Eine durchscheinende Fläche zeigt vorher, wo das Fenster landet.
notiz Ein Rand ergibt die Hälfte zwischen Menüleiste und Dock, eine Ecke ein Viertel. Steht dort schon ein Fenster, teilen sich beide die Hälfte.
notiz Andocken nutzt dieselbe Bewegung wie der grüne Zoomknopf. Das Fenster merkt sich seine alte Größe und bekommt sie zurück, wenn man es wieder wegzieht.
text Ein Fenster am Bildschirmrand dockt an und füllt die Hälfte. So stehen Terminal und Aktivitätsanzeige ab jetzt
text nebeneinander.
ziehe titel aktivitaet nach rand rechts
warte 0.4
ziehe titel terminal nach rand links
warte 0.4

schritt Bildschirm und Einstellungen
notiz Das Bild liegt als Pixelfeld im Speicher der Grafik. Statt jedes Mal alles zu kopieren, schicken wir nur die Rechtecke, die sich geändert haben.
notiz Dafür geht VibanOS jedes Bild zweimal durch. Beim ersten Mal wird nur vermessen: Jeder Zeichenbefehl ändert eine Prüfsumme in den Kacheln von 32 Punkten, die er berührt.
notiz Kacheln mit derselben Summe wie im letzten Bild bleiben stehen. Aus dem Rest werden höchstens sechs Rechtecke, und nur die kopieren wir auf den Bildschirm.
notiz Die Auflösung lässt sich im laufenden Betrieb umstellen, ab 800 mal 600 bis zur Pixelzahl von 1920 mal 1200. Das geht mit der VMware-Grafik und wird je Nutzer gespeichert.
notiz Hat die Grafik mindestens 1,9 mal so viele Pixel wie der Rechner Punkte, zeichnet VibanOS doppelt so fein. Fenster und Maus rechnen weiter in Punkten.
text Die Auflösung lässt sich zur Laufzeit ändern, auf Retina-Bildschirmen zeichnet VibanOS doppelt so fein. Neu
text gezeichnet wird nur, was sich ändert: 71 statt 5 Bilder je Sekunde.
klick dock einstellungen
warte 2.5
klick schliessen einstellungen

# -- Dateien, Rechte, Pipes --

schritt App Dateien
notiz Ein Dateisystem ordnet die Blöcke einer Platte zu Dateien und Ordnern. FAT führt dafür eine Tabelle, die für jeden Cluster den nächsten der Datei nennt.
notiz Den FAT-Treiber bringt COSMOS mit. Beim Start hängen wir die erste FAT-Partition ein, danach arbeiten wir mit den ganz normalen Dateiklassen von .NET.
notiz pwd zeigt den aktuellen Ordner, nach der Anmeldung den eigenen Home-Ordner. df zeigt, wie viel Platz insgesamt, belegt und frei ist.
notiz cp und mv überschreiben nie etwas. Weil FAT Groß- und Kleinschreibung nicht unterscheidet, lehnt mv das Umbenennen von a.txt in A.txt ab, das wäre dieselbe Datei.
notiz Die App Dateien prüft jeden Zugriff genau wie das Terminal. Ein Doppelklick öffnet eine Datei im Texteditor.
text Die App Dateien zeigt die FAT-Festplatte mit Ordnern und Spalten. Im Terminal kommen cp, mv, pwd und df dazu.
befehl clear
befehl pwd
befehl df
klick dock dateien
warte 2.5
klick schliessen dateien

schritt Dateirechte wie Unix
notiz Wie unter Unix hat jede Datei einen Besitzer, eine Gruppe und je drei Rechte: lesen, schreiben, ausführen, jeweils für Besitzer, Gruppe und alle anderen.
notiz 640 heißt also: Der Besitzer darf lesen und schreiben, die Gruppe nur lesen, alle anderen gar nichts.
notiz Die Rechte stehen in einer eigenen Systemdatei, eine Zeile pro Eintrag. Neue Dateien bekommen 644, neue Ordner 755, Home-Ordner 700.
notiz Terminal, Umleitungen, Texteditor und die App Dateien nutzen alle dieselbe Prüfung. So kommt kein Weg an ihr vorbei.
notiz Löschen ist strenger als unter Unix und braucht auch Schreibrecht an der Datei selbst. chmod darf nur der Besitzer, root und Administratoren mit sudo dürfen alles.
text FAT kennt keine Rechte, deshalb führt VibanOS sie in einer eigenen Datei und prüft jeden Zugriff an einer Stelle,
text im Terminal wie in der App Dateien. Besitzer, Gruppe und drei Ziffern wie unter Linux.
befehl clear
befehl write notiz.txt Hallo aus VibanOS
befehl chmod 640 notiz.txt
befehl ls -l

schritt Pipes und Umleitung
notiz Mit einer Pipe wird die Ausgabe eines Befehls zur Eingabe des nächsten, ohne dass einer den anderen kennt. Mit größer und kleiner leitet man in Dateien um oder liest aus ihnen.
notiz Die Hilfe hat eine Zeile pro Befehl und einen Hinweis am Ende, also 100 Zeilen. grep achtet dabei auf Groß- und Kleinschreibung.
notiz Die Shell zerlegt die Zeile an diesen Zeichen. Die Ausgabe eines Befehls sammelt sie in einer Liste und reicht sie dem nächsten als Eingabe weiter.
notiz Fehlermeldungen gehen nie in die Pipe, sondern immer ins Terminal, wie stderr unter Unix. Weil die Zieldatei vorher leer angelegt wird, steht liste.txt selbst in der Liste.
notiz Anders als unter Unix laufen die Befehle einer Pipe nacheinander, nicht gleichzeitig. Befehle mit Rückfrage lehnt die Pipe ab.
text Pipes und Umleitungen verbinden Befehle wie unter Linux. Kein Befehl musste dafür umgebaut werden: Die Shell
text schneidet die Ausgabe mit und reicht sie als Eingabe weiter.
befehl clear
befehl help | wc
befehl help | grep Rechte
befehl ls -l > liste.txt
befehl grep notiz < liste.txt

# -- Prozesse und Kontextwechsel --

schritt Prozesse mit eigenem Stack
notiz Zu jedem Prozess gehört ein Kontrollblock mit Nummer, Zustand, Besitzer und Kontext. Ein Prozess ist bereit, läuft, ist blockiert oder beendet.
notiz Jeder Prozess bekommt einen eigenen Thread mit 256 KiB Stack. Die Register sichert COSMOS beim Wechsel.
notiz Der Zähler merkt sich seinen Stand in einer lokalen Variable. Die liegt auf seinem eigenen Stack und übersteht damit jeden Wechsel.
notiz Geplant wird mit Round Robin, und zwar kooperativ: Ein Prozess behält die CPU, bis er sie abgibt, blockiert oder endet. Es gibt höchstens 64 Prozesse.
notiz Auch jedes offene Fenster zählt als Prozess, nur ohne eigenes Programm. Einen eigenen Stack oder Kontextwechsel braucht es nicht.
text Jeder Prozess läuft in einem eigenen Kontext mit eigenem Stack. Auch offene Apps sind Prozesse, die
text Aktivitätsanzeige rechts zählt alle mit.
befehl clear
befehl start counter
befehl zaehler=$!
befehl start clock
befehl uhr=$!
befehl ps

schritt Kontextwechsel
notiz Ein Prozess ist bereit, laufend, blockiert oder beendet. Der Scheduler wählt nur unter den bereiten, ein blockierter kommt erst nach dem Wecken wieder dran.
notiz Jeder Prozess hat in VibanOS einen eigenen Thread mit 256 KB Stack. Es läuft immer genau einer, wie bei einem Staffelstab. Deshalb braucht der übrige Code keine Sperren.
notiz Beim Wechsel legt COSMOS die Register auf dem Stack des alten Prozesses ab, insgesamt 18 Werte. Später macht der Prozess genau an dieser Stelle weiter.
notiz Deshalb übersteht auch der Zählerstand das Blockieren. Er liegt als lokale Variable auf dem eigenen Stack des Prozesses.
notiz Ein Prozess wird nicht mitten im Code unterbrochen. Er behält die CPU, bis er sie selbst abgibt, blockiert oder endet.
text Ein blockierter Prozess bekommt keine CPU, bis er geweckt wird. Wer die CPU abgibt, bleibt mitten im Programm
text stehen: context zeigt seinen Stack und die gesicherten Register.
befehl clear
befehl block $zaehler
befehl ps | grep counter
befehl unblock $zaehler
befehl context $zaehler

# -- Interrupts, Signale, Netzwerk --

schritt Timer-Interrupt
notiz Ein Timerbaustein löst in festen Abständen einen Interrupt aus. Die CPU unterbricht dann ihre Arbeit und springt in eine kurze Behandlungsroutine.
notiz VibanOS lässt sich alle 10 ms rufen, also 100 Mal pro Sekunde. Dieser Rückruf läuft im Interrupt und darf nur Zähler hochzählen, sonst stürzt COSMOS ab.
notiz QEMU verschluckt Interrupts, wenn der Gast nicht nachkommt. Auf dem Mac kamen nur rund 78 statt 100 pro Sekunde, die Uhr ging 22 Prozent nach.
notiz Darum zählt VibanOS fehlende Ticks an der CPU-Uhr nach. Kommen verschluckte Interrupts später gesammelt, geht die Uhr trotzdem nicht vor.
notiz Auf diesen Ticks bauen sleep, uptime und die Zeitscheiben auf. sleep wartet, ohne den Kernel anzuhalten, und ein Prozess bekommt bis zu 10 Ticks Zeitscheibe.
text Alle 10 ms kommt ein echter Timer-Interrupt. Verschluckt QEMU welche, zählt VibanOS sie an der CPU-Uhr nach.
text Darauf bauen sleep, uptime und die Zeitscheiben.
befehl clear
befehl interrupts
befehl sleep 1
befehl uptime

schritt Signale
notiz Signale sind kurze Nachrichten des Systems an einen Prozess. Wie unter Unix hält STOP an, CONT setzt fort und TERM beendet.
notiz Dazu kennt VibanOS noch USR1. Ein Prozess kann für ein Signal einen eigenen Handler haben, unser Zähler fängt USR1 ab und beginnt wieder bei 1.
notiz Angehalten ist kein eigener Zustand, sondern nur ein Merker. So kann ein Prozess angehalten sein und zugleich auf eine Sperre warten.
notiz Beim Beenden gibt VibanOS Speicher, Sperren und Plätze in Warteschlangen frei. Wartet der Prozess noch mitten im Programm, bekommt er die CPU ein letztes Mal und räumt auf.
notiz Seinen Stack übernimmt der nächste Prozess. COSMOS gibt den Stack eines beendeten Threads nicht frei, sonst kostete jeder neue Thread 256 KB für immer.
text Signale halten Prozesse an, setzen sie fort oder beenden sie. kill schickt TERM: Der Prozess endet, gibt alle
text Sperren frei, und sein Stack geht an den nächsten Prozess.
befehl clear
befehl signal $uhr STOP
befehl ps | grep clock
befehl signal $uhr CONT
befehl kill $uhr
befehl kill $zaehler

schritt Netzwerk
notiz Netzwerk ist in Schichten gebaut. Die Karte schickt Ethernet-Rahmen, ARP findet zur IP-Adresse die MAC, und IPv4 adressiert die Pakete.
notiz Ein Ping ist ein ICMP Echo Request mit seinem Echo Reply. COSMOS bringt Treiber für mehrere Karten und den ganzen Stapel bis TCP, DHCP und DNS mit.
notiz Einen eigenen Kartentreiber brauchen wir deshalb nicht. VibanOS gibt der Karte fest die Adresse 10.0.2.15, passend zum Netz von QEMU.
notiz DHCP nutzen wir bewusst nicht. COSMOS wartet dabei bis zu fünf Sekunden blockierend, und in der Kernel-Schleife darf nichts blockieren, sonst steht die Oberfläche still.
notiz Auch ping blockiert nicht, nach einer Sekunde ohne Antwort gilt ein Echo als verloren. Im eigenen Netz pingen wir nur das Gateway, denn nur das antwortet in QEMU.
text Die Netzwerkkarte und das Protokoll bis ICMP bringt COSMOS mit. VibanOS gibt ihr eine feste Adresse und fragt
text QEMU mit ping.
befehl clear
befehl ifconfig
befehl ping 10.0.2.2

# -- Deadlocks: die speisenden Philosophen --

schritt Die speisenden Philosophen
notiz Das Problem stammt von Dijkstra. Es zeigt, wie aus harmlosem Teilen von Betriebsmitteln ein Deadlock werden kann.
notiz Das ist keine Animation. Jeder Philosoph ist ein echter Prozess mit eigenem Stack, von Platon über Sokrates, Kant und Hegel bis Konfuzius.
notiz Jeder nimmt erst die linke, dann die rechte Gabel. Ist eine belegt, wird er blockiert und fragt nach dem Wecken erneut. Nach dem Essen legt er beide zurück.
notiz Denken dauert 0,8 bis knapp 2,4 Sekunden, Essen 1 bis knapp 2 Sekunden, gemessen am Timer-Interrupt. So isst jeder gleich schnell, egal wie viele Prozesse laufen.
notiz Das Fenster liest nur ab, wer welche Gabel hält. Kommt Rot dazu, steckt ein Philosoph im Deadlock.
text Fünf Philosophen, fünf Gabeln. Jeder Philosoph ist ein Prozess, jede Gabel ein Betriebsmittel. Essen darf nur,
text wer beide Gabeln neben sich hat. Grün isst, gelb wartet, grau denkt.
klick dock philosophen
warte 3

schritt Deadlock
notiz Nach Coffman braucht ein Deadlock vier Bedingungen zugleich: wechselseitigen Ausschluss, Halten und Warten, keinen Entzug und zyklisches Warten.
notiz Fehlt eine davon, kann kein Deadlock entstehen. Hier gelten alle vier: Jede Gabel gibt es nur einmal, und jeder hält die linke und wartet auf die rechte.
notiz Niemand nimmt einem Philosophen seine Gabel weg, und Konfuzius wartet auf die Gabel von Platon. Damit schließt sich der Kreis.
notiz Zum Erkennen reduziert VibanOS zuerst den Betriebsmittelgraphen. Wer seine Anforderung aus dem freien Rest decken kann, wird in Gedanken fertig und gibt alles zurück.
notiz Wer übrig bleibt, wird nie fertig. Von ihm aus folgt VibanOS den Kanten im Wartet-auf-Graphen, bis ein Prozess zum zweiten Mal kommt. Das ist der Zyklus.
text Jetzt greifen alle zugleich zu ihrer linken Gabel. Jeder hält eine und wartet auf die seines Nachbarn. VibanOS
text findet den Zyklus im Wartet-auf-Graphen.
klick knopf philosophen deadlock
warte 3

schritt Auflösen
notiz Nach dem Erkennen gibt es zwei Wege. Man beendet Prozesse aus dem Zyklus, oder man entzieht ihnen Betriebsmittel und setzt sie auf einen früheren Stand zurück.
notiz VibanOS beendet einen Prozess, und zwar den ersten im gefundenen Zyklus. Das ist derselbe Weg wie der Befehl kill im Terminal.
notiz Beim Beenden werden seine Gabel und sein angemeldeter Bedarf freigegeben. Alle Wartenden werden geweckt und fragen erneut an.
notiz Ein Kreis bricht, wenn ein Glied fehlt. Der Nachbar bekommt die frei gewordene Gabel und isst, danach löst sich die Kette Platz für Platz.
notiz Kosten wie Laufzeit, Priorität oder Fortschritt wägt VibanOS dabei nicht ab, anders als manche Lehrbuchverfahren.
text VibanOS beendet einen Prozess aus dem Zyklus und gibt seine Gabeln frei. Die anderen essen weiter.
klick knopf philosophen aufloesen
warte 3

schritt Banker-Algorithmus
notiz Der Banker-Algorithmus von Dijkstra vermeidet Deadlocks, statt sie zu erkennen. Er vergibt nur, wenn der Zustand danach sicher ist.
notiz Sicher heißt, es gibt eine Reihenfolge, in der jeder fertig wird. Dafür meldet jeder Philosoph am Anfang seinen Höchstbedarf an, also beide Gabeln.
notiz Bei jeder Anfrage vergibt VibanOS die Gabel erst probeweise und prüft wie beim Erkennen. Bliebe dann einer hängen, muss der Anfragende warten.
notiz Halten vier ihre linke Gabel, bekommt der Fünfte seine nicht, obwohl sie frei ist. Sonst hielte jeder eine. Sein Nachbar nimmt sie als rechte Gabel und isst.
notiz Der Preis: Jeder muss seinen Höchstbedarf vorher kennen, jede Anfrage kostet eine Prüfung über alle Prozesse, und manche harmlose Vergabe wird abgelehnt.
text Mit dem Banker-Algorithmus gibt es eine Gabel nur, wenn danach noch jeder fertig werden kann. Der Deadlock entsteht
text gar nicht erst, einer wartet etwas länger.
klick knopf philosophen banker
warte 0.6
klick knopf philosophen deadlock
warte 4

schritt Zusammenfassung
notiz COSMOS liefert Start, Treiber und Speicher. Fenster, Dock und Menüleiste zeichnet VibanOS selbst, nach einem Designsheet im Stil von macOS.
notiz FAT kennt keine Rechte, deshalb verwaltet VibanOS sie selbst und prüft sie an einer Stelle. Bei Pipes fängt die Shell die Ausgabe ab und reicht sie an Filter wie grep weiter.
notiz Dazu kommen ein echter Kontextwechsel mit eigenem Stack, ein Timer-Interrupt alle 10 ms mit nachgezählten Ticks, Signale wie unter Unix und Netzwerk mit ping.
notiz Die Philosophen zeigen die vier Bedingungen nach Coffman, das Erkennen im Wartet-auf-Graphen, das Auflösen durch Beenden und das Vermeiden per Banker-Algorithmus.
notiz Als Nächstes geht es um Fenstergröße, Ordner kopieren und löschen, Umbenennen in Dateien, Skripte sowie Nutzer mit Gruppen. Damit gebe ich an Niclas ab.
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
notiz Eine grafische Oberfläche arbeitet ereignisgesteuert. Bei jedem Klick prüft der Fenstermanager von vorn nach hinten, welches Fenster getroffen ist, und nur das bekommt den Klick.
notiz In jedem Durchlauf liest unser Kernel Tastatur und Maus. Der Desktop prüft erst Menüleiste und Dock, dann bei jedem Fenster den Rand, die Knöpfe, die Titelleiste und den Inhalt.
notiz Die Ecken greifen bewusst großzügig, zwölf Punkte an beiden Rändern entlang. Sonst würde man die runden Ecken kaum treffen.
notiz Beim Ziehen bleibt der gegenüberliegende Rand stehen, und das Fenster hat eine Mindestgröße. Vor dem Vergrößern merkt es sich Lage und Größe, deshalb kommt beides wieder zurück.
notiz Dabei wird nicht jedes Bild neu gezeichnet. Der Bildschirm ist in Kacheln von 32 Punkten geteilt, und an die Grafikkarte gehen nur Kacheln, die sich wirklich geändert haben.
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
notiz Ein Kernel darf nie lange am Stück arbeiten, sonst reagieren Maus und Bildschirm nicht mehr. Darum zerlegen wir lange Arbeit in kleine Schritte, wie beim kooperativen Multitasking.
notiz In jedem Durchlauf des Kernels macht der Auftrag genau einen Schritt, mit höchstens einer Dateioperation. Große Dateien kopieren wir in Stücken von 64 KB.
notiz Dabei gilt alles oder nichts. Zuerst lesen wir den ganzen Ordner ein und prüfen bei jedem Eintrag die Rechte. Ist nur einer nicht erlaubt, passiert gar nichts.
notiz Einen Ordner in sich selbst zu kopieren lehnen wir ab, sonst würde die Kopie endlos weiterkopiert. Beim Löschen gehen wir von innen nach außen, erst die Dateien, dann die Ordner.
notiz Bricht man beim Kopieren ab, räumen wir genau das wieder weg, was schon angelegt war. Beim Löschen bleibt Gelöschtes gelöscht, und die Meldung sagt, wie viele Einträge es waren.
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
notiz Jeder Zugriff muss durch dieselbe Prüfung, egal ob er aus dem Terminal oder aus der Oberfläche kommt. In der Vorlesung heißt diese eine Stelle Referenzmonitor.
notiz Umbenennen und Löschen brauchen Schreibrecht am Ordner und, strenger als Unix, auch am Eintrag selbst. root und Administratoren mit sudo dürfen immer.
notiz Manches ist aber auch für root tabu: die Wurzel, jeder Home-Ordner und der Systemordner mit den Nutzerdaten. Ordner löscht die App nur, wenn sie leer sind.
notiz Ein neuer Name darf nicht leer sein und keine Zeichen wie Schrägstrich oder Doppelpunkt enthalten. Ein vorhandener Name wird nie überschrieben.
notiz Vor dem Ausführen prüft die App alles ein zweites Mal. So gilt die Prüfung zum Zeitpunkt der Nutzung, auch wenn jemand die Datei inzwischen im Terminal geändert hat.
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
notiz Die Shell ist ein Interpreter für eine Kommandosprache. Ein Skript bündelt Befehle zu einem Ablauf, der ohne Eingriff durchläuft, wie früher die Stapelverarbeitung.
notiz Ein Skript ist bei uns kein eigener Prozess. Es führt pro Durchlauf des Kernels eine Zeile aus. Startet eine Zeile längere Arbeit wie sleep, wartet das Skript darauf.
notiz Vor dem Start ordnet sh jedem if sein else und fi und jedem for sein done zu. Danach zeigt ein Zähler immer auf die nächste Zeile, wie ein Befehlszähler.
notiz Meldet eine Zeile einen Fehler, bricht das Skript ab und nennt die Zeilennummer, ähnlich wie set -e in der Bash. Mit Escape lässt es sich jederzeit abbrechen.
notiz Für root und alle Nutzer mit Systemrechten wird autostart.sh übersprungen. Sonst könnte jemand einem Administrator Befehle unterschieben.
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
notiz Authentifizierung klärt, wer jemand ist, Autorisierung, was er darf. Passwörter liegen bei uns nie im Klartext, sondern als Hash mit Salt.
notiz Der Salt macht gleiche Passwörter verschieden. SHA-256 aus .NET geht im COSMOS-Kernel nicht, deshalb nutzen wir einen eigenen Hash. Der ist nicht kryptografisch sicher.
notiz Rechte hängen an Gruppen. admin hat alle fünf Systemrechte, etwa Nutzer verwalten und Herunterfahren, users hat keine. Beide Gruppen lassen sich nicht löschen.
notiz Jeder Befehl nennt das Recht, das er braucht, und die Shell prüft es vorher. Außer bei root gilt ein Recht nur mit sudo, und sudo fragt jedes Mal nach dem Passwort.
notiz Wer sich selbst anlegt, landet immer in der Gruppe users. Nach drei falschen Passwörtern sperrt die Anmeldung für fünf Sekunden.
text Mehrere Nutzer mit Passwort als Hash mit Salt. Rechte hängen an Gruppen, Administratoren brauchen wie unter Linux sudo.
text Am Anmeldebildschirm wählt man seinen Nutzer per Klick auf das Bild oder legt sich selbst an.
befehl clear
befehl whoami
befehl users
befehl groups
befehl perms

schritt Nutzer anlegen und löschen
notiz Dahinter steht das Prinzip der minimalen Rechte. Neue Nutzer bekommen nichts, und auch ein Administrator hebt seine Rechte nur für einen einzelnen Befehl an.
notiz Nutzernamen bestehen aus Kleinbuchstaben, Ziffern, Bindestrich und Unterstrich, höchstens 16 Zeichen. Denn aus dem Namen wird der Name des Home-Ordners.
notiz Diesen Ordner betritt außer dem Nutzer nur root oder ein Administrator mit sudo. root selbst lässt sich nicht löschen, und niemand kann sich selbst löschen.
notiz Beim Löschen bleibt der Ordner erhalten, wie bei userdel ohne -r unter Linux. root kann ihn danach mit rm -r entfernen. Damit gebe ich an Basti ab.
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
notiz Beim Editor geht es um die Frage, wann ein System Rechte prüft. Zwischen Prüfen und Benutzen kann sich etwas ändern, das nennt man Time of Check to Time of Use.
notiz Je näher die Prüfung am Zugriff liegt, desto kleiner ist die Lücke. Darum prüft unser Editor die Rechte beim Sichern noch einmal, genau wie der Befehl write.
notiz Eine bestehende Datei braucht Schreibrecht an sich selbst, eine neue Datei Schreibrecht am Ordner. Ohne Schreibrecht öffnet der Editor nur zum Lesen.
notiz Wie bei vi entsteht eine neue Datei erst beim ersten Sichern. Sie gehört dann dem angemeldeten Nutzer und bekommt die Standardrechte 644.
notiz Schließt man mit ungesicherten Änderungen, fragt der Editor nach: Nicht sichern, Abbrechen oder Sichern, wie unter macOS.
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
notiz Paging teilt den Speicher in gleich große Rahmen und jeden Adressraum in Seiten derselben Größe. Eine Seitentabelle je Prozess sagt, wo welche Seite liegt.
notiz Unser RAM ist simuliert: 1 MB in 256 Rahmen zu je 4 KB. Jeder Prozess bekommt beim Start eine erste Seite, mit alloc bekommt er weitere.
notiz Die Seite ist Adresse durch Seitengröße, der Rest ist der Offset. Physisch rechnet man Rahmen mal Seitengröße plus Offset.
notiz 0x1010 ist 4112, also Seite 1 mit Offset 16. 20000 liegt in Seite 4, die der Prozess nicht hat. Fehlt eine Seite in der Tabelle, ist das ein Page Fault.
notiz Das ist nicht die echte MMU der CPU, die richtet COSMOS ein. Das simulierte RAM macht die Verfahren sichtbar. Swapping gibt es nicht, ein Page Fault ist immer ein Fehler.
text Ein simuliertes RAM von 1 MB in 256 Rahmen mit Seitentabellen. Eine Adresse wird in Schritten übersetzt, eine Seite,
text die der Prozess nicht hat, löst einen Page Fault aus.
befehl clear
befehl start counter
befehl p=$!
befehl alloc $p 2
befehl translate $p 0x1010
befehl translate $p 20000

schritt Seitentabelle und Freigeben
notiz Das Betriebssystem führt Buch über freie Rahmen. Jede Seite kann in jedem freien Rahmen liegen, ein Prozess braucht also keinen zusammenhängenden Speicher.
notiz Die virtuellen Adressen sind lückenlos, die Rahmen dahinter dürfen verstreut liegen. Deshalb gibt es beim Paging keine externe Fragmentierung.
notiz Beim Freigeben wird der Rahmen wieder frei. Die Seite bleibt als nicht vorhanden in der Tabelle, sonst rutschten die Seiten dahinter nach vorn.
notiz In der Rahmenübersicht heißt eine Raute belegt und ein Punkt frei. Belegt sind auch Rahmen anderer Prozesse, denn jedes offene Fenster läuft als eigener Prozess.
notiz Beim nächsten alloc wird zuerst die Lücke gefüllt. Der Rahmen wird vorher mit Nullen gefüllt, damit nichts vom Vorgänger übrig bleibt.
text pagetable zeigt, welche Seite in welchem Rahmen liegt. free gibt eine Seite zurück, sie bleibt als nicht vorhanden
text stehen, damit sich die Adressen der anderen Seiten nicht verschieben.
befehl clear
befehl pagetable $p
befehl free $p 0
befehl pagetable $p
befehl frames

schritt Blöcke variabler Größe
notiz Neben Seiten fester Größe gibt es Blöcke variabler Größe, wie bei malloc in C. Der Verwalter führt eine Liste belegter Blöcke und eine Liste freier Lücken.
notiz Dafür gibt es einen einzigen gemeinsamen Bereich von 32 KB, also 8 Rahmen. Belegt werden sie erst beim ersten malloc und wieder frei, wenn kein Block mehr existiert.
notiz Jeder Block wird auf ein Vielfaches von 16 Byte aufgerundet und nimmt den Anfang einer Lücke. Unsere fünf Blöcke füllen die 32 KB genau aus.
notiz Beim Freigeben werden direkt benachbarte Lücken zusammengefasst. Zwischen B und D liegt aber C, also bleiben es zwei getrennte Lücken zu je 4 KB.
notiz Frei sind damit 8 KB, aber nicht am Stück. Genau das wird gleich zum Problem.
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
notiz Externe Fragmentierung heißt: Insgesamt ist genug frei, aber nicht am Stück. Ein Block muss am Stück liegen, weil er über Startadresse und Versatz angesprochen wird.
notiz Interne Fragmentierung ist dagegen der Verschnitt in einem Block, wenn auf eine feste Größe aufgerundet wird. Paging hat dank Seitentabelle nur interne.
notiz Wir rechnen externe Fragmentierung als 1 minus größte Lücke durch freien Speicher. Hier also 1 minus 4 durch 8, das sind 50 Prozent.
notiz Interne Fragmentierung gibt es hier keine, alle Größen sind Vielfache von 16 Byte. Und 8 KB sind genau zwei Seiten.
notiz Ein Beispiel: 3000 Byte werden zu 3008, also 8 Byte Verschnitt. Mit ganzen Seiten wären es 1096 Byte Verschnitt. Kleine Einheiten sparen Platz, riskieren aber externe Fragmentierung.
text 8 KB sind frei, aber in zwei Lücken zu 4 KB. Ein Block von 6 KB passt nicht, obwohl genug frei ist. Das ist
text externe Fragmentierung, malloc sagt es selbst.
befehl clear
befehl memmap
befehl malloc 6K
befehl fragstat

schritt Kompaktieren
notiz Kompaktieren beseitigt externe Fragmentierung. Die belegten Blöcke werden zusammengeschoben, bis alles Freie eine einzige Lücke bildet.
notiz Jeder Block rückt direkt hinter seinen Vorgänger. A bleibt bei 0, C rückt von 12 auf 8 KB, E von 24 auf 16 KB.
notiz Der Inhalt wird im simulierten RAM mitkopiert, es geht nichts verloren. Das kostet aber Zeit, hier werden zweimal 8 KB bewegt.
notiz Danach passt der neue Block von 6 KB direkt hinter E, und am Ende bleiben 2 KB frei.
notiz Kompaktieren geht nur, wenn sich Adressen ändern dürfen. Wir merken uns Blocknummern statt Adressen. In C hält ein Programm rohe Zeiger, die man nicht nachziehen kann.
text compact schiebt die belegten Blöcke samt Inhalt zusammen. Aus zwei kleinen Lücken wird eine große, jetzt passt
text der Block.
befehl clear
befehl compact
befehl malloc 6K
befehl f=$!
befehl memmap

schritt First, Best und Worst Fit
notiz First Fit nimmt die erste passende Lücke, Best Fit die kleinste passende und Worst Fit die größte.
notiz Best Fit hinterlässt oft winzige Reste. Worst Fit will möglichst große Reste behalten, die später noch etwas aufnehmen.
notiz Der Test füllt 32 KB, gibt drei Blöcke frei und stellt dann fünf Anfragen. Vor den Anfragen gibt es Lücken zu 2, 1, 5 und 5 KB.
notiz Best Fit legt 1 und 2 KB genau in die kleinen Lücken und behält die großen für 4 und 5 KB. Nur die 3 KB scheitern.
notiz First und Worst Fit verbrauchen die großen Lücken für kleinere Anfragen, darum scheitern die 5 KB. Aber für jede Strategie gibt es eine Folge, bei der sie schlechter abschneidet.
text fragtest lässt alle drei Strategien dieselbe Folge von Anfragen abarbeiten. Hier gewinnt Best Fit, aber keine
text Strategie ist immer die beste. Danach geben wir alle Blöcke wieder frei.
befehl clear
befehl fragtest
befehl mfree $a
befehl mfree $c
befehl mfree $e
befehl mfree $f

schritt Speicherschutz
notiz Speicherschutz heißt: Ein Prozess greift nur auf seine eigenen Seiten zu, und nur so, wie deren Rechte es erlauben. In echter Hardware prüft das die MMU bei jedem Zugriff.
notiz Jede Seite hat drei Rechte: lesen, schreiben und ausführen. Jeder Zugriff wird zuerst übersetzt, dabei prüfen wir erst die Zuordnung und dann die Rechte.
notiz A schreibt 42 an Adresse 7, B liest an derselben Adresse 0. Jeder landet in seinem eigenen Rahmen, und jeder neue Rahmen wird mit Nullen gefüllt.
notiz Drei Zugriffe werden abgelehnt: ein Page Fault von B, A schreibt auf seine schreibgeschützte Seite, und B schreibt in gemeinsamen Speicher, den er nur lesen darf.
notiz Jeder Verstoß kommt ins Protokoll und als Mitteilung auf den Bildschirm. Beendet wird nur der betroffene Prozess, das System läuft weiter.
text Jede Seite hat Rechte wie bei Unix. Jeder Zugriff wird vorher geprüft: fremder Speicher und Schreiben auf eine
text schreibgeschützte Seite werden abgelehnt, der Prozess endet.
befehl clear
befehl memdemo

schritt Protokoll der Verstöße
notiz Im Protokoll stehen die drei Verstöße von eben, mit Prozess und Seite. Der Page Fault von translate fehlt, denn translate schaut nur nach und greift nicht zu.
notiz Gemeinsamer Speicher ist die schnellste Form der Interprozesskommunikation. Nichts wird kopiert, dafür müssen sich die Prozesse selbst abstimmen, etwa mit Sperren.
notiz A hat seine Seite 0 bei B als Seite 1 eingeblendet. Dasselbe Byte heißt bei A Adresse 7 und bei B Adresse 4103. Schreibt A 43, liest B sofort 43.
notiz Jeder Eintrag hat eigene Rechte. Derselbe Rahmen ist für A beschreibbar und für B nur lesbar, deshalb wurde der Schreibversuch von B abgelehnt.
notiz Gibt der Besitzer eine geteilte Seite frei, geht der Rahmen an den anderen Prozess über. Frei wird er erst, wenn ihn kein Prozess mehr eingeblendet hat.
text memlog listet jeden abgelehnten Zugriff. Gemeinsamer Speicher heißt: zwei Seitentabellen zeigen auf denselben
text Rahmen, jede mit eigenen Rechten.
befehl clear
befehl memlog

schritt Automatische Prüfung
notiz Continuous Integration heißt: Jede Änderung wird automatisch gebaut und getestet, bevor sie in den gemeinsamen Stand kommt. Fehler fallen so schon im Pull Request auf.
notiz Bei uns läuft das bei jedem Pull Request und jedem Push auf development, auf einem eigenen Runner mit Linux.
notiz Der erste Teil ist unser Selbsttest. Er fährt das System ohne VM mit einer leeren Platte hoch, spielt eine Sitzung durch und bricht beim ersten Fehler ab.
notiz Das geht, weil nur zwei Dateien COSMOS kennen. Alles andere ist normales C#, für die Hardware setzt der Selbsttest Attrappen ein, wie bei einer Abstraktionsschicht.
notiz Der zweite Teil ist der echte Bau mit COSMOS. Gestartet wird dabei nicht, ob die Hardware mitspielt, zeigt nur der Test in der VM. Damit gebe ich an Finn ab.
text Jeder Pull Request bekommt automatisch einen grünen oder roten Haken: der Selbsttest ohne VM und der echte
text COSMOS-Bau. Rot heißt: nicht mergen.
befehl clear
befehl kill $p

# ==== Teil Finn: Treiber, serielle Schnittstelle, Systemaufrufe, Mitteilungen, Schlange ====
sprecher Finn

schritt Treiber und Ports
notiz Ein Treiber versteckt ein Gerät hinter einer festen Schnittstelle. Der Rest des Systems kennt nur diese Schnittstelle, nicht die Hardware dahinter.
notiz Ältere Geräte erreicht man auf x86 über einen eigenen Adressraum mit 65536 Ports. Mit in liest man einen Port, mit out schreibt man hinein.
notiz Jeder Treiber kann starten, stoppen und regelmäßig nachsehen, ob es etwas Neues gibt. Scheitert der Start, bleibt er gestoppt, das Netz läuft also nur mit Netzwerkkarte.
notiz Für einen Ton stellt beep den Timer-Chip auf eine Frequenz. Der zählt mit gut 1,19 Megahertz, geteilt durch 2711 ergibt das 440 Hertz, den Kammerton A.
notiz Die Dauer des Tons zählt der Timer mit, der Kernel wartet dabei nie. Ports lesen und schreiben darf nicht jeder, dafür braucht man ein eigenes Recht, beep dagegen darf jeder.
text Treiber sprechen über Ports direkt mit der Hardware: COM1 für die serielle Schnittstelle, der PC-Speaker für Töne.
text drivers zeigt alle mit Status, inb liest einen Port, beep spielt einen Ton.
befehl clear
befehl drivers
befehl inb 0x61
befehl beep 440 300

schritt Serielle Schnittstelle
notiz Eine serielle Schnittstelle überträgt Bit für Bit über eine Leitung. Der Baustein dafür heißt UART, bei COM1 liegen seine Register ab Port 0x3F8.
notiz Wir senden mit 115200 Baud, 8 Datenbits, keine Parität und ein Stoppbit. Genau diese Werte nutzt auch COSMOS selbst auf demselben Anschluss.
notiz Eine Nachricht ist eine Textzeile mit Prüfsumme am Ende, dem XOR aller Bytes. Eine falsche wird verworfen, eine fehlende ist erlaubt, damit telnet und PuTTY gehen.
notiz Empfangen wird ohne Interrupts: Der Treiber holt in jeder Runde neue Bytes in einen Ringpuffer. receive zeigt die ungelesenen Nachrichten, chat zeigt jede sofort.
notiz Über denselben Anschluss meldet auch unser Autopilot jeden Schritt an die Werkstatt. Daher kommen die Stichpunkte für diesen Vortrag.
text send schickt eine Nachricht mit Prüfsumme über COM1. In QEMU kommt sie auf dem Rechner an, receive und chat
text lesen in die andere Richtung.
befehl clear
befehl send Hallo vom Vortrag

schritt Systemaufrufe
notiz Ein Systemaufruf ist die einzige Tür von einem Programm in den Kernel. Auf echter Hardware wechselt die CPU dabei in den Kernelmode, und der Kernel prüft die Anfrage.
notiz VibanOS hat zwölf Systemaufrufe, von write bis close. Zurück kommt immer ein Code: 0 heißt Erfolg, 1 unbekannte Nummer, 2 nicht erlaubt, 3 fehlgeschlagen.
notiz cat prüft zum Beispiel erst die Leserechte, dann öffnet es die Datei, liest sie und schließt sie wieder. Jeder dieser Schritte ist ein eigener Systemaufruf.
notiz Dateideskriptoren beginnen bei 3, weil 0 bis 2 unter Unix für Eingabe, Ausgabe und Fehler stehen. Ein freier Deskriptor wird wiederverwendet, immer die kleinste Zahl.
notiz Ein echter Wechsel in den Kernel ist das bei uns nicht, denn COSMOS läuft komplett im Kernelmode. Den Modus bildet VibanOS nach.
text Befehle wie echo und cat gehen über Systemaufrufe statt direkt an den Kernel. strace zeigt jeden Aufruf mit
text Argumenten und Ergebnis.
befehl clear
befehl strace on
befehl echo Hallo
befehl strace off

schritt Mitteilungen
notiz Mitteilungen sind ein Kanal vom System zum Nutzer. Wer etwas meldet, muss nicht wissen, wie es gezeichnet wird.
notiz Erzeuger und Anzeige sind getrennt und nur über eine Liste verbunden. Darin stehen Titel, Text, Uhrzeit und Empfänger.
notiz Eine Mitteilung bleibt fünf Sekunden stehen, höchstens drei sind gleichzeitig zu sehen. Die Zentrale behält die letzten 20.
notiz Das System meldet sich auf demselben Weg, und das sehen alle Nutzer: wenn ein Prozess endet, bei einer Speicherschutzverletzung oder wenn die Platte fast voll ist.
notiz Eine Sperre für die Liste brauchen wir nicht. Es hat immer nur der Kernel oder genau ein Prozess die CPU, also kommt sich niemand in die Quere.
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
notiz Eine systemweite Suche ist ein Index über Programme, Dateien und Befehle. Statt sich durch Ordner und Menüs zu klicken, tippt man einfach den Anfang eines Namens.
notiz Beim Öffnen liest die Suche den Home-Ordner ein, aber nur, was der Nutzer auch lesen darf.
notiz Ganz vorn steht eine Rechnung, dann folgen Apps, Befehle und Dateien. Es gibt höchstens acht Treffer.
notiz Der Rechner kennt Punkt vor Strich, Klammern und Kommazahlen. Er rechnet mit Brüchen, deshalb ist 0,1 plus 0,2 bei uns genau 0,3.
notiz Befehle startet die Suche erst, wenn sie ganz getippt sind. Sonst würde schon shu mit Eingabe den Rechner ausschalten.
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
notiz Ein Spiel ist bei uns ein ganz normaler Prozess. Er bekommt die CPU vom Scheduler, macht einen kleinen Schritt und gibt sie wieder ab.
notiz Ist gerade kein Zug fällig, gibt das Spiel die CPU sofort ab, gewartet wird nie. Je mehr die Schlange frisst, desto schneller wird sie.
notiz In der Pause blockiert sich der Prozess und kostet keine CPU. Liegt das Fenster nicht mehr vorn, pausiert das Spiel von selbst.
notiz Gefressen werden Speicherseiten. Die Wand heißt Speicherschutzverletzung, der eigene Körper Stapelüberlauf.
notiz Die besten fünf Ergebnisse merkt sich das Spiel für jeden Nutzer einzeln. Damit gebe ich an Vicken ab.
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
notiz Der Scheduler wählt aus den bereiten Prozessen den nächsten aus. FCFS und SJF lassen ihn laufen, bis er blockiert oder fertig ist.
notiz Round Robin wechselt nach einer festen Zeitscheibe, Prioritäten nehmen den wichtigsten. Die Strategie lässt sich zur Laufzeit tauschen.
notiz Mit denselben drei Aufträgen wartet FCFS im Schnitt 6 Schritte, SJF nur 2,6. Round Robin antwortet am schnellsten, braucht aber länger, bis alles fertig ist.
notiz Bei Prioritäten gibt es Alterung: Je vier Warteschritte steigt die Priorität um eins. So kommt auch ein unwichtiger Prozess irgendwann dran.
notiz Die beste Strategie für alles gibt es nicht. SJF wartet am kürzesten, muss aber die Dauer kennen, Round Robin ist fair, wechselt aber oft.
text Vier Strategien: FCFS, SJF, Round Robin mit Zeitscheibe und Prioritäten mit Alterung. schedtest lässt alle
text dieselben Aufträge abarbeiten und vergleicht die Zeiten.
befehl clear
befehl sched
befehl schedtest

schritt Kommunikation zwischen Prozessen
notiz Neben gemeinsamem Speicher sind Nachrichten der zweite Weg, auf dem Prozesse miteinander reden.
notiz Asynchron legt der Sender die Nachricht ab und läuft sofort weiter. Synchron wartet er, bis der Empfänger sie abgeholt hat.
notiz Jeder Prozess hat ein Postfach, eine Warteschlange mit höchstens acht Nachrichten. Ist es voll oder fehlt der Empfänger, schlägt das Senden fehl.
notiz Wer auf Post wartet, ist blockiert, bis eine Nachricht ihn weckt.
notiz Endet ein Empfänger, wird sein Postfach geschlossen. Wartende Sender werden geweckt und erfahren, dass nichts abgeholt wurde.
text Prozesse schicken sich Nachrichten in Postfächer, asynchron oder synchron mit Warten auf die Antwort. ipcdemo
text zeigt Ping, Pong und einen Logger.
befehl clear
befehl ipcdemo async
warte 2

schritt Rechte der Systemaufrufe
notiz Die CPU kennt Privilegstufen. Im Usermode sind etwa Portzugriffe und das Ausschalten gesperrt, so kann ein fehlerhaftes Programm nicht das ganze System stören.
notiz Bei uns sind vier Aufrufe nur für den Kernel: shutdown, reboot, inb und outb. Alle anderen, etwa write oder open, darf auch ein normaler Prozess.
notiz COSMOS führt alles im Kernelmode aus, deshalb bilden wir den Modus nach. Neue Prozesse starten im Usermode, die Shell läuft im Kernelmode.
notiz Fehlt der Kernelmode, läuft der Aufruf nicht. Es kommt Fehlercode 2, nicht erlaubt, und das Protokoll hält die Ablehnung fest, auch ohne strace.
notiz Dazu kommt eine zweite Schranke für Nutzer: Für die Portbefehle braucht man ein eigenes Recht. root hat es immer, admin nur mit sudo.
text Manche Systemaufrufe gehen nur im Kernelmode. Ein Prozess im Usermode wird abgelehnt, mit Fehlercode und
text Eintrag im Protokoll.
befehl clear
befehl syscalls

schritt Sperre und Hintergrund
notiz Eine Sperre trennt Sitzung und Eingabe. Alle Prozesse laufen weiter, nur geht jede Eingabe an den Sperrbildschirm, bis das richtige Passwort kommt.
notiz Sperren kann man über das Systemmenü oder mit F8. Nach fünf Minuten ohne Eingabe sperrt auch der Bildschirmschoner, die Zeit stellt man selbst ein.
notiz Gespeichert wird nie das Passwort, nur ein Hash mit Salt. Nach drei falschen Versuchen muss man fünf Sekunden warten.
notiz Zur Wahl stehen drei Hintergründe: Abendrot, Nordlicht und Tiefsee. Jeder Nutzer speichert seine Wahl selbst, zusammen mit Akzentfarbe und Tastatur.
notiz Mitteilungen, die während der Sperre kommen, stehen danach in der Zentrale. Damit kommen wir alle gemeinsam zum Schluss.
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
notiz Danke fürs Zuschauen. Die Doku zu jedem Teil steht online unter vibanos.cxdex.de.
notiz Hinter jeder Zeile der Prozesstabelle steht ein Prozesskontrollblock mit Zustand, Priorität, Besitzer, Statistik und Postfach.
notiz Auch ein Fenster ist ein Prozess. Schließt man es, beendet der Schreibtisch seinen Prozess, und mehr als 64 Prozesse gibt es nie zugleich.
notiz Wer von selbst endet, bleibt wie ein Zombie in der Liste, bis kill ihn wegräumt. Speicher und Sperren sind dann schon frei.
notiz Jetzt gern Fragen, jeder von uns beantwortet die zu seinem Teil.
text Danke fürs Zuschauen. Die Doku zu jedem Teil steht unter vibanos.cxdex.de. Fragen?
befehl clear
befehl ps
";
    }
}
