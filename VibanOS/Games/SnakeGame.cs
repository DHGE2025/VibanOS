using System;
using System.Collections.Generic;
using VibanOS.Core;
using VibanOS.Processes;

namespace VibanOS.Games
{
    public enum GameState { Ready, Running, Paused, Over }

    /// <summary>
    /// Das Spiel Schlange (VIB-35): Die Schlange frisst Speicherseiten und wächst. Nach je fünf Seiten erscheint für kurze
    /// Zeit ein free, das sie wieder verkürzt. Das Spiel ist selbst der Prozess seines Fensters: Step() zieht nach der Uhr
    /// des Timers, in der Pause und nach dem Ende blockiert sich der Prozess und kostet keine CPU. Das Fenster
    /// (Gui/SnakeWindow.cs) zeichnet nur und reicht die Tasten herein.
    /// </summary>
    public class SnakeGame : Process
    {
        public const int Columns = 24, Rows = 18;
        public const int StartLength = 4;
        public const int PagePoints = 10, FreePoints = 30;
        public const int PagesPerFree = 5;  // nach so vielen Seiten erscheint ein free
        public const int FreeMoves = 45;    // so viele Züge bleibt es liegen
        public const int FreeLength = 4;    // um so viel verkürzt es die Schlange höchstens

        // Dauer eines Zugs in Ticks des Timers (je 10 ms). Alle PagesPerLevel Seiten wird er einen Tick kürzer.
        private const int SlowTicks = 16, FastTicks = 7, PagesPerLevel = 3;

        // Richtungen im Uhrzeigersinn. Gegenüber liegt, was um zwei weiter ist.
        public const int Up = 0, Right = 1, Down = 2, Left = 3;
        private static readonly int[] StepX = { 0, 1, 0, -1 };
        private static readonly int[] StepY = { -1, 0, 1, 0 };

        /// <summary>Felder der Schlange (Zeile * Columns + Spalte), der Kopf zuerst.</summary>
        public readonly List<int> Body = new List<int>();

        /// <summary>Feld der Speicherseite und des free, -1: keins da.</summary>
        public int Page, Free;

        /// <summary>So viele Züge liegt das free noch.</summary>
        public int FreeLeft;

        public int Points, Pages, Direction;
        public GameState Phase;

        /// <summary>Woran das Spiel zu Ende ging.</summary>
        public string Reason = "";

        /// <summary>Ändert sich mit allem, was man sieht. Daran erkennt das Fenster, dass es neu zeichnen muss.</summary>
        public int Version;

        private readonly List<int> turns = new List<int>(); // getippte Richtungen für die nächsten Züge
        private long next;                                  // Tick des nächsten Zugs
        private uint seed;

        public SnakeGame()
        {
            Name = "schlange";
            seed = (uint)OS.Interrupts.Now;
            Reset();
        }

        private int Interval { get { return Math.Max(FastTicks, SlowTicks - Pages / PagesPerLevel); } }

        /// <summary>Alles auf Anfang, das Spiel wartet auf den Start.</summary>
        public void Reset()
        {
            Body.Clear();
            for (int i = 0; i < StartLength; i++) Body.Add(Rows / 2 * Columns + Columns / 3 - i);
            Direction = Right;
            turns.Clear();
            Points = Pages = 0;
            Reason = "";
            Free = Page = -1;
            Page = EmptyCell();
            Show(GameState.Ready);
        }

        /// <summary>Startet das Spiel oder setzt es fort, nach dem Ende ein neues.</summary>
        public void Play()
        {
            if (Phase == GameState.Running) return;
            if (Phase == GameState.Over) Reset();
            next = OS.Interrupts.Now + Interval;
            Show(GameState.Running);
            OS.Processes.Unblock(this);
        }

        public void Pause()
        {
            if (Phase == GameState.Running) Show(GameState.Paused);
        }

        /// <summary>
        /// Merkt eine Richtung für den nächsten Zug vor. Höchstens zwei, damit eine schnelle Kehre um die Ecke gelingt.
        /// Umkehren geht nicht.
        /// </summary>
        public void Turn(int direction)
        {
            int last = turns.Count > 0 ? turns[turns.Count - 1] : Direction;
            if (turns.Count < 2 && direction != last && direction != (last + 2) % 4) turns.Add(direction);
        }

        /// <summary>Ein kleiner Schritt: Ist ein Zug fällig, wird gezogen. Gewartet wird nie, danach ist der nächste Prozess dran.</summary>
        public override void Step()
        {
            if (Phase != GameState.Running) { OS.Processes.Block(this); return; }
            long now = OS.Interrupts.Now;
            // Kam der Prozess lange nicht dran (Signal Stop), holt er das nicht nach. Kleine Verspätungen neben anderen
            // Prozessen schon, sonst würde die Schlange mit jedem von ihnen langsamer.
            if (now - next > 2 * Interval) next = now;
            while (Phase == GameState.Running && now >= next)
            {
                Move();
                next += Interval;
            }
        }

        /// <summary>Ein Zug um ein Feld.</summary>
        public void Move()
        {
            if (turns.Count > 0)
            {
                Direction = turns[0];
                turns.RemoveAt(0);
            }
            int x = Body[0] % Columns + StepX[Direction], y = Body[0] / Columns + StepY[Direction];
            if (x < 0 || y < 0 || x >= Columns || y >= Rows) { End("Speicherschutzverletzung: gegen die Wand"); return; }
            int head = y * Columns + x;
            // Das Schwanzende rückt weg, bevor der Kopf ankommt. Nur beim Fressen bleibt es liegen.
            int tail = Body[Body.Count - 1];
            if (head != Page) Body.RemoveAt(Body.Count - 1);
            if (Body.Contains(head))
            {
                Body.Add(tail); // zeigen, wie es vor dem Zug stand
                End("Stapelüberlauf: in den eigenen Körper");
                return;
            }
            Body.Insert(0, head);

            if (head == Free)
            {
                Free = -1;
                Points += FreePoints;
                for (int i = 0; i < FreeLength && Body.Count > StartLength; i++) Body.RemoveAt(Body.Count - 1);
            }
            else if (Free >= 0 && --FreeLeft <= 0) Free = -1;
            if (head == Page)
            {
                Points += PagePoints;
                Pages++;
                Page = EmptyCell();
                if (Page < 0) { End("Speicher voll: Mehr geht nicht"); return; }
                if (Pages % PagesPerFree == 0)
                {
                    Free = EmptyCell();
                    FreeLeft = FreeMoves;
                }
            }
            Show(GameState.Running);
        }

        private void End(string reason)
        {
            Reason = reason;
            Show(GameState.Over);
        }

        private void Show(GameState phase)
        {
            Phase = phase;
            string state = phase == GameState.Running ? "läuft" : phase == GameState.Paused ? "Pause" : phase == GameState.Over ? "Ende" : "wartet auf Start";
            Output = state + ", " + Points + " Punkte";
            Version++;
            OS.Changed = true;
        }

        // Ein zufälliges leeres Feld, -1: Es gibt keins mehr.
        private int EmptyCell()
        {
            seed = seed * 1103515245 + 12345;
            int cells = Columns * Rows, start = (int)((seed >> 8) % (uint)cells);
            for (int i = 0; i < cells; i++)
            {
                int cell = (start + i) % cells;
                if (cell != Page && cell != Free && !Body.Contains(cell)) return cell;
            }
            return -1;
        }
    }
}
