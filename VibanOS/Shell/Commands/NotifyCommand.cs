using VibanOS.Core;

namespace VibanOS.Cli.Commands
{
    /// <summary>Mitteilung oben rechts zeigen (VIB-34).</summary>
    public class NotifyCommand : Command
    {
        public override string Name { get { return "notify"; } }
        public override string Usage { get { return "notify <text>"; } }
        public override string Description { get { return "Mitteilung oben rechts zeigen"; } }

        public override void Execute(string[] args, Shell shell)
        {
            string text = Shell.Join(args, 0);
            if (text.Trim().Length == 0) { shell.Error("Aufruf: " + Usage); return; }
            Notifications.Show("Terminal", text);
        }
    }
}
