using System;
using System.Collections.Generic;
using VibanOS.Core;
using VibanOS.Processes;

namespace VibanOS.Sync
{
    /// <summary>
    /// Sperre für eine gemeinsam genutzte Ressource (VIB-8). Ist sie belegt, wird der Prozess
    /// blockiert und wartet in der Warteschlange. Ein Prozess wartet mit while (!mutex.Lock(Id)) Yield();
    /// und läuft dahinter weiter, sobald er die Sperre hat. Jede Sperre steht in OS.Locks: Endet ihr Besitzer,
    /// gibt LockTable.ReleaseAll sie frei.
    /// </summary>
    public class Mutex
    {
        public const int Nobody = -1;

        public readonly string Name;
        public int Owner = Nobody;
        public readonly List<int> Waiting = new List<int>();

        public Mutex(string name) { Name = name; OS.Locks.Mutexes.Add(this); }

        /// <summary>true: Sperre erhalten. false: Prozess wurde blockiert und wartet.</summary>
        public bool Lock(int pid)
        {
            if (Owner != Nobody && !Alive(Owner)) Unlock(Owner); // Der Besitzer wurde beendet, ohne freizugeben.
            if (Owner == Nobody || Owner == pid) { Owner = pid; return true; }
            if (!Waiting.Contains(pid)) Waiting.Add(pid);
            SetState(pid, ProcessState.Blocked);
            return false;
        }

        /// <summary>Gibt die Sperre frei und reicht sie an den ersten Wartenden weiter, den es noch gibt.</summary>
        public void Unlock(int pid)
        {
            if (Owner != pid) return;
            Owner = WakeFirst(Waiting);
        }

        /// <summary>Weckt den ersten noch lebenden Prozess der Warteschlange. Rückgabe: seine ID oder Nobody.</summary>
        internal static int WakeFirst(List<int> waiting)
        {
            while (waiting.Count > 0)
            {
                int pid = waiting[0];
                waiting.RemoveAt(0);
                if (!Alive(pid)) continue; // Beendete Prozesse überspringen, sonst bekäme ein toter Prozess die Sperre.
                SetState(pid, ProcessState.Ready);
                return pid;
            }
            return Nobody;
        }

        internal static bool Alive(int pid)
        {
            Process p = OS.Processes.Get(pid);
            return p != null && p.State != ProcessState.Terminated;
        }

        internal static void SetState(int pid, ProcessState state)
        {
            if (Alive(pid)) OS.Processes.Get(pid).State = state;
        }
    }

    /// <summary>Zählende Semaphore (VIB-8). Ein Prozess wartet mit while (!semaphore.Wait(Id)) Yield();</summary>
    public class Semaphore
    {
        public readonly string Name;
        public int Count;
        public readonly List<int> Waiting = new List<int>();

        public Semaphore(string name, int count) { Name = name; Count = count; OS.Locks.Semaphores.Add(this); }

        /// <summary>true: durchgelassen. false: Prozess wurde blockiert und wartet.</summary>
        public bool Wait(int pid)
        {
            if (Count > 0) { Count--; return true; }
            if (!Waiting.Contains(pid)) Waiting.Add(pid);
            Mutex.SetState(pid, ProcessState.Blocked);
            return false;
        }

        public void Signal()
        {
            // Immer zählen: Der geweckte Prozess holt sich die Freigabe mit seinem nächsten Wait selbst ab.
            Count++;
            Mutex.WakeFirst(Waiting);
        }
    }

    /// <summary>Ein benanntes Betriebsmittel mit einer festen Zahl von Einheiten, etwa der Drucker (VIB-8).</summary>
    public class Resource
    {
        public readonly string Name;
        public readonly int Total;

        /// <summary>Je Prozess, der es hält, anfordert oder für den Banker-Algorithmus angemeldet hat, ein Eintrag.</summary>
        public readonly List<Share> Shares = new List<Share>();

        public Resource(string name, int total) { Name = name; Total = total; }

        public int Available
        {
            get
            {
                int free = Total;
                for (int i = 0; i < Shares.Count; i++) free -= Shares[i].Held;
                return free;
            }
        }

