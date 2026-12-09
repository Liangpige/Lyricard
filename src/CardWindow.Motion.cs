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
        // ---------------- entrance / exit motion ----------------
        // Apple-ish: short, no bounce, tiny travel. The card settles into place from its own
        // top-right corner instead of popping in, and leaves with a quicker, quieter fade.

        /// <summary>
        /// Frame-clock driver for the bass shake. Capped at ~60 fps: a 144 Hz panel fires this 144
        /// times a second and the effect cannot use that. The offset stays sub-pixel on purpose --
        /// the card is itself scaled by <c>Scale</c> (0.73 by default), so rounding to whole DIPs
        /// is neither a device pixel nor smooth: it holds the offset for two or three frames and
        /// then jumps, which reads as "stuttering". Text is rasterised at the shifted position while
        /// the spring moves and settles crisp again when it stops.
        /// </summary>
        void OnBassFrame(object sender, EventArgs e)
        {
            if (_reactorTargets == null || _cfg == null) return;

            // Master switch: park every target at its base exactly once and skip the whole
            // engine while it is off. The spectrum thread belongs to the bars/probe too, so it
            // is deliberately not stopped here -- only the matrix work is.
            if (!_cfg.MotionEnabled)
            {
                if (!_motionParked)
                {
                    _motionParked = true;
                    if (_cfg.Reactors != null)
                        for (int i = 0; i < _cfg.Reactors.Count; i++) _cfg.Reactors[i].Reset();
                    _reactorTargets.Apply(null);
                }
                MotionPerf.Frame(0.0);
                return;
            }
            _motionParked = false;

            double now = _bassClock.Elapsed.TotalSeconds;
            double dt = now - _bassLast;
            if (dt < 1.0 / 61.0) { MotionPerf.Frame(0.0); return; }
            _bassLast = now;
            // A stalled frame must not hand the explicit-Euler spring a huge step: at 6 Hz the
            // stiffness is ~1421 and dt above ~1/30 s kicks the card instead of shaking it.
            if (dt > 1.0 / 30.0) dt = 1.0 / 30.0;

            long perfStart = System.Diagnostics.Stopwatch.GetTimestamp();
            ReactorEngine.Step(_cfg.Reactors, dt);
            _reactorTargets.Apply(_cfg.Reactors);
            double perfMs = (System.Diagnostics.Stopwatch.GetTimestamp() - perfStart)
                * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            MotionPerf.Frame(perfMs);

            string log = Environment.GetEnvironmentVariable("AMC_REACTOR_LOG");
            if (log == null) log = Environment.GetEnvironmentVariable("AMC_BASS_LOG");
            string bandLog = Environment.GetEnvironmentVariable("AMC_BAND_LOG");
            if (bandLog == "1" && ((int)(now * 2.0) != (int)((now - dt) * 2.0)) && _cfg.Reactors != null)
            {
                double binHz = AudioSpectrum.BinHz;
                for (int i = 0; i < _cfg.Reactors.Count; i++)
                {
                    Reactor r = _cfg.Reactors[i];
                    LyricsService.Log("band i=" + i
                        + " src=" + r.Source
                        + " lo=" + r.LastLo.ToString("0.##", CultureInfo.InvariantCulture)
                        + " hi=" + r.LastHi.ToString("0.##", CultureInfo.InvariantCulture)
                        + " bin=" + binHz.ToString("0.##", CultureInfo.InvariantCulture)
                        + " rms=" + r.LastRms.ToString("0.00000", CultureInfo.InvariantCulture)
                        + " lvl=" + r.LastLevel.ToString("0.00", CultureInfo.InvariantCulture));
                }
            }

            if (log == "1" && ((int)(now * 10.0) != (int)((now - dt) * 10.0)))
            {
                int rows = _cfg.Reactors == null ? 0 : _cfg.Reactors.Count;
                double first = rows > 0 ? _cfg.Reactors[0].X : 0.0;
                LyricsService.Log("reactor low=" + ReactorEngine.LastLow.ToString("0.00", CultureInfo.InvariantCulture)
                    + " mid=" + ReactorEngine.LastMid.ToString("0.00", CultureInfo.InvariantCulture)
                    + " high=" + ReactorEngine.LastHigh.ToString("0.00", CultureInfo.InvariantCulture)
                    + " rows=" + rows
                    + " x0=" + first.ToString("0.00", CultureInfo.InvariantCulture)
                    + " y=" + _bassShift.Y.ToString("0.00", CultureInfo.InvariantCulture)
                    + " rot=" + _reactorCardRotate.Angle.ToString("0.00", CultureInfo.InvariantCulture));
            }
        }

        void EnsureIntroTransforms()
        {
            if (_inScale != null) return;
            _inScale = new ScaleTransform(1.0, 1.0);
            _inShift = new TranslateTransform(0.0, 0.0);
            // The entrance used to be a RenderTransform, which made WPF stretch the already
            // rasterised card: at 0.965-1.0 the glyph edges came out either smeared (Display mode)
            // or stair-stepped (Ideal mode). A LayoutTransform re-lays the card out at every frame,
            // so the text is rasterised at the size it is actually shown at and stays crisp.
            _card.HorizontalAlignment = HorizontalAlignment.Right;
            _card.VerticalAlignment = VerticalAlignment.Top;
            _card.LayoutTransform = _inScale;
            if (_bassShift == null) _bassShift = new TranslateTransform(0.0, 0.0);
            TransformGroup introGroup = new TransformGroup();
            introGroup.Children.Add(_bassShift);
            // Card rotation carries the whole card (background included) so the matrix target
            // named "card" does not secretly rotate only the text. Pivot is the card centre.
            introGroup.Children.Add(_reactorCardRotate);
            introGroup.Children.Add(_inShift);
            _card.RenderTransform = introGroup;
            if (!_bassHooked)
            {
                _bassHooked = true;
                CompositionTarget.Rendering += OnBassFrame;
                _bassClock.Start();
            }
            _card.RenderTransformOrigin = new Point(0.5, 0.5);

            // The entrance scales _card through a RenderTransform, and WPF rasterises the card
            // once and then stretches that bitmap: while the scale is fractional the glyph edges
            // smear and alias. Display-mode glyphs are snapped to the pixel grid (they survive the
            // stretch far better than the default fractional ones) and HighQuality resampling keeps
            // the 220 ms entrance from turning into stair-steps. Grayscale is explicit because a
            // layered window cannot do ClearType anyway.
            // Ideal (the WPF default) stays the default here: with the LayoutTransform the glyphs are
            // rasterised at their real size, so there is no stretch to compensate for and punctuation
            // spacing stays exact. AMC_TEXT_MODE=display opts into pixel-snapped glyphs for A/B tests.
            string tm = Environment.GetEnvironmentVariable("AMC_TEXT_MODE");
            if (string.Equals(tm, "display", StringComparison.OrdinalIgnoreCase))
                TextOptions.SetTextFormattingMode(_card, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(_card, TextRenderingMode.Grayscale);
            RenderOptions.SetBitmapScalingMode(_card, BitmapScalingMode.HighQuality);
        }

        /// <summary>Debug hook: freeze the intro scale so the stretched state can be screenshotted.</summary>
        static double ForcedIntroScale()
        {
            string s = Environment.GetEnvironmentVariable("AMC_SCALE_TEST");
            if (string.IsNullOrEmpty(s)) return 0.0;
            double v;
            if (double.TryParse(s, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out v) && v > 0.1 && v < 2.0) return v;
            return 0.0;
        }

        void ClearIntroAnimations()
        {
            if (_inScale == null) return;
            _shadowHost.BeginAnimation(UIElement.OpacityProperty, null);
            _inScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _inScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _inShift.BeginAnimation(TranslateTransform.YProperty, null);
        }

        void AnimateCard(double toOpacity, double toShiftY, double toScale, int ms, EventHandler done)
        {
            EnsureIntroTransforms();
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            // EaseOut in both directions: the fade has to leave at once. EaseIn (the old
            // choice for closing) held the card at full opacity for the first half, which is
            // exactly the "slow version" feel.
            var fo = new DoubleAnimation(_shadowHost.Opacity, toOpacity, TimeSpan.FromMilliseconds(ms));
            fo.EasingFunction = ease;
            _shadowHost.BeginAnimation(UIElement.OpacityProperty, fo);

            var fy = new DoubleAnimation(_inShift.Y, toShiftY, TimeSpan.FromMilliseconds(ms));
            fy.EasingFunction = ease;
            _inShift.BeginAnimation(TranslateTransform.YProperty, fy);

            var fs = new DoubleAnimation(_inScale.ScaleX, toScale, TimeSpan.FromMilliseconds(ms));
            fs.EasingFunction = ease;
            if (done != null) fs.Completed += done;
            _inScale.BeginAnimation(ScaleTransform.ScaleXProperty, fs);
            _inScale.BeginAnimation(ScaleTransform.ScaleYProperty, fs.Clone());
        }

        public void ShowAnimated()
        {
            EnsureIntroTransforms();
            _hiding = false;
            ++_visSeq;
            if (!IsVisible)
            {
                ClearIntroAnimations();
                _shadowHost.Opacity = 0.0;
                _inScale.ScaleX = 0.965;
                _inScale.ScaleY = 0.965;
                _inShift.Y = 8.0;
                Show();
                Native.BringToTop(_hwnd);
            }
            double forced = ForcedIntroScale();
            if (forced > 0.0)
            {
                ClearIntroAnimations();
                _shadowHost.Opacity = 1.0;
                _inScale.ScaleX = forced;
                _inScale.ScaleY = forced;
                _inShift.Y = 0.0;
                return;
            }
            AnimateCard(1.0, 0.0, 1.0, 220, null);
        }

        public void HideAnimated()
        {
            if (!IsVisible) return;
            if (_hiding) return;   // already fading out; a second call would restart the tail
            _hiding = true;
            // Freeze whatever the entrance left on screen into the base values first: clearing
            // an animation snaps back to the base, which would make the card vanish instantly.
            var curOp = _shadowHost.Opacity;
            var curSc = _inScale.ScaleX;
            var curY = _inShift.Y;
            ClearIntroAnimations();
            _shadowHost.Opacity = curOp;
            _inScale.ScaleX = curSc;
            _inScale.ScaleY = curSc;
            _inShift.Y = curY;
            var seq = ++_visSeq;
            // Fast and flat on purpose: no vertical drift, only a hair of shrink, done well
            // inside 100 ms. Closing is a user action and should read as instant.
            AnimateCard(0.0, 0.0, 0.988, 70, delegate
            {
                _hiding = false;
                if (seq == _visSeq) Hide();
            });
        }

        /// <summary>Hard character cap for a module: MaxChars in the template, 0 = no cap.</summary>
        string CapChars(string text, ModuleKind kind)
        {
            if (string.IsNullOrEmpty(text) || Model == null) return text ?? "";
            ModuleConfig mc = Model.Find(kind);
            if (mc == null || mc.MaxChars <= 0 || text.Length <= mc.MaxChars) return text;
            int n = Math.Max(1, mc.MaxChars - 1);
            return text.Substring(0, n).TrimEnd() + "…";
        }

        /// <summary>
        /// The module box IS the text box: a string longer than the box gets an ellipsis at the
        /// box edge. Measured with FormattedText because a width-constrained TextBlock inside a
        /// manually laid out canvas does not trim reliably on its own.
        /// </summary>
        // Fitting is a FormattedText measure plus, when the text is too long, a per-character
        // loop. It used to run twice on every 30 fps tick with the same inputs, which alone was
        // a quarter of a core. Inputs change once per song at most, so memoise the last answer.
        readonly Dictionary<string, string> _fitCache = new Dictionary<string, string>();

        /// <summary>Maps a stored weight number onto a face; unknown values read as regular.</summary>
        static FontWeight WeightOf(int w)
        {
            switch (w)
            {
                case 300: return FontWeights.Light;
                case 500: return FontWeights.Medium;
                case 600: return FontWeights.SemiBold;
                case 700: return FontWeights.Bold;
                default: return FontWeights.Normal;
            }
        }

        string FitToBox(string text, double boxW, double fontSize, FontWeight weight, FontFamily family)
        {
            if (string.IsNullOrEmpty(text)) return "";
            if (boxW <= 2.0 || fontSize <= 0.0) return text;
            string key = fontSize.ToString("F2", CultureInfo.InvariantCulture) + "|"
                       + boxW.ToString("F0", CultureInfo.InvariantCulture) + "|" + weight.ToOpenTypeWeight() + "|"
                       + (family.Source ?? "") + "|" + text;
            string hit;
            if (_fitCache.TryGetValue(key, out hit)) return hit;
            string fitted = FitToBoxSlow(text, boxW, fontSize, weight, family);
            if (_fitCache.Count > 24) _fitCache.Clear();
            _fitCache[key] = fitted;
            return fitted;
        }

        string FitToBoxSlow(string text, double boxW, double fontSize, FontWeight weight, FontFamily family)
        {
            double pw = 1.0;
            try
            {
                var src = PresentationSource.FromVisual(this);
                if (src != null && src.CompositionTarget != null) pw = src.CompositionTarget.TransformToDevice.M11;
            }
            catch { }
            Typeface tf = new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal);
            Func<string, double> w = t => new FormattedText(t, CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, tf, fontSize, Brushes.White, pw).WidthIncludingTrailingWhitespace;
            if (w(text) <= boxW) return text;
            int cut = text.Length;
            while (cut > 1)
            {
                cut--;
                string cand = text.Substring(0, cut).TrimEnd() + "…";
                if (w(cand) <= boxW) return cand;
            }
            return "…";
        }

        /// <summary>
        /// Sends play/pause and shows the result straight away. Several clients (NetEase) need a
        /// moment before their SMTC state catches up, and the 200 ms poll would otherwise flip the
        /// icon back to the stale value - which read as "the button does nothing".
        /// </summary>
        void CommandPlayPause()
        {
            _playCmdWant = !_playingShown;
            _playCmdAt = DateTime.Now;
            _playCmdActive = true;
            SetPlayIcon(_playCmdWant, true);
            _smtc.PlayPause();
        }

        void SetPlayIcon(bool playing, bool animate)
        {
            if (_btnPlay == null) return;
            _playingShown = playing;
            FillGlyph(_btnPlay.Glyph, playing ? "pause" : "play");
            if (animate) PopIn(_btnPlay.IconScale);
        }

        void PopIn(ScaleTransform st)
        {
            var a = new DoubleAnimation(0.84, 1.0, TimeSpan.FromMilliseconds(190));
            a.EasingFunction = new BackEase { Amplitude = 0.7, EasingMode = EasingMode.EaseOut };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }

        void AnimScale(ScaleTransform st, double to, int ms)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var ax = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
            var ay = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
            ax.EasingFunction = ease;
            ay.EasingFunction = ease;
            st.BeginAnimation(ScaleTransform.ScaleXProperty, ax);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, ay);
        }

        void FadeIn(UIElement el, int ms)
        {
            el.Opacity = 1.0;
            var a = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(ms));
            a.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            el.BeginAnimation(UIElement.OpacityProperty, a);
        }

        void FadeInTo(UIElement el, double to, int ms)
        {
            el.Opacity = to;
            var a = new DoubleAnimation(0.0, to, TimeSpan.FromMilliseconds(ms));
            a.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            el.BeginAnimation(UIElement.OpacityProperty, a);
        }

        void AnimOpacity(UIElement el, double to, int ms)
        {
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
            a.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            el.BeginAnimation(UIElement.OpacityProperty, a);
        }

        void Ripple(Border ring)
        {
            var st = (ScaleTransform)ring.RenderTransform;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var sx = new DoubleAnimation(0.6, 1.5, TimeSpan.FromMilliseconds(430));
            var sy = new DoubleAnimation(0.6, 1.5, TimeSpan.FromMilliseconds(430));
            var op = new DoubleAnimation(0.5, 0.0, TimeSpan.FromMilliseconds(430));
            sx.EasingFunction = ease;
            sy.EasingFunction = ease;
            op.EasingFunction = ease;
            st.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
            ring.BeginAnimation(UIElement.OpacityProperty, op);
        }

        void Nudge(TranslateTransform tr, double to)
        {
            var a = new DoubleAnimationUsingKeyFrames();
            a.Duration = TimeSpan.FromMilliseconds(280);
            a.KeyFrames.Add(new LinearDoubleKeyFrame(to, KeyTime.FromPercent(0.32)));
            a.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1.0)));
            tr.BeginAnimation(TranslateTransform.XProperty, a);
        }

        void Animate(UIElement el, double to, int ms)
        {
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
            a.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            el.BeginAnimation(UIElement.OpacityProperty, a);
        }
    }
}
