using VibanOS.Core;
using VibanOS.Drivers;
using VibanOS.Interrupts;
using VibanOS.Processes;
using VibanOS.Syscalls;

namespace VibanOS.Cli.Commands
{
    public class DriversCommand : Command
    {
        public override string Name { get { return "drivers"; } }
        public override string Description { get { return "Alle Treiber mit Status anzeigen"; } }

        public override void Execute(string[] args, Shell shell)
        {
            for (int i = 0; i < OS.Drivers.All.Count; i++)
            {
                Driver d = OS.Drivers.All[i];
                string status = d.Status == DriverStatus.Running ? "läuft" : "gestoppt";
                shell.WriteLine(Text.Pad(d.Name, 8) + Text.Pad(status, 10) + d.Description);
            }
        }
    }

    public class SendCommand : Command
    {
        public override string Name { get { return "send"; } }
        public override string Usage { get { return "send <text>"; } }
        public override string Description { get { return "Nachricht über COM1 senden"; } }

        public override void Execute(string[] args, Shell shell)
        {
            if (args.Length == 0) { shell.Error("Aufruf: " + Usage); return; }
            SerialDriver serial = OS.Drivers.Find("com1") as SerialDriver;
            if (serial == null || !serial.SendMessage(Shell.Join(args, 0)))
                shell.Error("Senden fehlgeschlagen: Der Treiber com1 läuft nicht oder die Leitung ist belegt.");
        }
    }

    public class SyscallsCommand : Command
    {
        public override string Name { get { return "syscalls"; } }
        public override string Description { get { return "Tabelle aller Systemaufrufe"; } }

        public override void Execute(string[] args, Shell shell)
        {
            shell.WriteLine("NR  NAME      MODUS   BESCHREIBUNG", LineStyle.Muted);
            for (int i = 0; i < SyscallTable.Entries.Count; i++)
            {
                SyscallEntry e = SyscallTable.Entries[i];
                shell.WriteLine(Text.Pad(((int)e.Number).ToString(), 4) + Text.Pad(e.Name, 10)
                    + Text.Pad(e.KernelOnly ? "Kernel" : "User", 8) + e.Description);
            }
        }
    }

    public class InterruptsCommand : Command
    {
        public override string Name { get { return "interrupts"; } }
        public override string Description { get { return "Registrierte Interrupts mit Zähler"; } }

        public override void Execute(string[] args, Shell shell)
        {
            for (int i = 0; i < OS.Interrupts.Entries.Count; i++)
            {
                InterruptEntry e = OS.Interrupts.Entries[i];
                shell.WriteLine("IRQ" + Text.Pad(e.Number.ToString(), 3) + Text.Pad(e.Name, 10) + Text.Pad(e.Count.ToString(), 10) + e.Source);
            }
        }
    }

    /// <summary>Laufzeit seit dem Start, gezählt vom Timer-Interrupt (VIB-14).</summary>
    public class UptimeCommand : Command
    {
        public override string Name { get { return "uptime"; } }
        public override string Description { get { return "Laufzeit seit dem Start, gezählt vom Timer-Interrupt"; } }

        public override void Execute(string[] args, Shell shell)
        {
            if (!OS.Interrupts.TimerRunning) { shell.Error("Kein Timer-Interrupt: COSMOS hat beim Start keinen Timer gemeldet."); return; }
            long ticks = OS.Interrupts.TimerTicks;
            long seconds = ticks * InterruptManager.TimerPeriodMs / 1000;
            shell.WriteLine("Läuft seit " + seconds / 3600 + ":" + Text.Two((int)(seconds / 60 % 60)) + ":" + Text.Two((int)(seconds % 60))
                + ", " + ticks + " Ticks je " + InterruptManager.TimerPeriodMs + " ms, davon " + System.Math.Max(0, ticks - OS.Interrupts.TimerInterrupts)
                + " für verschluckte Timer-Interrupts nachgezählt.");
        }
    }

    /// <summary>Wartet, gezählt vom Timer-Interrupt (VIB-14). Die Kernel-Schleife steht dabei nicht, Escape bricht ab.</summary>
    public class SleepCommand : Command
    {
        public override string Name { get { return "sleep"; } }
        public override string Usage { get { return "sleep <ms>"; } }
        public override string Description { get { return "Warten, gezählt vom Timer-Interrupt"; } }

