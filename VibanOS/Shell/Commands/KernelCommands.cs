using System;
using VibanOS.Core;
using VibanOS.Drivers;
using VibanOS.Interrupts;
using VibanOS.Processes;
using VibanOS.Syscalls;
using VibanOS.Users;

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

    public class ReceiveCommand : Command
    {
        public override string Name { get { return "receive"; } }
        public override string Description { get { return "Über COM1 empfangene Nachrichten anzeigen"; } }

        public override void Execute(string[] args, Shell shell)
        {
            SerialDriver serial = OS.Drivers.Find("com1") as SerialDriver;
            if (serial == null || serial.Status != DriverStatus.Running) { shell.Error("Der Treiber com1 läuft nicht."); return; }
            if (serial.Messages.Count == 0) shell.WriteLine("Keine neuen Nachrichten.", LineStyle.Muted);
            for (int i = 0; i < serial.Messages.Count; i++) shell.WriteLine(serial.Messages[i]);
            serial.Messages.Clear();
            if (serial.Dropped > 0)
                shell.WriteLine("Verworfen (falsche Prüfsumme, zu lang oder zu viele): " + serial.Dropped, LineStyle.Muted);
            serial.Dropped = 0;
        }
    }

    /// <summary>
    /// Chat mit der Gegenstelle an COM1. Jede Zeile ist die Antwort auf eine Rückfrage, die sich bis 'exit' wiederholt.
    /// Was ankommt, zeigt der Listener des Treibers sofort, auch während man tippt.
    /// </summary>
    public class ChatCommand : Command
    {
        private const string Question = "chat> ";

        public override string Name { get { return "chat"; } }
        public override string Description { get { return "Chat mit der Gegenstelle an COM1, 'exit' beendet"; } }

        public override void Execute(string[] args, Shell shell)
        {
            SerialDriver serial = OS.Drivers.Find("com1") as SerialDriver;
            if (serial == null || serial.Status != DriverStatus.Running) { shell.Error("Der Treiber com1 läuft nicht."); return; }
            shell.WriteLine("Chat über COM1. 'exit' beendet ihn.", LineStyle.Muted);
            User user = OS.Users.Current;
            // Ist die Rückfrage weg (etwa in einer Pipe abgelehnt) oder der Nutzer gewechselt, bleibt die Nachricht für receive.
            serial.Listener = message =>
            {
                if (!shell.Asking || shell.Prompt != Question || OS.Users.Current != user) return false;
                shell.WriteLine("Gegenstelle: " + message);
                return true;
            };
            Next(shell, serial, user);
        }

        private static void Next(Shell shell, SerialDriver serial, User user)
        {
            shell.Ask(Question, false, text =>
            {
                if (text.Trim() == "exit" || OS.Users.Current != user)
                {
                    serial.Listener = null;
                    shell.WriteLine("Chat beendet.", LineStyle.Muted);
                    return;
                }
                if (text.Trim() != "" && !serial.SendMessage(text))
                {
                    serial.Listener = null;
                    shell.Error("Senden fehlgeschlagen, Chat beendet: Der Treiber com1 läuft nicht oder die Leitung ist belegt.");
                    return;
                }
                Next(shell, serial, user);
            });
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

    /// <summary>strace on|off: Protokoll der Systemaufrufe ein- und ausschalten (VIB-11).</summary>
    public class StraceCommand : Command
    {
        public override string Name { get { return "strace"; } }
        public override string Usage { get { return "strace [on|off]"; } }
        public override string Description { get { return "Systemaufrufe beim Ausführen mitprotokollieren"; } }

        public override void Execute(string[] args, Shell shell)
        {
            if (args.Length == 1 && args[0] == "on")
            {
                Syscall.Trace = true;
                shell.WriteLine("strace an: Jeder Systemaufruf erscheint als [strace]-Zeile.");
            }
            else if (args.Length == 1 && args[0] == "off")
            {
                Syscall.Trace = false;
                shell.WriteLine("strace aus.");
            }
            else if (args.Length == 0)
            {
                shell.WriteLine("strace ist " + (Syscall.Trace ? "an" : "aus") + ". Letzte Einträge:", LineStyle.Muted);
                int from = Syscall.Log.Count > 10 ? Syscall.Log.Count - 10 : 0;
                for (int i = from; i < Syscall.Log.Count; i++) shell.WriteLine(Syscall.Log[i]);
                if (Syscall.Log.Count == 0) shell.WriteLine("(leer)", LineStyle.Muted);
            }
            else shell.Error("Aufruf: " + Usage);
        }
    }

    /// <summary>syscall &lt;nr&gt; [args]: einen Systemaufruf direkt auslösen, zum Testen (VIB-11).</summary>
    public class SyscallCommand : Command
    {
        public override string Name { get { return "syscall"; } }
        public override string Usage { get { return "syscall <nr> [args]"; } }
        public override string Description { get { return "Einen Systemaufruf direkt auslösen (zum Testen)"; } }

        public override void Execute(string[] args, Shell shell)
        {
            int number;
            if (args.Length == 0 || !int.TryParse(args[0], out number)) { shell.Error("Aufruf: " + Usage); return; }
            // Zahlen gehen als int an den Handler, alles andere als Text.
            object[] values = new object[args.Length - 1];
            for (int i = 1; i < args.Length; i++)
            {
                int n;
                if (int.TryParse(args[i], out n)) values[i - 1] = n;
                else values[i - 1] = args[i];
            }
            if (SyscallTable.Find((SyscallNumber)number) != null && !Fits((SyscallNumber)number, values))
            {
                shell.Error("Falsche Argumente für Systemaufruf " + number + ". Siehe 'syscalls'.");
                return;
            }
            SyscallResult r = Syscall.Invoke((SyscallNumber)number, values);
            if (r.Error != SyscallResult.Ok) { shell.Error("= " + r.Error + "  " + r.Message); return; }
            shell.WriteLine("= 0" + (r.Value != null ? "  Wert: " + Show(r.Value) : ""));
        }

        // Ein falscher Typ würde im Handler als Ausnahme enden. Hier gibt es eine verständliche Meldung.
        private static bool Fits(SyscallNumber number, object[] values)
        {
            if (number == SyscallNumber.Write || number == SyscallNumber.OpenFile)
                return values.Length >= 1 && values[0] is string;
            if (number == SyscallNumber.Read || number == SyscallNumber.Close || number == SyscallNumber.Free || number == SyscallNumber.PortIn)
                return values.Length >= 1 && values[0] is int;
            if (number == SyscallNumber.PortOut)
                return values.Length >= 2 && values[0] is int && values[1] is int;
            return true;
        }

        private static string Show(object value)
        {
            if (value is DateTime)
            {
                DateTime t = (DateTime)value;
                return Text.Date(t) + " " + t.Year + ", " + Text.Time(t) + ":" + Text.Two(t.Second);
            }
            return value.ToString();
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
