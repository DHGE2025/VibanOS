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
    /// Die App Philosophen (VIB-41): fünf Philosophen an einem runden Tisch, jeder ein eigener Prozess, die Gabeln
    /// Betriebsmittel aus OS.Locks. Links die Bühne mit dem Tisch: wer denkt, wer wartet, wer isst und wo jede Gabel liegt.
    /// Rechts die Philosophen als Liste, darunter der Schalter für den Banker-Algorithmus und die Knöpfe, mit denen sich ein
    /// Deadlock erzwingen und auflösen lässt. Die Logik steht in Sync/Philosophers.cs.
    /// </summary>
    public class PhilosophersWindow : Window
    {
        private const int StartWidth = 760, StartHeight = 480;
        private const int SideWidth = 248;  // Seitenleiste mit Liste, Schalter und Knöpfen
        private const int RowHeight = 44;   // eine Zeile der Liste: Name und Zustand
        private const int Badge = 28;       // Platz in der Liste, klein

        /// <summary>Namen der Knöpfe für Target und die Vorführung.</summary>
        public const string DeadlockButton = "deadlock", ResolveButton = "aufloesen", BankerToggle = "banker";
        private const string DeadlockLabel = "Deadlock erzwingen", ResolveLabel = "Auflösen", BankerLabel = "Banker-Algorithmus";
        private const string BankerHint = "verhindert den Deadlock";

        // Winkel in Grad: Platz 0 oben, dann im Uhrzeigersinn je ein Fünftel. Eine freie Gabel liegt zwischen zwei Tellern,
        // eine gehaltene neben dem Teller ihres Philosophen.
        private const int Step = 360 / DiningTable.Seats, HeldOffset = 20;

        private readonly DiningTable table = new DiningTable();
        private List<WaitEdge> cycle = new List<WaitEdge>();
        private long signature = long.MinValue;
        private long now;

        // Je Gabel: von welchem Winkel sie kommt, wohin sie wandert und seit wann.
        private readonly int[] fromAngle = new int[DiningTable.Seats], toAngle = new int[DiningTable.Seats];
        private readonly long[] movedAt = new long[DiningTable.Seats];
        private bool placed;

        // Tisch aus dem letzten Layout: Mitte, Radius des Tischs, der Teller und der Plätze.
        private int cx, cy, radius, plateRing, seatRing;

        public PhilosophersWindow()
        {
            Title = "Philosophen";
            Width = StartWidth;
            Height = StartHeight;
            table.Fill();
        }

        /// <summary>Der Tisch mit den Prozessen, für den Selbsttest.</summary>
        public DiningTable Table { get { return table; } }

        /// <summary>So viele Zeilen brauchte die Erklärung unter dem Tisch zuletzt. Es passen zwei.</summary>
        public int ExplanationLines;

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

        // Wohin die Gabel gehört: zwischen die Teller oder neben den Teller dessen, der sie hält.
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

        // Punkt im Abstand r von der Tischmitte in Richtung des Winkels. Ein paar Kommazahlen je Bild, nicht je Pixel.
        private void Point(double degrees, double r, out int px, out int py)
        {
            double a = degrees * Math.PI / 180;
            px = cx + (int)Math.Round(r * Math.Cos(a));
            py = cy + (int)Math.Round(r * Math.Sin(a));
        }

        // ---- Aufteilung ----

        // Die Bühne links neben der Seitenleiste.
        private static void Stage(int x, int y, int w, int h, out int sx, out int sy, out int sw, out int sh)
        {
            sx = x + T.Space.L;
            sy = y + T.Space.L;
            sw = w - 3 * T.Space.L - SideWidth;
            sh = h - 2 * T.Space.L;
        }

        private static int ExplainHeight { get { return 2 * Fonts.Body.LineHeight; } }

        // Der Tisch füllt die Bühne zwischen Statusanzeige oben und Erklärung unten, rundherum die Plätze.
        private void Layout(int sx, int sy, int sw, int sh)
        {
            int top = sy + T.Space.M + T.Size.Row + T.Space.M, bottom = sy + sh - T.Space.M - ExplainHeight - T.Space.M;
            int reach = Math.Min(sw - 2 * T.Space.L, bottom - top) / 2; // von der Mitte bis zum äußeren Rand der Plätze
            radius = Math.Max(reach - T.Size.Seat - T.Space.S, T.Size.Plate * 2);
            plateRing = radius - T.Space.M - T.Size.Plate / 2;
            seatRing = radius + T.Space.S + T.Size.Seat / 2;
            cx = sx + sw / 2;
            cy = top + (bottom - top) / 2;
        }

        private static int GroupHeight { get { return 2 * T.Space.M + 2 * Fonts.Body.LineHeight; } }

        private int GroupY { get { return Y + Height - T.Space.L - 2 * T.Size.Field - T.Space.S - T.Space.M - GroupHeight; } }

        // Schalter und Knöpfe unten in der Seitenleiste, in Bildschirmkoordinaten.
        private bool Rect(string name, out int bx, out int by, out int bw, out int bh)
        {
            int left = X + Width - T.Space.L - SideWidth, bottom = Y + Height - T.Space.L;
            bx = left;
            bw = SideWidth;
            bh = T.Size.Field;
            by = 0;
            if (name == ResolveButton) { by = bottom - bh; return true; }
            if (name == DeadlockButton) { by = bottom - 2 * bh - T.Space.S; return true; }
            if (name == BankerToggle)
            {
                bw = T.Size.ToggleWidth;
                bh = T.Size.ToggleHeight;
                bx = left + SideWidth - T.Space.M - bw;
                by = GroupY + (GroupHeight - bh) / 2;
                return true;
            }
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

        // ---- Zustand in Worten und Farben ----

        private bool InCycle(int seat)
        {
            if (!table.Alive(seat)) return false;
            for (int i = 0; i < cycle.Count; i++)
                if (cycle[i].Pid == table.Seated[seat].Id) return true;
            return false;
        }

        private bool Eating(int seat) { return table.Alive(seat) && table.Seated[seat].Phase == Phase.Eating; }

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
            if (table.RefusedFork(seat) >= 0) return "Banker hält ihn zurück";
            int left = DiningTable.LeftFork(seat), right = DiningTable.RightFork(seat);
            int fork = table.Wants(seat, right) ? right : table.Wants(seat, left) ? left : -1;
            if (fork < 0) return "hungrig";
            int holder = table.Holder(fork);
            return holder >= 0 && holder != seat ? "wartet auf " + DiningTable.Names[holder] : "wartet auf Gabel " + (fork + 1);
        }

        private static string Initials(int seat) { return DiningTable.Names[seat].Substring(0, 2); }

        private static uint Tint(uint color) { return (color & 0x00FFFFFF) | (T.Color.TintAlpha << 24); }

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

        // Statusanzeige oben links und die Erklärung unter dem Tisch.
        private void Describe(out uint color, out string state, out string text)
        {
            int refused = Refused();
            if (cycle.Count > 0)
            {
                color = T.Color.Danger;
                state = "Deadlock";
                text = "Jeder hält seine linke Gabel und wartet auf die seines Nachbarn. Keiner gibt nach. Auflösen beendet einen Prozess.";
            }
            else if (refused >= 0)
            {
                color = T.Color.Warning;
                state = "Banker greift ein";
                text = "Der Banker gibt " + DiningTable.Names[refused] + " Gabel " + (table.RefusedFork(refused) + 1)
                    + " nicht, obwohl sie frei ist: Sonst hielte jeder eine Gabel und keiner käme weiter.";
            }
            else if (Forcing())
            {
                color = T.Color.Warning;
                state = "Alle greifen zu";
                text = "Alle greifen zugleich zu ihrer linken Gabel und warten dann auf die rechte.";
            }
            else
            {
                color = T.Color.Success;
                state = OS.Locks.Banker ? "Läuft, Banker an" : "Läuft";
                text = "Jeder Philosoph ist ein Prozess, jede Gabel ein Betriebsmittel. Essen darf nur, wer beide Gabeln neben sich hat.";
            }
        }

        // ---- Zeichnen ----

        protected override void DrawContent(Surface s, int x, int y, int w, int h)
        {
            int sx, sy, sw, sh;
            Stage(x, y, w, h, out sx, out sy, out sw, out sh);
            Layout(sx, sy, sw, sh);
            uint color;
            string state, text;
            Describe(out color, out state, out text);

            s.FillRoundRect(sx, sy, sw, sh, T.Radius.M, T.Color.Sunken);
            s.StrokeRoundRect(sx, sy, sw, sh, T.Radius.M, T.Color.Border);
            DrawChip(s, sx + T.Space.M, sy + T.Space.M, color, state);
            DrawLegend(s, sx + sw - T.Space.M, sy + T.Space.M);
            DrawTable(s);
            List<string> lines = FilesWindow.Wrap(Fonts.Body, text, sw - 2 * T.Space.L);
            ExplanationLines = lines.Count;
            int ty = sy + sh - T.Space.M - ExplainHeight;
            for (int i = 0; i < lines.Count && i < 2; i++)
                s.DrawTextCentered(Fonts.Body, lines[i], sx + sw / 2, ty + i * Fonts.Body.LineHeight, cycle.Count > 0 ? T.Color.TextPrimary : T.Color.TextSecondary);

            DrawSide(s, x + w - T.Space.L - SideWidth, y + T.Space.L);
        }

        // Pille mit Punkt in der Farbe des Zustands und seinem Namen, die Fläche leicht getönt.
        private static void DrawChip(Surface s, int x, int y, uint color, string text)
        {
            int h = T.Size.Row, w = T.Space.M + 2 * T.Space.S + Fonts.Body.Measure(text) + T.Space.M;
            s.FillRoundRect(x, y, w, h, h / 2, Tint(color));
            s.FillCircle(x + T.Space.M + T.Space.S / 2, y + h / 2, T.Space.S, color);
            s.DrawText(Fonts.Body, text, x + T.Space.M + 2 * T.Space.S, y + (h - Fonts.Body.LineHeight) / 2, T.Color.TextPrimary);
        }

        // Legende oben rechts, von rechts nach links.
        private static void DrawLegend(Surface s, int right, int y)
        {
            string[] names = { "ISST", "WARTET", "DENKT" };
            uint[] colors = { T.Color.Success, T.Color.Warning, T.Color.Track };
            int ty = y + (T.Size.Row - Fonts.Caption.LineHeight) / 2;
            for (int i = 0; i < names.Length; i++)
            {
                right -= Fonts.Caption.Measure(names[i]);
                s.DrawText(Fonts.Caption, names[i], right, ty, T.Color.TextSecondary);
                right -= T.Space.XS + T.Space.S;
                s.FillCircle(right + T.Space.S / 2, y + T.Size.Row / 2, T.Space.S, colors[i]);
                right -= T.Space.L;
            }
        }

        private void DrawTable(Surface s)
        {
            int d = 2 * radius, px, py;
            s.Shadow(cx - radius, cy - radius, d, d, radius, T.Shadow.DockBlur, T.Shadow.DockOffset, T.Shadow.DockAlpha, T.Color.Shadow);
            s.FillRoundRect(cx - radius, cy - radius, d, d, radius, T.Color.Raised, T.Color.Grouped);
            s.StrokeRoundRect(cx - radius, cy - radius, d, d, radius, T.Color.Border);

            // Teller, wer isst, hat etwas darauf.
            for (int i = 0; i < DiningTable.Seats; i++)
            {
                Point(SeatAngle(i), plateRing, out px, out py);
                s.FillCircle(px, py, T.Size.Plate, T.Color.TitleBar);
                s.StrokeRoundRect(px - T.Size.Plate / 2, py - T.Size.Plate / 2, T.Size.Plate, T.Size.Plate, T.Size.Plate / 2, T.Color.Border);
                if (Eating(i)) s.FillCircle(px, py, T.Size.Plate - 2 * T.Space.S, T.Color.Success);
            }

            // Gabeln zeigen zur Tischmitte: eine Reihe kleiner Kreise ergibt eine schräge Pille.
            for (int j = 0; j < DiningTable.Seats; j++)
            {
                int holder = table.Holder(j);
                uint color = holder < 0 ? T.Color.TextTertiary : InCycle(holder) ? T.Color.Danger : T.Color.TextPrimary;
                int angle = AngleOf(j);
                for (int t = -T.Size.Fork / 2; t <= T.Size.Fork / 2; t += T.Space.XS / 2)
                {
                    Point(angle, plateRing + t, out px, out py);
                    s.FillCircle(px, py, T.Space.XS, color);
                }
            }

            DrawCenter(s);
            if (cycle.Count > 0) DrawCycle(s);
            for (int i = 0; i < DiningTable.Seats; i++) DrawSeat(s, i);
        }

        // In der Tischmitte: die Mahlzeiten oder wie viele im Deadlock stecken.
        private void DrawCenter(Surface s)
        {
            int total = Fonts.Display.LineHeight + Fonts.Caption.LineHeight, top = cy - total / 2;
            bool stuck = cycle.Count > 0;
            uint color = stuck ? T.Color.Danger : T.Color.TextPrimary;
            s.DrawTextCentered(Fonts.Display, (stuck ? cycle.Count : table.Meals).ToString(), cx, top, color);
            s.DrawTextCentered(Fonts.Caption, stuck ? "IM DEADLOCK" : "MAHLZEITEN", cx, top + Fonts.Display.LineHeight, stuck ? color : T.Color.TextSecondary);
        }

        // Der Deadlock als gepunkteter Kreis durch die Plätze: von jedem, der wartet, zu dem, der seine Gabel hält.
        private void DrawCycle(Surface s)
        {
            double gap = (T.Size.Seat / 2 + T.Space.S) * 180 / Math.PI / seatRing, step = T.Space.S * 180 / Math.PI / seatRing;
            int px, py;
            for (int k = 0; k < cycle.Count; k++)
            {
                int a = table.SeatOf(cycle[k].Pid), b = table.SeatOf(cycle[k].Holder);
                if (a < 0 || b < 0) continue;
                int from = SeatAngle(a), span = ((SeatAngle(b) - from) % 360 + 540) % 360 - 180; // kürzester Weg
                int sign = span < 0 ? -1 : 1;
                for (double t = gap; t <= Math.Abs(span) - gap; t += step)
                {
                    Point(from + sign * t, seatRing, out px, out py);
                    s.FillCircle(px, py, T.Space.XS, T.Color.Danger);
                }
            }
        }

        private void DrawSeat(Surface s, int seat)
        {
            int px, py, size = T.Size.Seat, inner = size - 2 * T.Space.XS;
            Point(SeatAngle(seat), seatRing, out px, out py);
            if (Eating(seat)) s.FillCircle(px, py, size + 2 * T.Space.S, Tint(T.Color.Success));
            s.FillCircle(px, py, size, SeatColor(seat));
            s.FillRoundRect(px - inner / 2, py - inner / 2, inner, inner, inner / 2, T.Color.Raised, T.Color.TitleBar);
            s.DrawTextCentered(Fonts.Display, Initials(seat), px, py - Fonts.Display.LineHeight / 2,
                table.Alive(seat) ? T.Color.TextPrimary : T.Color.TextTertiary);
        }

        // Seitenleiste: Liste wie eine Tabelle, darunter Banker-Schalter und Knöpfe.
        private void DrawSide(Surface s, int x, int y)
        {
            const string meals = "MAHLZEITEN";
            int head = y + (T.Size.Row - Fonts.Caption.LineHeight) / 2;
            s.DrawText(Fonts.Caption, "PHILOSOPH", x, head, T.Color.TextSecondary);
            s.DrawText(Fonts.Caption, meals, x + SideWidth - Fonts.Caption.Measure(meals), head, T.Color.TextSecondary);
            s.FillRect(x, y + T.Size.Row - 1, SideWidth, 1, T.Color.Separator);
            y += T.Size.Row;
            for (int i = 0; i < DiningTable.Seats; i++)
            {
                DrawRow(s, i, x, y);
                y += RowHeight;
                if (i < DiningTable.Seats - 1) s.FillRect(x + Badge + T.Space.M, y - 1, SideWidth - Badge - T.Space.M, 1, T.Color.Separator);
            }

            // Banker-Algorithmus als Gruppe wie in den Systemeinstellungen.
            int gy = GroupY, bx, by, bw, bh;
            s.FillRoundRect(x, gy, SideWidth, GroupHeight, T.Radius.M, T.Color.Grouped);
            s.StrokeRoundRect(x, gy, SideWidth, GroupHeight, T.Radius.M, T.Color.Border);
            s.DrawText(Fonts.Body, BankerLabel, x + T.Space.M, gy + T.Space.M, T.Color.TextPrimary);
            s.DrawText(Fonts.Body, BankerHint, x + T.Space.M, gy + T.Space.M + Fonts.Body.LineHeight, T.Color.TextSecondary);
            Rect(BankerToggle, out bx, out by, out bw, out bh);
            bool on = OS.Locks.Banker;
            s.FillRoundRect(bx, by, bw, bh, bh / 2, on ? T.Color.Accent : T.Color.Track);
            s.FillCircle(on ? bx + bw - bh / 2 : bx + bh / 2, by + bh / 2, bh - T.Space.XS, T.Color.TextOnAccent);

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
        }

        // Eine Zeile: kleiner Platz mit Ring, Name, Zustand, rechts die Mahlzeiten.
        private void DrawRow(Surface s, int seat, int x, int y)
        {
            bool alive = table.Alive(seat);
            uint text = alive ? T.Color.TextPrimary : T.Color.TextTertiary;
            int mx = x + Badge / 2, my = y + RowHeight / 2;
            s.FillCircle(mx, my, Badge, SeatColor(seat));
            s.FillCircle(mx, my, Badge - T.Space.XS, T.Color.TitleBar);
            s.DrawTextCentered(Fonts.Caption, Initials(seat), mx, my - Fonts.Caption.LineHeight / 2, text);

            int tx = x + Badge + T.Space.M, ty = y + (RowHeight - Fonts.Strong.LineHeight - Fonts.Body.LineHeight) / 2;
            s.DrawText(Fonts.Strong, DiningTable.Names[seat], tx, ty, text);
            string meals = alive ? table.Seated[seat].Meals.ToString() : "-";
            int mw = Fonts.Strong.Measure(meals);
            s.DrawText(Fonts.Strong, meals, x + SideWidth - mw, y + (RowHeight - Fonts.Strong.LineHeight) / 2, text);
            string state = ActivityWindow.Fit(Fonts.Body, SeatText(seat), x + SideWidth - mw - T.Space.M - tx);
            s.DrawText(Fonts.Body, state, tx, ty + Fonts.Strong.LineHeight, InCycle(seat) ? T.Color.Danger : T.Color.TextSecondary);
        }
    }
}
