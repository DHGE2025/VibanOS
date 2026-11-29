using System.Collections.Generic;
using VibanOS.Core;
using VibanOS.Processes;
using VibanOS.Sync;

namespace VibanOS.Cli.Commands
{
    /// <summary>Alle Sperren, Semaphoren und Betriebsmittel mit Besitzer und Warteschlange (VIB-8).</summary>
    public class LocksCommand : Command
    {
        public override string Name { get { return "locks"; } }
        public override string Description { get { return "Sperren, Semaphoren und Betriebsmittel mit Besitzer und Warteschlange"; } }

        public override void Execute(string[] args, Shell shell)
        {
            LockTable t = OS.Locks;
            shell.WriteLine("NAME      ART             STAND                      WARTEND", LineStyle.Muted);
            for (int i = 0; i < t.Resources.Count; i++)
            {
                Resource r = t.Resources[i];
                string held = "", waiting = "";
                for (int j = 0; j < r.Shares.Count; j++)
                {
                    Share s = r.Shares[j];
                    if (s.Held > 0) held += (held == "" ? "" : ", ") + Unit(s.Pid, s.Held);
                    if (s.Wanted > 0) waiting += (waiting == "" ? "" : ", ") + Unit(s.Pid, s.Wanted);
                }
                Row(shell, r.Name, "Betriebsmittel", r.Available + " von " + r.Total + " frei" + (held == "" ? "" : ", hält " + held), waiting);
            }
            for (int i = 0; i < t.Mutexes.Count; i++)
            {
                Mutex m = t.Mutexes[i];
                Row(shell, m.Name, "Mutex", m.Owner == Mutex.Nobody ? "frei" : "gehört " + m.Owner, Pids(m.Waiting));
            }
            for (int i = 0; i < t.Semaphores.Count; i++)
                Row(shell, t.Semaphores[i].Name, "Semaphore", "Zähler " + t.Semaphores[i].Count, Pids(t.Semaphores[i].Waiting));
            shell.WriteLine("Banker-Algorithmus " + (t.Banker ? "an" : "aus") + ". 'deadlock check' sucht einen Deadlock.", LineStyle.Muted);
        }

        private static void Row(Shell shell, string name, string kind, string state, string waiting)
        {
            shell.WriteLine(Text.Pad(name, 10) + Text.Pad(kind, 16) + Text.Pad(state, 27) + (waiting == "" ? "-" : waiting));
        }

        private static string Unit(int pid, int count) { return count == 1 ? pid.ToString() : pid + " (" + count + ")"; }

        private static string Pids(List<int> pids)
        {
            string s = "";
            for (int i = 0; i < pids.Count; i++) s += (i > 0 ? ", " : "") + pids[i];
            return s;
        }
    }

    /// <summary>Deadlock vorführen und suchen (VIB-8).</summary>
    public class DeadlockCommand : Command
    {
        public override string Name { get { return "deadlock"; } }
        public override string Usage { get { return "deadlock demo|check"; } }
        public override string Description { get { return "Deadlock vorführen (demo) oder suchen (check)"; } }

        public override void Execute(string[] args, Shell shell)
        {
            string what = args.Length == 1 ? args[0] : "";
            if (what == "demo") Demo(shell);
            else if (what == "check") Check(shell);
            else shell.Error("Aufruf: " + Usage);
        }

        private static void Demo(Shell shell)
        {
            if (OS.Processes.All.Count + 2 > ProcessManager.MaxProcesses) { shell.Error("Zu viele Prozesse für die Vorführung."); return; }
            int[] holding = new int[1];
            Process a = OS.Processes.Start(new GrabberProcess("deadlock1", "drucker", "datei", holding));
            Process b = a == null ? null : OS.Processes.Start(new GrabberProcess("deadlock2", "datei", "drucker", holding));
            if (b == null)
            {
                if (a != null) OS.Processes.Kill(a.Id);
                shell.Error("Speicher voll: Für die Prozesse ist kein Rahmen frei.");
                return;
            }
            shell.WriteLine("Prozess " + a.Id + " holt erst drucker, dann datei. Prozess " + b.Id + " holt erst datei, dann drucker.");
            shell.WriteLine(OS.Locks.Banker
                ? "Der Banker-Algorithmus ist an: Er lässt Prozess " + b.Id + " warten, bis beides frei ist. 'ps' zeigt den Verlauf."
                : "Ohne Schutz hält gleich jeder eins und wartet auf das andere. 'deadlock check' findet das, 'banker on' verhindert es.", LineStyle.Muted);
        }