        public Share Of(int pid, bool create)
        {
            for (int i = 0; i < Shares.Count; i++)
                if (Shares[i].Pid == pid) return Shares[i];
            if (!create) return null;
            Share s = new Share();
            s.Pid = pid;
            Shares.Add(s);
            return s;
        }
    }

    /// <summary>Was ein Prozess von einem Betriebsmittel hält (Held), höchstens braucht (Claim) und gerade will (Wanted).</summary>
    public class Share
    {
        public int Pid, Held, Claim, Wanted;
    }

    /// <summary>Eine Kante im Wartet-auf-Graphen: Pid wartet auf On, das Holder hält.</summary>
    public class WaitEdge
    {
        public int Pid, Holder;
        public string On;
    }

    /// <summary>
    /// Verzeichnis aller Sperren, Semaphoren und Betriebsmittel (VIB-8). Endet ein Prozess, gibt ReleaseAll frei, was er
    /// hält, und streicht ihn aus allen Warteschlangen. Dazu die Deadlock-Erkennung und der Banker-Algorithmus.
    /// Ein Prozess fordert ein Betriebsmittel so an: while (!OS.Locks.Request(Id, "drucker", 1)) Yield();
    /// </summary>
    public class LockTable
    {
        public readonly List<Mutex> Mutexes = new List<Mutex>();
        public readonly List<Semaphore> Semaphores = new List<Semaphore>();
        public readonly List<Resource> Resources = new List<Resource>();

        private bool banker;

        /// <summary>Banker-Algorithmus: Eine Anforderung wird nur erfüllt, wenn danach ein sicherer Zustand bleibt.</summary>
        public bool Banker
        {
            get { return banker; }
            set
            {
                banker = value;
                WakeAll(); // Wer nur wegen des Algorithmus wartet, bekommt vielleicht jetzt, was er will.
            }
        }

        public Resource Find(string name)
        {
            for (int i = 0; i < Resources.Count; i++)
                if (Resources[i].Name == name) return Resources[i];
            return null;
        }

        private Resource Need(string name)
        {
            Resource r = Find(name);
            if (r == null) throw new ArgumentException("Kein Betriebsmittel namens " + name + ".");
            return r;
        }

        /// <summary>
        /// Meldet den Höchstbedarf eines Prozesses an. Ohne Anmeldung bekommt er mit Banker nichts. Mit Banker wird ein
        /// höherer Höchstbedarf abgelehnt, der den Zustand unsicher machte: Der Algorithmus verlässt sich darauf.
        /// </summary>
        public void Claim(int pid, string name, int max)
        {
            Resource r = Need(name);
            if (max > r.Total) throw new ArgumentException(name + " hat nur " + r.Total + " Einheiten.");
            Share s = r.Of(pid, true);
            int old = s.Claim;
            // Abgelehnt wird nur, was den Zustand erst unsicher macht. War er es schon (ohne Banker verteilt), wartet der Prozess nur.
            bool wasSafe = !banker || max <= old || Stuck(true).Count == 0;
            s.Claim = max;
            if (banker && max > old && wasSafe && Stuck(true).Count > 0)
            {
                s.Claim = old;
                throw new InvalidOperationException(name + ": Höchstbedarf " + max + " machte den Zustand unsicher.");
            }
        }

        /// <summary>
        /// Fordert count Einheiten an. true: erhalten. false: Der Prozess ist blockiert und fragt nach dem Wecken erneut.
        /// Mit Banker wartet er auch, wenn die Einheiten frei sind, der Zustand danach aber nicht mehr sicher wäre.
        /// </summary>
        public bool Request(int pid, string name, int count)
        {
            Resource r = Need(name);
            if (count < 1) throw new ArgumentException("Mindestens eine Einheit anfordern.");
            Share s = r.Of(pid, true);
            if (s.Held + count > r.Total) throw new InvalidOperationException(name + " hat nur " + r.Total + " Einheiten.");
            if (banker && s.Held + count > s.Claim)
                throw new InvalidOperationException(name + ": mehr als angemeldet (" + s.Claim + ").");
            if (count <= r.Available && (!banker || Safe(s, count)))
            {
                s.Held += count;
                s.Wanted = 0;
                OS.Changed = true;
                return true;
            }
            s.Wanted = count;
            Mutex.SetState(pid, ProcessState.Blocked);
            return false;
        }

