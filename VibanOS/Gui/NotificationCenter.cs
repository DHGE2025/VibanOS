using System.Collections.Generic;
using VibanOS.Core;
using VibanOS.FileSystem;
using VibanOS.Graphics;
using VibanOS.Platform;
using T = VibanOS.Design.Tokens;

namespace VibanOS.Gui
{
    /// <summary>
    /// Zeichnet die Mitteilungen aus Core/Notifications (VIB-34): neue gleiten oben rechts herein, stapeln sich und gehen nach
    /// einigen Sekunden von selbst. Ein Klick auf die Uhr öffnet die Mitteilungszentrale mit den letzten.
    /// Kein Fenster, sondern ein Overlay: Desktop reicht Uhr, Klicks und Zeichnen durch.
    /// </summary>
    internal class NotificationCenter
    {
        /// <summary>So viele Mitteilungen stehen höchstens zugleich auf dem Schreibtisch. Kommt eine mehr, geht die älteste früher.</summary>
        public const int MaxBanners = 3;

        private const int TextLines = 2;        // mehr Text wird gekürzt
        private const long DiskInterval = 300000; // so oft wird der freie Platz geprüft (ms), der FAT-Treiber liest dafür die ganze Belegungstabelle
        private const int HeaderHeight = T.Size.Field + T.Space.S;

        private class Banner
        {
            public Notification Item;
            public Surface Still;       // Standbild für die Bewegung, wie bei Transition
            public long Start, Leaving = -1, Moved;
            public int FromY, ToY;      // rückt ab Moved von FromY nach ToY
        }

        private readonly List<Banner> banners = new List<Banner>(); // die neueste vorn, die steht oben
        private int seen;               // bis zu dieser Nummer sind alle schon gezeigt
        private long now, nextDisk;

        /// <summary>Ist die Mitteilungszentrale offen?</summary>
        public bool IsOpen { get; private set; }

        /// <summary>Wie viele Mitteilungen gerade auf dem Schreibtisch stehen, gehende mitgezählt.</summary>
        public int Count { get { return banners.Count; } }

        public void Toggle()
        {
            IsOpen = !IsOpen;
            if (IsOpen) banners.Clear(); // sie stehen jetzt in der Zentrale
            OS.Changed = true;
        }

        public void Close()
        {
            if (IsOpen) OS.Changed = true;
            IsOpen = false;
        }

        /// <summary>Anmeldung oder Sperre: nichts zeigen. Was in der Zeit ankommt, steht danach nur in der Zentrale.</summary>
        public void Hide()
        {
            IsOpen = false;
            banners.Clear();
            seen = Newest();
            nextDisk = 0; // nach der Anmeldung gleich einmal prüfen
        }

        private static int Newest()
        {
            int n = Notifications.Items.Count;
            return n > 0 ? Notifications.Items[n - 1].Number : 0;
        }

        /// <summary>Einmal je Bild. true: Es muss neu gezeichnet werden.</summary>
        public bool Tick(long ms)
        {
            now = ms;
            if (Vfs.Available && now >= nextDisk)
            {
                nextDisk = now + DiskInterval;
                ulong total, free;
                if (Hardware.DiskSpace(out total, out free)) Notifications.CheckDisk(total, free);
            }
            bool changed = false;
            for (int i = 0; i < Notifications.Items.Count; i++)
            {
                Notification n = Notifications.Items[i];
                if (n.Number <= seen) continue;
                seen = n.Number;
                if (!Notifications.Visible(n)) continue;
                changed = true;
                if (!IsOpen) Add(n);
            }
            int staying = 0;
            for (int i = 0; i < banners.Count; i++)
            {
                Banner b = banners[i];
                // Auch nach einem Nutzerwechsel mit su bleibt keine fremde Mitteilung stehen.
                if (!Notifications.Visible(b.Item)) { banners.RemoveAt(i--); changed = true; continue; }
                // Kommen mehr auf einmal, als Platz haben (memdemo), erscheinen die überzähligen gar nicht erst.
                if (b.Start == now && staying >= MaxBanners) { banners.RemoveAt(i--); continue; }
                if (b.Leaving < 0 && (staying >= MaxBanners || now - b.Start >= T.Motion.Notify + T.Motion.NotifyStay)) b.Leaving = now;
                if (b.Leaving < 0) staying++;
                else if (now - b.Leaving >= T.Motion.Notify) { banners.RemoveAt(i--); changed = true; continue; }
                if (Moving(b)) changed = true;
                // Das Bild nach dem Ende der Bewegung zeichnet das Banner scharf und an seinem Platz.
                else if (b.Still != null) { b.Still = null; changed = true; }
            }
            Arrange();
            return changed;
        }

