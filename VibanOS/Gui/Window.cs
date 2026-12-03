using VibanOS.Graphics;
using VibanOS.Processes;
using T = VibanOS.Design.Tokens;

namespace VibanOS.Gui
{
    /// <summary>Sondertasten, unabhängig von COSMOS. Kernel.cs übersetzt die Tastatur hierher. Save ist Strg+S, Spotlight Strg+Leertaste.</summary>
    public enum Key { None, Enter, Backspace, Up, Down, Tab, PageUp, PageDown, Left, Right, Escape, Delete, F2, F8, Home, End, Save, Spotlight }

    /// <summary>
    /// Basisklasse aller Fenster: Rahmen, Titelleiste, Schatten und die drei Fensterknöpfe.
    /// Eine App leitet davon ab und zeichnet nur ihren Inhalt.
    /// </summary>
    public abstract class Window
    {
        public int X, Y, Width, Height;
        public string Title = "";

        /// <summary>Prozess des Fensters, solange es offen ist. null, wenn beim Öffnen kein Speicher frei war.</summary>
        public Process Process;

        /// <summary>true: Inhalt ändert sich von selbst und wird jede Sekunde neu gezeichnet.</summary>
        public virtual bool Live { get { return false; } }

        protected virtual uint Background { get { return T.Color.Window; } }

        /// <summary>Zeichnet den Inhalt in den Bereich unter der Titelleiste. Der Bereich ist abgeschnitten.</summary>
        protected abstract void DrawContent(Surface s, int x, int y, int w, int h);

        public virtual void OnKey(Key key, char c) { }

        /// <summary>
        /// Roter Knopf: true, wenn das Fenster zugehen darf. false: Es fragt erst nach (etwa nach ungesicherten Änderungen im
        /// Editor) und setzt danach selbst CloseRequested, dann schließt der Schreibtisch es.
        /// </summary>
        public virtual bool AskClose() { return true; }

        /// <summary>Das Fenster will zu. Der Schreibtisch schließt es im nächsten Durchlauf.</summary>
        public bool CloseRequested;

        /// <summary>Mausklick in den Inhalt (Bildschirmkoordinaten). Titelleiste und Knöpfe erledigt der Schreibtisch.</summary>
        public virtual void OnClick(int px, int py) { }

        /// <summary>
        /// Einmal je Bild vor dem Zeichnen, ms ist die Uhr der Animationen. true: Der Inhalt hat sich geändert oder bewegt
        /// sich, das Fenster muss neu gezeichnet werden. Für Fenster, die mehr als einmal je Sekunde (Live) neu brauchen.
        /// Zweimal mit derselben Uhr muss dasselbe Bild ergeben.
        /// </summary>
        public virtual bool Tick(long ms) { return false; }

        /// <summary>
        /// Das Fenster hat die Tastatur verloren: ein anderes liegt vorn, es ist im Dock, das V-Menü ist offen oder die Sitzung
        /// ist gesperrt. Ein Spiel macht hier Pause.
        /// </summary>
        public virtual void Deactivated() { }

        /// <summary>Der Prozess, der für das Fenster in der Liste steht. Eine App mit eigenem Programm gibt hier ihren zurück.</summary>
        public virtual Process CreateProcess(string name) { return new AppProcess(name); }

        /// <summary>Das Fenster ist zu (roter Knopf oder sein Prozess wurde beendet). Hier räumt es auf, was es gestartet hat.</summary>
        public virtual void Closed() { }

        /// <summary>
        /// Mitte einer benannten Stelle im Fenster in Bildschirmkoordinaten, etwa eines Knopfs. Die Vorführung (Autopilot)
        /// klickt darauf. false: Das Fenster kennt den Namen nicht.
        /// </summary>
        public virtual bool Target(string name, out int x, out int y)
        {
            x = y = 0;
            return false;
        }

        public bool Contains(int px, int py)
        {
            return px >= X && py >= Y && px < X + Width && py < Y + Height;
        }

        public bool InTitleBar(int px, int py)
        {
            return Contains(px, py) && py < Y + T.Size.TitleBar;
        }

        // Die drei Fensterknöpfe von links nach rechts.
        public const int CloseButton = 0, MinimizeButton = 1, ZoomButton = 2;

        /// <summary>Welcher Fensterknopf liegt unter dem Punkt? -1: keiner.</summary>
        public int ControlAt(int px, int py)
        {
            int cy = Y + T.Size.TitleBar / 2, r = T.Size.Control / 2 + 2;
            for (int i = CloseButton; i <= ZoomButton; i++)
            {
                int dx = px - (ControlX(i) + T.Size.Control / 2), dy = py - cy;
                if (dx * dx + dy * dy <= r * r) return i;
            }
            return -1;
        }