        /// <summary>Gibt count Einheiten zurück und weckt alle Wartenden, sie fragen erneut.</summary>
        public void Release(int pid, string name, int count)
        {
            Share s = Need(name).Of(pid, false);
            if (s == null || s.Held == 0) return;
            s.Held -= Math.Min(count, s.Held);
            WakeAll();
        }

        /// <summary>Gibt alles frei, was der Prozess hält, und streicht ihn aus allen Warteschlangen. Aufruf, wenn er endet.</summary>
        public void ReleaseAll(int pid)
        {
            for (int i = 0; i < Mutexes.Count; i++)
            {
                Mutexes[i].Waiting.Remove(pid);
                Mutexes[i].Unlock(pid);
            }
            for (int i = 0; i < Semaphores.Count; i++)
            {
                // Hatte Signal ihn schon geweckt, holt er sich die Freigabe nicht mehr ab: Dann ist der Nächste dran.
                Semaphores[i].Waiting.Remove(pid);
                if (Semaphores[i].Count > 0) Mutex.WakeFirst(Semaphores[i].Waiting);
            }
            bool changed = false;
            for (int i = 0; i < Resources.Count; i++)
            {
                Share s = Resources[i].Of(pid, false);
                if (s == null) continue;
                Resources[i].Shares.Remove(s);
                changed = true; // Auch ein Höchstbedarf ohne gehaltene Einheit kann andere mit Banker warten lassen.
            }
            if (changed) WakeAll();
        }

        // Weckt alle, die auf ein Betriebsmittel warten. Mit Banker kann jede Freigabe auch eine Anforderung an ein
        // anderes Betriebsmittel sicher machen, deshalb alle und nicht nur die Wartenden des freigegebenen.
        private void WakeAll()
        {
            for (int i = 0; i < Resources.Count; i++)
                for (int j = 0; j < Resources[i].Shares.Count; j++)
                {
                    Share s = Resources[i].Shares[j];
                    Process p = OS.Processes.Get(s.Pid);
                    if (s.Wanted > 0 && p != null) OS.Processes.Unblock(p);
                }
        }

        // Banker: Bleibt der Zustand sicher, wenn s noch count Einheiten bekommt?
        private bool Safe(Share s, int count)
        {
            s.Held += count;
            bool safe = Stuck(true).Count == 0;
            s.Held -= count;
            return safe;
        }

        /// <summary>
        /// Sucht einen Deadlock über Betriebsmittel und Sperren. Leer: keiner. Sonst der Zyklus im Wartet-auf-Graphen,
        /// jede Kante sagt, wer worauf wartet und wer es hält. Semaphoren zählen nicht mit: Sie haben keinen Besitzer,
        /// freigeben darf sie jeder.
        /// </summary>
        public List<WaitEdge> FindDeadlock()
        {
            List<WaitEdge> cycle = new List<WaitEdge>();
            List<int> stuck = Stuck(false);
            if (stuck.Count == 0) return cycle;
            // Ein Prozess, der nie fertig wird, wartet auf etwas, das ein anderer solcher hält. Sonst bekäme er es, sobald
            // die übrigen fertig sind. Dieser Spur folgen, bis ein Prozess zum zweiten Mal kommt: Das ist der Zyklus.
            List<int> path = new List<int>();
            int pid = stuck[0];
            while (!path.Contains(pid))
            {
                path.Add(pid);
                WaitEdge edge = Blocker(pid, stuck);
                cycle.Add(edge);
                pid = edge.Holder;
            }
            cycle.RemoveRange(0, path.IndexOf(pid));
            return cycle;
        }

