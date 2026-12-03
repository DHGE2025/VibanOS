using System;
using System.Collections.Generic;
using VibanOS.Core;
using VibanOS.Processes;

namespace VibanOS.Sync
{
    /// <summary>Was ein Philosoph gerade tut.</summary>
    public enum Phase { Thinking, Hungry, Eating }

    /// <summary>
    /// Die speisenden Philosophen (VIB-41): fünf Prozesse an einem runden Tisch, zwischen je zweien eine Gabel. Essen darf
    /// nur, wer beide Gabeln neben sich hat. Die Gabeln sind Betriebsmittel in OS.Locks mit je einer Einheit, deshalb greifen
    /// Deadlock-Erkennung und Banker-Algorithmus hier genauso wie bei 'deadlock demo', und 'locks' zeigt sie. Die App
    /// Philosophen (Gui/PhilosophersWindow.cs) zeigt den Tisch.
    /// </summary>
    public class DiningTable
    {
        public const int Seats = 5;
        public static readonly string[] Names = { "Platon", "Sokrates", "Kant", "Hegel", "Konfuzius" };

        // Dauern in Ticks des Timers (je 10 ms): so lange mindestens, dazu zufällig bis zu Spread mehr.
        public const int ThinkTicks = 80, ThinkSpread = 160, EatTicks = 100, EatSpread = 100;

        /// <summary>So lange wartet beim erzwungenen Deadlock jeder mit seiner linken Gabel auf die anderen (Ticks).</summary>
        public const int GatherTicks = 150;

        /// <summary>Wer an welchem Platz sitzt. Ein beendeter Prozess bleibt stehen, bis Fill den Platz neu besetzt.</summary>
        public readonly Philosopher[] Seated = new Philosopher[Seats];

        /// <summary>
        /// Zählt die erzwungenen Deadlocks. Ein Philosoph, der die laufende Runde noch nicht mitgemacht hat, hört auf zu
        /// denken oder zu essen und greift sofort zu (Philosopher.Forced).
        /// </summary>
        public int Round;

        public DiningTable()
        {
            // Die Gabeln bleiben über alle Tische dieselben, damit 'locks' sie nicht mit jedem Öffnen einmal mehr zeigt.
            for (int i = 0; i < Seats; i++)
                if (OS.Locks.Find(Fork(i)) == null) OS.Locks.Resources.Add(new Resource(Fork(i), 1));
        }

        /// <summary>Name der Gabel i in OS.Locks.</summary>
        public static string Fork(int i) { return "gabel" + (i + 1); }

        /// <summary>Die Gabeln eines Platzes: links liegt die mit derselben Nummer, rechts die nächste.</summary>
        public static int LeftFork(int seat) { return seat; }
        public static int RightFork(int seat) { return (seat + 1) % Seats; }

        /// <summary>Setzt an jeden leeren Platz einen neuen Philosophen. false: Für einen war kein Prozess mehr frei.</summary>
        public bool Fill()
        {
            bool all = true;
            for (int i = 0; i < Seats; i++)
            {
                if (Alive(i)) continue;
                Philosopher p = new Philosopher(this, i);
                if (OS.Processes.Start(p) != null) Seated[i] = p;
                else all = false;
            }
            return all;
        }

        /// <summary>
        /// Erzwingt einen Deadlock: Jeder greift sofort zu seiner linken Gabel und wartet, bis alle eine haben. Fehlende
        /// Plätze werden vorher neu besetzt. Mit dem Banker-Algorithmus bekommt der Letzte seine linke Gabel nicht.
        /// </summary>
        public void ForceDeadlock()
        {
            Fill();
            Round++;
            OS.Changed = true;
        }

        /// <summary>Der Deadlock-Zyklus, an dem Philosophen beteiligt sind, sonst eine leere Liste.</summary>
        public List<WaitEdge> Deadlock()
        {
            List<WaitEdge> cycle = OS.Locks.FindDeadlock();
            for (int i = 0; i < cycle.Count; i++)
                if (SeatOf(cycle[i].Pid) >= 0) return cycle;
            cycle.Clear();
            return cycle;
        }

        /// <summary>Löst einen Deadlock auf: Beendet den ersten Philosophen im Zyklus, seine Gabeln werden frei. Rückgabe: sein Platz oder -1.</summary>
        public int Resolve()
        {
            List<WaitEdge> cycle = Deadlock();
            for (int i = 0; i < cycle.Count; i++)
            {
                int seat = SeatOf(cycle[i].Pid);
                if (seat < 0) continue;
                OS.Processes.Kill(cycle[i].Pid);
                return seat;
            }
            return -1;
        }

        /// <summary>Beendet alle Philosophen, etwa wenn die App zugeht.</summary>
        public void Clear()
        {
            for (int i = 0; i < Seats; i++)
            {
                if (Seated[i] == null) continue;
                Seated[i].Quiet = true;
                OS.Processes.Kill(Seated[i].Id);
            }
        }

        /// <summary>Lebt der Philosoph an diesem Platz?</summary>
        public bool Alive(int seat)
        {
            Philosopher p = Seated[seat];
            return p != null && p.State != ProcessState.Terminated && OS.Processes.Get(p.Id) == p;
        }

        /// <summary>Platz des Prozesses oder -1.</summary>
        public int SeatOf(int pid)
        {
            for (int i = 0; i < Seats; i++)
                if (Alive(i) && Seated[i].Id == pid) return i;
            return -1;
        }