        private void Add(Notification n)
        {
            Banner b = new Banner { Item = n, Start = now, Moved = now - T.Motion.Notify, FromY = Top, ToY = Top };
            banners.Insert(0, b);
            if (banners.Count > 2 * MaxBanners) banners.RemoveAt(banners.Count - 1); // ein Schwall auf einmal
        }

        private static int Top { get { return T.Size.MenuBar + T.Space.S; } }

        // Die Übrigen rücken auf, sobald eine kommt oder geht. Gehende behalten ihren Platz.
        private void Arrange()
        {
            int y = Top;
            for (int i = 0; i < banners.Count; i++)
            {
                Banner b = banners[i];
                if (b.Leaving >= 0) continue;
                if (b.ToY != y)
                {
                    b.FromY = YOf(b);
                    b.ToY = y;
                    b.Moved = now;
                    OS.Changed = true;
                }
                y += HeightOf(b.Item) + T.Space.S;
            }
        }

        private bool Moving(Banner b)
        {
            return b.Leaving >= 0 || now - b.Start < T.Motion.Notify || now - b.Moved < T.Motion.Notify;
        }

        // Fortschritt 0..1 einer Bewegung, bremst sanft ab wie das Öffnen eines Fensters (Transition).
        private float Eased(long start)
        {
            float t = (float)(now - start) / T.Motion.Notify;
            return t <= 0 ? 0 : t >= 1 ? 1 : 1 - (1 - t) * (1 - t) * (1 - t);
        }

        private int YOf(Banner b) { return b.FromY + (int)((b.ToY - b.FromY) * Eased(b.Moved)); }

        private static int XOf(int screenWidth) { return screenWidth - T.Size.Notification - T.Space.S; }

        /// <summary>Liegt hier eine Mitteilung oder die offene Zentrale?</summary>
        public bool Covers(int x, int y, int screenWidth, int bottom)
        {
            int left = XOf(screenWidth);
            if (x < left || x >= left + T.Size.Notification) return false;
            if (IsOpen) return y >= Top && y < Top + PanelHeight(bottom);
            return BannerAt(y) != null;
        }

        private Banner BannerAt(int y)
        {
            for (int i = 0; i < banners.Count; i++)
            {
                int top = YOf(banners[i]);
                if (banners[i].Leaving < 0 && y >= top && y < top + HeightOf(banners[i].Item)) return banners[i];
            }
            return null;
        }

        /// <summary>
        /// Ein Klick auf den Schreibtisch. true: Er ist verbraucht. Auf einer Mitteilung schickt er sie weg, neben der offenen
        /// Zentrale schließt er sie.
        /// </summary>
        public bool OnClick(int x, int y, int screenWidth, int bottom)
        {
            bool inside = Covers(x, y, screenWidth, bottom);
            if (IsOpen)
            {
                if (!inside) Close();
                return true;
            }
            if (!inside) return false;
            BannerAt(y).Leaving = now;
            OS.Changed = true;
            return true;
        }

        public void Draw(Surface s, int bottom)
        {
            if (IsOpen) { DrawPanel(s, bottom); return; }
            // Von hinten: Die neueste gleitet über die, die ihr noch Platz machen.
            for (int i = banners.Count - 1; i >= 0; i--)
            {
                Banner b = banners[i];
                int width = T.Size.Notification, height = HeightOf(b.Item), x = XOf(s.Width), y = YOf(b);
                float shown = b.Leaving >= 0 ? 1 - Eased(b.Leaving) : Eased(b.Start);
                int alpha = (int)(255 * shown);
                x += (int)((s.Width - x) * (1 - shown));
                s.Shadow(x, y, width, height, T.Radius.M, T.Shadow.DockBlur, T.Shadow.DockOffset, T.Shadow.DockAlpha * alpha / 255, T.Color.Shadow);
                if (!Moving(b)) { DrawBanner(s, b.Item, x, y, height); continue; }
                if (b.Still == null)
                {
                    b.Still = new Surface(width, height);
                    DrawBanner(b.Still, b.Item, 0, 0, height);
                }
                s.DrawScaled(b.Still, x, y, width, height, T.Radius.M, alpha);
            }
        }