        // Worauf pid wartet und welcher der hängenden Prozesse es hält.
        private WaitEdge Blocker(int pid, List<int> stuck)
        {
            for (int j = 0; j < Nodes(false); j++)
            {
                if (Demand(j, pid, false) == 0) continue;
                for (int k = 0; k < stuck.Count; k++)
                    if (stuck[k] != pid && Held(j, stuck[k]) > 0)
                    {
                        WaitEdge edge = new WaitEdge();
                        edge.Pid = pid;
                        edge.On = NodeName(j);
                        edge.Holder = stuck[k];
                        return edge;
                    }
            }
            throw new InvalidOperationException("Prozess " + pid + " wartet auf nichts, was ein hängender Prozess hält.");
        }

        // Kern von Banker und Deadlock-Erkennung: Wer seinen Bedarf aus dem freien Rest decken kann, wird in Gedanken fertig
        // und gibt alles zurück, dann der Nächste. Zurück kommen die Prozesse, die so nie fertig werden. claims true: Bedarf
        // ist der Höchstbedarf minus Gehaltenes (Banker). false: Bedarf ist, was er gerade anfordert (Erkennung).
        private List<int> Stuck(bool claims)
        {
            int nodes = Nodes(claims);
            List<int> pids = new List<int>();
            for (int j = 0; j < nodes; j++) Participants(j, pids);
            int[] work = new int[nodes];
            for (int j = 0; j < nodes; j++) work[j] = Free(j);
            bool[] done = new bool[pids.Count];
            bool progress = true;
            while (progress)
            {
                progress = false;
                for (int i = 0; i < pids.Count; i++)
                {
                    if (done[i]) continue;
                    bool fits = true;
                    for (int j = 0; j < nodes && fits; j++) fits = Demand(j, pids[i], claims) <= work[j];
                    if (!fits) continue;
                    for (int j = 0; j < nodes; j++) work[j] += Held(j, pids[i]);
                    done[i] = progress = true;
                }
            }
            List<int> stuck = new List<int>();
            for (int i = 0; i < pids.Count; i++)
                if (!done[i]) stuck.Add(pids[i]);
            return stuck;
        }

        // Knoten des Graphen: erst die Betriebsmittel, dann die Sperren, eine Sperre als Betriebsmittel mit einer Einheit.
        // Banker kennt nur Betriebsmittel, für Sperren meldet niemand einen Höchstbedarf an.
        private int Nodes(bool claims) { return Resources.Count + (claims ? 0 : Mutexes.Count); }

        private string NodeName(int j) { return j < Resources.Count ? Resources[j].Name : Mutexes[j - Resources.Count].Name; }

        private int Free(int j)
        {
            if (j < Resources.Count) return Resources[j].Available;
            int owner = Mutexes[j - Resources.Count].Owner;
            return owner == Mutex.Nobody || !Mutex.Alive(owner) ? 1 : 0; // Ein toter Besitzer gibt sie beim nächsten Lock frei.
        }

        private int Held(int j, int pid)
        {
            if (j >= Resources.Count) return Mutexes[j - Resources.Count].Owner == pid ? 1 : 0;
            Share s = Resources[j].Of(pid, false);
            return s == null ? 0 : s.Held;
        }

        private int Demand(int j, int pid, bool claims)
        {
            if (j >= Resources.Count) return Mutexes[j - Resources.Count].Waiting.Contains(pid) ? 1 : 0;
            Share s = Resources[j].Of(pid, false);
            if (s == null) return 0;
            return claims ? Math.Max(0, s.Claim - s.Held) : s.Wanted;
        }

        private void Participants(int j, List<int> pids)
        {
            if (j < Resources.Count)
            {
                for (int i = 0; i < Resources[j].Shares.Count; i++) Add(pids, Resources[j].Shares[i].Pid);
                return;
            }
            Mutex m = Mutexes[j - Resources.Count];
            if (m.Owner != Mutex.Nobody) Add(pids, m.Owner);
            for (int i = 0; i < m.Waiting.Count; i++) Add(pids, m.Waiting[i]);
        }

        private static void Add(List<int> pids, int pid)
        {
            if (!pids.Contains(pid) && Mutex.Alive(pid)) pids.Add(pid);
        }
    }
}
