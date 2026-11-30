using System;
using System.Collections.Generic;
using System.IO;
using VibanOS.Core;
using VibanOS.FileSystem;
using VibanOS.Users;

namespace VibanOS.Cli
{
    public enum LineStyle { Normal, Muted, Error, Input }

    public class ShellLine
    {
        public string Text = "";
        public LineStyle Style;
    }

    public delegate void AnswerHandler(string answer);

    /// <summary>
    /// Arbeit eines Befehls, die zu lange für einen Durchlauf der Kernel-Schleife dauern kann (rm -r, cp -r). Die Schleife
    /// darf nie blockieren, deshalb macht Shell.Tick je Durchlauf nur einen kleinen Schritt. Solange die Arbeit läuft, nimmt
    /// die Shell keine Befehle an, Escape im Terminal bricht ab (Shell.Cancel).
    /// </summary>
    public abstract class Job
    {
        /// <summary>Name des Befehls. Steht vor einer Fehlermeldung, wie bei Befehlen.</summary>
        public abstract string Name { get; }

        /// <summary>Steht statt des Prompts in der Eingabezeile, etwa "rm -r: 3 von 12 gelöscht".</summary>
        public abstract string Status { get; }

        /// <summary>Ein Schritt, höchstens eine Dateioperation. true: Die Arbeit ist fertig.</summary>
        public abstract bool Step(Shell shell);

        /// <summary>Abbrechen (Escape). true: Die Arbeit ist damit vorbei. false: Sie räumt in weiteren Schritten noch auf.</summary>
        public virtual bool Stop(Shell shell) { return true; }

        /// <summary>Gestartet unter sudo. Dann gelten die Rechte für alle Schritte, nicht nur für den Aufruf, der sie startet.</summary>
        public bool Elevated;
    }

    /// <summary>
    /// Die Shell (VIB-1): kennt alle Befehle, zerlegt Eingaben und ruft den passenden Befehl auf.
    /// Sie hält nur Text. Angezeigt wird er vom Terminal-Fenster (Gui/TerminalWindow).
    /// </summary>
    public class Shell
    {
        private const int MaxLines = 300;
        private const int MaxLineLength = 2000;
        private const int MaxHistory = 100;

        public readonly List<Command> Commands = new List<Command>();
        public readonly List<ShellLine> Lines = new List<ShellLine>();
        public readonly List<string> History = new List<string>();

        /// <summary>Aktuelles Verzeichnis als vollständiger Pfad.</summary>
        public string CurrentDirectory = Vfs.Root;

        // Offene Rückfrage eines Befehls (z. B. Passwort). Solange sie offen ist, geht die nächste Eingabe dorthin.
        private string question;
        private AnswerHandler answer;

        /// <summary>true: Die Eingabe wird mit Sternchen verdeckt.</summary>
        public bool Masked;

        /// <summary>true: Ein Befehl wartet auf eine Antwort. Die nächste Eingabe ist dann kein Befehl.</summary>
        public bool Asking { get { return answer != null; } }

        // Laufende Arbeit eines Befehls in Schritten (rm -r, cp -r), null ohne. Sie darf zwischendurch mit Ask nachfragen.
        private Job job;

        /// <summary>true: Ein Befehl arbeitet noch in Schritten. Bis er fertig ist, nimmt die Shell keine Befehle an.</summary>
        public bool Busy { get { return job != null; } }

        // Umleitung und Pipes (VIB-24): Solange capture nicht null ist, landen Ausgaben dort statt im Terminal, Fehler nie.
        private List<string> capture;

        /// <summary>
        /// Eingabe eines Befehls aus einer Pipe (ps | grep clock) oder mit &lt; aus einer Datei, null ohne. Die Filterbefehle
        /// (grep, wc, head, tail, sort) lesen sie, alle anderen Befehle beachten sie nicht.
        /// </summary>
        public List<string> Input;

        public void Register(Command command) { Commands.Add(command); }

        public Command Find(string name)
        {
            for (int i = 0; i < Commands.Count; i++)
                if (Commands[i].Name == name) return Commands[i];
            return null;
        }

        public string Prompt
        {
            get
            {
                if (question != null) return question;
                if (job != null) return job.Status;
                string user = OS.Users.Current != null ? OS.Users.Current.Name : "?";
                return user + "@" + OS.Name + " " + CurrentDirectory + "> ";
            }
        }

        public void WriteLine(string text) { WriteLine(text, LineStyle.Normal); }

