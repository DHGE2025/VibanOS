using VibanOS.Platform;

namespace VibanOS.Drivers
{
    /// <summary>
    /// PC-Speaker über I/O-Ports (VIB-9). Der Ton kommt aus Kanal 2 des Zeitgebers (PIT): Er zählt mit 1193182 Hz
    /// und schaltet den Ausgang bei jedem Durchlauf um, ein Teiler von 1193182 / Frequenz ergibt also die Tonhöhe.
    /// Bit 0 von Port 0x61 lässt den Zähler laufen, Bit 1 verbindet ihn mit dem Lautsprecher.
    /// Kanal 0 (der Timer-Interrupt) bleibt unberührt: Der Befehl an 0x43 wählt nur Kanal 2.
    /// Wie lange ein Ton dauert, bestimmt der Aufrufer (beep zählt am Timer-Interrupt), der Treiber wartet nie.
    /// </summary>
    public class SpeakerDriver : Driver
    {
        public const int MinFrequency = 20, MaxFrequency = 20000;
        private const int PitHz = 1193182;
        private const int Channel2 = 0x42, PitCommand = 0x43, Control = 0x61;

        /// <summary>Frequenz des Tons, der gerade klingt, 0: Stille.</summary>
        public int Frequency;

        public override string Name { get { return "speaker"; } }

        public override string Description
        {
            get { return Frequency == 0 ? "PC-Speaker über PIT-Kanal 2, still" : "PC-Speaker über PIT-Kanal 2, spielt " + Frequency + " Hz"; }
        }

        protected override void Init() { Silence(); }

        /// <summary>Spielt einen Dauerton, bis Silence kommt. false: Treiber gestoppt oder Frequenz außerhalb 20 bis 20000 Hz.</summary>
        public bool Play(int frequency)
        {
            if (Status != DriverStatus.Running || frequency < MinFrequency || frequency > MaxFrequency) return false;
            int divisor = PitHz / frequency;
            Hardware.Out(PitCommand, 0xB6); // Kanal 2, erst unteres dann oberes Byte, Modus 3 (Rechteck)
            Hardware.Out(Channel2, (byte)(divisor & 0xFF));
            Hardware.Out(Channel2, (byte)(divisor >> 8));
            byte control = Hardware.In(Control);
            if ((control & 0x03) != 0x03) Hardware.Out(Control, (byte)(control | 0x03));
            Frequency = frequency;
            return true;
        }

        public void Silence()
        {
            Hardware.Out(Control, (byte)(Hardware.In(Control) & 0xFC));
            Frequency = 0;
        }

        public override void Stop()
        {
            Silence();
            base.Stop();
        }
    }
}
