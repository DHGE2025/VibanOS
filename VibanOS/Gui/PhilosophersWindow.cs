using System;
using System.Collections.Generic;
using VibanOS.Core;
using VibanOS.Graphics;
using VibanOS.Processes;
using VibanOS.Sync;
using T = VibanOS.Design.Tokens;

namespace VibanOS.Gui
{
    /// <summary>
    /// Die App Philosophen (VIB-41): fünf Philosophen an einem Tisch, jeder ein eigener Prozess, die Gabeln Betriebsmittel
    /// aus OS.Locks. Man sieht, wer denkt, wer wartet und wer isst, und welche Gabel wo liegt. Unten lässt sich ein Deadlock
    /// erzwingen und auflösen und der Banker-Algorithmus einschalten. Die Logik steht in Sync/Philosophers.cs.
    /// </summary>
    public class PhilosophersWindow : Window
    {
        private const int StartWidth = 720, StartHeight = 480;

        /// <summary>Namen der Knöpfe für Target und die Vorführung.</summary>
        public const string DeadlockButton = "deadlock", ResolveButton = "aufloesen", BankerToggle = "banker";
        private const string DeadlockLabel = "Deadlock erzwingen", ResolveLabel = "Auflösen", BankerLabel = "Banker-Algorithmus";

        // Winkel in Grad: Platz 0 oben, dann im Uhrzeigersinn je ein Fünftel. Eine Gabel liegt zwischen zwei Plätzen, eine
        // gehaltene neben dem Teller ihres Philosophen.
        private const int Step = 360 / DiningTable.Seats, HeldOffset = 14;

        private readonly DiningTable table = new DiningTable();
        private List<WaitEdge> cycle = new List<WaitEdge>();
        private long signature = long.MinValue;
        private long now;

        // Je Gabel: von welchem Winkel sie kommt, wohin sie wandert und seit wann.
        private readonly int[] fromAngle = new int[DiningTable.Seats], toAngle = new int[DiningTable.Seats];
        private readonly long[] movedAt = new long[DiningTable.Seats];
        private bool placed;

        // Maße des Tischs aus dem letzten Layout: Mitte, halbe Breite und Höhe.
        private int cx, cy, halfW, halfH;

        public PhilosophersWindow()
        {
            Title = "Philosophen";
            Width = StartWidth;
            Height = StartHeight;
            table.Fill();
        }

        /// <summary>Der Tisch mit den Prozessen, für den Selbsttest.</summary>
        public DiningTable Table { get { return table; } }

        /// <summary>Der zuletzt gefundene Deadlock unter den Philosophen, leer: keiner.</summary>
        public List<WaitEdge> Cycle { get { return cycle; } }

        public override bool CanZoom { get { return true; } }
        public override int MinWidth { get { return StartWidth; } }
        public override int MinHeight { get { return StartHeight; } }

        public override void Closed() { table.Clear(); }

        public override bool Tick(long ms)
        {
            now = ms;
            long sig = Signature();
            if (sig != signature)
            {
                signature = sig;
                // Nur bei einer Änderung suchen: Die Suche geht über alle Betriebsmittel und Sperren des Systems.
                try { cycle = table.Deadlock(); }
                catch (InvalidOperationException) { cycle = new List<WaitEdge>(); }
                for (int j = 0; j < DiningTable.Seats; j++)
                {
                    int target = ForkAngle(j);
                    if (!placed) { fromAngle[j] = toAngle[j] = target; movedAt[j] = ms - T.Motion.Fork; }
                    else if (target != toAngle[j])
                    {
                        fromAngle[j] = AngleOf(j);
                        toAngle[j] = target;
                        movedAt[j] = ms;
                    }
                }
                placed = true;
                return true;
            }
            for (int j = 0; j < DiningTable.Seats; j++)
                if (ms - movedAt[j] < T.Motion.Fork) return true;
            return false;
        }

        // Fasst alles zusammen, was man am Tisch sieht. Ändert es sich, wird neu gezeichnet.
        private long Signature()
        {
            long h = (OS.Locks.Banker ? 7 : 3) * 31 + table.Round;
            for (int i = 0; i < DiningTable.Seats; i++)
            {
                int left = DiningTable.LeftFork(i), right = DiningTable.RightFork(i);
                Philosopher p = table.Seated[i];
                h = h * 31 + (table.Alive(i) ? 1 + (int)p.Phase : 0);
                h = h * 31 + (table.Holds(i, left) ? 1 : 0) + (table.Holds(i, right) ? 2 : 0) + (table.Wants(i, left) ? 4 : 0) + (table.Wants(i, right) ? 8 : 0);
                h = h * 31 + (table.Alive(i) ? p.Meals * 2 + (p.Forced ? 1 : 0) : -1);
            }
            return h;
        }

