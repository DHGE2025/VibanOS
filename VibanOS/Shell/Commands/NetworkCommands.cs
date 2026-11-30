using System;
using VibanOS.Core;
using VibanOS.Drivers;
using VibanOS.Gui;
using VibanOS.Platform;

namespace VibanOS.Cli.Commands
{
    /// <summary>Netzwerk (VIB-23): ifconfig und ping über den Treiber net0.</summary>
    public static class Network
    {
        public const string NoCard = "Keine Netzwerkkarte. VibanOS mit Netzwerkkarte starten: 'cosmos run --disk disk.img --nic e1000e' (siehe README).";

        /// <summary>Der Treiber net0, wenn er läuft. Sonst null, der Grund steht dann im Terminal.</summary>
        public static NetworkDriver Running(Shell shell)
        {
            NetworkDriver net = OS.Drivers.Find("net0") as NetworkDriver;
            if (net != null && net.Status == DriverStatus.Running) return net;
            shell.Error(net == null || net.Card == null ? NoCard : "Die Netzwerkkarte " + net.Card + " hat die Adresse abgelehnt, der Treiber net0 ist gestoppt.");
            return null;
        }
    }

    public class IfconfigCommand : Command
    {
        public override string Name { get { return "ifconfig"; } }
        public override string Description { get { return "Netzwerkkarte, Adresse und gezählte Pings anzeigen"; } }

        public override void Execute(string[] args, Shell shell)
        {
            NetworkDriver net = Network.Running(shell);
            if (net == null) return;
            shell.WriteLine(Text.Pad(net.Name, 8) + net.Card + ", " + (Hardware.NetworkLinkUp() ? "verbunden" : "nicht verbunden"));
            shell.WriteLine(Text.Pad("", 8) + "MAC " + net.Mac);
            shell.WriteLine(Text.Pad("", 8) + "IPv4 " + NetworkDriver.Format(NetworkDriver.Address) + ", Maske " + NetworkDriver.Format(NetworkDriver.Mask)
                + ", Gateway " + NetworkDriver.Format(NetworkDriver.Gateway));
            shell.WriteLine(Text.Pad("", 8) + "Pings gesendet " + net.Sent + ", Antworten " + net.Received);
        }
    }

    public class PingCommand : Command
    {
        /// <summary>Uhr in Millisekunden. Der Selbsttest stellt sie selbst weiter.</summary>
        public static Func<long> Clock = Transition.Milliseconds;

        public override string Name { get { return "ping"; } }
        public override string Usage { get { return "ping <adresse> [anzahl]"; } }
        public override string Description { get { return "Echo an eine IPv4-Adresse schicken, ohne Angabe 4-mal"; } }

        public override void Execute(string[] args, Shell shell)
        {
            uint address;
            int count = 4;
            if (args.Length < 1 || args.Length > 2 || !NetworkDriver.Parse(args[0], out address)
                || args.Length == 2 && (!int.TryParse(args[1], out count) || count < 1 || count > 100))
            {
                shell.Error("Aufruf: " + Usage + ", etwa 'ping 10.0.2.2' (Anzahl 1 bis 100)");
                return;
            }
            // COSMOS wartet auf die ARP-Antwort und hält dabei alles an (Hardware.SendPing). Im Netz von QEMU antwortet darauf nur das Gateway.
            if (address != NetworkDriver.Gateway && (address & NetworkDriver.Mask) == (NetworkDriver.Address & NetworkDriver.Mask))
            {
                shell.Error("ping: Im eigenen Netz antwortet nur das Gateway " + NetworkDriver.Format(NetworkDriver.Gateway)
                    + ". Auf andere Adressen dort wartet COSMOS ohne Antwort und hielte so lange das System an.");
                return;
            }
            NetworkDriver net = Network.Running(shell);
            if (net != null) shell.Start(new PingJob(net, address, count));
        }
    }

    /// <summary>
    /// Ein Echo je Sekunde, auf jedes wartet der Job höchstens eine Sekunde. Er wartet, ohne die Kernel-Schleife
    /// anzuhalten: Jeder Schritt fragt nur nach, ob die Antwort schon da ist.
    /// </summary>
    public class PingJob : Job
    {
        public const int Interval = 1000;

        private readonly NetworkDriver net;
        private readonly uint address;
        private readonly int count;
        private int sent, replies;
        private long sentAt;
        private bool waiting;

        public PingJob(NetworkDriver net, uint address, int count)
        {
            this.net = net;
            this.address = address;
            this.count = count;
        }

        public override string Name { get { return "ping"; } }
        public override string Status { get { return "ping " + NetworkDriver.Format(address) + ": " + sent + " von " + count + " gesendet"; } }

        public override bool Step(Shell shell)
        {
            long now = PingCommand.Clock();
            string target = NetworkDriver.Format(address);
            if (waiting)
            {
                if (Hardware.PingReply((ushort)sent))
                {
                    replies++;
                    net.Received++;
                    shell.WriteLine("Antwort von " + target + ": Nr. " + sent + ", " + (now - sentAt) + " ms");
                }
                else if (now - sentAt >= Interval) shell.WriteLine("Keine Antwort von " + target + ": Nr. " + sent, LineStyle.Muted);
                else return false;
                waiting = false;
            }
            if (sent == count) return Done(shell);
            if (sent > 0 && now - sentAt < Interval) return false;

            sent++;
            sentAt = now;
            if (!Hardware.SendPing(address, (ushort)sent))
            {
                shell.Error("ping: " + target + " ist von hier nicht erreichbar.");
                return true;
            }
            net.Sent++;
            waiting = true;
            return false;
        }

        public override bool Stop(Shell shell) { return Done(shell); }

        private bool Done(Shell shell)
        {
            int lost = (sent - replies) * 100 / Math.Max(1, sent);
            shell.WriteLine(sent + " gesendet, " + replies + " empfangen, " + lost + " % verloren", LineStyle.Muted);
            return true;
        }
    }
}
