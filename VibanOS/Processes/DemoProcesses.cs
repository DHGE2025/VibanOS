using System;
using VibanOS.Core;
using VibanOS.Sync;
using VibanOS.Interrupts;

namespace VibanOS.Processes
{
    /// <summary>Zählt endlos hoch. Das Signal USR1 lässt ihn von vorn beginnen.</summary>
    public class CounterProcess : Process
    {
        private bool restart;

        public CounterProcess() { Name = "counter"; }

        public override void Run()
        {
            // Der Zähler ist eine lokale Variable: Er liegt auf dem Stack des Prozesses und übersteht jeden Wechsel.
            for (int count = 1; ; count++)
            {
                if (restart) { restart = false; count = 1; }
                Output = "Zähler " + count;
                Yield();
            }
        }

        /// <summary>
        /// Eigener Handler (VIB-14). Wie unter Unix setzt er nur einen Merker, das Programm reagiert bei seinem nächsten
        /// Schritt darauf. Alle anderen Signale behandelt der Prozess wie jeder andere.
        /// </summary>
        public override void OnSignal(Signal signal)
        {
            if (signal == Signal.User1 && State != ProcessState.Terminated) restart = true;
            else base.OnSignal(signal);
        }
    }

    /// <summary>Zeigt die Uhrzeit.</summary>
    public class ClockProcess : Process
    {
        public ClockProcess() { Name = "clock"; }

        public override void Step()
        {
            DateTime now = DateTime.Now;
            Output = Text.Time(now) + ":" + Text.Two(now.Second);
        }
    }

    /// <summary>Sucht Primzahlen und beendet sich nach einer festen Zahl von Schritten.</summary>
    public class BusyProcess : Process
    {
        public BusyProcess() { Name = "busy"; EstimatedSteps = 2000; }

        public override void Run()
        {
            int found = 0;
            for (int candidate = 2; ; candidate++)
            {
                bool prime = true;
                for (int d = 2; d * d <= candidate; d++)
                    if (candidate % d == 0) { prime = false; break; }
                if (prime) found++;
                Output = found + " Primzahlen bis " + candidate;
                if (Steps + 1 >= EstimatedSteps) return; // Mit dem Ende von Run ist der Prozess beendet.
                Yield();
            }
        }
    }

    /// <summary>
    /// Holt zwei Betriebsmittel nacheinander und arbeitet dann eine Weile mit beiden (VIB-8). Zwei davon, die sie in
    /// umgekehrter Reihenfolge holen, geraten in einen Deadlock: Jeder hält eins und wartet auf das andere. Mit dem
    /// Banker-Algorithmus kommt es nicht dazu, weil der zweite sein erstes Betriebsmittel dann gar nicht erst bekommt.
    /// </summary>
    public class GrabberProcess : Process
    {
        public const int WorkSteps = 20;

        private readonly string first, second;
        private readonly int[] holding; // mit dem Gegenüber geteilt: wie viele schon ihr erstes Betriebsmittel haben

        public GrabberProcess(string name, string first, string second, int[] holding)
        {
            Name = name;
            this.first = first;
            this.second = second;
            this.holding = holding;
        }

        public override void Run()
        {
            OS.Locks.Claim(Id, first, 1);
            OS.Locks.Claim(Id, second, 1);
            Output = "will " + first;
            while (!OS.Locks.Request(Id, first, 1)) Yield();
            holding[0]++;
            Output = "hält " + first + ", will " + second;
            // Warten, bis auch das Gegenüber sein erstes hat: So entsteht der Deadlock bei jeder Strategie des Schedulers.
            // Mit Banker bekommt das Gegenüber seins nicht, deshalb nur eine Weile.
            for (int i = 0; i < 10 && holding[0] < 2; i++) Yield();
            while (!OS.Locks.Request(Id, second, 1)) Yield();
            for (int i = 1; i <= WorkSteps; i++)
            {
                Output = "hält beide, Schritt " + i + " von " + WorkSteps;
                Yield();
            }
            OS.Locks.Release(Id, second, 1);
            OS.Locks.Release(Id, first, 1);
            Output = "fertig";
        }
    }

    /// <summary>
    /// Erzeuger und Verbraucher (VIB-8): zwei Erzeuger, ein Verbraucher, ein Puffer für vier Werte. Die Semaphore frei
    /// zählt die leeren Plätze, belegt die vollen, der Mutex puffer schützt den Platz, auf den gerade geschrieben wird.
    /// Der Verbraucher prüft, dass jeder Wert genau einmal ankommt.
    /// </summary>
    public class ProdCons
    {
        public const int Size = 4, PerProducer = 50, Total = 2 * PerProducer;

