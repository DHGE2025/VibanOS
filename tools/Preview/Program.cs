using System;
using System.Collections.Generic;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using VibanOS.Cli;
using VibanOS.Cli.Commands;
using VibanOS.Core;
using VibanOS.Drivers;
using VibanOS.FileSystem;
using VibanOS.Games;
using VibanOS.Graphics;
using VibanOS.Gui;
using VibanOS.Interrupts;
using VibanOS.Memory;
using VibanOS.Processes;
using VibanOS.Sync;
using VibanOS.Syscalls;
using VibanOS.Users;
using T = VibanOS.Design.Tokens;

namespace VibanOS.Platform
{
    /// <summary>Attrappe für Platform/Hardware.cs: merkt sich nur, was aufgerufen wurde.</summary>
    public static class Hardware
    {
        public static bool ShutdownCalled;
        public static string SerialOut = "";

        /// <summary>null: format gelingt und die "Festplatte" (ein Ordner) entsteht. Sonst die Fehlermeldung.</summary>
        public static string FormatError;

        public static void Shutdown() { ShutdownCalled = true; }
        public static void Reboot() { }

        // Was VibanOS ins Protokoll auf der seriellen Schnittstelle geschrieben hat.
        public static readonly List<string> Logged = new List<string>();
        public static void Log(string text) { Logged.Add(text); }

        // Den Timer-Interrupt gibt es hier nicht: FireTimer spielt ihn, so oft die Prüfung will.
        private static Action timer;
        public static bool StartTimer(Action tick, int ms) { timer = tick; return true; }
        public static void FireTimer(int times) { for (int i = 0; i < times; i++) timer(); }
        public static byte In(int port)
        {
            if (port == 0x511) return FwCfgFiles == null ? (byte)0xFF : fwCfgPos < fwCfgData.Length ? fwCfgData[fwCfgPos++] : (byte)0;
            if (port == 0x61) return SpeakerControl;
            if (port == 0x3F8) return SerialIn.Count > 0 ? SerialIn.Dequeue() : (byte)0;
            return (byte)(SerialIn.Count > 0 ? 0x21 : 0x20); // COM1: Senderegister frei, Bit 0: Byte empfangen
        }

        // Bytes, die der Host an COM1 geschickt hat.
        public static readonly Queue<byte> SerialIn = new Queue<byte>();
        public static void HostSends(string text) { foreach (byte b in System.Text.Encoding.UTF8.GetBytes(text)) SerialIn.Enqueue(b); }

        public static void Out(int port, byte value)
        {
            if (port == 0x3F8) SerialOut += (char)value;
            else if (port == 0x61) SpeakerControl = value;
            else if (port == 0x42) { SpeakerDivisor = (SpeakerDivisor >> 8) | (value << 8); }
            else if (port == 0x43 && value == 0xB6) SpeakerDivisor = 0;
        }

        // PC-Speaker: Steuerport 0x61 (Bit 0 und 1 an: Ton) und der Teiler, wie er an PIT-Kanal 2 ging (erst unteres, dann oberes Byte).
        public static byte SpeakerControl = 0x30;
        public static int SpeakerDivisor;
        public static bool SpeakerOn { get { return (SpeakerControl & 0x03) == 0x03; } }

        public static void Out16(int port, ushort value) { if (port == 0x510) FwCfgSelect(value); }

        // fw_cfg wie in QEMU: Schlüssel an 0x510, Daten byteweise an 0x511. null: kein QEMU, der Port liefert 0xFF.
        public static List<KeyValuePair<string, string>> FwCfgFiles;
        private static byte[] fwCfgData = new byte[0];
        private static int fwCfgPos;
        private const int FwCfgFirstFile = 0x20;

        private static void FwCfgSelect(ushort key)
        {
            List<byte> data = new List<byte>();
            if (key == 0) data.AddRange(System.Text.Encoding.ASCII.GetBytes("QEMU"));
            else if (key == 0x19 && FwCfgFiles != null)
            {
                AddBigEndian(data, (uint)FwCfgFiles.Count, 4);
                for (int i = 0; i < FwCfgFiles.Count; i++)
                {
                    AddBigEndian(data, (uint)FwCfgFiles[i].Value.Length, 4);
                    AddBigEndian(data, (uint)(FwCfgFirstFile + i), 2);
                    AddBigEndian(data, 0, 2);
                    byte[] name = new byte[56];
                    System.Text.Encoding.ASCII.GetBytes(FwCfgFiles[i].Key).CopyTo(name, 0);
                    data.AddRange(name);
                }
            }
            else if (FwCfgFiles != null && key >= FwCfgFirstFile && key < FwCfgFirstFile + FwCfgFiles.Count)
                data.AddRange(System.Text.Encoding.ASCII.GetBytes(FwCfgFiles[key - FwCfgFirstFile].Value));
            fwCfgData = data.ToArray();
            fwCfgPos = 0;
        }

        private static void AddBigEndian(List<byte> data, uint value, int bytes)
        {
            for (int i = bytes - 1; i >= 0; i--) data.Add((byte)(value >> (8 * i)));
        }

        // Nur Kernel.cs bringt das Bild an den Bildschirm, und den übersetzt die Vorschau nicht.
        public static void Present(Surface screen, int x, int y, int width, int height, bool whole) { }

        // Nur virtio-gpu kann weniger Zeilen zeigen, als es hat. Kernel.cs fragt danach.
        public static bool CropScreen(int height) { return false; }

        // Bildschirm wie die VMware-SVGA-Grafik: schaltet um, lehnt aber zu große Auflösungen ab.
        public static int ScreenWidth = T.Size.ScreenWidth, ScreenHeight = T.Size.ScreenHeight;
        public static bool GermanKeyboard = true;
        public static int MaxPixels = 2048 * 1536; // so viel fasst der Grafikspeicher

        public static string ScreenName() { return "vmware-svga (Attrappe)"; }
        public static Resolution ScreenSize() { return new Resolution(ScreenWidth, ScreenHeight); }

        public static List<Resolution> ScreenModes()
        {
            int[] modes = { 640, 480, 800, 600, 1024, 768, 1280, 720, 1920, 1080, 2560, 1600 };
            List<Resolution> list = new List<Resolution>();
            for (int i = 0; i < modes.Length; i += 2) list.Add(new Resolution(modes[i], modes[i + 1]));
            return list;
        }

        public static bool SetScreenMode(int width, int height)
        {
            if (width * height > MaxPixels) return false;
            ScreenWidth = width;
            ScreenHeight = height;
            return true;
        }

        public static void SetKeyboardLayout(bool german) { GermanKeyboard = german; }

        /// <summary>Wie oft der freie Platz abgefragt wurde, und ob die Abfrage scheitern soll.</summary>
        public static int DiskSpaceCalls;
        public static bool DiskSpaceFails;

        public static bool DiskSpace(out ulong total, out ulong free)
        {
            DiskSpaceCalls++;
            total = 64UL * 1024 * 1024;
            free = 60UL * 1024 * 1024;
            return Vfs.Available && !DiskSpaceFails;
        }

        public static string FormatDisk()
        {
            if (FormatError == null) Directory.CreateDirectory(Vfs.Root);
            return FormatError;
        }

        // Netzwerkkarte wie e1000e im user-Netz von QEMU. Ein Ziel aus PingAnswers antwortet sofort auf jedes Echo. PingQueue sind
        // die angekommenen Antworten (ihre Nummern), der Test kann dort auch eine verspätete hineinlegen.
        public static bool NetworkPresent = true;
        public static uint NetworkAddress;
        public static readonly List<uint> PingAnswers = new List<uint> { 0x0A000202 };
        public static readonly List<int> PingQueue = new List<int>();
        public static int PingsSent;

        public static bool NetworkCard(out string name, out string mac)
        {
            name = NetworkPresent ? "e1000e" : null;
            mac = NetworkPresent ? "52:54:00:12:34:56" : null;
            return NetworkPresent;
        }

        public static bool NetworkLinkUp() { return NetworkPresent; }

        public static bool SetAddress(uint address, uint mask, uint gateway)
        {
            if (NetworkPresent) NetworkAddress = address;
            return NetworkPresent;
        }

        public static bool SendPing(uint address, ushort sequence)
        {
            if (!NetworkPresent || NetworkAddress == 0) return false;
            if (sequence == 1) PingQueue.Clear();
            PingsSent++;
            if (PingAnswers.Contains(address)) PingQueue.Add(sequence);
            return true;
        }

        // Wie COSMOS: Antworten mit anderer Nummer fallen beim Nachsehen weg.
        public static bool PingReply(ushort sequence)
        {
            while (PingQueue.Count > 0)
            {
                int first = PingQueue[0];
                PingQueue.RemoveAt(0);
                if (first == sequence) return true;
            }
            return false;
        }

        // Den Thread, wie COSMOS ihn führt, gibt es hier nicht. Auf Wunsch liefert die Attrappe erfundene Register,
        // damit sich der Befehl context prüfen lässt.
        public static bool FakeThreads;

        public static object CurrentThread() { return null; }

        public static ThreadInfo InspectThread(object thread)
        {
            if (!FakeThreads) return null;
            ThreadInfo info = new ThreadInfo();
            info.Id = 7;
            info.StackBase = 0x1000000;
            info.StackSize = Context.StackSize;
            info.Registers = new ulong[ThreadInfo.RegisterNames.Length];
            for (int i = 0; i < info.Registers.Length; i++) info.Registers[i] = 0x1000UL + (ulong)i;
            return info;
        }
    }
}

namespace VibanOS.Preview
{
    /// <summary>
    /// Selbsttest und Vorschau. Fährt VibanOS ohne COSMOS hoch, spielt eine Sitzung durch,
    /// prüft dabei die Grundfunktionen und speichert Bildschirmfotos und das Designsheet als PNG.
    /// Aufruf: dotnet run --project tools/Preview [zielordner]
    /// </summary>
    public static class Program
    {
        private static Desktop desktop;
        private static Surface screen;
        private static int checks;
        private static long animTime; // Uhr der Animationen, läuft nur, wenn der Test sie weiterstellt

        public static int Main(string[] args)
        {
            // Windows schriebe die Umlaute sonst in der Codepage der Konsole, die Werkstatt liest UTF-8.
            try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch (IOException) { }
            string output = Path.GetFullPath(args.Length > 0 ? args[0] : "preview");
            Directory.CreateDirectory(output);

            // Wegwerf-Festplatte: ein Ordner namens "mnt", damit die Pfade fast wie unter COSMOS aussehen (/mnt/home).
            // Er entsteht erst mit dem Befehl format. So beginnt der Selbsttest wie ein erster Start mit leerer Platte.
            string temp = Path.Combine(Path.GetTempPath(), "vibanos-" + Guid.NewGuid().ToString("N"));
            string disk = Path.Combine(temp, "mnt");
            string home = Path.Combine(disk, "home", "root");
            string userFile = Path.Combine(disk, "system", "users.txt");
            Directory.CreateDirectory(temp);
            Directory.SetCurrentDirectory(temp);
            Vfs.Init("mnt/");
            Fonts.Load();
            // Die Uhr, an der der Timer verschluckte Interrupts nachzählt, steht still, bis eine Prüfung sie stellt (VIB-14).
            timerClock = BootClock;
            InterruptManager.Clock = () => timerClock;
            OS.Boot();
            screen = new Surface(T.Size.ScreenWidth, T.Size.ScreenHeight);
            desktop = new Desktop(T.Size.ScreenWidth, T.Size.ScreenHeight);
            desktop.Clock = () => animTime;
            desktop.OnMouse(760, 470, false);

            // Erster Start: root vergibt sein Passwort und tippt es zweimal ein
            Check(!Vfs.Available && OS.Users.NeedsSetup && OS.Users.Current == null, "Erster Start verlangt die Einrichtung");
            Shot(output, "1-anmeldung");
            Type("geheim\nanders\n");
            Check(OS.Users.Current == null && OS.Users.NeedsSetup, "Zwei verschiedene Passwörter richten nichts ein");
            Type("geheim\ngeheim\n");
            Check(OS.Users.Current != null && OS.Users.Current.Name == "root", "root ist nach der Einrichtung angemeldet");
            Draw();
            Check(desktop.Active is TerminalWindow, "Nach der Anmeldung öffnet sich das Terminal");

            // Leere Festplatte einrichten (VIB-2)
            Type("ls\n");
            Check(Last().Style == LineStyle.Error, "Ohne Dateisystem melden Dateibefehle einen Fehler");
            Platform.Hardware.FormatError = "Keine Festplatte gefunden.";
            Type("format\nja\n");
            Check(Last().Text == "Keine Festplatte gefunden." && !Vfs.Available, "format meldet, warum es nicht geht");
            Platform.Hardware.FormatError = null;
            Type("format\nnein\n");
            Check(!Vfs.Available, "format fragt nach und lässt sich abbrechen");
            Type("format\nja\n");
            Check(Vfs.Available && File.ReadAllText(userFile).Contains("root") && !File.ReadAllText(userFile).Contains("geheim"),
                "format richtet die Platte ein und sichert die Nutzer ohne Klartext-Passwort");
            Check(Directory.Exists(home) && OS.Shell.CurrentDirectory == OS.Users.Current.HomeDirectory, "Nach format steht die Shell im eigenen Ordner");
            Type("format\n");
            Check(Last().Style == LineStyle.Error && !OS.Shell.Asking, "Eine eingerichtete Platte fasst format nicht an");

            // Shell (VIB-1)
            Type("echo Hallo VibanOS\n");
            Check(Last().Text == "Hallo VibanOS", "echo gibt den Text aus");
            Type("gibtsnicht\n");
            Check(Last().Style == LineStyle.Error, "Unbekannter Befehl meldet einen Fehler");
            Type("xyz");
            Press(Key.Down);
            Type("\n");
            Check(Last().Text.Contains("xyz"), "Pfeil ab lässt die getippte Eingabe stehen");
            Type("clear\n");

            CheckTabCompletion(home, output);

            // Dateisystem (VIB-2)
            Type("mkdir notizen\ncd notizen\nwrite plan.txt Erster Eintrag\ncat plan.txt\n");
            Check(Last().Text == "Erster Eintrag", "write und cat arbeiten zusammen");
            Type("write plan.txt\n");
            Check(Last().Style == LineStyle.Error && File.ReadAllText(Path.Combine(home, "notizen", "plan.txt")) == "Erster Eintrag",
                "write ohne Text leert die Datei nicht");
            Type("write leer.txt \"\"\n");
            Check(File.ReadAllText(Path.Combine(home, "notizen", "leer.txt")) == "", "Ein leerer Text in Anführungszeichen ist ein Argument");
            Type("cd ..\nrm notizen\n");
            Check(Last().Style == LineStyle.Error && Directory.Exists(Path.Combine(home, "notizen")), "rm löscht keinen vollen Ordner");
            Type("mkdir leer\ncd leer\nrm .\n");
            Check(Last().Style == LineStyle.Error && Directory.Exists(Path.Combine(home, "leer")), "rm löscht nicht den aktuellen Ordner");
            Type("cd ..\nrm leer\n");
            Check(!Directory.Exists(Path.Combine(home, "leer")), "rm löscht einen leeren Ordner");
            File.WriteAllText(Path.Combine(home, "windows.txt"), "eins\r\n\tzwei");
            Type("cat windows.txt\n");
            Check(Last().Text == "    zwei" && OS.Shell.Lines[OS.Shell.Lines.Count - 2].Text == "eins", "cat zeigt Windows-Zeilenenden und Tabulatoren sauber");
            Type("pwd\n");
            Check(Last().Text == OS.Users.Current.HomeDirectory, "pwd zeigt den aktuellen Ordner");
            Type("cp notizen/plan.txt kopie.txt\n");
            Check(File.ReadAllText(Path.Combine(home, "kopie.txt")) == "Erster Eintrag", "cp kopiert eine Datei");
            Type("cp kopie.txt notizen\n");
            Check(File.Exists(Path.Combine(home, "notizen", "kopie.txt")), "cp in einen Ordner legt die Datei hinein");
            Type("cp kopie.txt notizen/plan.txt\n");
            Check(Last().Style == LineStyle.Error && File.ReadAllText(Path.Combine(home, "notizen", "plan.txt")) == "Erster Eintrag",
                "cp überschreibt keine vorhandene Datei");
            Type("cp notizen anderswo\n");
            Check(Last().Style == LineStyle.Error && !Directory.Exists(Path.Combine(home, "anderswo")), "cp kopiert keine Ordner");
            Type("mv kopie.txt neu.txt\n");
            Check(!File.Exists(Path.Combine(home, "kopie.txt")) && File.Exists(Path.Combine(home, "neu.txt")), "mv benennt eine Datei um");
            Type("mv notizen archiv\n");
            Check(Directory.Exists(Path.Combine(home, "archiv")) && File.Exists(Path.Combine(home, "archiv", "plan.txt")), "mv benennt einen Ordner um");
            Type("mv archiv archiv/innen\n");
            Check(Last().Style == LineStyle.Error && Directory.Exists(Path.Combine(home, "archiv")), "mv schiebt keinen Ordner in sich selbst");
            Type("cd archiv\nmv /home/root/archiv /x\n");
            Check(Last().Style == LineStyle.Error && Directory.Exists(Path.Combine(home, "archiv")), "mv verschiebt nicht den Ordner, in dem die Shell steht");
            Type("cd /\nmv /home/root /verlegt\n");
            Check(Last().Text.StartsWith("Das braucht das System") && Directory.Exists(home), "mv verschiebt keinen Home-Ordner");
            Type("mv /system /verlegt\n");
            Check(Last().Text.StartsWith("Das braucht das System") && File.Exists(userFile), "mv verschiebt den Systemordner nicht, auch nicht für root");
            Type("mv /home /verlegt\n");
            Check(Last().Text.StartsWith("Das braucht das System") && Directory.Exists(home), "mv verschiebt den Ordner home nicht");
            Type("mv /system/users.txt /home/root/users.bak\n");
            Check(Last().Text.StartsWith("Das braucht das System") && File.Exists(userFile) && !File.Exists(Path.Combine(home, "users.bak")),
                "mv holt die Nutzerdatei nicht aus dem Systemordner");
            Type("rm /system/users.txt\n");
            Check(Last().Text.StartsWith("Das braucht das System") && File.Exists(userFile), "rm löscht die Nutzerdatei nicht, auch nicht für root");
            Type("write /home/zettel.txt x\nmv /home/zettel.txt /home/root/zettel.txt\n");
            Check(File.Exists(Path.Combine(home, "zettel.txt")), "Eine Datei direkt in home lässt sich verschieben, fest sind dort nur die Home-Ordner der Nutzer");
            Type("rm /home/root/zettel.txt\n");
            Type("rm /home/root\n");
            Check(Last().Text.StartsWith("Das braucht das System") && Directory.Exists(home), "rm löscht keinen Home-Ordner");
            Type("mkdir /home/fremd\nmv /home/fremd /home/fremd2\nrm /home/fremd2\n");
            Check(Last().Style != LineStyle.Error && !Directory.Exists(Path.Combine(disk, "home", "fremd")) && !Directory.Exists(Path.Combine(disk, "home", "fremd2")),
                "Ein Ordner in home, der keinem Nutzer gehört, lässt sich umbenennen und löschen");
            // Die Meldung muss von der Schutzregel kommen: Im Selbsttest scheiterte das Verschieben der Wurzel auch am Wirtssystem.
            Type("mv / /verlegt\n");
            Check(Last().Text.StartsWith("Das braucht das System") && Directory.Exists(home) && !Directory.Exists(Path.Combine(disk, "verlegt")), "mv verschiebt die Wurzel nicht");
            Type("rm /\n");
            Check(Last().Text.StartsWith("Das braucht das System"), "rm fasst die Wurzel nicht an");
            Type("cd /home/root\n");
            Type("mv neu.txt archiv\nmv archiv notizen\n");
            Check(File.Exists(Path.Combine(home, "notizen", "neu.txt")), "mv in einen Ordner legt die Datei hinein");
            // FAT unterscheidet Groß- und Kleinschreibung nicht. Dort wäre das Ziel die Quelle selbst.
            Type("mv notizen NOTIZEN\n");
            Check(Last().Text.StartsWith("Auf der Platte ist das derselbe Name") && Listed(home, "notizen") && !Listed(home, "NOTIZEN"),
                "mv auf denselben Namen in anderer Schreibweise fasst nichts an und sagt, warum");
            Type("mv notizen/neu.txt notizen\n");
            Check(Last().Text.StartsWith("Quelle und Ziel sind dasselbe") && File.Exists(Path.Combine(home, "notizen", "neu.txt")), "mv einer Datei in ihren eigenen Ordner fasst nichts an");
            Type("cp notizen/neu.txt notizen/NEU.TXT\n");
            // Der Inhalt zählt mit: Wo die Schreibweise nicht zählt, schriebe ein Kopieren auf sich selbst die Quelle leer.
            Check(Last().Text.StartsWith("Auf der Platte ist das derselbe Name") && !Listed(Path.Combine(home, "notizen"), "NEU.TXT")
                && File.ReadAllText(Path.Combine(home, "notizen", "neu.txt")) == "Erster Eintrag", "cp kopiert eine Datei nicht auf sich selbst");
            // Unter dem FAT-Kurznamen erkennt mv denselben Ordner nicht wieder und schöbe ihn sonst in sich selbst.
            Type("mv notizen NOTIZE~1/innen\n");
            Check(Last().Text.StartsWith("Ordner verschiebt mv nicht über einen Pfad mit ~") && Directory.Exists(Path.Combine(home, "notizen")),
                "mv verschiebt keinen Ordner über einen FAT-Kurznamen");
            Check(Vfs.Combine(Vfs.Root, "x") == Vfs.Root + "x" && Vfs.Combine(Vfs.Root + "home", "x") == Vfs.Root + "home" + Vfs.Separator + "x",
                "Ein Name hängt mit genau einem Trenner am Ordner, auch an der Wurzel");
            Type("cp notizen/plan.txt /\ncp notizen/plan.txt /\n");
            Check(File.Exists(Path.Combine(disk, "plan.txt")) && Last().Text == "Gibt es schon: " + Vfs.Root + "plan.txt", "cp in die Wurzel bildet den Pfad ohne doppelten Trenner");
            Type("rm /plan.txt\n");
            Type("mv fehlt.txt x.txt\n");
            Check(Last().Text.StartsWith("Nicht gefunden"), "mv meldet eine fehlende Quelle");
            Type("mv notizen/neu.txt neu kopie.txt\n");
            Check(Last().Text.StartsWith("Aufruf: mv") && File.Exists(Path.Combine(home, "notizen", "neu.txt")) && !File.Exists(Path.Combine(home, "neu")),
                "mv mit einem Argument zu viel fasst nichts an, etwa bei einem Namen mit Leerzeichen ohne Anführungszeichen");
            Type("mkdir \"zwei worte\"\nmv \"zwei worte\" \"drei kurze worte\"\n");
            bool renamed = Directory.Exists(Path.Combine(home, "drei kurze worte")) && !Directory.Exists(Path.Combine(home, "zwei worte"));
            Type("rm \"drei kurze worte\"\n");
            Check(renamed && !Directory.Exists(Path.Combine(home, "drei kurze worte")), "In Anführungszeichen gehen auch Namen mit Leerzeichen");
            Type("touch Neuer\nmkdir \"Neuer Ordner\"\nrm Neuer Ordner\n");
            Check(Last().Text.StartsWith("Zu viele Namen") && File.Exists(Path.Combine(home, "Neuer")) && Directory.Exists(Path.Combine(home, "Neuer Ordner")),
                "rm mit einem Namen zu viel löscht nichts: Ohne Anführungszeichen träfe es sonst still die Datei Neuer");
            Type("rm Neuer\nrm \"Neuer Ordner\"\n");
            // Die Sperre sitzt in FileCommand.Target und gilt damit für jeden Befehl, der seine Argumente ganz hereinreicht, nicht nur für rm.
            bool allRefuse = true;
            foreach (string command in new[] { "ls", "cd", "mkdir", "touch", "cat" })
            {
                Type(command + " eins zwei\n");
                allRefuse &= Last().Text.StartsWith("Zu viele Namen");
            }
            Check(allRefuse && !File.Exists(Path.Combine(home, "eins")) && !Directory.Exists(Path.Combine(home, "eins")),
                "Auch ls, cd, mkdir, touch und cat nehmen keinen Namen zu viel");

            // Ordner samt Inhalt kopieren und löschen (VIB-26). Beides arbeitet in Schritten, je Durchlauf der Kernel-Schleife einer (OS.Tick).
            Type("mkdir baum\nmkdir baum/ast\nmkdir baum/ast/zweig\nmkdir baum/leer\nwrite baum/wurzel.txt Wurzel\nwrite baum/ast/zweig/spitze.txt Spitze\n");
            byte[] big = new byte[200 * 1024]; // größer als ein Schritt von cp -r
            new Random(26).NextBytes(big);
            File.WriteAllBytes(Path.Combine(home, "baum", "ast", "gross.bin"), big);
            Type("cp -r baum kopie\n");
            bool stepwise = OS.Shell.Busy && OS.Shell.Prompt.StartsWith("cp -r: ") && !Directory.Exists(Path.Combine(home, "kopie"));
            Type("ls\n");
            Check(stepwise && OS.Shell.History[OS.Shell.History.Count - 1] == "cp -r baum kopie",
                "cp -r kehrt sofort zurück und arbeitet in Schritten, bis dahin nimmt die Shell keine Befehle an");
            Finish();
            Check(!OS.Shell.Busy && File.ReadAllText(Path.Combine(home, "kopie", "wurzel.txt")) == "Wurzel"
                && File.ReadAllText(Path.Combine(home, "kopie", "ast", "zweig", "spitze.txt")) == "Spitze" && Directory.Exists(Path.Combine(home, "kopie", "leer"))
                && File.ReadAllBytes(Path.Combine(home, "kopie", "ast", "gross.bin")).AsSpan().SequenceEqual(big)
                && Last().Text == "Kopiert nach " + Vfs.Combine(OS.Users.Current.HomeDirectory, "kopie") + " mit 3 Dateien und 3 Unterordnern.",
                "cp -r kopiert verschachtelte Ordner samt Inhalt, auch leere Ordner und große Dateien");
            Type("cp -r baum kopie\n");
            Finish();
            Check(File.Exists(Path.Combine(home, "kopie", "baum", "ast", "zweig", "spitze.txt")), "cp -r in einen vorhandenen Ordner legt die Kopie hinein");
            Type("cp -r baum kopie\n");
            Check(Last().Text.StartsWith("Gibt es schon") && !OS.Shell.Busy, "cp -r überschreibt nichts");
            Type("cp -r baum baum/ast/innen\n");
            Check(Last().Text == "Ein Ordner passt nicht in sich selbst." && !OS.Shell.Busy && !Directory.Exists(Path.Combine(home, "baum", "ast", "innen")),
                "cp -r kopiert keinen Ordner in sich selbst");
            Type("cp -r baum BAUM/innen\n");
            Check(Last().Text == "Ein Ordner passt nicht in sich selbst." && !OS.Shell.Busy, "cp -r erkennt sich selbst auch in anderer Schreibweise, die auf FAT nicht zählt");
            Type("cp -r baum BAUM~1/innen\n");
            Check(Last().Text.StartsWith("Ordner kopiert cp -r nicht über einen Pfad mit ~") && !OS.Shell.Busy, "cp -r nimmt keinen Pfad mit ~");
            Type("cp -r /system /home/root/sicherung\n");
            Check(Last().Text.StartsWith("Das braucht das System") && !OS.Shell.Busy && !Directory.Exists(Path.Combine(home, "sicherung")),
                "cp -r kopiert den Systemordner mit der Nutzerdatei nicht, auch nicht für root");
            Type("cp -r /home/root /sicherung\n");
            Check(Last().Text.StartsWith("Das braucht das System") && !OS.Shell.Busy && !Directory.Exists(Path.Combine(disk, "sicherung")), "cp -r fasst keinen Home-Ordner an");
            Type("cp -r baum teil\n");
            Until(() => Directory.Exists(Path.Combine(home, "teil", "ast")));
            Press(Key.Escape);
            Finish();
            Check(!Directory.Exists(Path.Combine(home, "teil")) && Last().Text == "Die angefangene Kopie ist wieder entfernt, nichts kopiert.",
                "Escape bricht cp -r ab und entfernt die angefangene Kopie");
            // Verschwindet eine Datei, bevor sie dran ist (etwa in der App Dateien gelöscht), bleibt keine halbe Kopie zurück.
            Type("cp -r kopie fehl\n");
            Until(() => Directory.Exists(Path.Combine(home, "fehl")));
            File.Delete(Path.Combine(home, "kopie", "ast", "zweig", "spitze.txt"));
            Finish();
            ShellLine failed = OS.Shell.Lines[OS.Shell.Lines.Count - 2];
            Check(!Directory.Exists(Path.Combine(home, "fehl")) && failed.Style == LineStyle.Error && failed.Text.StartsWith("cp: ")
                && Last().Text == "Die angefangene Kopie ist wieder entfernt, nichts kopiert.", "Scheitert cp -r mittendrin, entfernt es wieder, was es angelegt hat");
            Type("rm kopie\n");
            Check(Last().Text.EndsWith("Mit 'rm -r' samt Inhalt löschen.") && Directory.Exists(Path.Combine(home, "kopie")), "rm ohne -r sagt bei einem vollen Ordner, wie es geht");
            Type("rm -r kopie\n");
            Finish();
            Check(OS.Shell.Asking && OS.Shell.Prompt == "Ordner " + Vfs.Combine(OS.Users.Current.HomeDirectory, "kopie")
                + " mit 5 Dateien und 7 Unterordnern löschen? Zum Bestätigen 'ja' eingeben: " && Directory.Exists(Path.Combine(home, "kopie")),
                "rm -r liest erst alles ein und fragt dann nach, wie viel es löscht");
            Type("nein\n");
            Check(!OS.Shell.Busy && Directory.Exists(Path.Combine(home, "kopie")) && Last().Text == "Abgebrochen, nichts gelöscht.", "rm -r lässt sich bei der Rückfrage abbrechen");
            Type("rm -r kopie\n");
            Finish();
            Type("ja\n");
            OS.Tick();
            OS.Tick();
            Press(Key.Escape);
            Check(!OS.Shell.Busy && Directory.Exists(Path.Combine(home, "kopie")) && Last().Text == "Abgebrochen. 2 von 13 Einträgen sind schon gelöscht.",
                "Escape hält rm -r an und sagt, wie weit es gekommen ist");
            Type("rm -r kopie\n");
            Finish();
            Type("ja\n");
            Finish();
            Check(!Directory.Exists(Path.Combine(home, "kopie")) && Last().Text == "Gelöscht: " + Vfs.Combine(OS.Users.Current.HomeDirectory, "kopie") + " mit 3 Dateien und 7 Unterordnern.",
                "rm -r löscht verschachtelte Ordner samt Inhalt");
            Type("cd baum/ast\nrm -r /home/root/baum\n");
            Check(Last().Text.StartsWith("Darin steht gerade die Shell") && !OS.Shell.Busy && Directory.Exists(Path.Combine(home, "baum")),
                "rm -r löscht nicht den Ordner, in dem die Shell steht, auch nicht von weiter innen");
            Type("cd /home/root\nrm -r BAUM~1\n");
            Check(Last().Text.StartsWith("rm -r nimmt keinen Pfad mit ~") && !OS.Shell.Busy, "rm -r nimmt keinen Pfad mit ~, darunter erkennt es feste Ordner nicht");
            Type("rm -r " + Vfs.Root + "home\n");
            Check(Last().Text.StartsWith("Das braucht das System") && !OS.Shell.Busy && Directory.Exists(home), "rm -r /mnt/home wird abgelehnt");
            Type("rm -r /home/root\n");
            Check(Last().Text.StartsWith("Das braucht das System") && !OS.Shell.Busy && Directory.Exists(home), "rm -r löscht keinen Home-Ordner");
            Type("rm -r /system\n");
            Check(Last().Text.StartsWith("Das braucht das System") && !OS.Shell.Busy && File.Exists(userFile), "rm -r löscht den Systemordner nicht, auch nicht für root");
            Type("rm -r /\n");
            Check(Last().Text.StartsWith("Das braucht das System") && !OS.Shell.Busy, "rm -r fasst die Wurzel nicht an");
            Type("rm -r baum\n");
            Finish();
            Type("ja\n");
            Finish();
            Check(!Directory.Exists(Path.Combine(home, "baum")), "rm -r räumt auf");
            // Wie in der App Dateien: Die Einstellungen eines Nutzers gehen erst nach einer Warnung.
            Check(!File.Exists(Path.Combine(home, Settings.FileName)), "Vor der Prüfung gibt es noch keine Einstellungen von root");
            Type("write settings.txt x=y\nrm settings.txt\n");
            Check(OS.Shell.Asking && Shown("Achtung, Systemdatei: Darin stehen die Einstellungen von root") && File.Exists(Path.Combine(home, Settings.FileName)),
                "rm warnt vor dem Löschen der Einstellungen und fragt nach");
            Type("nein\n");
            Check(Last().Text == "Abgebrochen." && File.Exists(Path.Combine(home, Settings.FileName)), "Ohne 'ja' bleiben die Einstellungen");
            Type("rm -r settings.txt\nja\n");
            Check(!File.Exists(Path.Combine(home, Settings.FileName)), "Nach der Warnung löscht rm die Einstellungen, auch mit -r");
            Type("df\n");
            Check(Last().Text.Contains("64 MB gesamt") && Last().Text.Contains("60 MB frei"), "df zeigt Größe und freien Platz der Platte");
            Platform.Hardware.DiskSpaceFails = true;
            Type("df\n");
            Check(Last().Style == LineStyle.Error && Last().Text.StartsWith("Der freie Platz"), "df sagt, wenn sich der freie Platz nicht ermitteln lässt");
            Platform.Hardware.DiskSpaceFails = false;
            Check(Text.Bytes(0) == "0 Byte" && Text.Bytes(1023) == "1023 Byte" && Text.Bytes(1536) == "1,5 KB" && Text.Bytes(10239) == "9,9 KB"
                && Text.Bytes(10 * 1024) == "10 KB" && Text.Bytes(5UL << 30) == "5 GB" && Text.Bytes(ulong.MaxValue) == "16777216 TB",
                "Größen werden lesbar ausgegeben");
            Check(Text.Bytes((1UL << 20) - 1) == "1 MB" && Text.Bytes((1UL << 30) - 1) == "1 GB", "Knapp unter der nächsten Einheit steht 1 MB und nicht 1024 KB");
            Check(Text.Bytes(10968105) == "10 MB" && Text.Bytes(11010048) == "11 MB" && Text.Bytes(1073112678) == "1023 MB" && Text.Bytes(1073217536) == "1 GB",
                "Größen werden einmal gerundet, nicht zweimal: 10,46 MB sind 10 MB, erst 10,5 MB sind 11 MB");
            Type("cd ..\ncd ..\ncd ..\n");
            Check(OS.Shell.CurrentDirectory == Vfs.Root, "cd .. verlässt die Wurzel nicht");
            Type("cd home/root\n");
            Check(Vfs.Resolve(Vfs.Root + "home", "../a/./b") == Vfs.Root + "a" + Vfs.Separator + "b", "Pfade werden aufgelöst");
            Check(Vfs.Resolve(Vfs.Root + "home", Vfs.Root.TrimEnd('/')) == Vfs.Root, "Die Wurzel gilt auch ohne abschließenden Trenner");
            Check(Vfs.Resolve(Vfs.Root, "system./users.txt") == Vfs.SystemDirectory + Vfs.Separator + "users.txt", "Punkte am Namensende ergeben keinen zweiten Namen");

            // Prozesse und Scheduler (VIB-3)
            // PID 1 ist das Terminal: Jede offene App ist ein Prozess und bekommt ihren Anteil. Allein war es schon bei rm -r und cp -r dran.
            int terminalSteps = OS.Processes.Get(1).Steps;
            Type("start counter\nstart counter\nstart clock\n");
            for (int i = 0; i < 40; i++) OS.Tick();
            Check(OS.Processes.Get(1).Name == "terminal" && OS.Processes.Get(1).Steps == terminalSteps + 10 && OS.Processes.Get(2).Steps == 10
                && OS.Processes.Get(3).Steps == 10 && OS.Processes.Get(4).Steps == 10,
                "Round Robin verteilt die Schritte gleichmäßig");
            Type("ps\n");
            Check(OS.Shell.Lines[OS.Shell.Lines.Count - 3].Text.Contains("Zähler 10"), "ps zeigt die Ausgabe der Prozesse");
            int framesBefore = OS.Memory.Frames.FreeCount;
            Type("kill 3\n");
            Check(OS.Processes.Get(3) == null && OS.Memory.Frames.FreeCount == framesBefore + 1, "kill beendet den Prozess und gibt seinen Speicher frei");
            Type("start counter abc\n");
            Check(Last().Style == LineStyle.Error && OS.Processes.All.Count == 3, "start lehnt eine Priorität ab, die keine Zahl ist");

            // Signale (VIB-14)
            Process clock = OS.Processes.Get(4);
            clock.OnSignal(Signal.Stop);
            int stoppedAt = clock.Steps;
            for (int i = 0; i < 10; i++) OS.Tick();
            Check(clock.Steps == stoppedAt && clock.StateText == "angehalten", "Stop hält einen Prozess an");
            clock.OnSignal(Signal.Cont);
            for (int i = 0; i < 10; i++) OS.Tick();
            Check(clock.Steps > stoppedAt, "Cont lässt ihn weiterlaufen");
            framesBefore = OS.Memory.Frames.FreeCount;
            clock.OnSignal(Signal.Term);
            clock.OnSignal(Signal.Cont);
            Check(clock.State == ProcessState.Terminated && OS.Memory.Frames.FreeCount == framesBefore + 1,
                "Term beendet den Prozess endgültig und gibt seinen Speicher frei");
            Check(!Ipc.Mailbox.Send(2, 4, "hallo") && Ipc.Mailbox.Send(4, 2, "hallo"), "Nachrichten gehen nur an lebende Prozesse");
            Type("kill 4\n");

            // Speicher (VIB-5, VIB-7)
            Type("alloc 2 5\n");
            OS.Memory.WriteByte(2, 4096 + 7, 42);
            Check(OS.Memory.ReadByte(2, 4096 + 7) == 42, "Schreiben und Lesen über die Seitentabelle");
            Check(Throws(() => OS.Memory.ReadByte(2, 40 * 4096)), "Zugriff auf eine nicht zugeordnete Seite ist ein Page Fault");
            Check(Throws(() => OS.Memory.ReadByte(99, 0)), "Fremder Prozess ohne Seitentabelle wird abgewiesen");
            OS.Memory.TableOf(2).Pages[0].Access = PageAccess.Read;
            Check(Throws(() => OS.Memory.WriteByte(2, 0, 1)) && OS.Memory.Log.Count == 3, "Schreibschutz greift und wird protokolliert");
            OS.Memory.FreePage(2, 0);
            OS.Memory.FreePage(2, 1);
            Type("alloc 2 2\n");
            Check(!Throws(() => OS.Memory.WriteByte(2, 0, 1)) && OS.Memory.ReadByte(2, 4096 + 7) == 0, "Eine neu vergebene Seite ist leer und beschreibbar");
            Type("alloc 2 0\n");
            Check(Last().Style == LineStyle.Error, "alloc verlangt mindestens eine Seite");
            int frame1 = OS.Memory.TableOf(2).Pages[1].Frame;
            Type("translate 2 4103\n");
            Check(Last().Text.Contains("= " + (frame1 * 4096 + 7)) && Last().Style != LineStyle.Error, "translate rechnet Seite, Offset und Rahmen zur physischen Adresse");
            Type("translate 2 0x1007\n");
            Check(Last().Text.Contains("= " + (frame1 * 4096 + 7)), "translate versteht Adressen mit 0x");
            int logBefore = OS.Memory.Log.Count;
            Type("translate 2 " + (40 * 4096) + "\n");
            Check(Last().Style == LineStyle.Error && Last().Text.Contains("Page Fault") && OS.Memory.Log.Count == logBefore,
                "translate meldet einen Page Fault, ohne ihn als Zugriff zu protokollieren");
            Type("translate 2 -5\n");
            Check(Last().Style == LineStyle.Error, "translate lehnt negative Adressen ab");
            Type("pagetable 2\n");
            Check(Last().Text.StartsWith(OS.Memory.TableOf(2).Pages.Count - 1 + " "), "pagetable listet alle Seiten des Prozesses");
            int freeBefore = OS.Memory.Frames.FreeCount;
            Type("free 2 1\n");
            Check(!OS.Memory.TableOf(2).Pages[1].Present && OS.Memory.Frames.FreeCount == freeBefore + 1
                && OS.Memory.Frames.Owner[frame1] == FrameTable.Free, "free gibt die Seite und ihren Rahmen frei");
            Type("free 2 1\n");
            Check(Last().Style == LineStyle.Error && OS.Memory.Frames.FreeCount == freeBefore + 1, "free meldet eine Seite, die es nicht gibt");
            Type("pagetable 2\n");
            Check(OS.Shell.Lines[OS.Shell.Lines.Count - OS.Memory.TableOf(2).Pages.Count + 1].Text.Contains("nein"),
                "pagetable zeigt eine freigegebene Seite als nicht vorhanden");
            Type("translate 2 4103\n");
            Check(Last().Text.Contains("Page Fault"), "Nach free ist die Adresse ein Page Fault");

            // Speicherschutz (VIB-7)
            int logStart = OS.Memory.Log.Count;
            Type("protect 2 0 r\npoke 2 5 1\n");
            Check(Last().Style == LineStyle.Error && OS.Memory.TableOf(2).Pages[0].Access == PageAccess.Read && OS.Memory.Log.Count == logStart + 1,
                "protect setzt nur lesen, poke wird abgelehnt und protokolliert");
            Type("peek 2 5\n");
            Check(Last().Style != LineStyle.Error, "Lesen bleibt erlaubt");
            Type("protect 2 0 rw\npoke 2 5 0x2a\npeek 2 5\n");
            Check(Last().Text.EndsWith(": 42 (0x2a)"), "Nach rw schreibt poke, peek liest den Wert");
            Type("protect 2 0 rq\n");
            Check(Last().Style == LineStyle.Error, "protect lehnt unbekannte Rechte ab");
            Type("poke 2 5 300\n");
            Check(Last().Style == LineStyle.Error && OS.Memory.ReadByte(2, 5) == 42, "poke nimmt nur Werte bis 255");
            Type("memlog\n");
            Check(Last().Text.Contains("Schutzverletzung"), "memlog zeigt die abgelehnten Zugriffe");
            Type("start counter\n");
            int reader = OS.Processes.All[OS.Processes.All.Count - 1].Id;
            Type("share 2 0 " + reader + " r\n");
            int sharedPage = OS.Memory.TableOf(reader).Pages.Count - 1;
            Check(OS.Memory.TableOf(reader).Pages[sharedPage].Frame == OS.Memory.TableOf(2).Pages[0].Frame, "share blendet denselben Rahmen beim Ziel ein");
            Type("peek " + reader + " " + (sharedPage * 4096 + 5) + "\n");
            Check(Last().Text.EndsWith(": 42 (0x2a)"), "Das Ziel liest, was der Besitzer geschrieben hat");
            Type("poke " + reader + " " + (sharedPage * 4096 + 5) + " 1\n");
            Check(Last().Style == LineStyle.Error && OS.Memory.ReadByte(2, 5) == 42, "Mit nur lesen darf das Ziel nicht schreiben");
            int sharedFrame = OS.Memory.TableOf(2).Pages[0].Frame;
            Type("free 2 0\n");
            Check(OS.Memory.Frames.Owner[sharedFrame] == reader && OS.Memory.ReadByte(reader, sharedPage * 4096 + 5) == 42,
                "Gibt der Besitzer die Seite frei, bleibt der Rahmen beim anderen Prozess");
            Type("kill " + reader + "\n");
            Check(OS.Memory.Frames.Owner[sharedFrame] == FrameTable.Free, "Mit dem letzten Prozess wird der gemeinsame Rahmen frei");
            int processCount = OS.Processes.All.Count, freeFrames = OS.Memory.Frames.FreeCount, logBeforeDemo = OS.Memory.Log.Count;
            Type("memdemo\n");
            Check(OS.Processes.All.Count == processCount && OS.Memory.Frames.FreeCount == freeFrames && OS.Memory.Log.Count == logBeforeDemo + 3
                && OS.Shell.Lines[OS.Shell.Lines.Count - 2].Text.Contains("beendet"), "memdemo führt drei verbotene Zugriffe vor und räumt auf");
            Type("start counter\n");
            int hog = OS.Processes.All[OS.Processes.All.Count - 1].Id;
            Type("alloc " + hog + " 999\n");
            Check(Last().Style == LineStyle.Error && OS.Memory.Frames.FreeCount == 0, "alloc meldet, wenn der Speicher voll ist");
            Type("start clock\n");
            Check(Last().Style == LineStyle.Error && OS.Processes.All.Count == 3, "Ohne freien Rahmen startet kein Prozess");
            Type("kill " + hog + "\n");
            Check(OS.Memory.Frames.FreeCount > 0, "kill gibt alle Seiten des Prozesses frei");

            // Fragmentierung (VIB-6)
            int failFirst, failBest, failWorst;
            BlockAllocator first = FragtestCommand.Run(FitStrategy.First, out failFirst);
            BlockAllocator best = FragtestCommand.Run(FitStrategy.Best, out failBest);
            BlockAllocator worst = FragtestCommand.Run(FitStrategy.Worst, out failWorst);
            Check(first.ExternalPercent == 67 && best.ExternalPercent == 0 && worst.ExternalPercent == 34
                && failFirst == 1 && failBest == 1 && failWorst == 1, "fragtest: Best Fit lässt die wenigsten kleinen Lücken");
            int heapFree = OS.Memory.Frames.FreeCount;
            Type("malloc 3000\n");
            int heapAt = OS.Memory.HeapFrame;
            Check(heapAt >= 0 && OS.Memory.Frames.Owner[heapAt] == FrameTable.Kernel && OS.Memory.Frames.FreeCount == heapFree - MemoryManager.HeapFrames
                && OS.Memory.Heap.Get(1).Length == 3008, "malloc belegt Rahmen für den Blockbereich und rundet auf 16 Byte auf");
            Type("malloc 1K\nmalloc 1K\nmalloc 1K\nmfree 2\nmfree 3\n");
            Check(OS.Memory.Heap.Free.Count == 2 && OS.Memory.Heap.Free[0].Length == 2048, "Benachbarte freie Bereiche werden zusammengefasst");
            Type("strategy best\nmalloc 2K\n");
            Check(OS.Memory.Heap.Get(5).Start == 3008, "Best Fit nimmt die kleinste passende Lücke");
            Type("strategy worst\nmalloc 1K\n");
            Check(OS.Memory.Heap.Get(6).Start == 3008 + 2048 + 1024, "Worst Fit nimmt die größte Lücke");
            Type("strategy egal\n");
            Check(Last().Style == LineStyle.Error && OS.Memory.Heap.Strategy == FitStrategy.Worst, "strategy lehnt Unbekanntes ab");
            Type("strategy first\nmfree 5\nmalloc 40K\n");
            Check(Last().Style == LineStyle.Error && Last().Text.Contains("Frei sind nur"), "malloc meldet zu wenig freien Speicher");
            Type("malloc 26K\n");
            Check(Last().Style == LineStyle.Error && Last().Text.Contains("größte Lücke"), "malloc erklärt externe Fragmentierung");
            Type("fragstat\n");
            Check(OS.Shell.Lines[OS.Shell.Lines.Count - 2].Text.StartsWith("Externe Fragmentierung: ") && OS.Memory.Heap.ExternalPercent > 0,
                "fragstat zeigt die Kennzahlen");
            OS.Memory.Physical.Data[OS.Memory.HeapAddress(OS.Memory.Heap.Get(6))] = 77;
            Type("compact\n");
            Check(OS.Memory.Heap.Free.Count == 1 && OS.Memory.Heap.Get(4).Start == 3008 && OS.Memory.Heap.Get(6).Start == 4032 && OS.Memory.Physical.Data[OS.Memory.HeapAddress(OS.Memory.Heap.Get(6))] == 77,
                "compact schiebt die Blöcke samt Inhalt zusammen");
            Type("memmap\n");
            Check(OS.Shell.Lines[OS.Shell.Lines.Count - 5].Text.StartsWith("[AAAAAADDFF") && Last().Text.StartsWith("F  Block 6"), "memmap zeigt die Blöcke");
            Type("mfree 9\n");
            Check(Last().Style == LineStyle.Error, "mfree meldet einen Block, den es nicht gibt");
            Type("mfree 1\nmfree 4\nmfree 6\n");
            Check(OS.Memory.HeapFrame < 0 && OS.Memory.Frames.FreeCount == heapFree, "Ohne Blöcke gibt der Bereich seine Rahmen zurück");

            // Sperren (VIB-8)
            Type("start counter\nstart counter\nstart counter\n");
            int a = OS.Processes.All[2].Id, b = OS.Processes.All[3].Id, c = OS.Processes.All[4].Id;
            Mutex mutex = new Mutex("test");
            Check(mutex.Lock(a) && !mutex.Lock(b) && !mutex.Lock(c) && OS.Processes.Get(b).State == ProcessState.Blocked,
                "Eine belegte Sperre blockiert den nächsten Prozess");
            OS.Processes.Kill(b);
            mutex.Unlock(a);
            Check(mutex.Owner == c && OS.Processes.Get(c).State == ProcessState.Ready, "Die Sperre geht an den ersten Wartenden, den es noch gibt");
            OS.Processes.Kill(c);
            Check(mutex.Lock(a), "Stirbt der Besitzer, wird die Sperre beim nächsten Versuch frei");
            Semaphore semaphore = new Semaphore("test", 0);
            bool waited = !semaphore.Wait(a);
            semaphore.Signal();
            Check(waited && OS.Processes.Get(a).State == ProcessState.Ready && semaphore.Wait(a) && semaphore.Count == 0,
                "Eine Freigabe der Semaphore geht nicht verloren");
            OS.Processes.Kill(a);

            // Systemaufrufe (VIB-11, VIB-12)
            Syscall.ShellMode = ProcessMode.User;
            Check(Syscall.Invoke(SyscallNumber.Shutdown).Error == SyscallResult.Denied && !Platform.Hardware.ShutdownCalled,
                "Usermode darf nicht herunterfahren");
            Check(Syscall.Invoke(SyscallNumber.GetTime).Error == SyscallResult.Ok, "Usermode darf die Zeit lesen");
            Syscall.ShellMode = ProcessMode.Kernel;
            string syscallFile = Path.Combine(home, "syscall.txt");
            File.WriteAllText(syscallFile, "über read");
            SyscallResult openResult = Syscall.Invoke(SyscallNumber.OpenFile, syscallFile);
            int fd = openResult.Value is int ? (int)openResult.Value : -1;
            Check(openResult.Error == SyscallResult.Ok && fd == FileTable.First, "open liefert den ersten freien Dateideskriptor");
            Check((string)Syscall.Invoke(SyscallNumber.Read, fd).Value == "über read", "read liest die geöffnete Datei");
            Check(Syscall.Invoke(SyscallNumber.Close, fd).Error == SyscallResult.Ok && FileTable.Open.Count == 0, "close gibt den Deskriptor frei");
            Check(Syscall.Invoke(SyscallNumber.Read, fd).Error == SyscallResult.Failed, "read auf einen geschlossenen Deskriptor schlägt fehl");
            Check(Syscall.Invoke(SyscallNumber.OpenFile, Path.Combine(home, "gibtsnicht.txt")).Error == SyscallResult.Failed, "open meldet eine fehlende Datei");
            Type("strace on\ncat /home/root/syscall.txt\n");
            int traced = 0;
            for (int i = 0; i < OS.Shell.Lines.Count; i++)
                if (OS.Shell.Lines[i].Text.StartsWith("[strace]") && OS.Shell.Lines[i].Style == LineStyle.Muted) traced++;
            Check(Last().Text == "über read" && traced >= 3 && Syscall.Log[Syscall.Log.Count - 1].EndsWith("close = 0"),
                "strace on zeigt open, read und close von cat");
            Type("strace off\ncat /home/root/syscall.txt\n");
            Check(!Syscall.Trace && Last().Text == "über read" && !OS.Shell.Lines[OS.Shell.Lines.Count - 2].Text.StartsWith("[strace]"),
                "strace off schaltet das Protokoll ab");
            Type("syscall 6\n");
            Check(Last().Text.StartsWith("= 0  Wert:"), "syscall löst einen Systemaufruf direkt aus");
            Type("syscall 99\n");
            Check(Last().Style == LineStyle.Error && Last().Text.Contains("Unbekannt"), "syscall meldet eine unbekannte Nummer");
            Type("syscall 2 abc\n");
            Check(Last().Style == LineStyle.Error && Last().Text.Contains("Falsche Argumente"), "syscall prüft die Argumente");
            File.Delete(syscallFile);

            // Treiber und Interrupts (VIB-9, VIB-10, VIB-14)
            Platform.Hardware.SerialOut = ""; // die Initialisierung schreibt den Baudraten-Teiler auf denselben Port
            Type("send ping\n");
            Check(Platform.Hardware.SerialOut == "ping*10\n", "send schreibt die Nachricht mit Prüfsumme auf COM1");
            CheckSerial();
            OS.Shell.Clear();
            Type("drivers\n");
            Check(Shown("com1") && Shown("speaker") && Shown("PC-Speaker über PIT-Kanal 2, still"), "drivers zeigt alle Treiber mit Status");
            Type("driver stop com1\n");
            Check(OS.Drivers.Find("com1").Status == DriverStatus.Stopped && Shown("com1 ist gestoppt."), "driver stop hält einen Treiber an");
            Platform.Hardware.SerialOut = "";
            Type("send x\n");
            Check(Platform.Hardware.SerialOut == "" && Last().Style == LineStyle.Error, "Ein gestoppter Treiber sendet nichts");
            Type("driver start com1\ndriver start nix\n");
            Check(OS.Drivers.Find("com1").Status == DriverStatus.Running && Last().Style == LineStyle.Error, "driver start startet einen Treiber und kennt nur vorhandene");
            Platform.Hardware.SerialOut = "";
            Type("outb 0x3F8 65\ninb 0x61\n");
            Check(Platform.Hardware.SerialOut == "A" && Shown("0x41 (65) auf Port 0x3f8 geschrieben.") && Last().Text == "Port 0x61: 0x30 (48)",
                "outb und inb greifen direkt auf Ports zu");
            Type("outb 0x10000 1\n");
            Check(Last().Style == LineStyle.Error, "outb prüft den Port");
            Syscall.ShellMode = ProcessMode.User;
            Type("inb 0x61\n");
            Check(Last().Style == LineStyle.Error && Last().Text.Contains("Kernelmode"), "inb geht nur im Kernelmode");
            Syscall.ShellMode = ProcessMode.Kernel;
            Type("beep 440 30\n");
            Check(OS.Shell.Busy && Platform.Hardware.SpeakerOn && Platform.Hardware.SpeakerDivisor == 1193182 / 440, "beep schaltet den Ton mit dem passenden Teiler an");
            Platform.Hardware.FireTimer(3);
            OS.Tick();
            Check(!OS.Shell.Busy && !Platform.Hardware.SpeakerOn, "Nach der Dauer ist der Ton aus");
            Type("beep 440 5000\n");
            Press(Key.Escape);
            Check(!OS.Shell.Busy && !Platform.Hardware.SpeakerOn, "Escape bricht beep ab und schaltet den Ton aus");
            Type("beep 5 100\n");
            Check(Last().Style == LineStyle.Error && !Platform.Hardware.SpeakerOn, "beep prüft die Frequenz");
            Driver broken = new BrokenDriver();
            Check(!broken.Start() && broken.Status == DriverStatus.Stopped, "Ein Treiber ohne seine Hardware bleibt gestoppt");
            int interrupts = OS.Interrupts.Entries.Count;
            OS.Interrupts.Register(InterruptManager.Timer, "Timer", null);
            Check(OS.Interrupts.Entries.Count == interrupts, "Ein Interrupt wird nicht doppelt eingetragen");

            // Nutzer und Rechte (VIB-16, VIB-17)
            Type("useradd Anna!\n");
            Check(Last().Style == LineStyle.Error && !OS.Shell.Asking, "useradd prüft den Namen, bevor es nach dem Passwort fragt");
            Type("useradd bert\n");
            Press(Key.Up);
            Type("\n");
            Check(OS.Users.Find("bert") == null, "In einer Passwortabfrage gibt es keinen Verlauf");
            Type("useradd anna\ntopsecret\n");
            Check(OS.Users.Find("anna") != null, "useradd legt nach der Passwortabfrage einen Nutzer an");
            Check(!Shown("topsecret"), "Ein eingetipptes Passwort steht weder im Terminal noch im Verlauf");
            UserManager reloaded = new UserManager();
            reloaded.Load();
            Check(reloaded.Find("anna") != null && reloaded.CheckPassword(reloaded.Find("anna"), "topsecret")
                && !reloaded.CheckPassword(reloaded.Find("anna"), "falsch"), "Nutzer überstehen einen Neustart");
            string users = File.ReadAllText(userFile);
            File.WriteAllText(userFile, "kaputt\nx;y;z;;;\n" + users + "7;;s;h;mnt/home/;users\n9;anna;s;h;mnt/home/anna;users\n");
            reloaded = new UserManager();
            reloaded.Load();
            Check(reloaded.All.Count == 2 && reloaded.CheckPassword(reloaded.Find("root"), "geheim")
                && reloaded.CheckPassword(reloaded.Find("anna"), "topsecret"), "Kaputte Zeilen der Nutzerdatei sperren niemanden aus");
            File.WriteAllText(userFile, users);
            File.Move(userFile, userFile + ".new");
            reloaded = new UserManager();
            reloaded.Load();
            Check(!reloaded.NeedsSetup && reloaded.Find("anna") != null, "Ein unterbrochenes Speichern der Nutzerdatei führt nicht zur Ersteinrichtung");
            File.Move(userFile + ".new", userFile);
            using (new FileStream(userFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) // gesperrt: Lesen scheitert
            {
                reloaded = new UserManager();
                reloaded.Load();
            }
            Check(reloaded.LoadError != null && !reloaded.NeedsSetup && !reloaded.Save() && File.ReadAllText(userFile) == users,
                "Eine unlesbare Nutzerdatei führt nicht zur Ersteinrichtung und wird nicht überschrieben");
            Directory.CreateDirectory(userFile + ".new"); // ein Ordner im Weg: Schreiben scheitert
            Check(!OS.Users.Save() && File.ReadAllText(userFile) == users, "Scheitert das Schreiben, bleibt die bisherige Nutzerdatei unversehrt");
            Directory.Delete(userFile + ".new");
            Check(OS.Users.Save() && File.ReadAllText(userFile) == users, "Danach lässt sich die Nutzerdatei wieder schreiben");
            Check(Tail(UserManager.Hash("a", "salz")) != Tail(UserManager.Hash("b", "salz")) || Tail(UserManager.Hash("b", "salz")) != Tail(UserManager.Hash("c", "salz")),
                "Auch die letzten Stellen des Passwort-Hashs hängen vom Passwort ab");

            // Skripte (VIB-28): sh führt je Durchlauf der Kernel-Schleife eine Zeile aus, mit Variablen, if, for und sleep.
            OS.Shell.Clear(); // Der Test zählt nur die neuen Zeilen im begrenzten Terminalpuffer.
            Type("cd /home/root\n");
            string rootHome = Path.Combine(disk, "home", "root");
            File.WriteAllText(Path.Combine(rootHome, "probe.sh"), "#!/bin/sh\n# Kommentar\r\nname=Welt\n\necho \"Hallo $name\"\nfor x in a \"b c\"\n  echo Runde $x\ndone\n"
                + "if $name == Welt\necho gleich\nelse\necho ungleich\nfi\nif ! exists gibtsnicht\nif \"\" != \"$leer\"\necho falsch\nfi\necho fehlt\nfi\nfor y in\necho LEER\ndone\n");
            Type("sh probe.sh\n");
            Check(OS.Shell.Busy && OS.Shell.Prompt == "sh probe.sh: Zeile 1 von 22, Escape bricht ab", "sh kehrt sofort zurück und zeigt, in welcher Zeile das Skript steht");
            OS.Tick();
            Check(!Shown("Hallo Welt") && OS.Shell.Variable("name") == "Welt" && OS.Shell.Prompt.StartsWith("sh probe.sh: Zeile 3 von"),
                "sh überspringt Kommentare und leere Zeilen und führt je Durchlauf eine Zeile aus");
            OS.Tick();
            Check(Last().Text == "Hallo Welt", "Variablen werden in der nächsten Zeile ersetzt");
            Finish();
            // Ab der Zeile "Hallo Welt" suchen, nicht ab einer gemerkten Zeilenzahl: Die Shell hebt nur 300 Zeilen auf.
            // Ist sie voll, fallen oben Zeilen weg und die Zahl bleibt gleich, die neuen Zeilen lägen dann davor.
            List<string> printed = new List<string>();
            for (int i = OS.Shell.Lines.FindLastIndex(l => l.Text == "Hallo Welt") + 1; i < OS.Shell.Lines.Count; i++) printed.Add(OS.Shell.Lines[i].Text);
            Check(string.Join("|", printed) == "Runde a|Runde b c|gleich|fehlt", "for, if, else, exists und ! laufen wie erwartet: " + string.Join("|", printed));

            File.WriteAllText(Path.Combine(rootHome, "fehler.sh"), "echo eins\n\nunsinn\necho drei\n");
            Type("sh fehler.sh\n");
            Finish();
            Check(Last().Text == "sh fehler.sh: abgebrochen nach dem Fehler in Zeile 3." && Last().Style == LineStyle.Error && OS.Shell.Lines[OS.Shell.Lines.Count - 3].Text == "eins" && !OS.Shell.Busy,
                "Ein Fehler bricht das Skript mit der Nummer seiner Zeile ab");
            File.WriteAllText(Path.Combine(rootHome, "kaputt.sh"), "echo x\nfor i in 1 2\nif a == a\ndone\n");
            Type("sh kaputt.sh\n");
            Check(Last().Text == "sh kaputt.sh, Zeile 4: done ohne passendes for." && !OS.Shell.Busy, "sh prüft vorher, ob if/fi und for/done zusammenpassen");
            File.WriteAllText(Path.Combine(rootHome, "kaputt.sh"), "if a == a\necho x\n");
            Type("sh kaputt.sh\n");
            Check(Last().Text == "sh kaputt.sh, Zeile 1: Zu diesem if fehlt fi." && !OS.Shell.Busy, "Ein offenes if meldet sh mit seiner Zeile");
            File.WriteAllText(Path.Combine(rootHome, "kaputt.sh"), "if a = a\necho UNERREICHT\nfi\n");
            Type("sh kaputt.sh\n");
            Finish();
            Check(Last().Text == "sh kaputt.sh: abgebrochen nach dem Fehler in Zeile 1." && !Shown("UNERREICHT"), "Eine falsch geschriebene Bedingung ist ein Fehler");
            Type("sh fehlt.sh\n");
            Check(Last().Text.StartsWith("Skript nicht gefunden: ") && !OS.Shell.Busy, "sh sagt, wenn es das Skript nicht gibt");

            // Rückfragen und Arbeit in Schritten mitten im Skript: Das Skript wartet, bis sie fertig sind.
            Directory.CreateDirectory(Path.Combine(rootHome, "weg", "innen"));
            File.WriteAllText(Path.Combine(rootHome, "frage.sh"), "write settings.txt x=y\nrm settings.txt\nrm -r weg\necho weiter\n");
            Type("sh frage.sh\n");
            Finish();
            Check(OS.Shell.Asking && OS.Shell.Busy && Shown("Achtung, Systemdatei"), "sh wartet auf die Antwort einer Rückfrage");
            Type("nein\n");
            Finish();
            Check(OS.Shell.Asking && OS.Shell.Prompt.Contains("weg") && File.Exists(Path.Combine(rootHome, Settings.FileName)),
                "Eine abgelehnte Rückfrage ist kein Fehler, das Skript geht weiter bis zum nächsten Befehl mit Rückfrage");
            Type("ja\n");
            Finish();
            Check(!OS.Shell.Busy && !Directory.Exists(Path.Combine(rootHome, "weg")) && Last().Text == "weiter",
                "rm -r läuft im Skript in Schritten zu Ende, danach geht das Skript weiter");
            File.Delete(Path.Combine(rootHome, Settings.FileName));

            // sleep und Escape
            Check(SleepCommand.Parse("2", out long ms2) && ms2 == 2000 && SleepCommand.Parse("0.5", out long ms3) && ms3 == 500 && SleepCommand.Parse(".25", out long ms4) && ms4 == 250
                && !SleepCommand.Parse("x", out _) && !SleepCommand.Parse("601", out _) && !SleepCommand.Parse("-1", out _) && !SleepCommand.Parse("1,5", out _) && !SleepCommand.Parse(".", out _),
                "sleep liest Sekunden mit Punkt, ohne Ländereinstellung");
            File.WriteAllText(Path.Combine(rootHome, "warten.sh"), "sleep 5\necho NIEMALS\n");
            Type("sh warten.sh\n");
            OS.Tick();
            OS.Tick();
            Check(OS.Shell.Busy && OS.Shell.Prompt.StartsWith("sleep: noch "), "sleep wartet, ohne die Kernel-Schleife anzuhalten, und zeigt die Restzeit");
            Press(Key.Escape);
            Check(!OS.Shell.Busy && Last().Text == "sh warten.sh: abgebrochen in Zeile 1." && !Shown("NIEMALS"), "Escape bricht sleep und das Skript dahinter ab");
            Type("sleep 1\n");
            Check(OS.Shell.Busy, "sleep geht auch ohne Skript");
            Finish();
            Check(!OS.Shell.Busy, "sleep ist nach der Zeit fertig");

            // Variablen in der Shell
            Type("gruss=\"Hallo Welt\"\necho $gruss und ${gruss}! \\$gruss kostet 5$\n");
            Check(Last().Text == "Hallo Welt und Hallo Welt! $gruss kostet 5$", "Variablen gelten auch im Terminal, \\$ ist ein echtes Dollarzeichen");
            Type("echo [$unbekannt] $USER $HOME\n");
            Check(Last().Text == "[] root " + OS.Users.Current.HomeDirectory, "Unbekannte Variablen sind leer, USER und HOME kommen vom System");
            Type("USER=mallory\n");
            Check(Last().Style == LineStyle.Error && OS.Shell.Variable("USER") == "root", "Feste Variablen lassen sich nicht setzen");
            Type("set\n");
            Check(Shown("gruss=Hallo Welt"), "set zeigt die Variablen");
            Type("start counter\n");
            int started = OS.Processes.All[OS.Processes.All.Count - 1].Id;
            Type("echo $!\nkill $!\n");
            Check(Shown(started + "") && Last().Text == "Prozess " + started + " beendet.", "$! ist der zuletzt gestartete Prozess");

            // set -x, sh in sh, Grenze
            File.WriteAllText(Path.Combine(rootHome, "innen.sh"), "set -x\necho x\nset +x\necho still\n");
            File.WriteAllText(Path.Combine(rootHome, "aussen.sh"), "sh innen.sh\necho zurück\n");
            Type("sh aussen.sh\n");
            Finish();
            Check(Shown(OS.Shell.CommandPrompt + "echo x") && !Shown(OS.Shell.CommandPrompt + "echo still") && Last().Text == "zurück",
                "set -x zeigt Befehle wie getippt, ein Skript kann ein anderes starten");
            File.WriteAllText(Path.Combine(rootHome, "selbst.sh"), "sh selbst.sh\n");
            Type("sh selbst.sh\n");
            Finish();
            Check(!OS.Shell.Busy && Shown("Zu viele Skripte ineinander") && Last().Text == "sh selbst.sh: abgebrochen nach dem Fehler in Zeile 1.",
                "Ein Skript, das sich selbst startet, endet nach " + ScriptJob.MaxDepth + " Ebenen");

            // Nutzerwechsel mitten im Skript
            Type("sh warten.sh\n");
            OS.Tick();
            VibanOS.Users.User me = OS.Users.Current;
            OS.Users.Current = OS.Users.Find("anna");
            Finish();
            OS.Users.Current = me;
            Check(!OS.Shell.Busy && Shown("sh warten.sh beendet, weil der Nutzer gewechselt hat.") && !Shown("NIEMALS"), "Ein Skript läuft nicht als anderer Nutzer weiter");

            // Die Vorführung (VIB-4)
            int errors = OS.Shell.Errors;
            Type("sh -p demo.sh\n");
            Check(Shown("# demo.sh: Vorführung von VibanOS"), "sh -p zeigt das eingebaute Skript");
            int processes = OS.Processes.All.Count;
            Type("cd /\nsh demo.sh\n");
            Finish();
            Check(OS.Shell.Errors == errors && Last().Text.StartsWith("Fertig.") && !Directory.Exists(Path.Combine(rootHome, "vorfuehrung"))
                && OS.Shell.CurrentDirectory == OS.Users.Current.HomeDirectory, "sh demo.sh läuft ohne Fehler durch und räumt auf");
            Check(Shown(OS.Shell.CommandPrompt + "kill ") && Shown("== 5. Treiber"), "demo.sh zeigt die Befehle und alle Teile");
            Shot(output, "9-skript-demo");
            Type("geheimnis=42\n"); // sieht der nächste Nutzer nicht

            Type("logout\n");
            Check(OS.Users.Current == null, "logout sperrt den Schreibtisch");
            Check(OS.Shell.Lines.Count == 0 && OS.Shell.History.Count == 0, "logout räumt Ausgaben und Verlauf für den nächsten Nutzer weg");
            LoginScreen login = new LoginScreen();
            for (int i = 0; i < 3; i++) { login.OnKey(Key.None, 'x'); login.OnKey(Key.Enter, '\n'); }
            foreach (char ch in "geheim\n") login.OnKey(ch == '\n' ? Key.Enter : Key.None, ch);
            Check(OS.Users.Current == null, "Während der Sperre nach drei Fehlversuchen hilft auch das richtige Passwort nicht");
            Check(!login.CaretShown, "Während der Sperre fehlt die Einfügemarke, das Feld nimmt nichts an");
            DateTime now = DateTime.Now;
            Check(!login.LockExpired(now) && login.LockExpired(now.AddSeconds(6)) && !login.LockExpired(now.AddSeconds(7)),
                "Die Sperre nach drei Fehlversuchen läuft ab und meldet das genau einmal");
            Check(login.CaretShown, "Nach der Sperre ist die Einfügemarke gleich wieder da");
            Type("\tfalsch\n");
            Check(OS.Users.Current == null, "Falsches Passwort wird abgelehnt");
            Shot(output, "2-anmeldung-fehler");
            File.WriteAllText(Path.Combine(disk, "home", "anna", ShCommand.Autostart), "gruss=Hallo\necho \"$gruss $USER [$geheimnis]\"\n");
            Type("topsecret\n");
            Check(OS.Users.Current.Name == "anna", "Tab wechselt den Nutzer, anna meldet sich an");
            Finish();
            Check(Last().Text == "Hallo anna []" && !OS.Shell.Busy, "Nach der Anmeldung läuft autostart.sh, Variablen des Vorgängers sind weg");
            File.Delete(Path.Combine(disk, "home", "anna", ShCommand.Autostart));
            Type("shutdown\n");
            Check(Last().Style == LineStyle.Error && !Platform.Hardware.ShutdownCalled, "Normale Nutzer dürfen nicht herunterfahren");
            int linesBeforeTab = OS.Shell.Lines.Count;
            Type("cd /sy\t\t");
            bool noSuggestion = OS.Shell.Lines.Count == linesBeforeTab;
            Press(Key.Enter);
            Check(noSuggestion && OS.Shell.History[OS.Shell.History.Count - 1] == "cd /sy",
                "Tab ergänzt den geschützten Systemordner für normale Nutzer nicht");
            Type("cat /SYSTEM./us\t\t\n");
            Check(OS.Shell.History[OS.Shell.History.Count - 1] == "cat /SYSTEM./us" && Last().Text.StartsWith("Zugriff verweigert"),
                "Tab schlägt keine Namen aus einem geschützten Verzeichnis vor");
            Type("useradd eve\n");
            Check(Last().Text.StartsWith("Keine Berechtigung") && !OS.Shell.Asking && OS.Users.Find("eve") == null, "Normale Nutzer legen keine Nutzer an");
            Type("format\n");
            Check(Last().Text.StartsWith("Keine Berechtigung") && !OS.Shell.Asking, "Normale Nutzer dürfen format nicht aufrufen");
            Type("passwd\nfalsch\n");
            Check(Last().Style == LineStyle.Error && !OS.Shell.Asking && OS.Users.CheckPassword(OS.Users.Current, "topsecret"),
                "passwd ändert nichts ohne das alte Passwort");
            Type("kill 1\n");
            Check(OS.Processes.Get(1) != null, "Normale Nutzer dürfen fremde Prozesse nicht beenden");
            Type("block 1\n");
            Check(Last().Text.StartsWith("Keine Berechtigung") && OS.Processes.Get(1).State != ProcessState.Blocked,
                "Normale Nutzer blockieren fremde Prozesse nicht");
            int pagesBefore = OS.Memory.TableOf(1).Pages.Count;
            Type("alloc 1 1\n");
            Check(Last().Style == LineStyle.Error && OS.Memory.TableOf(1).Pages.Count == pagesBefore, "Normale Nutzer geben fremden Prozessen keinen Speicher");
            Type("cat /system/users.txt\n");
            Check(Last().Text.StartsWith("Zugriff verweigert"), "Normale Nutzer lesen die Nutzerdatei nicht");
            Type("write ../../SYSTEM/users.txt x\n");
            Check(Last().Text.StartsWith("Zugriff verweigert") && File.ReadAllText(userFile) == users, "Der Systemordner ist auch in anderer Schreibweise gesperrt");
            Type("cat /system~1/users.txt\n");
            Check(Last().Text.StartsWith("Zugriff verweigert"), "Der FAT-Kurzname des Systemordners (SYSTEM~1) ist normalen Nutzern gesperrt");
            Type("rm /system/users.txt\n");
            Check(Last().Text.StartsWith("Zugriff verweigert") && File.Exists(userFile), "Normale Nutzer löschen nichts im Systemordner");
            Type("touch system\ncp system /\n");
            Check(Last().Text == "Zugriff verweigert: " + Vfs.SystemDirectory, "Auch mit der Wurzel als Ziel landet nichts unter dem Namen des Systemordners");
            Type("touch /neu.txt\n");
            Check(Last().Text == "Zugriff verweigert: " + Vfs.Root + "neu.txt", "Normale Nutzer legen nichts in der Wurzel an (VIB-18)");
            Type("rm system\n");
            File.WriteAllText(Path.Combine(disk, "home", "root", ShCommand.Autostart), "write untergeschoben.txt x\n");
            Type("logout\n\tgeheim\n");
            Check(OS.Users.Current.Name == "root", "root meldet sich wieder an");
            Check(!OS.Shell.Busy && Last().Text.StartsWith(ShCommand.Autostart + " übersprungen") && !File.Exists(Path.Combine(disk, "home", "root", "untergeschoben.txt")),
                "autostart.sh läuft nicht für root, solange jeder in fremde Home-Ordner schreiben darf");
            File.Delete(Path.Combine(disk, "home", "root", ShCommand.Autostart));
            Type("cat /system/users.txt\n");
            Check(Last().Style != LineStyle.Error, "Administratoren dürfen in den Systemordner");

            // Gruppen, Rechte und sudo (VIB-17)
            string groupFile = Path.Combine(Vfs.SystemDirectory, "groups.txt");
            Type("groups\n");
            Check(Last().Text == "admin", "groups zeigt die Gruppen des angemeldeten Nutzers");
            Type("perms anna\n");
            Check(Last().Text == "anna hat keine Systemrechte.", "Normale Nutzer haben keine Systemrechte");
            Type("groupadd team\ngroupadd team\n");
            Check(Last().Style == LineStyle.Error && OS.Users.FindGroup("team") != null && File.Exists(groupFile), "groupadd legt eine Gruppe an, aber nur einmal");
            Type("usermod -aG team anna\nusermod -aG admin anna\ngroups anna\n");
            Check(Last().Text == "users team admin", "usermod -aG nimmt in Gruppen auf");
            Type("usermod -aG niemand anna\n");
            Check(Last().Style == LineStyle.Error, "usermod meldet eine unbekannte Gruppe");
            Type("usermod -rG admin root\n");
            Check(Last().Style == LineStyle.Error && UserManager.InGroup(OS.Users.Find("root"), UserManager.AdminGroup), "root bleibt in admin");
            Type("groupdel admin\n");
            Check(Last().Style == LineStyle.Error && OS.Users.FindGroup("admin") != null, "Die Gruppe admin lässt sich nicht löschen");
            File.AppendAllText(groupFile, "kaputt\n5;admin;\n");
            reloaded = new UserManager();
            reloaded.Load();
            Check(reloaded.FindGroup("team") != null && UserManager.InGroup(reloaded.Find("anna"), "team") && UserManager.InGroup(reloaded.Find("anna"), "admin")
                && reloaded.HasPermission(reloaded.Find("anna"), Permission.Shutdown), "Gruppen überstehen einen Neustart, admin behält alle Rechte");
            Type("su anna\nshutdown\n");
            Check(Last().Text.Contains("sudo shutdown") && !Platform.Hardware.ShutdownCalled, "Auch Admins fahren ohne sudo nicht herunter und erfahren, wie es geht");
            Type("cat /system/users.txt\n");
            Check(Last().Text.StartsWith("Zugriff verweigert"), "Ohne sudo kommen Admins nicht in den Systemordner");
            Type("perms\n");
            Check(Last().Text == "Diese Rechte gelten nur mit sudo." && Shown("Shutdown            über admin"), "perms zeigt Rechte mit ihrer Gruppe");
            Type("sudo nichts\n");
            Check(Last().Style == LineStyle.Error && !OS.Shell.Asking, "sudo meldet einen unbekannten Befehl, ohne nach dem Passwort zu fragen");
            Type("sudo useradd eve\nfalsch\n");
            Check(Last().Text == "Falsches Passwort." && !OS.Shell.Asking && OS.Users.Find("eve") == null, "sudo macht nichts ohne das richtige Passwort");
            Type("sudo useradd eve\ntopsecret\nevepw\n");
            Check(OS.Users.Find("eve") != null && !OS.Users.Elevated && !Shown("evepw"), "Mit sudo legt ein Admin Nutzer an");
            Type("useradd fritz\n");
            Check(Last().Text.StartsWith("Keine Berechtigung") && OS.Users.Find("fritz") == null, "sudo gilt nur für den einen Befehl");
            Type("sudo cat \"/system/users.txt\"\ntopsecret\n");
            Check(Last().Style != LineStyle.Error, "Mit sudo kommt ein Admin in den Systemordner");
            // rm -r arbeitet in Schritten (VIB-26). Namen mit ~ sind Administratoren vorbehalten, und sudo gilt für alle Schritte.
            string kram = Path.Combine(disk, "home", "anna", "kram");
            Directory.CreateDirectory(kram);
            File.WriteAllText(Path.Combine(kram, "ALT~1.TXT"), "x");
            Type("rm -r /home/anna/kram\n");
            Finish();
            Check(!OS.Shell.Busy && Last().Text.StartsWith("Zugriff verweigert: ") && Last().Text.EndsWith("Nichts gelöscht.") && File.Exists(Path.Combine(kram, "ALT~1.TXT")),
                "rm -r prüft jede Datei einzeln und löscht nichts, wenn eine nicht erlaubt ist");
            Type("sudo rm -r /home/anna/kram\ntopsecret\n");
            Finish();
            bool askedElevated = OS.Shell.Asking && !OS.Users.Elevated;
            Type("ja\n");
            Finish();
            Check(askedElevated && !Directory.Exists(kram) && !OS.Users.Elevated && Last().Text.StartsWith("Gelöscht: "),
                "sudo gilt für alle Schritte von rm -r, dazwischen und danach nicht");
            Type("su eve\nevepw\nsudo useradd fritz\n");
            Check(OS.Users.Current.Name == "eve" && Last().Text.Contains("nicht in der Gruppe admin") && !OS.Shell.Asking, "Wer nicht in admin ist, darf sudo nicht benutzen");
            Type("groupadd bande\n");
            Check(Last().Text.StartsWith("Keine Berechtigung") && OS.Users.FindGroup("bande") == null, "Normale Nutzer legen keine Gruppen an");
            Type("su\ngeheim\n");
            string eveHome = OS.Users.Find("eve").HomeDirectory;
            Type("userdel eve\nja\nusermod -rG admin anna\ngroupdel team\n");
            Check(OS.Users.FindGroup("team") == null && !UserManager.InGroup(OS.Users.Find("anna"), "team") && !UserManager.InGroup(OS.Users.Find("anna"), "admin")
                && !File.ReadAllText(groupFile).Contains("team"), "groupdel löscht die Gruppe und trägt ihre Mitglieder aus");
            Directory.Delete(eveHome);

            // su, login, userdel (VIB-16)
            Type("su niemand\n");
            Check(Last().Style == LineStyle.Error && !OS.Shell.Asking, "su meldet einen unbekannten Nutzer, ohne nach dem Passwort zu fragen");
            string suFolder = OS.Shell.CurrentDirectory;
            Type("su anna\n");
            Check(OS.Users.Current.Name == "anna" && !OS.Shell.Asking, "root wechselt mit su ohne Passwort");
            Type("userdel root\n");
            Check(Last().Text.StartsWith("Keine Berechtigung") && !OS.Shell.Asking, "Normale Nutzer löschen keine Nutzer");
            Type("su\nfalsch\n");
            Check(OS.Users.Current.Name == "anna" && Last().Style == LineStyle.Error, "su wechselt nicht ohne das richtige Passwort");
            Type("su\ngeheim\n");
            Check(OS.Users.Current.Name == "root" && OS.Shell.CurrentDirectory == suFolder && !Shown("geheim"),
                "su ohne Namen wechselt zu root, der Ordner bleibt, das Passwort steht nirgends");
            Type("login anna\nfalsch\n");
            Check(OS.Users.Current.Name == "root" && Last().Text == "Anmeldung fehlgeschlagen.", "login mit falschem Passwort ändert nichts");
            Type("login niemand\n");
            Check(OS.Shell.Asking && OS.Shell.Masked, "login fragt auch bei einem unbekannten Namen nach dem Passwort");
            Type("x\nlogin\nanna\ntopsecret\n");
            Check(OS.Users.Current.Name == "anna" && OS.Shell.Lines.Count == 1 && OS.Shell.History.Count == 0
                && OS.Shell.CurrentDirectory == OS.Users.Current.HomeDirectory, "login meldet neu an: leeres Terminal, kein Verlauf, eigener Ordner");
            Type("login root\ngeheim\n");
            Check(OS.Users.Current.Name == "root", "login zurück zu root");
            Type("useradd carl\nkarl\nuserdel carl\nnein\n");
            Check(OS.Users.Find("carl") != null && Last().Text == "Abgebrochen.", "userdel löscht erst nach einem ja");
            Type("userdel root\n");
            Check(Last().Style == LineStyle.Error && OS.Users.Find("root") != null, "root lässt sich nicht löschen");
            Type("userdel nobody\n");
            Check(Last().Style == LineStyle.Error && !OS.Shell.Asking, "userdel meldet einen unbekannten Nutzer");
            string carlHome = OS.Users.Find("carl").HomeDirectory;
            Type("userdel carl\nja\n");
            reloaded = new UserManager();
            reloaded.Load();
            Check(OS.Users.Find("carl") == null && reloaded.Find("carl") == null && Directory.Exists(carlHome),
                "userdel löscht den Nutzer dauerhaft, sein Ordner bleibt");
            Directory.Delete(carlHome);

            // Nutzerwahl am Anmeldebildschirm: Klick aufs Bild, Nutzer wechseln, neuen Nutzer anlegen
            Type("logout\n");
            LoginScreen screenLogin = desktop.Login;
            Draw();
            Check(screenLogin.Animating(animTime), "Nach dem Abmelden blendet die Anmeldung ein");
            animTime += T.Motion.Appear;
            Check(!screenLogin.Animating(animTime), "Danach steht die Anmeldung still");

            // Einfügemarke im Feld: blinkt, steht beim Tippen still und wandert mit, fehlt in der Nutzerwahl
            int caretPixels = T.Size.Caret * Fonts.Body.LineHeight * screen.Scale * screen.Scale;
            Draw();
            int caretX, typedX, unused, empty = Caret(out caretX);
            Check(screenLogin.CaretShown && empty == caretPixels, "Im leeren Feld steht die Einfügemarke");
            animTime += T.Motion.Blink;
            bool blinked = Draw();
            Check(blinked && !screenLogin.CaretShown && Caret(out unused) == 0 && dirtyArea * 100 < (long)screen.Width * screen.Height,
                "Die Einfügemarke blinkt, dabei entsteht nur ihr kleiner Ausschnitt neu (" + dirtyArea + " Punkte)");
            animTime += T.Motion.Blink;
            Check(Draw() && screenLogin.CaretShown && Caret(out unused) == caretPixels, "Nach einem Takt ist sie wieder da");
            animTime += T.Motion.Blink / 2;
            Type("ab");
            animTime += T.Motion.Blink - 1;
            Draw();
            int typed = Caret(out typedX);
            Check(screenLogin.CaretShown && typed == caretPixels, "Beim Tippen steht die Einfügemarke still und blinkt erst danach weiter");
            Check(typedX == caretX + T.Size.Caret + 2 * T.Space.M, "Die Einfügemarke wandert hinter den letzten Punkt");
            Press(Key.Escape);

            ClickAt(screenLogin.AvatarCenter());
            Check(screenLogin.Picking && screenLogin.Animating(animTime), "Ein Klick auf das Nutzerbild fächert die Nutzerwahl auf");
            Check(!screenLogin.CaretShown, "In der Nutzerwahl hat das Feld keine Einfügemarke");
            animTime += T.Motion.Picker / 3;
            OS.Changed = true;
            Draw();
            SavePng(screen, Path.Combine(output, "2-nutzerwahl-halb.png"));
            Shot(output, "2-nutzerwahl");
            Check(!screenLogin.Animating(animTime), "Danach steht die Nutzerwahl still");
            Press(Key.Escape);
            Check(!screenLogin.Picking && OS.Users.Current == null && screenLogin.Animating(animTime), "Esc schließt die Nutzerwahl, die Bilder fallen zurück");
            Settle();
            ClickAt(screenLogin.AvatarCenter());
            int[] annaTile = screenLogin.TileCenter(1);
            desktop.OnMouse(annaTile[0], annaTile[1], false);
            Press(Key.Enter);
            Type("topsecret\n");
            Check(OS.Users.Current.Name == "anna", "Die Maus markiert ein Nutzerbild, die Eingabetaste wählt es");
            Type("logout\n");
            Settle();
            ClickAt(screenLogin.AvatarCenter());
            ClickAt(screenLogin.TileCenter(1));
            Check(!screenLogin.Picking, "Ein Klick auf einen Nutzer schließt die Nutzerwahl");
            Type("topsecret\n");
            Check(OS.Users.Current.Name == "anna", "Der gewählte Nutzer meldet sich an");
            Type("logout\n");
            ClickAt(screenLogin.AvatarCenter());
            ClickAt(screenLogin.TileCenter(OS.Users.All.Count));
            Check(screenLogin.Creating, "Das Plus in der Nutzerwahl legt einen neuen Nutzer an");
            Settle();
            Type("Dora");
            Draw();
            int nameX, named = Caret(out nameX);
            Check(screenLogin.CaretShown && named == caretPixels && nameX == caretX + T.Size.Caret + Fonts.Body.Measure("dora"),
                "Beim Anlegen steht die Einfügemarke hinter dem getippten Namen");
            Press(Key.Escape);
            Check(!screenLogin.Creating && !screenLogin.Picking, "Esc bricht das Anlegen ab");
            ClickAt(screenLogin.AvatarCenter());
            Press(Key.Right); // markiert ist anna, das Feld daneben ist das Plus
            Press(Key.Enter);
            Type("Anna\n");
            Check(screenLogin.Creating && OS.Users.All.Count == 2, "Einen vergebenen Namen nimmt die Anmeldung nicht an");
            Press(Key.Escape);
            ClickAt(screenLogin.AvatarCenter());
            ClickAt(screenLogin.TileCenter(OS.Users.All.Count));
            Settle();
            Type("Dora\nblume\nblüte\n");
            Check(screenLogin.Creating && OS.Users.Find("dora") == null, "Zwei verschiedene Passwörter legen niemanden an");
            Check(screenLogin.Animating(animTime), "Bei ungleichen Passwörtern schüttelt sich das Feld");
            animTime += T.Motion.Shake / 4;
            OS.Changed = true;
            Draw();
            SavePng(screen, Path.Combine(output, "2-schuetteln.png"));
            Settle();
            Type("blume\n");
            Shot(output, "2-neuer-nutzer");
            Type("blume\n");
            User dora = OS.Users.Find("dora");
            Check(dora != null && OS.Users.Current == dora && UserManager.InGroup(dora, UserManager.UserGroup) && !UserManager.InGroup(dora, UserManager.AdminGroup)
                && OS.Shell.CurrentDirectory == dora.HomeDirectory && Directory.Exists(dora.HomeDirectory),
                "Am Anmeldebildschirm entsteht ohne Admin ein normaler Nutzer mit eigenem Ordner und ist gleich angemeldet");
            Check(!File.ReadAllText(userFile).Contains("blume"), "In der Nutzerdatei steht kein Passwort im Klartext");
            reloaded = new UserManager();
            reloaded.Load();
            Check(reloaded.CheckPassword(reloaded.Find("dora"), "blume"), "Der neue Nutzer übersteht einen Neustart");
            Type("logout\n");
            ClickAt(screenLogin.AvatarCenter());
            ClickAt(screenLogin.TileCenter(0));
            Type("geheim\n");
            Check(OS.Users.Current.Name == "root", "Über die Nutzerwahl zurück zu root");
            Type("userdel dora\nja\n");
            Directory.Delete(dora.HomeDirectory, true);
            Check(OS.Users.All.Count == 2, "dora ist wieder weg");

            // Fenster und Maus
            desktop.Open(Icons.About);
            Window about = desktop.Active;
            Click(about.X + T.Space.M + T.Size.Control / 2, about.Y + T.Size.TitleBar / 2);
            Check(desktop.Active is TerminalWindow, "Der rote Knopf schließt das Fenster");
            Window terminal = desktop.Active;
            int oldX = terminal.X;
            int gripX = terminal.X + 300, gripY = terminal.Y + 10;
            desktop.OnMouse(gripX, gripY, true);
            desktop.OnMouse(gripX - 50, gripY, true);
            desktop.OnMouse(gripX - 60, gripY, false); // Bewegung und Loslassen kommen im selben Durchlauf an
            Check(terminal.X == oldX - 60, "Fenster lassen sich an der Titelleiste ziehen, auch der letzte Schritt beim Loslassen zählt");
            desktop.OnMouse(gripX, gripY, false);
            Check(terminal.X == oldX - 60, "Ein losgelassenes Fenster folgt der Maus nicht mehr");
            int dockRow = T.Size.ScreenHeight - T.Space.S - T.Space.M - T.Size.DockIcon / 2, dockTop = dockRow - T.Size.DockIcon / 2 - T.Space.S;
            desktop.OnMouse(terminal.X + terminal.Width - 5, terminal.Y + 10, true);
            desktop.OnMouse(0, T.Size.ScreenHeight - 1, true);
            Check(terminal.X + terminal.Width >= T.Size.DockIcon && terminal.Y + T.Size.TitleBar <= dockTop,
                "Ein Fenster lässt sich nicht ganz aus dem Bildschirm oder unter das Dock ziehen");
            desktop.OnMouse(300, 300, false); // nicht in der Ecke loslassen, sonst dockt es dort an
            Check(terminal.Snapped == 0, "Mitten auf dem Bildschirm losgelassen dockt ein Fenster nicht an");

            // Fenstergröße an Rändern und Ecken ziehen
            terminal.X = 200; terminal.Y = 100;
            int termW = terminal.Width, termH = terminal.Height;
            int edgeX = terminal.X + termW + 2, edgeY = terminal.Y + 200; // knapp außerhalb des rechten Rands
            desktop.OnMouse(edgeX, edgeY, false);
            Draw();
            Check(screen.Pixels[edgeY * screen.Width + edgeX - 8] == unchecked((int)T.Color.CursorEdge)
                && screen.Pixels[edgeY * screen.Width + edgeX] == unchecked((int)T.Color.CursorFill),
                "Über dem rechten Rand zeigt der Zeiger einen Doppelpfeil mit der Maus in der Mitte");
            desktop.OnMouse(edgeX, edgeY, true);
            desktop.OnMouse(edgeX + 40, edgeY + 30, true);
            desktop.OnMouse(edgeX + 50, edgeY + 30, false);
            Check(terminal.Width == termW + 50 && terminal.Height == termH && terminal.X == 200,
                "Am rechten Rand wird das Fenster breiter, auch der letzte Schritt beim Loslassen zählt");
            Draw();
            desktop.OnMouse(edgeX, edgeY, false);
            Check(terminal.Width == termW + 50, "Ein losgelassener Rand folgt der Maus nicht mehr");
            desktop.OnMouse(400, 300, false);
            Draw();
            Check(screen.Pixels[300 * screen.Width + 400] == unchecked((int)T.Color.CursorEdge), "Im Fenster ist der Zeiger wieder ein Pfeil");
            int cornerX = terminal.X + 1, cornerY = terminal.Y + 1;
            desktop.OnMouse(cornerX, cornerY, true);
            desktop.OnMouse(cornerX + 2000, cornerY + 2000, false);
            Check(terminal.Width == terminal.MinWidth && terminal.Height == terminal.MinHeight
                && terminal.X + terminal.Width == 200 + termW + 50 && terminal.Y + terminal.Height == 100 + termH,
                "An der linken oberen Ecke schrumpft das Fenster bis zur Mindestgröße, rechts unten bleibt es stehen");
            Draw();
            cornerX = terminal.X - 2; cornerY = terminal.Y + 3;
            desktop.OnMouse(cornerX, cornerY, true);
            desktop.OnMouse(cornerX - 100, 0, false);
            Check(terminal.Y == T.Size.MenuBar && terminal.X == 200 + termW + 50 - terminal.MinWidth - 100 && terminal.Y + terminal.Height == 100 + termH,
                "Nach oben wächst ein Fenster höchstens bis an die Menüleiste");
            int bottomEdge = terminal.Y + terminal.Height - 2;
            desktop.OnMouse(terminal.X + terminal.Width / 2, bottomEdge, true);
            desktop.OnMouse(terminal.X + terminal.Width / 2, bottomEdge + 40, false);
            Check(terminal.Height == 100 + termH - T.Size.MenuBar + 40, "Am unteren Rand wird das Fenster höher");
            Draw();
            int infoBefore = OS.Processes.All.Count;
            desktop.Open(Icons.About);
            Window aboutBox = desktop.Active;
            Settle();
            int aboutEdge = aboutBox.X + aboutBox.Width + 2;
            desktop.OnMouse(aboutEdge, aboutBox.Y + 100, true);
            desktop.OnMouse(aboutEdge + 60, aboutBox.Y + 100, false);
            Check(aboutBox.Width == 400, "Auch Info lässt sich an den Rändern größer ziehen");
            Draw();
            aboutEdge = aboutBox.X + aboutBox.Width + 2;
            desktop.OnMouse(aboutEdge, aboutBox.Y + 100, true);
            desktop.OnMouse(aboutEdge - 300, aboutBox.Y + 100, false);
            Check(aboutBox.Width == 340, "Kleiner als zu Beginn wird Info nicht, sonst passt der Inhalt nicht");
            Click(ControlX(aboutBox, Window.CloseButton), aboutBox.Y + T.Size.TitleBar / 2);
            Settle();
            Check(OS.Processes.All.Count == infoBefore, "Info ist wieder zu");
            Click(ControlX(terminal, Window.ZoomButton), terminal.Y + T.Size.TitleBar / 2);
            Settle();
            int zoomedW = terminal.Width;
            desktop.OnMouse(terminal.X + terminal.Width - 1, terminal.Y + 200, true);
            desktop.OnMouse(terminal.X + terminal.Width - 101, terminal.Y + 200, false);
            Check(!terminal.Zoomed && terminal.Width == zoomedW - 100, "Ein vergrößertes Fenster lässt sich verkleinern und gilt dann nicht mehr als vergrößert");
            terminal.X = oldX - 60; terminal.Y = 100; terminal.Width = termW; terminal.Height = termH;
            OS.Changed = true;
            Draw();

            // Andocken: an einen Bildschirmrand gezogen füllt ein Fenster diese Hälfte, in einer Ecke ein Viertel
            int areaX = T.Space.S, areaY = T.Size.MenuBar + T.Space.S, areaW = T.Size.ScreenWidth - 2 * T.Space.S;
            int areaH = T.Size.ScreenHeight - (T.Size.DockIcon + T.Space.S + T.Space.M) - T.Space.S - T.Space.S - areaY;
            int halfW = (areaW - T.Space.S) / 2, halfH = (areaH - T.Space.S) / 2;
            int probe = (areaY + areaH - 20) * screen.Width + 100; // links unten in der Hälfte, nicht unter dem Fenster
            int beforeSnap = screen.Pixels[probe];
            desktop.OnMouse(terminal.X + 300, terminal.Y + 10, true);
            desktop.OnMouse(0, 60, true);
            Draw();
            Check(screen.Pixels[probe] != beforeSnap, "Am linken Rand zeigt eine Fläche, wohin das Fenster andockt");
            SavePng(screen, Path.Combine(output, "5-andocken.png"));
            desktop.OnMouse(0, 60, false);
            Settle();
            Check(terminal.Snapped == Window.EdgeLeft && terminal.X == areaX && terminal.Y == areaY && terminal.Width == halfW && terminal.Height == areaH,
                "Am linken Rand losgelassen füllt das Fenster die linke Hälfte");
            Check(screen.Pixels[probe] != beforeSnap, "Nach dem Andocken liegt das Fenster dort, wo die Fläche war");
            desktop.OnMouse(terminal.X + 300, terminal.Y + 10, true);
            desktop.OnMouse(700, 300, true);
            Check(terminal.Snapped == 0 && terminal.Width == termW && terminal.Height == termH && terminal.X < 700 && terminal.X + terminal.Width > 700,
                "Weggezogen bekommt ein angedocktes Fenster seine alte Größe zurück und bleibt unter der Maus");
            desktop.OnMouse(T.Size.ScreenWidth - 1, 0, false);
            Settle();
            Check(terminal.Snapped == (Window.EdgeRight | Window.EdgeTop) && terminal.X + terminal.Width == areaX + areaW && terminal.Y == areaY
                && terminal.Width == halfW && terminal.Height == halfH, "In der Ecke rechts oben losgelassen füllt das Fenster dieses Viertel");
            desktop.OnMouse(terminal.X + 200, terminal.Y + 10, true);
            desktop.OnMouse(T.Size.ScreenWidth / 2, T.Size.ScreenHeight - 1, false);
            Settle();
            Check(terminal.Snapped == Window.EdgeBottom && terminal.Y + terminal.Height == areaY + areaH && terminal.Width == areaW && terminal.Height == halfH,
                "Am unteren Rand losgelassen füllt das Fenster die untere Hälfte");
            desktop.OnMouse(terminal.X + 200, terminal.Y + 10, true);
            desktop.OnMouse(T.Size.ScreenWidth / 2, 0, false);
            Settle();
            Check(terminal.Snapped == Window.EdgeTop && terminal.Y == areaY && terminal.Height == halfH, "Am oberen Rand losgelassen füllt das Fenster die obere Hälfte");
            Click(ControlX(terminal, Window.ZoomButton), terminal.Y + T.Size.TitleBar / 2);
            Settle();
            Check(terminal.Zoomed && terminal.Snapped == 0 && terminal.Width == areaW, "Der grüne Knopf vergrößert auch ein angedocktes Fenster");
            Click(ControlX(terminal, Window.ZoomButton), terminal.Y + T.Size.TitleBar / 2);
            Settle();
            Check(!terminal.Zoomed && terminal.Width == termW && terminal.Height == termH, "Danach stellt er die Größe von vor dem Andocken her");
            desktop.Open(Icons.About);
            Settle();
            Window snapAbout = desktop.Active;
            desktop.OnMouse(snapAbout.X + 200, snapAbout.Y + 10, true);
            desktop.OnMouse(0, 300, false);
            Settle();
            Check(snapAbout.Snapped == Window.EdgeLeft && snapAbout.Width == halfW, "Auch Info dockt an");

            // Liegt in einer Hälfte schon ein Fenster, teilen sich beide sie
            desktop.Open(Icons.Terminal); // nach vorn, damit der Griff an der Titelleiste es trifft
            desktop.OnMouse(terminal.X + 200, terminal.Y + 10, true);
            desktop.OnMouse(T.Size.ScreenWidth - 1, T.Size.ScreenHeight / 2 + 100, false);
            Settle();
            Check(terminal.Snapped == Window.EdgeRight && terminal.Height == areaH, "Rechts losgelassen füllt das Terminal die rechte Hälfte");
            desktop.Open(Icons.About);
            desktop.OnMouse(snapAbout.X + 200, snapAbout.Y + 10, true);
            desktop.OnMouse(T.Size.ScreenWidth - 1, T.Size.ScreenHeight / 2 - 100, true);
            Draw();
            desktop.OnMouse(T.Size.ScreenWidth - 1, T.Size.ScreenHeight / 2 - 100, false);
            Settle();
            Check(snapAbout.Snapped == (Window.EdgeRight | Window.EdgeTop) && snapAbout.Y == areaY && snapAbout.Height == halfH
                && terminal.Snapped == (Window.EdgeRight | Window.EdgeBottom) && terminal.Y + terminal.Height == areaY + areaH && terminal.Height == halfH
                && terminal.X == snapAbout.X && terminal.Width == halfW,
                "Ein zweites Fenster rechts teilt sich die Hälfte: es kommt nach oben, das andere rückt nach unten");
            desktop.Open(Icons.About);
            desktop.OnMouse(snapAbout.X + 200, snapAbout.Y + 10, true);
            desktop.OnMouse(T.Size.ScreenWidth / 2, 200, false);
            Settle();
            desktop.Open(Icons.Terminal); // nach vorn, damit der Griff an der Titelleiste es trifft
            desktop.OnMouse(terminal.X + 200, terminal.Y + 10, true);
            desktop.OnMouse(T.Size.ScreenWidth / 2, 0, false);
            Settle();
            Check(terminal.Snapped == Window.EdgeTop && terminal.Width == areaW, "Das Terminal füllt die obere Hälfte");
            desktop.Open(Icons.About);
            desktop.OnMouse(snapAbout.X + 200, snapAbout.Y + 10, true);
            desktop.OnMouse(T.Size.ScreenWidth / 2 + 100, 0, false);
            Settle();
            Check(snapAbout.Snapped == (Window.EdgeTop | Window.EdgeRight) && terminal.Snapped == (Window.EdgeTop | Window.EdgeLeft)
                && terminal.Width == halfW && snapAbout.Width == halfW && terminal.Height == halfH,
                "Oben geht das genauso: das zweite Fenster kommt auf die Seite der Maus, das erste rückt daneben");
            Click(ControlX(snapAbout, Window.CloseButton), snapAbout.Y + T.Size.TitleBar / 2);
            Settle();
            terminal.X = oldX - 60; terminal.Y = 100; terminal.Width = termW; terminal.Height = termH; terminal.Snapped = 0;
            OS.Changed = true;
            Draw();
            Click(DockIconX(Icons.Activity), dockRow);
            Check(desktop.Active is ActivityWindow, "Klick im Dock öffnet die App");
            Window activity = desktop.Active;
            Settle();
            int activityW = activity.Width;
            Click(ControlX(activity, Window.ZoomButton), activity.Y + T.Size.TitleBar / 2);
            Settle();
            Shot(output, "9-aktivitaet-gross");
            Check(activity.Zoomed && activity.Width > activityW, "Auch die Aktivitätsanzeige lässt sich vergrößern, Tabelle und Speicherkarte wachsen mit");
            Click(ControlX(activity, Window.ZoomButton), activity.Y + T.Size.TitleBar / 2);
            Settle();
            Check(!activity.Zoomed && activity.Width == activityW, "Und wieder zurück auf die Größe davor");
            Check(activity.Process != null && OS.Processes.Get(activity.Process.Id) == activity.Process && activity.Process.Name == "aktivität",
                "Eine geöffnete App ist ein Prozess");
            int before = OS.Processes.All.Count;
            desktop.Open(Icons.About);
            Window app = desktop.Active;
            Check(OS.Processes.All.Count == before + 1, "Eine App, die nach der Aktivitätsanzeige aufgeht, wird mitgezählt");
            Click(ControlX(app, Window.CloseButton), app.Y + T.Size.TitleBar / 2);
            Check(OS.Processes.All.Count == before && app.Process == null, "Schließen beendet den Prozess der App");
            desktop.Open(Icons.About);
            app = desktop.Active;
            OS.Processes.Kill(app.Process.Id);
            Draw();
            Check(!(desktop.Active is AboutWindow) && OS.Processes.All.Count == before, "kill auf den Prozess einer App schließt ihr Fenster");
            desktop.Open(Icons.About);
            app = desktop.Active;
            app.Process.OnSignal(Signal.Term);
            Draw();
            Check(!(desktop.Active is AboutWindow), "Das Signal Term an eine App schließt ihr Fenster");
            desktop.Open(Icons.About);
            app = desktop.Active;
            Click(ControlX(app, Window.MinimizeButton), app.Y + T.Size.TitleBar / 2);
            Check(OS.Processes.Get(app.Process.Id) == app.Process, "Eine App im Dock bleibt ein Prozess");
            OS.Processes.Kill(app.Process.Id);
            Draw();
            desktop.Open(Icons.About);
            Check(desktop.Active != app && desktop.Active.Process != null, "kill schließt auch eine App im Dock, sie startet danach neu");
            Click(ControlX(desktop.Active, Window.CloseButton), desktop.Active.Y + T.Size.TitleBar / 2);
            terminal.X = oldX;
            terminal.Y = T.Size.ScreenHeight / 2; // reicht jetzt bis unter das Dock
            Click(DockIconX(Icons.Activity) + T.Size.DockIcon / 2 + T.Space.M / 2, dockRow);
            Check(desktop.Active is ActivityWindow, "Ein Klick zwischen die Dock-Symbole trifft kein Fenster darunter");
            Desktop small = new Desktop(800, 600);
            small.Frame(new Surface(800, 600));
            Check(small.Active != null && small.Active.X >= 0, "Auch bei 800x600 beginnt das Terminal auf dem Bildschirm");
            OS.Processes.Kill(small.Active.Process.Id); // Der zweite Schreibtisch soll im Bild keinen Prozess hinterlassen.
            small.Open(Icons.Files);
            Check(small.Active is FilesWindow && small.Active.Y >= T.Size.MenuBar && small.Active.Y + small.Active.Height <= 600 - (T.Size.ScreenHeight - dockTop),
                "Auch bei 800x600 liegt ein neues Fenster ganz über dem Dock");
            OS.Processes.Kill(small.Active.Process.Id);
            Check(ActivityWindow.Fit(Fonts.Body, "root", 82) == "root" && Fonts.Body.Measure(ActivityWindow.Fit(Fonts.Body, "max_mustermann12", 82)) <= 82,
                "Lange Nutzernamen werden für die Prozesstabelle gekürzt");
            Surface plain = new Surface(200, 120);
            plain.FillRect(0, 0, 200, 120, T.Color.TextOnAccent);
            plain.Shadow(50, 30, 100, 60, T.Radius.L, T.Shadow.DockBlur, T.Shadow.DockOffset, T.Shadow.DockAlpha, T.Color.Shadow);
            Check(plain.Pixels[32 * 200 + 100] == plain.Pixels[0] && plain.Pixels[60 * 200 + 100] == plain.Pixels[0] && plain.Pixels[95 * 200 + 100] != plain.Pixels[0],
                "Der Schatten liegt nur außerhalb der Form, auch in den Zeilen der Ecken");
            Check(ShadowMatches(1, 20, 20, 100, 60, T.Radius.L, T.Shadow.DockBlur, T.Shadow.DockOffset, T.Shadow.DockAlpha)
                && ShadowMatches(2, 30, 30, 81, 45, T.Radius.M, T.Shadow.WindowBlur, T.Shadow.WindowOffset, T.Shadow.WindowAlpha)
                && ShadowMatches(2, 40, 50, 60, 20, 0, 12, 0, 255) && ShadowMatches(1, 50, 50, 40, 20, 18, 9, 4, 70)
                && ShadowMatches(2, -15, 100, 70, 60, 12, 25, 10, 130),
                "Der Schatten aus der Tabelle gleicht Pixel für Pixel dem mit Kommazahlen gerechneten");
            // Dieselbe Form mit je einem anderen Wert: Für jeden gilt eine eigene Tabelle. Mit denen der Prüfung davor sind
            // es mehr, als gemerkt werden: Die Tabelle des Docks ist bis zum letzten Aufruf verdrängt und entsteht dort neu.
            Check(ShadowMatches(1, 20, 20, 100, 60, T.Radius.L, T.Shadow.DockBlur, T.Shadow.DockOffset, 200)
                && ShadowMatches(1, 20, 20, 100, 60, T.Radius.M, T.Shadow.DockBlur, T.Shadow.DockOffset, 200)
                && ShadowMatches(1, 20, 20, 100, 60, T.Radius.M, T.Shadow.WindowBlur, T.Shadow.DockOffset, 200)
                && ShadowMatches(1, 20, 20, 100, 60, 3, 7, 2, 90)
                && ShadowMatches(1, 20, 20, 100, 60, T.Radius.L, T.Shadow.DockBlur, T.Shadow.DockOffset, T.Shadow.DockAlpha),
                "Schatten mit anderem Radius, anderer Unschärfe oder anderer Deckkraft teilen sich keine Tabelle");
            Tiles();

            // Auflösung passend zum Bildschirm des Rechners, nur geänderte Ausschnitte an den Bildschirm (VIB-37)
            Platform.Hardware.FwCfgFiles = null;
            Check(Settings.HostScreen().Width == 0, "Ohne QEMU gibt es keine Bildschirmgröße des Rechners");
            Platform.Hardware.FwCfgFiles = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("etc/boot-fail-wait", "\0\0\0\0"),
                new KeyValuePair<string, string>("opt/vibanos/screens", "1x1"),
                new KeyValuePair<string, string>("opt/vibanos/screen", "1512x945"),
            };
            Resolution hostScreen = Settings.HostScreen();
            Platform.Hardware.FwCfgFiles = null;
            Check(hostScreen.Width == 1512 && hostScreen.Height == 945, "Die Bildschirmgröße kommt aus der fw_cfg-Datei von QEMU mit genau diesem Namen");
            // Die Liste der VMware-SVGA-Grafik in COSMOS 3.0.99 (VmwareSvgaState.s_modes)
            int[] svgaList = { 320, 200, 320, 240, 640, 480, 720, 480, 800, 600, 1024, 768, 1152, 768, 1280, 720, 1280, 768, 1280, 800,
                1280, 1024, 1360, 768, 1440, 900, 1400, 1050, 1600, 1200, 1680, 1050, 1920, 1080, 1920, 1200, 2048, 1536, 2560, 1080,
                2560, 1600, 2560, 2048, 3200, 2048, 3200, 2400, 3840, 2400 };
            List<Resolution> svga = new List<Resolution>();
            for (int i = 0; i < svgaList.Length; i += 2) svga.Add(new Resolution(svgaList[i], svgaList[i + 1]));
            string picks = "";
            int[] hosts = { 1512, 945, 1512, 982, 1728, 1080, 1440, 900, 1920, 1080, 2560, 1440, 1024, 700, 0, 0 };
            for (int i = 0; i < hosts.Length; i += 2)
            {
                Resolution pick = Settings.StartMode(svga, new Resolution(hosts[i], hosts[i + 1]));
                picks += pick.Width + "x" + pick.Height + " ";
            }
            Check(picks == "1440x900 1440x900 1680x1050 1440x900 1920x1080 1920x1080 800x600 1280x720 ",
                "Zum Start wählt VibanOS die größte Auflösung mit dem Seitenverhältnis des Rechners, ohne Angabe die Entwurfsgröße (" + picks + ")");
            Check(Settings.ParseSize("1512x945\n").Width == 1512 && Settings.ParseSize("x945").Width == 0 && Settings.ParseSize("-5x3").Width == 0
                && Settings.ParseSize(null).Width == 0, "Nur eine Angabe wie 1512x945 gilt als Bildschirmgröße");
            Draw(); // die Maus steht jetzt, wo sie gezeichnet ist
            int minute = DateTime.Now.Minute;
            desktop.Redraw();
            Check(desktop.Frame(screen) && desktop.DirtyCount == 1 && desktop.Dirty[0] == 0 && desktop.Dirty[1] == 0
                && desktop.Dirty[2] >= screen.Width && desktop.Dirty[3] >= screen.Height, "Nach einem ganzen Neuzeichnen geht der ganze Bildschirm hinaus");
            OS.Changed = true;
            bool same = !desktop.Frame(screen);
            // Springt genau zwischen den zwei Bildern die Minute um, zeichnet die Menüleiste die Uhr neu: dann zählt erst das nächste Bild.
            if (!same && DateTime.Now.Minute != minute) { OS.Changed = true; same = !desktop.Frame(screen); }
            Check(same, "Sieht das neue Bild aus wie das alte, geht nichts an den Bildschirm");
            Settle();
            Check(CursorOnly(screen), "Bewegt sich nur die Maus, geht nur ihr Ausschnitt an den Bildschirm");

            // Einstellungen: Auflösung, Akzentfarbe, Uhr, Tastatur, Mauszeiger
            Click(DockIconX(Icons.Settings), dockRow);
            Check(desktop.Active is SettingsWindow, "Das Zahnrad im Dock öffnet die Einstellungen");
            SettingsWindow settings = (SettingsWindow)desktop.Active;
            settings.X = 300;
            settings.Y = 60;
            ClickAt(settings.CenterOf(1)); // noch während des Einblendens
            bool early = desktop.Animating;
            Settle();
            Check(early && settings.CenterOf(SettingsWindow.PickAccent) != null, "Schon während des Einblendens treffen Klicks die richtige Stelle");
            ClickAt(settings.CenterOf(0));
            Shot(output, "6-einstellungen");
            Check(settings.Modes.Count == 4 && settings.Modes[0].Width == 800 && settings.Modes[3].Width == 1920,
                "Die Einstellungen bieten nur Auflösungen an, mit denen die Oberfläche etwas anfangen kann");
            Check(settings.CenterOf(SettingsWindow.PickMode + 2) == null, "Die aktuelle Auflösung ist gewählt und nicht noch einmal klickbar");
            terminal.X = T.Size.ScreenWidth - 2 * T.Size.DockIcon; // passt nur auf den großen Bildschirm
            ClickAt(settings.CenterOf(SettingsWindow.PickMode + 1));
            Check(Platform.Hardware.ScreenWidth == 1024 && Platform.Hardware.ScreenHeight == 768, "Ein Klick auf 1024 × 768 schaltet den Bildschirm um");
            ScreenChanged();
            Check(screen.Width == 1024 && terminal.X + T.Size.DockIcon <= 1024 && settings.Y + T.Size.TitleBar <= 768 - T.Size.DockIcon,
                "Nach dem Umschalten liegen alle Fenster wieder erreichbar auf dem kleineren Bildschirm");
            Check(settings.CenterOf(SettingsWindow.PickMode + 1) == null && settings.CenterOf(SettingsWindow.PickMode + 2) != null,
                "Nach dem Umschalten ist die neue Auflösung gewählt");
            ClickAt(settings.CenterOf(SettingsWindow.PickMode + 2));
            ScreenChanged();
            Check(screen.Width == T.Size.ScreenWidth && screen.Height == T.Size.ScreenHeight, "Zurück auf die Entwurfsgröße");
            Click(ControlX(terminal, Window.ZoomButton), terminal.Y + T.Size.TitleBar / 2);
            Settle();
            desktop.Open(Icons.Settings); // wieder nach vorn, das vergrößerte Terminal liegt sonst darüber
            ClickAt(settings.CenterOf(SettingsWindow.PickMode + 1));
            ScreenChanged();
            Check(terminal.Zoomed && terminal.Width == 1024 - 2 * T.Space.S && terminal.NormalX + T.Size.DockIcon <= 1024 && !desktop.Animating,
                "Ein vergrößertes Fenster füllt nach dem Umschalten die neue Fläche");
            ClickAt(settings.CenterOf(SettingsWindow.PickMode + 2));
            ScreenChanged();
            Click(ControlX(terminal, Window.ZoomButton), terminal.Y + T.Size.TitleBar / 2);
            Settle();
            desktop.Open(Icons.Settings);
            Platform.Hardware.MaxPixels = 1280 * 720;
            ClickAt(settings.CenterOf(SettingsWindow.PickMode + 3));
            ScreenChanged();
            Check(screen.Width == T.Size.ScreenWidth && settings.Error.Contains("schafft die Grafikkarte nicht"),
                "Lehnt die Grafikkarte eine Auflösung ab, bleibt alles, wie es war, und das Fenster sagt es");
            Platform.Hardware.MaxPixels = 2048 * 1536;
            string settingsFile = Path.Combine(home, Settings.FileName);
            Check(Settings.Width == T.Size.ScreenWidth && File.ReadAllText(settingsFile).Contains("breite=" + T.Size.ScreenWidth) && !File.ReadAllText(settingsFile).Contains("1920"),
                "Gespeichert wird die gewählte Auflösung, eine abgelehnte nicht");
            ClickAt(settings.CenterOf(1));
            Check(settings.CenterOf(SettingsWindow.PickMode) == null && settings.CenterOf(SettingsWindow.PickAccent) != null, "Die Seitenleiste wechselt die Seite");
            ClickAt(settings.CenterOf(SettingsWindow.PickAccent + 3));
            Check(T.Color.Accent == T.Color.AccentOrange, "Ein Farbpunkt setzt die Akzentfarbe");
            ClickAt(settings.CenterOf(SettingsWindow.PickAccent));
            Check(T.Color.Accent == T.Color.AccentBlue, "Und zurück auf Blau");
            Vfs.Available = false;
            ClickAt(settings.CenterOf(SettingsWindow.PickAccent + 3));
            Check(T.Color.Accent == T.Color.AccentOrange && settings.Note.StartsWith("Ohne Festplatte") && settings.Error == "",
                "Ohne Festplatte gilt eine Einstellung trotzdem, das Fenster weist nur darauf hin");
            Vfs.Available = true;
            File.Delete(settingsFile);
            Directory.CreateDirectory(settingsFile); // ein Ordner im Weg: Schreiben scheitert
            ClickAt(settings.CenterOf(SettingsWindow.PickAccent));
            Check(settings.Error.StartsWith("Die Einstellungen ließen sich nicht speichern") && settings.Note == "", "Scheitert das Speichern, sagt es das Fenster");
            OS.Users.Logout(); // Nutzerwechsel bei offenem Fenster, hier ohne den Weg über den Anmeldebildschirm
            OS.Users.Login("anna", "topsecret");
            Picture(settings);
            bool forgotten = settings.Error == "";
            OS.Users.Logout();
            OS.Users.Login(UserManager.Root, "geheim");
            Check(forgotten && OS.Users.Current.Name == UserManager.Root, "Die Meldung des Vorgängers steht nach einem Nutzerwechsel nicht mehr in den Einstellungen");
            // Klickt der Neue, bevor das Fenster für ihn gezeichnet wurde (Anmeldung und Klick im selben Bild), gilt die Meldung ihm.
            string annaFile = Path.Combine(disk, "home", "anna", Settings.FileName);
            Directory.CreateDirectory(annaFile); // auch bei anna scheitert das Speichern
            Picture(settings);
            int[] accent = settings.CenterOf(SettingsWindow.PickAccent);
            OS.Users.Logout();
            OS.Users.Login("anna", "topsecret");
            Click(accent[0], accent[1]);
            Picture(settings);
            bool own = settings.Error != "";
            OS.Users.Logout();
            OS.Users.Login(UserManager.Root, "geheim");
            Directory.Delete(annaFile);
            Picture(settings);
            Check(own && settings.Error == "", "Die eigene Meldung übersteht das erste Zeichnen nach dem Nutzerwechsel");
            Directory.Delete(settingsFile);
            ClickAt(settings.CenterOf(SettingsWindow.PickAccent));
            Check(settings.Error == "" && File.Exists(settingsFile), "Der nächste Klick speichert wieder");
            ClickAt(settings.CenterOf(SettingsWindow.ToggleSeconds));
            Check(Settings.ShowSeconds, "Der Schalter zeigt Sekunden in der Menüleiste");
            long withSeconds = MenuBar();
            System.Threading.Thread.Sleep(1100);
            Check(desktop.Frame(screen) && MenuBar() != withSeconds, "Mit Sekunden zeichnet die Menüleiste jede Sekunde neu");
            Shot(output, "7-einstellungen-erscheinungsbild");
            Check(File.ReadAllText(settingsFile).Contains("sekunden=1"), "Die Einstellungen landen im Home-Ordner");
            ClickAt(settings.CenterOf(SettingsWindow.PickAccent + 3));
            Settings.Load(OS.Users.Find("anna"));
            Check(T.Color.Accent == T.Color.AccentBlue && !Settings.ShowSeconds && Settings.Width == 0, "Ein anderer Nutzer ohne eigene Einstellungen bekommt die Grundwerte");
            Check(Settings.Save(OS.Users.Find("anna")) && !File.ReadAllText(annaFile).Contains("breite"), "Wer keine Auflösung gewählt hat, bekommt auch keine gespeichert");
            File.Delete(annaFile);
            Settings.Load(OS.Users.Current);
            Check(T.Color.Accent == T.Color.AccentOrange && Settings.ShowSeconds && Settings.Width == T.Size.ScreenWidth, "Die eigenen Einstellungen kommen nach dem Anmelden zurück");
            string savedSettings = File.ReadAllText(settingsFile);
            File.WriteAllText(settingsFile, "akzent=zz\nbreite=abc\nsekunden");
            Settings.Load(OS.Users.Current);
            Check(T.Color.Accent == T.Color.AccentBlue && Platform.Hardware.ScreenWidth == T.Size.ScreenWidth, "Eine kaputte Einstellungsdatei ergibt Grundwerte statt eines Fehlers");
            // Im Home-Ordner darf bisher jeder schreiben: Aus der Datei gilt nur, was auch die Einstellungen zur Wahl stellen.
            File.WriteAllText(settingsFile, "akzent=ff123456\nbreite=640\nhoehe=480\n"); // 640x480 bietet die Karte an, die Oberfläche nicht
            Settings.Load(OS.Users.Current);
            bool refused = T.Color.Accent == T.Color.AccentBlue && Platform.Hardware.ScreenWidth == T.Size.ScreenWidth && Settings.Width == 0;
            File.WriteAllText(settingsFile, "breite=1000\nhoehe=700\n"); // groß genug, aber kein Modus der Karte
            Settings.Load(OS.Users.Current);
            Check(refused && Platform.Hardware.ScreenWidth == T.Size.ScreenWidth && Settings.Width == 0,
                "Eine Farbe oder Auflösung, die nicht zur Wahl steht, übernimmt das Laden nicht");
            File.WriteAllText(settingsFile, new string('x', 4096) + "\nsekunden=1\n");
            Settings.Load(OS.Users.Current);
            bool bounded = !Settings.ShowSeconds;
            Platform.Hardware.SetKeyboardLayout(false); // die Belegung des Vorgängers
            using (new FileStream(settingsFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Settings.Load(OS.Users.Current); // gesperrt: Lesen scheitert
            Check(bounded && T.Color.Accent == T.Color.AccentBlue && Platform.Hardware.GermanKeyboard,
                "Eine riesige oder unlesbare Einstellungsdatei ergibt Grundwerte, auch für die Tastatur");
            File.WriteAllText(settingsFile, savedSettings);
            Settings.Load(OS.Users.Current);
            ClickAt(settings.CenterOf(SettingsWindow.PickAccent));
            ClickAt(settings.CenterOf(SettingsWindow.ToggleSeconds));
            Check(!Settings.ShowSeconds && File.ReadAllText(settingsFile).Contains("sekunden=0"), "Ein zweiter Klick schaltet die Sekunden wieder aus");
            ClickAt(settings.CenterOf(2));
            ClickAt(settings.CenterOf(SettingsWindow.PickUs));
            Check(!Settings.GermanKeyboard && !Platform.Hardware.GermanKeyboard, "US-Tastaturbelegung lässt sich wählen");
            ClickAt(settings.CenterOf(SettingsWindow.PickGerman));
            Check(Settings.GermanKeyboard && Platform.Hardware.GermanKeyboard, "Und zurück auf Deutsch");
            // Die Maus steht schon auf dem Schalter, wenn der Klick kommt: Der Zeiger wechselt die Größe, ohne sich zu
            // bewegen. Draw prüft, dass auch dann alles Geänderte in einem gemeldeten Ausschnitt liegt.
            int[] toggle = settings.CenterOf(SettingsWindow.ToggleCursor);
            desktop.OnMouse(toggle[0], toggle[1], false);
            Draw();
            ClickAt(toggle);
            desktop.OnMouse(200, 200, false);
            Draw();
            Shot(output, "8-einstellungen-tastatur");
            // Zeile 10 des Zeigers beginnt mit einem Randpixel. Doppelt so groß liegt es bei y + 20 statt y + 10.
            bool large = screen.Pixels[(200 + 2 * 10 + 1) * screen.Width + 200 + 1] == unchecked((int)T.Color.CursorEdge);
            toggle = settings.CenterOf(SettingsWindow.ToggleCursor);
            desktop.OnMouse(toggle[0], toggle[1], false);
            Draw();
            ClickAt(toggle);
            desktop.OnMouse(200, 200, false);
            Draw();
            bool small2 = screen.Pixels[(200 + 2 * 10 + 1) * screen.Width + 200 + 1] != unchecked((int)T.Color.CursorEdge);
            Check(large && small2, "Der große Mauszeiger ist doppelt so groß und lässt sich wieder ausschalten");
            WallpaperChecks(settings, settingsFile, annaFile, output);
            ClickAt(settings.CenterOf(0));
            Click(settings.X + T.Space.M + T.Size.Control / 2, settings.Y + T.Size.TitleBar / 2);

            Surface still = new Surface(100, 60);
            still.FillRect(0, 0, 100, 60, T.Color.Danger);
            plain.FillRect(0, 0, 200, 120, T.Color.TextOnAccent);
            plain.DrawScaled(still, 50, 30, 50, 30, T.Radius.M, 255);
            Check(plain.Pixels[30 * 200 + 50] == plain.Pixels[0] && plain.Pixels[45 * 200 + 75] == unchecked((int)T.Color.Danger) && plain.Pixels[45 * 200 + 100] == plain.Pixels[0],
                "Das gestreckte Standbild einer Animation hat runde Ecken und bleibt in seinem Rechteck");

            // Animationen
            terminal.X = 70;
            terminal.Y = 64;
            Settle();
            Check(!desktop.Animating, "Animationen enden nach ihrer Dauer");
            desktop.Open(Icons.About);
            Window info = desktop.Active;
            int edge = (info.Y + T.Size.TitleBar / 2) * screen.Width + info.X + T.Space.XS;
            Draw();
            int hidden = screen.Pixels[edge];
            animTime += T.Motion.Open / 2;
            Draw();
            Check(desktop.Animating && hidden != unchecked((int)T.Color.TitleBar) && screen.Pixels[edge] != unchecked((int)T.Color.TitleBar), "Ein neues Fenster blendet sich ein");
            animTime += T.Motion.Open;
            Draw();
            Check(!desktop.Animating && screen.Pixels[edge] == unchecked((int)T.Color.TitleBar), "Nach dem Einblenden steht das Fenster fertig da");
            Click(ControlX(info, Window.ZoomButton), info.Y + T.Size.TitleBar / 2);
            Settle();
            Check(info.Zoomed && info.Width == T.Size.ScreenWidth - 2 * T.Space.S, "Der grüne Knopf vergrößert auch Info");
            Click(ControlX(info, Window.ZoomButton), info.Y + T.Size.TitleBar / 2);
            Settle();
            Check(!info.Zoomed && info.Width == 340, "Und ein zweiter Klick stellt die Größe davor her");
            Click(ControlX(info, Window.MinimizeButton), info.Y + T.Size.TitleBar / 2);
            Check(desktop.Active != info && desktop.Animating, "Der gelbe Knopf legt das Fenster ins Dock");
            Settle();
            int dockLeft = (T.Size.ScreenWidth - (Icons.Count * T.Size.DockIcon + (Icons.Count - 1) * T.Space.M + 2 * T.Space.S)) / 2 + T.Space.S;
            Click(dockLeft + Icons.About * (T.Size.DockIcon + T.Space.M) + T.Size.DockIcon / 2, dockRow);
            Check(desktop.Active == info && desktop.Animating, "Ein Klick auf das Dock-Symbol holt dasselbe Fenster zurück");
            Click(ControlX(info, Window.CloseButton), info.Y + T.Size.TitleBar / 2);
            Settle();
            Check(desktop.Active != info && !desktop.Animating, "Der rote Knopf schließt auch ein Fenster, das noch hereinkommt");
            Click(ControlX(terminal, Window.ZoomButton), terminal.Y + T.Size.TitleBar / 2);
            Settle();
            Check(desktop.Active == terminal && terminal.Width == T.Size.ScreenWidth - 2 * T.Space.S && terminal.Y == T.Size.MenuBar + T.Space.S,
                "Der grüne Knopf vergrößert das Terminal auf die freie Fläche");
            Click(ControlX(terminal, Window.ZoomButton), terminal.Y + T.Size.TitleBar / 2);
            animTime += T.Motion.Zoom / 2;
            Draw();
            Check(terminal.Width > 720 && terminal.Width < T.Size.ScreenWidth - 2 * T.Space.S, "Beim Zoomen wächst das echte Fenster schrittweise");
            Settle();
            Check(terminal.Width == 720 && terminal.X == 70 && terminal.Y == 64, "Ein zweiter Klick stellt die alte Größe wieder her");
            Click(DockIconX(Icons.Activity), dockRow); // Aktivität wieder nach vorn

            // Dateien-App (VIB-2)
            Click(DockIconX(Icons.Files), dockRow);
            Check(desktop.Active is FilesWindow, "Der Ordner im Dock öffnet die App Dateien");
            FilesWindow files = (FilesWindow)desktop.Active;
            files.X = 200;
            files.Y = 60;
            Settle();
            Check(files.Folder == OS.Users.Current.HomeDirectory && files.IndexOf("notizen") >= 0, "Dateien beginnt im eigenen Ordner und zeigt ihn");
            ClickAt(files.CenterOf(FilesWindow.NewFolder));
            Check(Directory.Exists(Path.Combine(home, "Neuer Ordner")) && files.IndexOf("Neuer Ordner") >= 0, "Neuer Ordner legt einen Ordner an");
            ClickAt(files.CenterOf(FilesWindow.NewFolder));
            Check(Directory.Exists(Path.Combine(home, "Neuer Ordner 2")), "Ein zweiter neuer Ordner bekommt eine Nummer");
            Directory.Delete(Path.Combine(home, "Neuer Ordner 2"));
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("notizen")));
            Check(files.Folder == OS.Users.Current.HomeDirectory, "Ein Klick wählt nur aus");
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("notizen")));
            Check(files.Folder.EndsWith("notizen") && files.IndexOf("plan.txt") >= 0, "Ein zweiter Klick öffnet den Ordner");
            File.WriteAllText(Path.Combine(home, "notizen", "liste.txt"), "\uFEFFMilch\r\nBrot\n\tButter"); // mit UTF-8-Kennung, wie sie der Windows-Editor schreibt
            int[] blank = { files.X + T.Size.Sidebar + 200, files.Y + files.Height - 80 }; // freie Fläche unter der Liste
            ClickAt(blank);
            Check(files.IndexOf("liste.txt") >= 0, "Was im Terminal entsteht, zeigt Dateien nach einem Klick ins Leere");
            File.WriteAllText(Path.Combine(home, "notizen", "weg.txt"), "x");
            ClickAt(blank);
            File.Delete(Path.Combine(home, "notizen", "weg.txt"));
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("weg.txt")));
            bool stale = files.IndexOf("weg.txt") >= 0; // Auswählen liest den Ordner nicht neu, das wäre auf FAT bei jedem Klick teuer
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("weg.txt")));
            Check(stale && files.IndexOf("weg.txt") < 0 && files.OpenFile == null && files.Message.StartsWith("Datei lässt sich nicht lesen"),
                "Lässt sich ein Eintrag nicht mehr öffnen, sagt Dateien es und liest den Ordner neu");
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("plan.txt")));
            files.OnKey(Key.Down, '\0');
            files.OnKey(Key.None, ' '); // Leertaste: Vorschau
            Check(files.OpenFile != null && files.OpenFile.EndsWith("plan.txt") && files.Lines[0] == "Erster Eintrag", "Pfeil und Leertaste zeigen eine Datei in der Vorschau");
            Shot(output, "9-dateien-text");
            files.OnKey(Key.Backspace, '\0');
            Picture(files); // neu zeichnen, die Liste ist wieder da
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("liste.txt")));
            files.OnKey(Key.None, ' '); // Leertaste: Vorschau
            Check(files.Lines.Count == 3 && files.Lines[0] == "Milch" && files.Lines[1] == "Brot" && files.Lines[2] == "    Butter",
                "Die Vorschau zeigt Windows-Zeilenenden, Tabulatoren und die UTF-8-Kennung sauber");
            File.WriteAllText(Path.Combine(home, "notizen", "ende.txt"), "eins\r\nzwei\r\n");
            File.WriteAllText(Path.Combine(home, "notizen", "nichts.txt"), "");
            File.WriteAllText(Path.Combine(home, "notizen", "zeile.txt"), "\n"); // eine einzige, leere Zeile
            File.WriteAllText(Path.Combine(home, "notizen", "rand.txt"), new string('x', 8191) + "\nweiter"); // der gelesene Anfang endet am Zeilenende
            // Ausschnitte des Fensters (links, oben, rechts, unten): die Statusleiste und die Mitte der Vorschau.
            int[] statusBar = { files.X + T.Size.Sidebar + 10, files.Y + files.Height - 26, files.X + files.Width - 10, files.Y + files.Height - 3 };
            int[] middle = { files.X + T.Size.Sidebar + 20, files.Y + T.Size.TitleBar + 60, files.X + files.Width - 20, files.Y + files.Height - 50 };
            ShowFile(files, "ende.txt");
            bool two = files.Lines.Count == 2 && files.Lines[1] == "zwei" && files.Info == "2 Zeilen";
            long twoLines = Region(statusBar);
            int twoInk = Ink(statusBar);
            ShowFile(files, "zeile.txt");
            long oneEmptyLine = Region(middle);
            ShowFile(files, "nichts.txt");
            for (int i = 0; i < 3; i++) files.OnKey(Key.PageDown, '\0');
            Picture(files);
            Check(two && files.OpenFile != null && files.Lines.Count == 0 && files.Info == "0 Zeilen" && files.Top == 0,
                "Ein Zeilenende am Schluss zählt nicht als weitere Zeile, und eine leere Datei hat keine");
            Check(Region(middle) != oneEmptyLine, "Eine leere Datei sagt in der Vorschau, dass sie leer ist");
            ShowFile(files, "rand.txt");
            Check(files.Lines.Count == 2 && files.Lines[0].Length == 8191 && files.Lines[1] == "...",
                "Endet der gelesene Anfang an einem Zeilenende, steht keine Leerzeile vor den Auslassungspunkten");
            File.WriteAllText(Path.Combine(home, "notizen", "lang.txt"), new string('x', 10000)); // eine einzige, sehr lange Zeile
            files.OnKey(Key.Backspace, '\0');
            Picture(files);
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("lang.txt")));
            files.OnKey(Key.None, ' '); // Leertaste: Vorschau
            Picture(files);
            Check(files.Lines.Count == 2 && files.Lines[0].Length == 8192 && files.Lines[1] == "..." && files.Info == "Die ersten 8 KB der Datei",
                "Von einer großen Datei liest die Vorschau nur den Anfang und sagt das in der Statusleiste");
            // Anders als bei "2 Zeilen" und mit mehr Farbe: Der längere Text steht wirklich da, eine leere Statusleiste fiele hier auf.
            Check(Region(statusBar) != twoLines && Ink(statusBar) > twoInk, "Die Statusleiste zeigt bei einer großen Datei den gelesenen Anfang, nicht die Zeilenzahl");
            long lineStart = Picture(files);
            for (int i = 0; i < 100; i++) files.OnKey(Key.PageDown, '\0');
            Check(Picture(files) != lineStart && files.Top > 0, "Eine sehr lange Zeile bricht in der Vorschau um: Mit Bild ab kommt man bis an ihr Ende");
            string[] sixty = new string[60];
            for (int i = 0; i < sixty.Length; i++) sixty[i] = "Zeile " + (i + 1);
            File.WriteAllText(Path.Combine(home, "notizen", "zeilen.txt"), string.Join("\n", sixty));
            files.OnKey(Key.Backspace, '\0');
            Picture(files);
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("zeilen.txt")));
            files.OnKey(Key.None, ' '); // Leertaste: Vorschau
            Picture(files);
            Check(files.Lines.Count == 60 && files.Top == 0, "Jede Datei beginnt in der Vorschau oben, auch wenn die vorige weit geblättert war");
            files.OnKey(Key.Down, '\0');
            Picture(files);
            bool oneDown = files.Top == 1;
            for (int i = 0; i < 100; i++) files.OnKey(Key.PageDown, '\0');
            Picture(files);
            int lastTop = files.Top;
            files.OnKey(Key.Down, '\0');
            Picture(files);
            bool held = files.Top == lastTop && lastTop > 1 && lastTop < sixty.Length;
            for (int i = 0; i < 100; i++) files.OnKey(Key.PageUp, '\0');
            Picture(files);
            Check(oneDown && held && files.Top == 0, "In der Vorschau blättern Pfeiltasten und Bild auf und ab, aber nicht über Anfang und Ende hinaus");
            ClickAt(files.CenterOf(FilesWindow.Back));
            ClickAt(files.CenterOf(FilesWindow.Back));
            Check(files.Folder == OS.Users.Current.HomeDirectory && files.OpenFile == null, "Zurück geht von der Datei zum Ordner und weiter nach oben");
            ClickAt(files.CenterOf(FilesWindow.PlaceDisk));
            Check(files.Folder == Vfs.Root && files.IndexOf("system") >= 0 && files.CenterOf(FilesWindow.Back) == null, "VIBANOS zeigt die Wurzel, weiter zurück geht es nicht");
            ClickAt(files.CenterOf(FilesWindow.PlaceHome));
            Check(files.Folder == OS.Users.Current.HomeDirectory, "Der eigene Ordner in der Seitenleiste führt nach Hause");
            Shot(output, "9-dateien");
            int spaceCalls = Platform.Hardware.DiskSpaceCalls;
            Picture(files);
            Picture(files);
            Check(Platform.Hardware.DiskSpaceCalls == spaceCalls, "Dateien fragt den freien Platz nicht bei jedem Zeichnen ab");
            // Ein Ordner mit mehr Einträgen, als ins Fenster passen: 20 Ordner, dahinter 10 Dateien.
            string many = Path.Combine(home, "viele");
            for (int i = 1; i <= 20; i++) Directory.CreateDirectory(Path.Combine(many, "o" + Text.Two(i)));
            for (int i = 1; i <= 10; i++) File.WriteAllText(Path.Combine(many, "d" + Text.Two(i) + ".txt"), "Inhalt " + i);
            ClickAt(files.CenterOf(FilesWindow.PlaceHome)); // liest den Ordner neu
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("viele")));
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("viele")));
            for (int i = 0; i < 28; i++) files.OnKey(Key.Down, '\0');
            Picture(files); // wie im Kernel: Zwischen den Tasten wird gezeichnet
            for (int i = 0; i < 5; i++) files.OnKey(Key.Up, '\0');
            Picture(files);
            int firstRow = FirstRow(files);
            Check(firstRow > 0 && files.CenterOf(FilesWindow.Item + files.IndexOf("d03.txt")) != null, "Die Liste blättert mit der Auswahl mit");
            files.OnKey(Key.None, ' '); // Leertaste: Vorschau
            Picture(files);
            bool opened = files.OpenFile != null && files.OpenFile.EndsWith("d03.txt") && files.Top == 0 && files.Lines[0] == "Inhalt 3";
            files.OnKey(Key.Backspace, '\0');
            Picture(files);
            Check(opened && FirstRow(files) == firstRow, "Nach dem Schließen einer Datei steht die Liste, wo sie war");
            for (int i = 0; i < 5; i++) files.OnKey(Key.PageUp, '\0');
            for (int i = 0; i < 17; i++) files.OnKey(Key.Down, '\0');
            files.OnKey(Key.Enter, '\0');
            bool inside = files.Folder.EndsWith("o18");
            files.OnKey(Key.Backspace, '\0');
            Picture(files);
            bool shown = files.CenterOf(FilesWindow.Item + files.IndexOf("o18")) != null;
            files.OnKey(Key.Enter, '\0');
            Check(inside && shown && files.Folder.EndsWith("o18"), "Zurück aus einem Unterordner ist er ausgewählt und zu sehen, auch weit unten in der Liste");
            files.OnKey(Key.Backspace, '\0');
            Picture(files);
            bool scrolled = FirstRow(files) > 0;
            for (int i = 0; i < 17; i++) files.OnKey(Key.Up, '\0');
            Picture(files);
            Check(scrolled && FirstRow(files) == 0, "Die Liste blättert auch nach oben mit der Auswahl mit");
            Directory.Delete(many, true);
            ClickAt(files.CenterOf(FilesWindow.PlaceHome));
            Check(FilesWindow.Kind("bild.png") == "PNG-Datei" && FilesWindow.Kind("NOTIZ.TXT") == "Text" && FilesWindow.Kind("ohne") == "Datei"
                && FilesWindow.Kind("a.jpeg") == "JPEG-Datei" && FilesWindow.Kind("sicherung.backup2024") == "Datei" && FilesWindow.Kind("Bericht v1. neu") == "Datei",
                "Die Spalte Art nennt nur kurze Endungen, alles andere heißt Datei");
            OS.Shell.Submit("mkdir /home/root/wand");
            ClickAt(files.CenterOf(FilesWindow.PlaceHome)); // liest den Ordner neu
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("wand")));
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("wand")));
            OS.Shell.Submit("mv /home/root/wand /home/root/wand2");
            ClickAt(files.CenterOf(FilesWindow.NewFolder));
            Check(!Directory.Exists(Path.Combine(home, "wand")) && files.Folder == OS.Users.Current.HomeDirectory && files.Message.StartsWith("Ordner nicht gefunden"),
                "Ist der gezeigte Ordner inzwischen verschoben, legt Neuer Ordner ihn nicht wieder an");
            OS.Shell.Submit("rm /home/root/wand2");
            ClickAt(files.CenterOf(FilesWindow.PlaceHome));
            files.OnKey(Key.PageDown, '\0');
            files.OnKey(Key.PageDown, '\0');
            files.OnKey(Key.None, ' '); // Leertaste: Vorschau
            Check(files.OpenFile != null && files.OpenFile.EndsWith("windows.txt"), "Bild ab geht höchstens bis zum letzten Eintrag");
            files.OnKey(Key.Backspace, '\0');
            files.OnKey(Key.PageUp, '\0');
            files.OnKey(Key.PageUp, '\0');
            files.OnKey(Key.Enter, '\0');
            Check(files.Folder.EndsWith("Neuer Ordner"), "Bild auf geht höchstens bis zum ersten Eintrag");
            files.OnKey(Key.Backspace, '\0');
            Picture(files);
            OS.Shell.Submit("mkdir /home/root/wand");
            ClickAt(files.CenterOf(FilesWindow.PlaceHome));
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("wand")));
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("wand")));
            OS.Shell.Submit("rm /home/root/wand");
            ClickAt(blank);
            Check(files.Folder == OS.Users.Current.HomeDirectory && files.Message.StartsWith("Ordner nicht gefunden"),
                "Ist der gezeigte Ordner weg, führt auch ein Klick ins Leere nach Hause und sagt es");
            ClickAt(blank);
            Check(files.Message == "", "Der nächste Klick ins Leere räumt die alte Meldung weg");
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("windows.txt")));
            files.OnKey(Key.None, ' '); // Leertaste: Vorschau
            Picture(files);
            ClickAt(blank); // mitten in den Text
            files.OnKey(Key.Backspace, '\0');
            Picture(files);
            files.OnKey(Key.None, ' '); // Leertaste: Vorschau
            Check(files.OpenFile != null && files.OpenFile.EndsWith("windows.txt"), "Ein Klick in die Vorschau hebt die Auswahl der Liste nicht auf");
            files.OnKey(Key.Backspace, '\0');
            Picture(files);

            // Umbenennen und Löschen in Dateien (VIB-25)
            File.WriteAllText(Path.Combine(home, "alt.txt"), "alt");
            Directory.CreateDirectory(Path.Combine(home, "leer"));
            ClickAt(files.CenterOf(FilesWindow.PlaceHome)); // liest den Ordner neu
            Check(files.CenterOf(FilesWindow.Rename) == null && files.CenterOf(FilesWindow.Delete) == null, "Ohne Auswahl gibt es Umbenennen und Löschen nicht");
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("alt.txt")));
            Picture(files);
            ClickAt(files.CenterOf(FilesWindow.Rename));
            bool editing = files.Editing && files.EditName == "alt.txt";
            for (int i = 0; i < 7; i++) files.OnKey(Key.Backspace, '\0');
            foreach (char ch in "neu.txt") files.OnKey(Key.None, ch);
            files.OnKey(Key.Down, '\0'); // im Feld wählen Pfeile keine andere Zeile
            Shot(output, "9-dateien-umbenennen");
            files.OnKey(Key.Enter, '\0');
            Check(editing && !files.Editing && File.Exists(Path.Combine(home, "neu.txt")) && !File.Exists(Path.Combine(home, "alt.txt"))
                && files.IndexOf("neu.txt") >= 0 && files.Selected == files.IndexOf("neu.txt") && files.Message == "",
                "Umbenennen öffnet ein Feld in der Zeile, Eingabe übernimmt den Namen, die Zeile bleibt gewählt");
            files.OnKey(Key.F2, '\0');
            for (int i = 0; i < 7; i++) files.OnKey(Key.Backspace, '\0');
            foreach (char ch in "NEU.TXT") files.OnKey(Key.None, ch);
            files.OnKey(Key.Enter, '\0');
            bool caseOnly = files.Editing && files.Message.StartsWith("Auf der Platte ist das derselbe Name");
            files.OnKey(Key.Escape, '\0');
            Check(caseOnly && !files.Editing && files.Message == "" && File.Exists(Path.Combine(home, "neu.txt")),
                "Nur andere Schreibweise lehnt Dateien ab wie mv, Escape bricht ab");
            files.OnKey(Key.F2, '\0');
            bool atEnd = files.Caret == 7;
            for (int i = 0; i < 4; i++) files.OnKey(Key.Left, '\0');
            files.OnKey(Key.None, '2');
            bool inserted = files.EditName == "neu2.txt" && files.Caret == 4;
            files.OnKey(Key.Up, '\0');
            files.OnKey(Key.Left, '\0');
            files.OnKey(Key.Delete, '\0');
            files.OnKey(Key.None, 'N');
            bool front = files.EditName == "Neu2.txt" && files.Caret == 1;
            files.OnKey(Key.Right, '\0');
            files.OnKey(Key.Backspace, '\0');
            bool back = files.EditName == "Nu2.txt" && files.Caret == 1;
            files.OnKey(Key.Down, '\0');
            files.OnKey(Key.Right, '\0');
            files.OnKey(Key.Delete, '\0');
            Check(atEnd && inserted && front && back && files.EditName == "Nu2.txt" && files.Caret == 7,
                "Im Feld gehen Pfeil links und rechts zwischen den Buchstaben, hoch und runter an Anfang und Ende, Entf löscht rechts");
            foreach (char ch in "-ein-sehr-langer-name-der-nicht-ins-feld-passt-und-blaettern-muss") files.OnKey(Key.None, ch);
            long longEnd = Picture(files);
            files.OnKey(Key.Up, '\0');
            long longStart = Picture(files);
            files.OnKey(Key.Escape, '\0');
            Check(longEnd != longStart && !files.Editing && File.Exists(Path.Combine(home, "neu.txt")),
                "Ein langer Name blättert im Feld mit der Einfügemarke, Escape lässt den alten stehen");
            string[] bad = { "a~1.txt", "a/b", "windows.txt", "  ..", "x:y" };
            string[] reason = { "Namen mit ~", "Diese Zeichen", "Gibt es schon", "Der Name darf nicht leer", "Diese Zeichen" };
            for (int k = 0; k < bad.Length; k++)
            {
                files.OnKey(Key.F2, '\0');
                for (int i = 0; i < 7; i++) files.OnKey(Key.Backspace, '\0');
                foreach (char ch in bad[k]) files.OnKey(Key.None, ch);
                files.OnKey(Key.Enter, '\0');
                Check(files.Editing && files.Message.StartsWith(reason[k]) && File.Exists(Path.Combine(home, "neu.txt")),
                    "Umbenennen lehnt \"" + bad[k] + "\" ab: " + reason[k]);
                files.OnKey(Key.Escape, '\0');
            }
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("leer")));
            files.OnKey(Key.F2, '\0');
            foreach (char ch in "2.") files.OnKey(Key.None, ch);
            ClickAt(blank); // daneben klicken übernimmt den Namen wie im Finder
            Check(!files.Editing && Directory.Exists(Path.Combine(home, "leer2")) && !Directory.Exists(Path.Combine(home, "leer"))
                && files.Selected == files.IndexOf("leer2"), "Ordner lassen sich umbenennen, ein Klick daneben übernimmt den Namen, Punkte am Ende fallen weg");
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("neu.txt")));
            files.OnKey(Key.Delete, '\0');
            bool asked = files.Confirming;
            files.OnKey(Key.Escape, '\0');
            Check(asked && !files.Confirming && File.Exists(Path.Combine(home, "neu.txt")), "Entf fragt erst nach, Escape lässt die Datei stehen");
            files.OnKey(Key.Delete, '\0');
            Check(files.Confirming && files.Warning == null, "Gewöhnliche Dateien fragen nur in der Statuszeile, ohne Warnung");
            files.OnKey(Key.Escape, '\0');
            int at = files.Selected;
            ClickAt(files.CenterOf(FilesWindow.Delete));
            Shot(output, "9-dateien-loeschen");
            ClickAt(files.CenterOf(FilesWindow.ConfirmDelete));
            Check(!File.Exists(Path.Combine(home, "neu.txt")) && files.IndexOf("neu.txt") < 0 && !files.Confirming && files.Message == "" && files.Selected == at,
                "Löschen mit Rückfrage entfernt die Datei, die Auswahl rückt auf die nächste Zeile");
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("leer2")));
            files.OnKey(Key.Delete, '\0');
            Picture(files); // erst das Zeichnen legt die Knöpfe der Rückfrage an
            ClickAt(files.CenterOf(FilesWindow.Cancel));
            bool stays = Directory.Exists(Path.Combine(home, "leer2")) && !files.Confirming;
            files.OnKey(Key.Delete, '\0');
            ClickAt(blank);
            stays = stays && Directory.Exists(Path.Combine(home, "leer2")) && !files.Confirming;
            files.OnKey(Key.Delete, '\0');
            files.OnKey(Key.Enter, '\0');
            Check(stays && !Directory.Exists(Path.Combine(home, "leer2")), "Abbrechen und ein Klick daneben lassen den Ordner stehen, Eingabe löscht den leeren Ordner");
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("notizen")));
            files.OnKey(Key.Delete, '\0');
            Check(!files.Confirming && files.Message.StartsWith("Ordner ist nicht leer") && Directory.Exists(Path.Combine(home, "notizen")),
                "Volle Ordner löscht Dateien nicht, wie rm");
            string rootSettings = Path.Combine(home, "settings.txt"), settingsText = File.ReadAllText(rootSettings);
            string homeDir = OS.Users.Current.HomeDirectory;
            Check(Vfs.SystemFile(Vfs.Combine(homeDir, "SETTINGS.TXT")) != null && Vfs.SystemFile(Vfs.Combine(Vfs.Combine(homeDir, "notizen"), "settings.txt")) == null
                && Vfs.SystemFile(Vfs.Combine(homeDir, "neu.txt")) == null, "Systemdatei ist die settings.txt direkt im Home-Ordner, in jeder Schreibweise");
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("settings.txt")));
            files.OnKey(Key.Delete, '\0');
            bool warned = files.Confirming && files.Warning != null && files.Warning.Contains("Einstellungen von root");
            Shot(output, "9-dateien-warnung");
            ClickAt(files.CenterOf(FilesWindow.Cancel));
            bool cancelled = !files.Confirming && File.Exists(rootSettings);
            files.OnKey(Key.Delete, '\0');
            Picture(files);
            int sel = files.Selected;
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("notizen"))); // ein Klick neben die Warnung bricht ab
            Check(warned && cancelled && !files.Confirming && files.Selected == sel && files.Folder == homeDir && File.Exists(rootSettings),
                "Vor dem Löschen der Einstellungen kommt eine Warnung, Abbrechen und ein Klick daneben lassen die Datei stehen");
            files.OnKey(Key.F2, '\0');
            bool renameWarned = files.Confirming && !files.Editing && files.Warning != null;
            files.OnKey(Key.Escape, '\0');
            ClickAt(files.CenterOf(FilesWindow.Rename));
            ClickAt(files.CenterOf(FilesWindow.ConfirmRename));
            bool fieldOpen = files.Editing && files.EditName == "settings.txt" && !files.Confirming;
            for (int i = 0; i < 3; i++) files.OnKey(Key.Backspace, '\0');
            foreach (char ch in "alt") files.OnKey(Key.None, ch);
            files.OnKey(Key.Enter, '\0');
            bool settingsRenamed = !File.Exists(rootSettings) && File.Exists(Path.Combine(home, "settings.alt"));
            files.OnKey(Key.F2, '\0'); // settings.alt ist keine Systemdatei mehr: gleich das Feld
            bool direct = files.Editing && !files.Confirming;
            for (int i = 0; i < 3; i++) files.OnKey(Key.Backspace, '\0');
            foreach (char ch in "txt") files.OnKey(Key.None, ch);
            files.OnKey(Key.Enter, '\0');
            Check(renameWarned && fieldOpen && settingsRenamed && direct && File.Exists(rootSettings),
                "Auch vor dem Umbenennen der Einstellungen kommt die Warnung, erst nach dem Bestätigen das Feld");
            files.OnKey(Key.Delete, '\0');
            files.OnKey(Key.Enter, '\0');
            bool gone = !File.Exists(rootSettings) && !files.Confirming;
            File.WriteAllText(rootSettings, settingsText);
            Check(gone, "Nach dem Bestätigen der Warnung lassen sich die Einstellungen löschen");
            ClickAt(files.CenterOf(FilesWindow.PlaceHome));
            EditorChecks(files, home, output, dockRow);
            Directory.CreateDirectory(Path.Combine(home, "hier"));
            OS.Shell.Submit("cd /home/root/hier");
            ClickAt(files.CenterOf(FilesWindow.PlaceHome));
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("hier")));
            files.OnKey(Key.Delete, '\0');
            bool cwdDelete = !files.Confirming && files.Message.StartsWith("Darin steht gerade das Terminal");
            files.OnKey(Key.F2, '\0');
            Check(cwdDelete && !files.Editing && files.Message.StartsWith("Darin steht gerade das Terminal") && Directory.Exists(Path.Combine(home, "hier")),
                "Den Ordner, in dem das Terminal steht, lässt Dateien in Ruhe");
            OS.Shell.Submit("cd /home/root");
            Directory.Delete(Path.Combine(home, "hier"));
            ClickAt(files.CenterOf(FilesWindow.PlaceDisk));
            foreach (string fixedName in new[] { "system", "home" })
            {
                ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf(fixedName)));
                files.OnKey(Key.F2, '\0');
                bool noRename = !files.Editing && files.Message.StartsWith("Das braucht das System");
                files.OnKey(Key.Delete, '\0');
                Check(noRename && !files.Confirming && files.Message.StartsWith("Das braucht das System") && Directory.Exists(Path.Combine(disk, fixedName)),
                    "Auch root kann " + fixedName + " in Dateien weder umbenennen noch löschen");
            }
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("home")));
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("root")));
            ClickAt(files.CenterOf(FilesWindow.Delete));
            bool homeKept = !files.Confirming && files.Message.StartsWith("Das braucht das System");
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("anna")));
            ClickAt(files.CenterOf(FilesWindow.Rename));
            Check(homeKept && !files.Editing && files.Message.StartsWith("Das braucht das System"), "Home-Ordner lassen sich in Dateien nicht anfassen");
            ClickAt(files.CenterOf(FilesWindow.PlaceDisk));
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("system")));
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("system")));
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("users.txt")));
            files.OnKey(Key.Delete, '\0');
            bool userFileKept = !files.Confirming && files.Message.StartsWith("Das braucht das System");
            files.OnKey(Key.F2, '\0');
            Check(userFileKept && !files.Editing && File.Exists(Path.Combine(disk, "system", "users.txt")), "Die Nutzerdatei lässt sich in Dateien nicht anfassen");
            ClickAt(files.CenterOf(FilesWindow.PlaceHome));
            ClickAt(files.CenterOf(FilesWindow.PlaceDisk));
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("system")));
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("system")));
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("users.txt")));
            files.OnKey(Key.None, ' '); // Vorschau
            Check(files.OpenFile != null && files.Lines[0].Contains("root"), "Administratoren sehen die Nutzerdatei");
            string annaHome = Path.Combine(disk, "home", "anna");
            OS.Shell.Submit("mv /home/anna /home/anna2");
            bool kept = Last().Text.StartsWith("Das braucht das System") && Directory.Exists(annaHome);
            OS.Shell.Submit("rm /home/anna");
            Check(kept && Last().Text.StartsWith("Das braucht das System") && Vfs.IsFixed(Vfs.Root + "HOME/ANNA"),
                "Auch der Home-Ordner eines anderen Nutzers ist fest, in jeder Schreibweise");
            Directory.Move(annaHome, annaHome + ".weg");
            File.WriteAllText(annaHome, "x"); // eine Datei liegt, wo der Home-Ordner hingehört
            OS.Shell.Submit("rm /home/anna");
            bool removed = !File.Exists(annaHome);
            File.Delete(annaHome);
            Directory.Move(annaHome + ".weg", annaHome);
            Check(removed, "Eine Datei an der Stelle eines Home-Ordners ist nicht fest und lässt sich löschen");
            OS.Shell.Submit("logout");
            File.WriteAllText(annaFile, "akzent=" + Text.Hex(T.Color.AccentGreen, 8) + "\ntastatur=us\nbreite=1024\nhoehe=768\n");
            Type("\ttopsecret\n");
            Check(OS.Users.Current.Name == "anna", "anna meldet sich an, das Fenster von root ist noch offen");
            Check(T.Color.Accent == T.Color.AccentGreen && !Platform.Hardware.GermanKeyboard && Settings.Width == 1024
                && Platform.Hardware.ScreenWidth == 1024 && Platform.Hardware.ScreenHeight == 768,
                "Die Anmeldung übernimmt die Einstellungen des Nutzers samt Auflösung");
            ScreenChanged();
            desktop.Open(Icons.Files);
            Picture(files);
            Check(files.OpenFile == null && files.Folder == OS.Users.Current.HomeDirectory && files.Lines.Count == 0,
                "Nach einem Nutzerwechsel zeigt Dateien nicht mehr, was der Vorgänger offen hatte");
            ClickAt(files.CenterOf(FilesWindow.PlaceDisk));
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("system")));
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("system")));
            Check(files.Folder == Vfs.Root && files.Message.StartsWith("Zugriff verweigert"), "Normale Nutzer kommen auch in Dateien nicht in den Systemordner");
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("system")));
            files.OnKey(Key.F2, '\0');
            bool annaRename = !files.Editing && files.Message.StartsWith("Zugriff verweigert");
            files.OnKey(Key.Delete, '\0');
            Check(annaRename && !files.Confirming && files.Message.StartsWith("Zugriff verweigert"), "Normale Nutzer können den Systemordner in Dateien nicht umbenennen oder löschen");
            Click(ControlX(files, Window.CloseButton), files.Y + T.Size.TitleBar / 2);
            Settle();
            EditorRights();
            desktop.Open(Icons.Terminal);
            Type("passwd\n");
            bool askedGerman = OS.Shell.Masked && Platform.Hardware.GermanKeyboard;
            Type("topsecret\n");
            askedGerman &= OS.Shell.Masked && Platform.Hardware.GermanKeyboard; // auch bei der zweiten Frage
            Type("topsecret\n");
            Check(askedGerman && !Platform.Hardware.GermanKeyboard && Last().Text == "Passwort geändert.",
                "Passwörter tippt man auch mit US-Belegung deutsch wie am Anmeldebildschirm, danach gilt wieder die eigene");
            Type("logout\n");
            Check(OS.Users.Current == null && Platform.Hardware.GermanKeyboard && T.Color.Accent == T.Color.AccentBlue,
                "Nach der Abmeldung gelten wieder die Grundwerte: Niemand tippt sein Passwort mit der Tastaturbelegung des Vorgängers");
            Type("\tgeheim\n");
            Check(OS.Users.Current.Name == "root", "Zurück zu root");
            ScreenChanged();
            Check(screen.Width == T.Size.ScreenWidth && screen.Height == T.Size.ScreenHeight && T.Color.Accent == T.Color.AccentBlue,
                "Nach dem Nutzerwechsel gelten wieder die eigenen Einstellungen");
            terminal = desktop.Active is TerminalWindow ? desktop.Active : terminal;

            // Bild für die Vorschau herrichten
            Type("");
            terminal.X = 70;
            terminal.Y = 64;
            desktop.Active.X = 560;
            desktop.Active.Y = 250;
            OS.Shell.Clear();
            desktop.OnMouse(terminal.X + 300, terminal.Y + 100, true);
            desktop.OnMouse(terminal.X + 300, terminal.Y + 100, false);
            Type("help\n");
            long bottom = Picture(terminal);
            Press(Key.PageUp);
            long top = Picture(terminal);
            Press(Key.PageDown);
            Check(top != bottom && Picture(terminal) == bottom, "Bild auf und Bild ab blättern im Terminal");
            Shot(output, "3-terminal");
            OS.Shell.Clear();
            Type("start clock\nstart busy\n");
            for (int i = 0; i < 90; i++) OS.Tick();
            Type("ps\nmem\nwhoami\n");
            desktop.Open(Icons.Activity);
            desktop.OnMouse(980, 600, false);
            Shot(output, "4-schreibtisch");
            Retina(output);
            desktop.OnMouse(980, 600, false);
            Click(ControlX(terminal, Window.MinimizeButton), terminal.Y + T.Size.TitleBar / 2);
            animTime += T.Motion.Minimize / 2;
            Draw();
            SavePng(screen, Path.Combine(output, "5-minimieren.png"));
            Settle();
            DesignSheet(output);
            Pieces();
            Contexts();
            Permissions();
            Interrupts();
            IpcChecks(output);
            Pipes();
            Network();
            SchedulingChecks(output);
            Deadlocks(); // am Ende, damit die Prozessnummern in den Bildern davor gleich bleiben

            SessionLockChecks(output);
            PhilosopherChecks(output);
            SnakeChecks(output);
            PresentationChecks(output);
            NotificationChecks(output);
            SpotlightChecks(output);
            Directory.SetCurrentDirectory(output);
            // Aufräumen kippt den bestandenen Test nicht: Unter Windows lässt sich ein Ordner nicht löschen, solange ein
            // anderes Programm (Virenscanner) darin noch eine Datei offen hält.
            try { Directory.Delete(temp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            Console.WriteLine(checks + " Prüfungen bestanden. Bilder liegen in " + output);
            return 0;
        }

        private static void WallpaperChecks(SettingsWindow settings, string rootFile, string annaFile, string output)
        {
            string rootBefore = File.ReadAllText(rootFile);
            string annaBefore = File.Exists(annaFile) ? File.ReadAllText(annaFile) : null;
            ClickAt(settings.CenterOf(SettingsWindow.BackgroundPage));
            int[] first = settings.CenterOf(SettingsWindow.PickWallpaper);
            int[] second = settings.CenterOf(SettingsWindow.PickWallpaper + 1);
            int[] third = settings.CenterOf(SettingsWindow.PickWallpaper + 2);
            Check(first != null && second != null && third != null, "Die Einstellungen bieten alle drei Vorschaubilder an");
            Check(screen.Pixels[first[1] * screen.Width + first[0]] != screen.Pixels[second[1] * screen.Width + second[0]]
                && screen.Pixels[second[1] * screen.Width + second[0]] != screen.Pixels[third[1] * screen.Width + third[0]],
                "Die Vorschauen zeigen unterschiedliche Motive");

            int sample = (T.Size.MenuBar + T.Space.XL) * screen.Width + T.Space.XS;
            int defaultPixel = screen.Pixels[sample];
            ClickAt(second);
            int aurora = screen.Pixels[sample];
            Check(Settings.Background == WallpaperStyle.Nordlicht && aurora != defaultPixel
                && File.ReadAllText(rootFile).Contains("hintergrund=Nordlicht"), "Ein Klick ändert den Hintergrund und speichert ihn");
            Shot(output, "einstellungen-hintergrund");

            desktop.Open(Icons.Terminal);
            Settle();
            Type("logout\n");
            Settle();
            Check(OS.Users.Current == null && Settings.Background == WallpaperStyle.Abendrot,
                "Nach der Abmeldung gilt am Anmeldebildschirm wieder der Grundwert");
            Type("geheim\n");
            Settle();
            Check(OS.Users.Current.Name == "root" && Settings.Background == WallpaperStyle.Nordlicht && screen.Pixels[sample] == aurora,
                "Die erneute Anmeldung lädt den eigenen Hintergrund und zeichnet ihn");

            Type("login anna\ntopsecret\n");
            Settle();
            Check(OS.Users.Current.Name == "anna" && Settings.Background == WallpaperStyle.Abendrot,
                "Ein Profil ohne Wahl übernimmt nicht den Hintergrund des vorherigen Nutzers");
            desktop.Open(Icons.Settings);
            Settle();
            ClickAt(settings.CenterOf(SettingsWindow.PickWallpaper + 2));
            Check(Settings.Background == WallpaperStyle.Tiefsee && File.ReadAllText(annaFile).Contains("hintergrund=Tiefsee")
                && File.ReadAllText(rootFile).Contains("hintergrund=Nordlicht"), "Jeder Nutzer speichert seine eigene Auswahl");

            desktop.Open(Icons.Terminal);
            Settle();
            Type("login root\ngeheim\n");
            Settle();
            Check(Settings.Background == WallpaperStyle.Nordlicht && screen.Pixels[sample] == aurora,
                "Beim Nutzerwechsel wird der Hintergrund des richtigen Profils wiederhergestellt");
            File.WriteAllText(rootFile, rootBefore + "hintergrund=123\n");
            Settings.Load(OS.Users.Current);
            Draw();
            Check(Settings.Background == WallpaperStyle.Abendrot && screen.Pixels[sample] == defaultPixel,
                "Ein unbekannter gespeicherter Wert ergibt den Standardhintergrund");

            File.WriteAllText(rootFile, rootBefore);
            if (annaBefore == null) File.Delete(annaFile);
            else File.WriteAllText(annaFile, annaBefore);
            Settings.Load(OS.Users.Current);
            desktop.Open(Icons.Settings);
            Settle();
        }

        private class BrokenDriver : Driver
        {
            public override string Name { get { return "kaputt"; } }
            public override string Description { get { return "Treiber, dessen Hardware fehlt"; } }
            protected override void Init() { throw new Exception("keine Hardware"); }
        }

        // Retina (Folge zu VIB-37): derselbe Schreibtisch in doppelter Auflösung, wie auf einem Mac im Vollbild.
        private static void Retina(string output)
        {
            Check(Settings.ScaleFor(new Resolution(2940, 1846), new Resolution(1470, 923)) == 2
                && Settings.ScaleFor(new Resolution(1440, 900), new Resolution(1470, 923)) == 1
                && Settings.ScaleFor(new Resolution(2940, 1846), new Resolution(0, 0)) == 1
                && Settings.ScaleFor(new Resolution(1920, 1080), new Resolution(1920, 1080)) == 1
                && Settings.ScaleFor(new Resolution(1280, 800), new Resolution(640, 400)) == 1,
                "Doppelt gezeichnet wird nur, wenn der Bildschirm doppelt so viele Pixel hat wie der Rechner Punkte, und groß genug ist");

            Surface box = new Surface(50, 30, 2);
            box.FillRect(5, 5, 10, 4, T.Color.Danger);
            box.StrokeRoundRect(20, 5, 10, 10, 0, T.Color.Danger);
            int red = unchecked((int)T.Color.Danger), filled = 0, stroked = 0;
            for (int i = 0; i < box.Pixels.Length; i++)
            {
                if (box.Pixels[i] != red) continue;
                int x = i % box.PixelWidth, y = i / box.PixelWidth;
                if (x >= 10 && x < 30 && y >= 10 && y < 18) filled++;
                else if (x >= 40 && x < 60 && y >= 10 && y < 30 && (x < 42 || x >= 58 || y < 12 || y >= 28)) stroked++;
                else filled = -10000;
            }
            Check(box.PixelWidth == 100 && filled == 20 * 8 && stroked == 20 * 20 - 16 * 16,
                "Bei Retina deckt jeder Punkt genau 2x2 Pixel, auch Rahmen sind zwei Pixel dick");
            Check(box.DrawText(Fonts.Body, "Hallo VibanOS", 0, 0, T.Color.TextPrimary) == Fonts.Body.Measure("Hallo VibanOS"),
                "Text ist bei Retina genauso breit wie sonst, nur schärfer");

            OS.Changed = true;
            Draw();
            Surface.DefaultScale = 2;
            desktop.Resize(T.Size.ScreenWidth, T.Size.ScreenHeight);
            Surface retina = new Surface(T.Size.ScreenWidth, T.Size.ScreenHeight);
            OS.Changed = true;
            desktop.Frame(retina);
            long far = 0;
            for (int y = 0; y < screen.Height; y++)
                for (int x = 0; x < screen.Width; x++)
                {
                    int a = screen.Pixels[y * screen.Width + x];
                    for (int c = 0; c < 24; c += 8)
                    {
                        int sum = 0;
                        for (int k = 0; k < 4; k++) sum += (retina.Pixels[(2 * y + k / 2) * retina.PixelWidth + 2 * x + k % 2] >> c) & 255;
                        if (Math.Abs(sum / 4 - ((a >> c) & 255)) > 64) { far++; break; }
                    }
                }
            Check(far * 100 < screen.Width * screen.Height, "Bei Retina liegt alles an derselben Stelle wie sonst (" + far + " Pixel weichen ab, an Textkanten)");
            Check(CursorOnly(retina), "Auch bei Retina geht beim Bewegen der Maus nur ihr Ausschnitt an den Bildschirm");
            SavePng(retina, Path.Combine(output, "4-schreibtisch-retina.png"));

            Surface.DefaultScale = 1;
            desktop.Resize(T.Size.ScreenWidth, T.Size.ScreenHeight);
            OS.Changed = true;
            Draw();
        }

        // Bewegt sich nur die Maus, ändert Frame nur Pixel im gemeldeten Ausschnitt (in Punkten, bei Retina mal 2).
        private static bool CursorOnly(Surface front)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                // Mehrere Versuche: Wechselt dazwischen die Sekunde, zeichnet die Aktivität ihre Zahlen neu.
                desktop.OnMouse(400, 300, false);
                desktop.Frame(front);
                int[] unmoved = (int[])front.Pixels.Clone();
                desktop.OnMouse(405, 297, false);
                if (!desktop.Frame(front) || desktop.DirtyCount != 1) continue;
                int size = 20 * T.Size.CursorScale, k = front.Scale;
                int[] d = desktop.Dirty;
                for (int y = 0; y < front.PixelHeight; y++)
                    for (int x = 0; x < front.PixelWidth; x++)
                    {
                        bool inDirty = x >= d[0] * k && x < (d[0] + d[2]) * k && y >= d[1] * k && y < (d[1] + d[3]) * k;
                        if (!inDirty && front.Pixels[y * front.PixelWidth + x] != unmoved[y * front.PixelWidth + x]) return false;
                    }
                if (d[0] != 400 || d[1] != 297 || d[2] != size + 5 || d[3] != size + 3) return false;
                // Und das Bild ist dasselbe wie nach einem ganzen Neuzeichnen: Der alte Zeiger ist weg, der neue da.
                int[] moved = (int[])front.Pixels.Clone();
                desktop.Redraw();
                desktop.Frame(front);
                if (front.Pixels.AsSpan().SequenceEqual(moved)) return true;
                // sonst hat dazwischen die Sekunde gewechselt: noch einmal
            }
            return false;
        }

        // Zeichnet wie der Kernel und vergleicht jedes Mal: Das stückweise neu gezeichnete Bild muss dasselbe sein wie ein
        // ganz neu gezeichnetes. Uhr und Aktivität hängen an der Sekunde, wechselt sie dazwischen, zählt der Vergleich nicht.
        private static int compared;
        private static long dirtyArea; // so viele Punkte hat das letzte Draw neu an den Bildschirm geschickt

        private static bool Draw() { return Draw(screen); }

        // Nur NotificationChecks schaltet die Mitteilungen ein (VIB-34). Sonst stünde auf den Bildern und unter den Klicks der
        // übrigen Prüfungen, welcher Prozess gerade endet.
        private static bool notify;

        private static bool Draw(Surface front)
        {
            if (!notify) Notifications.Items.Clear();
            int second = DateTime.Now.Second;
            int[] before = (int[])front.Pixels.Clone();
            bool shown = desktop.Frame(front);
            dirtyArea = 0;
            for (int i = 0; shown && i < 4 * desktop.DirtyCount; i += 4)
                dirtyArea += (long)Math.Min(desktop.Dirty[i + 2], front.Width - desktop.Dirty[i]) * Math.Min(desktop.Dirty[i + 3], front.Height - desktop.Dirty[i + 1]);
            // Der Kernel schickt nur die gemeldeten Ausschnitte an den Bildschirm. Was Frame außerhalb davon ändert, käme
            // dort nie an.
            int scale = front.Scale;
            for (int i = 0; i < before.Length; i++)
            {
                if (before[i] == front.Pixels[i]) continue;
                int px = i % front.PixelWidth, py = i / front.PixelWidth;
                bool inside = false;
                for (int d = 0; shown && d < 4 * desktop.DirtyCount && !inside; d += 4)
                    inside = px >= desktop.Dirty[d] * scale && px < (desktop.Dirty[d] + desktop.Dirty[d + 2]) * scale
                        && py >= desktop.Dirty[d + 1] * scale && py < (desktop.Dirty[d + 1] + desktop.Dirty[d + 3]) * scale;
                if (!inside)
                    throw new Exception("Prüfung fehlgeschlagen: Frame hat ein Pixel geändert, das in keinem gemeldeten Ausschnitt liegt (" + px + "," + py + ")");
            }
            int[] pieces = (int[])front.Pixels.Clone();
            desktop.Redraw();
            desktop.Frame(front);
            if (DateTime.Now.Second != second) return shown;
            for (int i = 0; i < pieces.Length; i++)
                if (pieces[i] != front.Pixels[i])
                    throw new Exception("Prüfung fehlgeschlagen: Stückweise neu gezeichnet sieht das Bild anders aus als ganz neu gezeichnet (Vergleich "
                        + compared + ", Pixel " + i % front.PixelWidth + "," + i / front.PixelWidth + ")");
            compared++;
            return shown;
        }

        // Surface.Shadow liest die Deckung je Abstand aus einer Tabelle. Hier dieselbe Rechnung für jedes Pixel einzeln mit
        // Kommazahlen, so wie Shadow sie früher machte.
        private static bool ShadowMatches(int scale, int x, int y, int w, int h, int r, int blur, int offsetY, int alpha)
        {
            Surface s = new Surface(160, 140, scale);
            uint color = T.Color.Shadow;
            s.FillRect(0, 0, s.Width, s.Height, T.Color.TextOnAccent);
            int paper = s.Pixels[0];
            s.Shadow(x, y, w, h, r, blur, offsetY, alpha, color);
            x *= scale; y *= scale; w *= scale; h *= scale; r *= scale; blur *= scale; offsetY *= scale;
            int sy = y + offsetY;
            float halfW = w / 2f - r, halfH = h / 2f - r, cx = x + w / 2f, cy = sy + h / 2f;
            for (int py = 0; py < s.PixelHeight; py++)
                for (int px = 0; px < s.PixelWidth; px++)
                {
                    int expected = paper, j = py - y;
                    bool covered = false; // unter der Form selbst bleibt alles stehen
                    if (j >= 0 && j < h)
                    {
                        int inset = 0;
                        if (j < r || j >= h - r)
                        {
                            float dy = j < r ? r - j - 0.5f : j - (h - r) + 0.5f;
                            float reach = (r - 0.5f) * (r - 0.5f) - dy * dy;
                            inset = reach <= 0 ? r : r - (int)((float)Math.Sqrt(reach) + 0.5f);
                        }
                        covered = px >= x + inset && px < x + w - inset;
                    }
                    float qx = Math.Abs(px + 0.5f - cx) - halfW, qy = Math.Abs(py + 0.5f - cy) - halfH;
                    float d = qx > 0 && qy > 0 ? (float)Math.Sqrt(qx * qx + qy * qy) - r : Math.Max(qx, qy) - r;
                    if (!covered && d < blur)
                    {
                        float t = d <= 0 ? 1 : 1 - d / blur;
                        int a = (int)(color >> 24) * (int)(alpha * t * t) / 255, u = 255 - a;
                        if (a > 0)
                            expected = (255 << 24) | ((((int)(color >> 16) & 255) * a + ((paper >> 16) & 255) * u) / 255 << 16)
                                | ((((int)(color >> 8) & 255) * a + ((paper >> 8) & 255) * u) / 255 << 8)
                                | (((int)color & 255) * a + (paper & 255) * u) / 255;
                    }
                    if (s.Pixels[py * s.PixelWidth + px] != expected) return false;
                }
            return true;
        }

        // Was sich geändert hat, merkt sich die Zeichenfläche je Kachel (Surface.Measure, Surface.Damage). Hier an einer
        // kleinen Fläche durchgespielt: 10 x 8 Kacheln.
        private static void Tiles()
        {
            int[] r = new int[4 * Surface.MaxDamage];
            Surface s = new Surface(320, 256, 1);
            Func<Action, int> damage = draw => { s.Measure(); draw(); return s.Damage(r); };
            uint a = T.Color.Accent, b = T.Color.Danger;
            Check(damage(() => { }) == 1 && r[0] == 0 && r[1] == 0 && r[2] == 320 && r[3] == 256 && damage(() => { }) == 0,
                "Das erste Bild gilt ganz als geändert, ein gleiches danach gar nicht");
            Check(damage(() => s.FillRect(40, 40, 100, 100, a)) == 1 && r[0] == 32 && r[1] == 32 && r[2] == 128 && r[3] == 128
                && damage(() => s.FillRect(40, 40, 100, 100, a)) == 0 && s.Pixels[50 * 320 + 50] == 0,
                "Geändert sind genau die Kacheln unter einer neuen Form, und beim Vermessen entsteht kein Pixel");
            Check(damage(() => s.FillRect(40, 40, 100, 100, b)) == 1 && damage(() => s.FillRect(41, 40, 100, 100, b)) == 1
                && damage(() => { s.DrawText(Fonts.Body, "ab", 8, 8, a); }) == 2 && damage(() => { s.DrawText(Fonts.Body, "ad", 8, 8, a); }) == 1 && r[1] == 0 && r[3] == 32,
                "Eine andere Farbe, eine andere Lage oder ein anderer Buchstabe gelten als Änderung");
            damage(() => { s.FillRect(0, 0, 64, 64, a); s.FillRect(32, 32, 64, 64, b); });
            Check(damage(() => { s.FillRect(32, 32, 64, 64, b); s.FillRect(0, 0, 64, 64, a); }) == 1 && r[0] == 32 && r[1] == 32 && r[2] == 32 && r[3] == 32,
                "Liegen zwei Formen in anderer Reihenfolge übereinander, ist nur ihre Überschneidung geändert");
            damage(() => { s.SetClip(0, 0, 64, 40); s.FillRect(0, 0, 64, 64, a); s.ResetClip(); });
            Check(damage(() => { s.SetClip(0, 0, 64, 48); s.FillRect(0, 0, 64, 64, a); s.ResetClip(); }) == 1,
                "Dieselbe Form anders beschnitten gilt als Änderung");
            damage(() => { s.SetClip(0, 0, 64, 64); s.FillRoundRect(-8, -40, 100, 400, 0, a, b); s.ResetClip(); });
            Check(damage(() => { s.SetClip(0, 0, 64, 64); s.FillRoundRect(-8, -48, 100, 400, 0, a, b); s.ResetClip(); }) == 1,
                "Ein Verlauf, der unter demselben Zuschnitt verschoben ist, gilt als Änderung");
            damage(() => { });
            Check(damage(() => { for (int i = 0; i < 6; i++) s.FillRect(i * 32, i * 32, 8, 8, a); }) == 6 && r[20] == 160 && r[21] == 160 && r[22] == 32,
                "Bis zu sechs getrennte Bereiche werden einzeln gemeldet");
            damage(() => { });
            Check(damage(() => { for (int i = 0; i < 7; i++) s.FillRect(i * 32, i * 32, 8, 8, a); }) == 1 && r[0] == 0 && r[1] == 0 && r[2] == 224 && r[3] == 224,
                "Mehr als sechs Bereiche werden zu einem, der alle umfasst");
            // Die Ecken kommen aus einer Tabelle für die linke obere, die anderen drei sind gespiegelt.
            Surface round = new Surface(64, 48, 2);
            round.FillRoundRect(3, 2, 57, 43, 9, a);
            round.StrokeRoundRect(3, 2, 57, 43, 9, b);
            bool mirrored = round.Pixels[4 * 128 + 6] == 0 && round.Pixels[5 * 128 + 6 + 18] != 0; // die Ecke selbst bleibt frei
            for (int j = 0; j < 86 && mirrored; j++)
                for (int i = 0; i < 114 && mirrored; i++)
                    mirrored = round.Pixels[(4 + j) * 128 + 6 + i] == round.Pixels[(4 + 85 - j) * 128 + 6 + 113 - i]
                        && round.Pixels[(4 + j) * 128 + 6 + i] == round.Pixels[(4 + j) * 128 + 6 + 113 - i];
            for (int j = 0; j < 18 && mirrored; j++) // und jede Ecke in sich, entlang ihrer Schräge
                for (int i = 0; i < j && mirrored; i++)
                    mirrored = round.Pixels[(4 + j) * 128 + 6 + i] == round.Pixels[(4 + i) * 128 + 6 + j];
            Check(mirrored, "Abgerundete Ecken und ihr Rahmen sind oben und unten, links und rechts gleich und in sich gespiegelt");
            Surface twice = new Surface(64, 64, 2);
            twice.Measure();
            twice.Damage(r);
            twice.Measure();
            twice.FillRect(33, 1, 1, 1, a);
            Check(twice.Damage(r) == 1 && r[0] == 32 && r[1] == 0 && r[2] == 32 && r[3] == 32, "Bei Retina sind Kacheln in Punkten gleich groß, die Bereiche kommen in Punkten");
        }

        // Stückweises Neuzeichnen in der Größe von Antonios Mac im Vollbild (1470x923 Punkte, doppelt gezeichnet):
        // Tippen und Fensterziehen zeichnen nur ihre Umgebung neu. Am Ende die Zeiten, zum Vergleichen vor und nach einem Umbau.
        private static void Pieces()
        {
            Check(Settings.Rows(new Resolution(2940, 1848), new Resolution(1470, 923), 2) == 1846
                && Settings.Rows(new Resolution(2940, 1848), new Resolution(1470, 924), 2) == 1848
                && Settings.Rows(new Resolution(2940, 1848), new Resolution(1470, 950), 2) == 1848
                && Settings.Rows(new Resolution(1440, 900), new Resolution(1470, 923), 1) == 900
                && Settings.Rows(new Resolution(2940, 1848), new Resolution(1400, 900), 2) == 1848
                && Settings.Rows(new Resolution(2940, 1848), new Resolution(0, 0), 1) == 1848,
                "Meldet QEMU mehr Zeilen, als sein Fenster hat, zeigt VibanOS nur die Zeilen des Fensters");
            Check(!Settings.Stretched(2940, 1846, new Resolution(1470, 923), 2) && Settings.Stretched(2940, 1848, new Resolution(1470, 923), 2)
                && Settings.Stretched(1440, 900, new Resolution(1470, 923), 1) && !Settings.Stretched(1440, 900, new Resolution(0, 0), 1),
                "Nur wenn das Bild nicht genau auf den Bildschirm des Rechners passt, gilt es als gestreckt");

            Surface.DefaultScale = 2;
            desktop.Resize(1470, 923);
            Surface front = new Surface(1470, 923);
            desktop.Open(Icons.Terminal);
            animTime += 1000;
            Draw(front);
            Window w = desktop.Active;
            Check(w is TerminalWindow && compared > 40, "Nach jedem Schritt des Selbsttests ergab stückweises Neuzeichnen dasselbe Bild wie ein ganzes (" + compared + " Vergleiche)");

            long all = (long)front.Width * front.Height;
            Type("x");
            Check(Draw(front) && dirtyArea * 20 < all, "Ein getippter Buchstabe zeichnet nur seine Umgebung neu (" + dirtyArea * 100 / all + " % des Bildes)");
            int gripX = w.X + w.Width / 2, gripY = w.Y + T.Size.TitleBar / 2;
            desktop.OnMouse(gripX, gripY, true);
            Draw(front);
            desktop.OnMouse(gripX + 12, gripY + 7, true);
            Check(Draw(front) && dirtyArea >= (long)w.Width * w.Height && dirtyArea < (long)(w.Width + 200) * (w.Height + 200),
                "Ein gezogenes Fenster zeichnet nur sich und seinen Schatten neu (" + dirtyArea * 100 / all + " % des Bildes)");
            int[] three = { 10, 20, 30, 40, 5, 50, 10, 10, 100, 0, 20, 30 };
            Array.Copy(three, desktop.Dirty, three.Length);
            desktop.DirtyCount = 3;
            int bx, by, bw, bh;
            desktop.DirtyBounds(out bx, out by, out bw, out bh);
            Check(bx == 5 && by == 0 && bw == 115 && bh == 60, "Das Rechteck um alle geänderten Ausschnitte umfasst genau sie");

            // Zeiten: je 20 Bilder
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 20; i++) { desktop.Redraw(); desktop.Frame(front); }
            double whole = watch.Elapsed.TotalMilliseconds / 20;
            watch.Restart();
            for (int i = 0; i < 20; i++) { desktop.OnMouse(gripX + 12 + 5 * (i + 1), gripY + 7 + 3 * (i + 1), true); desktop.Frame(front); }
            double drag = watch.Elapsed.TotalMilliseconds / 20;
            desktop.OnMouse(gripX, gripY, false);
            desktop.Frame(front);
            watch.Restart();
            for (int i = 0; i < 20; i++) { Type("x"); desktop.Frame(front); }
            double type = watch.Elapsed.TotalMilliseconds / 20;
            watch.Restart();
            for (int i = 0; i < 20; i++) { desktop.OnMouse(300 + 7 * i, 200 + 5 * i, false); desktop.Frame(front); }
            double mouse = watch.Elapsed.TotalMilliseconds / 20;
            Console.WriteLine("Zeit je Bild bei " + front.PixelWidth + "x" + front.PixelHeight + ": alles neu " + whole.ToString("0.0") + " ms, Fenster ziehen "
                + drag.ToString("0.0") + " ms, Buchstabe tippen " + type.ToString("0.00") + " ms, nur Maus " + mouse.ToString("0.000") + " ms");
            Surface.DefaultScale = 1;
        }

        // Kontextwechsel (VIB-3). Steht am Ende, damit die Prozessnummern in den Bildern davor dieselben bleiben.
        private static void Contexts()
        {
            int kernelThread = Environment.CurrentManagedThreadId;
            int before = OS.Processes.All.Count;

            // Zwei Prozesse rechnen rekursiv und geben auf jeder Ebene die CPU ab.
            int threadA = 0, threadB = 0;
            Script a = Spawn(p => { threadA = Environment.CurrentManagedThreadId; p.Output = Sum(p, 20).ToString(); });
            Script b = Spawn(p => { threadB = Environment.CurrentManagedThreadId; p.Output = Sum(p, 30).ToString(); });
            Until(() => a.Steps == 5);
            Check(a.State == ProcessState.Ready && a.Output == "" && a.Context != null && OS.Processes.Current == null,
                "Ein Prozess bleibt mitten in seiner Aufrufkette stehen, wenn er die CPU abgibt");
            Until(() => a.State == ProcessState.Terminated && b.State == ProcessState.Terminated);
            Check(a.Output == "210" && b.Output == "465" && a.Steps == 21 && b.Steps == 31,
                "Zwei Prozesse rechnen abwechselnd in der Tiefe weiter: Jeder hat seinen eigenen Stack");
            Check(threadA != kernelThread && threadB != kernelThread && threadA != threadB && a.Context == null && b.Context == null,
                "Jeder Prozess läuft in seinem eigenen Thread und gibt ihn mit dem Ende ab");
            OS.Processes.Yield();
            Check(OS.Processes.Current == null, "Yield aus dem Kernel tut nichts");

            // block und unblock
            OS.Shell.Execute("start counter");
            Process counter = OS.Processes.All[OS.Processes.All.Count - 1];
            Until(() => counter.Steps == 3);
            OS.Shell.Execute("block " + counter.Id);
            Check(counter.State == ProcessState.Blocked && counter.StateText == "blockiert" && Last().Style == LineStyle.Normal, "block blockiert einen Prozess");
            for (int i = 0; i < 100; i++) OS.Tick();
            Check(counter.Steps == 3 && counter.Output == "Zähler 3", "Ein blockierter Prozess bekommt die CPU nicht");
            counter.Stopped = true; // Auch dann ist er vor allem blockiert, nicht "angehalten".
            OS.Shell.Execute("block " + counter.Id);
            counter.Stopped = false;
            Check(Last().Style == LineStyle.Error && Last().Text == "Prozess " + counter.Id + " ist schon blockiert.", "block meldet, wenn der Prozess schon blockiert ist");
            OS.Shell.Execute("block " + a.Id);
            Check(Last().Style == LineStyle.Error && Last().Text == "Prozess " + a.Id + " ist beendet.", "block meldet, wenn der Prozess beendet ist");
            OS.Shell.Execute("unblock " + counter.Id);
            Check(counter.State == ProcessState.Ready && Last().Style == LineStyle.Normal, "unblock macht ihn wieder bereit");
            Until(() => counter.Steps == 4);
            Check(counter.Output == "Zähler 4", "Nach unblock zählt er dort weiter, wo er stand");
            OS.Shell.Execute("unblock " + counter.Id);
            Check(Last().Style == LineStyle.Error && counter.State == ProcessState.Ready, "unblock meldet, wenn der Prozess nicht blockiert ist");
            OS.Shell.Execute("block 9999");
            Check(Last().Text == "Kein Prozess mit der ID 9999.", "block meldet, wenn es den Prozess nicht gibt");
            OS.Shell.Execute("unblock");
            Check(Last().Text == "Aufruf: unblock <pid>", "unblock ohne Nummer nennt den Aufruf");

            // context
            List<ShellLine> lines = OS.Shell.Lines;
            OS.Shell.Execute("context " + counter.Id);
            Check(lines[lines.Count - 3].Text == "Prozess " + counter.Id + " (counter), bereit, 4 mal an der CPU"
                && lines[lines.Count - 2].Text == "Thread " + counter.Context.ThreadId + ", eigener Stack mit 256 KB", "context zeigt Thread und Stack eines Prozesses");
            Platform.Hardware.FakeThreads = true;
            OS.Shell.Execute("context " + counter.Id);
            Platform.Hardware.FakeThreads = false;
            Check(lines[lines.Count - 11].Text == "Thread 7, eigener Stack mit 256 KB ab 0x0000000001000000"
                && lines[lines.Count - 9].Text == "RIP    0x0000000000001000  RSP    0x0000000000001001"
                && Last().Text == "R14    0x0000000000001010  R15    0x0000000000001011", "context zeigt die gesicherten Register");
            Process fresh = OS.Processes.Start(new CounterProcess());
            OS.Shell.Execute("context " + fresh.Id);
            Check(Last().Text.StartsWith("Noch nicht gelaufen"), "context sagt, wenn ein Prozess noch keinen Stack hat");

            // Blockieren mitten im Programm
            Script sleeper = Spawn(p => { p.Output = "vor"; OS.Processes.Block(p); p.Output = "nach"; });
            Until(() => sleeper.Steps == 1);
            for (int i = 0; i < 100; i++) OS.Tick();
            Check(sleeper.State == ProcessState.Blocked && sleeper.Output == "vor" && sleeper.Steps == 1,
                "Blockiert sich ein Prozess selbst, bleibt er an dieser Stelle stehen");
            OS.Processes.Unblock(sleeper);
            Until(() => sleeper.State == ProcessState.Terminated);
            Check(sleeper.Output == "nach" && sleeper.Steps == 2, "Geweckt läuft er hinter dem Block weiter");

            Mutex door = new Mutex("tür");
            Script first = Spawn(p => { door.Lock(p.Id); p.Pause(); p.Pause(); door.Unlock(p.Id); });
            Until(() => first.Steps == 1);
            bool waited = false;
            Script second = Spawn(p => { while (!door.Lock(p.Id)) { waited = true; p.Pause(); } p.Output = "drin"; door.Unlock(p.Id); });
            Until(() => second.Steps == 1);
            Check(second.State == ProcessState.Blocked && door.Owner == first.Id, "Ein Prozess wartet mitten im Programm auf eine Sperre");
            Until(() => second.State == ProcessState.Terminated);
            Check(waited && second.Output == "drin" && second.Steps == 2 && door.Owner == Mutex.Nobody,
                "Mit der Freigabe läuft der Wartende weiter und bekommt die Sperre");
            // Dasselbe mit Block statt Yield: Die Sperre hat den Prozess schon blockiert, die CPU muss er trotzdem abgeben.
            Script holder = Spawn(p => { door.Lock(p.Id); p.Pause(); p.Pause(); door.Unlock(p.Id); });
            Until(() => holder.Steps == 1);
            int tries = 0;
            Script blocker = Spawn(p => { while (!door.Lock(p.Id) && tries < 100) { tries++; OS.Processes.Block(p); } door.Unlock(p.Id); });
            Until(() => blocker.State == ProcessState.Terminated);
            Check(tries == 1 && blocker.Steps == 2, "Block gibt die CPU auch ab, wenn der Prozess schon blockiert ist");

            // Beenden: Der Stack wird abgebaut, der Kontext geht an den nächsten Prozess.
            Script leaver = Spawn(p => { Syscall.Invoke(SyscallNumber.Exit); p.Pause(); p.Output = "lebt noch"; });
            Until(() => leaver.State == ProcessState.Terminated);
            Check(leaver.Output == "" && leaver.Steps == 1 && leaver.Context == null, "Nach dem Systemaufruf exit läuft das Programm nicht weiter");
            bool cleaned = false;
            Script victim = Spawn(p => { try { while (true) p.Pause(); } finally { cleaned = true; } });
            Until(() => victim.Steps == 2);
            int threads = Context.Count;
            OS.Processes.Kill(victim.Id);
            OS.Tick();
            Check(cleaned && victim.Context == null, "kill baut den Stack eines wartenden Prozesses ab, seine finally-Blöcke laufen");
            cleaned = false;
            victim = Spawn(p => { try { while (true) p.Pause(); } finally { cleaned = true; p.Pause(); cleaned = false; } });
            Until(() => victim.Steps == 1);
            victim.OnSignal(Signal.Term);
            OS.Tick();
            Check(cleaned && victim.Context == null && OS.Processes.Get(victim.Id) == victim,
                "Auch nach dem Signal Term räumt ein wartender Prozess auf, warten kann er dabei nicht mehr");
            Check(Context.Count == threads, "Ein neuer Prozess übernimmt den Kontext eines beendeten");
            Script hoarder = Spawn(p => { try { while (true) p.Pause(); } finally { Syscall.Invoke(SyscallNumber.Alloc); } });
            Until(() => hoarder.Steps == 1);
            OS.Processes.Kill(hoarder.Id);
            OS.Tick();
            Check(hoarder.Context == null && OS.Memory.TableOf(hoarder.Id) == null, "Speicher, den ein Prozess beim Aufräumen noch anfordert, wird frei");
            Script stubborn = Spawn(p => { while (true) { try { p.Pause(); } catch (ProcessKilled) { p.Output = "abgefangen"; } } });
            Until(() => stubborn.Steps == 1);
            OS.Processes.Kill(stubborn.Id);
            OS.Tick();
            Check(stubborn.Output == "abgefangen" && stubborn.Context == null && OS.Tick(), "Ein Prozess, der sein Ende abfängt, hält das System nicht auf");
            Script broken = Spawn(p => { p.Pause(); throw new InvalidOperationException("kaputt"); });
            Until(() => broken.State == ProcessState.Terminated);
            Check(broken.Output == "Abbruch: kaputt" && broken.Context == null, "Ein Fehler mitten im Programm beendet nur diesen Prozess");

            // Obergrenze: Jeder Prozess braucht einen Thread.
            while (OS.Processes.All.Count < ProcessManager.MaxProcesses) OS.Processes.Start(new CounterProcess());
            OS.Shell.Execute("start counter");
            Check(Last().Style == LineStyle.Error && Last().Text.StartsWith("Zu viele Prozesse") && OS.Processes.Start(new CounterProcess()) == null
                && OS.Processes.All.Count == ProcessManager.MaxProcesses, "Mehr als 64 Prozesse gibt es nicht zugleich");
            Process last = OS.Processes.All[OS.Processes.All.Count - 1];
            Until(() => last.Steps == 2);
            while (OS.Processes.All.Count > before) OS.Processes.Kill(OS.Processes.All[OS.Processes.All.Count - 1].Id);
            OS.Tick();
            Check(last.Context == null && Context.Count <= ProcessManager.MaxProcesses, "Für 64 Prozesse reichen 64 Threads, auch wenn viele kommen und gehen");

            // Ein Fenster ohne eigenes Programm zählt der Scheduler mit, die CPU übergibt er ihm nicht.
            foreach (Process p in OS.Processes.All) p.Stopped = true;
            bool idle = !OS.Tick();
            Process app = OS.Processes.Start(new AppProcess("Fenster"));
            threads = Context.Count;
            bool skipped = !OS.Tick() && !OS.Tick();
            Check(skipped && app.Steps == 2 && app.State == ProcessState.Ready && app.Context == null && Context.Count == threads,
                "Ein Fenster ohne eigenes Programm bekommt seinen Anteil, aber keinen Kontext");
            OS.Shell.Execute("context " + app.Id);
            Check(Last().Text.StartsWith("Ein Fenster ohne eigenes Programm"), "context sagt, dass ein Fenster keinen Stack braucht");
            app.Stopped = true;
            Process worker = OS.Processes.Start(new CounterProcess());
            Check(idle && OS.Tick() && worker.Steps == 1, "Tick meldet, ob ein Prozess an der CPU war");
            OS.Processes.Kill(worker.Id);
            OS.Processes.Kill(app.Id);
            OS.Tick();
            foreach (Process p in OS.Processes.All) p.Stopped = false;
        }

        // Umleitung und Pipes (VIB-24): |, >, >>, < und die Filter grep, wc, head, tail, sort.
        // Texteditor (VIB-29): Öffnen aus Dock, Terminal und Dateien, Tippen, Cursor, Umbruch, Blättern, Sichern, Rückfrage, Grenze.
        private static void EditorChecks(FilesWindow files, string home, string output, int dockRow)
        {
            Click(DockIconX(Icons.Editor), dockRow);
            Settle();
            EditorWindow editor = desktop.Active as EditorWindow;
            Check(editor != null && editor.FilePath == null && editor.Lines.Count == 1 && editor.Lines[0] == "" && !editor.Dirty,
                "Das Blatt im Dock öffnet den Texteditor mit einer neuen, leeren Datei");
            Type("Hallo\nWelt");
            Check(editor.Content == "Hallo\nWelt" && editor.Row == 1 && editor.Column == 4 && editor.Dirty, "Im Editor tippt man Text und Zeilenumbrüche");
            Press(Key.Up);
            bool up = editor.Row == 0 && editor.Column == 4;
            Press(Key.End);
            bool end = editor.Column == 5;
            Press(Key.Home);
            bool home0 = editor.Column == 0;
            Press(Key.Left);
            bool stays = editor.Row == 0 && editor.Column == 0;
            Press(Key.Down);
            Press(Key.Backspace);
            Type(" ");
            Check(up && end && home0 && stays && editor.Content == "Hallo Welt" && editor.Row == 0 && editor.Column == 6,
                "Pfeiltasten, Pos1 und Ende bewegen die Marke, Rücktaste am Zeilenanfang hängt die Zeile an die vorige");
            Press(Key.End);
            Press(Key.Delete);
            Press(Key.Right);
            Check(editor.Content == "Hallo Welt" && editor.Column == 10, "Entf und Pfeil rechts am Ende des Texts tun nichts");

            // Sichern: Eine neue Datei bekommt erst einen Namen, im eigenen Ordner.
            Press(Key.Save);
            bool naming = editor.Naming && !File.Exists(Path.Combine(home, "Ohne Titel.txt"));
            for (int i = 0; i < "Ohne Titel".Length; i++) Press(Key.Backspace);
            Type("gruss");
            Shot(output, "9-editor-sichern");
            Type("\n");
            string gruss = Path.Combine(home, "gruss.txt");
            Check(naming && !editor.Naming && File.Exists(gruss) && File.ReadAllText(gruss) == "Hallo Welt" && !editor.Dirty
                && editor.FilePath.EndsWith("gruss.txt") && editor.Message.StartsWith("Gesichert") && FileModes.Of(editor.FilePath).Owner == "root",
                "Strg+S fragt bei einer neuen Datei nach dem Namen und sichert sie im eigenen Ordner, sie gehört dem Nutzer");

            // Ungesicherte Änderungen gehen nicht still verloren.
            Type("!");
            Check(editor.Dirty && editor.Message == "", "Nach dem Tippen gilt die Datei als bearbeitet");
            Click(ControlX(editor, Window.CloseButton), editor.Y + T.Size.TitleBar / 2);
            Settle();
            bool asked = editor.Asking && desktop.Active == editor;
            Shot(output, "9-editor-frage");
            Press(Key.Escape);
            bool kept = !editor.Asking && editor.Dirty && desktop.Active == editor;
            Click(ControlX(editor, Window.CloseButton), editor.Y + T.Size.TitleBar / 2);
            Settle();
            ClickAt(editor.CenterOf(EditorWindow.Discard));
            Settle();
            Check(asked && kept && !(desktop.Active is EditorWindow) && File.ReadAllText(gruss) == "Hallo Welt",
                "Mit ungesicherten Änderungen fragt der rote Knopf nach, Abbrechen lässt den Text offen, Nicht sichern verwirft ihn");

            // Doppelklick in Dateien öffnet die Datei im Editor.
            ClickAt(files.CenterOf(FilesWindow.PlaceHome));
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("gruss.txt")));
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf("gruss.txt")));
            Settle();
            editor = desktop.Active as EditorWindow;
            Check(editor != null && editor.FilePath.EndsWith("gruss.txt") && editor.Content == "Hallo Welt" && !editor.Dirty && files.OpenFile == null,
                "Ein Doppelklick auf eine Datei in Dateien öffnet sie im Texteditor");
            ClickAt(editor.PointAt(0, 3));
            Check(editor.Row == 0 && editor.Column == 3, "Ein Klick in den Text setzt die Marke");

            // edit im Terminal (VIB-29), mit Umbruch und Blättern
            string[] many = new string[200];
            many[0] = new string('x', 300); // eine lange Zeile, die umbricht
            for (int i = 1; i < many.Length; i++) many[i] = "Zeile " + (i + 1);
            File.WriteAllText(Path.Combine(home, "viele.txt"), string.Join("\r\n", many));
            OS.Shell.Submit("edit");
            Check(Last().Style == LineStyle.Error && Last().Text.StartsWith("Aufruf: edit"), "edit ohne Datei sagt, wie es geht");
            OS.Shell.Submit("edit /home/root/notizen");
            Check(Last().Style == LineStyle.Error && Last().Text.StartsWith("Das ist ein Ordner"), "edit öffnet keinen Ordner");
            OS.Shell.Submit("edit /home/root/viele.txt");
            Settle();
            Check(desktop.Active == editor && editor.FilePath.EndsWith("viele.txt") && editor.Lines.Count == 200 && editor.Lines[1] == "Zeile 2",
                "edit öffnet eine Datei im Texteditor, Windows-Zeilenenden stören nicht");
            Press(Key.Down);
            Check(editor.Row == 0 && editor.Column > 0 && editor.Column < 300, "Eine lange Zeile bricht um, Pfeil ab geht in ihre nächste Bildschirmzeile");
            Press(Key.PageDown);
            Picture(editor);
            bool paged = editor.Row > 1 && editor.Top > 0;
            for (int i = 0; i < 30; i++) Press(Key.PageDown);
            Picture(editor);
            bool bottom = editor.Row == 199 && editor.Column == editor.Lines[199].Length;
            for (int i = 0; i < 30; i++) Press(Key.PageUp);
            Picture(editor);
            Shot(output, "9-editor");
            Check(paged && bottom && editor.Row == 0 && editor.Column == 0 && editor.Top == 0, "Bild auf und ab blättern im Editor, die Marke bleibt zu sehen");
            Type("Neu ");
            Press(Key.Save);
            string saved = File.ReadAllText(Path.Combine(home, "viele.txt"));
            Check(!editor.Dirty && saved.StartsWith("Neu xxx") && saved.Contains("\r\nZeile 2\r\n") && saved.EndsWith("Zeile 200"),
                "Strg+S sichert eine bestehende Datei, Windows-Zeilenenden bleiben");

            // Eine andere Datei mit ungesicherten Änderungen öffnen: erst die Rückfrage, Eingabe sichert.
            Type("!");
            OS.Shell.Submit("edit /home/root/neu2.txt");
            Settle();
            bool askedOpen = editor.Asking && editor.FilePath.EndsWith("viele.txt");
            Press(Key.Enter);
            Check(askedOpen && File.ReadAllText(Path.Combine(home, "viele.txt")).StartsWith("Neu !") && editor.FilePath.EndsWith("neu2.txt")
                && !File.Exists(Path.Combine(home, "neu2.txt")) && editor.Content == "",
                "Vor einer anderen Datei fragt der Editor nach ungesicherten Änderungen, Sichern sichert erst und öffnet dann");
            Type("frisch");
            Press(Key.Save);
            Check(File.ReadAllText(Path.Combine(home, "neu2.txt")) == "frisch", "edit mit einem neuen Namen legt die Datei beim Sichern an");
            ClickAt(editor.CenterOf(EditorWindow.NewFile));
            Check(editor.FilePath == null && editor.Content == "", "Neu beginnt eine leere Datei");

            // Nach einem Neustart: ein neues Fenster liest die gesicherte Datei wieder von der Platte.
            Click(ControlX(editor, Window.CloseButton), editor.Y + T.Size.TitleBar / 2);
            Settle();
            OS.Shell.Submit("edit gruss.txt");
            Settle();
            EditorWindow again = desktop.Active as EditorWindow;
            Check(again != null && again != editor && again.Content == "Hallo Welt", "Gesichertes steht nach dem Schließen in einem neuen Editor wieder da");
            editor = again;

            // Grenze: Eine große Datei füllt nicht den Speicher, der Editor liest nur ihren Anfang und lässt sie dann in Ruhe.
            string big = Path.Combine(home, "gross.txt");
            File.WriteAllText(big, new string('a', 100000));
            OS.Shell.Submit("edit gross.txt");
            Settle();
            int read = 0;
            foreach (string line in editor.Lines) read += line.Length;
            Type("b");
            bool refused = editor.Message.StartsWith("Die Datei ist zu groß") && editor.Content.IndexOf('b') < 0;
            Press(Key.Save);
            Check(editor.ReadOnly && read == EditorWindow.MaxBytes && refused && new FileInfo(big).Length == 100000 && editor.Info.StartsWith("Nur die ersten"),
                "Von einer großen Datei liest der Editor nur 64 KB und ändert sie nicht");
            string[] full = new string[656];
            for (int i = 0; i < full.Length; i++) full[i] = new string('a', 99);
            File.WriteAllText(big, string.Join("\n", full).Substring(0, EditorWindow.MaxBytes - 1)); // ein Byte unter der Grenze
            OS.Shell.Submit("edit gross.txt");
            Settle();
            Press(Key.End);
            Type("bc");
            Check(!editor.ReadOnly && editor.Bytes == EditorWindow.MaxBytes && editor.Message.StartsWith("Mehr als 64 KB"),
                "Auch beim Tippen wächst der Text nicht über 64 KB");
            Press(Key.Save);
            Check(new FileInfo(big).Length == EditorWindow.MaxBytes, "Eine Datei genau an der Grenze lässt sich sichern");
            File.Delete(big);
            Click(ControlX(editor, Window.CloseButton), editor.Y + T.Size.TitleBar / 2);
            Settle();
            File.Delete(Path.Combine(home, "viele.txt"));
            File.Delete(Path.Combine(home, "neu2.txt"));
            ClickAt(files.CenterOf(FilesWindow.PlaceHome));
        }

        // Texteditor als normaler Nutzer: Sichern prüft die Rechte mit Vfs.CanAccess wie 'write'.
        private static void EditorRights()
        {
            OS.Shell.Submit("edit /home/root/gruss.txt");
            Check(Last().Style == LineStyle.Error && Last().Text.StartsWith("Zugriff verweigert"), "edit öffnet keine fremde Datei ohne Leserecht");
            // Ihr Home-Ordner gehört in diesem Abschnitt des Selbsttests noch root, die Datei aber anna (wie nach 'write').
            string vfsFile = Vfs.Combine(OS.Users.Current.HomeDirectory, "eigen.txt");
            File.WriteAllText(vfsFile, "Text");
            FileModes.Created(vfsFile, false);
            OS.Shell.Submit("edit /home/anna/eigen.txt");
            Settle();
            EditorWindow editor = desktop.Active as EditorWindow;
            Type("!");
            OS.Shell.Submit("chmod 444 /home/anna/eigen.txt");
            Press(Key.Save);
            string file = Path.Combine(Vfs.Root, "home", "anna", "eigen.txt");
            Check(editor != null && editor.Dirty && editor.Message.StartsWith("Zugriff verweigert") && File.ReadAllText(file) == "Text",
                "Ohne Schreibrecht sichert der Editor nicht und sagt es");
            OS.Shell.Submit("chmod 644 /home/anna/eigen.txt");
            Press(Key.Save);
            Check(!editor.Dirty && File.ReadAllText(file) == "!Text", "Mit Schreibrecht klappt es");
            OS.Shell.Submit("chmod 444 /home/anna/eigen.txt");
            Click(ControlX(editor, Window.CloseButton), editor.Y + T.Size.TitleBar / 2);
            Settle();
            OS.Shell.Submit("edit /home/anna/eigen.txt");
            Settle();
            editor = desktop.Active as EditorWindow;
            Type("x");
            Check(editor.ReadOnly && editor.Content == "!Text" && editor.Message.StartsWith("Nur lesen") && editor.Info.EndsWith("nur lesen"),
                "Eine Datei ohne Schreibrecht öffnet der Editor nur zum Lesen");
            Press(Key.Save);
            Check(editor.Message.StartsWith("Zugriff verweigert") && File.ReadAllText(file) == "!Text", "Strg+S ändert sie auch dann nicht");
            Click(ControlX(editor, Window.CloseButton), editor.Y + T.Size.TitleBar / 2);
            Settle();
            File.Delete(vfsFile);
            FileModes.Forget(vfsFile);
        }

        private static void Pipes()
        {
            OS.Users.Login(UserManager.Root, "geheim");
            string home = OS.Users.Current.HomeDirectory, folder = Vfs.Combine(home, "pipes");
            Directory.CreateDirectory(folder);
            OS.Shell.CurrentDirectory = folder;
            File.WriteAllText(Vfs.Combine(folder, "b.txt"), "b");
            File.WriteAllText(Vfs.Combine(folder, "a.txt"), "a");
            Directory.CreateDirectory(Vfs.Combine(folder, "ordner"));

            StopClocks();
            OS.Shell.Execute("start clock");
            OS.Shell.Clear();
            OS.Shell.Execute("ps | grep clock");
            string row = OS.Shell.Lines.Count > 0 ? Last().Text : "";
            Check(OS.Shell.Lines.Count == 1 && row.Contains("clock"), "ps | grep clock zeigt nur die passende Zeile");
            int words = 0;
            foreach (string part in row.Split(' ')) if (part != "") words++;
            OS.Shell.Clear();
            OS.Shell.Execute("ps | grep clock | wc");
            Check(Output() == "1 Zeile, " + words + " Wörter, " + row.Length + " Zeichen", "Mehrere Pipes hintereinander");

            OS.Shell.Clear();
            OS.Shell.Execute("ls > liste.txt");
            bool quiet = OS.Shell.Lines.Count == 0;
            OS.Shell.Execute("ls");
            string listed = Output();
            OS.Shell.Clear();
            OS.Shell.Execute("cat liste.txt");
            Check(quiet && Output() == listed && File.ReadAllText(Vfs.Combine(folder, "liste.txt")) == listed, "ls > liste.txt und cat liste.txt zeigen dasselbe");
            Check(listed.Contains("liste.txt"), "Wie unter Unix gibt es die Zieldatei schon, während der Befehl läuft");
            // Über | kommt eine Datei in denselben Zeilen an wie über <: Tabulatoren bleiben, das letzte Zeilenende zählt nicht.
            File.WriteAllText(Vfs.Combine(folder, "tab.txt"), "a\tb\nc\n");
            OS.Shell.Clear();
            OS.Shell.Execute("wc < tab.txt");
            string direct = Output();
            OS.Shell.Clear();
            OS.Shell.Execute("cat tab.txt | wc");
            string piped = Output();
            OS.Shell.Clear();
            OS.Shell.Execute("cat tab.txt | tail 1");
            Check(direct == piped && Output() == "c", "cat datei | wc zählt wie wc < datei, tail 1 liefert die letzte Zeile");
            OS.Shell.Execute("echo eins > z.txt");
            OS.Shell.Execute("echo zwei >> z.txt");
            OS.Shell.Execute("echo \"drei | vier\" >>z.txt");
            Check(File.ReadAllText(Vfs.Combine(folder, "z.txt")) == "eins\nzwei\ndrei | vier", "> schreibt neu, >> hängt eine Zeile an, | in Anführungszeichen ist Text");
            OS.Shell.Execute("echo eins > z.txt");
            Check(File.ReadAllText(Vfs.Combine(folder, "z.txt")) == "eins", "> überschreibt");

            File.WriteAllText(Vfs.Combine(folder, "w.txt"), "Birne\napfel\nÄpfel\nApfel\n");
            OS.Shell.Clear();
            OS.Shell.Execute("sort < w.txt");
            Check(Output() == "Apfel\nBirne\napfel\nÄpfel", "sort sortiert nach Zeichencode, ohne Ländereinstellung");
            OS.Shell.Clear();
            OS.Shell.Execute("wc < w.txt");
            Check(Output() == "4 Zeilen, 4 Wörter, 20 Zeichen", "wc zählt Zeilen, Wörter und Zeichen, das letzte Zeilenende beginnt keine Zeile");
            OS.Shell.Clear();
            OS.Shell.Execute("sort < w.txt | head 2");
            string head = Output();
            OS.Shell.Clear();
            OS.Shell.Execute("sort < w.txt | tail -n 1");
            string tail = Output();
            OS.Shell.Clear();
            OS.Shell.Execute("help > hilfe.txt");
            OS.Shell.Execute("head < hilfe.txt");
            int ten = OS.Shell.Lines.Count;
            OS.Shell.Execute("tail 0 < hilfe.txt");
            Check(head == "Apfel\nBirne" && tail == "Äpfel" && ten == 10 && OS.Shell.Lines.Count == 10, "head und tail zeigen die ersten und letzten Zeilen, ohne Angabe 10");
            OS.Shell.Clear();
            OS.Shell.Execute("grep Apfel < w.txt");
            Check(Output() == "Apfel", "grep unterscheidet Groß- und Kleinschreibung");

            // Fehler gehen ins Terminal, nicht in die Datei.
            OS.Shell.Clear();
            OS.Shell.Execute("cat fehlt.txt > leer.txt");
            Check(OS.Shell.Lines.Count == 1 && Last().Style == LineStyle.Error && File.ReadAllText(Vfs.Combine(folder, "leer.txt")) == "", "Fehler gehen ins Terminal, nicht in die Datei");
            OS.Shell.Clear();
            OS.Shell.Execute("cat leer.txt | wc");
            string empty = Output();
            OS.Shell.Clear();
            OS.Shell.Execute("wc < leer.txt");
            Check(empty == Output() && empty.StartsWith("0 Zeilen"), "Eine leere Datei hat auch in der Pipe keine Zeile");
            OS.Shell.Execute("grep x");
            Check(Last().Style == LineStyle.Error && Last().Text.Contains("liest aus einer Pipe"), "Ein Filter ohne Eingabe sagt, wie es geht");
            OS.Shell.Execute("echo a|b");
            Check(Last().Text.StartsWith("Unbekannter Befehl: b"), "| ohne Anführungszeichen trennt Befehle");
            string[] wrong = { "| grep x", "ls |", "ls >", "ls > a.txt | grep a", "grep a < a.txt < b.txt", "ls | grep a < a.txt", "ls > a.txt > b.txt" };
            bool refused = true;
            for (int i = 0; i < wrong.Length; i++)
            {
                OS.Shell.Clear();
                OS.Shell.Execute(wrong[i]);
                refused &= OS.Shell.Lines.Count == 1 && Last().Style == LineStyle.Error;
            }
            Check(refused && File.ReadAllText(Vfs.Combine(folder, "a.txt")) == "a", "Falsch gesetzte |, < und > werden abgelehnt, ohne etwas auszuführen");
            OS.Shell.Execute("ls > ordner");
            Check(Last().Text.StartsWith("Das ist ein Ordner"), "> schreibt nicht in einen Ordner");

            // Was nachfragt oder in Schritten arbeitet, lässt sich nicht umleiten. Es fängt gar nicht erst an.
            OS.Shell.Execute("passwd | grep x");
            Check(!OS.Shell.Asking && Last().Text.StartsWith("passwd: Befehle mit Rückfrage"), "Eine Rückfrage bleibt nicht in einer Pipe hängen");
            OS.Shell.Clear();
            OS.Shell.Execute("rm -r ordner > log.txt");
            Check(!OS.Shell.Busy && Directory.Exists(Vfs.Combine(folder, "ordner")) && OS.Shell.Lines.Count == 1
                && Last().Text.StartsWith("rm: Befehle mit Rückfrage") && !File.Exists(Vfs.Combine(folder, "log.txt")),
                "Arbeit in Schritten startet nicht in einer Umleitung");

            // In einem Skript (VIB-28) läuft dessen Arbeit schon: Pipes und Umleitungen gehen, abgelehnt wird nur, was die Zeile startet.
            File.WriteAllText(Vfs.Combine(folder, "p.sh"), "echo eins | wc\necho zwei > s.txt\necho fertig\n");
            OS.Shell.Clear();
            OS.Shell.Execute("sh p.sh");
            Finish();
            string scriptOut = Vfs.Combine(folder, "s.txt");
            Check(!OS.Shell.Busy && File.Exists(scriptOut) && File.ReadAllText(scriptOut) == "zwei" && Last().Text == "fertig" && OS.Shell.Lines.Count == 2,
                "Pipes und Umleitungen laufen auch in einem Skript");
            File.WriteAllText(Vfs.Combine(folder, "r.sh"), "sleep 1 > log.txt\necho weiter\n");
            OS.Shell.Clear();
            OS.Shell.Execute("sh r.sh");
            Finish();
            string log = Vfs.Combine(folder, "log.txt");
            Check(!OS.Shell.Busy && !Shown("weiter") && Last().Text.Contains("abgebrochen nach dem Fehler in Zeile 1") && !File.Exists(log)
                && !File.ReadAllText(Path.Combine(Vfs.SystemDirectory, "permissions.txt")).Contains("log.txt"),
                "Startet eine Zeile im Skript Arbeit in einer Umleitung, endet nur sie, und das Skript bricht mit dem Fehler ab");
            Check(OS.Shell.Complete("ps | gre", new List<string>()) == "ps | grep " && OS.Shell.Complete("cat a.txt >lis", new List<string>()) == "cat a.txt >liste.txt",
                "Tab ergänzt nach | einen Befehl und nach > eine Datei");

            // Dieselben Rechte wie cat und write.
            string open = Vfs.Combine(Vfs.Root, "offen"), foreign = Vfs.Combine(open, "fremd.txt");
            Directory.CreateDirectory(open);
            File.WriteAllText(foreign, "alt");
            OS.Shell.Execute("chmod 666 " + foreign);
            OS.Users.Add("pia", "piapw", UserManager.UserGroup);
            OS.Users.Login("pia", "piapw");
            OS.Shell.Execute("ls > /system/liste.txt");
            bool written = File.Exists(Path.Combine(Vfs.SystemDirectory, "liste.txt"));
            OS.Shell.Execute("grep root < /system/users.txt");
            Check(!written && Last().Text == "Zugriff verweigert: " + Vfs.SystemDirectory + Vfs.Separator + "users.txt", "Umleitung prüft die Rechte wie cat und write");
            // VIB-18: > ändert wie write eine beschreibbare Datei auch im fremden Ordner, legt dort aber nichts an.
            OS.Shell.Execute("echo neu > " + foreign);
            OS.Shell.Execute("echo neu > " + Vfs.Combine(open, "anders.txt"));
            Check(File.ReadAllText(foreign) == "neu" && !File.Exists(Vfs.Combine(open, "anders.txt")) && Last().Text.StartsWith("Zugriff verweigert"),
                "> braucht für eine bestehende Datei nur ihr w, für eine neue das w am Ordner");
            string mine = Vfs.Combine(OS.Users.Current.HomeDirectory, "eigen.txt");
            OS.Shell.Execute("echo hallo > " + mine);
            Check(FileModes.Of(mine).Owner == "pia" && FileModes.Of(mine).Bits == FileModes.FileBits, "Eine mit > neu angelegte Datei gehört dem Nutzer, mit 644");
            OS.Users.Login(UserManager.Root, "geheim");
            Directory.Delete(open, true);
            FileModes.Forget(open);
            OS.Shell.CurrentDirectory = home;
            StopClocks();
        }

        private static void StopClocks()
        {
            foreach (Process p in new List<Process>(OS.Processes.All))
                if (p.Name == "clock") OS.Processes.Kill(p.Id);
            OS.Tick();
        }

        // Alle Zeilen des Terminals, mit Zeilenende getrennt.
        private static string Output()
        {
            List<string> texts = new List<string>();
            foreach (ShellLine line in OS.Shell.Lines) texts.Add(line.Text);
            return string.Join("\n", texts);
        }

        // Zugriffsbeschränkung (VIB-18): Besitzer, Gruppe und Rechte aus system/permissions.txt, chmod, chown, ls -l.
        private static void Permissions()
        {
            // lena legt an, mia ist die andere. Beide in users, lena auch in admin.
            OS.Users.Add("lena", "lenapw", UserManager.UserGroup);
            OS.Users.Add("mia", "miapw", UserManager.UserGroup);
            OS.Users.AddToGroup(OS.Users.Find("lena"), UserManager.AdminGroup);
            string lena = Vfs.Root + "home/lena", file = lena + "/geheim.txt";
            As(UserManager.Root, "geheim");
            OS.Shell.Execute("ls -l /home");
            Check(Shown("drwx------ lena     users    lena/") && Shown("drwx------ mia      users    mia/") && Shown("drwx------ root     admin    root/"),
                "Home-Ordner gehören ihrem Nutzer und sind nur für ihn (700)");

            As("lena", "lenapw");
            OS.Shell.Execute("write geheim.txt nur für mich");
            OS.Shell.Execute("mkdir projekt");
            OS.Shell.Execute("ls -l");
            Check(Shown("-rw-r--r-- lena     users    geheim.txt") && Shown("drwxr-xr-x lena     users    projekt/"),
                "Neues gehört dem, der es anlegt, Dateien mit 644 und Ordner mit 755");
            As("mia", "miapw");
            OS.Shell.Execute("cat " + file);
            Check(Last().Text == "Zugriff verweigert: " + file, "Eine Datei in einem fremden Home-Ordner kann niemand lesen");
            OS.Shell.Execute("ls " + lena);
            Check(Last().Text == "Zugriff verweigert: " + lena, "Einen fremden Home-Ordner kann niemand auflisten");

            As("lena", "lenapw");
            OS.Shell.Execute("chmod 755 /home/lena");
            OS.Shell.Execute("chmod 600 geheim.txt");
            Check(Last().Text == "-rw------- lena users " + file, "chmod setzt die Rechte und zeigt sie");
            As("mia", "miapw");
            OS.Shell.Execute("ls " + lena);
            bool listed = Last().Style != LineStyle.Error;
            OS.Shell.Execute("cat " + file);
            Check(listed && Last().Text == "Zugriff verweigert: " + file, "Mit 755 am Ordner sieht man hinein, eine Datei mit 600 bleibt zu");
            As("lena", "lenapw");
            OS.Shell.Execute("chmod 644 geheim.txt");
            As("mia", "miapw");
            OS.Shell.Execute("cat " + file);
            bool read = Last().Text == "nur für mich";
            OS.Shell.Execute("write " + file + " überschrieben");
            bool written = Last().Style != LineStyle.Error;
            OS.Shell.Execute("rm " + file);
            Check(read && !written && File.ReadAllText(file) == "nur für mich" && Last().Text.StartsWith("Zugriff verweigert") && File.Exists(file),
                "Nach chmod 644 kann ein anderer die Datei lesen, aber nicht ändern oder löschen");
            OS.Shell.Execute("touch " + lena + "/neu.txt");
            Check(Last().Text.StartsWith("Zugriff verweigert") && !File.Exists(lena + "/neu.txt"), "Ohne w am Ordner legt niemand etwas darin an");
            // Ein Ordner für alle (777): Jeder legt darin an, Fremdes ändert und löscht aber nur, wer w an der Datei hat.
            As("lena", "lenapw");
            OS.Shell.Execute("mkdir offen");
            OS.Shell.Execute("chmod 777 offen");
            OS.Shell.Execute("write offen/liste.txt von lena");
            OS.Shell.Execute("write frei.txt für alle");
            OS.Shell.Execute("chmod 666 frei.txt");
            As("mia", "miapw");
            OS.Shell.Execute("rm " + lena + "/frei.txt");
            Check(File.Exists(lena + "/frei.txt") && Last().Text.StartsWith("Zugriff verweigert"), "Löschen braucht w am Ordner, auch wenn die Datei allen offensteht");
            OS.Shell.Execute("write " + lena + "/frei.txt von mia");
            Check(File.ReadAllText(lena + "/frei.txt") == "von mia",
                "Nach chmod 666 schreibt jeder in die Datei, der hinkommt, auch ohne w am Ordner (wie unter Unix)");
            OS.Shell.Execute("touch " + lena + "/offen/mia.txt");
            bool shared = File.Exists(lena + "/offen/mia.txt") && FileModes.Of(lena + "/offen/mia.txt").Owner == "mia";
            OS.Shell.Execute("write " + lena + "/offen/liste.txt von mia");
            bool changed = File.ReadAllText(lena + "/offen/liste.txt") != "von lena";
            OS.Shell.Execute("rm " + lena + "/offen/liste.txt");
            Check(shared && !changed && File.Exists(lena + "/offen/liste.txt"), "In einem Ordner mit 777 legt jeder an, Fremdes ändert und löscht er nicht");
            // Was ohne eigene Zeile erbt (settings.txt, Dateien von vor VIB-18), erbt kein w für Gruppe und andere (umask 022).
            File.WriteAllText(lena + "/offen/alt.txt", "alt");
            OS.Shell.Execute("cat " + lena + "/offen/alt.txt");
            bool readable = Last().Text == "alt";
            OS.Shell.Execute("write " + lena + "/offen/alt.txt von mia");
            bool overwritten = File.ReadAllText(lena + "/offen/alt.txt") != "alt";
            OS.Shell.Execute("rm " + lena + "/offen/alt.txt");
            Check(readable && !overwritten && File.Exists(lena + "/offen/alt.txt") && FileModes.Of(lena + "/offen/alt.txt").Bits == 0b111_101_101,
                "Eine Datei ohne eigene Zeile in einem Ordner mit 777 können andere lesen, aber nicht ändern oder löschen");
            // Eine Datei ohne eigene Zeile (etwa von vor VIB-18) erbt. Verschoben behält sie, was sie geerbt hatte.
            OS.Shell.Execute("chmod 777 /home/mia");
            As("lena", "lenapw");
            File.WriteAllText(lena + "/alt.txt", "alt");
            OS.Shell.Execute("mv alt.txt /home/mia");
            Check(File.Exists(Vfs.Root + "home/mia/alt.txt") && FileModes.Of(Vfs.Root + "home/mia/alt.txt").Owner == "lena"
                && FileModes.Of(Vfs.Root + "home/mia/alt.txt").Bits == FileModes.Of(lena).Bits, "mv nimmt auch geerbte Rechte mit");
            As("mia", "miapw");
            OS.Shell.Execute("chmod 700 /home/mia");
            OS.Shell.Execute("chmod 777 " + file);
            Check(Last().Text == "Zugriff verweigert: " + file && FileModes.Of(file).Bits == FileModes.FileBits, "chmod darf nur der Besitzer");
            OS.Shell.Execute("chown mia " + file);
            Check(Last().Text.StartsWith("Keine Berechtigung") && FileModes.Of(file).Owner == "lena", "chown darf nur root");
            // cp -r kopiert auch einen schreibgeschützten Ordner: Die Kopie bekommt rwx für den Besitzer dazu.
            OS.Shell.Execute("mkdir vorlage");
            OS.Shell.Execute("write vorlage/a.txt aus der Vorlage");
            OS.Shell.Execute("chmod 555 vorlage");
            OS.Shell.Execute("cp -r vorlage kopie");
            Finish();
            string copy = Vfs.Root + "home/mia/kopie";
            Check(File.Exists(copy + "/a.txt") && File.ReadAllText(copy + "/a.txt") == "aus der Vorlage" && FileModes.Of(copy).Bits == 0b111_101_101,
                "cp -r kopiert einen Ordner mit 555 samt Inhalt, die Kopie hat 755");

            // Es zählt genau eine Klasse: Wer in der Gruppe ist, bekommt die Rechte der Gruppe, auch wenn andere mehr dürfen.
            As("lena", "lenapw");
            OS.Shell.Execute("chmod 640 geheim.txt");
            As("mia", "miapw");
            OS.Shell.Execute("cat " + file);
            bool group = Last().Text == "nur für mich";
            As("lena", "lenapw");
            OS.Shell.Execute("chmod 604 geheim.txt");
            As("mia", "miapw");
            OS.Shell.Execute("cat " + file);
            Check(group && Last().Text == "Zugriff verweigert: " + file, "Die Rechte der Gruppe gelten für ihre Mitglieder, auch wenn andere mehr dürfen");
            OS.Shell.Execute("chmod 64 " + file);
            Check(Last().Text.StartsWith("Aufruf: chmod"), "chmod will drei Ziffern");

            // root darf immer alles, Administratoren nur mit sudo.
            As("lena", "lenapw");
            OS.Shell.Execute("chmod 000 geheim.txt");
            OS.Shell.Execute("chmod 700 /home/lena");
            OS.Shell.Execute("cat geheim.txt");
            Check(Last().Text == "Zugriff verweigert: " + file, "Auch der Besitzer braucht das Recht, er kann es sich aber geben");
            OS.Shell.Execute("cat /home/mia");
            Check(Last().Text.StartsWith("Zugriff verweigert"), "Administratoren kommen ohne sudo nicht in fremde Ordner");
            As(UserManager.Root, "geheim");
            OS.Shell.Execute("cat " + file);
            Check(Last().Text == "nur für mich", "root hat immer Zugriff");
            OS.Shell.Execute("chown mia:admin " + file);
            Check(Last().Text == "---------- mia admin " + file, "root ändert Besitzer und Gruppe");
            OS.Shell.Execute("chown niemand " + file);
            bool nobody = Last().Text == "Unbekannter Nutzer: niemand";
            OS.Shell.Execute("chown mia:niemand " + file);
            Check(nobody && Last().Text == "Unbekannte Gruppe: niemand" && FileModes.Of(file).Group == "admin", "chown nennt unbekannte Nutzer und Gruppen");

            // Verschieben nimmt die Rechte mit, Löschen vergisst sie, eine Kopie gehört dem, der kopiert.
            OS.Shell.Execute("mv " + file + " " + lena + "/projekt");
            string moved = lena + "/projekt/geheim.txt";
            Check(FileModes.Of(moved).Owner == "mia" && FileModes.Of(moved).Bits == 0, "mv nimmt Besitzer und Rechte mit");
            OS.Shell.Execute("cp " + moved + " " + lena + "/kopie.txt");
            Check(FileModes.Of(lena + "/kopie.txt").Owner == "root" && FileModes.Of(lena + "/kopie.txt").Bits == 0, "Eine Kopie gehört dem, der kopiert, mit den Rechten der Quelle");
            OS.Shell.Execute("rm " + lena + "/kopie.txt");
            Check(FileModes.Of(lena + "/kopie.txt").Owner == "lena", "Gelöscht fällt die Zeile weg, ein neuer Name erbt vom Ordner");

            // Nach einem Neustart gelten dieselben Rechte, auch die der Wurzel.
            OS.Shell.Execute("chmod 711 /");
            string saved = File.ReadAllText(Path.Combine(Vfs.SystemDirectory, "permissions.txt"));
            FileModes.Load();
            Check(saved.Contains("000;mia;admin;home/lena/projekt/geheim.txt\n") && FileModes.Of(moved).Owner == "mia" && FileModes.Of(lena).Bits == FileModes.HomeBits
                && FileModes.Of(Vfs.Root).Bits == 0b111_001_001, "Die Rechte stehen in system/permissions.txt und überstehen einen Neustart");
            OS.Shell.Execute("chmod 755 /");
            As("mia", "miapw");
            OS.Shell.Execute("cat /system/permissions.txt");
            Check(Last().Text.StartsWith("Zugriff verweigert"), "Die Rechtedatei ist Administratoren vorbehalten");
            As(UserManager.Root, "geheim");
        }

        // Meldet einen Nutzer an und stellt das Terminal leer in seinen Home-Ordner, wie nach login.
        private static void As(string name, string password)
        {
            OS.Users.Login(name, password);
            OS.Shell.Clear();
            OS.Shell.CurrentDirectory = OS.Users.Current.HomeDirectory;
        }

        // Synchronisation und Deadlocks (VIB-8): Freigabe beim Beenden, Erkennung, Banker, Erzeuger/Verbraucher.
        private static void Deadlocks()
        {
            // Endet der Besitzer, geht die Sperre sofort an den Nächsten, ohne dass jemand erneut Lock aufruft.
            Mutex door = new Mutex("tor");
            Script owner = Spawn(p => { door.Lock(p.Id); while (true) p.Pause(); });
            Until(() => owner.Steps == 1);
            Script next = Spawn(p => { while (!door.Lock(p.Id)) p.Pause(); p.Output = "drin"; while (true) p.Pause(); });
            Until(() => next.Steps == 1);
            Semaphore gate = new Semaphore("schranke", 0);
            Script queued = Spawn(p => { while (!gate.Wait(p.Id)) p.Pause(); });
            Until(() => queued.Steps == 1);
            OS.Processes.Kill(owner.Id);
            Check(door.Owner == next.Id && next.State == ProcessState.Ready, "Endet der Besitzer einer Sperre, bekommt sie der nächste Wartende");
            Until(() => next.Output == "drin");
            OS.Processes.Kill(queued.Id);
            Check(gate.Waiting.Count == 0, "Ein beendeter Prozess steht in keiner Warteschlange mehr");
            // Endet einer, den Signal schon geweckt hat, bevor er sein Wait wiederholt, kommt der Nächste dran.
            Script woken = Spawn(p => { while (!gate.Wait(p.Id)) p.Pause(); p.Output = "durch"; });
            Until(() => woken.Steps == 1);
            Script after = Spawn(p => { while (!gate.Wait(p.Id)) p.Pause(); p.Output = "durch"; });
            Until(() => after.Steps == 1);
            gate.Signal();
            OS.Processes.Kill(woken.Id);
            for (int i = 0; i < 100 && after.State != ProcessState.Terminated; i++) OS.Tick();
            Check(after.Output == "durch" && gate.Count == 0, "Kein Wecken einer Semaphore geht verloren, wenn der Geweckte endet");
            Script leaver = Spawn(p => { door.Lock(p.Id); });
            OS.Processes.Kill(next.Id);
            Until(() => leaver.State == ProcessState.Terminated);
            Check(door.Owner == Mutex.Nobody, "Wer mit einer Sperre endet, gibt sie frei");

            OS.Shell.Execute("deadlock check");
            Check(Last().Text.StartsWith("Kein Deadlock"), "deadlock check meldet, wenn es keinen gibt");
            OS.Shell.Execute("deadlock");
            Check(Last().Style == LineStyle.Error && Last().Text == "Aufruf: deadlock demo|check", "deadlock ohne Wahl nennt den Aufruf");

            // Ohne Schutz: Jeder hält eins und wartet auf das andere. Dazu einer, der auf den Drucker wartet, aber nicht im
            // Zyklus steckt: Er steht in der Liste vorn, die Erkennung muss ihn trotzdem weglassen.
            Script bystander = Spawn(p => { while (true) p.Pause(); });
            OS.Locks.Claim(bystander.Id, "drucker", 1);
            OS.Shell.Execute("deadlock demo");
            Process a = OS.Processes.All[OS.Processes.All.Count - 2], b = OS.Processes.All[OS.Processes.All.Count - 1];
            Until(() => a.State == ProcessState.Blocked && b.State == ProcessState.Blocked);
            Check(!OS.Locks.Request(bystander.Id, "drucker", 1), "Ein belegtes Betriebsmittel lässt den Nächsten warten");
            for (int i = 0; i < 100; i++) OS.Tick();
            Check(a.Output == "hält drucker, will datei" && b.Output == "hält datei, will drucker", "Ohne Schutz geraten die beiden in einen Deadlock");
            List<WaitEdge> cycle = OS.Locks.FindDeadlock();
            Check(cycle.Count == 2 && cycle[0].Holder == cycle[1].Pid && cycle[1].Holder == cycle[0].Pid
                && (cycle[0].Pid == a.Id ? cycle[0].On == "datei" : cycle[0].On == "drucker"), "Die Erkennung findet den Zyklus im Wartet-auf-Graphen");
            List<ShellLine> lines = OS.Shell.Lines;
            OS.Shell.Execute("deadlock check");
            Check(lines[lines.Count - 4].Text == "Deadlock zwischen 2 Prozessen:" && lines[lines.Count - 4].Style == LineStyle.Error
                && Shown("Prozess " + a.Id + " (deadlock1) wartet auf datei, gehalten von Prozess " + b.Id + " (deadlock2)")
                && Shown("Prozess " + b.Id + " (deadlock2) wartet auf drucker, gehalten von Prozess " + a.Id + " (deadlock1)"),
                "deadlock check zeigt, wer worauf wartet und wer es hält");
            OS.Shell.Execute("locks");
            Check(Shown("drucker   Betriebsmittel  " + Text.Pad("0 von 1 frei, hält " + a.Id, 27) + bystander.Id + ", " + b.Id)
                && Shown("datei     Betriebsmittel  " + Text.Pad("0 von 1 frei, hält " + b.Id, 27) + a.Id), "locks zeigt Besitzer und Wartende der Betriebsmittel");
            OS.Processes.Kill(bystander.Id);
            OS.Processes.Kill(a.Id);
            Until(() => b.State == ProcessState.Terminated);
            Check(b.Output == "fertig" && OS.Locks.FindDeadlock().Count == 0 && OS.Locks.Find("drucker").Available == 1
                && OS.Locks.Find("datei").Available == 1, "kill löst den Deadlock: Der andere bekommt, was er braucht, und wird fertig");

            // Auch Sperren können sich gegenseitig blockieren.
            Mutex left = new Mutex("links"), right = new Mutex("rechts");
            Script l = Spawn(p => { left.Lock(p.Id); p.Pause(); p.Pause(); while (!right.Lock(p.Id)) p.Pause(); });
            Script r = Spawn(p => { right.Lock(p.Id); p.Pause(); p.Pause(); while (!left.Lock(p.Id)) p.Pause(); });
            Until(() => l.State == ProcessState.Blocked && r.State == ProcessState.Blocked);
            cycle = OS.Locks.FindDeadlock();
            Check(cycle.Count == 2 && (cycle[0].On == "links" || cycle[0].On == "rechts"), "Die Erkennung findet auch einen Deadlock über Sperren");
            OS.Processes.Kill(l.Id);
            OS.Processes.Kill(r.Id);

            // Mit Banker bekommt der zweite sein erstes Betriebsmittel erst, wenn der erste fertig ist.
            OS.Shell.Execute("banker on");
            Check(OS.Locks.Banker && Last().Text.StartsWith("Banker-Algorithmus an"), "banker on schaltet die Vermeidung ein");
            OS.Shell.Execute("deadlock demo");
            a = OS.Processes.All[OS.Processes.All.Count - 2];
            b = OS.Processes.All[OS.Processes.All.Count - 1];
            bool deadlock = false, heldBack = false;
            for (int i = 0; i < 10000 && !(a.State == ProcessState.Terminated && b.State == ProcessState.Terminated); i++)
            {
                OS.Tick();
                deadlock |= OS.Locks.FindDeadlock().Count > 0;
                heldBack |= b.State == ProcessState.Blocked && OS.Locks.Find("datei").Available == 1;
            }
            Check(a.Output == "fertig" && b.Output == "fertig" && !deadlock && heldBack,
                "Mit Banker tritt der Deadlock nicht auf: Der zweite wartet, obwohl sein Betriebsmittel frei ist");

            // Banker gibt nur, was angemeldet ist, und nur, wenn danach jeder fertig werden kann.
            Script greedy = Spawn(p => { OS.Locks.Request(p.Id, "drucker", 1); });
            Until(() => greedy.State == ProcessState.Terminated);
            Check(greedy.Output == "Abbruch: drucker: mehr als angemeldet (0).", "Mit Banker bekommt niemand mehr als angemeldet");
            // Ein höherer Höchstbedarf, wenn schon verteilt ist, machte den Zustand unsicher: Banker lehnt ihn ab.
            Script u = Spawn(p => { while (true) p.Pause(); }), v = Spawn(p => { while (true) p.Pause(); });
            OS.Locks.Claim(u.Id, "drucker", 1);
            bool printer = OS.Locks.Request(u.Id, "drucker", 1);
            OS.Locks.Claim(v.Id, "datei", 1);
            OS.Locks.Claim(v.Id, "drucker", 1);
            bool document = OS.Locks.Request(v.Id, "datei", 1);
            string refusal = "";
            try { OS.Locks.Claim(u.Id, "datei", 1); } catch (InvalidOperationException e) { refusal = e.Message; }
            Check(printer && document && refusal == "datei: Höchstbedarf 1 machte den Zustand unsicher." && OS.Locks.Find("datei").Of(u.Id, true).Claim == 0,
                "Mit Banker gilt kein höherer Höchstbedarf, der den Zustand unsicher machte");
            OS.Processes.Kill(u.Id);
            OS.Processes.Kill(v.Id);
            Script x = Spawn(p => { while (true) p.Pause(); }), y = Spawn(p => { while (true) p.Pause(); });
            OS.Locks.Claim(x.Id, "drucker", 1);
            OS.Locks.Claim(x.Id, "datei", 1);
            OS.Locks.Claim(y.Id, "datei", 1);
            OS.Locks.Claim(y.Id, "drucker", 1);
            Check(OS.Locks.Request(x.Id, "drucker", 1) && !OS.Locks.Request(y.Id, "datei", 1) && y.State == ProcessState.Blocked,
                "Banker verweigert, was den Zustand unsicher machte");
            OS.Shell.Execute("banker off");
            Check(!OS.Locks.Banker && y.State == ProcessState.Ready && OS.Locks.Request(y.Id, "datei", 1), "banker off weckt, wer nur wegen Banker wartete");
            Check(!OS.Locks.Request(y.Id, "drucker", 1) && y.State == ProcessState.Blocked, "Ohne Banker wartet, wer ein belegtes Betriebsmittel will");
            // Der Zustand ist jetzt unsicher, aber nicht durch einen neuen Prozess: Dessen Anmeldung lehnt Banker nicht ab.
            OS.Locks.Banker = true;
            Script z = Spawn(p => { while (true) p.Pause(); });
            string late = "";
            try { OS.Locks.Claim(z.Id, "drucker", 1); } catch (InvalidOperationException e) { late = e.Message; }
            OS.Locks.Banker = false;
            OS.Processes.Kill(z.Id);
            Check(late == "" && !OS.Locks.Request(y.Id, "drucker", 1), "Banker lehnt keine Anmeldung ab, wenn der Zustand schon vorher unsicher war");
            OS.Locks.Release(x.Id, "drucker", 1);
            Check(y.State == ProcessState.Ready && OS.Locks.Request(y.Id, "drucker", 1), "Wer ein Betriebsmittel zurückgibt, weckt die Wartenden");
            OS.Shell.Execute("banker vielleicht");
            Check(Last().Style == LineStyle.Error && Last().Text == "Aufruf: banker on|off", "banker nennt den Aufruf");
            OS.Shell.Execute("banker");
            Check(Last().Text == "Banker-Algorithmus aus.", "banker ohne Wahl zeigt den Stand");
            OS.Processes.Kill(x.Id);
            OS.Processes.Kill(y.Id);
            Check(OS.Locks.Find("drucker").Shares.Count == 0 && OS.Locks.Find("datei").Available == 1, "Beendete Prozesse geben Betriebsmittel und Anmeldung frei");

            // Erzeuger/Verbraucher: Jeder Wert kommt genau einmal an, obwohl die Erzeuger mitten im Schreiben die CPU abgeben.
            OS.Shell.Execute("prodcons");
            ProdCons run = ProdCons.Last;
            OS.Shell.Execute("prodcons");
            Check(Last().Style == LineStyle.Error && Last().Text.StartsWith("prodcons läuft noch"), "prodcons startet nicht zweimal zugleich");
            bool full = false, raced = false;
            for (int i = 0; i < 10000 && run.Running; i++)
            {
                OS.Tick();
                full |= run.Workers[0].State == ProcessState.Blocked && run.Empty.Count == 0;
                raced |= run.Guard.Waiting.Count > 0;
            }
            ConsumerProcess consumer = (ConsumerProcess)run.Workers[2];
            Check(consumer.Received == ProdCons.Total && consumer.Missing == 0 && consumer.Doubled == 0
                && consumer.Output == "alle 100 Werte genau einmal empfangen", "Erzeuger/Verbraucher läuft ohne Datenverlust");
            Check(full && raced, "Dabei warten die Erzeuger auf freie Plätze und aufeinander");
            OS.Shell.Execute("locks");
            Check(Shown("puffer    Mutex           frei                       -") && Shown("frei      Semaphore       Zähler 4                   -")
                && Shown("belegt    Semaphore       Zähler 0                   -"), "locks zeigt Mutex und Semaphoren");
            OS.Shell.Execute("prodcons");
            ProdCons again = ProdCons.Last;
            Until(() => !again.Running);
            Check(again != run && ((ConsumerProcess)again.Workers[2]).Missing == 0 && OS.Locks.Semaphores.Count == 4,
                "prodcons lässt sich wiederholen und legt dabei keine neuen Semaphoren an");
            foreach (Process p in again.Workers) OS.Processes.Kill(p.Id);
            OS.Tick();
        }

        private const long BootClock = 5000; // Stand der Uhr beim Start, nicht 0: Der Timer muss von dort an rechnen
        private static long timerClock;

        // Interrupts (VIB-14): echter Timer, uptime, sleep, Signale, Zeitscheiben.
        private static void Interrupts()
        {
            long start = OS.Interrupts.TimerTicks, came = OS.Interrupts.TimerInterrupts;
            for (int i = 0; i < 20; i++) OS.Tick();
            bool still = OS.Interrupts.TimerTicks == start && OS.Interrupts.TimerInterrupts == came;
            Platform.Hardware.FireTimer(5);
            Check(OS.Interrupts.TimerRunning && still && OS.Interrupts.TimerTicks == start + 5, "Den Timer zählt der Interrupt, nicht die Kernel-Schleife");
            OS.Shell.Execute("interrupts");
            Check(Shown("IRQ0  Timer     " + Text.Pad(OS.Interrupts.TimerInterrupts.ToString(), 10) + "Timer-Interrupt, alle 10 ms"), "interrupts zeigt Zähler und Quelle");
            Platform.Hardware.FireTimer((int)(372300 - OS.Interrupts.TimerTicks));
            OS.Shell.Execute("uptime");
            Check(Last().Text == "Läuft seit 1:02:03, 372300 Ticks je 10 ms, davon 0 für verschluckte Timer-Interrupts nachgezählt.",
                "uptime rechnet die Ticks in Stunden, Minuten und Sekunden um");
            // QEMU verschluckt Interrupts, wenn der Gast nicht nachkommt: Eine Sekunde lang kam keiner, dann einer.
            long fired = OS.Interrupts.TimerInterrupts;
            timerClock = BootClock + (OS.Interrupts.TimerTicks + 100) * InterruptManager.TimerPeriodMs;
            Platform.Hardware.FireTimer(1);
            OS.Shell.Execute("uptime");
            Check(OS.Interrupts.TimerInterrupts == fired + 1
                && Last().Text == "Läuft seit 1:02:04, 372400 Ticks je 10 ms, davon 99 für verschluckte Timer-Interrupts nachgezählt.",
                "Verschluckte Timer-Interrupts zählt der Handler an der Uhr der CPU nach, uptime geht nicht nach");
            Platform.Hardware.FireTimer(5);
            Check(OS.Interrupts.TimerTicks == 372401 && OS.Interrupts.TimerInterrupts == fired + 6,
                "Kommen verschluckte Interrupts im Schwall nach, läuft die Uhr höchstens einen Tick vor");
            // Eine Sekunde lang kam wieder keiner: sleep wartet trotzdem ab jetzt, nicht ab dem letzten Interrupt.
            timerClock += 100 * InterruptManager.TimerPeriodMs;
            OS.Shell.Execute("sleep 0.025");
            bool counted = OS.Shell.Prompt == "sleep: noch 1 s, Escape bricht ab";
            Platform.Hardware.FireTimer(1);
            OS.Tick();
            Check(counted && OS.Shell.Busy, "sleep zählt ab der Uhr, auch wenn Interrupts verschluckt sind");
            timerClock += 3 * InterruptManager.TimerPeriodMs;
            OS.Tick();
            bool clockOnly = OS.Shell.Busy;
            Platform.Hardware.FireTimer(1);
            OS.Tick();
            Check(clockOnly && !OS.Shell.Busy, "sleep endet mit dem Timer-Interrupt, nicht schon an der Uhr");
            timerClock = BootClock; // Ab hier steht die Uhr wieder: Jeder Interrupt zählt einen Tick.

            // sleep wartet auf den Timer, nicht auf Durchläufe der Kernel-Schleife, aufgerundet auf ganze Interrupts.
            OS.Shell.Execute("sleep 0.025");
            for (int i = 0; i < 50; i++) OS.Tick();
            Platform.Hardware.FireTimer(2);
            OS.Tick();
            bool waiting = OS.Shell.Busy;
            Platform.Hardware.FireTimer(1);
            OS.Tick();
            Check(waiting && !OS.Shell.Busy, "sleep endet nach genau so vielen Timer-Interrupts, aufgerundet");

            // Signale: Der eigene Handler des Zählers fängt USR1, die anderen haben ihre Standardwirkung.
            OS.Shell.Execute("start counter");
            Process counter = OS.Processes.All[OS.Processes.All.Count - 1];
            Until(() => counter.Output == "Zähler 5");
            int steps = counter.Steps;
            OS.Shell.Execute("signal " + counter.Id + " USR1");
            Until(() => counter.Steps == steps + 1);
            Check(counter.Output == "Zähler 1" && counter.State == ProcessState.Ready, "Ein Signal löst den Handler des Prozesses aus");
            OS.Shell.Execute("signal " + counter.Id + " stop");
            steps = counter.Steps;
            for (int i = 0; i < 50; i++) OS.Tick();
            Check(counter.Stopped && counter.Steps == steps && Last().Text == "SIGSTOP an Prozess " + counter.Id + " (counter), er ist jetzt angehalten.",
                "signal STOP hält einen Prozess an");
            OS.Shell.Execute("signal " + counter.Id + " SIGCONT");
            Until(() => counter.Steps == steps + 1);
            Check(!counter.Stopped && counter.Output == "Zähler 2", "signal CONT lässt ihn weiterlaufen");
            OS.Shell.Execute("signal " + counter.Id + " 15");
            OS.Tick();
            Check(counter.State == ProcessState.Terminated && counter.Context == null && Last().Text.EndsWith("er ist jetzt beendet."), "signal 15 beendet ihn");
            OS.Shell.Execute("signal " + counter.Id + " TERM");
            Check(Last().Style == LineStyle.Error && Last().Text == "Prozess " + counter.Id + " ist beendet.", "signal meldet, wenn der Prozess beendet ist");
            OS.Shell.Execute("signal " + counter.Id + " HUP");
            Check(Last().Style == LineStyle.Error && Last().Text.StartsWith("Unbekanntes Signal: HUP"), "signal kennt nur seine vier Signale");
            OS.Shell.Execute("signal " + counter.Id);
            Check(Last().Text == "Aufruf: signal <pid> TERM|STOP|CONT|USR1", "signal ohne Signal nennt den Aufruf");
            OS.Processes.Kill(counter.Id);

            // Zeitscheiben: Der Prozess läuft über Yield hinweg weiter, bis so viele Timer-Interrupts vergangen sind.
            OS.Shell.Execute("slice");
            Check(Last().Text.StartsWith("Keine Zeitscheibe"), "Ohne Einstellung gibt es keine Zeitscheibe");
            // Die übrigen Prozesse ruhen: Die Attrappe zählt den Timer nur, wenn die Prüfung ihn auslöst.
            foreach (Process p in OS.Processes.All) p.Stopped = true;
            OS.Shell.Execute("slice 3");
            Check(OS.Processes.Slice == 3 && Last().Text.StartsWith("Zeitscheibe 3 Timer-Interrupts (30 ms)"), "slice stellt die Zeitscheibe ein");
            // Vorher verschluckte Interrupts zählen nicht in die erste Zeitscheibe, danach geht die Uhr mit dem Timer.
            timerClock = BootClock + (OS.Interrupts.TimerTicks + 100) * InterruptManager.TimerPeriodMs;
            int rounds = 0;
            Script worker = Spawn(p => { while (true) { rounds++; timerClock += InterruptManager.TimerPeriodMs; Platform.Hardware.FireTimer(1); p.Pause(); } });
            Until(() => worker.Steps == 2);
            Check(rounds == 6, "Mit Zeitscheibe läuft ein Prozess so viele Timer-Interrupts lang, wie sie dauert");
            Script sleeper = Spawn(p => { OS.Processes.Block(p); p.Output = "geweckt"; });
            Until(() => sleeper.Steps == 1);
            Check(sleeper.State == ProcessState.Blocked && sleeper.Output == "", "Wer blockiert, gibt die CPU auch mitten in der Zeitscheibe ab");
            OS.Processes.Kill(sleeper.Id);
            OS.Shell.Execute("slice 11");
            Check(Last().Style == LineStyle.Error && OS.Processes.Slice == 3, "slice lehnt zu lange Zeitscheiben ab");
            OS.Shell.Execute("slice 0");
            int before = rounds;
            steps = worker.Steps;
            Until(() => worker.Steps == steps + 2);
            Check(OS.Processes.Slice == 0 && rounds == before + 2, "slice 0 schaltet die Zeitscheibe ab");
            OS.Processes.Kill(worker.Id);
            OS.Tick();
            foreach (Process p in OS.Processes.All) p.Stopped = false;
        }

        // Ein Prozess, dessen Programm die Prüfung mitbringt.
        private class Script : Process
        {
            private readonly Action<Script> body;
            public Script(Action<Script> body) { Name = "test"; this.body = body; }
            public override void Run() { body(this); }
            public void Pause() { Yield(); }
        }

        private static Script Spawn(Action<Script> body) { return (Script)OS.Processes.Start(new Script(body)); }

        // Summiert 1 bis n rekursiv und gibt auf jeder Ebene die CPU ab: Die halbfertige Aufrufkette muss jeden Wechsel überstehen.
        private static int Sum(Script p, int n)
        {
            if (n == 0) return 0;
            p.Pause();
            return n + Sum(p, n - 1);
        }

        private static void Network()
        {
            NetworkDriver net = (NetworkDriver)OS.Drivers.Find("net0");
            OS.Shell.Clear();
            OS.Shell.Execute("drivers");
            Check(net.Status == DriverStatus.Running && Platform.Hardware.NetworkAddress == NetworkDriver.Address && Shown("Netzwerkkarte e1000e, IPv4 10.0.2.15"),
                "Beim Start findet net0 die Netzwerkkarte und gibt ihr 10.0.2.15");
            OS.Shell.Execute("ifconfig");
            Check(Shown("MAC 52:54:00:12:34:56") && Shown("IPv4 10.0.2.15, Maske 255.255.255.0, Gateway 10.0.2.2") && Shown("e1000e, verbunden"),
                "ifconfig zeigt Karte, MAC und Adresse");

            long now = 0;
            Cli.Commands.PingCommand.Clock = () => now;
            int sentBefore = Platform.Hardware.PingsSent;
            OS.Shell.Clear();
            OS.Shell.Execute("ping 10.0.2.2 2");
            OS.Tick();
            OS.Tick();
            Check(OS.Shell.Busy && Shown("Antwort von 10.0.2.2: Nr. 1, 0 ms") && Platform.Hardware.PingsSent == sentBefore + 1,
                "ping zeigt die Antwort, sobald sie da ist");
            for (int i = 0; i < 5; i++) OS.Tick();
            Check(OS.Shell.Busy && Platform.Hardware.PingsSent == sentBefore + 1, "ping schickt nur ein Echo je Sekunde und hält dabei nichts an");
            now += Cli.Commands.PingJob.Interval;
            OS.Tick();
            now += 3;
            OS.Tick();
            Check(Shown("Antwort von 10.0.2.2: Nr. 2, 3 ms") && Last().Text == "2 gesendet, 2 empfangen, 0 % verloren" && !OS.Shell.Busy,
                "Nach dem letzten Echo fasst ping zusammen");

            OS.Shell.Execute("ping 8.8.8.8 1");
            OS.Tick();
            now += Cli.Commands.PingJob.Interval - 1;
            OS.Tick();
            Check(OS.Shell.Busy && !Shown("Keine Antwort"), "ping wartet eine Sekunde auf die Antwort");
            now += 1;
            OS.Tick();
            Check(Shown("Keine Antwort von 8.8.8.8: Nr. 1") && Last().Text == "1 gesendet, 0 empfangen, 100 % verloren" && !OS.Shell.Busy,
                "Ohne Antwort zählt ping das Echo als verloren");

            // Kommt die Antwort auf Nr. 1 erst, wenn ping schon auf Nr. 2 wartet, zählt sie nicht für Nr. 2.
            OS.Shell.Clear();
            OS.Shell.Execute("ping 8.8.8.8 2");
            OS.Tick();
            now += Cli.Commands.PingJob.Interval;
            OS.Tick();
            Platform.Hardware.PingQueue.Add(1);
            OS.Tick();
            Check(OS.Shell.Busy && !Shown("Antwort von 8.8.8.8: Nr. 2"), "Eine verspätete Antwort zählt nicht für das nächste Echo");
            Platform.Hardware.PingQueue.Add(2);
            OS.Tick();
            Check(Shown("Antwort von 8.8.8.8: Nr. 2, 0 ms") && Last().Text == "2 gesendet, 1 empfangen, 50 % verloren", "Die Antwort mit der richtigen Nummer zählt");

            int sentNow = Platform.Hardware.PingsSent;
            foreach (string local in new[] { "ping 10.0.2.99", "ping 10.0.2.15", "ping 10.0.2.1 1" })
            {
                OS.Shell.Execute(local);
                Check(Last().Style == LineStyle.Error && Last().Text.StartsWith("ping: Im eigenen Netz antwortet nur das Gateway 10.0.2.2")
                    && !OS.Shell.Busy && Platform.Hardware.PingsSent == sentNow, "ping schickt im eigenen Netz nichts, worauf COSMOS ewig wartet: " + local);
            }

            OS.Shell.Clear();
            OS.Shell.Execute("ping 8.8.8.8");
            OS.Tick();
            OS.Shell.Cancel();
            Check(!OS.Shell.Busy && Shown("1 gesendet, 0 empfangen, 100 % verloren"), "Escape bricht ping ab und fasst zusammen");

            foreach (string wrong in new[] { "ping", "ping 10.0.2", "ping 10.0.2.256", "ping 10.0.2.2.1", "ping 10.0..2", "ping +10.0.2.2", "ping 10.0.2.2 0", "ping 10.0.2.2 x" })
            {
                OS.Shell.Execute(wrong);
                Check(Last().Style == LineStyle.Error && Last().Text.StartsWith("Aufruf: ping") && !OS.Shell.Busy, "ping lehnt ab: " + wrong);
            }
            bool exact = true;
            for (uint v = 0; v < 256; v++)
            {
                uint parsed;
                uint expected = v << 24 | (255 - v) << 16 | v << 8 | (v ^ 0x5A);
                exact &= NetworkDriver.Parse(NetworkDriver.Format(expected), out parsed) && parsed == expected;
            }
            Check(exact, "Jede Zahl von 0 bis 255 übersteht Format und Parse an jeder Stelle");

            OS.Shell.Execute("ifconfig");
            Check(Last().Text.EndsWith("Pings gesendet 6, Antworten 3"), "ifconfig zählt gesendete Pings und Antworten");

            net.Stop();
            Platform.Hardware.NetworkPresent = false;
            Check(!net.Start() && net.Status == DriverStatus.Stopped && net.Card == null, "Ohne Netzwerkkarte bleibt net0 gestoppt");
            OS.Shell.Execute("ifconfig");
            Check(Last().Text == Cli.Commands.Network.NoCard, "ifconfig sagt ohne Karte, wie man mit einer startet");
            OS.Shell.Execute("ping 10.0.2.2");
            Check(Last().Text == Cli.Commands.Network.NoCard && !OS.Shell.Busy, "ping sagt ohne Karte dasselbe");

            Platform.Hardware.NetworkPresent = true;
            net.Start();
            Cli.Commands.PingCommand.Clock = Transition.Milliseconds;
        }

        // Lässt den Scheduler laufen, bis die Bedingung gilt.
        private static void Until(Func<bool> done)
        {
            for (int i = 0; i < 10000 && !done(); i++) OS.Tick();
            if (!done()) throw new Exception("Prüfung fehlgeschlagen: Darauf hat der Scheduler vergeblich gewartet");
        }

        // Lässt einen Befehl, der in Schritten arbeitet (rm -r, cp -r, sleep), weiterlaufen, bis er fertig ist oder nachfragt.
        // Der Timer läuft dabei mit, sleep zählt an ihm (VIB-14).
        private static void Finish() { Until(() => { if (OS.Shell.Busy) Platform.Hardware.FireTimer(1); return !OS.Shell.Busy || OS.Shell.Asking; }); }

        private static void CheckTabCompletion(string home, string output)
        {
            Type("ca\t\n");
            Check(OS.Shell.History[OS.Shell.History.Count - 1] == "cat ", "Tab ergänzt ca zu cat mit Leerzeichen");

            Type("grou\t\t\n"); // "gr" träfe auch grep (VIB-24)
            Check(OS.Shell.History[OS.Shell.History.Count - 1] == "group" && Shown("groupadd") && Shown("groupdel") && Shown("groups"),
                "Zwei Tabs ergänzen zuerst den gemeinsamen Befehlsanfang und zeigen dann die Treffernamen");

            string folder = Path.Combine(home, "Neuer Ordner");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Bericht A.txt"), "Erster Bericht");
            File.WriteAllText(Path.Combine(folder, "Bericht B.txt"), "Zweiter Bericht");
            Type("cd Neu\t\n");
            Check(OS.Shell.History[OS.Shell.History.Count - 1] == "cd \"Neuer Ordner\""
                && Vfs.NameOf(OS.Shell.CurrentDirectory) == "Neuer Ordner", "Tab ergänzt und zitiert einen Ordner mit Leerzeichen");
            Type("cd ..\nclear\n");

            int lines = OS.Shell.Lines.Count;
            Type("cat \"Neuer Ordner/Be\t");
            Check(OS.Shell.Lines.Count == lines, "Der erste Tab ergänzt nur den gemeinsamen Anfang");
            string later = Path.Combine(folder, "Bericht C.txt");
            File.WriteAllText(later, "Später angelegt");
            Press(Key.Tab);
            Check(OS.Shell.Lines.Count == lines + 2 && Shown("Bericht A.txt") && Shown("Bericht B.txt") && !Shown("Bericht C.txt"),
                "Zwei Tabs zeigen die Treffer vom ersten Tab ohne erneutes Lesen des Ordners");
            Shot(output, "tab-vervollstaendigung");
            Type("A.txt\"\n");
            Check(Last().Text == "Erster Bericht", "Der gemeinsame Anfang bleibt als Teil eines zitierten Pfads editierbar");

            Type("cat \"Neuer Ordner\\bericht b\t\n");
            Check(OS.Shell.History[OS.Shell.History.Count - 1] == "cat \"Neuer Ordner\\Bericht B.txt\""
                && Last().Text == "Zweiter Bericht", "Tab ergänzt Dateinamen auch mit Rückwärtstrenner und kleiner Schreibweise");
            Type("cat unauffindbar/fo\t\n");
            Check(OS.Shell.History[OS.Shell.History.Count - 1] == "cat unauffindbar/fo", "Ein fehlender Ordner lässt die Eingabe unverändert");

            File.WriteAllText(Path.Combine(folder, "Wert$test.txt"), "Test für Dollarzeichen");
            Type("cat \"Neuer Ordner/Wert\t\n");
            Check(Shown("Test für Dollarzeichen"), "Ein vervollständigter Dateiname mit Dollarzeichen bleibt wörtlich");

            string reply = null;
            OS.Shell.Ask("Passwort: ", true, answer => reply = answer);
            lines = OS.Shell.Lines.Count;
            Type("ca\t\t");
            Check(OS.Shell.Lines.Count == lines && OS.Shell.Masked, "Tab gibt während einer Passwortabfrage keine Vorschläge aus");
            Press(Key.Enter);
            Check(reply == "ca", "Tab verändert die Passworteingabe nicht");

            Directory.Delete(folder, true);
            Type("clear\n");
        }

        private static void IpcChecks(string output)
        {
            int firstTestProcess = OS.Processes.All.Count;

            Ipc.Message received = null;
            Script receiver = Spawn(p => { received = p.Mailbox.Receive(); });
            Until(() => receiver.State == ProcessState.Blocked);
            Check(received == null && receiver.Mailbox.TryReceive() == null, "Receive blockiert leer, TryReceive kehrt sofort zurück");
            Check(Ipc.Mailbox.Send(0, receiver.Id, "Hallo") && receiver.State == ProcessState.Ready && received == null,
                "Asynchrones Send reiht sofort ein und weckt den wartenden Empfänger");
            Until(() => receiver.State == ProcessState.Terminated);
            Check(received.From == 0 && received.To == receiver.Id && received.Text == "Hallo" && received.Time != default,
                "Receive holt Inhalt, Absender, Empfänger und Zeitstempel ab");

            receiver = Spawn(p => { });
            OS.Processes.Block(receiver);
            for (int i = 0; i < Ipc.Mailbox.Capacity; i++) Ipc.Mailbox.Send(0, receiver.Id, "Alt " + i);
            Check(!Ipc.Mailbox.Send(0, receiver.Id, "Zuviel") && receiver.Mailbox.Messages.Count == Ipc.Mailbox.Capacity,
                "Asynchrones Send meldet eine volle Mailbox und überschreibt keine Nachricht");
            Script sender = Spawn(p => { p.Output = Ipc.Mailbox.SendSync(receiver.Id, "Synchron") ? "abgeholt" : "fehlgeschlagen"; });
            Until(() => sender.State == ProcessState.Blocked);
            Check(sender.Output == "" && receiver.Mailbox.Messages.Count == Ipc.Mailbox.Capacity,
                "SendSync blockiert, bevor es in eine volle Mailbox einreiht");
            Check(receiver.Mailbox.TryReceive().Text == "Alt 0", "Die älteste Nachricht kommt zuerst");
            Until(() => sender.State == ProcessState.Blocked);
            Check(sender.Output == "" && receiver.Mailbox.Messages.Count == Ipc.Mailbox.Capacity
                && receiver.Mailbox.Messages[Ipc.Mailbox.Capacity - 1].Text == "Synchron", "Freier Platz genügt noch nicht: Der Sender wartet auf Abholung");
            OS.Processes.Unblock(sender);
            Until(() => sender.State == ProcessState.Blocked);
            Check(sender.Output == "" && receiver.Mailbox.Messages.Count == Ipc.Mailbox.Capacity,
                "Manuelles Unblock bestätigt keine Nachricht und legt keine zweite Kopie an");
            bool fifo = true;
            for (int i = 1; i < Ipc.Mailbox.Capacity; i++) fifo &= receiver.Mailbox.TryReceive().Text == "Alt " + i;
            Check(fifo && sender.State == ProcessState.Blocked, "Andere Nachrichten wecken den synchronen Sender nicht");
            Check(receiver.Mailbox.TryReceive().Text == "Synchron" && sender.State == ProcessState.Ready,
                "Erst das Abholen genau dieser Nachricht weckt den Sender");
            Until(() => sender.State == ProcessState.Terminated);
            Check(sender.Output == "abgeholt" && receiver.Mailbox.TryReceive() == null, "SendSync bestätigt genau eine Zustellung");

            Script queued = Spawn(p => { p.Output = Ipc.Mailbox.SendSync(receiver.Id, "Wartet") ? "abgeholt" : "fehlgeschlagen"; });
            Until(() => queued.State == ProcessState.Blocked);
            for (int i = 1; i < Ipc.Mailbox.Capacity; i++) Ipc.Mailbox.Send(0, receiver.Id, "Alt " + i);
            Script waiting = Spawn(p => { p.Output = Ipc.Mailbox.SendSync(receiver.Id, "Wartet auf Platz") ? "abgeholt" : "fehlgeschlagen"; });
            Until(() => waiting.State == ProcessState.Blocked);
            OS.Processes.Kill(receiver.Id);
            Until(() => queued.State == ProcessState.Terminated && waiting.State == ProcessState.Terminated);
            Check(queued.Output == "fehlgeschlagen" && waiting.Output == "fehlgeschlagen",
                "Endet der Empfänger, erhalten Sender in beiden Wartephasen einen Fehler");

            desktop.Open(Icons.Terminal);
            Press(Key.Enter); // Leert die Eingabe aus der Messung des Neuzeichnens.
            OS.Shell.Clear();
            int asyncStart = OS.Processes.All.Count;
            Type("ipcdemo async\n");
            Check(OS.Processes.All.Count == asyncStart + 3, "ipcdemo startet alle drei Prozesse");
            Process logger = OS.Processes.All[asyncStart];
            Until(() => Shown("Ping: Antwort: Pong") && Shown("Ping hat gesendet.") && Shown("Pong hat empfangen."));
            Check(Shown("Läuft nach dem Einreihen sofort weiter.") && logger.Name == "logger",
                "Async-Demo zeigt Weiterlaufen und der Logger sammelt Nachrichten beider Prozesse");
            Type("msg send " + logger.Id + " Protokoll\nmailbox " + logger.Id + "\n");
            Check(Shown("Mailbox " + logger.Id + ": 1/8") && Last().Text.EndsWith("Shell: Protokoll"),
                "msg send reiht ein, mailbox zeigt Inhalt an, ohne ihn abzuholen");

            logger.OnSignal(Signal.Stop);
            Type("msg sendsync " + logger.Id + " Zweite Nachricht\n");
            Process shellSender = OS.Processes.All[OS.Processes.All.Count - 1];
            Until(() => shellSender.State == ProcessState.Blocked);
            Type("echo Terminal bleibt frei\n");
            Check(Last().Text == "Terminal bleibt frei" && shellSender.State == ProcessState.Blocked,
                "msg sendsync blockiert den Sendeprozess und lässt die Shell frei");
            logger.OnSignal(Signal.Cont);
            Until(() => shellSender.State == ProcessState.Terminated);
            Check(shellSender.Output == "Nachricht abgeholt." && Shown("Zweite Nachricht"), "Der Logger bestätigt die synchrone Nachricht durch Abholen");

            OS.Shell.Clear();
            Type("ipcdemo sync\n");
            Until(() => Shown("Ping: Antwort: Pong") && Shown("Ping hat gesendet.") && Shown("Pong hat empfangen."));
            Check(Shown("Asynchron abgewiesen, Mailbox voll.") && Shown("Vor dem Abholen ist Ping blockiert.")
                && Shown("Nach Abholung läuft der Sender weiter."), "Sync-Demo zeigt beide Reaktionen auf eine volle Mailbox");
            desktop.Resize(screen.Width, screen.Height);
            Shot(output, "ipc-sync");

            for (int i = OS.Processes.All.Count - 1; i >= firstTestProcess; i--) OS.Processes.Kill(OS.Processes.All[i].Id);
            OS.Tick();
        }

        private static void SchedulingChecks(string output)
        {
            ProcessManager manager = OS.Processes;
            int previousCount = manager.All.Count;
            bool[] stopped = new bool[previousCount];
            for (int i = 0; i < previousCount; i++)
            {
                stopped[i] = manager.All[i].Stopped;
                manager.All[i].Stopped = true;
            }

            OS.Shell.Execute("sched fcfs");
            Script first = Spawn(p => { p.Pause(); p.Pause(); });
            Script second = Spawn(p => { });
            OS.Tick();
            Check(first.Steps == 1 && second.Steps == 0 && second.WaitSteps == 1, "FCFS gibt dem zuerst angekommenen Prozess die CPU");
            manager.Block(second);
            OS.Tick();
            Check(second.WaitSteps == 1 && second.ResponseSteps == null, "Blockierte Zeit zählt nicht als Wartezeit");
            manager.Unblock(second);
            OS.Tick();
            OS.Tick();
            Check(first.TurnaroundSteps == 3 && first.ResponseSteps == 0 && second.TurnaroundSteps == 4
                && second.ResponseSteps == 3 && second.WaitSteps == 2, "FCFS und die drei Zeitwerte stimmen auch nach dem Aufwecken");

            OS.Shell.Execute("sched sjf");
            Process app = manager.Start(new AppProcess("Fenster"));
            Script longer = Spawn(p => { p.Pause(); });
            longer.EstimatedSteps = 4;
            Script shorter = Spawn(p => { p.Pause(); });
            shorter.EstimatedSteps = 2;
            OS.Tick();
            Check(shorter.Steps == 1 && longer.Steps == 0 && app.Steps == 0, "SJF nimmt den kürzeren Auftrag vor dem früheren und dem Fenster");
            Script newcomer = Spawn(p => { });
            newcomer.EstimatedSteps = 1;
            OS.Tick();
            Check(shorter.State == ProcessState.Terminated && newcomer.Steps == 0, "SJF verdrängt einen laufenden Auftrag nicht");
            OS.Tick();
            Check(newcomer.State == ProcessState.Terminated && longer.Steps == 0, "SJF wählt unter den übrigen wieder den kürzesten Auftrag");
            manager.Kill(app.Id);
            manager.Kill(longer.Id);

            OS.Shell.Execute("quantum 2");
            OS.Shell.Execute("sched rr");
            Check(Last().Text == "Strategie: Round Robin, RR-Quantum: 2 Schritte", "Round Robin übernimmt das zuvor gesetzte Quantum");
            OS.Shell.Execute("quantum 0");
            Check(Last().Style == LineStyle.Error && manager.Quantum == 2, "Ein ungültiges Quantum verändert die Einstellung nicht");
            Process a = manager.Start(new CounterProcess());
            Process b = manager.Start(new CounterProcess());
            OS.Tick();
            OS.Tick();
            Check(a.Steps == 2 && b.Steps == 0, "Round Robin behält den Prozess bis zum Ende des Quantums");
            OS.Tick();
            Check(b.Steps == 1 && a.Steps == 2, "Nach der Zeitscheibe ist der nächste Prozess dran");

            OS.Shell.Execute("sched prio");
            OS.Shell.Execute("nice " + b.Id + " " + int.MaxValue);
            OS.Shell.Execute("nice " + a.Id + " " + int.MinValue);
            OS.Tick();
            Check(b.Steps == 2 && b.Priority == int.MaxValue, "Prioritätsscheduling bevorzugt die größere Prioritätszahl");
            Script lowest = Spawn(p => { });
            lowest.Priority = int.MinValue;
            for (int i = 0; i <= PriorityScheduler.AgeLimit + 1; i++) OS.Tick();
            Check(lowest.State == ProcessState.Terminated && lowest.WaitSteps <= PriorityScheduler.AgeLimit + 1,
                "Auch bei maximalem Prioritätsunterschied bekommt ein wartender Prozess die CPU");

            OS.Shell.Clear();
            OS.Shell.Execute("schedstat");
            Check(Shown("WARTEN") && Shown("DURCHLAUF") && Shown("ANTWORT") && Shown("Durchschnitt"),
                "schedstat zeigt die Zeiten und ihre Durchschnittswerte");
            IScheduler active = manager.Scheduler;
            int processCount = manager.All.Count;
            OS.Shell.Clear();
            OS.Shell.Execute("schedtest");
            Check(Shown(SchedulingColumns.Row("FCFS", "6,0", "10,6", "6,0"))
                && Shown(SchedulingColumns.Row("SJF", "2,6", "7,3", "2,6"))
                && Shown(SchedulingColumns.Row("Round Robin", "4,6", "9,3", "2,0"))
                && Shown(SchedulingColumns.Row("Prioritäten", "3,6", "8,3", "3,0")),
                "schedtest berechnet die erwarteten Durchschnittswerte für die feste Last");
            Check(manager.Scheduler == active && manager.All.Count == processCount, "Der Vergleich ändert keine laufenden Prozesse und keine Strategie");
            Shot(output, "scheduling");

            for (int i = manager.All.Count - 1; i >= previousCount; i--) manager.Kill(manager.All[i].Id);
            for (int i = 0; i < previousCount; i++) manager.All[i].Stopped = stopped[i];
            OS.Shell.Execute("quantum 1");
            OS.Shell.Execute("sched rr");
            OS.Tick();
        }

        private static void Check(bool ok, string what)
        {
            if (!ok) throw new Exception("Prüfung fehlgeschlagen: " + what);
            checks++;
        }

        private static bool Throws(Action action)
        {
            try { action(); } catch (MemoryAccessException) { return true; }
            return false;
        }

        // Senden und Empfangen über COM1 (VIB-10)
        private static void CheckSerial()
        {
            SerialDriver serial = (SerialDriver)OS.Drivers.Find("com1");
            OS.Shell.Clear();
            Platform.Hardware.HostSends("Hal");
            OS.Tick();
            Check(serial.Messages.Count == 0, "Eine halbe Nachricht bleibt im Empfangspuffer");
            Platform.Hardware.HostSends("lo Gast\r\nGrüße\n");
            OS.Tick();
            Check(serial.Messages.Count == 2, "Zwei Zeilen sind zwei Nachrichten, CR LF zählt einmal");
            Type("receive\n");
            Check(Shown("Hallo Gast") && Last().Text == "Grüße" && serial.Messages.Count == 0, "receive zeigt Nachrichten mit Umlauten und leert die Liste");
            Type("receive\n");
            Check(Last().Text == "Keine neuen Nachrichten.", "receive ohne Nachrichten");
            Platform.Hardware.HostSends("ping*10\nping*11\n5 * 3\n");
            OS.Tick();
            Check(serial.Messages.Count == 2 && serial.Messages[0] == "ping" && serial.Messages[1] == "5 * 3" && serial.Dropped == 1,
                "Die Prüfsumme wird geprüft und entfernt, eine falsche verwirft die Nachricht");
            Type("receive\n");
            Check(Last().Text.EndsWith("zu viele): 1") && serial.Dropped == 0, "receive nennt verworfene Nachrichten");

            Platform.Hardware.HostSends(new string('x', 1024) + "\n" + new string('y', 1500) + "\nkurz\n");
            OS.Tick();
            Check(Platform.Hardware.SerialIn.Count > 0, "Ein Durchlauf liest nur begrenzt viele Bytes");
            for (int i = 0; i < 20; i++) OS.Tick();
            Check(serial.Messages.Count == 2 && serial.Messages[0].Length == 1024 && serial.Messages[1] == "kurz" && serial.Dropped == 1,
                "1024 Bytes passen, eine längere Nachricht fällt ganz weg, die nächste kommt an");
            for (int i = 0; i < 40; i++) Platform.Hardware.HostSends("n" + i + "\n");
            for (int i = 0; i < 5; i++) OS.Tick();
            Check(serial.Messages.Count == 32 && serial.Messages[31] == "n39" && serial.Dropped == 11, "Es bleiben höchstens 32 ungelesene Nachrichten, die neuesten");
            Type("receive\n");

            Platform.Hardware.HostSends("vorher\n");
            OS.Tick();
            Type("chat | wc\n");
            OS.Tick();
            Check(!OS.Shell.Asking && serial.Listener == null && serial.Messages.Count == 1, "chat geht nicht in einer Pipe und verliert dabei keine Nachricht");
            Platform.Hardware.SerialOut = "";
            Type("chat\n");
            OS.Tick();
            Check(OS.Shell.Asking && Last().Text == "Gegenstelle: vorher", "chat zeigt zuerst, was schon wartet");
            Type("Grü");
            Platform.Hardware.HostSends("Hallo\n");
            OS.Tick();
            Check(Last().Text == "Gegenstelle: Hallo", "chat zeigt Nachrichten auch beim Tippen");
            Type("ße\n\n");
            Check(Platform.Hardware.SerialOut.StartsWith("GrÃ¼Ã\u009Fe*") && Platform.Hardware.SerialOut.Split('\n').Length == 2 && OS.Shell.Asking,
                "chat sendet die Zeile in UTF-8, leere Zeilen nicht, und fragt weiter");
            Type("exit\n");
            Check(!OS.Shell.Asking && Last().Text == "Chat beendet." && Platform.Hardware.SerialOut.Split('\n').Length == 2, "exit beendet den Chat und wird nicht gesendet");
            Platform.Hardware.HostSends("danach\n");
            OS.Tick();
            Check(serial.Messages.Count == 1 && serial.Listener == null, "Nach dem Chat sammelt der Treiber wieder für receive");
            serial.Stop();
            Type("receive\n");
            Check(Last().Style == LineStyle.Error, "receive meldet einen gestoppten Treiber");
            Type("chat\n");
            Check(Last().Style == LineStyle.Error && !OS.Shell.Asking, "chat startet nicht ohne Treiber");
            serial.Start();
            serial.Messages.Clear();
        }

        private static ShellLine Last() { return OS.Shell.Lines[OS.Shell.Lines.Count - 1]; }

        /// <summary>
        /// Steht im Ordner ein Eintrag mit genau diesem Namen? Anders als File.Exists und Directory.Exists gilt die Antwort
        /// auch auf einem Wirt, der Groß- und Kleinschreibung nicht unterscheidet (Mac, Windows): Dort fände "NOTIZEN" den Ordner "notizen".
        /// </summary>
        private static bool Listed(string folder, string name)
        {
            foreach (string entry in Directory.GetFileSystemEntries(folder))
                if (Path.GetFileName(entry) == name) return true;
            return false;
        }

        // Steht der Text irgendwo im Terminal oder im Verlauf der Shell?
        private static bool Shown(string text)
        {
            foreach (ShellLine line in OS.Shell.Lines)
                if (line.Text.Contains(text)) return true;
            return OS.Shell.History.Contains(text);
        }

        // Die letzten drei Hex-Stellen eines Hashs, also seine unteren 12 Bit.
        private static string Tail(string hash) { return hash.Substring(hash.Length - 3); }

        // Tippt Text wie auf der Tastatur: \n ist die Eingabetaste, \t der Tabulator.
        private static void Type(string text)
        {
            foreach (char c in text)
                desktop.OnKey(c == '\n' ? Key.Enter : c == '\t' ? Key.Tab : Key.None, c);
        }

        private static void Press(Key key) { desktop.OnKey(key, '\0'); }

        private static void ClickAt(int[] point)
        {
            if (point == null) throw new Exception("Prüfung fehlgeschlagen: Klickfläche nicht gefunden");
            Click(point[0], point[1]);
            OS.Changed = true;
            Draw(); // neu zeichnen, damit die Klickflächen zum neuen Stand passen
        }

        // Was Kernel.cs tut, wenn der Canvas eine neue Größe hat.
        private static void ScreenChanged()
        {
            if (screen.Width == Platform.Hardware.ScreenWidth && screen.Height == Platform.Hardware.ScreenHeight) return;
            screen = new Surface(Platform.Hardware.ScreenWidth, Platform.Hardware.ScreenHeight);
            desktop.Resize(screen.Width, screen.Height);
            Draw();
        }

        // Der erste Eintrag, den die Liste von Dateien gerade zeigt, oder -1.
        private static int FirstRow(FilesWindow files)
        {
            for (int i = 0; i < files.Count; i++)
                if (files.CenterOf(FilesWindow.Item + i) != null) return i;
            return -1;
        }

        // Mitte eines Dock-Symbols bei Entwurfsgröße.
        private static int DockIconX(int icon)
        {
            int dock = Icons.Count * T.Size.DockIcon + (Icons.Count - 1) * T.Space.M + 2 * T.Space.S;
            return (T.Size.ScreenWidth - dock) / 2 + T.Space.S + icon * (T.Size.DockIcon + T.Space.M) + T.Size.DockIcon / 2;
        }

        // Fasst die Menüleiste zu einer Zahl zusammen.
        private static long MenuBar()
        {
            long sum = 17;
            for (int i = 0; i < T.Size.MenuBar * screen.Width; i++) sum = sum * 31 + screen.Pixels[i];
            return sum;
        }

        // Zählt die Bildpunkte in der Farbe der Einfügemarke, x ist der am weitesten links (in Punkten), sonst -1.
        // Auf dem Anmeldebildschirm hat außerhalb der Nutzerwahl nur sie genau diese Farbe.
        private static int Caret(out int x)
        {
            int count = 0, left = int.MaxValue;
            for (int i = 0; i < screen.Pixels.Length; i++)
            {
                if (((uint)screen.Pixels[i] & 0xFFFFFF) != (T.Color.Accent & 0xFFFFFF)) continue;
                count++;
                if (i % screen.PixelWidth < left) left = i % screen.PixelWidth;
            }
            x = count > 0 ? left / screen.Scale : -1;
            return count;
        }

        // Stellt die Uhr weiter, bis jede Animation fertig ist, und zeichnet neu.
        private static void Settle()
        {
            animTime += 1000;
            Draw();
        }

        // Mitte eines Fensterknopfs, waagerecht.
        private static int ControlX(Window w, int button)
        {
            return w.X + T.Space.M + button * (T.Size.Control + T.Size.ControlGap) + T.Size.Control / 2;
        }

        private static void Click(int x, int y)
        {
            desktop.OnMouse(x, y, true);
            desktop.OnMouse(x, y, false);
        }

        // Zeigt eine Datei des gezeigten Ordners in der Vorschau (Leertaste), auch aus einer offenen Vorschau heraus.
        private static void ShowFile(FilesWindow files, string name)
        {
            if (files.OpenFile != null) files.OnKey(Key.Backspace, '\0');
            Picture(files);
            ClickAt(files.CenterOf(FilesWindow.Item + files.IndexOf(name)));
            files.OnKey(Key.None, ' '); // Leertaste: Vorschau
            Picture(files);
        }

        // Zeichnet neu und fasst einen Ausschnitt des Bildschirms (links, oben, rechts, unten) zu einer Zahl zusammen.
        // Der Mauszeiger liegt dabei abseits, sonst unterschieden sich zwei Bilder schon durch ihn.
        private static long Region(int[] r)
        {
            desktop.OnMouse(2, 300, false);
            animTime += 1000;
            OS.Changed = true;
            Draw();
            long sum = 17;
            for (int y = r[1]; y < r[3]; y++)
                for (int x = r[0]; x < r[2]; x++) sum = sum * 31 + screen.Pixels[y * screen.Width + x];
            return sum;
        }

        // Zeichnet neu und fasst den Inhalt eines Fensters zu einer Zahl zusammen, um zwei Bilder zu vergleichen.
        /// <summary>Wie viel im Ausschnitt des zuletzt gezeichneten Bildes steht: Bildpunkte, die nicht die Farbe seiner linken oberen Ecke haben.</summary>
        private static int Ink(int[] r)
        {
            int ink = 0;
            for (int y = r[1]; y < r[3]; y++)
                for (int x = r[0]; x < r[2]; x++)
                    if (screen.Pixels[y * screen.Width + x] != screen.Pixels[r[1] * screen.Width + r[0]]) ink++;
            return ink;
        }
        private static long Picture(Window w)
        {
            animTime += 1000;
            OS.Changed = true;
            Draw();
            long sum = 17;
            for (int y = w.Y + T.Size.TitleBar; y < w.Y + w.Height; y++)
                for (int x = w.X; x < w.X + w.Width; x++) sum = sum * 31 + screen.Pixels[y * screen.Width + x];
            return sum;
        }

        private static void Shot(string dir, string name)
        {
            animTime += 1000;
            OS.Changed = true;
            Draw();
            SavePng(screen, Path.Combine(dir, name + ".png"));
        }

        // Das Designsheet als Bild: alle Tokens, gezeichnet mit der Zeichenfläche von VibanOS selbst.
        private static void DesignSheet(string dir)
        {
            const int perRow = 6, cellW = 196, cellH = 50, swatch = 36;
            FieldInfo[] colors = typeof(T.Color).GetFields();
            int colorRows = (colors.Length + perRow - 1) / perRow;
            // Bei mehr als sieben Farbreihen wächst das Blatt, damit die Bausteine sichtbar bleiben.
            Surface s = new Surface(T.Size.ScreenWidth, T.Size.ScreenHeight + Math.Max(0, colorRows - 7) * cellH);
            int left = T.Space.XXL + T.Space.L, y = T.Space.XXL;
            s.FillRect(0, 0, s.Width, s.Height, T.Color.Window);
            Icons.Draw(s, Icons.About, left, y, T.Size.DockIcon);
            s.DrawText(Fonts.Display, OS.Name + " Designsheet", left + T.Size.DockIcon + T.Space.L, y, T.Color.TextPrimary);
            s.DrawText(Fonts.Body, "Alle Werte stammen aus VibanOS/Design/Tokens.cs. Erklärung in docs/design/designsheet.md.",
                left + T.Size.DockIcon + T.Space.L, y + Fonts.Display.LineHeight, T.Color.TextSecondary);
            y += T.Size.DockIcon + T.Space.XL;

            y = Heading(s, "FARBEN", left, y);
            for (int i = 0; i < colors.Length; i++)
            {
                uint value = (uint)colors[i].GetValue(null);
                int x = left + i % perRow * cellW, cy = y + i / perRow * cellH;
                // Heller Grund unter der Farbe, damit man durchscheinende Farben erkennt
                s.FillRoundRect(x, cy, swatch, swatch, T.Radius.S, T.Color.TextSecondary);
                s.FillRoundRect(x, cy, swatch, swatch, T.Radius.S, value);
                s.StrokeRoundRect(x, cy, swatch, swatch, T.Radius.S, T.Color.Border);
                s.DrawText(Fonts.Strong, colors[i].Name, x + swatch + T.Space.S, cy + 2, T.Color.TextPrimary);
                s.DrawText(Fonts.Caption, "#" + value.ToString("X8"), x + swatch + T.Space.S, cy + 2 + Fonts.Strong.LineHeight, T.Color.TextSecondary);
            }
            y += colorRows * cellH + T.Space.L;

            int column = left;
            int ty = Heading(s, "SCHRIFT", column, y);
            ty = Sample(s, Fonts.Display, "Display", "Inter Display SemiBold 26", column, ty);
            ty = Sample(s, Fonts.Strong, "Strong", "Inter SemiBold 13", column, ty);
            ty = Sample(s, Fonts.Body, "Body", "Inter Regular 13", column, ty);
            ty = Sample(s, Fonts.Caption, "CAPTION", "Inter Medium 11, Großbuchstaben", column, ty);
            Sample(s, Fonts.Mono, "Mono", "JetBrains Mono Regular 13", column, ty);

            column = left + 2 * cellW;
            ty = Heading(s, "ABSTÄNDE", column, y);
            foreach (FieldInfo f in typeof(T.Space).GetFields())
            {
                int v = (int)f.GetValue(null);
                s.FillRoundRect(column, ty + 3, v, T.Space.M, T.Radius.XS, T.Color.Accent);
                s.DrawText(Fonts.Body, f.Name + "  " + v + " px", column + T.Space.XXL + T.Space.M, ty, T.Color.TextPrimary);
                ty += Fonts.Body.LineHeight + T.Space.S;
            }

            column = left + 3 * cellW + T.Space.XXL;
            ty = Heading(s, "RADIEN", column, y);
            int rx = column;
            foreach (FieldInfo f in typeof(T.Radius).GetFields())
            {
                int v = (int)f.GetValue(null);
                s.FillRoundRect(rx, ty, 64, 64, v, T.Color.Raised);
                s.StrokeRoundRect(rx, ty, 64, 64, v, T.Color.Border);
                s.DrawTextCentered(Fonts.Strong, f.Name, rx + 32, ty + 64 + T.Space.S, T.Color.TextPrimary);
                s.DrawTextCentered(Fonts.Caption, v + " px", rx + 32, ty + 64 + T.Space.S + Fonts.Strong.LineHeight, T.Color.TextSecondary);
                rx += 64 + T.Space.XL;
            }

            ty = Heading(s, "BAUSTEINE", column, y + 64 + 4 * T.Space.XL);
            int cx = column;
            uint[] controls = { T.Color.Close, T.Color.Minimize, T.Color.Zoom };
            foreach (uint c in controls)
            {
                s.FillCircle(cx + T.Size.Control / 2, ty + T.Size.Field / 2, T.Size.Control, c);
                cx += T.Size.Control + T.Size.ControlGap;
            }
            cx += T.Space.L;
            s.FillRoundRect(cx, ty, 200, T.Size.Field, T.Size.Field / 2, T.Color.Sunken);
            s.StrokeRoundRect(cx, ty, 200, T.Size.Field, T.Size.Field / 2, T.Color.Border);
            s.DrawText(Fonts.Body, "Eingabefeld", cx + T.Space.M, ty + (T.Size.Field - Fonts.Body.LineHeight) / 2, T.Color.TextSecondary);
            cx += 200 + T.Space.L;
            s.FillRoundRect(cx, ty, 110, T.Size.Field, T.Radius.S, T.Color.Accent);
            s.DrawTextCentered(Fonts.Strong, "Knopf", cx + 55, ty + (T.Size.Field - Fonts.Strong.LineHeight) / 2, T.Color.TextOnAccent);
            SavePng(s, Path.Combine(dir, "designsheet.png"));
        }

        private static void SessionLockChecks(string output)
        {
            User user = OS.Users.Current;
            string oldDirectory = OS.Shell.CurrentDirectory;
            string file = Vfs.Combine(user.HomeDirectory, Settings.FileName);
            string savedSettings = File.ReadAllText(file);
            desktop.Open(Icons.Settings);
            Settle();
            SettingsWindow settings = (SettingsWindow)desktop.Active;
            ClickAt(settings.CenterOf(1)); // Erscheinungsbild
            ClickAt(settings.CenterOf(SettingsWindow.PickSaver + 1));
            Check(Settings.SaverMinutes == 1 && File.ReadAllText(file).Contains("bildschirmschoner=1"),
                "Die Einstellung ist nach einem Klick im eigenen Home-Ordner gespeichert");
            Shot(output, "bildschirmschoner-einstellungen");

            Settings.GermanKeyboard = false;
            Settings.ApplyKeyboard();
            desktop.Open(Icons.Terminal);
            Settle();
            Window terminal = desktop.Active;
            terminal.X = T.Space.XXL;
            terminal.Y = T.Size.MenuBar + T.Space.XL;
            OS.Shell.CurrentDirectory = user.HomeDirectory;
            Type("clear\necho sichtbare Sitzung\necho bleibt");
            Draw();
            int x = terminal.X + T.Space.L, y = terminal.Y + T.Size.TitleBar + T.Space.L;
            int sample = y * screen.Width + x;
            int terminalPixel = screen.Pixels[sample];
            int history = OS.Shell.History.Count;

            Press(Key.F8);
            Shot(output, "sperrbildschirm");
            Check(desktop.SessionLocked && OS.Users.Current == user && Platform.Hardware.GermanKeyboard,
                "F8 sperrt die laufende Sitzung und schaltet die Tastatur für das Passwort auf Deutsch");
            Surface background = new Surface(screen.Width, screen.Height);
            Wallpaper.Render(background);
            background.FillRect(0, 0, background.Width, background.Height, T.Color.Scrim);
            Check(screen.Pixels[sample] == background.Pixels[sample] && screen.Pixels[sample] != terminalPixel,
                "Wo vorher ein Fenster sichtbar war, zeigt die Sperre nur den abgedunkelten Hintergrund");
            Click(ControlX(terminal, Window.CloseButton), terminal.Y + T.Size.TitleBar / 2);
            Type("\ttopsecret\n");
            Check(desktop.SessionLocked && desktop.Active == terminal && OS.Shell.History.Count == history,
                "Klicks und Tasten erreichen weder Fenster noch Shell, Tab wechselt den Nutzer nicht");
            Type("falsch\n");
            Type("geheim\n");
            Check(!desktop.SessionLocked && !Platform.Hardware.GermanKeyboard,
                "Zwei falsche Versuche erlauben anschließend noch das richtige Passwort und stellen die Belegung zurück");
            Type("\n");
            Check(Last().Text == "bleibt" && Shown("sichtbare Sitzung") && desktop.Active == terminal &&
                terminal.X == T.Space.XXL && OS.Shell.CurrentDirectory == user.HomeDirectory && OS.Users.Current == user,
                "Fenster, Position, Inhalt, Eingabe und Arbeitsordner bleiben erhalten");

            Click(T.Space.L + T.Space.XS, T.Size.MenuBar / 2);
            Shot(output, "sperrmenue");
            Click(T.Space.L + T.Space.XL, T.Size.MenuBar + T.Space.XS + T.Size.Field / 2);
            Check(desktop.SessionLocked, "Das V-Menü sperrt die Sitzung");
            Type("falsch\nfalsch\nfalsch\ngeheim\n");
            Check(desktop.SessionLocked, "Nach drei Fehlversuchen bleibt selbst das richtige Passwort fünf Sekunden gesperrt");
            System.Threading.Thread.Sleep(5200);
            Draw();
            Type("geheim\n");
            Check(!desktop.SessionLocked && desktop.Active == terminal, "Nach Ende der Sperrfrist lässt sich die Sitzung entsperren");

            // Vorschau und Kernel verwenden denselben Inaktivitätstimer. Hier läuft nur die Testuhr weiter.
            desktop.OnMouse(x, y, false);
            animTime += 59000;
            Draw();
            Check(!desktop.SessionLocked, "Vor Ablauf einer Minute bleibt der Bildschirm frei");
            desktop.OnMouse(x + 1, y, false);
            animTime += 59000;
            Draw();
            Check(!desktop.SessionLocked, "Eine Mausbewegung startet die Wartezeit neu");
            animTime += 1001;
            Draw();
            Check(desktop.SessionLocked && screen.Pixels[sample] == unchecked((int)T.Color.Shadow),
                "Nach einer Minute ohne Eingabe schaltet der Bildschirmschoner schwarz und sperrt die Sitzung");
            Type("x");
            Settle();
            Check(desktop.SessionLocked && screen.Pixels[sample] == background.Pixels[sample],
                "Eine Taste weckt nur den Sperrbildschirm");
            Type("geheim\n");
            Check(!desktop.SessionLocked && desktop.Active == terminal, "Das richtige Passwort entsperrt nach der Inaktivität");

            Settings.SaverMinutes = Settings.DefaultSaverMinutes;
            Settings.Load(user);
            Check(Settings.SaverMinutes == 1, "Erneutes Laden übernimmt die gespeicherte Wartezeit");
            File.WriteAllText(file, savedSettings + "bildschirmschoner=-1\n");
            Settings.Load(user);
            Check(Settings.SaverMinutes == Settings.DefaultSaverMinutes, "Ungültige Wartezeiten fallen auf die Voreinstellung zurück");
            File.WriteAllText(file, savedSettings);
            Settings.Load(user);
            OS.Shell.CurrentDirectory = oldDirectory;
        }

        // Lässt die Zeit laufen wie im Kernel: alle 10 ms ein Timer-Interrupt und ein Durchlauf des Schedulers, alle 50 ms ein
        // Bild. Die Uhr des Timers rückt dabei mit, damit die Prozesse am Timer warten können (VIB-14).
        private static void Play(int ms)
        {
            long due = BootClock + (OS.Interrupts.TimerTicks + 1) * InterruptManager.TimerPeriodMs;
            if (timerClock < due) timerClock = due;
            for (int t = 0; t < ms; t += 10)
            {
                animTime += 10;
                timerClock += InterruptManager.TimerPeriodMs;
                Platform.Hardware.FireTimer(1);
                OS.Tick();
                if (t % 50 == 40) desktop.Frame(screen);
            }
        }

        private static void ClickTarget(Window w, string name)
        {
            int x, y;
            if (!w.Target(name, out x, out y)) throw new Exception("Prüfung fehlgeschlagen: Ziel " + name + " nicht gefunden");
            Click(x, y);
        }

        private static int Seated(DiningTable table)
        {
            int n = 0;
            for (int i = 0; i < DiningTable.Seats; i++)
                if (table.Alive(i)) n++;
            return n;
        }

        // Die speisenden Philosophen (VIB-41): Die App setzt fünf Prozesse an den Tisch, ein erzwungener Deadlock wird
        // erkannt und aufgelöst, mit Banker entsteht keiner.
        private static void PhilosopherChecks(string output)
        {
            Settings.SaverMinutes = 0; // die Tests lassen viel Zeit ohne Eingabe vergehen
            OS.Locks.Banker = false;
            OS.Shell.Clear();
            int before = OS.Processes.All.Count;
            desktop.Open(Icons.Philosophers);
            PhilosophersWindow win = (PhilosophersWindow)desktop.Active;
            DiningTable table = win.Table;
            Check(OS.Processes.All.Count == before + DiningTable.Seats + 1 && OS.Locks.Find("gabel5") != null && Seated(table) == DiningTable.Seats,
                "Die App Philosophen setzt fünf Prozesse an den Tisch, die Gabeln sind Betriebsmittel");
            Play(8000);
            Check(table.Meals >= DiningTable.Seats && win.Cycle.Count == 0, "Die Philosophen essen abwechselnd, von allein bleibt der Tisch ohne Deadlock");
            bool everyone = true;
            for (int i = 0; i < DiningTable.Seats; i++) everyone &= table.Seated[i].Meals > 0;
            Check(everyone, "Jeder Philosoph kommt zum Essen");
            Shot(output, "philosophen");
            Check(win.ExplanationLines <= 2, "Die Erklärung unter dem Tisch passt in zwei Zeilen (philosophen)");

            ClickTarget(win, PhilosophersWindow.DeadlockButton);
            Play(3000);
            Check(win.Cycle.Count == DiningTable.Seats && table.HoldingLeftOnly() == DiningTable.Seats,
                "Deadlock erzwingen: Jeder hält seine linke Gabel und wartet auf die rechte, die Erkennung findet den Zyklus über alle fünf");
            OS.Shell.Execute("deadlock check");
            Check(Shown("Deadlock zwischen 5 Prozessen:"), "deadlock check im Terminal findet denselben Deadlock");
            Shot(output, "philosophen-deadlock");
            Check(win.ExplanationLines <= 2, "Die Erklärung unter dem Tisch passt in zwei Zeilen (philosophen-deadlock)");

            int meals = table.Meals;
            ClickTarget(win, PhilosophersWindow.ResolveButton);
            Play(4000);
            Check(win.Cycle.Count == 0 && Seated(table) == DiningTable.Seats - 1 && table.Meals > meals,
                "Auflösen beendet einen Philosophen, seine Gabeln werden frei, die anderen essen weiter");

            ClickTarget(win, PhilosophersWindow.BankerToggle);
            Check(OS.Locks.Banker, "Der Schalter in der App schaltet den Banker-Algorithmus ein");
            ClickTarget(win, PhilosophersWindow.DeadlockButton);
            Check(Seated(table) == DiningTable.Seats, "Deadlock erzwingen setzt den beendeten Philosophen wieder an den Tisch");
            bool refused = false, deadlocked = false;
            meals = table.Meals;
            for (int i = 0; i < 400; i++)
            {
                Play(10);
                if (win.Cycle.Count > 0) deadlocked = true;
                for (int seat = 0; seat < DiningTable.Seats && !refused; seat++)
                    if (table.RefusedFork(seat) >= 0)
                    {
                        refused = true;
                        Shot(output, "philosophen-banker");
            Check(win.ExplanationLines <= 2, "Die Erklärung unter dem Tisch passt in zwei Zeilen (philosophen-banker)");
                    }
            }
            Check(!deadlocked && refused && table.Meals > meals,
                "Mit Banker entsteht kein Deadlock: Einer bekommt seine linke Gabel nicht, obwohl sie frei ist, und alle essen weiter");
            ClickTarget(win, PhilosophersWindow.BankerToggle);
            Check(!OS.Locks.Banker, "Ein zweiter Klick schaltet den Banker-Algorithmus aus");

            int pids = OS.Processes.All.Count;
            Click(ControlX(win, Window.CloseButton), win.Y + T.Size.TitleBar / 2);
            Settle();
            Check(OS.Processes.All.Count == pids - DiningTable.Seats - 1 && Seated(table) == 0, "Geht die App zu, enden auch die Philosophen");
        }

        // Das Spiel Schlange (VIB-35): Fenster und Prozess, Regeln, Pause, Bestenliste je Nutzer auf der Platte.
        private static void SnakeChecks(string output)
        {
            Settings.SaverMinutes = 0;
            User user = OS.Users.Current;
            string file = Vfs.Combine(user.HomeDirectory, HighScores.FileName);
            desktop.Open(Icons.Snake);
            SnakeWindow win = (SnakeWindow)desktop.Active;
            SnakeGame game = win.Game;
            OS.Shell.Execute("ps");
            Check(win.Process == game && OS.Processes.Get(game.Id) == game && Shown("schlange"), "Schlange ist der Prozess ihres Fensters, ps zeigt sie");
            Play(500);
            Check(game.Phase == GameState.Ready && game.State == ProcessState.Blocked, "Vor dem Start blockiert sich der Prozess und kostet keine CPU");
            Shot(output, "schlange-start");

            // Ein Zug nach der Uhr, auch neben anderen Prozessen gleich schnell.
            int head = game.Body[0];
            game.Page = 0;
            Press(Key.Right);
            Play(1000);
            int alone = game.Body[0] - head;
            Check(alone >= 5 && alone <= 7, "Die Schlange zieht nach der Uhr, rund sechs Felder in der ersten Sekunde");
            Press(Key.Escape);
            Play(500);
            Check(game.Phase == GameState.Paused && game.State == ProcessState.Blocked && game.Body[0] - head == alone, "Escape macht Pause");
            List<Process> load = new List<Process>();
            for (int i = 0; i < 6; i++) load.Add(OS.Processes.Start(new CounterProcess()));
            head = game.Body[0];
            Type(" ");
            Play(1000);
            Check(Math.Abs(game.Body[0] - head - alone) <= 1 && load[0].Steps > 5, "Neben sechs anderen Prozessen läuft sie gleich schnell, und die laufen weiter");
            foreach (Process p in load) OS.Processes.Kill(p.Id);

            // Fokus weg: Pause.
            desktop.Open(Icons.Terminal);
            Play(100);
            Check(game.Phase == GameState.Paused, "Liegt ein anderes Fenster vorn, macht das Spiel Pause");
            desktop.Open(Icons.Snake);
            Play(100);
            Type(" ");
            Check(game.Phase == GameState.Running, "Die Leertaste setzt das Spiel fort");
            Press(Key.F8);
            Play(100);
            Check(desktop.SessionLocked && game.Phase == GameState.Paused, "Beim Sperren macht das Spiel Pause");
            Type("geheim\n");
            Settle();
            Check(!desktop.SessionLocked && desktop.Active == win, "Nach dem Entsperren liegt das Spiel noch vorn");

            // Regeln, Zug für Zug ohne Uhr.
            game.Reset();
            game.Page = game.Body[0] + 1;
            game.Move();
            Check(game.Body.Count == SnakeGame.StartLength + 1 && game.Points == SnakeGame.PagePoints && game.Page >= 0 && !game.Body.Contains(game.Page),
                "Eine Seite bringt Punkte und ein Feld Länge, die nächste liegt frei");
            game.Turn(SnakeGame.Left);
            game.Page = 0;
            game.Move();
            Check(game.Direction == SnakeGame.Right, "Umkehren geht nicht");
            for (int i = 0; i < 4; i++)
            {
                game.Page = game.Body[0] + 1;
                game.Move();
            }
            Check(game.Pages == SnakeGame.PagesPerFree && game.Free >= 0 && game.FreeLeft == SnakeGame.FreeMoves, "Nach fünf Seiten erscheint ein free");
            game.Page = 0;
            game.Free = game.Body[0] + 1;
            int length = game.Body.Count;
            game.Move();
            Check(game.Body.Count == length - SnakeGame.FreeLength && game.Free < 0 && game.Points == 5 * SnakeGame.PagePoints + SnakeGame.FreePoints,
                "Das free bringt Punkte und verkürzt die Schlange");
            game.Free = 1;
            game.FreeLeft = 2;
            game.Turn(SnakeGame.Down);
            game.Move();
            Check(game.Free == 1, "Ein free bleibt seine Züge lang liegen");
            game.Move();
            Check(game.Free < 0, "Danach verschwindet es");

            // Dem eigenen Schwanzende darf sie folgen, in den Körper nicht.
            int[] circle = { SnakeGame.Down, SnakeGame.Left, SnakeGame.Up, SnakeGame.Right };
            game.Reset();
            game.Page = 0;
            for (int i = 0; i < 8; i++) { game.Turn(circle[i % 4]); game.Move(); }
            Check(game.Phase == GameState.Running && game.Body.Count == SnakeGame.StartLength, "Mit Länge vier kann sie im Kreis ihrem Schwanzende folgen");
            game.Reset();
            game.Page = game.Body[0] + 1;
            game.Move();
            game.Page = 0;
            for (int i = 0; i < 3; i++) { game.Turn(circle[i]); game.Move(); }
            Check(game.Phase == GameState.Over && game.Reason.StartsWith("Stapelüberlauf") && game.Body.Count == 5, "Im eigenen Körper ist das Spiel zu Ende");
            Settle();
            Check(win.Scores.Count == 1 && File.ReadAllText(file) == "10;" + HighScores.Today() + "\n",
                "Das Ergebnis steht in der Bestenliste und in der Datei im Home-Ordner");
            Settle();
            Check(win.Scores.Count == 1, "Ein Spiel zählt nur einmal");
            Press(Key.Right);
            Check(game.Phase == GameState.Over, "Nach dem Ende startet eine Pfeiltaste nicht sofort neu");

            // Gegen die Wand, vom Prozess selbst gezogen, mit Bild vom Spiel und vom Ende.
            ClickTarget(win, SnakeWindow.StartButton);
            Check(game.Phase == GameState.Running && game.Points == 0, "Der Knopf startet ein neues Spiel");
            for (int i = 0; i < 9; i++)
            {
                game.Page = game.Body[0] + 1;
                game.Move();
            }
            game.Page = 6 * SnakeGame.Columns + 8;
            game.Free = 14 * SnakeGame.Columns + 5;
            game.FreeLeft = SnakeGame.FreeMoves;
            game.Turn(SnakeGame.Down);
            for (int i = 0; i < 3; i++) game.Move();
            game.Turn(SnakeGame.Left);
            for (int i = 0; i < 3; i++) game.Move();
            Shot(output, "schlange");
            Play(6000);
            Check(game.Phase == GameState.Over && game.Reason.StartsWith("Speicherschutz") && win.Scores.Count == 2 && win.Scores[0].Points == 90,
                "An der Wand ist das Spiel zu Ende, das bessere Ergebnis steht oben");
            Shot(output, "schlange-ende");

            // Beendet, neu geöffnet, kaputte Datei.
            OS.Shell.Execute("kill " + game.Id);
            Settle();
            Check(!(desktop.Active is SnakeWindow) && OS.Processes.Get(game.Id) == null, "kill beendet das Spiel und schließt das Fenster");
            desktop.Open(Icons.Snake);
            win = (SnakeWindow)desktop.Active;
            Check(win.Scores.Count == 2 && win.Scores[0].Points == 90, "Die Bestenliste kommt beim nächsten Öffnen von der Platte");
            File.WriteAllText(file, "quatsch\n-5;01.01.2026\n30;01.01.2026\n;;\n99999999999;01.01.2026\n50;01.01.2026\n30;02.01.2026\n1;01.01.2026\n2;01.01.2026\n3;01.01.2026\n");
            List<Score> read = HighScores.Load(user);
            Check(read.Count == HighScores.Count && read[0].Points == 50 && read[1].Date == "01.01.2026" && read[2].Date == "02.01.2026" && read[4].Points == 2,
                "Aus einer kaputten Datei zählt nur, was ein Ergebnis ist, höchstens fünf, das beste zuerst");
            Check(HighScores.Add(read, 1, "03.01.2026") == -1 && HighScores.Add(read, 40, "03.01.2026") == 1 && read.Count == HighScores.Count,
                "Ein neues Ergebnis verdrängt das schlechteste");

            // Ein anderer Nutzer bekommt sein eigenes Spiel und seine eigene Liste.
            Type(" ");
            Check(win.Game.Phase == GameState.Running && OS.Users.Find("anna") != null, "Das Spiel läuft, anna gibt es");
            File.Delete(Vfs.Combine(OS.Users.Find("anna").HomeDirectory, HighScores.FileName));
            OS.Users.Current = OS.Users.Find("anna");
            Settle();
            Check(win.Scores.Count == 0 && win.Game.Phase == GameState.Ready, "Nach einem Nutzerwechsel beginnt das Spiel von vorn, mit der Bestenliste des neuen Nutzers");
            OS.Users.Current = user;
            Settle();
            Click(ControlX(win, Window.CloseButton), win.Y + T.Size.TitleBar / 2);
            Settle();
            Check(OS.Processes.Get(win.Game.Id) == null, "Geht das Fenster zu, endet das Spiel");
            File.Delete(file);
        }

        // Vorführung mit Autopilot (VIB-40): Ablauf lesen, Fehler melden, Leertaste und Escape, der ganze eingebaute Ablauf.
        private static void PresentationChecks(string output)
        {
            string error;
            Autopilot show = Autopilot.Parse(Autopilot.Show, out error);
            Check(show != null && show.Slides.Count > 10, "Der eingebaute Ablauf lässt sich lesen" + (error == null ? "" : ": " + error));
            int inner = Math.Min(T.Size.Caption, screen.Width - 2 * T.Space.XXL) - 2 * T.Space.L;
            bool fits = true;
            for (int i = 0; i < show.Slides.Count; i++)
                if (FilesWindow.Wrap(Fonts.Body, show.Slides[i].Text, inner).Count > Autopilot.TextLines) { fits = false; Console.WriteLine("Zu lang: " + show.Slides[i].Title); }
            Check(fits, "Jede Erklärung des eingebauten Ablaufs passt in zwei Zeilen");
            Check(Autopilot.Parse("klick dock terminal", out error) == null && error.StartsWith("Zeile 1: Zuerst kommt"), "Vor der ersten Handlung muss ein Schritt stehen");
            Check(Autopilot.Parse("schritt A\n\nklick dock nirgends", out error) == null && error == "Zeile 3: Unbekannte App 'nirgends'.", "Ein unbekanntes Ziel meldet die Zeile");
            Check(Autopilot.Parse("schritt A\nziehe titel terminal rand links", out error) == null && error.Contains("nach"), "ziehe braucht ein nach");
            Check(Autopilot.Parse("schritt A\nwarte x", out error) == null && Autopilot.Parse("schritt A\ntaste hupe", out error) == null, "warte und taste prüfen ihr Argument");
            Check(Autopilot.Parse("schritt A\nziehe ecke dateien nach mitte\nklick knopf dateien loeschen", out error) != null && Autopilot.Parse("schritt A\nklick ecke", out error) == null,
                "ecke braucht eine App, knopf in Dateien geht");

            // Vortragsansicht: Sprecher gilt ab dem nächsten Schritt, Stichpunkte gehören zum Schritt davor.
            Autopilot talk = Autopilot.Parse("sprecher Anna\nschritt A\nnotiz eins\nnotiz zwei\nschritt B\nsprecher Ben\nnotiz drei\nschritt C", out error);
            Check(talk != null && talk.Slides[0].Speaker == "Anna" && talk.Slides[1].Speaker == "Anna" && talk.Slides[2].Speaker == "Ben"
                && string.Join("|", talk.Slides[0].Notes) == "eins|zwei" && string.Join("|", talk.Slides[1].Notes) == "drei" && talk.Slides[2].Notes.Count == 0,
                "sprecher gilt ab dem nächsten Schritt, notiz sammelt Stichpunkte je Schritt");
            Check(Autopilot.Parse("notiz eins\nschritt A", out error) == null && error.StartsWith("Zeile 1: Zuerst kommt"), "notiz braucht einen Schritt");
            bool noted = true;
            foreach (Slide slide in show.Slides)
                if (slide.Speaker == "" || slide.Notes.Count == 0) { noted = false; Console.WriteLine("Ohne Sprecher oder Stichpunkte: " + slide.Title); }
            Check(noted, "Jeder Schritt des eingebauten Ablaufs hat einen Sprecher und Stichpunkte");

            desktop.Open(Icons.Terminal);
            Settle();
            OS.Shell.Clear();
            OS.Shell.Execute("vorfuehrung 99");
            Check(Last().Style == LineStyle.Error && Last().Text == "Die Vorführung hat nur " + show.Slides.Count + " Schritte.", "vorfuehrung lehnt einen Schritt ab, den es nicht gibt");

            // Leertaste mitten im Schritt: Der Rest geschieht sofort. Escape beendet. Der Schritt mit den angedockten Fenstern.
            int snap = 0;
            while (snap < show.Slides.Count && show.Slides[snap].Title != "Fenster andocken") snap++;
            Type("vorfuehrung " + (snap + 1) + "\n");
            Play(100);
            Autopilot pilot = desktop.Pilot;
            Check(pilot != null && pilot.Index == snap && !pilot.Waiting, "vorfuehrung <n> beginnt beim Schritt n, der Autopilot fährt los");
            Type(" ");
            Play(2000);
            Check(pilot.Waiting, "Leertaste mitten im Schritt erledigt den Rest sofort");
            int dockHeight = T.Size.DockIcon + T.Space.S + T.Space.M, dockY = screen.Height - dockHeight - T.Space.S;
            int panelY = dockY - T.Space.M - Autopilot.PanelHeight;
            Check(desktop.Active is TerminalWindow && desktop.Active.Snapped == Window.EdgeLeft && desktop.Active.Y + desktop.Active.Height <= panelY - T.Space.S,
                "Der Autopilot zieht Fenster an den Rand, angedockte enden über der Tafel");
            desktop.OnMouse(300, 300, false);
            Play(100);
            Check(desktop.PointerX == 300 && desktop.PointerY == 300, "Wartet der Autopilot, übernimmt die echte Maus");
            Press(Key.Escape);
            Play(500);
            Check(desktop.Pilot == null && desktop.Active.Y + desktop.Active.Height == dockY - T.Space.S, "Escape beendet die Vorführung, angedockte Fenster reichen wieder bis zum Dock");

            // Ein Befehl, während ein anderes Fenster vorn ist: Der Autopilot klickt erst die Titelleiste des Terminals an. Ist
            // sie ganz verdeckt (Aktivität vergrößert), holt er es über das Dock.
            Autopilot focus = Autopilot.Parse("schritt Fokus\nklick dock aktivitaet\nbefehl echo fokus\nklick titel aktivitaet\nklick zoomen aktivitaet\n"
                + "warte 0.5\nbefehl echo dock\nklick dock aktivitaet\nklick zoomen aktivitaet\nwarte 0.5\nbefehl clear", out error);
            Autopilot.Request(focus);
            Play(100);
            for (int i = 0; i < 300 && desktop.Pilot == focus && !focus.Waiting; i++) Play(50);
            Check(OS.Shell.History.Contains("echo fokus"), "Ein Befehl holt erst das Terminal nach vorn, auch wenn ein anderes Fenster aktiv ist");
            Check(OS.Shell.History.Contains("echo dock") && focus.Missed == 0 && focus.Waiting && desktop.Active is TerminalWindow,
                "Ist das Terminal ganz verdeckt, holt der Autopilot es über das Dock");
            Press(Key.Escape);
            Play(500);

            // Fenstergröße an der Ecke (VIB-39) und Knöpfe und Zeilen der App Dateien (VIB-25) als Ziele.
            string home = OS.Users.Current.HomeDirectory; // dort beginnt die App Dateien
            File.WriteAllText(Path.Combine(home, "ziel.txt"), "x");
            Autopilot files = Autopilot.Parse("schritt Dateien\nklick dock dateien\nwarte 0.6\nziehe ecke dateien nach mitte\nwarte 0.3\n"
                + "klick knopf dateien ziel.txt\nwarte 0.3\nklick knopf dateien umbenennen\nwarte 0.3\ntaste hoch\ntippe alt-\ntaste enter\nwarte 0.3", out error);
            desktop.Open(Icons.Files);
            Settle();
            Window filesWindow = desktop.Active;
            int filesWidth = filesWindow.Width, filesHeight = filesWindow.Height;
            Click(ControlX(filesWindow, Window.CloseButton), filesWindow.Y + T.Size.TitleBar / 2);
            Settle();
            Autopilot.Request(files);
            Play(100);
            for (int i = 0; i < 300 && desktop.Pilot == files && !files.Waiting; i++) Play(50);
            filesWindow = desktop.Active; // Das Dock öffnet ein neues Fenster in der Grundgröße.
            Check(files.Missed == 0 && filesWindow is FilesWindow && filesWindow.Width != filesWidth && filesWindow.Height != filesHeight,
                "Der Autopilot zieht ein Fenster an der Ecke größer oder kleiner (" + files.Missed + " fehlten, " + filesWidth + "x" + filesHeight + " → " + filesWindow.Width + "x" + filesWindow.Height + ")");
            Check(File.Exists(Path.Combine(home, "alt-ziel.txt")) && !File.Exists(Path.Combine(home, "ziel.txt")),
                "Der Autopilot wählt in Dateien eine Zeile und benennt sie über den Knopf um");
            Press(Key.Escape);
            Play(500);
            File.Delete(Path.Combine(home, "alt-ziel.txt"));
            Click(ControlX(filesWindow, Window.CloseButton), filesWindow.Y + T.Size.TitleBar / 2);
            Settle();

            // Der ganze eingebaute Ablauf in Echtzeit, die Leertaste immer, wenn ein Schritt fertig ist.
            OS.Shell.Clear();
            Platform.Hardware.Logged.Clear();
            Type("vorfuehrung\n");
            Play(100);
            pilot = desktop.Pilot;
            Check(pilot != null && pilot.Index == 0 && pilot.Waiting, "vorfuehrung beginnt mit dem ersten Schritt und wartet auf die Leertaste");
            Shot(output, "vorfuehrung-start");
            desktop.OnMouse(301, 301, true);
            Play(100);
            Check(desktop.Active is TerminalWindow, "Ein echter Klick, während der Autopilot wartet, geht an die Oberfläche");
            desktop.OnMouse(301, 301, false);
            // Die Vorführung füllt den Blockbereich mit fünf Blöcken, er muss leer sein wie nach einem frischen Start.
            while (OS.Memory.Heap.Used.Count > 0) OS.Memory.MFree(OS.Memory.Heap.Used[0].Id);
            string saved = Path.Combine(OS.Shell.CurrentDirectory, "vortrag.txt");
            if (File.Exists(saved)) File.Delete(saved);
            int presses = 0;
            bool shot = false, fragmented = false, edited = false, searched = false;
            // Die History der Shell hält nur die letzten 100 Befehle, die Vorführung tippt mehr. Deshalb hier alle sammeln.
            HashSet<string> typed = new HashSet<string>();
            while (desktop.Pilot != null && presses < 3 * show.Slides.Count)
            {
                Play(50);
                typed.UnionWith(OS.Shell.History);
                if (desktop.Pilot == null || !pilot.Waiting) continue;
                string title = pilot.Slides[pilot.Index].Title;
                if (title == "Deadlock" && !shot)
                {
                    shot = true;
                    Check(desktop.Active is PhilosophersWindow && ((PhilosophersWindow)desktop.Active).Cycle.Count == DiningTable.Seats,
                        "In der Vorführung entsteht der Deadlock am Tisch");
                    Shot(output, "vorfuehrung");
                }
                if (title == "Externe Fragmentierung" && !fragmented)
                {
                    fragmented = true;
                    Check(Shown("aber die größte Lücke hat nur 4 KB"), "In der Vorführung scheitert malloc an externer Fragmentierung und sagt es");
                }
                if (title == "Suche" && !searched)
                {
                    searched = true;
                    Check(desktop.Active is SnakeWindow && !desktop.Spotlight.IsOpen, "In der Vorführung öffnet die Suche die App Schlange");
                }
                if (title == "Texteditor" && !edited)
                {
                    edited = true;
                    Check(Shown("Hallo aus dem Texteditor") && !(desktop.Active is EditorWindow),
                        "In der Vorführung schreibt und sichert der Texteditor eine Datei und geht wieder zu");
                }
                Type(" ");
                presses++;
            }
            Check(desktop.Pilot == null && presses == show.Slides.Count && shot && fragmented && edited && searched, "Die Vorführung läuft bis zum Ende durch, je Schritt eine Leertaste");
            Check(pilot.Missed == 0, "Jedes Ziel des eingebauten Ablaufs war da, als der Autopilot es brauchte (" + pilot.Missed + " fehlten)");
            Check(typed.Contains("ps") && typed.Contains("kill $uhr") && !OS.Shell.Busy, "Die Befehle der Vorführung kamen im Terminal an");
            Check(!OS.Locks.Banker, "Am Ende schaltet die Vorführung den Banker-Algorithmus wieder aus");
            Check(!Directory.Exists(Path.Combine(home, "projekt")) && !Directory.Exists(Path.Combine(home, "sicherung")) && typed.Contains("cp -r projekt sicherung"),
                "Die Vorführung kopiert mit cp -r und räumt mit rm -r wieder auf");
            Check(!File.Exists(Path.Combine(home, "notiz.txt")) && !File.Exists(Path.Combine(home, "alt-notiz.txt")),
                "Die Vorführung benennt notiz.txt in Dateien um und löscht sie dort");
            Check(typed.Contains("sh runde.sh") && File.Exists(Path.Combine(home, "runde.sh")), "Die Vorführung schreibt ein Skript und startet es mit sh");
            Check(OS.Users.Find("gast") == null && OS.Users.Find("root") != null && typed.Contains("usermod -aG admin gast"),
                "Die Vorführung legt gast an, gibt ihm admin und löscht ihn wieder, root bleibt");
            Check(typed.Contains("fragtest") && typed.Contains("mfree $f") && OS.Memory.Heap.Used.Count == 0 && OS.Memory.HeapFrame < 0,
                "Die Vorführung zeigt die Fragmentierung und gibt am Ende alle Blöcke wieder frei");
            Check(typed.Contains("memdemo") && typed.Contains("memlog"), "Die Vorführung zeigt den Speicherschutz und das Protokoll");
            Check(typed.Contains("rm vortrag.txt") && !File.Exists(saved), "Die Vorführung löscht die Datei aus dem Texteditor wieder");
            Check(!File.Exists(Path.Combine(home, "liste.txt")) && typed.Contains("kill $p"), "Antonios und Bastis Teil räumen ihre Dateien und Prozesse weg");
            Check(typed.Contains("send Hallo vom Vortrag") && typed.Contains("schedtest") && typed.Contains("ipcdemo async") && !(desktop.Active is SnakeWindow),
                "Die Teile von Finn und Vicken laufen durch, die Schlange ist am Ende zu");
            TalkChecks(show);
            desktop.Open(Icons.Philosophers);
            Settle();
            Click(ControlX(desktop.Active, Window.CloseButton), desktop.Active.Y + T.Size.TitleBar / 2);
            Settle();
        }

        // Vortragsansicht: Zu jedem Schritt eine Zeile JSON auf der seriellen Schnittstelle, die die Werkstatt liest. Nur ASCII,
        // Umlaute und Anführungszeichen kommen über die Escapes von JSON unverändert an. Am Ende eine Zeile mit "ende".
        private static void TalkChecks(Autopilot show)
        {
            List<string> lines = Platform.Hardware.Logged.FindAll(l => l.StartsWith(Autopilot.Tag));
            bool ascii = true, ordered = lines.Count == show.Slides.Count + 1;
            for (int i = 0; i < lines.Count; i++)
            {
                foreach (char c in lines[i]) if ((c > '~' || c < ' ') && c != '\n') ascii = false;
                if (!ordered || i == show.Slides.Count) continue;
                using var doc = System.Text.Json.JsonDocument.Parse(lines[i].Substring(Autopilot.Tag.Length));
                var o = doc.RootElement;
                Slide slide = show.Slides[i];
                List<string> notes = new List<string>();
                foreach (var n in o.GetProperty("notizen").EnumerateArray()) notes.Add(n.GetString());
                bool hasNext = o.TryGetProperty("weiter", out var next);
                ordered = o.GetProperty("schritt").GetInt32() == i + 1 && o.GetProperty("von").GetInt32() == show.Slides.Count
                    && o.GetProperty("titel").GetString() == slide.Title && o.GetProperty("sprecher").GetString() == slide.Speaker
                    && o.GetProperty("text").GetString() == slide.Text && string.Join("|", notes) == string.Join("|", slide.Notes)
                    && hasNext == (i + 1 < show.Slides.Count) && (!hasNext || next.GetString() == show.Slides[i + 1].Title);
            }
            Check(ordered && lines[lines.Count - 1] == Autopilot.Tag + "{\"ende\":true}\n",
                "Die Vorführung meldet jeden Schritt einmal mit Titel, Sprecher, Text und Stichpunkten, am Ende ihr Ende (" + lines.Count + " Zeilen)");
            Check(ascii, "Die Meldungen der Vorführung bestehen nur aus ASCII");
            int niclas = show.Slides.FindIndex(sl => sl.Title == "Fenstergröße"), basti = show.Slides.FindIndex(sl => sl.Title == "Texteditor");
            int finn = show.Slides.FindIndex(sl => sl.Title == "Treiber und Ports"), vicken = show.Slides.FindIndex(sl => sl.Title == "Scheduling");
            Check(niclas > 0 && show.Slides[niclas - 1].Speaker == "Antonio" && show.Slides[niclas].Speaker == "Niclas" && show.Slides[basti].Speaker == "Basti"
                && show.Slides[finn].Speaker == "Finn" && show.Slides[vicken].Speaker == "Vicken" && finn > basti && vicken > finn,
                "Der eingebaute Ablauf wechselt von Antonio zu Niclas, Basti, Finn und Vicken");
            var b = new System.Text.StringBuilder();
            Autopilot.Json(b, "a\"b\\c\nä€");
            Check(b.ToString() == @"""a\""b\\c\u000a\u00e4\u20ac""", "Json schreibt Anführungszeichen, Rückstriche, Steuerzeichen und Umlaute als Escapes");
        }

        // Mitteilungen (VIB-34): Befehl, Bewegung, Stapel, Zentrale, Prozesse, Speicherschutz, Platte, Nutzer, Sperre.
        private static void NotificationChecks(string output)
        {
            NotificationCenter notices = desktop.Notices;
            notify = true;
            for (int i = 0; i < Icons.Count; i++)
            {
                desktop.Open(i);
                Settle();
                if (i != Icons.Terminal) Click(ControlX(desktop.Active, Window.CloseButton), desktop.Active.Y + T.Size.TitleBar / 2);
                Settle();
            }
            Check(notices.Count == 0, "Wer ein Fenster selbst schließt, bekommt dafür keine Mitteilung");
            desktop.Open(Icons.Terminal);
            Settle();
            Type("clear\n");
            desktop.OnMouse(400, 600, false);

            int bx = screen.Width - T.Space.S - T.Size.Notification / 2, by = T.Size.MenuBar + T.Space.S + T.Space.M;
            Type("notify\n");
            Check(Last().Style == LineStyle.Error && Notifications.Items.Count == 0, "notify ohne Text meldet den Aufruf");
            long empty = BannerArea();
            Type("notify Hallo\n");
            Draw();
            Check(notices.Count == 1 && Notifications.Items[0].Text == "Hallo", "notify Hallo zeigt eine Mitteilung");
            animTime += T.Motion.Notify / 3;
            Draw();
            long sliding = BannerArea();
            animTime += T.Motion.Notify;
            Draw();
            long standing = BannerArea();
            Check(sliding != empty && standing != sliding, "Sie gleitet herein");
            animTime += T.Motion.NotifyStay;
            Draw();
            animTime += T.Motion.Notify / 3;
            Draw();
            Check(notices.Count == 1 && BannerArea() != standing, "Nach ein paar Sekunden gleitet sie hinaus");
            animTime += T.Motion.Notify;
            Draw();
            Check(notices.Count == 0 && BannerArea() == empty, "Danach ist sie spurlos weg, ohne dass jemand etwas tut");

            // Stapel
            Type("notify eins\n");
            Draw();
            animTime += 500;
            Type("notify zwei\n");
            Draw();
            animTime += T.Motion.Notify / 3;
            Draw();
            animTime += 500;
            Draw();
            Check(notices.Count == 2 && notices.Covers(bx, by, screen.Width, screen.Height) && notices.Covers(bx, by + 2 * T.Size.Field, screen.Width, screen.Height),
                "Mehrere stapeln sich");
            Window front = desktop.Active;
            Click(bx, by);
            animTime += 500;
            Draw();
            Draw();
            Check(notices.Count == 1 && desktop.Active == front, "Ein Klick schickt eine weg und trifft kein Fenster darunter");
            Settle();
            Type("notify drei\nnotify vier\nnotify fünf\nnotify sechs\nnotify sieben\n");
            Draw();
            Check(notices.Count <= NotificationCenter.MaxBanners + 1, "Kommen viele auf einmal, erscheinen die überzähligen gar nicht erst (" + notices.Count + ")");
            animTime += 500;
            Draw();
            Draw();
            Check(notices.Count == NotificationCenter.MaxBanners, "Höchstens drei stehen zugleich da (" + notices.Count + ")");
            animTime += T.Motion.NotifyStay + T.Motion.Notify;
            Draw();
            Settle();
            Check(notices.Count == 0, "Auch ein Stapel verschwindet von selbst");

            // Prozesse: jedes Ende meldet sich genau einmal.
            Notifications.Items.Clear();
            Type("start counter\n");
            Process p = OS.Processes.All[OS.Processes.All.Count - 1];
            Type("kill " + p.Id + "\n");
            for (int i = 0; i < 5; i++) OS.Tick();
            Check(Notifications.Items.Count == 1 && Notifications.Items[0].Title == "Prozess beendet" && Notifications.Items[0].Text == "counter (PID " + p.Id + ")",
                "Ein mit kill beendeter Prozess meldet sich genau einmal, auch wenn er noch nie lief");
            Type("start counter\n");
            p = OS.Processes.All[OS.Processes.All.Count - 1];
            for (int i = 0; i < 20; i++) OS.Tick();
            Type("signal " + p.Id + " TERM\n");
            for (int i = 0; i < 5; i++) OS.Tick();
            Type("kill " + p.Id + "\n");
            Check(Notifications.Items.Count == 2, "Signal TERM meldet sich einmal, das Aufräumen mit kill danach nicht noch einmal");
            Process talker = OS.Processes.Start(new Script(q => Notifications.Show("Fertig", "Zeile 1\nZeile 2")));
            Until(() => talker.State == ProcessState.Terminated);
            Check(Notifications.Items.Count == 4 && Notifications.Items[2].Text == "Zeile 1 Zeile 2" && Notifications.Items[2].User == talker.Owner
                && Notifications.Items[3].Title == "Prozess beendet", "Ein Prozess kann Mitteilungen zeigen, und sein eigenes Ende meldet sich");
            Process broken = OS.Processes.Start(new Script(q => OS.Memory.ReadByte(q.Id, 1 << 20)));
            Until(() => broken.State == ProcessState.Terminated);
            Check(Notifications.Items.Count == 6 && Notifications.Items[4].Title == "Speicherschutz" && Notifications.Items[5].Title == "Prozess abgebrochen",
                "Ein Verstoß gegen den Speicherschutz meldet sich, und dass der Prozess daran endet");
            OS.Processes.Kill(talker.Id);
            OS.Processes.Kill(broken.Id);

            // Platte
            Notifications.CheckDisk(1000, 500);
            Notifications.CheckDisk(1000, 50);
            Notifications.CheckDisk(1000, 40);
            Check(Notifications.Items.Count == 7 && Notifications.Items[6].Title == "Festplatte fast voll", "Eine fast volle Platte meldet sich einmal");
            Notifications.CheckDisk(1000, 500);

            // Bild und Zentrale
            Draw();
            Type("notify \"Das Skript ist durchgelaufen, alle Dateien liegen jetzt im Ordner sicherung und lassen sich dort ansehen, kopieren oder löschen.\"\n");
            Draw();
            Shot(output, "mitteilungen");
            Click(screen.Width - T.Space.XXL, T.Size.MenuBar / 2);
            Check(notices.IsOpen && notices.Count == 0, "Ein Klick auf die Uhr öffnet die Mitteilungszentrale");
            Shot(output, "mitteilungszentrale");
            Type("notify offen\n");
            Draw();
            Check(notices.IsOpen && notices.Count == 0 && Notifications.Items.Count == 9, "Solange sie offen ist, kommt Neues gleich dort hinein, tippen geht weiter");
            Press(Key.Escape);
            Check(!notices.IsOpen, "Escape schließt sie");
            Click(screen.Width - T.Space.XXL, T.Size.MenuBar / 2);
            Click(200, 400);
            Check(!notices.IsOpen, "Ein Klick daneben schließt sie");
            for (int i = 0; i < 30; i++) Notifications.Show("Viele", "Nummer " + i);
            Click(screen.Width - T.Space.XXL, T.Size.MenuBar / 2);
            Settle();
            Check(Notifications.Items.Count == Notifications.Capacity && !notices.Covers(bx, screen.Height - T.Size.DockIcon, screen.Width, screen.Height - 2 * T.Size.DockIcon),
                "Es bleiben nur die letzten, und die Zentrale reicht nicht unter das Dock");
            Press(Key.Escape);

            // Andere Nutzer und Sperre
            Notification own = Notifications.Items[Notifications.Items.Count - 1];
            User root = OS.Users.Current;
            Check(Notifications.Visible(own), "Der eigene Nutzer sieht seine Mitteilung");
            OS.Users.Current = OS.Users.Find("anna");
            Check(!Notifications.Visible(own), "Ein anderer Nutzer sieht sie nicht");
            OS.Users.Current = root;
            Press(Key.F8);
            Notifications.Show("Gesperrt", "geheim");
            Draw();
            Check(notices.Count == 0, "Auf dem Sperrbildschirm erscheint keine Mitteilung");
            Type("geheim\n");
            Draw();
            Check(!desktop.SessionLocked && notices.Count == 0 && Notifications.Items[Notifications.Items.Count - 1].Title == "Gesperrt",
                "Nach dem Entsperren steht sie nur in der Zentrale");
            notify = false;
        }

        // Die Fläche, auf der die oberste Mitteilung steht, als Zahl. Gezeichnet wird dabei nichts.
        private static long BannerArea()
        {
            long sum = 17;
            for (int y = T.Size.MenuBar + T.Space.S; y < 2 * T.Size.DockIcon; y++)
                for (int x = screen.Width - T.Size.Notification; x < screen.Width; x++) sum = sum * 31 + screen.Pixels[y * screen.Width + x];
            return sum;
        }

        // Die Suche (VIB-33): Rechner, Treffer, Tasten, Maus, Rechte.
        private static void SpotlightChecks(string output)
        {
            string[] sums =
            {
                "12*7", "84", "2+3*4", "14", "(2 + 3) * 4", "20", "-3*-2", "6", "0,1+0.2", "0,3", "10/4", "2,5", "1/3", "0,33333333", "2/3", "0,66666667",
                "1/3*3", "1", "5-8", "-3", "0-1/1000000000", "0", "1999999999/2000000000", "1", "8-3-2", "3",
                "12", null, "-5", null, "12*", null, "1/0", null, "(1+2", null, "1+2)", null, "a+b", null, "1..2+1", null, ",+1", null, "", null,
                "999999999999999*999999999999999", null, "1234567890123456+1", null,
            };
            for (int i = 0; i < sums.Length; i += 2)
                Check(Calculator.Evaluate(sums[i]) == sums[i + 1], "Rechner: " + sums[i] + " ergibt " + (sums[i + 1] ?? "nichts") + ", nicht " + Calculator.Evaluate(sums[i]));

            Spotlight search = desktop.Spotlight;
            string home = OS.Users.Current.HomeDirectory;
            Directory.CreateDirectory(Vfs.Combine(home, "reise"));
            string list = Vfs.Combine(Vfs.Combine(home, "reise"), "packliste.txt");
            File.WriteAllText(list, "Zahnbürste");
            OS.Shell.Clear();
            for (int i = 0; i < Icons.Count; i++)
            {
                desktop.Open(i);
                Settle();
                Check(desktop.Active.Title == Icons.Title(i), "Die Suche nennt die App wie ihr Fenster: " + Icons.Title(i));
                Click(ControlX(desktop.Active, Window.CloseButton), desktop.Active.Y + T.Size.TitleBar / 2);
                Settle();
            }

            Press(Key.Spotlight);
            Check(search.IsOpen && search.Indexing, "Strg+Leertaste öffnet die Suche");
            Type("term\n");
            Settle();
            Check(!search.IsOpen && desktop.Active is TerminalWindow, "term und Eingabe öffnet das Terminal, auch bevor der Index fertig ist");
            Press(Key.Spotlight);
            Press(Key.Spotlight);
            Check(!search.IsOpen, "Dasselbe Kürzel schließt sie wieder");

            Press(Key.Spotlight);
            for (int i = 0; search.Indexing && i < 100; i++) Draw();
            Type("ckliste");
            Draw();
            Check(search.Hits.Count == 1 && search.Hits[0].Value == list, "Eine Datei aus einem Unterordner ist da, auch mitten im Namen");
            Type("\n");
            Settle();
            Settle();
            Check(desktop.Active is EditorWindow && ((EditorWindow)desktop.Active).Content == "Zahnbürste", "Eingabe öffnet die Datei im Texteditor");
            Press(Key.Spotlight);
            for (int i = 0; search.Indexing && i < 100; i++) Draw();
            File.Delete(list);
            Type("packl\n");
            Check(search.IsOpen && search.Message == "Datei nicht gefunden: packliste.txt", "Der Index entsteht nur beim Öffnen, eine inzwischen gelöschte Datei meldet die Suche");
            Draw();
            Press(Key.Escape);
            Draw();
            Check(!search.IsOpen, "Escape schließt die Suche");
            Click(ControlX(desktop.Active, Window.CloseButton), desktop.Active.Y + T.Size.TitleBar / 2);
            Settle();
            Directory.Delete(Vfs.Combine(home, "reise"));

            Press(Key.Spotlight);
            Type("12*7");
            Check(search.Hits.Count == 1 && search.Hits[0].Kind == HitKind.Result && search.Hits[0].Title == "84", "12*7 zeigt sofort 84");
            Type("\n+1");
            Check(search.Query == "84+1" && search.Hits[0].Title == "85", "Eingabe übernimmt das Ergebnis zum Weiterrechnen");
            for (int i = 0; i < 4; i++) Press(Key.Backspace);
            Platform.Hardware.ShutdownCalled = false;
            Type("shu\n");
            Check(search.IsOpen && search.Query == "shutdown" && !Platform.Hardware.ShutdownCalled, "Ein angefangener Befehl wird ergänzt, nicht ausgeführt");
            Press(Key.Escape);
            Press(Key.Spotlight);
            Type("echo aus der Suche\n");
            Check(!search.IsOpen && desktop.Active is TerminalWindow && Last().Text == "aus der Suche", "Ein ganzer Befehl läuft im Terminal");
            Type("passwd\n");
            Press(Key.Spotlight);
            Type("whoami\n");
            Check(search.IsOpen && search.Message != "" && OS.Shell.Asking, "Wartet das Terminal auf eine Antwort, geht kein Befehl als Antwort hinein");
            Draw();
            Press(Key.Escape);
            Type("\n\n");
            Check(!OS.Shell.Asking, "Die Rückfrage ist vorbei");

            Press(Key.Spotlight);
            for (int i = 0; search.Indexing && i < 100; i++) Draw();
            Type("te");
            Check(search.Hits.Count > 2 && search.Hits[0].Title == "Terminal" && search.Hits[1].Title == "Texteditor", "Apps stehen vorn");
            desktop.OnMouse(200, 640, false);
            Shot(output, "spotlight");
            Press(Key.Up);
            Press(Key.Down);
            bool second = search.Selected == 1;
            for (int i = 0; i < 20; i++) Press(Key.Down);
            Check(second && search.Selected == search.Hits.Count - 1, "Die Pfeiltasten wählen und bleiben an beiden Enden stehen");
            int[] row = search.CenterOf(1);
            Click(row[0], row[1]);
            Settle();
            Check(!search.IsOpen && desktop.Active is EditorWindow, "Ein Klick öffnet einen Treffer");
            Click(ControlX(desktop.Active, Window.CloseButton), desktop.Active.Y + T.Size.TitleBar / 2);
            Settle();
            Press(Key.Spotlight);
            int opened = OS.Processes.All.Count;
            Click(DockIconX(Icons.Files), T.Size.ScreenHeight - T.Size.DockIcon);
            Check(!search.IsOpen && OS.Processes.All.Count == opened, "Ein Klick daneben schließt die Suche und trifft nichts darunter");
            Press(Key.Spotlight);
            Type("gibtesnicht");
            Draw();
            Check(search.Hits.Count == 0, "Ohne Treffer bleibt die Liste leer");
            Press(Key.F8);
            Check(desktop.SessionLocked && !search.IsOpen, "Sperren schließt die Suche");
            Press(Key.Spotlight);
            Check(!search.IsOpen, "Auf dem Sperrbildschirm öffnet sie sich nicht");
            Type("geheim\n");
            Check(!desktop.SessionLocked, "Entsperrt");

            // Was der Nutzer nicht lesen darf, findet er auch nicht: hier Dateien von root im Home-Ordner von nora.
            OS.Users.Add("nora", "norapw", UserManager.UserGroup);
            string nora = OS.Users.Find("nora").HomeDirectory;
            OS.Shell.Execute("write " + nora + "/fund-offen.txt x");
            OS.Shell.Execute("write " + nora + "/fund-zu.txt x");
            OS.Shell.Execute("chmod 600 " + nora + "/fund-zu.txt");
            OS.Shell.Execute("mkdir " + nora + "/privat");
            OS.Shell.Execute("write " + nora + "/privat/fund-tief.txt x");
            OS.Shell.Execute("chmod 700 " + nora + "/privat");
            Press(Key.Spotlight);
            Draw();
            As("nora", "norapw");
            Draw();
            Check(!search.IsOpen, "Wechselt der Nutzer, geht die Suche zu");
            Press(Key.Spotlight);
            for (int i = 0; search.Indexing && i < 100; i++) Draw();
            Type("fund");
            Check(search.Hits.Count == 1 && search.Hits[0].Title == "fund-offen.txt", "Dateien ohne Leserecht und in geschlossenen Ordnern fehlen in der Suche");
            Press(Key.Escape);
            As(UserManager.Root, "geheim");
            Press(Key.Spotlight);
            Type("logout");
            row = search.CenterOf(0);
            Click(row[0], row[1]);
            Draw();
            Check(OS.Users.Current == null && Platform.Hardware.GermanKeyboard && !search.IsOpen, "Abmelden über die Suche, auch per Klick");
            Press(Key.Spotlight);
            Check(!search.IsOpen, "Auf dem Anmeldebildschirm öffnet sie sich nicht");
        }

        private static int Heading(Surface s, string text, int x, int y)
        {
            s.DrawText(Fonts.Caption, text, x, y, T.Color.TextSecondary);
            return y + Fonts.Caption.LineHeight + T.Space.M;
        }

        private static int Sample(Surface s, Font font, string role, string description, int x, int y)
        {
            s.DrawText(font, role, x, y, T.Color.TextPrimary);
            s.DrawText(Fonts.Caption, description, x + 140, y + (font.LineHeight - Fonts.Caption.LineHeight) / 2, T.Color.TextSecondary);
            return y + font.LineHeight + T.Space.S;
        }

        // Minimaler PNG-Schreiber (RGB, 8 Bit), damit die Vorschau ohne Zusatzpakete auskommt.
        private static void SavePng(Surface s, string path)
        {
            MemoryStream raw = new MemoryStream();
            using (ZLibStream z = new ZLibStream(raw, CompressionLevel.Optimal, true))
            {
                byte[] line = new byte[1 + s.PixelWidth * 3]; // erstes Byte: Filter 0
                for (int y = 0; y < s.PixelHeight; y++)
                {
                    for (int x = 0; x < s.PixelWidth; x++)
                    {
                        int p = s.Pixels[y * s.PixelWidth + x];
                        line[1 + x * 3] = (byte)(p >> 16);
                        line[2 + x * 3] = (byte)(p >> 8);
                        line[3 + x * 3] = (byte)p;
                    }
                    z.Write(line, 0, line.Length);
                }
            }
            byte[] header = new byte[13];
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(0), s.PixelWidth);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), s.PixelHeight);
            header[8] = 8; // Bittiefe
            header[9] = 2; // Farbtyp RGB
            using (FileStream f = File.Create(path))
            {
                f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
                Chunk(f, "IHDR", header);
                Chunk(f, "IDAT", raw.ToArray());
                Chunk(f, "IEND", new byte[0]);
            }
        }

        private static void Chunk(Stream f, string type, byte[] data)
        {
            byte[] body = new byte[4 + data.Length];
            for (int i = 0; i < 4; i++) body[i] = (byte)type[i];
            data.CopyTo(body, 4);
            uint crc = 0xFFFFFFFF;
            foreach (byte b in body)
            {
                crc ^= b;
                for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }
            byte[] n = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(n, data.Length);
            f.Write(n);
            f.Write(body);
            BinaryPrimitives.WriteUInt32BigEndian(n, ~crc);
            f.Write(n);
        }
    }
}