        private static void Check(Shell shell)
        {
            List<WaitEdge> cycle = OS.Locks.FindDeadlock();
            if (cycle.Count == 0) { shell.WriteLine("Kein Deadlock: Jeder wartende Prozess kann irgendwann weitermachen."); return; }
            shell.Error("Deadlock zwischen " + cycle.Count + " Prozessen:");
            for (int i = 0; i < cycle.Count; i++)
                shell.WriteLine("  " + Describe(cycle[i].Pid) + " wartet auf " + cycle[i].On + ", gehalten von " + Describe(cycle[i].Holder));
            shell.WriteLine("'kill <pid>' beendet einen davon und gibt frei, was er hält.", LineStyle.Muted);
        }

        private static string Describe(int pid)
        {
            Process p = OS.Processes.Get(pid);
            return "Prozess " + pid + (p == null ? "" : " (" + p.Name + ")");
        }
    }

    /// <summary>Banker-Algorithmus ein- und ausschalten (VIB-8).</summary>
    public class BankerCommand : Command
    {
        public override string Name { get { return "banker"; } }
        public override string Usage { get { return "banker on|off"; } }
        public override string Description { get { return "Deadlock-Vermeidung mit dem Banker-Algorithmus ein- und ausschalten"; } }

        public override void Execute(string[] args, Shell shell)
        {
            string what = args.Length == 1 ? args[0] : "";
            if (what != "on" && what != "off")
            {
                if (args.Length == 0) shell.WriteLine("Banker-Algorithmus " + (OS.Locks.Banker ? "an." : "aus."));
                else shell.Error("Aufruf: " + Usage);
                return;
            }
            OS.Locks.Banker = what == "on";
            shell.WriteLine(OS.Locks.Banker
                ? "Banker-Algorithmus an: Ein Betriebsmittel gibt es nur, wenn danach jeder Prozess noch fertig werden kann."
                : "Banker-Algorithmus aus: Wer ein freies Betriebsmittel anfordert, bekommt es.");
        }
    }

    /// <summary>Erzeuger/Verbraucher mit Semaphoren und Mutex starten (VIB-8).</summary>
    public class ProdconsCommand : Command
    {
        public override string Name { get { return "prodcons"; } }
        public override string Description { get { return "Erzeuger/Verbraucher mit Semaphoren vorführen"; } }

        public override void Execute(string[] args, Shell shell)
        {
            if (ProdCons.Last != null && ProdCons.Last.Running) { shell.Error("prodcons läuft noch. 'ps' zeigt den Stand."); return; }
            if (OS.Processes.All.Count + 3 > ProcessManager.MaxProcesses) { shell.Error("Zu viele Prozesse für die Vorführung."); return; }
            ProdCons d = new ProdCons();
            for (int i = 0; i < d.Workers.Length; i++)
                if (OS.Processes.Start(d.Workers[i]) == null)
                {
                    for (int j = 0; j < i; j++) OS.Processes.Kill(d.Workers[j].Id);
                    shell.Error("Speicher voll: Für die Prozesse ist kein Rahmen frei.");
                    return;
                }
            shell.WriteLine("Prozesse " + d.Workers[0].Id + " und " + d.Workers[1].Id + " erzeugen je " + ProdCons.PerProducer + " Werte, Prozess "
                + d.Workers[2].Id + " verbraucht sie. Puffer für " + ProdCons.Size + " Werte, 'locks' zeigt Semaphoren und Mutex.");
        }
    }
}
