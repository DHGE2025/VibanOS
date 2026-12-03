using System;
using System.Collections.Generic;
using VibanOS.Core;

namespace VibanOS.Processes
{
    /// <summary>Prozessliste und Scheduler-Schleife (VIB-3). Den Wechsel zwischen Kernel und Prozess erledigt Context.</summary>
    public class ProcessManager
    {
        public readonly List<Process> All = new List<Process>();
        public IScheduler Scheduler = new RoundRobinScheduler();
        public int Quantum { get; private set; } = 1;

        public void SetQuantum(int steps)
        {
            Quantum = steps;
            if (Scheduler is RoundRobinScheduler roundRobin) roundRobin.Quantum = steps;
        }

        /// <summary>
        /// So viele Prozesse gibt es höchstens zugleich, beendete in der Liste zählen mit. Jeder laufende hat einen
        /// Thread mit eigenem Stack, und COSMOS verwaltet höchstens 256 Threads: Darüber kennt der Garbage Collector
        /// die Stacks nicht mehr.
        /// </summary>
        public const int MaxProcesses = 64;

        /// <summary>
        /// Zeitscheibe in Timer-Interrupts (VIB-14), 0: aus. Ist sie an, kehrt Yield sofort zurück, bis der Prozess so
        /// viele Interrupts lang an der CPU war, erst dann ist der Nächste dran. Mitten im Code unterbrochen wird er nie.
        /// </summary>
        public int Slice;

        /// <summary>Längste Zeitscheibe: So lange steht die Oberfläche höchstens, während ein Prozess rechnet.</summary>
        public const int MaxSlice = 10;

        /// <summary>Der Prozess, der gerade die CPU hat. null bedeutet: Kernel bzw. Shell.</summary>
        public Process Current;

        private readonly List<Process> ready = new List<Process>();
        // Mit kill entfernte Prozesse, deren Programm noch mitten im Lauf wartet. Tick baut ihren Stack ab.
        private readonly List<Process> dying = new List<Process>();
        private int nextId = 1;
        private long tick;
        private long readyOrder;
        private long sliceStart; // Stand des Timers, als der laufende Prozess die CPU bekam

        /// <summary>
        /// Nimmt einen Prozess auf und gibt ihm eine erste Speicherseite. null: Der Speicher ist voll, oder die
        /// Liste hat schon MaxProcesses Einträge.
        /// </summary>
        public Process Start(Process process)
        {
            if (All.Count >= MaxProcesses) return null;
            process.Id = nextId++;
            if (OS.Memory.AllocatePage(process.Id) < 0) return null;
            process.StartTime = DateTime.Now;
            process.ArrivalTick = tick;
            QueueReady(process);
            // Besitzer ist, wer den Prozess startet: der gerade laufende Prozess, sonst der angemeldete Nutzer.
            if (Current != null) process.Owner = Current.Owner;
            else if (OS.Users.Current != null) process.Owner = OS.Users.Current.Name;
            All.Add(process);
            OS.Changed = true;
            return process;
        }

        public Process Get(int id)
        {
            int i = IndexOf(id);
            return i < 0 ? null : All[i];
        }

        private int IndexOf(int id)
        {
            for (int i = 0; i < All.Count; i++)
                if (All[i].Id == id) return i;
            return -1;
        }

        /// <summary>Beendet einen Prozess und entfernt ihn aus der Liste.</summary>
        public bool Kill(int id)
        {
            Process p = Get(id);
            if (p == null) return false;
            p.State = ProcessState.Terminated;
            RecordEnd(p);
            p.Mailbox.Close();
            Release(id);
            All.RemoveAt(IndexOf(id));
            if (p.Context != null) dying.Add(p);
            OS.Changed = true;
            return true;
        }

        /// <summary>
        /// Der laufende Prozess gibt die CPU ab: Sein Stack und seine Register bleiben stehen, der Kernel läuft
        /// weiter. Yield kehrt zurück, sobald der Scheduler den Prozess wieder wählt. Ist er dann beendet (kill,
        /// Signal Term, exit), wirft Yield ProcessKilled und baut so seinen Stack ab. Aus dem Kernel oder der
        /// Shell aufgerufen, tut Yield nichts.
        /// </summary>
        public void Yield()
        {
            Process p = Current;
            if (p == null) return;
            // Nur mit echtem Timer: Ohne ihn liefe die Uhr nicht weiter, solange der Prozess rechnet, und er gäbe nie ab.
            if (Slice > 0 && OS.Interrupts.TimerRunning && p.State == ProcessState.Running && !p.Stopped
                && OS.Interrupts.TimerTicks - sliceStart < Slice) return;
            if (p.State != ProcessState.Terminated) p.Context.SwitchToKernel();
            if (p.State == ProcessState.Terminated) p.Context.Unwind();
        }