        // Wohin die Gabel gehört: zwischen die Plätze oder neben den Teller dessen, der sie hält.
        private int ForkAngle(int fork)
        {
            int seat = SeatAngle(fork), holder = table.Holder(fork);
            if (holder == fork) return seat - HeldOffset;                 // seine linke
            if (holder >= 0) return seat - Step + HeldOffset;             // die rechte seines Nachbarn davor
            return seat - Step / 2;
        }

        private static int SeatAngle(int seat) { return -90 + seat * Step; }

        // Wo die Gabel gerade ist: auf dem Weg vom alten zum neuen Winkel, bremst zum Ende hin.
        private int AngleOf(int fork)
        {
            long t = now - movedAt[fork];
            if (t >= T.Motion.Fork) return toAngle[fork];
            float e = (float)t / T.Motion.Fork;
            e = 1 - (1 - e) * (1 - e) * (1 - e);
            return fromAngle[fork] + (int)((toAngle[fork] - fromAngle[fork]) * e);
        }

        // Punkt auf dem Rand des Tischs, um by nach außen (negativ: nach innen) verschoben. Der Tisch ist ein Oval aus einem
        // Rechteck mit Halbkreisen an den Enden. Grad zählen hier als Anteil am Umfang, nicht als Winkel, damit die Plätze
        // gleich weit auseinander sitzen. -90 ist oben in der Mitte. side: Der Punkt liegt am runden Ende, eher seitlich.
        // Ein paar Kommazahlen je Bild, nicht je Pixel.
        private void Around(int degrees, int by, out int px, out int py, out bool side)
        {
            double r = halfH, half = halfW - halfH, arc = Math.PI * r;
            double d = ((degrees + 90) % 360 + 360) % 360 * (4 * half + 2 * arc) / 360;
            double x, y, nx = 0, ny;
            if (d < half) { x = d; y = -r; ny = -1; }                                   // oben, rechte Hälfte
            else if ((d -= half) < arc) { nx = Math.Sin(d / r); ny = -Math.Cos(d / r); x = half + r * nx; y = r * ny; }
            else if ((d -= arc) < 2 * half) { x = half - d; y = r; ny = 1; }           // unten
            else if ((d -= 2 * half) < arc) { nx = -Math.Sin(d / r); ny = Math.Cos(d / r); x = -half + r * nx; y = r * ny; }
            else { x = d - arc - half; y = -r; ny = -1; }                               // oben, linke Hälfte
            px = cx + (int)Math.Round(x + by * nx);
            py = cy + (int)Math.Round(y + by * ny);
            side = Math.Abs(nx) > Math.Abs(ny);
        }

        private void Around(int degrees, int by, out int px, out int py)
        {
            bool side;
            Around(degrees, by, out px, out py, out side);
        }

        // ---- Aufteilung des Fensters ----

        private int BarHeight { get { return T.Size.Field + 2 * T.Space.M; } }
        private int StatusHeight { get { return 2 * Fonts.Body.LineHeight + T.Space.M; } }
        private static int LabelHeight { get { return Fonts.Strong.LineHeight + Fonts.Body.LineHeight; } }

        // Tisch in der Fläche über Status und Leiste. Oben sitzt einer mit seinem Namen darüber, unten zwei mit den Namen
        // daneben, seitlich bleibt Platz für die Namen.
        private void Layout(int x, int y, int w, int h)
        {
            int area = h - BarHeight - StatusHeight;
            int above = T.Size.Seat + T.Space.S + LabelHeight + T.Space.S, below = T.Size.Seat + T.Space.S;
            halfH = (area - 2 * T.Space.L - above - below) / 2;
            if (halfH < T.Size.Plate) halfH = T.Size.Plate;
            halfW = Math.Min(halfH * 5 / 2, w / 2 - T.Size.Seat - T.Space.S - LabelWidth - T.Space.L);
            if (halfW < halfH) halfW = halfH;
            cx = x + w / 2;
            cy = y + T.Space.L + above + halfH;
        }

