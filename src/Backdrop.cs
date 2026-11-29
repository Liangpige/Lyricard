using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;

namespace Amc
{
    /// <summary>
    /// Decides whether the card is sitting on a light or a dark backdrop.
    ///
    /// The card is a layered, per-pixel transparent window, so "what is behind me" cannot be asked
    /// for directly. Reading the wallpaper file is the cheap answer, but it is wrong the moment the
    /// card floats over a window instead of the desktop. This class therefore measures a 6 px ring
    /// just outside the card: that ring is the actual pixels the user sees around the card, covers
    /// wallpapers and windows alike, and never includes the card itself.
    /// </summary>
    static class Backdrop
    {
        public const int Ring = 6;

        // sRGB luminance (0 = black, 1 = white). Two thresholds give the flip some hysteresis so a
        // gradient sitting exactly on the boundary cannot strobe the colours every sample.
        const double FlipToBright = 0.55;
        const double FlipToDark = 0.47;

        /// <summary>Last verdict. False (dark) until the first sample lands.</summary>
        public static bool Bright { get; private set; }

        /// <summary>Last measured luminance, 0..1; -1 when nothing could be sampled yet.</summary>
        public static double Luminance { get; private set; }

        static bool _sampled;

        /// <summary>
        /// Samples the ring around the given device-pixel rectangle.
        /// Returns true when the verdict changed; false when it did not or nothing was measurable.
        /// </summary>
        public static bool Poll(int left, int top, int width, int height)
        {
            double lum = Measure(left, top, width, height);
            if (lum < 0.0) return false;

            Luminance = lum;
            bool now = !_sampled || (Bright ? lum >= FlipToDark : lum > FlipToBright);
            bool flipped = !_sampled || now != Bright;
            Bright = now;
            _sampled = true;
            return flipped;
        }

        /// <summary>Forgets the cached verdict (new card window, or the option was just switched on).</summary>
        public static void Reset()
        {
            _sampled = false;
            Luminance = -1.0;
        }

        /// <summary>Average luminance of the ring, or -1 when no pixel of it was on screen.</summary>
        static double Measure(int left, int top, int width, int height)
        {
            if (width <= 0 || height <= 0) return -1.0;

            double sum = 0.0;
            long count = 0;

            // top and bottom get the full width; the side strips skip the corners already counted
            sum += Strip(left, top - Ring, width, Ring, ref count);
            sum += Strip(left, top + height, width, Ring, ref count);
            sum += Strip(left - Ring, top, Ring, height, ref count);
            sum += Strip(left + width, top, Ring, height, ref count);

            return count == 0 ? -1.0 : sum / count;
        }

        /// <summary>Sums the luminance of one ring strip, clipping it to the virtual screen.</summary>
        static double Strip(int x, int y, int w, int h, ref long count)
        {
            int x0 = Math.Max(x, (int)SystemParameters.VirtualScreenLeft);
            int y0 = Math.Max(y, (int)SystemParameters.VirtualScreenTop);
            int x1 = Math.Min(x + w, (int)(SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth));
            int y1 = Math.Min(y + h, (int)(SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight));
            int ww = x1 - x0, hh = y1 - y0;
            if (ww <= 0 || hh <= 0) return 0.0;

            double sum = 0.0;
            try
            {
                using (var bmp = new Bitmap(ww, hh, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                        g.CopyFromScreen(x0, y0, 0, 0, new System.Drawing.Size(ww, hh), CopyPixelOperation.SourceCopy);

                    BitmapData data = bmp.LockBits(new Rectangle(0, 0, ww, hh), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        int stride = data.Stride;
                        var row = new int[stride / 4];
                        for (int yy = 0; yy < hh; yy++)
                        {
                            Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + (long)yy * stride), row, 0, row.Length);
                            for (int xx = 0; xx < ww; xx++)
                            {
                                int p = row[xx];
                                int b = p & 0xFF, gg = (p >> 8) & 0xFF, r = (p >> 16) & 0xFF;
                                sum += (0.2126 * r + 0.7152 * gg + 0.0722 * b) / 255.0;
                            }
                        }
                        count += (long)ww * hh;
                    }
                    finally
                    {
                        bmp.UnlockBits(data);
                    }
                }
            }
            catch
            {
                // a locked screen or a rectangle that vanished mid-sample just means "no data"
                return 0.0;
            }
            return sum;
        }
    }
}