        /// <summary>true: Der grüne Knopf vergrößert das Fenster auf die freie Fläche. Nur für Fenster, deren Inhalt mitwächst.</summary>
        public virtual bool CanZoom { get { return false; } }

        /// <summary>Vergrößert durch den grünen Knopf. Normal* ist dann die Größe davor.</summary>
        public bool Zoomed;

        /// <summary>
        /// An Bildschirmränder angedockt (Edge*): ein Rand füllt diese Hälfte, zwei (Ecke) dieses Viertel. 0: nicht angedockt.
        /// Normal* ist dann die Größe davor.
        /// </summary>
        public int Snapped;
        public int NormalX, NormalY, NormalWidth, NormalHeight;

        /// <summary>true: Das Fenster lässt sich an Rändern und Ecken größer und kleiner ziehen. Wie beim Zoom nur, wenn der Inhalt mitwächst.</summary>
        public virtual bool CanResize { get { return CanZoom; } }

        /// <summary>Kleinste Größe beim Ziehen an den Rändern.</summary>
        public virtual int MinWidth { get { return T.Size.WindowMinWidth; } }
        public virtual int MinHeight { get { return T.Size.WindowMinHeight; } }

        // Ränder für EdgeAt, an den Ecken zwei zusammen.
        public const int EdgeLeft = 1, EdgeRight = 2, EdgeTop = 4, EdgeBottom = 8;

        /// <summary>
        /// Welcher Rand liegt unter dem Punkt (Edge*, an Ecken zwei verodert)? 0: keiner oder das Fenster lässt sich nicht ziehen.
        /// Der Rand greift ResizeGrab weit nach innen und außen, eine Ecke ResizeCorner weit an beiden Rändern entlang,
        /// sonst wären die abgerundeten Ecken kaum zu treffen.
        /// </summary>
        public int EdgeAt(int px, int py)
        {
            if (!CanResize) return 0;
            int g = T.Size.ResizeGrab, c = T.Size.ResizeCorner;
            if (px < X - g || py < Y - g || px >= X + Width + g || py >= Y + Height + g) return 0;
            int horizontal = px < X + g ? EdgeLeft : px >= X + Width - g ? EdgeRight : 0;
            int vertical = py < Y + g ? EdgeTop : py >= Y + Height - g ? EdgeBottom : 0;
            if (horizontal == 0 && vertical == 0) return 0;
            if (vertical == 0) vertical = py < Y + c ? EdgeTop : py >= Y + Height - c ? EdgeBottom : 0;
            if (horizontal == 0) horizontal = px < X + c ? EdgeLeft : px >= X + Width - c ? EdgeRight : 0;
            return horizontal | vertical;
        }

        private int ControlX(int index)
        {
            return X + T.Space.M + index * (T.Size.Control + T.Size.ControlGap);
        }

        public void Draw(Surface s, bool active)
        {
            s.Shadow(X, Y, Width, Height, T.Radius.M, T.Shadow.WindowBlur, T.Shadow.WindowOffset,
                active ? T.Shadow.WindowAlpha : T.Shadow.WindowAlphaInactive, T.Color.Shadow);
            DrawBody(s, active);
        }

        /// <summary>Das Fenster ohne Schatten. Die Animationen zeichnen es so einmal in ein eigenes Bild.</summary>
        public void DrawBody(Surface s, bool active)
        {
            int r = T.Radius.M, bar = T.Size.TitleBar;

            // Titelleiste und Inhalt: erst die ganze Form in Leistenfarbe, dann der Inhalt darüber.
            s.FillRoundRect(X, Y, Width, Height, r, T.Color.TitleBar);
            s.FillRoundRect(X, Y + bar, Width, Height - bar, r, Background);
            s.FillRect(X, Y + bar, Width, r, Background);
            s.FillRect(X, Y + bar - 1, Width, 1, T.Color.Separator);
            s.StrokeRoundRect(X, Y, Width, Height, r, T.Color.Border);

            int cy = Y + bar / 2;
            s.FillCircle(ControlX(0) + T.Size.Control / 2, cy, T.Size.Control, active ? T.Color.Close : T.Color.ControlInactive);
            s.FillCircle(ControlX(1) + T.Size.Control / 2, cy, T.Size.Control, active ? T.Color.Minimize : T.Color.ControlInactive);
            s.FillCircle(ControlX(2) + T.Size.Control / 2, cy, T.Size.Control, active && CanZoom ? T.Color.Zoom : T.Color.ControlInactive);
            s.DrawTextCentered(Fonts.Strong, Title, X + Width / 2, Y + (bar - Fonts.Strong.LineHeight) / 2,
                active ? T.Color.TextPrimary : T.Color.TextTertiary);

            s.SetClip(X + 1, Y + bar, Width - 2, Height - bar - 1);
            DrawContent(s, X, Y + bar, Width, Height - bar);
            s.ResetClip();
        }
    }
}