        public void Error(string text) { WriteLine(text, LineStyle.Error); }

        public void WriteLine(string text, LineStyle style)
        {
            if (capture != null && style != LineStyle.Error)
            {
                // Dieselben Zeilen wie bei < (ReadInput): Tabulatoren bleiben, ein Zeilenende am Schluss beginnt keine weitere.
                string[] data = text.Replace("\r", "").Split('\n');
                capture.AddRange(data);
                if (data.Length > 1 && data[data.Length - 1] == "") capture.RemoveAt(capture.Count - 1);
                return;
            }
            // Zeilenenden aus Windows-Dateien und Tabulatoren kennt die Schrift nicht als Zeichen.
            string[] parts = text.Replace("\r", "").Replace("\t", "    ").Split('\n');
            // Mehr als MaxLines Zeilen hebt die Shell nicht auf, von sehr langen Texten bleibt also das Ende.
            for (int i = parts.Length > MaxLines ? parts.Length - MaxLines : 0; i < parts.Length; i++)
            {
                ShellLine line = new ShellLine();
                // Überlange Zeilen (etwa aus einer Binärdatei) würden jedes Neuzeichnen ausbremsen.
                line.Text = parts[i].Length > MaxLineLength ? parts[i].Substring(0, MaxLineLength) + " [gekürzt]" : parts[i];
                line.Style = style;
                Lines.Add(line);
            }
            if (Lines.Count > MaxLines) Lines.RemoveRange(0, Lines.Count - MaxLines);
            OS.Changed = true;
        }

        public void Clear()
        {
            Lines.Clear();
            OS.Changed = true;
        }

        /// <summary>
        /// Stellt dem Nutzer eine Rückfrage. Die Kernel-Schleife darf nie blockieren, deshalb kommt
        /// die Antwort später über handler statt als Rückgabewert.
        /// </summary>
        public void Ask(string prompt, bool masked, AnswerHandler handler)
        {
            question = prompt;
            Masked = masked;
            answer = handler;
            Settings.ApplyKeyboard(); // Passwörter tippt man deutsch
            OS.Changed = true;
        }

        /// <summary>
        /// Startet Arbeit in Schritten. Execute kehrt danach sofort zurück, OS.Tick macht die Schritte. Läuft der Befehl unter
        /// sudo, bekommt jeder Schritt dieselben Rechte: Sie gelten für den ganzen Befehl, nicht nur für seinen Anfang.
        /// </summary>
        public void Start(Job work)
        {
            work.Elevated = OS.Users.Elevated;
            job = work;
            OS.Changed = true;
        }

        /// <summary>Ein Schritt der laufenden Arbeit. OS.Tick ruft das in jedem Durchlauf der Kernel-Schleife auf.</summary>
        public void Tick()
        {
            // Während einer Rückfrage ruht die Arbeit, die Antwort entscheidet, wie es weitergeht.
            if (job == null || answer != null) return;
            Job current = job;
            bool done, elevated = OS.Users.Elevated;
            OS.Users.Elevated = current.Elevated;
            try { done = current.Step(this); }
            catch (Exception e)
            {
                Error(current.Name + ": " + e.Message);
                done = true;
            }
            finally { OS.Users.Elevated = elevated; }
            if (done) job = null;
            OS.Changed = true;
        }

        /// <summary>Bricht die laufende Arbeit ab: Escape im Terminal, oder eine Antwort, die nicht bestätigt.</summary>
        public void Cancel()
        {
            if (job != null && job.Stop(this)) job = null;
            OS.Changed = true;
        }

        /// <summary>Nimmt eine fertige Eingabezeile aus dem Terminal entgegen.</summary>
        public void Submit(string input)
        {
            if (answer != null)
            {
                AnswerHandler handler = answer;
                WriteLine(question + (Masked ? "" : input), LineStyle.Input);
                question = null;
                answer = null;
                Masked = false;
                Settings.ApplyKeyboard();
                // Wie bei Befehlen: Ein Fehler in der Antwort-Behandlung landet als Meldung im Terminal.
                try { handler(input); }
                catch (Exception e) { Error(e.Message); }
                return;
            }
            // Ein Befehl arbeitet noch: Die Eingabe ist kein neuer Befehl. Das Terminal nimmt dann ohnehin nur Escape an.
            if (job != null) return;
            WriteLine(Prompt + input, LineStyle.Input);
            if (input.Trim() == "") return;
            if (History.Count >= MaxHistory) History.RemoveAt(0);
            History.Add(input);
            Execute(input);
        }