        // Platz für eine Beschriftung neben den seitlichen Plätzen.
        private static int LabelWidth { get { return Fonts.Body.Measure("wartet auf Gabel 5"); } }

        // Knöpfe der Leiste unten in Bildschirmkoordinaten.
        private bool Rect(string name, out int bx, out int by, out int bw, out int bh)
        {
            int top = Y + Height - BarHeight + T.Space.M;
            bh = T.Size.Field;
            by = top;
            int left = X + T.Space.L;
            int deadlockW = Fonts.Body.Measure(DeadlockLabel) + 2 * T.Space.M;
            if (name == DeadlockButton) { bx = left; bw = deadlockW; return true; }
            if (name == ResolveButton) { bx = left + deadlockW + T.Space.S; bw = Fonts.Body.Measure(ResolveLabel) + 2 * T.Space.M; return true; }
            if (name == BankerToggle)
            {
                bw = T.Size.ToggleWidth;
                bh = T.Size.ToggleHeight;
                bx = X + Width - T.Space.L - bw;
                by = top + (T.Size.Field - bh) / 2;
                return true;
            }
            bx = bw = 0;
            return false;
        }

        public override bool Target(string name, out int x, out int y)
        {
            int bx, by, bw, bh;
            bool known = Rect(name, out bx, out by, out bw, out bh);
            x = bx + bw / 2;
            y = by + bh / 2;
            return known;
        }

        private bool Hits(string name, int px, int py)
        {
            int bx, by, bw, bh;
            return Rect(name, out bx, out by, out bw, out bh) && px >= bx && py >= by && px < bx + bw && py < by + bh;
        }

        public override void OnClick(int px, int py)
        {
            if (Hits(DeadlockButton, px, py)) table.ForceDeadlock();
            else if (Hits(ResolveButton, px, py) && cycle.Count > 0) table.Resolve();
            else if (Hits(BankerToggle, px, py)) OS.Locks.Banker = !OS.Locks.Banker;
            else return;
            signature = long.MinValue; // gleich neu suchen und zeichnen
            OS.Changed = true;
        }

        // ---- Zeichnen ----

        protected override void DrawContent(Surface s, int x, int y, int w, int h)
        {
            Layout(x, y, w, h);
            DrawLegend(s, x + T.Space.L, y + T.Space.L);

            s.FillRoundRect(cx - halfW, cy - halfH, 2 * halfW, 2 * halfH, halfH, T.Color.Raised);
            s.StrokeRoundRect(cx - halfW, cy - halfH, 2 * halfW, 2 * halfH, halfH, T.Color.Border);
            int ring = -(T.Size.Plate / 2 + T.Space.S); // Teller und Gabeln liegen so weit innen
            int px, py;
            for (int i = 0; i < DiningTable.Seats; i++)
            {
                Around(SeatAngle(i), ring, out px, out py);
                s.FillCircle(px, py, T.Size.Plate, T.Color.TitleBar);
                s.StrokeRoundRect(px - T.Size.Plate / 2, py - T.Size.Plate / 2, T.Size.Plate, T.Size.Plate, T.Size.Plate / 2, T.Color.Border);
            }
            for (int j = 0; j < DiningTable.Seats; j++)
            {
                bool side;
                Around(AngleOf(j), ring, out px, out py, out side);
                int holder = table.Holder(j);
                uint color = holder < 0 ? T.Color.TextSecondary : InCycle(holder) ? T.Color.Danger : T.Color.TextPrimary;
                // Die Gabel zeigt zur Tischmitte: an den runden Enden quer, sonst längs.
                int fw = side ? T.Size.Fork : T.Space.XS, fh = side ? T.Space.XS : T.Size.Fork;
                s.FillRoundRect(px - fw / 2, py - fh / 2, fw, fh, T.Space.XS / 2, color);
            }
            DrawCenter(s);
            for (int i = 0; i < DiningTable.Seats; i++) DrawSeat(s, i, x, w);
            DrawStatus(s, x, y + h - BarHeight - StatusHeight, w);
            DrawBar(s, x, y + h - BarHeight, w);
        }

        private bool InCycle(int seat)
        {
            if (!table.Alive(seat)) return false;
            for (int i = 0; i < cycle.Count; i++)
                if (cycle[i].Pid == table.Seated[seat].Id) return true;
            return false;
        }