        public override void Execute(string[] args, Shell shell)
        {
            int ms;
            if (args.Length != 1 || !int.TryParse(args[0], out ms) || ms < 0) { shell.Error("Aufruf: " + Usage + " (ganze Millisekunden)"); return; }
            if (!OS.Interrupts.TimerRunning) { shell.Error("Kein Timer-Interrupt: COSMOS hat beim Start keinen Timer gemeldet."); return; }
            // Aufrunden: Wer 15 ms will, wartet zwei Interrupts, nicht einen.
            long ticks = ((long)ms + InterruptManager.TimerPeriodMs - 1) / InterruptManager.TimerPeriodMs;
            shell.Start(new SleepJob(OS.Interrupts.TimerTicks + ticks));
        }

        private class SleepJob : Job
        {
            private readonly long until;

            public SleepJob(long until) { this.until = until; }

            public override string Name { get { return "sleep"; } }

            public override string Status
            {
                get { return "sleep: noch " + System.Math.Max(0, until - OS.Interrupts.TimerTicks) * InterruptManager.TimerPeriodMs + " ms, Escape bricht ab"; }
            }

            public override bool Step(Shell shell) { return OS.Interrupts.TimerTicks >= until; }
        }
    }

    /// <summary>Schickt einem Prozess ein Signal (VIB-14), wie kill unter Unix.</summary>
    public class SignalCommand : ProcessCommand
    {
        public override string Name { get { return "signal"; } }
        public override string Usage { get { return "signal <pid> TERM|STOP|CONT|USR1"; } }
        public override string Description { get { return "Signal an einen Prozess schicken"; } }

        private static readonly string[] Names = { "TERM", "STOP", "CONT", "USR1" };
        private static readonly Signal[] Signals = { Signal.Term, Signal.Stop, Signal.Cont, Signal.User1 };
        private static readonly string[] Numbers = { "15", "19", "18", "10" }; // die Nummern unter Linux

        public override void Execute(string[] args, Shell shell)
        {
            if (args.Length != 2) { shell.Error("Aufruf: " + Usage); return; }
            Process p = Target(args, shell);
            if (p == null) return;
            string name = args[1].ToUpperInvariant();
            if (name.Length > 3 && name.Substring(0, 3) == "SIG") name = name.Substring(3);
            int i = 0;
            while (i < Names.Length && Names[i] != name && Numbers[i] != name) i++;
            if (i == Names.Length) { shell.Error("Unbekanntes Signal: " + args[1] + ". Es gibt TERM, STOP, CONT und USR1."); return; }
            if (p.State == ProcessState.Terminated) { shell.Error("Prozess " + p.Id + " ist beendet."); return; }
            p.OnSignal(Signals[i]);
            OS.Changed = true;
            shell.WriteLine("SIG" + Names[i] + " an Prozess " + p.Id + " (" + p.Name + "), er ist jetzt " + p.StateText + ".");
        }
    }

    /// <summary>Zeitscheibe der Prozesse in Timer-Interrupts (VIB-14).</summary>
    public class SliceCommand : Command
    {
        public override string Name { get { return "slice"; } }
        public override string Usage { get { return "slice [0-" + ProcessManager.MaxSlice + "]"; } }
        public override string Description { get { return "Zeitscheibe der Prozesse in Timer-Interrupts, 0: jede Abgabe wechselt"; } }

        public override void Execute(string[] args, Shell shell)
        {
            int slice;
            if (args.Length == 0)
            {
                shell.WriteLine(OS.Processes.Slice == 0 ? "Keine Zeitscheibe: Jedes Yield gibt die CPU an den Nächsten."
                    : "Zeitscheibe " + OS.Processes.Slice + " Timer-Interrupts, also " + OS.Processes.Slice * InterruptManager.TimerPeriodMs + " ms.");
                return;
            }
            if (args.Length != 1 || !int.TryParse(args[0], out slice) || slice < 0 || slice > ProcessManager.MaxSlice)
            {
                shell.Error("Aufruf: " + Usage + ". Länger steht die Oberfläche, während ein Prozess rechnet.");
                return;
            }
            if (slice > 0 && !OS.Interrupts.TimerRunning) { shell.Error("Kein Timer-Interrupt: Ohne ihn gibt es keine Zeitscheiben."); return; }
            OS.Processes.Slice = slice;
            shell.WriteLine(slice == 0 ? "Zeitscheibe aus: Jedes Yield gibt die CPU an den Nächsten."
                : "Zeitscheibe " + slice + " Timer-Interrupts (" + slice * InterruptManager.TimerPeriodMs + " ms): So lange läuft ein Prozess über Yield hinweg weiter.");
        }
    }
}
