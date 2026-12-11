// ---------------------------------------------------------------------------
// CardWindow.Backdrop.cs  ·  text/art halos, the backdrop colour resolution and the cover blur.
// ---------------------------------------------------------------------------
// ---------------------------------------------------------------------------
// CardWindow.cs
//
/// The desktop card itself: one always-on-top, click-through-where-empty window that
/// paints the artwork, the single lyric line, the progress bar and the three transport
/// buttons. Also owns the right-click menu, the drag/scale gestures and the idle states.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace Amc
{
    public partial class CardWindow : Window
    {
        static DropShadowEffect TextHalo()
        {
            return new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 11,
                ShadowDepth = 0,
                Opacity = 0.85
            };
        }

        static DropShadowEffect ArtHalo()
        {
            return new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 7,
                ShadowDepth = 4,
                Direction = 45,
                Opacity = 0.55
            };
        }

        /// <summary>
        /// Paint the card in one of two modes: transparent (no panel, text and artwork carry their
        /// own shadows) or shaded (panel with a gradient derived from the artwork's average colour).
        /// Only brushes change here - sizes and paddings stay identical so switching never reflows.
        /// </summary>
        /// <summary>Re-applies background + effects after a look change (settings panel).</summary>
        public void ApplyBackdropNow()
        {
            ApplyBackdrop();
        }

        /// <summary>
        /// The panel brush. Three sources (config BgSource):
        /// <list type="bullet">
        /// <item>"art" (default) - the cover's average colour blending into the far end, exactly
        /// the gradient the card has always drawn; BgFollow scales how much of the cover colour
        /// survives (0 = BgColor only).</item>
        /// <item>"solid" - BgColor alone.</item>
        /// <item>"gradient" - BgColor to BgGradColor at BgGradAngle.</item>
        /// </list>
        /// BgOpacity replaces the old hard-coded alpha 238, so the defaults reproduce the
        /// previous brushes byte for byte.
        /// </summary>
        Brush BgBrush()
        {
            double a = Math.Max(0.0, Math.Min(1.0, _cfg.BgOpacity));
            byte alpha = (byte)Math.Round(255 * a);
            Color baseC = HexOr(_cfg.BgColor, Color.FromRgb(18, 18, 21));
            Color endC = HexOr(_cfg.BgGradColor, Color.FromRgb(12, 12, 15));
            string src = _cfg.BgSource ?? "art";

            if (src == "solid")
                return new SolidColorBrush(Color.FromArgb(alpha, baseC.R, baseC.G, baseC.B));

            Color from = baseC, to = endC;
            if (src != "gradient")
            {
                double f = Math.Max(0.0, Math.Min(1.0, _cfg.BgFollow));
                if (!_hasArtBg || f <= 0.001)
                    return new SolidColorBrush(Color.FromArgb(alpha, baseC.R, baseC.G, baseC.B));
                Color art = Color.FromRgb(_artBg.R, _artBg.G, _artBg.B);
                from = Mix(baseC, art, f);
                to = Mix(baseC, endC, f);
            }

            return new LinearGradientBrush(
                Color.FromArgb(alpha, from.R, from.G, from.B),
                Color.FromArgb(alpha, to.R, to.G, to.B),
                _cfg.BgGradAngle);
        }

        static Color HexOr(string hex, Color fallback)
        {
            Color? c = TryHex(hex);
            return c.HasValue ? Color.FromRgb(c.Value.R, c.Value.G, c.Value.B) : fallback;
        }

        static Color Mix(Color a, Color b, double t)
        {
            return Color.FromRgb(
                (byte)Math.Round(a.R + (b.R - a.R) * t),
                (byte)Math.Round(a.G + (b.G - a.G) * t),
                (byte)Math.Round(a.B + (b.B - a.B) * t));
        }

        void ApplyBackdrop()
        {
            if (_cfg.ClearBg)
            {
                // null brushes => empty areas are not hit-testable, so desktop clicks pass through
                Background = null;
                _card.Background = null;
                // keep BorderThickness at 1 here: it is a layout property, dropping it to 0
                // would shift the inner content (and the card height) when the option is toggled
                _card.BorderBrush = null;
                if (_outline != null) _outline.BorderBrush = null;
                _shadowHost.Effect = null;
                // halo goes on the static host, not on _artEllipse: the ellipse carries the
                // spin transform, so an effect there would rotate the shadow with the cover
                _artEllipse.Effect = null;
                _artHost.Effect = null;   // the glow is gone: it bled over the neighbouring text

                // Only the cover keeps a shadow by default (see ArtHalo). TextShadow is the
                // opt-in exception for light wallpapers, where white text without it vanishes.
                var th = _cfg.TextShadow ? TextHalo() : null;
                _title.Effect = th;
                _lyric.Effect = th;
                _controls.Effect = th;
                _barTrack.Background = BarTrackBrush();
            }
            else
            {
                Background = null;
                _card.BorderBrush = null;   // the stroke lives on _outline (see BuildUi)
                if (_outline != null)
                {
                    double r = Math.Max(0, Math.Min(40, _cfg.BgRadius));
                    _outline.CornerRadius = new CornerRadius(r);
                    _outline.BorderThickness = new Thickness(_cfg.BgBorder ? Math.Max(1.0, Math.Min(4.0, _cfg.BgBorderWidth)) : 0);
                    _outline.BorderBrush = _cfg.BgBorder ? White(0.10) : null;
                }
                _shadowHost.Effect = null;
                _artEllipse.Effect = null;
                _artHost.Effect = null;   // the glow is gone: it bled over the neighbouring text
                _card.Background = BgBrush();
                _card.CornerRadius = new CornerRadius(Math.Max(0, Math.Min(40, _cfg.BgRadius)));

                _title.Effect = null;
                _lyric.Effect = null;

                _controls.Effect = null;
                _barTrack.Background = BarTrackBrush();
            }
        }

        /// <summary>
        /// Gaussian blur baked into the cover bitmap, not an effect on the ellipse: an element-level
        /// BlurEffect softens the disc's own edge, and the ring around it then frames a faded blob.
        /// Blurring the pixels keeps the sleeve's silhouette (and the ring) exactly as it was.
        /// The image is tiled 3x3 while blurring so the rim does not fade into transparency.
        /// </summary>
        static BitmapSource BlurImage(BitmapSource src, double radius)
        {
            int w = src.PixelWidth, h = src.PixelHeight;
            int m = (int)Math.Ceiling(radius * 3.0);
            var dv = new DrawingVisual();
            dv.Effect = new BlurEffect { Radius = radius, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Quality };
            using (DrawingContext dc = dv.RenderOpen())
            {
                for (int y = -1; y <= 1; y++)
                    for (int x = -1; x <= 1; x++)
                        dc.DrawImage(src, new Rect(m + x * w, m + y * h, w, h));
            }
            var rtb = new RenderTargetBitmap(w + m * 2, h + m * 2, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var crop = new CroppedBitmap(rtb, new Int32Rect(m, m, w, h));
            crop.Freeze();
            return crop;
        }
    }
}
