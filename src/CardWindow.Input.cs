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
        // ---------------- interaction ----------------

        void OnCardMouseDown(object s, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            if (e.ClickCount == 2)
            {
                CommandPlayPause();
                e.Handled = true;
                return;
            }
            if (_cfg.ClickThroughMode != "off") return;
            // the progress row handles its own press (seek); dragging from there used to be
            // impossible because the bar swallowed the event - keep that rule, now via the rect
            Point at = e.GetPosition(_canvas);
            if (HitModule(at, ModuleKind.Progress, 4.0)) return;
            // Same for the transport row: pressing prev/play/next must click the button, not
            // grab the card and start a drag (2026-12-11: a stray drag from this row also made
            // the card vanish under the cursor, which users read as "the panel turned itself off").
            if (HitModule(at, ModuleKind.Controls, 2.0)) return;
            Native.POINT cur;
            if (!Native.GetCursorPos(out cur)) return;
            double sc0 = DpiScale();
            if (sc0 <= 0) sc0 = 1.0;
            _dragging = true;
            _dragCur = new Point(cur.X / sc0, cur.Y / sc0);
            _dragLeft = Left;
            _dragTop = Top;
            _suspendSize = true;
            _card.CaptureMouse();
            e.Handled = true;
        }

        void OnCardMouseMove(object s, MouseEventArgs e)
        {
            if (!_dragging) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndCardDrag();
                return;
            }
            Native.POINT cur;
            if (!Native.GetCursorPos(out cur)) return;
            double sc = DpiScale();
            if (sc <= 0) sc = 1.0;
            Left = _dragLeft + cur.X / sc - _dragCur.X;
            Top = _dragTop + cur.Y / sc - _dragCur.Y;
        }

        void OnCardMouseUp(object s, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            if (!_dragging) return;
            EndCardDrag();
            e.Handled = true;
        }

        void EndCardDrag()
        {
            _dragging = false;
            _suspendSize = false;
            _card.ReleaseMouseCapture();
            CommitCardSize();
            SnapToScreenEdge();
            RememberPosition();
            LyricsService.Log("drag left=" + Left.ToString("0.#") + " top=" + Top.ToString("0.#"));
        }

        // The 128 DIP gutter means the window top sits ~93 px above the card at 125%. DragMove
        // can only follow the cursor, and the cursor cannot leave the screen, so grabbing the
        // card near its title bar leaves the card stuck ~90 px below the top edge. Snap the card
        // (not the window) when the release happens on a screen edge; the gutter is allowed to
        // hang outside, which is exactly what ClampToScreen already permits.
        void SnapToScreenEdge()
        {
            Native.POINT cur;
            if (!Native.GetCursorPos(out cur)) return;
            double s = DpiScale();
            if (s <= 0) s = 1.0;
            double cx = cur.X / s, cy = cur.Y / s;
            Rect wa = WorkArea();
            double pad = _pad * _cfg.Scale;
            double w = ActualW(), h = ActualH();
            double cw = w - pad * 2, ch = h - pad * 2;
            const double edge = 6.0;
            bool snapped = false;
            if (cy <= wa.Top + edge) { Top = wa.Top - pad; snapped = true; }
            else if (cy >= wa.Bottom - edge) { Top = wa.Bottom - ch - pad - 1; snapped = true; }
            if (cx <= wa.Left + edge) { Left = wa.Left - pad; snapped = true; }
            else if (cx >= wa.Right - edge) { Left = wa.Right - cw - pad - 1; snapped = true; }
            if (snapped) LyricsService.Log("edge snap left=" + Left.ToString("0.#") + " top=" + Top.ToString("0.#"));
        }

        void OnRightClick(object s, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (_card.ContextMenu != null)
            {
                _card.ContextMenu.PlacementTarget = _card;
                _card.ContextMenu.IsOpen = true;
            }
        }

        // Touchpads deliver many small deltas per gesture, mice deliver 120 per notch. Counting
        // whole notches keeps one flick from changing the scale (or volume) thirty times.
        double _wheelPend;

        void OnWheel(object s, MouseWheelEventArgs e)
        {
            e.Handled = true;
            _wheelPend += e.Delta;
            int notches = 0;
            while (_wheelPend >= 120.0) { notches++; _wheelPend -= 120.0; }
            while (_wheelPend <= -120.0) { notches--; _wheelPend += 120.0; }
            ApplyWheel(notches);
        }

        /// <summary>
        /// One notch = 0.06 of card scale, or 2 % of the system volume, or nothing at all --
        /// whichever the user picked on the home page. Split from the event handler so the
        /// --wheel debug flag can drive it without synthesising input.
        /// </summary>
        public void ApplyWheel(int notches)
        {
            if (notches == 0) return;
            string mode = _cfg.WheelAction;
            LyricsService.Log("wheel " + notches + " mode=" + mode);
            if (mode == "off") return;
            if (mode == "volume")
            {
                SystemVolume.Nudge(notches * 0.02);
                return;
            }
            NudgeScale(notches * 0.06);
        }

        /// <summary>
        /// Point-in-module test in card-content units. padY widens a thin row vertically so the
        /// progress bar stays as easy to hit as it was when it owned a border of its own height.
        /// </summary>
        bool HitModule(Point p, ModuleKind kind, double padY)
        {
            LayoutResult lay = _layout;
            if (lay == null) return false;
            ModuleRect r;
            if (!lay.TryFind(kind, out r)) return false;
            return p.X >= r.X && p.X <= r.X + r.W
                && p.Y >= r.Y - padY && p.Y <= r.Y + r.H + padY;
        }

        void OnBarClick(object s, MouseButtonEventArgs e)
        {
            var np = _smtc.Current;
            if (np == null || !np.Has || np.Dur.TotalSeconds < 5) return;
            ModuleRect r;
            if (_layout == null || !_layout.TryFind(ModuleKind.Progress, out r)) return;
            Point p = e.GetPosition(_canvas);
            double frac = (p.X - r.X) / Math.Max(1.0, r.W);
            if (frac < 0) frac = 0;
            if (frac > 1) frac = 1;
            LyricsService.Log("bar seek frac=" + frac.ToString("0.000", CultureInfo.InvariantCulture)
                + " t=" + (frac * np.Dur.TotalSeconds).ToString("0.0", CultureInfo.InvariantCulture)
                + " rect=" + r.X.ToString("0.0", CultureInfo.InvariantCulture) + "," + r.Y.ToString("0.0", CultureInfo.InvariantCulture)
                + " " + r.W.ToString("0.0", CultureInfo.InvariantCulture) + "x" + r.H.ToString("0.0", CultureInfo.InvariantCulture));
            _smtc.Seek(frac * np.Dur.TotalSeconds);
            e.Handled = true;
        }

        // --- hooks used by the settings panel (live preview) ---
        public void ApplyCurrentScale()
        {
            ApplyScale(true);
        }

        public void ApplyCurrentOpacity()
        {
            Opacity = _cfg.Opacity;
        }

        public void SetListenAll(bool on)
        {
            _cfg.ListenAll = on;
            _smtc.ListenAll = on;
            _cfg.Save();
        }

        // Re-runs the cover treatment (saturation / highlight roll-off) on the current cover.
        public void RefreshArt()
        {
            if (_lastArt != null && _lastArt.Length > 0) ApplyArt(_lastArt);
            else ApplyBackdrop();
        }

        /// <summary>The main page lives in its own window; the card just opens it.</summary>
        public void OpenMainPage()
        {
            try { MainWindow.Open(_cfg, this); }
            catch (Exception ex) { LyricsService.Log("main page failed: " + ex.GetType().Name + ": " + ex.Message); }
        }

        // No standalone settings window any more: everything lives on the appearance page.
        public void OpenSettings()
        {
            try
            {
                var mw = MainWindow.Open(_cfg, this);
                mw.ShowPage("look");
                LyricsService.Log("settings -> appearance page");
            }
            catch (Exception ex)
            {
                LyricsService.Log("settings page failed: " + ex.Message);
                MessageBox.Show(this, Strings.T("err.settings"), Strings.T("app.title"),
                                MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        byte[] _holderRef;
        bool _holderVerdict;

        /// <summary>Cached (decoding 30x a second would be silly) test for a player's placeholder tile.
        /// Only players that draw one get tested: on everyone else a bright, flat sleeve is just a
        /// sleeve, and the pixel tests used to eat those (see Players.DrawsPlaceholderArt).</summary>
        bool IsHolderArt(byte[] bytes, string aumid)
        {
            if (!Players.DrawsPlaceholderArt(aumid)) return false;
            if (ReferenceEquals(bytes, _holderRef)) return _holderVerdict;
            string note;
            bool v = CoverArt.LooksLikePlaceholder(bytes, out note);
            LyricsService.Log("art placeholder " + (v ? "yes" : "no") + " (" + note + ")");
            _holderRef = bytes;
            _holderVerdict = v;
            return v;
        }

        public void NudgeScale(double delta)
        {
            _cfg.Scale = Config.Clamp(_cfg.Scale + delta, 0.55, 2.2);
            ApplyScale();
        }

        /// <summary>
        /// Resize the whole card. The scale lives in the shadow host's LayoutTransform, so the
        /// window follows it; easing that transform (120 ms) is what makes a wheel notch glide
        /// instead of snapping. Animating is skipped on startup and while dragging, where a
        /// straight jump is what the user expects.
        /// </summary>
        void ApplyScale(bool animate = true)
        {
            double oldW = (CardWidthNow() + _pad * 2) * ((ScaleTransform)_shadowHost.LayoutTransform).ScaleX;
            var st = (ScaleTransform)_shadowHost.LayoutTransform;
            if (animate && !_suspendSize)
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                var ax = new DoubleAnimation(st.ScaleX, _cfg.Scale, TimeSpan.FromMilliseconds(120)) { EasingFunction = ease };
                var ay = new DoubleAnimation(st.ScaleY, _cfg.Scale, TimeSpan.FromMilliseconds(120)) { EasingFunction = ease };
                st.BeginAnimation(ScaleTransform.ScaleXProperty, ax);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, ay);
            }
            else
            {
                st.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                st.ScaleX = _cfg.Scale;
                st.ScaleY = _cfg.Scale;
            }
            UpdateLayout();
            double newW = (CardWidthNow() + _pad * 2) * _cfg.Scale;
            if (!double.IsNaN(Left)) Left = Left + (oldW - newW);
            ClampToScreen();
            RememberPosition();
            _cfg.SaveDebounced();
        }

        public void NudgeOpacity(double delta)
        {
            _cfg.Opacity = Config.Clamp(_cfg.Opacity + delta, 0.25, 1.0);
            Opacity = _cfg.Opacity;
            _cfg.SaveDebounced();
        }

        public void NudgeOffset(double delta)
        {
            // Keep the nudge inside a sane band: +/-10s is already far beyond any plausible
            // reporting lag, and it stops a stuck key from walking the value to absurdity.
            if (_cfg.SongOffsetOn && !string.IsNullOrEmpty(_songKey))
            {
                // "Tune this song": remembered by key so a restart or a re-lookup keeps it.
                double now = Config.Clamp(_cfg.SongOffsetFor(_songKey) + delta, -10.0, 10.0);
                _cfg.SetSongOffset(_songKey, _songName, now);
            }
            else
            {
                _cfg.LyricOffset = Config.Clamp(_cfg.LyricOffset + delta, -10.0, 10.0);
            }
            _cfg.SaveDebounced();
            // A nudge is an explicit instruction, so it has to be visible *now*: the line only
            // changes when the position crosses the next timestamp, and a long line can sit six
            // seconds away -- which made these buttons feel dead. Drop the anti-bounce guard (a
            // nudge may legitimately rewind a line), repaint, and flash the new value.
            LyricsService.Log("nudge " + (delta > 0 ? "+" : "") + delta.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " offset=" + _cfg.LyricOffset.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                + " song=" + _cfg.SongNameFor(_songKey)
                + " song_off=" + _cfg.SongOffsetFor(_songKey).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            RepaintAfterNudge();
        }

        /// <summary>Always moves the GLOBAL offset, whatever the per-song switch says -- the
        /// 「总体时间轴微调」 card is about the whole library, so it must not be hijacked by a
        /// song value (the two are stacked at read time: lead = overall + song).</summary>
        public void NudgeGlobalOffset(double delta)
        {
            _cfg.LyricOffset = Config.Clamp(_cfg.LyricOffset + delta, -10.0, 10.0);
            _cfg.SaveDebounced();
            LyricsService.Log("nudge global " + (delta > 0 ? "+" : "")
                + delta.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)
                + " offset=" + _cfg.LyricOffset.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                + " song_off=" + _cfg.SongOffsetFor(_songKey).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            RepaintAfterNudge();
        }

        /// <summary>The value the current song would add on top of the overall offset.</summary>
        public double CurrentSongOffset { get { return _cfg.SongOffsetFor(_songKey); } }

        public string CurrentSongTitle { get { return _cfg.SongNameFor(_songKey); } }

        /// <summary>A nudge is an explicit instruction, so it has to be visible *now*: the line
        /// only changes when the position crosses the next timestamp, and a long line can sit six
        /// seconds away — which made these buttons feel dead. Drop the anti-bounce guard (a nudge
        /// may legitimately rewind a line), repaint, and hop once so the click is felt.</summary>
        void RepaintAfterNudge()
        {
            _lineIdx = -1;
            try { UpdateLyric(); } catch { }
            try
            {
                _lineShownAt = DateTime.Now;
                _lineFaded = false;
                HopLyric();
            }
            catch { }
        }

        /// <summary>Click-through on/off. While it is on the card stops receiving mouse input
        /// altogether (no drag, no clicks, no context menu) and every click lands on the
        /// window below -- the tray menu and the Home page stay available to turn it back off.</summary>
        public void SetClickThrough(bool on) { SetClickThrough(on ? "full" : "off"); }

        /// <summary>"off" | "full" (card ignores the mouse) | "transport" (only the transport row
        /// answers; everything else falls through to the window below).</summary>
        public void SetClickThrough(string mode)
        {
            if (mode != "full" && mode != "transport") mode = "off";
            _cfg.ClickThroughMode = mode;
            _cfg.ClickThrough = mode != "off";
            _cfg.Save();
            ApplyClickThrough();
        }

        bool _ctTransparent;
        bool _ctHot;

        void ApplyClickThrough()
        {
            if (_hwnd == IntPtr.Zero) return;
            string mode = _cfg.ClickThroughMode;
            // A layered window is hit-tested per pixel, so a truly transparent pixel never sees
            // the mouse even with WS_EX_TRANSPARENT cleared. The transport row therefore gets a
            // 1/255 black background while this mode is on: invisible to the eye, solid to the
            // hit test, and it covers the gaps between the three glyphs.
            if (_controls != null)
                _controls.Background = mode == "transport"
                    ? new SolidColorBrush(Color.FromArgb(1, 0, 0, 0))
                    : null;
            if (mode == "full") SetTransparent(true);
            else if (mode == "transport")
            {
                _ctHot = CursorOverTransport();
                SetTransparent(!_ctHot);
                var r = TransportRectOnScreen();
                LyricsService.Log("ct transport rect=" + (int)r.X + "," + (int)r.Y + " " + (int)r.Width + "x" + (int)r.Height);
            }
            else { _ctHot = false; SetTransparent(false); }
            LyricsService.Log("click-through mode=" + mode + " transparent=" + _ctTransparent);
        }

        /// <summary>
        /// Flip WS_EX_TRANSPARENT. The style change alone is cached by the hit-test, so the window
        /// is nudged with SWP_FRAMECHANGED; without it a click can still be eaten for a while.
        /// </summary>
        void SetTransparent(bool on)
        {
            if (_hwnd == IntPtr.Zero || _ctTransparent == on) return;
            int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
            ex = on ? (ex | Native.WS_EX_TRANSPARENT) : (ex & ~Native.WS_EX_TRANSPARENT);
            Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex);
            Native.SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_FRAMECHANGED);
            _ctTransparent = on;
        }

        /// <summary>True while the mouse sits on the transport row (previous / play / next).
        /// Both corners go through PointToScreen so the answer is in real screen pixels.</summary>
        Rect _ctRect = Rect.Empty;
        double _ctRectW = -1;
        int _ctRectAge = 999;

        /// <summary>
        /// The transport row in screen pixels. PointToScreen is not free, and this is asked 30 times
        /// a second, so the answer is cached and refreshed about three times a second -- the card
        /// cannot move or resize while this mode is on anyway (no drag, no wheel).
        /// </summary>
        Rect TransportRectOnScreen()
        {
            if (_controls == null || _controls.ActualWidth < 1.0) return Rect.Empty;
            bool stale = _ctRect.IsEmpty || _ctRectAge >= 10 || Math.Abs(_ctRectW - _controls.ActualWidth) > 0.5;
            if (stale)
            {
                _ctRectAge = 0;
                _ctRectW = _controls.ActualWidth;
                try
                {
                    Point a = _controls.PointToScreen(new Point(0, 0));
                    Point b = _controls.PointToScreen(new Point(_controls.ActualWidth, _controls.ActualHeight));
                    _ctRect = new Rect(a, b);
                }
                catch { _ctRect = Rect.Empty; }
            }
            else _ctRectAge++;
            return _ctRect;
        }

        bool CursorOverTransport()
        {
            Rect r = TransportRectOnScreen();
            if (r.IsEmpty) return false;
            Native.POINT cur;
            if (!Native.GetCursorPos(out cur)) return false;
            const double pad = 3.0;
            return cur.X >= r.X - pad && cur.X <= r.Right + pad
                && cur.Y >= r.Y - pad && cur.Y <= r.Bottom + pad;
        }

        /// <summary>Cheap per-tick guard for the "transport" mode: one cursor read and a rect test,
        /// and a style flip only when the mouse crosses the row.</summary>
        void UpdateTransportHot()
        {
            if (_cfg.ClickThroughMode != "transport" || _hwnd == IntPtr.Zero) return;
            bool hot = CursorOverTransport();
            if (hot == _ctHot) return;
            _ctHot = hot;
            SetTransparent(!hot);
            LyricsService.Log("click-through transport hot=" + hot);
        }

        public void ToggleClearBg()
        {
            SetClearBg(!_cfg.ClearBg);
        }

        /// <summary>True while the cover is drawn as a disc (the square sleeve never turns).</summary>
        public bool IsRoundArt
        {
            get { return !string.Equals(_cfg.ArtShape, "square", StringComparison.OrdinalIgnoreCase); }
        }

        /// <summary>Circle or square sleeve. Square never turns, so the angle is parked at 0.</summary>
        public void ApplyArtShape()
        {
            bool square = string.Equals(_cfg.ArtShape, "square", StringComparison.OrdinalIgnoreCase);
            if (_artEllipse != null) _artEllipse.Visibility = square ? Visibility.Collapsed : Visibility.Visible;
            if (_artTop != null) _artTop.Visibility = square ? Visibility.Collapsed : Visibility.Visible;
            if (_artSquare != null)
            {
                _artSquare.Visibility = square ? Visibility.Visible : Visibility.Collapsed;
                if (_artSquare.Fill == null && _artBrush != null) _artSquare.Fill = _artBrush;
                if (_artSquare.Fill == null && _artEllipse != null && _artEllipse.Fill != null) _artSquare.Fill = _artEllipse.Fill;
            }
            if (_artSquareRing != null) _artSquareRing.Visibility = square ? Visibility.Visible : Visibility.Collapsed;
            ApplyCoverVisible();
            if (square)
            {
                _spinAngle = 0.0;
                if (_artRotate != null) _artRotate.Angle = 0.0;
            }
        }

        /// <summary>
        /// The artwork itself can be hidden while everything drawn around it (ring, radial
        /// spectrum) stays. One place decides the four bits of visibility so the shape switch
        /// and the hide switch never fight: the shape picks round/square, this only collapses
        /// whatever the shape picked.
        /// </summary>
        void ApplyCoverVisible()
        {
            bool hide = _cfg != null && _cfg.HideCover;
            bool square = _cfg != null && string.Equals(_cfg.ArtShape, "square", StringComparison.OrdinalIgnoreCase);
            if (_artEllipse != null) _artEllipse.Visibility = (!hide && !square) ? Visibility.Visible : Visibility.Collapsed;
            if (_artTop != null) _artTop.Visibility = (!hide && !square) ? Visibility.Visible : Visibility.Collapsed;
            if (_artSquare != null) _artSquare.Visibility = (!hide && square) ? Visibility.Visible : Visibility.Collapsed;
            if (_artSquareRing != null) _artSquareRing.Visibility = (!hide && square) ? Visibility.Visible : Visibility.Collapsed;
            // The halo is the artwork's own shadow; with no artwork there is nothing to lift
            // off the wallpaper, and a lone glow around an empty ring reads as a bug.
            if (_artHost != null && hide) _artHost.Effect = null;
        }

        public void SetArtShape(string shape)
        {
            _cfg.ArtShape = string.Equals(shape, "square", StringComparison.OrdinalIgnoreCase) ? "square" : "circle";
            _cfg.SaveDebounced();
            ApplyArtShape();
            ApplyLook();
        }

        public void SetArtSpin(bool on)
        {
            _cfg.ArtSpin = on;
            _cfg.SaveDebounced();
            if (!on) SpinStop();
        }

        public void ToggleArtSpin()
        {
            SetArtSpin(!_cfg.ArtSpin);
        }

        public void SetClearBg(bool on)
        {
            // Logged because this is the only writer of ClearBg and a silent flip here would look
            // exactly like "the card turned its panel back on by itself" (issue seen 2026-12-11).
            LyricsService.Log("clear bg -> " + (on ? "on" : "off"));
            _cfg.ClearBg = on;
            ApplyBackdrop();
            _cfg.SaveDebounced();
        }

        /// <summary>
        /// 背景边缘余量: the panel keeps empty space around the content. LayoutEngine bakes the
        /// margin into the card size and pushes the boxes inward; all this method has to do is
        /// move the window back by the same delta, so the *outer* edge grows instead of the text
        /// sliding down-right, and repaint. The caller writes the config.
        /// </summary>
        public void SetBgMargin(double v)
        {
            if (v < 0) v = 0;
            if (v > 40) v = 40;
            _cfg.BgMargin = v;
            Render();   // Render() moves the window by the delta, so only the panel grows
        }

        void RememberPosition()
        {
            if (double.IsNaN(Left) || double.IsNaN(Top)) return;
            _cfg.Left = Left + _pad * _cfg.Scale;
            _cfg.Top = Top + _pad * _cfg.Scale;
        }
    }
}
