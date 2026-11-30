using System.Collections.Generic;
using VibanOS.Core;

namespace VibanOS.Cli.Commands
{
    /// <summary>
    /// Filterbefehle (VIB-24): Sie lesen Zeilen aus einer Pipe (ps | grep clock) oder mit &lt; aus einer Datei (sort &lt; liste.txt)
    /// und schreiben das Ergebnis wie jeder Befehl mit shell.WriteLine, also ins Terminal, in die nächste Pipe oder in eine Datei.
    /// </summary>
    public abstract class FilterCommand : Command
    {
        /// <summary>Die Zeilen der Eingabe. null ohne Pipe und ohne &lt;, der Grund steht dann im Terminal.</summary>
        protected List<string> Lines(Shell shell)
        {
            if (shell.Input == null) shell.Error(Name + " liest aus einer Pipe oder mit < aus einer Datei, etwa 'ps | " + Name + "' oder '" + Name + " < liste.txt'.");
            return shell.Input;
        }

        /// <summary>Anzahl für head und tail: ohne Angabe 10, sonst "5" oder "-n 5". false: Die Angabe stimmt nicht.</summary>
        protected bool Count(string[] args, Shell shell, out int count)
        {
            count = 10;
            if (args.Length == 0) return true;
            string text = args.Length == 2 && args[0] == "-n" ? args[1] : args.Length == 1 ? args[0] : "";
            if (int.TryParse(text, out count) && count >= 0) return true;
            shell.Error("Aufruf: " + Usage);
            return false;
        }

        protected static void Write(List<string> lines, int from, int count, Shell shell)
        {
            for (int i = from; i < from + count && i < lines.Count; i++) shell.WriteLine(lines[i]);
        }
    }

    public class GrepCommand : FilterCommand
    {
        public override string Name { get { return "grep"; } }
        public override string Usage { get { return "grep <text>"; } }
        public override string Description { get { return "Nur die Zeilen zeigen, in denen der Text vorkommt (Groß- und Kleinschreibung zählt)"; } }

        public override void Execute(string[] args, Shell shell)
        {
            if (args.Length != 1) { shell.Error("Aufruf: " + Usage + " (Text mit Leerzeichen in Anführungszeichen)"); return; }
            List<string> lines = Lines(shell);
            if (lines == null) return;
            for (int i = 0; i < lines.Count; i++)
                if (lines[i].IndexOf(args[0], System.StringComparison.Ordinal) >= 0) shell.WriteLine(lines[i]);
        }
    }

    public class WcCommand : FilterCommand
    {
        public override string Name { get { return "wc"; } }
        public override string Description { get { return "Zeilen, Wörter und Zeichen zählen"; } }

        public override void Execute(string[] args, Shell shell)
        {
            List<string> lines = Lines(shell);
            if (lines == null) return;
            int words = 0, chars = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                chars += lines[i].Length;
                string[] parts = lines[i].Split(' ');
                for (int p = 0; p < parts.Length; p++) if (parts[p] != "") words++;
            }
            // Zeichen ohne die Zeilenenden: So viele, wie man im Terminal sieht.
            shell.WriteLine(lines.Count + " " + (lines.Count == 1 ? "Zeile" : "Zeilen") + ", " + words + " " + (words == 1 ? "Wort" : "Wörter")
                + ", " + chars + " Zeichen");
        }
    }

    public class HeadCommand : FilterCommand
    {
        public override string Name { get { return "head"; } }
        public override string Usage { get { return "head [anzahl]"; } }
        public override string Description { get { return "Nur die ersten Zeilen zeigen, ohne Angabe 10"; } }

        public override void Execute(string[] args, Shell shell)
        {
            int count;
            if (!Count(args, shell, out count)) return;
            List<string> lines = Lines(shell);
            if (lines != null) Write(lines, 0, count, shell);
        }
    }

    public class TailCommand : FilterCommand
    {
        public override string Name { get { return "tail"; } }
        public override string Usage { get { return "tail [anzahl]"; } }
        public override string Description { get { return "Nur die letzten Zeilen zeigen, ohne Angabe 10"; } }

        public override void Execute(string[] args, Shell shell)
        {
            int count;
            if (!Count(args, shell, out count)) return;
            List<string> lines = Lines(shell);
            if (lines != null) Write(lines, System.Math.Max(0, lines.Count - count), count, shell);
        }
    }

    public class SortCommand : FilterCommand
    {
        public override string Name { get { return "sort"; } }
        public override string Description { get { return "Zeilen sortieren, nach Zeichencode (Großbuchstaben vor kleinen, Umlaute hinten)"; } }

        public override void Execute(string[] args, Shell shell)
        {
            List<string> lines = Lines(shell);
            if (lines == null) return;
            // Ohne Ländereinstellung: nach Zeichencode, wie sort unter Linux mit LC_ALL=C.
            List<string> sorted = new List<string>(lines);
            sorted.Sort(string.CompareOrdinal);
            Write(sorted, 0, sorted.Count, shell);
        }
    }
}
