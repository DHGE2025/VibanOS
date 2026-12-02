using System;
using System.Collections.Generic;
using VibanOS.Cli.Commands;
using VibanOS.Core;
using VibanOS.Graphics;
using T = VibanOS.Design.Tokens;

namespace VibanOS.Gui
{
    /// <summary>Ein Schritt der Vorführung: Überschrift, Erklärung und was der Autopilot dabei tut.</summary>
    public class Slide
    {
        public string Title = "", Text = "";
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
        /// Ziele: dock App, titel App, schliessen App, minimieren App, zoomen App, ecke App (unten rechts, zum Größerziehen),
        /// knopf App Name, rand links|rechts|oben|unten, mitte.
        /// null mit error, wenn eine Zeile nicht passt.
        /// </summary>
        public static Autopilot Parse(string text, out string error)
        {
            error = null;
            Autopilot pilot = new Autopilot();
            Slide slide = null;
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
                    pilot.Slides.Add(slide);
                    continue;
                }
                if (slide == null) { error = where + "Zuerst kommt 'schritt <Überschrift>'."; return null; }
                if (word == "text")
                {
                    slide.Text = slide.Text == "" ? rest : slide.Text + " " + rest;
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
                        problem = "Unbekannte Taste '" + rest + "'. Bekannt: enter, escape, tab, leertaste, links, rechts, hoch, runter, entf.";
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
            if (t.Length == 1 && t[0] == "mitte") return null;
            if (t.Length == 2 && t[0] == "rand")
                return t[1] == "links" || t[1] == "rechts" || t[1] == "oben" || t[1] == "unten" ? null : "Rand ist links, rechts, oben oder unten.";
            bool app = t.Length == 2 && (t[0] == "dock" || t[0] == "titel" || t[0] == "schliessen" || t[0] == "minimieren" || t[0] == "zoomen" || t[0] == "ecke");
            if (app || (t.Length == 3 && t[0] == "knopf"))
                return Icons.Named(t[1]) >= 0 ? null : "Unbekannte App '" + t[1] + "'.";
            return "Unbekanntes Ziel '" + string.Join(" ", t) + "'. Ziele: dock, titel, schliessen, minimieren, zoomen, ecke, knopf, rand, mitte.";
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

        // ---- Der eingebaute Ablauf ----

        /// <summary>
        /// Die Vorführung für die Präsentation, etwa 10 Minuten. Sie setzt eine eingerichtete Platte voraus und läuft als
        /// root am besten (Rechte, Prozesse anderer). 'vorfuehrung 22' beginnt bei Schritt 22 (den Philosophen).
        /// </summary>
        public const string Show =
@"# Vorführung von VibanOS (VIB-40). Start mit 'vorfuehrung', Leertaste: weiter, Escape: Ende.
# Eine Datei vorfuehrung.txt im aktuellen Ordner geht vor. Aufbau steht in docs/vorfuehrung.md.

schritt Willkommen bei VibanOS
text Ein eigenes Betriebssystem in C#, gebaut auf COSMOS 3.0 und übersetzt mit NativeAOT. Es startet in QEMU über den
text Bootloader Limine. Diese Vorführung bedient es selbst, mit der Leertaste geht es weiter.

schritt Oberfläche
text Fenster, Dock und Animationen zeichnet VibanOS selbst, im Stil von macOS. Neu gezeichnet wird nur, was sich ändert.
text Ein Fenster am Bildschirmrand dockt an und füllt die Hälfte.
klick dock aktivitaet
warte 0.6
ziehe titel aktivitaet nach rand rechts
warte 0.4
ziehe titel terminal nach rand links
warte 0.4

schritt Fenstergröße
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

schritt Shell und Pipes
text Jeder Befehl ist eine eigene Klasse. Pipes und Umleitungen verbinden sie wie unter Linux.
befehl clear
befehl help | wc
befehl help | grep Speicher

schritt Dateisystem und Rechte
text Die Festplatte ist FAT. FAT kennt keine Rechte, deshalb führt VibanOS sie in einer eigenen Datei und prüft jeden
text Zugriff an einer Stelle, im Terminal wie in der App Dateien.
befehl clear
befehl write notiz.txt Hallo aus VibanOS
befehl chmod 600 notiz.txt
befehl ls -l
klick dock dateien
warte 2
klick schliessen dateien

schritt Ordner kopieren und löschen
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
text Die App Dateien benennt um und löscht, mit denselben Prüfungen wie mv und rm im Terminal. Vor dem Löschen
text fragt sie nach, denn einen Papierkorb gibt es nicht.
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

schritt Texteditor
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

schritt Skripte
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
text Mehrere Nutzer mit Passwort als Hash mit Salt. Rechte hängen an Gruppen, Administratoren brauchen wie unter Linux sudo.
text Am Anmeldebildschirm wählt man seinen Nutzer per Klick auf das Bild oder legt sich selbst an.
befehl clear
befehl whoami
befehl users
befehl groups
befehl perms

schritt Nutzer anlegen und löschen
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

schritt Prozesse mit eigenem Stack
text Jeder Prozess läuft in einem eigenen Kontext mit eigenem Stack und eigenen Registern. Der Scheduler wählt reihum,
text die Aktivitätsanzeige rechts zählt mit.
befehl clear
befehl start counter
befehl zaehler=$!
befehl start clock
befehl uhr=$!
befehl ps

schritt Kontextwechsel
text Ein Prozess, der die CPU abgibt, bleibt mitten in seinem Programm stehen. context zeigt seinen Stack und die
text gesicherten Register.
befehl clear
befehl context $zaehler

schritt Speicher
text Ein simuliertes RAM von 1 MB in 256 Rahmen mit Seitentabellen. Eine Adresse wird in Schritten übersetzt, eine Seite,
text die der Prozess nicht hat, löst einen Page Fault aus.
befehl clear
befehl alloc $zaehler 2
befehl translate $zaehler 0x1010
befehl translate $zaehler 20000

schritt Seitentabelle und Freigeben
text pagetable zeigt, welche Seite in welchem Rahmen liegt. free gibt eine Seite zurück, sie bleibt als nicht vorhanden
text stehen, damit sich die Adressen der anderen Seiten nicht verschieben.
befehl clear
befehl pagetable $zaehler
befehl free $zaehler 0
befehl pagetable $zaehler
befehl frames

schritt Blöcke variabler Größe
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
text 8 KB sind frei, aber in zwei Lücken zu 4 KB. Ein Block von 6 KB passt nicht, obwohl genug frei ist. Das ist
text externe Fragmentierung, malloc sagt es selbst.
befehl clear
befehl memmap
befehl malloc 6K
befehl fragstat

schritt Kompaktieren
text compact schiebt die belegten Blöcke samt Inhalt zusammen. Aus zwei kleinen Lücken wird eine große, jetzt passt
text der Block.
befehl clear
befehl compact
befehl malloc 6K
befehl f=$!
befehl memmap

schritt First, Best und Worst Fit
text fragtest lässt alle drei Strategien dieselbe Folge von Anfragen abarbeiten. Hier gewinnt Best Fit, aber keine
text Strategie ist immer die beste. Danach geben wir alle Blöcke wieder frei.
befehl clear
befehl fragtest
befehl mfree $a
befehl mfree $c
befehl mfree $e
befehl mfree $f

schritt Speicherschutz
text Jede Seite hat Rechte wie bei Unix. Jeder Zugriff wird vorher geprüft: fremder Speicher und Schreiben auf eine
text schreibgeschützte Seite werden abgelehnt, der Prozess endet.
befehl clear
befehl memdemo

schritt Protokoll der Verstöße
text memlog listet jeden abgelehnten Zugriff. Gemeinsamer Speicher heißt: zwei Seitentabellen zeigen auf denselben
text Rahmen, jede mit eigenen Rechten.
befehl clear
befehl memlog

schritt Die speisenden Philosophen
text Fünf Philosophen, fünf Gabeln. Jeder Philosoph ist ein Prozess, jede Gabel ein Betriebsmittel. Essen darf nur,
text wer beide Gabeln neben sich hat. Grün isst, gelb wartet, grau denkt.
klick dock philosophen
warte 3

schritt Deadlock
text Jetzt greifen alle zugleich zu ihrer linken Gabel. Jeder hält eine und wartet auf die seines Nachbarn. VibanOS
text findet den Zyklus im Wartet-auf-Graphen.
klick knopf philosophen deadlock
warte 3

schritt Auflösen
text VibanOS beendet einen Prozess aus dem Zyklus und gibt seine Gabeln frei. Die anderen essen weiter.
klick knopf philosophen aufloesen
warte 3

schritt Banker-Algorithmus
text Mit dem Banker-Algorithmus gibt es eine Gabel nur, wenn danach noch jeder fertig werden kann. Der Deadlock entsteht
text gar nicht erst, einer wartet etwas länger.
klick knopf philosophen banker
warte 0.6
klick knopf philosophen deadlock
warte 4

schritt Interrupts und Zeit
text Der Timer-Interrupt kommt alle 10 ms. Er ist die Uhr für sleep, uptime und das Warten der Philosophen.
klick minimieren philosophen
befehl clear
befehl interrupts
befehl sleep 1
befehl uptime

schritt Netzwerk
text Die Netzwerkkarte und das Protokoll bis ICMP bringt COSMOS mit. VibanOS hat eine feste Adresse und fragt QEMU mit ping.
befehl clear
befehl ifconfig
befehl ping 10.0.2.2

schritt Automatische Prüfung
text Jeder Pull Request bekommt automatisch einen grünen oder roten Haken: der Selbsttest ohne VM und der echte
text COSMOS-Bau. Rot heißt: nicht mergen.

schritt Danke
text Danke fürs Zuschauen. Die Doku zu jedem Teil steht unter vibanos.cxdex.de. Fragen?
befehl clear
befehl kill $zaehler
befehl kill $uhr
befehl banker off
befehl ps
";
    }
}