        /// <summary>Hält der Philosoph an diesem Platz die Gabel?</summary>
        public bool Holds(int seat, int fork)
        {
            if (!Alive(seat)) return false;
            Share s = OS.Locks.Find(Fork(fork)).Of(Seated[seat].Id, false);
            return s != null && s.Held > 0;
        }

        /// <summary>Wartet der Philosoph an diesem Platz auf die Gabel?</summary>
        public bool Wants(int seat, int fork)
        {
            if (!Alive(seat)) return false;
            Share s = OS.Locks.Find(Fork(fork)).Of(Seated[seat].Id, false);
            return s != null && s.Wanted > 0;
        }

        /// <summary>Wer hält die Gabel: einer der beiden Nachbarn oder -1.</summary>
        public int Holder(int fork)
        {
            int left = (fork + Seats - 1) % Seats; // für ihn ist es die rechte
            if (Holds(fork, fork)) return fork;
            if (Holds(left, fork)) return left;
            return -1;
        }

        /// <summary>
        /// Wartet der Philosoph, obwohl die Gabel frei ist? Das tut er nur, weil der Banker-Algorithmus sie ihm nicht gibt:
        /// Danach könnte es einen Deadlock geben. -1: nein, sonst die Gabel.
        /// </summary>
        public int RefusedFork(int seat)
        {
            if (!OS.Locks.Banker) return -1;
            int[] forks = { LeftFork(seat), RightFork(seat) };
            for (int i = 0; i < forks.Length; i++)
                if (Wants(seat, forks[i]) && Holder(forks[i]) < 0) return forks[i];
            return -1;
        }

        /// <summary>Wie viele halten ihre linke Gabel und noch nicht die rechte. Beim erzwungenen Deadlock warten alle auf fünf.</summary>
        public int HoldingLeftOnly()
        {
            int n = 0;
            for (int i = 0; i < Seats; i++)
                if (Holds(i, LeftFork(i)) && !Holds(i, RightFork(i))) n++;
            return n;
        }

        /// <summary>Mahlzeiten aller Philosophen am Tisch, die gerade leben.</summary>
        public int Meals
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Seats; i++)
                    if (Alive(i)) n += Seated[i].Meals;
                return n;
            }
        }
    }

    /// <summary>
    /// Ein Philosoph: denkt, wird hungrig, nimmt erst die linke, dann die rechte Gabel, isst und legt beide zurück. Ein
    /// eigener Prozess mit eigenem Stack (VIB-3). Gewartet wird am Timer-Interrupt (VIB-14), nicht an Durchläufen, damit er
    /// gleich schnell isst, egal wie viele Prozesse laufen.
    /// </summary>
    public class Philosopher : Process
    {
        public readonly int Seat;
        public Phase Phase;
        public int Meals;

        private readonly DiningTable table;
        private int round;  // die Runde, die er schon mitgemacht hat
        private uint seed;

        public Philosopher(DiningTable table, int seat)
        {
            this.table = table;
            Seat = seat;
            Name = DiningTable.Names[seat].ToLowerInvariant();
            round = table.Round;
            seed = (uint)(seat * 7919 + 17);
        }

        /// <summary>Er soll beim erzwungenen Deadlock mitmachen und hat es noch nicht getan.</summary>
        public bool Forced { get { return round != table.Round; } }

        public override void Run()
        {
            int leftFork = DiningTable.LeftFork(Seat), rightFork = DiningTable.RightFork(Seat);
            string left = DiningTable.Fork(leftFork), right = DiningTable.Fork(rightFork);
            // Für den Banker-Algorithmus: höchstens je eine Einheit der beiden Gabeln.
            OS.Locks.Claim(Id, left, 1);
            OS.Locks.Claim(Id, right, 1);
            while (true)
            {
                Phase = Phase.Thinking;
                Output = "denkt";
                Wait(DiningTable.ThinkTicks + Next(DiningTable.ThinkSpread));

                Phase = Phase.Hungry;
                Output = "hungrig, will Gabel " + (leftFork + 1);
                while (!OS.Locks.Request(Id, left, 1)) Yield();
                Output = "hält Gabel " + (leftFork + 1) + ", will Gabel " + (rightFork + 1);
                // Erzwungen: mit der linken Gabel warten, bis jeder eine hat. Dann will jeder die rechte, und die hält sein
                // Nachbar. Mit Banker bekommt der Letzte die linke nicht, deshalb nur eine Weile.
                if (Forced)
                {
                    long until = OS.Interrupts.Now + DiningTable.GatherTicks;
                    while (OS.Interrupts.Now < until && table.HoldingLeftOnly() < DiningTable.Seats) Yield();
                }
                while (!OS.Locks.Request(Id, right, 1)) Yield();

                Phase = Phase.Eating;
                Meals++;
                Output = "isst (" + Meals + ". Mahlzeit)";
                round = table.Round; // die Runde ist geschafft
                Wait(DiningTable.EatTicks + Next(DiningTable.EatSpread));
                OS.Locks.Release(Id, right, 1);
                OS.Locks.Release(Id, left, 1);
            }
        }

        // Wartet so viele Ticks und gibt dabei die CPU ab. Ein erzwungener Deadlock beendet das Warten sofort.
        private void Wait(int ticks)
        {
            long until = OS.Interrupts.Now + ticks;
            while (OS.Interrupts.Now < until && !Forced) Yield();
        }

        // Zufallszahl von 0 bis below - 1, je Platz immer dieselbe Folge. So läuft der Selbsttest jedes Mal gleich.
        private int Next(int below)
        {
            seed = seed * 1103515245 + 12345;
            return (int)((seed >> 16) % (uint)below);
        }
    }
}
