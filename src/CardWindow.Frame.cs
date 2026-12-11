// ---------------------------------------------------------------------------
// CardWindow.Frame.cs
//
/// The per-frame hook: pacing the tick from CompositionTarget.Rendering, the
/// fullscreen / suppressed hides, and the backdrop sampling that feeds the
/// light-vs-dark colour choice.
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
        /// <summary>Millisecond clock for the frame delta. Stopwatch, not DateTime: the wall
        /// clock only has a 15.6 ms granularity here, which would make dt alternate between 0 and
        /// 15.6 ms and stall the pan.</summary>
        readonly System.Diagnostics.Stopwatch _frameClock = System.Diagnostics.Stopwatch.StartNew();

        double _lastFrame;   // seconds of the previous composition frame
        double _frameAcc;    // frame time not yet spent on a tick

        /// <summary>One composition frame: run the tick 60 times a second. Frames arrive faster
        /// than that on this 179 Hz panel, so the leftover frame time is carried and spent on the
        /// next frame (a plain "skip unless >= 16.7 ms" rule would sync to every third frame and
        /// settle at 50/s). The cap keeps the per-frame work at 60 Hz while a 60 Hz panel still
        /// ticks on every single frame.</summary>
        void OnFrame(object sender, EventArgs e)
        {
            // The settings page picks 30 or 60 as a ceiling, read live. Under that ceiling
            // the card only needs 60 while a long lyric line is scrolling: a layered window
            // pushes a whole bitmap per frame, and measured on this machine 60 fps cost ~27%
            // of a core while 30 fps cost ~18% for a card that looks the same. Everything
            // else (spin, spectrum, reactors) is dt-based and does not care about the cadence.
            //
            // Below the ceiling the cadence follows what is actually moving. A layered window
            // pays for every frame it paints, so a hidden card polling for a session, or a
            // paused card that only has to notice "play pressed", must not ride the 30/60
            // clock: measured on this machine the whole app sat at ~15% of a core while a
            // paused card was doing nothing but repainting the same pixels 30 times a second.
            //   4 fps  hidden        - only the session poll and the show/hide edges run
            //   8 fps  paused        - the clock is frozen; spectrum and spin are dt-based
            //  20 fps  playing, none of pan/spin/reactors/spectrum on - just the progress bar
            //  30 fps  anything animating (spin, spectrum, reactors)
            //  60 fps  a long lyric line scrolling, when the user allowed 60
            double fps;
            var live = _smtc.Current;
            bool playingNow = live != null && live.Has && live.Playing;
            if (!IsVisible) fps = 4.0;
            else if (!playingNow) fps = 8.0;
            else if (_cfg.FrameCap >= 60 && _panActive) fps = 60.0;
            else if (AnyMotionOn()) fps = 30.0;
            else fps = 20.0;
            double step = 1.0 / fps;
            // One line per change: "the card is at 30 but the scroll looks steppy" is
            // otherwise impossible to confirm or deny from a log. Two lines per long
            // line at most, so it cannot flood the file.
            if (fps != _fpsNow)
            {
                _fpsNow = fps;
                LyricsService.Log("tick fps=" + (int)fps);
            }
            double now = _frameClock.Elapsed.TotalSeconds;
            double frame = now - _lastFrame;
            _lastFrame = now;
            if (frame < 0 || frame > 0.5) frame = step;   // first frame, or resumed after a stall
            _frameAcc += frame;
            if (_frameAcc < step) return;
            _frameAcc -= step;
            if (_frameAcc > step * 2) _frameAcc = 0;      // do not replay a backlog
            double dt = now - _lastBody;
            _lastBody = now;
            if (dt > 0.5) dt = 0.5;
            TickBody(dt);
        }

        /// <summary>Whether anything on the card animates every frame. Spin is the cover's own
        /// timer flag, the spectrum and reactors are config switches; all of them are dt-based,
        /// so a lower cadence only changes how smooth they look, never how fast they run.</summary>
        bool AnyMotionOn()
        {
            if (_spinOn) return true;
            if (_cfg.AdaptBars || _cfg.RadialOn) return true;
            if (_cfg.MotionEnabled)
            {
                var list = _cfg.Reactors;
                if (list != null) for (int i = 0; i < list.Count; i++) if (list[i].On) return true;
            }
            return false;
        }

        /// <summary>Reasons to stay off the desktop: the menu toggled us off, or a fullscreen app owns the screen.</summary>
        bool Hidden() { return _suppressed || _fsHidden; }

        /// <summary>
        /// Once every ~300 ms, ask whether a fullscreen window took over the monitor the card lives on.
        /// Two identical answers in a row before acting, so alt-tabbing does not flicker the card.
        /// </summary>
        void UpdateFullscreenHide()
        {
            if (!HideFullscreen)
            {
                if (_fsHidden)
                {
                    _fsHidden = false;
                    LyricsService.Log("fullscreen hide=off (option disabled)");
                }
                return;
            }
            if (++_fsTick < 18) return;
            _fsTick = 0;
            bool now = FullscreenWatch.IsActiveOnCardMonitor(_hwnd);
            if (now == _fsPending) { if (_fsSame < 3) _fsSame++; }
            else { _fsPending = now; _fsSame = 1; }
            if (_fsSame < 2 || _fsHidden == _fsPending) return;
            _fsHidden = _fsPending;
            LyricsService.Log("fullscreen hide=" + (_fsHidden ? "on" : "off"));
            if (_fsHidden && IsVisible) HideAnimated();
        }

        /// <summary>
        /// Re-samples the pixels just outside the card a few times a second and repaints when the
        /// backdrop crossed from light to dark (or back). Three hertz is plenty: wallpapers and
        /// windows do not flicker that fast, and each sample is a handful of 6 px strips.
        /// </summary>
        void PollBackdrop()
        {
            if (_cfg == null || !_cfg.ClearBg || !_cfg.AnyAdaptive)
            {
                // The card paints its own dark panel, or nobody follows the backdrop: dark is the truth.
                if (_bgBright) { _bgBright = false; ApplyLook(); }
                return;
            }
            // Sampling costs a screen grab of the whole ring (~5.5 ms fixed, measured). The ring
            // only changes when something outside the card moves, and moving or resizing the card
            // itself resets _bgTick so the next frame samples straight away; reactors and the
            // spectrum move things *inside* the window and cannot change what sits behind it.
            // 12 frames is ~0.4 s at 30 fps and ~1.5 s on the idle cadence, both well under the
            // time it takes to drag a window across the card and read the flip.
            if (++_bgTick < 12) return;
            _bgTick = 0;
            try
            {
                // The window now has a wide transparent gutter for reactor overflow. Sampling
                // the window rect would push the 6 px ring 104 DIP farther out than before, so
                // pass the card rect; Backdrop.Ring still lands just outside the card.
                double pad = _pad * _cfg.Scale;
                Point p0 = PointToScreen(new Point(pad, pad));
                Point p1 = PointToScreen(new Point(ActualWidth - pad, ActualHeight - pad));
                int w = (int)(p1.X - p0.X), h = (int)(p1.Y - p0.Y);
                if (w <= 0 || h <= 0) return;
                if (!Backdrop.Poll((int)p0.X, (int)p0.Y, w, h)) return;
                _bgBright = Backdrop.Bright;
                ApplyLook();
                if (_bars != null) Render();
            }
            catch { }
        }

        /// <summary>One lyric/clock step. <paramref name="dt"/> is the seconds since the last
        /// step (already clamped by the caller); it drives the cover spin and the bar envelopes.</summary>
        /// <summary>
        /// Tell the Look-page board when something it shows actually changed. Rendering the whole
        /// preview on every tick would be wasteful; a track change or a new lyric line is enough.
        /// </summary>
        string _pvSig = null;
        void PreviewPing()
        {
            if (LayoutChanged == null) return;
            string sig = (_runTitle != null ? _runTitle.Text : "") + "\u0001"
                       + (_runArtist != null ? _runArtist.Text : "") + "\u0001"
                       + (_lyric != null ? _lyric.Text : "") + "\u0001"
                       + (_playingShown ? "1" : "0") + "\u0001"
                       + ((int)_pos).ToString() + "\u0001"
                       + (_artEllipse != null && _artEllipse.Fill != null ? "a" : "-");
            if (sig == _pvSig) return;
            _pvSig = sig;
            NotifyLayoutChanged();
        }

        static string Fmt(double seconds)
        {
            if (seconds < 0) seconds = 0;
            int s = (int)Math.Floor(seconds);
            int m = s / 60;
            int r = s % 60;
            if (m >= 60) return string.Format("{0}:{1:00}:{2:00}", m / 60, m % 60, r);
            return string.Format("{0}:{1:00}", m, r);
        }

        /// <summary>
        /// Pick the active line for the current position and push it to the lyric TextBlock.
        /// Hysteresis: once a line is showing it stays until the position passes the next line's
        /// timestamp minus 0.35s, so jitter around a boundary cannot flip back and forth.
        /// </summary>
        /// <summary>
        /// True when the next line should wait: it is due, but the 300-3400 Hz level is still in a
        /// gap (nobody singing yet). Releases as soon as the level comes back, or after GateCapMs.
        /// Also turns itself off for the rest of the song when it ends up holding most lines.
        /// </summary>
    }
}
