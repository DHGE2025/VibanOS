using VibanOS.Core;
using VibanOS.Processes;

namespace VibanOS.Ipc
{
    public class PingProcess : Process
    {
        private readonly Process pong;
        private readonly Process logger;
        private readonly bool sync;

        public PingProcess(Process pong, Process logger, bool sync)
        {
            Name = "ping";
            this.pong = pong;
            this.logger = logger;
            this.sync = sync;
        }

        public override void Run()
        {
            if (sync)
            {
                // Die Mailbox ist vor dem synchronen Versuch voll. Pong liest erst nach dem Kontextwechsel.
                OS.Processes.Unblock(pong);
                for (int i = 0; i < Mailbox.Capacity; i++)
                {
                    if (Mailbox.Send(Id, pong.Id, "Füllnachricht " + (i + 1))) continue;
                    OS.Shell.Error("Ping: Mailbox konnte nicht gefüllt werden.");
                    return;
                }
                if (!Mailbox.Send(Id, pong.Id, "Zusatznachricht"))
                    OS.Shell.WriteLine("Ping: Asynchron abgewiesen, Mailbox voll.");
                OS.Shell.WriteLine("Ping: Wartet synchron auf Platz und Abholung.");
            }

            bool sent = sync ? Mailbox.SendSync(pong.Id, "Ping") : Mailbox.Send(Id, pong.Id, "Ping");
            if (!sent) { OS.Shell.Error("Ping: Nachricht konnte nicht zugestellt werden."); return; }
            OS.Shell.WriteLine(sync ? "Ping: Nach Abholung läuft der Sender weiter." : "Ping: Läuft nach dem Einreihen sofort weiter.");
            if (!Mailbox.Send(Id, logger.Id, "Ping hat gesendet.")) OS.Shell.Error("Ping: Logger nicht erreichbar oder Mailbox voll.");
            if (!sync) Yield();

            Message reply = Mailbox.Receive();
            Output = "Antwort: " + reply.Text;
            OS.Shell.WriteLine("Ping: " + Output);
        }
    }

    public class PongProcess : Process
    {
        private readonly Process logger;
        private readonly bool sync;

        public PongProcess(Process logger, bool sync)
        {
            Name = "pong";
            this.logger = logger;
            this.sync = sync;
        }

        public override void Run()
        {
            if (sync)
            {
                if (Mailbox.Messages.Count > 0)
                {
                    Process ping = OS.Processes.Get(Mailbox.Messages[0].From);
                    if (ping != null) OS.Shell.WriteLine("Pong: Vor dem Abholen ist Ping " + ping.StateText + ".");
                }
                for (int i = 0; i < Mailbox.Capacity; i++) Mailbox.Receive();
            }

            Message message = Mailbox.Receive();
            Output = "Empfangen: " + message.Text;
            OS.Shell.WriteLine("Pong: " + Output);
            if (!Mailbox.Send(Id, logger.Id, "Pong hat empfangen.")) OS.Shell.Error("Pong: Logger nicht erreichbar oder Mailbox voll.");
            bool sent = sync ? Mailbox.SendSync(message.From, "Pong") : Mailbox.Send(Id, message.From, "Pong");
            if (!sent) OS.Shell.Error("Pong: Antwort konnte nicht zugestellt werden.");
        }
    }

    public class LoggerProcess : Process
    {
        public LoggerProcess() { Name = "logger"; }

        public override void Run()
        {
            while (true)
            {
                Message message = Mailbox.Receive();
                string sender = message.From == 0 ? "Shell" : "PID " + message.From;
                Output = sender + ": " + message.Text;
                OS.Shell.WriteLine("Logger: " + Output);
                Yield();
            }
        }
    }
}
