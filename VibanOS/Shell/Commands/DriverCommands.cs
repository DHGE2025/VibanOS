using VibanOS.Core;
using VibanOS.Drivers;
using VibanOS.Syscalls;
using VibanOS.Users;

namespace VibanOS.Cli.Commands
{
    /// <summary>Treiber starten und stoppen (VIB-9).</summary>
    public class DriverCommand : Command
    {
        public override string Name { get { return "driver"; } }
        public override string Usage { get { return "driver start|stop <name>"; } }
        public override string Description { get { return "Treiber starten oder stoppen, die Namen zeigt drivers"; } }
        public override Permission Required { get { return Permission.DriverManage; } }

        public override void Execute(string[] args, Shell shell)
        {
            if (args.Length != 2 || (args[0] != "start" && args[0] != "stop")) { shell.Error("Aufruf: " + Usage); return; }
            Driver d = OS.Drivers.Find(args[1]);
            if (d == null) { shell.Error("Keinen Treiber " + args[1] + ". 'drivers' zeigt alle."); return; }
            if (args[0] == "start")
            {
                if (d.Status == DriverStatus.Running) { shell.WriteLine(d.Name + " läuft schon."); return; }
                if (!OS.Drivers.Start(d.Name)) { shell.Error(d.Name + " ließ sich nicht starten: Die Hardware antwortet nicht."); return; }
                shell.WriteLine(d.Name + " läuft.");
            }
            else
            {
                if (d.Status == DriverStatus.Stopped) { shell.WriteLine(d.Name + " ist schon gestoppt."); return; }
                OS.Drivers.Stop(d.Name);
                shell.WriteLine(d.Name + " ist gestoppt.");
            }
        }
    }

    /// <summary>
    /// Rohe Portzugriffe zum Testen (VIB-9). Sie laufen über die Systemaufrufe inb und outb, die nur der Kernelmode
    /// darf (VIB-12). Ports und Werte gehen dezimal oder mit 0x als Hex.
    /// </summary>
    public static class Ports
    {
        public static bool Parse(string text, int max, out int value)
        {
            value = 0;
            bool hex = text.Length > 2 && text[0] == '0' && (text[1] == 'x' || text[1] == 'X');
            int start = hex ? 2 : 0;
            if (text.Length == start || text.Length - start > 6) return false;
            for (int i = start; i < text.Length; i++)
            {
                char c = text[i];
                int digit = c >= '0' && c <= '9' ? c - '0' : hex && c >= 'a' && c <= 'f' ? c - 'a' + 10 : hex && c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;
                if (digit < 0) return false;
                value = value * (hex ? 16 : 10) + digit;
            }
            return value <= max;
        }

        public static string Byte(int value) { return "0x" + Text.Hex((ulong)value, 2) + " (" + value + ")"; }
        public static string Port(int port) { return "0x" + Text.Hex((ulong)port, port > 0xFFF ? 4 : port > 0xFF ? 3 : 2); }
    }

    public class InbCommand : Command
    {
        public override string Name { get { return "inb"; } }
        public override string Usage { get { return "inb <port>"; } }
        public override string Description { get { return "Ein Byte von einem I/O-Port lesen, etwa inb 0x3FD"; } }
        public override Permission Required { get { return Permission.DriverManage; } }

        public override void Execute(string[] args, Shell shell)
        {
            int port;
            if (args.Length != 1 || !Ports.Parse(args[0], 0xFFFF, out port)) { shell.Error("Aufruf: " + Usage + ", Port von 0 bis 0xFFFF."); return; }
            SyscallResult r = Syscall.Invoke(SyscallNumber.PortIn, port);
            if (r.Error != SyscallResult.Ok) { shell.Error(r.Message); return; }
            shell.WriteLine("Port " + Ports.Port(port) + ": " + Ports.Byte((byte)r.Value));
        }
    }

    public class OutbCommand : Command
    {
        public override string Name { get { return "outb"; } }
        public override string Usage { get { return "outb <port> <wert>"; } }
        public override string Description { get { return "Ein Byte auf einen I/O-Port schreiben, etwa outb 0x3F8 65"; } }
        public override Permission Required { get { return Permission.DriverManage; } }

        public override void Execute(string[] args, Shell shell)
        {
            int port, value;
            if (args.Length != 2 || !Ports.Parse(args[0], 0xFFFF, out port) || !Ports.Parse(args[1], 0xFF, out value))
            {
                shell.Error("Aufruf: " + Usage + ", Port von 0 bis 0xFFFF, Wert von 0 bis 255.");
                return;
            }
            SyscallResult r = Syscall.Invoke(SyscallNumber.PortOut, port, value);
            if (r.Error != SyscallResult.Ok) { shell.Error(r.Message); return; }
            shell.WriteLine(Ports.Byte(value) + " auf Port " + Ports.Port(port) + " geschrieben.");
        }
    }

    /// <summary>Ton über den PC-Speaker (VIB-9). Die Dauer zählt ein Job wie bei sleep, die Kernel-Schleife steht dabei nicht.</summary>
    public class BeepCommand : Command
    {
        public const int MaxMs = 10000;

        public override string Name { get { return "beep"; } }
        public override string Usage { get { return "beep <frequenz> <ms>"; } }
        public override string Description { get { return "Ton über den PC-Speaker, etwa beep 440 500. Escape bricht ab"; } }

        public override void Execute(string[] args, Shell shell)
        {
            int frequency, ms;
            if (args.Length != 2 || !int.TryParse(args[0], out frequency) || !int.TryParse(args[1], out ms)
                || frequency < SpeakerDriver.MinFrequency || frequency > SpeakerDriver.MaxFrequency || ms < 1 || ms > MaxMs)
            {
                shell.Error("Aufruf: " + Usage + ", Frequenz von " + SpeakerDriver.MinFrequency + " bis " + SpeakerDriver.MaxFrequency
                    + " Hz, Dauer von 1 bis " + MaxMs + " ms.");
                return;
            }
            SpeakerDriver speaker = OS.Drivers.Find("speaker") as SpeakerDriver;
            if (speaker == null || !speaker.Play(frequency)) { shell.Error("Der Treiber speaker läuft nicht. Starten mit 'driver start speaker'."); return; }
            shell.Start(new BeepJob(speaker, frequency, ms));
        }
    }

    public class BeepJob : Job
    {
        private readonly SpeakerDriver speaker;
        private readonly SleepJob wait;
        private readonly int frequency;

        public BeepJob(SpeakerDriver speaker, int frequency, int ms)
        {
            this.speaker = speaker;
            this.frequency = frequency;
            wait = new SleepJob(ms);
        }

        public override string Name { get { return "beep"; } }
        public override string Status { get { return "beep: " + frequency + " Hz, Escape bricht ab"; } }

        public override bool Step(Shell shell)
        {
            if (!wait.Step(shell)) return false;
            speaker.Silence();
            return true;
        }

        public override bool Stop(Shell shell)
        {
            speaker.Silence();
            return true;
        }
    }
}
