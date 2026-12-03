using System.Collections.Generic;
using VibanOS.Core;
using VibanOS.Processes;

namespace VibanOS.Cli.Commands
{
    public class SchedCommand : Command
    {
        public override string Name { get { return "sched"; } }
        public override string Usage { get { return "sched [fcfs|sjf|rr|prio]"; } }
        public override string Description { get { return "Scheduling-Strategie anzeigen oder wechseln"; } }

        public override void Execute(string[] args, Shell shell)
        {
            ProcessManager manager = OS.Processes;
            if (args.Length == 1)
            {
                switch (args[0])
                {
                    case "fcfs": manager.Scheduler = new NonPreemptiveScheduler(false); break;
                    case "sjf": manager.Scheduler = new NonPreemptiveScheduler(true); break;
                    case "rr": manager.Scheduler = new RoundRobinScheduler { Quantum = manager.Quantum }; break;
                    case "prio": manager.Scheduler = new PriorityScheduler(); break;
                    default: shell.Error("Aufruf: " + Usage); return;
                }
                OS.Changed = true;
            }
            else if (args.Length != 0) { shell.Error("Aufruf: " + Usage); return; }
            shell.WriteLine("Strategie: " + manager.Scheduler.Name + ", RR-Quantum: " + manager.Quantum + " Schritte");
        }
    }

    public class QuantumCommand : Command
    {
        public override string Name { get { return "quantum"; } }
        public override string Usage { get { return "quantum <ticks>"; } }
        public override string Description { get { return "Zeitscheibe für Round Robin setzen"; } }

        public override void Execute(string[] args, Shell shell)
        {
            if (args.Length != 1 || !int.TryParse(args[0], out int steps) || steps < 1)
            {
                shell.Error("Das Quantum muss eine positive ganze Zahl sein. Aufruf: " + Usage);
                return;
            }
            OS.Processes.SetQuantum(steps);
            shell.WriteLine("RR-Quantum: " + steps + " Schritte");
        }
    }

    public class NiceCommand : ProcessCommand
    {
        public override string Name { get { return "nice"; } }
        public override string Usage { get { return "nice <pid> <priorität>"; } }
        public override string Description { get { return "Priorität setzen (höhere Zahl hat Vorrang)"; } }

        public override void Execute(string[] args, Shell shell)
        {
            if (args.Length != 2 || !int.TryParse(args[1], out int priority))
            { shell.Error("Aufruf: " + Usage); return; }
            Process process = Target(args, shell);
            if (process == null) return;
            process.Priority = priority;
            OS.Changed = true;
            shell.WriteLine("Priorität von PID " + process.Id + ": " + priority);
        }
    }

    public class SchedStatCommand : Command
    {
        public override string Name { get { return "schedstat"; } }
        public override string Description { get { return "Warte-, Durchlauf- und Antwortzeiten der Prozesse"; } }

        public override void Execute(string[] args, Shell shell)
        {
            shell.WriteLine(SchedulingColumns.Row("PID  NAME", "WARTEN", "DURCHLAUF", "ANTWORT"), LineStyle.Muted);
            List<Process> processes = OS.Processes.All;
            foreach (Process process in processes)
            {
                string name = Text.Pad(process.Id.ToString(), 5) + process.Name;
                shell.WriteLine(SchedulingColumns.Row(name, process.WaitSteps.ToString(),
                    process.TurnaroundSteps?.ToString() ?? "-", process.ResponseSteps?.ToString() ?? "-"));
            }
            shell.WriteLine(SchedulingColumns.Averages("Durchschnitt", processes));
            shell.WriteLine("Angaben in Schritten. '-' bedeutet: noch kein Messwert.", LineStyle.Muted);
        }
    }

    public class SchedTestCommand : Command
    {
        // Die drei Aufträge werden nur gezählt. Sie belegen keine Prozesse oder Speicher des laufenden Systems.
        private class TestJob : Process
        {
            public TestJob(int id, int steps, int priority)
            {
                Id = id;
                ReadyOrder = id;
                EstimatedSteps = steps;
                Priority = priority;
            }
        }

        public override string Name { get { return "schedtest"; } }
        public override string Description { get { return "Alle Strategien mit denselben drei Aufträgen vergleichen"; } }

        public override void Execute(string[] args, Shell shell)
        {
            int quantum = OS.Processes.Quantum;
            shell.WriteLine("Drei Aufträge ab Schritt 0: Dauer 8/2/4, Priorität 1/2/9.");
            shell.WriteLine("Durchschnitt in Schritten, Round Robin mit Quantum " + quantum + ".", LineStyle.Muted);
            shell.WriteLine(SchedulingColumns.Row("STRATEGIE", "WARTEN", "DURCHLAUF", "ANTWORT"), LineStyle.Muted);
            Compare(new NonPreemptiveScheduler(false), shell);
            Compare(new NonPreemptiveScheduler(true), shell);
            Compare(new RoundRobinScheduler { Quantum = quantum }, shell);
            Compare(new PriorityScheduler(), shell);
        }

        private static void Compare(IScheduler scheduler, Shell shell)
        {
            var jobs = new List<Process> { new TestJob(1, 8, 1), new TestJob(2, 2, 2), new TestJob(3, 4, 9) };
            var ready = new List<Process>(jobs);
            long slot = 0;
            while (ready.Count > 0)
            {
                Process next = ProcessManager.PickForStep(scheduler, ready, slot);
                next.Steps++;
                slot++;
                if (next.Steps == next.EstimatedSteps)
                {
                    next.EndTick = slot;
                    ready.Remove(next);
                }
            }
            shell.WriteLine(SchedulingColumns.Averages(scheduler.Name, jobs));
        }
    }

    internal static class SchedulingColumns
    {
        public static string Row(string label, string wait, string turnaround, string response)
        {
            return Text.Pad(label, 17) + Text.PadLeft(wait, 8) + Text.PadLeft(turnaround, 12) + Text.PadLeft(response, 9);
        }

        public static string Averages(string label, List<Process> processes)
        {
            long wait = 0, turnaround = 0, response = 0;
            int finished = 0, started = 0;
            foreach (Process process in processes)
            {
                wait += process.WaitSteps;
                if (process.TurnaroundSteps is long elapsed) { turnaround += elapsed; finished++; }
                if (process.ResponseSteps is long first) { response += first; started++; }
            }
            return Row(label, Average(wait, processes.Count), Average(turnaround, finished), Average(response, started));
        }

        private static string Average(long total, int count)
        {
            if (count == 0) return "-";
            long tenths = total * 10 / count;
            return (tenths / 10) + "," + (tenths % 10);
        }
    }
}