        // Farbe eines Platzes: grau denkt, gelb wartet, grün isst, rot im Deadlock.
        private uint SeatColor(int seat)
        {
            if (!table.Alive(seat)) return T.Color.ControlInactive;
            if (InCycle(seat)) return T.Color.Danger;
            Phase phase = table.Seated[seat].Phase;
            return phase == Phase.Eating ? T.Color.Success : phase == Phase.Hungry ? T.Color.Warning : T.Color.Track;
        }

        private string SeatText(int seat)
        {
            if (!table.Alive(seat)) return "beendet";
            Phase phase = table.Seated[seat].Phase;
            if (phase == Phase.Eating) return "isst";
            if (phase == Phase.Thinking) return "denkt";
            int refused = table.RefusedFork(seat);
            if (refused >= 0) return "Banker: wartet";
            int left = DiningTable.LeftFork(seat), right = DiningTable.RightFork(seat);
            if (table.Wants(seat, right)) return "wartet auf Gabel " + (right + 1);
            if (table.Wants(seat, left)) return "wartet auf Gabel " + (left + 1);
            return "hungrig";
        }

        private void DrawSeat(Surface s, int seat, int x, int w)
        {
            int angle = SeatAngle(seat), px, py, size = T.Size.Seat;
            Around(angle, size / 2 + T.Space.S, out px, out py);
            bool alive = table.Alive(seat);
            s.FillCircle(px, py, size, SeatColor(seat));
            s.FillCircle(px, py, size - T.Space.S, T.Color.TitleBar);
            string name = DiningTable.Names[seat];
            s.DrawTextCentered(Fonts.Display, name.Substring(0, 1), px, py - Fonts.Display.LineHeight / 2, alive ? T.Color.TextPrimary : T.Color.TextTertiary);

            // Beschriftung nach außen: über dem Platz oben, sonst daneben.
            string state = SeatText(seat);
            uint nameColor = alive ? T.Color.TextPrimary : T.Color.TextTertiary;
            if (px == cx)
            {
                int top = py - size / 2 - T.Space.S - LabelHeight;
                s.DrawTextCentered(Fonts.Strong, name, px, top, nameColor);
                s.DrawTextCentered(Fonts.Body, state, px, top + Fonts.Strong.LineHeight, T.Color.TextSecondary);
            }
            else
            {
                int top = py - LabelHeight / 2;
                bool right = px > cx;
                int lx = right ? px + size / 2 + T.Space.S : px - size / 2 - T.Space.S;
                s.DrawText(Fonts.Strong, name, right ? lx : lx - Fonts.Strong.Measure(name), top, nameColor);
                s.DrawText(Fonts.Body, state, right ? lx : lx - Fonts.Body.Measure(state), top + Fonts.Strong.LineHeight, T.Color.TextSecondary);
            }
        }

        // In der Tischmitte: Mahlzeiten oder der Deadlock.
        private void DrawCenter(Surface s)
        {
            int total = Fonts.Caption.LineHeight + Fonts.Display.LineHeight, top = cy - total / 2;
            if (cycle.Count > 0)
            {
                s.DrawTextCentered(Fonts.Display, "Deadlock", cx, top, T.Color.Danger);
                s.DrawTextCentered(Fonts.Caption, "ZYKLUS AUS " + cycle.Count + " PROZESSEN", cx, top + Fonts.Display.LineHeight, T.Color.TextSecondary);
                return;
            }
            s.DrawTextCentered(Fonts.Caption, "MAHLZEITEN", cx, top, T.Color.TextSecondary);
            s.DrawTextCentered(Fonts.Display, table.Meals.ToString(), cx, top + Fonts.Caption.LineHeight, T.Color.TextPrimary);
        }

        private static void DrawLegend(Surface s, int x, int y)
        {
            Legend(s, x, ref y, T.Color.Track, "denkt");
            Legend(s, x, ref y, T.Color.Warning, "hungrig, wartet");
            Legend(s, x, ref y, T.Color.Success, "isst");
            Legend(s, x, ref y, T.Color.Danger, "im Deadlock");
        }

        private static void Legend(Surface s, int x, ref int y, uint color, string text)
        {
            s.FillCircle(x + T.Space.S / 2, y + Fonts.Body.LineHeight / 2, T.Space.S, color);
            s.DrawText(Fonts.Body, text, x + T.Space.S + T.Space.S, y, T.Color.TextSecondary);
            y += Fonts.Body.LineHeight;
        }