        /// <summary>Der zuletzt gestartete Lauf, für den Befehl prodcons und den Selbsttest.</summary>
        public static ProdCons Last;

        // Bleiben über alle Läufe dieselben, damit locks sie nicht mit jedem Lauf einmal mehr zeigt.
        private static Mutex guard;
        private static Semaphore empty, full;

        public readonly Mutex Guard;
        public readonly Semaphore Empty, Full;
        public readonly int[] Buffer = new int[Size];
        public int WriteAt, ReadAt;
        public readonly Process[] Workers = new Process[3];

        public ProdCons()
        {
            if (guard == null)
            {
                guard = new Mutex("puffer");
                empty = new Semaphore("frei", Size);
                full = new Semaphore("belegt", 0);
            }
            // Ein neuer Lauf beginnt erst, wenn der vorige vorbei ist (Running). Dann nutzt niemand die drei mehr.
            guard.Owner = Mutex.Nobody;
            guard.Waiting.Clear();
            empty.Count = Size;
            empty.Waiting.Clear();
            full.Count = 0;
            full.Waiting.Clear();
            Guard = guard;
            Empty = empty;
            Full = full;
            Workers[0] = new ProducerProcess(this, "erzeuger1", 1);
            Workers[1] = new ProducerProcess(this, "erzeuger2", PerProducer + 1);
            Workers[2] = new ConsumerProcess(this);
            Last = this;
        }

        /// <summary>true: Einer der drei Prozesse lebt noch.</summary>
        public bool Running
        {
            get
            {
                for (int i = 0; i < Workers.Length; i++)
                    if (Workers[i].Id != 0 && OS.Processes.Get(Workers[i].Id) != null && Workers[i].State != ProcessState.Terminated) return true;
                return false;
            }
        }
    }

    public class ProducerProcess : Process
    {
        private readonly ProdCons d;
        private readonly int first;

        public ProducerProcess(ProdCons d, string name, int first) { this.d = d; this.first = first; Name = name; }

        public override void Run()
        {
            for (int i = 0; i < ProdCons.PerProducer; i++)
            {
                while (!d.Empty.Wait(Id)) Yield();
                while (!d.Guard.Lock(Id)) Yield();
                d.Buffer[d.WriteAt] = first + i;
                // Mitten im Schreiben ist der andere Erzeuger dran. Ohne den Mutex schriebe er auf denselben Platz.
                Yield();
                d.WriteAt = (d.WriteAt + 1) % ProdCons.Size;
                d.Guard.Unlock(Id);
                d.Full.Signal();
                Output = (i + 1) + " von " + ProdCons.PerProducer + " erzeugt";
                Yield();
            }
        }
    }

    public class ConsumerProcess : Process
    {
        private readonly ProdCons d;

        /// <summary>Wie oft jeder Wert ankam, Index 1 bis ProdCons.Total.</summary>
        public readonly int[] Seen = new int[ProdCons.Total + 1];
        public int Received;

        public ConsumerProcess(ProdCons d) { this.d = d; Name = "verbrauch"; }

        public override void Run()
        {
            while (Received < ProdCons.Total)
            {
                while (!d.Full.Wait(Id)) Yield();
                while (!d.Guard.Lock(Id)) Yield();
                int value = d.Buffer[d.ReadAt];
                d.ReadAt = (d.ReadAt + 1) % ProdCons.Size;
                d.Guard.Unlock(Id);
                d.Empty.Signal();
                if (value >= 1 && value <= ProdCons.Total) Seen[value]++;
                Received++;
                Output = Received + " von " + ProdCons.Total + " empfangen";
                // Langsamer als die Erzeuger, damit der Puffer voll wird und sie warten müssen.
                Yield();
                Yield();
            }
            Output = Missing == 0 && Doubled == 0 ? "alle " + ProdCons.Total + " Werte genau einmal empfangen"
                : Missing + " Werte fehlen, " + Doubled + " kamen doppelt";
        }

        public int Missing { get { int n = 0; for (int i = 1; i <= ProdCons.Total; i++) if (Seen[i] == 0) n++; return n; } }
        public int Doubled { get { int n = 0; for (int i = 1; i <= ProdCons.Total; i++) if (Seen[i] > 1) n++; return n; } }
    }

    /// <summary>Prozess ohne eigenes Programm für memdemo (VIB-7): Er hat nur Speicher, mit dem die Shell vorführt.</summary>
    public class DemoProcess : Process
    {
        public DemoProcess(string name) { Name = name; }

        public override bool Passive { get { return true; } }
    }
}
