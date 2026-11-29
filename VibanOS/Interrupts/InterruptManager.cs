using System.Collections.Generic;
using VibanOS.Platform;

namespace VibanOS.Interrupts
{
    /// <summary>Software-Signale zwischen Prozessen (VIB-14), siehe Process.OnSignal.</summary>
    public enum Signal { Term, Stop, Cont, User1 }

    public delegate void InterruptHandler();

    public class InterruptEntry
    {
        public int Number;
        public string Name = "";
        public long Count;
        public InterruptHandler Handler;

        /// <summary>Woher der Zähler kommt, für den Befehl interrupts.</summary>
        public string Source = "";
    }

    /// <summary>
    /// Verzeichnis der Interrupts mit Zähler (VIB-14). Den Timer zählt der echte Timer-Interrupt (IRQ0, PIT): COSMOS
    /// ruft OnTimer alle TimerPeriodMs im Interrupt auf. Die Tastatur bedient COSMOS selbst, gezählt wird hier jede
    /// Taste, die die Kernel-Schleife abholt.
    /// </summary>
    public class InterruptManager
    {
        public const int Timer = 0;     // IRQ0
        public const int Keyboard = 1;  // IRQ1
        public const int Serial = 4;    // IRQ4 (COM1)

        /// <summary>Abstand der Timer-Interrupts. Der PIT von COSMOS tickt mit 100 Hz.</summary>
        public const int TimerPeriodMs = 10;

        public readonly List<InterruptEntry> Entries = new List<InterruptEntry>();

        private readonly InterruptEntry timer;
        private bool timerRunning;

        public InterruptManager()
        {
            Register(Timer, "Timer", null);
            Register(Keyboard, "Tastatur", null);
            Register(Serial, "COM1", null);
            timer = Find(Timer);
            timer.Source = "kein Timer-Interrupt, gezählt je Durchlauf der Kernel-Schleife";
            Find(Keyboard).Source = "COSMOS, gezählt je abgeholter Taste";
            Find(Serial).Source = "nicht angeschlossen, COM1 wird abgefragt";
        }

        /// <summary>true: Der Timer-Interrupt läuft, TimerTicks zählt echte Zeit.</summary>
        public bool TimerRunning { get { return timerRunning; } }

        /// <summary>Timer-Interrupts seit dem Start, je TimerPeriodMs.</summary>
        public long TimerTicks { get { return timer.Count; } }

        /// <summary>Meldet den Timer-Interrupt bei COSMOS an. Ohne ihn zählt OS.Tick den Timer wie bisher je Durchlauf.</summary>
        public void StartTimer()
        {
            timerRunning = Hardware.StartTimer(OnTimer, TimerPeriodMs);
            if (timerRunning) timer.Source = "Timer-Interrupt, alle " + TimerPeriodMs + " ms";
        }

        // Läuft im Interrupt: nur zählen. Keine Ausgabe, kein new, keine Liste anfassen, sonst stürzt COSMOS ab.
        private void OnTimer() { timer.Count++; }

        private InterruptEntry Find(int number)
        {
            for (int i = 0; i < Entries.Count; i++)
                if (Entries[i].Number == number) return Entries[i];
            return null;
        }

        /// <summary>Trägt einen Interrupt ein. Gibt es die Nummer schon, werden Name und Handler ersetzt, der Zähler bleibt.</summary>
        public void Register(int number, string name, InterruptHandler handler)
        {
            InterruptEntry e = Find(number);
            if (e == null)
            {
                e = new InterruptEntry();
                e.Number = number;
                Entries.Add(e);
            }
            e.Name = name;
            e.Handler = handler;
        }

        /// <summary>Löst einen Interrupt aus. Handler müssen sehr kurz sein: nur zählen oder in einen Puffer schreiben.</summary>
        public void Raise(int number)
        {
            InterruptEntry e = Find(number);
            if (e == null) return;
            e.Count++;
            if (e.Handler != null) e.Handler();
        }
    }
}
