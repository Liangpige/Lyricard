// ---------------------------------------------------------------------------
// CardWindow.Chrome.cs
//
/// Window plumbing: sizing, placement, display hooks and the initial load.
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

        /// <summary>
        /// Card size changes are eased over 120 ms so a lyric line that grows or shrinks does
        /// not make the window snap. Width only moves when the look asks for it, so both are
        /// animated together to keep the cover from sliding while the box grows.
        /// </summary>
        void ApplyCardSize(double w, double h, bool animate)
        {
            if (_card == null) return;
            double fromW = _card.ActualWidth > 1 ? _card.ActualWidth : w;
            double fromH = _card.ActualHeight > 1 ? _card.ActualHeight : h;
            bool same = Math.Abs(fromW - w) < 0.5 && Math.Abs(fromH - h) < 0.5;
            if (!animate || same)
            {
                _card.BeginAnimation(FrameworkElement.WidthProperty, null);
                _card.BeginAnimation(FrameworkElement.HeightProperty, null);
                _card.Width = w;
                _card.Height = h;
                return;
            }
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var aw = new DoubleAnimation(fromW, w, TimeSpan.FromMilliseconds(120)) { EasingFunction = ease };
            var ah = new DoubleAnimation(fromH, h, TimeSpan.FromMilliseconds(120)) { EasingFunction = ease };
            _card.BeginAnimation(FrameworkElement.WidthProperty, aw);
            _card.BeginAnimation(FrameworkElement.HeightProperty, ah);
        }

        /// <summary>Finish a deferred resize (end of a drag).</summary>
        void CommitCardSize()
        {
            if (_pendingW > 0 && _pendingH > 0) ApplyCardSize(_pendingW, _pendingH, false);
            _pendingW = _pendingH = -1;
        }

        // 100% = flush right (the default). Percent is taken over the FREE width
        // (column width minus the button row's own width), so it stays meaningful when the
        // card widens or narrows.
        /// <summary>
        /// Buttons follow the Controls module's box height: 30 units is the design size, so a
        /// template with a taller module gets bigger hit boxes and bigger glyphs, and the board's
        /// 暂停/播放 box is the same number. Scales each button (not the row) so the row's own
        /// width -- and therefore the centring in ApplyControlsPos -- stays correct.
        /// </summary>
        void ApplyControlsScale()
        {
            if (_controls == null) return;
            double k = 1.0;
            ModuleRect rc;
            if (_layout != null && _layout.TryFind(ModuleKind.Controls, out rc) && rc.H > 1)
                k = rc.H / 30.0;
            if (k < 0.4) k = 0.4;
            if (k > 3.0) k = 3.0;
            if (Math.Abs(k - _controlsScale) < 0.001) return;
            _controlsScale = k;
            LyricsService.Log("controls scale " + k.ToString("0.00"));
            foreach (UIElement u in _controls.Children)
            {
                FrameworkElement fe = u as FrameworkElement;
                if (fe == null) continue;
                if (Math.Abs(k - 1.0) < 0.001) fe.LayoutTransform = null;
                else fe.LayoutTransform = new ScaleTransform(k, k);
            }
            UpdateLayout();
            ApplyControlsPos();
        }

        /// <summary>
        /// Place the transport row horizontally inside the text column: 0% = flush left with the
        /// progress bar, 100% = flush right. The row keeps its natural width; only the left margin
        /// changes, and it is recomputed once the buttons have a real ActualWidth.
        /// </summary>
        public void ApplyControlsPos()
        {
            if (_controls == null) return;
            // The template decides where the transport row sits: the Controls module owns X/Y/W,
            // and the row is centred inside that box. There is no percentage setting any more.
            ModuleRect rc;
            if (_layout != null && _layout.TryFind(ModuleKind.Controls, out rc))
            {
                double hostW = rc.W;
                double btnW2 = (_controls.ActualWidth > 1) ? _controls.ActualWidth : 90.0;
                double freeInBox = hostW - btnW2;
                if (freeInBox < 0) freeInBox = 0;
                _controls.HorizontalAlignment = HorizontalAlignment.Left;
                _controls.Margin = new Thickness(freeInBox / 2.0, 0, 0, 0);
            }
            else
            {
                _controls.HorizontalAlignment = HorizontalAlignment.Left;
                _controls.Margin = new Thickness(0);
            }
            UpdateLayout();
        }

        void OnSourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            int ex = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
            ex |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
            if (_cfg.ClickThroughMode != "off") { ex |= Native.WS_EX_TRANSPARENT; _ctTransparent = true; }
            Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, ex);
            _hwnd = hwnd;
            _dpiHook = DpiWatch.Attach(this);
            DpiWatch.Check(this, hwnd, "source_init");
            Native.BringToTop(_hwnd);
            // "transport" mode needs the initial hot test; "full"/"off" are already settled above.
            ApplyClickThrough();
        }

        void OnLoaded(object sender, EventArgs e)
        {
            if (OpenSettingsOnStart)
            {
                OpenSettingsOnStart = false;
                Dispatcher.BeginInvoke(new Action(delegate { OpenSettings(); }));
            }
            Opacity = _cfg.Opacity;
            PlaceInitial();
            AttachDisplayHook();
            double dpx = 1.0;
            try
            {
                var src = PresentationSource.FromVisual(this);
                if (src != null && src.CompositionTarget != null) dpx = src.CompositionTarget.TransformToDevice.M11;
            }
            catch { }
            LyricsService.Log("loaded wa=" + WorkArea() + " dpi=" + dpx.ToString("0.00", CultureInfo.InvariantCulture) +
                              " left=" + Left.ToString("0.0", CultureInfo.InvariantCulture) +
                              " top=" + Top.ToString("0.0", CultureInfo.InvariantCulture) +
                              " scale=" + _cfg.Scale.ToString("0.00", CultureInfo.InvariantCulture));
            // One line per launch recording the panel switches: if a card ever shows a plate that the
            // user did not ask for, this is the first thing to check (a stale ClearBg looks exactly
            // like "the panel came back by itself").
            LyricsService.Log("look clearBg=" + _cfg.ClearBg
                              + " bgSource=" + (_cfg.BgSource ?? "")
                              + " bgOpacity=" + _cfg.BgOpacity.ToString("0.00", CultureInfo.InvariantCulture)
                              + " border=" + _cfg.BgBorder
                              + " borderStyle=" + (_cfg.BgBorderStyle ?? "")
                              + " borderWidth=" + _cfg.BgBorderWidth.ToString("0.0", CultureInfo.InvariantCulture));
            Dispatcher.BeginInvoke(new Action(delegate
            {
                LyricsService.Log("measured w=" + ActualWidth.ToString("0.0", CultureInfo.InvariantCulture) +
                                  " h=" + ActualHeight.ToString("0.0", CultureInfo.InvariantCulture));
                ApplyControlsPos();
                ClampToScreen();
                {   // sizing probe: who is narrower, the window or its content?
                    FrameworkElement host = _artHost;
                    LyricsService.Log("size-probe win=" + Width.ToString("0.0", CultureInfo.InvariantCulture)
                        + " act=" + ActualWidth.ToString("0.0", CultureInfo.InvariantCulture)
                        + " card=" + _card.ActualWidth.ToString("0.0", CultureInfo.InvariantCulture)
                        + " content=" + _content.ActualWidth.ToString("0.0", CultureInfo.InvariantCulture)
                        + " art=" + (host == null ? -1 : host.ActualWidth).ToString("0.0", CultureInfo.InvariantCulture)
                        + " artLeft=" + (host == null ? -1 : Canvas.GetLeft(host)).ToString("0.0", CultureInfo.InvariantCulture)
                        + " scale=" + _cfg.Scale.ToString("0.00", CultureInfo.InvariantCulture)
                        + " hostScale=" + ((ScaleTransform)_shadowHost.LayoutTransform).ScaleX.ToString("0.00", CultureInfo.InvariantCulture)
                        + " artPt=" + host.TranslatePoint(new Point(0, 0), this).ToString()
                        + " hostW=" + _shadowHost.ActualWidth.ToString("0.0", CultureInfo.InvariantCulture)
                        + " shape=" + (_cfg.ArtShape ?? "?")
                        + " ell=" + (_artEllipse == null ? "-" : _artEllipse.Visibility + ( _artEllipse.Fill == null ? "/null" : "/fill"))
                        + " sq=" + (_artSquare == null ? "-" : _artSquare.Visibility + (_artSquare.Fill == null ? "/null" : "/fill"))
                        + " artHostOp=" + (_artHost == null ? -1 : _artHost.Opacity).ToString("0.00", CultureInfo.InvariantCulture)
                        + " cardW=" + _card.ActualWidth.ToString("0.0", CultureInfo.InvariantCulture));
                }
                LyricsService.Log("layout title=" + _title.ActualHeight.ToString("0.0", CultureInfo.InvariantCulture) +
                                  " lyric=" + _lyric.ActualHeight.ToString("0.0", CultureInfo.InvariantCulture) +
                                  " bottom=" + _controls.ActualHeight.ToString("0.0", CultureInfo.InvariantCulture) +
                                  " art=" + _artEllipse.ActualHeight.ToString("0.0", CultureInfo.InvariantCulture) +
                                  " barW=" + _barTrack.ActualWidth.ToString("0.0", CultureInfo.InvariantCulture) +
                                  " colW=" + _content.ActualWidth.ToString("0.0", CultureInfo.InvariantCulture) +
                                  " edgeT=" + EdgeX(_title).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " edgeL=" + EdgeX(_lyric).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " edgeB=" + EdgeX(_barTrack).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " edgeC=" + EdgeX(_controls).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " edgeTL=" + EdgeX0(_title).ToString("0.0", CultureInfo.InvariantCulture) +

                                  " leftT=" + EdgeX0(_title).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " leftL=" + EdgeX0(_lyric).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " leftC=" + EdgeX0(_controls).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " btnW=" + _controls.ActualWidth.ToString("0.0", CultureInfo.InvariantCulture) +
                                  " leftB=" + EdgeX0(_barTrack).ToString("0.0", CultureInfo.InvariantCulture));
                LyricsService.Log("bar track y=" + EdgeY(_barTrack).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " h=" + (_barTrack.ActualHeight * DpiScale()).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " | fill y=" + EdgeY(_barFill).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " h=" + (_barFill.ActualHeight * DpiScale()).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " w=" + _barFill.ActualWidth.ToString("0.0", CultureInfo.InvariantCulture));
            }), DispatcherPriority.Loaded);
        }

        void ScheduleClamp()
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                ClampToScreen();
                RememberPosition();
                _cfg.SaveDebounced();
            }), DispatcherPriority.Loaded);
        }

        void AttachDisplayHook()
        {
            if (_displayHook != null) return;
            _displayHook = delegate
            {
                ScheduleClamp();
                // A scale change does not always reach a hidden layered window: verify and, if WPF
                // is still rendering with the old DPI, let the watchdog restart us (see DpiWatch).
                DpiWatch.Check(this, new WindowInteropHelper(this).Handle, "display_changed");
            };
            try { Microsoft.Win32.SystemEvents.DisplaySettingsChanged += _displayHook; } catch { }
        }

        void DetachDisplayHook()
        {
            if (_displayHook == null) return;
            try { Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= _displayHook; } catch { }
            _displayHook = null;
        }

        Rect WorkArea()
        {
            // Use the monitor the card is on, not the primary work area: on a secondary
            // screen SystemParameters.WorkArea would clamp and snap the card back to the
            // primary display. GetMonitorInfo returns device pixels; convert with the
            // window's current DPI scale so the result stays in WPF DIPs.
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    IntPtr mon = Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST);
                    Native.MONITORINFO mi = new Native.MONITORINFO();
                    mi.cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO));
                    if (Native.GetMonitorInfo(mon, ref mi))
                    {
                        double sc = DpiScale();
                        if (sc <= 0) sc = 1.0;
                        return new Rect(mi.rcWork.Left / sc, mi.rcWork.Top / sc,
                                        (mi.rcWork.Right - mi.rcWork.Left) / sc,
                                        (mi.rcWork.Bottom - mi.rcWork.Top) / sc);
                    }
                }
            }
            catch { }
            return SystemParameters.WorkArea;
        }

        double ActualW()
        {
            double w = ActualWidth;
            if (w < 1) w = (CardWidthNow() + _pad * 2) * _cfg.Scale;
            return w;
        }

        double ActualH()
        {
            double h = ActualHeight;
            if (h < 1) h = (CardH + _pad * 2) * _cfg.Scale;
            return h;
        }

        void PlaceInitial()
        {
            Rect wa = WorkArea();
            double w = (CardWidthNow() + _pad * 2) * _cfg.Scale;
            double h = (CardH + _pad * 2) * _cfg.Scale;

            double pad = _pad * _cfg.Scale;
            bool ok = !double.IsNaN(_cfg.Left) && !double.IsNaN(_cfg.Top)
                      && _cfg.Left > wa.Left - 40 && _cfg.Left < wa.Right - 80
                      && _cfg.Top > wa.Top - 40 && _cfg.Top < wa.Bottom - 60;
            if (ok)
            {
                // cfg.Left/Top are card coordinates; the window has a ShadowPad gutter around it
                Left = _cfg.Left - _pad * _cfg.Scale;
                Top = _cfg.Top - _pad * _cfg.Scale;
                ClampToScreen();
            }
            else
            {
                // Right edge of the visible card, not the transparent gutter.
                Left = wa.Right - 12 - (w - pad * 2) - pad;
                Top = wa.Top + 12 - pad;
            }
        }

        void ClampToScreen()
        {
            Rect wa = WorkArea();
            double w = ActualW();
            double h = ActualH();
            // Clamp the card, not the window: the transparent gutter may hang off-screen so the
            // card can still be dragged to the very edge.
            double pad = _pad * _cfg.Scale;
            double cw = w - pad * 2, ch = h - pad * 2;
            if (Left + pad + cw > wa.Right) Left = wa.Right - cw - pad - 1;
            if (Top + pad + ch > wa.Bottom) Top = wa.Bottom - ch - pad - 1;
            if (Left + pad < wa.Left) Left = wa.Left - pad;
            if (Top + pad < wa.Top) Top = wa.Top - pad;
        }

    }
}
