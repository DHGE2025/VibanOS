using VibanOS.Core;
using VibanOS.Ipc;
using VibanOS.Processes;

namespace VibanOS.Cli.Commands
{
    public class MsgCommand : ProcessCommand
    {
        public override string Name { get { return "msg"; } }
        public override string Usage { get { return "msg send|sendsync <pid> <text>"; } }
        public override string Description { get { return "Nachricht asynchron oder synchron senden"; } }

        public override void Execute(string[] args, Shell shell)
        {
            if (args.Length < 3 || (args[0] != "send" && args[0] != "sendsync"))
            {
                shell.Error("Aufruf: " + Usage);
                return;
            }

            Process target = Target(args, shell, 1);
            if (target == null) return;
            if (target.State == ProcessState.Terminated) { shell.Error("Der Empfänger ist beendet."); return; }
            string text = Shell.Join(args, 2);
            if (args[0] == "send")
            {
                if (Mailbox.Send(0, target.Id, text)) shell.WriteLine("Nachricht eingereiht.");
                else shell.Error("Mailbox voll. Nachricht nicht gesendet.");
                return;
            }

            if (target.Passive) { shell.Error("Der Empfänger hat kein eigenes Programm zum Abholen."); return; }
            // Nur dieser Prozess darf warten. Die Shell nimmt weiter Befehle an.
            Process sender = OS.Processes.Start(new SyncSender(target.Id, text));
            if (sender == null) { shell.Error("Kein Platz für den Sendeprozess."); return; }
            shell.WriteLine("Sendeprozess " + sender.Id + " gestartet.");
        }

        private class SyncSender : Process
        {
            private readonly int target;
            private readonly string text;

            public SyncSender(int target, string text)
            {
                Name = "sendsync";
                this.target = target;
                this.text = text;
            }

            public override void Run()
            {
                Output = "Wartet auf PID " + target;
                if (Mailbox.SendSync(target, text))
                {
                    Output = "Nachricht abgeholt.";
                    OS.Shell.WriteLine("Sendeprozess " + Id + ": " + Output);
                }
                else
                {
                    Output = "Empfänger beendet. Nachricht nicht abgeholt.";
                    OS.Shell.Error("Sendeprozess " + Id + ": " + Output);
                }
            }
        }
    }

    public class MailboxCommand : ProcessCommand
    {
        public override string Name { get { return "mailbox"; } }
        public override string Usage { get { return "mailbox <pid>"; } }
        public override string Description { get { return "Nachrichten eines Prozesses anzeigen"; } }

        public override void Execute(string[] args, Shell shell)
        {
            if (args.Length != 1) { shell.Error("Aufruf: " + Usage); return; }
            Process target = Target(args, shell);
            if (target == null) return;
            shell.WriteLine("Mailbox " + target.Id + ": " + target.Mailbox.Messages.Count + "/" + Mailbox.Capacity);
            foreach (Message message in target.Mailbox.Messages)
            {
                string sender = message.From == 0 ? "Shell" : "PID " + message.From;
                shell.WriteLine(Text.Time(message.Time) + " " + sender + ": " + message.Text);
            }
        }
    }

    public class IpcDemoCommand : Command
    {
        public override string Name { get { return "ipcdemo"; } }
        public override string Usage { get { return "ipcdemo sync|async"; } }
        public override string Description { get { return "Nachrichtenaustausch mit Ping, Pong und Logger vorführen"; } }

        public override void Execute(string[] args, Shell shell)
        {
            if (args.Length != 1 || (args[0] != "sync" && args[0] != "async"))
            {
                shell.Error("Aufruf: " + Usage);
                return;
            }

            bool sync = args[0] == "sync";
            Process logger = new LoggerProcess();
            Process pong = new PongProcess(logger, sync);
            Process ping = new PingProcess(pong, logger, sync);
            Process[] processes = { logger, pong, ping };
            for (int i = 0; i < processes.Length; i++)
            {
                if (OS.Processes.Start(processes[i]) != null) continue;
                for (int j = 0; j < i; j++) OS.Processes.Kill(processes[j].Id);
                shell.Error("Kein Platz für alle Demo-Prozesse.");
                return;
            }

            if (sync) OS.Processes.Block(pong); // Ping füllt erst die Mailbox, bevor Pong die CPU erhält.
            shell.WriteLine("IPC " + args[0] + ": Ping " + ping.Id + ", Pong " + pong.Id + ", Logger " + logger.Id + ".");
        }
    }
}