        // Ein Satz über dem Knopf: was gerade passiert.
        private void DrawStatus(Surface s, int x, int y, int w)
        {
            uint color = T.Color.TextSecondary;
            string text;
            if (cycle.Count > 0)
            {
                text = "Deadlock:";
                for (int i = 0; i < cycle.Count; i++)
                {
                    int a = table.SeatOf(cycle[i].Pid), b = table.SeatOf(cycle[i].Holder);
                    if (a < 0 || b < 0) continue;
                    text += (i == 0 ? " " : ", ") + DiningTable.Names[a] + " wartet auf " + DiningTable.Names[b];
                }
                text += ". Keiner gibt seine Gabel her. Auflösen beendet einen der Prozesse.";
                color = T.Color.TextPrimary;
            }
            else if (Refused() >= 0)
            {
                int seat = Refused();
                text = "Banker-Algorithmus: " + DiningTable.Names[seat] + " bekommt Gabel " + (table.RefusedFork(seat) + 1)
                    + " nicht, obwohl sie frei ist. Sonst hielte jeder eine Gabel und keiner käme weiter.";
            }
            else if (Forcing())
                text = "Alle greifen zugleich zu ihrer linken Gabel und warten dann auf die rechte.";
            else
                text = "Jeder Philosoph ist ein Prozess mit eigenem Stack. Essen darf nur, wer beide Gabeln neben sich hat. "
                    + "Die Gabeln sind Betriebsmittel, 'locks' im Terminal zeigt, wer sie hält.";
            List<string> lines = FilesWindow.Wrap(Fonts.Body, text, w - 2 * T.Space.L);
            for (int i = 0; i < lines.Count && i < 2; i++)
                s.DrawText(Fonts.Body, lines[i], x + T.Space.L, y + T.Space.XS + i * Fonts.Body.LineHeight, color);
        }

        private int Refused()
        {
            for (int i = 0; i < DiningTable.Seats; i++)
                if (table.RefusedFork(i) >= 0) return i;
            return -1;
        }

        private bool Forcing()
        {
            for (int i = 0; i < DiningTable.Seats; i++)
                if (table.Alive(i) && table.Seated[i].Forced) return true;
            return false;
        }

        // Leiste unten: Deadlock erzwingen, Auflösen, rechts der Schalter für den Banker-Algorithmus.
        private void DrawBar(Surface s, int x, int y, int w)
        {
            s.FillRect(x, y, w, 1, T.Color.Separator);
            int bx, by, bw, bh;
            Rect(DeadlockButton, out bx, out by, out bw, out bh);
            s.FillRoundRect(bx, by, bw, bh, T.Radius.S, T.Color.Raised);
            s.StrokeRoundRect(bx, by, bw, bh, T.Radius.S, T.Color.Border);
            s.DrawTextCentered(Fonts.Body, DeadlockLabel, bx + bw / 2, by + (bh - Fonts.Body.LineHeight) / 2, T.Color.TextPrimary);

            // Auflösen geht nur im Deadlock. Dann ist es das, womit man gerade arbeitet: Akzentfarbe.
            Rect(ResolveButton, out bx, out by, out bw, out bh);
            bool active = cycle.Count > 0;
            s.FillRoundRect(bx, by, bw, bh, T.Radius.S, active ? T.Color.Accent : T.Color.Raised);
            if (!active) s.StrokeRoundRect(bx, by, bw, bh, T.Radius.S, T.Color.Border);
            s.DrawTextCentered(Fonts.Body, ResolveLabel, bx + bw / 2, by + (bh - Fonts.Body.LineHeight) / 2, active ? T.Color.TextOnAccent : T.Color.TextTertiary);

            Rect(BankerToggle, out bx, out by, out bw, out bh);
            bool on = OS.Locks.Banker;
            s.FillRoundRect(bx, by, bw, bh, bh / 2, on ? T.Color.Accent : T.Color.Track);
            s.FillCircle(on ? bx + bw - bh / 2 : bx + bh / 2, by + bh / 2, bh - T.Space.XS, T.Color.TextOnAccent);
            s.DrawText(Fonts.Body, BankerLabel, bx - T.Space.S - Fonts.Body.Measure(BankerLabel), by + (bh - Fonts.Body.LineHeight) / 2, T.Color.TextPrimary);
        }
    }
}