        /// <summary>
        /// Blockiert einen Prozess: Er bekommt die CPU nicht mehr, bis ihn Unblock weckt. Blockiert sich der
        /// laufende Prozess selbst, gibt er sie sofort ab, und Block kehrt erst nach dem Wecken zurück. Wer so
        /// auf etwas wartet (Sperre, Nachricht), prüft danach erneut, ob es da ist. false: Er war beendet oder schon
        /// blockiert. Der laufende Prozess gibt die CPU auch dann ab, sonst drehte sich seine Warteschleife für immer.
        /// </summary>
        public bool Block(Process p)
        {
            bool changed = p.State != ProcessState.Terminated && p.State != ProcessState.Blocked;
            if (changed)
            {
                p.State = ProcessState.Blocked;
                OS.Changed = true;
            }
            if (p == Current) Yield();
            return changed;
        }

        /// <summary>Weckt einen blockierten Prozess, er ist danach wieder bereit. false: Er war nicht blockiert.</summary>
        public bool Unblock(Process p)
        {
            if (p.State != ProcessState.Blocked) return false;
            p.State = ProcessState.Ready;
            QueueReady(p);
            OS.Changed = true;
            return true;
        }

        internal void QueueReady(Process process)
        {
            process.ReadyOrder = readyOrder++;
            process.ReadyWaitSteps = 0;
        }

        internal void RecordEnd(Process process)
        {
            if (process.EndTick >= 0) return;
            process.EndTick = tick;
            // Jedes Ende kommt genau einmal hier vorbei: von selbst, mit einem Fehler, durch kill, Signal Term oder exit.
            if (!process.Quiet)
                Notifications.ShowAll(Text.HasPrefix(process.Output, "Abbruch:") ? "Prozess abgebrochen" : "Prozess beendet",
                    process.Name + " (PID " + process.Id + ")");
        }

        /// <summary>
        /// Gibt genau einem bereiten Prozess die CPU, bis er sie abgibt. Das ist ein echter Kontextwechsel: Der
        /// Kernel bleibt hier stehen, der Prozess läuft auf seinem eigenen Stack weiter. false: Es gab keinen Wechsel,
        /// weil keiner bereit war oder der gewählte kein Programm hat (Process.Passive).
        /// </summary>
        public bool Tick()
        {
            Reap();
            long slot = tick++;
            ready.Clear();
            for (int i = 0; i < All.Count; i++)
                if (All[i].State == ProcessState.Ready && !All[i].Stopped) ready.Add(All[i]);
            if (ready.Count == 0) return false;

            Process next = PickForStep(Scheduler, ready, slot);

            Current = next;
            next.State = ProcessState.Running;
            sliceStart = OS.Interrupts.Now;
            if (!next.Passive) Context.SwitchTo(next);
            Current = null;
            next.Steps++;
            if (next.State == ProcessState.Running) next.State = ProcessState.Ready;
            if (next.State == ProcessState.Terminated)
            {
                RecordEnd(next);
                Release(next.Id);
            }
            return !next.Passive;
        }

        // Dieselbe Zeiterfassung läuft auch mit der festen Last von schedtest.
        internal static Process PickForStep(IScheduler scheduler, List<Process> ready, long slot)
        {
            Process next = scheduler.PickNext(ready);
            foreach (Process process in ready)
            {
                if (process == next) continue;
                process.WaitSteps++;
                process.ReadyWaitSteps++;
            }
            if (next.FirstRunTick < 0) next.FirstRunTick = slot;
            next.ReadyWaitSteps = 0;
            return next;
        }

        // Ein Prozess, der beendet wurde, während sein Programm mitten im Lauf wartete, hat noch einen Stack mit
        // seiner Aufrufkette. Er bekommt die CPU ein letztes Mal: Yield wirft dort ProcessKilled, seine finally-Blöcke
        // laufen, und sein Kontext wird für den nächsten Prozess frei. Das geschieht hier und nicht in Kill, weil nur
        // der Kernel die CPU vergibt und Kill auch aus einem Prozess heraus aufgerufen werden kann.
        private void Reap()
        {
            for (int i = 0; i < All.Count; i++)
                if (All[i].State == ProcessState.Terminated) Reap(All[i]);
            for (int i = 0; i < dying.Count; i++) Reap(dying[i]);
            dying.Clear();
        }

        private void Reap(Process p)
        {
            RecordEnd(p);
            p.Mailbox.Close();
            if (p.Context == null) return;
            Current = p; // Solange er abbaut, hat er die CPU. Wartet sein Aufräumcode noch einmal, bleibt er dort stehen.
            Context.SwitchTo(p);
            Current = null;
            Release(p.Id); // Was sein Aufräumcode noch angefordert hat, gäbe sonst niemand mehr frei.
        }

        /// <summary>Gibt frei, was ein beendeter Prozess hält: Speicher, Sperren, Betriebsmittel, Plätze in Warteschlangen.</summary>
        internal void Release(int id)
        {
            OS.Memory.FreeAll(id);
            OS.Locks.ReleaseAll(id);
        }
    }
}