        private static void DrawBanner(Surface s, Notification n, int x, int y, int height)
        {
            s.FillRoundRect(x, y, T.Size.Notification, height, T.Radius.M, T.Color.TitleBar);
            s.StrokeRoundRect(x, y, T.Size.Notification, height, T.Radius.M, T.Color.Border);
            DrawItem(s, n, x, y);
        }

        // Titel und Uhrzeit, darunter der Text: gleich auf dem Schreibtisch und in der Zentrale.
        private static void DrawItem(Surface s, Notification n, int x, int y)
        {
            int left = x + T.Space.M, right = x + T.Size.Notification - T.Space.M;
            y += T.Space.M;
            string time = Text.Time(n.Time);
            int timeWidth = Fonts.Caption.Measure(time);
            s.DrawText(Fonts.Strong, ActivityWindow.Fit(Fonts.Strong, n.Title, right - left - timeWidth - T.Space.S), left, y, T.Color.TextPrimary);
            s.DrawText(Fonts.Caption, time, right - timeWidth, y + (Fonts.Strong.LineHeight - Fonts.Caption.LineHeight) / 2, T.Color.TextSecondary);
            y += Fonts.Strong.LineHeight;
            List<string> lines = Lines(n);
            for (int i = 0; i < lines.Count; i++)
                s.DrawText(Fonts.Body, lines[i], left, y + i * Fonts.Body.LineHeight, T.Color.TextSecondary);
        }

        private static List<string> Lines(Notification n)
        {
            int width = T.Size.Notification - 2 * T.Space.M;
            List<string> lines = FilesWindow.Wrap(Fonts.Body, n.Text, width);
            while (lines.Count > TextLines)
            {
                lines[TextLines - 1] += " " + lines[TextLines];
                lines.RemoveAt(TextLines);
            }
            for (int i = 0; i < lines.Count; i++) lines[i] = ActivityWindow.Fit(Fonts.Body, lines[i], width);
            return lines;
        }

        private static int HeightOf(Notification n)
        {
            return 2 * T.Space.M + Fonts.Strong.LineHeight + Lines(n).Count * Fonts.Body.LineHeight;
        }

        // Die letzten Mitteilungen des angemeldeten Nutzers, die neueste oben, so viele über bottom passen.
        private static List<Notification> Listed(int bottom, out int height)
        {
            List<Notification> list = new List<Notification>();
            height = HeaderHeight;
            for (int i = Notifications.Items.Count - 1; i >= 0; i--)
            {
                Notification n = Notifications.Items[i];
                if (!Notifications.Visible(n)) continue;
                int h = HeightOf(n);
                if (Top + height + h > bottom) break;
                list.Add(n);
                height += h;
            }
            if (list.Count == 0) height += T.Size.Field + T.Space.S;
            return list;
        }

        private static int PanelHeight(int bottom)
        {
            int height;
            Listed(bottom, out height);
            return height;
        }

        private static void DrawPanel(Surface s, int bottom)
        {
            int height, x = XOf(s.Width), y = Top, width = T.Size.Notification;
            List<Notification> list = Listed(bottom, out height);
            s.Shadow(x, y, width, height, T.Radius.M, T.Shadow.WindowBlur, T.Shadow.WindowOffset, T.Shadow.WindowAlpha, T.Color.Shadow);
            s.FillRoundRect(x, y, width, height, T.Radius.M, T.Color.TitleBar);
            s.StrokeRoundRect(x, y, width, height, T.Radius.M, T.Color.Border);
            s.DrawText(Fonts.Caption, "MITTEILUNGEN", x + T.Space.M, y + (HeaderHeight - Fonts.Caption.LineHeight) / 2, T.Color.TextSecondary);
            y += HeaderHeight;
            if (list.Count == 0)
                s.DrawTextCentered(Fonts.Body, "Keine Mitteilungen", x + width / 2, y + (T.Size.Field - Fonts.Body.LineHeight) / 2, T.Color.TextTertiary);
            for (int i = 0; i < list.Count; i++)
            {
                s.FillRect(x + T.Space.M, y, width - 2 * T.Space.M, 1, T.Color.Separator);
                DrawItem(s, list[i], x, y);
                y += HeightOf(list[i]);
            }
        }
    }
}
