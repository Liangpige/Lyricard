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
            // The first sample has no previous side to hold on to, so it takes the plain midpoint:
            // waiting for the hysteresis band would paint the card in the wrong colour first.
            bool now = _sampled ? (Bright ? lum >= FlipToDark : lum > FlipToBright) : lum > 0.5;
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
        ///
        /// One screen capture covers the whole ring: a GDI BitBlt costs ~5 ms no matter how small
        /// the rectangle is, so four strips cost four times more than one box.
        static double Measure(int left, int top, int width, int height)
        {
            if (width <= 0 || height <= 0) return -1.0;

            int x = left - Ring, y = top - Ring;
            int w = width + Ring * 2, h = height + Ring * 2;
            int vsLeft = (int)SystemParameters.VirtualScreenLeft;
            int vsTop = (int)SystemParameters.VirtualScreenTop;
            int x0 = Math.Max(x, vsLeft);
            int y0 = Math.Max(y, vsTop);
            int x1 = Math.Min(x + w, vsLeft + (int)SystemParameters.VirtualScreenWidth);
            int y1 = Math.Min(y + h, vsTop + (int)SystemParameters.VirtualScreenHeight);
            int cw = x1 - x0, ch = y1 - y0;
            if (cw <= 0 || ch <= 0) return -1.0;

            // The card inside the capture: every pixel outside this rectangle is backdrop.
            int cl = left - x0, ct = top - y0, cr = cl + width, cb = ct + height;

            double sum = 0.0;
            long count = 0;
            try
            {
                EnsureSurface(cw, ch);
                _graphics.CopyFromScreen(x0, y0, 0, 0, new System.Drawing.Size(cw, ch), CopyPixelOperation.SourceCopy);

                BitmapData data = _surface.LockBits(new Rectangle(0, 0, cw, ch), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    int stride = data.Stride;
                    var row = new int[stride / 4];
                    for (int yy = 0; yy < ch; yy += Step)
                    {
                        Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + (long)yy * stride), row, 0, row.Length);
                        bool besideCard = yy >= ct && yy < cb;
                        if (!besideCard)         // a full ring row above or below the card
                        {
                            for (int xx = 0; xx < cw; xx += Step) AddPixel(ref sum, ref count, row[xx]);
                            continue;
                        }
                        int skipFrom = Math.Max(cl, 0), skipTo = Math.Min(cr, cw);
                        for (int xx = 0; xx < skipFrom; xx += Step) AddPixel(ref sum, ref count, row[xx]);
                        for (int xx = Math.Max(skipTo, 0); xx < cw; xx += Step) AddPixel(ref sum, ref count, row[xx]);
                    }
                }
                finally
                {
                    _surface.UnlockBits(data);
                }
            }
            catch
            {
                // a locked screen or a rectangle that vanished mid-sample just means "no data"
                return -1.0;
            }
            return count == 0 ? -1.0 : sum / count;
        }

        static void AddPixel(ref double sum, ref long count, int p)
        {
            int b = p & 0xFF, g = (p >> 8) & 0xFF, r = (p >> 16) & 0xFF;
            sum += (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
            count++;
        }

        const int Step = 2;   // every other pixel: 4x less work, the average does not notice

        static Bitmap _surface;
        static Graphics _graphics;

        /// <summary>One reusable capture surface: allocating a Bitmap per sample was pure waste.</summary>
        static void EnsureSurface(int cw, int ch)
        {
            if (_surface != null && _surface.Width >= cw && _surface.Height >= ch) return;
            if (_graphics != null) _graphics.Dispose();
            if (_surface != null) _surface.Dispose();
            _surface = new Bitmap(Math.Max(cw, 16), Math.Max(ch, 16), PixelFormat.Format32bppArgb);
            _graphics = Graphics.FromImage(_surface);
        }
    }
}
