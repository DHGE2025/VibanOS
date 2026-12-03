using System.Collections.Generic;

namespace VibanOS.Processes
{
    /// <summary>Austauschbare Scheduling-Strategie (VIB-15).</summary>
    public interface IScheduler
    {
        string Name { get; }

        /// <summary>Wählt aus den bereiten Prozessen (nie leer) den nächsten aus.</summary>
        Process PickNext(List<Process> ready);
    }

    /// <summary>Round Robin: Jeder Prozess bekommt Quantum Schritte, dann ist der nächste dran.</summary>
    public class RoundRobinScheduler : IScheduler
    {
        public int Quantum = 1;
        private int lastId = -1;
        private int used;

        public string Name { get { return "Round Robin"; } }

        public Process PickNext(List<Process> ready)
        {
            Process next = null;
            for (int i = 0; i < ready.Count; i++)
            {
                if (ready[i].Id == lastId && used < Quantum) { used++; return ready[i]; }
                if (next == null && ready[i].Id > lastId) next = ready[i];
            }
            if (next == null) next = ready[0];
            lastId = next.Id;
            used = 1;
            return next;
        }
    }

    /// <summary>FCFS und SJF lassen einen Prozess bis zum Blockieren oder Beenden an der Reihe.</summary>
    public class NonPreemptiveScheduler : IScheduler
    {
        private readonly bool shortestFirst;
        private Process last;
        private long lastOrder;

        public NonPreemptiveScheduler(bool shortestFirst) { this.shortestFirst = shortestFirst; }

        public string Name { get { return shortestFirst ? "SJF" : "FCFS"; } }

        public Process PickNext(List<Process> ready)
        {
            Process next = ready[0];
            foreach (Process process in ready)
            {
                if (process == last && process.ReadyOrder == lastOrder) return process;
                if (ComesBefore(process, next)) next = process;
            }
            // Fenster haben keinen eigenen Code, der fertig werden könnte.
            last = next.Passive ? null : next;
            lastOrder = next.ReadyOrder;
            return next;
        }

        private bool ComesBefore(Process a, Process b)
        {
            if (a.Passive != b.Passive) return !a.Passive;
            if (shortestFirst)
            {
                int first = a.EstimatedSteps > 0 ? a.EstimatedSteps : int.MaxValue;
                int second = b.EstimatedSteps > 0 ? b.EstimatedSteps : int.MaxValue;
                if (first != second) return first < second;
            }
            return a.ReadyOrder < b.ReadyOrder;
        }
    }

    public class PriorityScheduler : IScheduler
    {
        private const int AgeStep = 4;
        internal const int AgeLimit = 24;
        public string Name { get { return "Prioritäten"; } }

        public Process PickNext(List<Process> ready)
        {
            Process next = ready[0];
            foreach (Process process in ready)
            {
                long score = EffectivePriority(process);
                long best = EffectivePriority(next);
                if (score > best || (score == best && process.ReadyOrder < next.ReadyOrder)) next = process;
            }
            return next;
        }

        private static long EffectivePriority(Process process)
        {
            // Nach 24 Warteschritten geht die längste Wartezeit vor jeder eingestellten Priorität.
            if (process.ReadyWaitSteps >= AgeLimit) return (long)int.MaxValue + process.ReadyWaitSteps;
            return (long)process.Priority + process.ReadyWaitSteps / AgeStep;
        }
    }
}
