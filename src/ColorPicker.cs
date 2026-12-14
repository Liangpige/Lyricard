// ---------------------------------------------------------------------------
// ColorPicker.cs  ·  the pure colour maths behind the full-page picker.
//
// No WPF controls here on purpose: smoke.cs loads the built exe by reflection and
// checks the round-trips, so everything in this file is plain static functions.
// The HSV square is a WriteableBitmap built once per hue and scanned out by hand:
// a XAML gradient trick cannot give a real saturation/value square, and rebuilding
// an Image source on every mouse move is what makes pickers feel heavy.
// ---------------------------------------------------------------------------
using System;
using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Amc
{
    public static class ColorPicker
    {
        /// <summary>RGB (each 0..1) to HSV: h 0..360, s 0..1, v 0..1.</summary>
        public static void RgbToHsv(double r, double g, double b, out double h, out double s, out double v)
        {
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            double d = max - min;
            v = max;
            s = max <= 0.0 ? 0.0 : d / max;
            if (d <= 0.0) { h = 0.0; return; }
            if (max == r) h = 60.0 * (((g - b) / d) % 6.0);
            else if (max == g) h = 60.0 * ((b - r) / d + 2.0);
            else h = 60.0 * ((r - g) / d + 4.0);
            if (h < 0.0) h += 360.0;
        }

        /// <summary>HSV (h 0..360, s/v 0..1) to RGB, each 0..1.</summary>
        public static void HsvToRgb(double h, double s, double v, out double r, out double g, out double b)
        {
            h = ((h % 360.0) + 360.0) % 360.0;
            s = Math.Max(0.0, Math.Min(1.0, s));
            v = Math.Max(0.0, Math.Min(1.0, v));
            double c = v * s;
            double x = c * (1.0 - Math.Abs(((h / 60.0) % 2.0) - 1.0));
            double m = v - c;
            double r1 = 0, g1 = 0, b1 = 0;
            if (h < 60) { r1 = c; g1 = x; }
            else if (h < 120) { r1 = x; g1 = c; }
            else if (h < 180) { g1 = c; b1 = x; }
            else if (h < 240) { g1 = x; b1 = c; }
            else if (h < 300) { r1 = x; b1 = c; }
            else { r1 = c; b1 = x; }
            r = r1 + m; g = g1 + m; b = b1 + m;
        }

        /// <summary>HSV to a WPF colour with the given alpha (0..255).</summary>
        public static Color FromHsv(double h, double s, double v, int a)
        {
            double r, g, b;
            HsvToRgb(h, s, v, out r, out g, out b);
            return Color.FromArgb((byte)Clamp(a, 0, 255),
                (byte)Math.Round(Clamp(r, 0, 1) * 255.0),
                (byte)Math.Round(Clamp(g, 0, 1) * 255.0),
                (byte)Math.Round(Clamp(b, 0, 1) * 255.0));
        }

        public static double Clamp(double x, double lo, double hi)
        {
            return x < lo ? lo : (x > hi ? hi : x);
        }

        /// <summary>
        /// Accepts #RRGGBB, #AARRGGBB, RRGGBB, AARRGGBB (leading '#' optional, case
        /// insensitive). Six digits get an opaque alpha, matching TryHex everywhere else
        /// in the app; anything else fails so the caller can keep the previous colour.
        /// </summary>
        public static bool ParseHex(string text, out Color c)
        {
            c = Colors.White;
            if (text == null) return false;
            string s = text.Trim();
            if (s.StartsWith("#")) s = s.Substring(1);
            if (s.Length != 6 && s.Length != 8) return false;
            uint n;
            if (!uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n)) return false;
            if (s.Length == 6) n |= 0xFF000000u;
            c = Color.FromArgb((byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n);
            return true;
        }

        /// <summary>#RRGGBBAA-free format the app already uses: "#AARRGGBB" with alpha, "#RRGGBB" without.</summary>
        public static string FormatHex(Color c, bool withAlpha)
        {
            return withAlpha
                ? "#" + c.A.ToString("X2") + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2")
                : "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }

        /// <summary>
        /// Paint the saturation/value square for one hue into an existing BGRA bitmap:
        /// x is saturation 0..1 (left to right), y is value 1..0 (top bright, bottom black).
        /// Called once per hue change; the buffer is reused, never reallocated.
        /// </summary>
        public static void FillSquare(WriteableBitmap bmp, double hue)
        {
            if (bmp == null) return;
            int w = bmp.PixelWidth, h = bmp.PixelHeight;
            int stride = w * 4;
            byte[] px = new byte[stride * h];
            double r = 0, g = 0, b = 0;
            for (int y = 0; y < h; y++)
            {
                double v = h <= 1 ? 0.0 : 1.0 - (double)y / (h - 1);
                int row = y * stride;
                for (int x = 0; x < w; x++)
                {
                    double s = w <= 1 ? 0.0 : (double)x / (w - 1);
                    HsvToRgb(hue, s, v, out r, out g, out b);
                    int i = row + x * 4;
                    px[i] = (byte)Math.Round(b * 255.0);
                    px[i + 1] = (byte)Math.Round(g * 255.0);
                    px[i + 2] = (byte)Math.Round(r * 255.0);
                    px[i + 3] = 255;
                }
            }
            bmp.WritePixels(new System.Windows.Int32Rect(0, 0, w, h), px, stride, 0);
        }
    }
}