        /// <summary>
        /// Führt eine Befehlszeile aus. Fehler eines Befehls landen als Meldung im Terminal. Mit | geht die Ausgabe eines Befehls
        /// als Input an den nächsten, mit &gt; und &gt;&gt; in eine Datei, mit &lt; kommt der Input des ersten aus einer Datei.
        /// </summary>
        public void Execute(string input)
        {
            List<bool> ops = new List<bool>();
            List<string> words = Split(input, ops);
            if (words.Count == 0) return;
            if (!ops.Contains(true)) { Run(words.ToArray()); return; }

            // Zerlegen: Befehle zwischen den |, nach < und > steht genau ein Dateiname, der Rest gehört wieder zum Befehl.
            List<List<string>> stages = new List<List<string>>();
            List<string> stage = new List<string>();
            string from = null, to = null;
            bool append = false;
            for (int i = 0; i < words.Count; i++)
            {
                if (!ops[i]) { stage.Add(words[i]); continue; }
                if (words[i] == "|")
                {
                    if (stage.Count == 0) { Error("Vor und nach | muss ein Befehl stehen."); return; }
                    if (to != null) { Error("> und >> gehen nur einmal, beim letzten Befehl."); return; }
                    stages.Add(stage);
                    stage = new List<string>();
                    continue;
                }
                if (i + 1 >= words.Count || ops[i + 1]) { Error("Nach " + words[i] + " fehlt der Dateiname."); return; }
                string file = Vfs.Resolve(CurrentDirectory, words[++i]);
                if (words[i - 1] == "<")
                {
                    if (from != null || stages.Count > 0) { Error("< geht nur einmal und nur beim ersten Befehl."); return; }
                    from = file;
                }
                else
                {
                    if (to != null) { Error("> und >> gehen nur einmal, beim letzten Befehl."); return; }
                    to = file;
                    append = words[i - 1] == ">>";
                }
            }
            if (stage.Count == 0) { Error("Vor und nach | muss ein Befehl stehen."); return; }
            stages.Add(stage);

            // Die Dateien vorher prüfen, mit denselben Regeln wie cat und write: Sonst liefe der Befehl umsonst.
            List<string> lines = null;
            if (from != null)
            {
                lines = ReadInput(from);
                if (lines == null) return;
            }
            if (to != null && !CanWrite(to)) return;
            // Wie unter Unix gibt es die Datei schon, während der Befehl läuft: ls > liste.txt listet liste.txt mit.
            bool created = to != null && !File.Exists(to);
            if (created)
            {
                try { File.WriteAllText(to, ""); }
                catch (Exception e) { Error((append ? ">> " : "> ") + to + ": " + e.Message); return; }
            }
            for (int i = 0; i < stages.Count; i++)
            {
                bool last = i == stages.Count - 1;
                Input = lines;
                capture = last && to == null ? null : new List<string>();
                try { Run(stages[i].ToArray()); }
                finally { lines = capture; capture = null; Input = null; }
                // Was nachfragt oder in Schritten arbeitet, käme erst nach der Pipe zum Zug. Es fängt dann gar nicht erst an.
                if (answer != null || job != null)
                {
                    question = null;
                    answer = null;
                    Masked = false;
                    Settings.ApplyKeyboard();
                    // Was Stop dazu ausgibt ("Abgebrochen, nichts gelöscht."), stünde doppelt neben der Meldung unten.
                    capture = new List<string>();
                    try { if (job != null && job.Stop(this)) job = null; }
                    finally { capture = null; }
                    if (created) File.Delete(to);
                    Error(stages[i][0] + ": Befehle mit Rückfrage oder in Schritten gehen nicht in einer Pipe oder Umleitung.");
                    return;
                }
            }
            if (to != null) WriteOutput(to, append, lines);
        }

        // Für <: Text einer Datei als Zeilen. null: Es ging nicht, der Grund steht im Terminal.
        private List<string> ReadInput(string path)
        {
            if (!Vfs.Available) { Error("Kein Dateisystem eingebunden."); return null; }
            if (!Vfs.CanAccess(OS.Users.Current, path, Access.Read)) { Error("Zugriff verweigert: " + path); return null; }
            if (!File.Exists(path)) { Error("Datei nicht gefunden: " + path); return null; }
            string text = File.ReadAllText(path).Replace("\r", "");
            List<string> lines = new List<string>(text.Split('\n'));
            // Ein Zeilenende am Schluss beginnt keine weitere Zeile, und eine leere Datei hat keine.
            if (lines[lines.Count - 1] == "") lines.RemoveAt(lines.Count - 1);
            return lines;
        }

