using System;
using VibanOS.Core;
using VibanOS.Graphics;
using T = VibanOS.Design.Tokens;

namespace VibanOS.Gui
{
    /// <summary>Hintergrundbilder aus sanften Farbverläufen. Die Vorschau nutzt dieselbe Zeichnung.</summary>
    public static class Wallpaper
    {
        private const int CellShift = 3;
        private const int Cell = 1 << CellShift; // Der Verlauf wird in 1/8 Auflösung berechnet und dann weich vergrößert.

        // Streumuster (Bayer 4x4). Verteilt den Rundungsfehler, damit im Verlauf keine Streifen entstehen.
        private static readonly int[] Dither = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

        private static readonly uint[] Dusk = { T.Color.WallBase1, T.Color.WallBase2, T.Color.WallBlob1, T.Color.WallBlob2, T.Color.WallBlob3, T.Color.WallBlob4 };
        private static readonly uint[] Aurora = { T.Color.AuroraBase1, T.Color.AuroraBase2, T.Color.AuroraBlob1, T.Color.AuroraBlob2, T.Color.AuroraBlob3, T.Color.AuroraBlob4 };
        private static readonly uint[] Ocean = { T.Color.OceanBase1, T.Color.OceanBase2, T.Color.OceanBlob1, T.Color.OceanBlob2, T.Color.OceanBlob3, T.Color.OceanBlob4 };

        public static void Render(Surface target, WallpaperStyle style = WallpaperStyle.Abendrot)
        {
            uint[] colors = Dusk;
            if (style == WallpaperStyle.Nordlicht) colors = Aurora;
            else if (style == WallpaperStyle.Tiefsee) colors = Ocean;
            // Nur bei einem Wechsel des Motivs oder der Auflösung neu berechnen.
            // Gerechnet wird in echten Pixeln, bei Retina (Scale 2) also mit doppelt so großen Zellen.
            int width = target.PixelWidth, height = target.PixelHeight, cell = Cell * target.Scale;
            int lw = width / cell + 2, lh = height / cell + 2;
            float aspect = width / (float)height;
            int[] low = new int[lw * lh * 3]; // je Zelle R, G, B mit 8 Nachkommabits
            float[] c = new float[3];
            for (int j = 0; j < lh; j++)
            {
                for (int i = 0; i < lw; i++)
                {
                    float u = i * cell / (float)width, v = j * cell / (float)height;
                    c[0] = c[1] = c[2] = 0;
                    Blend(c, colors[0], 1);
                    Blend(c, colors[1], v > 1 ? 1 : v);
                    Blend(c, colors[2], Blob(u, v, aspect, 0.18f, 0.20f, 0.75f) * 0.85f);
                    Blend(c, colors[5], Blob(u, v, aspect, 0.78f, 0.05f, 0.60f) * 0.70f);
                    Blend(c, colors[3], Blob(u, v, aspect, 0.72f, 0.80f, 0.70f) * 0.90f);
                    Blend(c, colors[4], Blob(u, v, aspect, 1.00f, 1.05f, 0.50f) * 0.95f);
                    for (int k = 0; k < 3; k++) low[(j * lw + i) * 3 + k] = (int)(c[k] * 256);
                }
            }

            int stride = lw * 3;
            int divisionShift = 2 * (CellShift + (target.Scale == 2 ? 1 : 0));
            int[] row = new int[stride];
            for (int y = 0; y < height; y++)
            {
                int upper = y / cell * stride, lower = upper + stride;
                int ty = y % cell;
                // Erst die Stützpunkte der Zeile senkrecht mischen, noch ohne zu runden.
                for (int i = 0; i < stride; i++)
                    row[i] = low[upper + i] * (cell - ty) + low[lower + i] * ty;

                int pixel = y * width;
                int ditherRow = (y & 3) * 4;
                for (int x = 0, i = 0; x < width; i += 3)
                {
                    // Zwischen zwei Stützpunkten wächst jeder Kanal pro Pixel um denselben Betrag.
                    int red = row[i] * cell, green = row[i + 1] * cell, blue = row[i + 2] * cell;
                    int dr = row[i + 3] - row[i];
                    int dg = row[i + 4] - row[i + 1];
                    int db = row[i + 5] - row[i + 2];
                    int end = Math.Min(x + cell, width);
                    for (; x < end; x++)
                    {
                        int noise = Dither[ditherRow + (x & 3)] * 16;
                        int r = ((red >> divisionShift) + noise) >> 8;
                        int g = ((green >> divisionShift) + noise) >> 8;
                        int b = ((blue >> divisionShift) + noise) >> 8;
                        target.Pixels[pixel++] = (byte.MaxValue << 24) | (r << 16) | (g << 8) | b;
                        red += dr;
                        green += dg;
                        blue += db;
                    }
                }
            }
        }

        // Mischt eine Farbe mit Anteil t (0–1) in c (R, G, B).
        private static void Blend(float[] c, uint color, float t)
        {
            c[0] += (((color >> 16) & 255) - c[0]) * t;
            c[1] += (((color >> 8) & 255) - c[1]) * t;
            c[2] += ((color & 255) - c[2]) * t;
        }

        // Stärke (0–1) eines weichen Farbflecks an der Stelle (u, v). Mitte und Radius in Bildhöhen.
        private static float Blob(float u, float v, float aspect, float cx, float cy, float radius)
        {
            float du = (u - cx) * aspect, dv = v - cy;
            float d = (float)Math.Sqrt(du * du + dv * dv) / radius;
            if (d >= 1) return 0;
            float t = 1 - d;
            return t * t * (3 - 2 * t);
        }
    }
}