        private bool CanWrite(string path)
        {
            if (!Vfs.Available) { Error("Kein Dateisystem eingebunden."); return false; }
            if (!Vfs.CanAccess(OS.Users.Current, path, Access.Write)) { Error("Zugriff verweigert: " + path); return false; }
            if (Directory.Exists(path)) { Error("Das ist ein Ordner: " + path); return false; }
            return true;
        }

        // Für > und >>: die Zeilen wie bei write ohne Zeilenende am Schluss. >> beginnt eine neue Zeile, wenn die Datei nicht leer ist.
        private void WriteOutput(string path, bool append, List<string> lines)
        {
            string text = string.Join("\n", lines);
            try
            {
                if (!append || !File.Exists(path)) { File.WriteAllText(path, text); return; }
                if (lines.Count == 0) return;
                if (new FileInfo(path).Length > 0) text = "\n" + text;
                File.AppendAllText(path, text);
            }
            catch (Exception e) { Error((append ? ">> " : "> ") + path + ": " + e.Message); }
        }

        /// <summary>
        /// Führt einen schon zerlegten Befehl aus: words[0] ist der Name, der Rest die Argumente.
        /// sudo ruft das direkt auf, damit Anführungszeichen nicht ein zweites Mal ausgewertet werden.
        /// </summary>
        public void Run(string[] words)
        {
            Command command = Find(words[0].ToLower());
            if (command == null)
            {
                Error("Unbekannter Befehl: " + words[0] + ". 'help' zeigt alle Befehle.");
                return;
            }
            if (!OS.Users.Allowed(OS.Users.Current, command.Required))
            {
                Error(Denied("'" + command.Name + "' ist Administratoren vorbehalten.", command.Required, command.Name));
                return;
            }
            string[] args = new string[words.Length - 1];
            for (int i = 0; i < args.Length; i++) args[i] = words[i + 1];
            try
            {
                command.Execute(args, this);
            }
            catch (Exception e)
            {
                Error(command.Name + ": " + e.Message);
            }
        }

        /// <summary>
        /// Meldung für ein fehlendes Recht. Hat der Nutzer es über eine Gruppe und nur sudo fehlt, sagt sie das,
        /// statt ihn glauben zu lassen, er dürfe es gar nicht.
        /// </summary>
        public static string Denied(string reason, Permission permission, string command)
        {
            if (OS.Users.HasPermission(OS.Users.Current, permission))
                return "Keine Berechtigung ohne sudo. Mit 'sudo " + command + "' geht es.";
            return "Keine Berechtigung: " + reason;
        }

        /// <summary>Fügt Argumente ab Index from wieder zu einem Text zusammen (für echo, write, send).</summary>
        public static string Join(string[] args, int from)
        {
            string s = "";
            for (int i = from; i < args.Length; i++) s += (i > from ? " " : "") + args[i];
            return s;
        }

        // Trennt an Leerzeichen. "Text in Anführungszeichen" bleibt ein Argument, auch der leere Text "". Außerhalb von
        // Anführungszeichen sind |, <, > und >> eigene Wörter, ops sagt für jedes Wort, ob es eines davon ist.
        private static List<string> Split(string input, List<bool> ops)
        {
            List<string> words = new List<string>();
            string word = "";
            bool quoted = false, hadQuote = false;
            for (int i = 0; i <= input.Length; i++)
            {
                bool end = i == input.Length; // Das Ende trennt immer, auch hinter einem offenen Anführungszeichen.
                char c = end ? ' ' : input[i];
                if (c == '"') { quoted = !quoted; hadQuote = true; continue; }
                bool op = !end && !quoted && (c == '|' || c == '<' || c == '>');
                if (end || (c == ' ' && !quoted) || op)
                {
                    if (word != "" || hadQuote) { words.Add(word); ops.Add(false); }
                    word = "";
                    hadQuote = false;
                    if (!op) continue;
                    bool twice = c == '>' && i + 1 < input.Length && input[i + 1] == '>';
                    words.Add(twice ? ">>" : c.ToString());
                    ops.Add(true);
                    if (twice) i++;
                    continue;
                }
                word += c;
            }
            return words;
        }
    }
}
