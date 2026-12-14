// ---------------------------------------------------------------------------
// ColorPage.cs  ·  the full-page colour picker (replaces ColorLibraryWindow).
//
// A colour row's "..." chip opens this as a temporary appearance stop
// (_lookPage == "color"): the rail is hidden, a back button returns to the
// previous stop and its scroll offset. Dragging previews on the card live but
// does NOT write config.ini: Config.SuppressAutoSave keeps the 400 ms debounced
// save quiet, 确认 commits with Save(), 取消 writes the original value back.
// Alpha is only offered for "fill" colours (bar / bars / radial / panel / outline);
// the three text colours stay opaque on purpose.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Amc
{
    public partial class MainWindow
    {
        const double CpW = 236.0, CpH = 168.0;

        string _cpTitle = "";
        string _cpFrom = "board";
        string _cpOriginal = "";
        Action<string> _cpApply;
        double _cpScroll;
        bool _cpAlphaOk;
        double _cpH, _cpS, _cpV;
        int _cpA = 255;
        WriteableBitmap _cpBmp;
        Border _cpCursor, _cpHueMark, _cpAlphaMark;
        Border _cpPreviewNew;
        TextBox _cpHex, _cpRBox, _cpGBox, _cpBBox, _cpABox;
        Action<double> _cpSetR, _cpSetG, _cpSetB, _cpSetA;
        DateTime _cpLastLive = DateTime.MinValue;
        bool _cpSync;

        /// <summary>Open the picker for one colour row. <paramref name="apply"/> is the row's own
        /// setter (it writes _cfg and repaints the card); persistence is suppressed here.</summary>
        void OpenColorPage(string title, string current, Action<string> apply, bool allowAlpha)
        {
            _cpTitle = title ?? "";
            _cpApply = apply;
            _cpAlphaOk = allowAlpha;
            _cpOriginal = current ?? "";
            _cpFrom = _lookPage == "color" ? "board" : _lookPage;
            _cpScroll = _scroll == null ? 0.0 : _scroll.VerticalOffset;
            Color c;
            if (!ColorPicker.ParseHex(_cpOriginal, out c)) c = Color.FromRgb(0xF2, 0xF3, 0xF5);
            _cpA = allowAlpha ? (int)c.A : 255;
            ColorPicker.RgbToHsv(c.R / 255.0, c.G / 255.0, c.B / 255.0, out _cpH, out _cpS, out _cpV);
            Config.SuppressAutoSave = true;
            _lookPage = "color";
            _pageSwitch = true;
            _scrollTopOnce = true;
            SetPage("look");
        }

        Color CpColor()
        {
            return ColorPicker.FromHsv(_cpH, _cpS, _cpV, _cpAlphaOk ? _cpA : 255);
        }

        void CloseColorPage(bool commit)
        {
            if (!commit && _cpApply != null) _cpApply(_cpOriginal);
            Config.SuppressAutoSave = false;
            if (commit && _cpApply != null)
            {
                RememberRecent(ColorPicker.FormatHex(CpColor(), _cpAlphaOk));
                _cfg.Save();
            }
            _lookPage = _cpFrom;
            _pendingScroll = _cpScroll;
            _pageSwitch = true;
            SetPage("look");
        }

        void RememberRecent(string hex)
        {
            List<string> list = new List<string>();
            string[] old = (_cfg.RecentColors ?? "").Split(';');
            for (int i = 0; i < old.Length; i++)
            {
                string h = old[i].Trim();
                if (h.Length == 0) continue;
                if (string.Equals(h, hex, StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(h);
            }
            list.Insert(0, hex);
            while (list.Count > 12) list.RemoveAt(list.Count - 1);
            _cfg.RecentColors = string.Join(";", list.ToArray());
        }

        static Brush CpChecker()
        {
            var group = new DrawingGroup();
            var dark = new SolidColorBrush(Color.FromRgb(0x2E, 0x31, 0x35));
            var light = new SolidColorBrush(Color.FromRgb(0x3A, 0x3D, 0x42));
            group.Children.Add(new GeometryDrawing(light, null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
            group.Children.Add(new GeometryDrawing(dark, null, new RectangleGeometry(new Rect(0, 0, 4, 4))));
            group.Children.Add(new GeometryDrawing(dark, null, new RectangleGeometry(new Rect(4, 4, 4, 4))));
            var db = new DrawingBrush(group);
            db.TileMode = TileMode.Tile;
            db.Viewport = new Rect(0, 0, 8, 8);
            db.ViewportUnits = BrushMappingMode.Absolute;
            db.Stretch = Stretch.None;
            db.Freeze();
            return db;
        }

        Border CpSwatch(Color c)
        {
            var b = new Border
            {
                Width = 120.0,
                Height = 46.0,
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                Background = CpChecker()
            };
            b.Child = new Border
            {
                CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(c)
            };
            return b;
        }

        TextBox CpBox(string text, double width)
        {
            return new TextBox
            {
                Text = text,
                Width = width,
                Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                Foreground = new SolidColorBrush(TextMain),
                BorderBrush = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CaretBrush = new SolidColorBrush(TextMain),
                Padding = new Thickness(5, 2, 5, 2),
                FontFamily = new FontFamily("Consolas, Segoe UI"),
                VerticalContentAlignment = VerticalAlignment.Center
            };
        }

        Grid CpBar(double max, double value, Action<double> changed, out Action<double> setter)
        {
            const double W = 150.0, H = 18.0, KNOB = 12.0;
            var g = new Grid { Width = W, Height = H, Background = Brushes.Transparent, Cursor = Cursors.Hand };
            var track = new Border
            {
                Height = 4,
                CornerRadius = new CornerRadius(2),
                VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromArgb(44, 255, 255, 255))
            };
            g.Children.Add(track);
            var fill = new Border
            {
                Height = 4,
                CornerRadius = new CornerRadius(2),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Color.FromArgb(200, 246, 247, 249))
            };
            g.Children.Add(fill);
            var knob = new Border
            {
                Width = KNOB,
                Height = KNOB,
                CornerRadius = new CornerRadius(KNOB / 2.0),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Color.FromRgb(246, 247, 249))
            };
            g.Children.Add(knob);

            Action<double> set = null;
            set = delegate(double v)
            {
                v = Math.Max(0.0, Math.Min(max, v));
                double t = max <= 0.0 ? 0.0 : v / max;
                double x = t * (W - KNOB);
                fill.Width = Math.Max(2.0, x);
                knob.Margin = new Thickness(x, 0, 0, 0);
            };
            setter = set;
            set(value);

            bool down = false;
            g.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                down = true;
                g.CaptureMouse();
                CpBarFromPoint(g, e, W, KNOB, max, set, changed);
            };
            g.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (down) CpBarFromPoint(g, e, W, KNOB, max, set, changed);
            };
            g.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (!down) return;
                down = false;
                g.ReleaseMouseCapture();
                CpBarFromPoint(g, e, W, KNOB, max, set, changed);
                CpFlushLive();
            };
            return g;
        }

        void CpBarFromPoint(FrameworkElement g, MouseEventArgs e, double w, double knob, double max, Action<double> set, Action<double> changed)
        {
            Point p = e.GetPosition(g);
            double t = (p.X - knob / 2.0) / Math.Max(1.0, w - knob);
            t = Math.Max(0.0, Math.Min(1.0, t));
            set(t * max);
            changed(t * max);
        }

        /// <summary>Push the picker state into every widget without firing their handlers.</summary>
        void CpSyncUi()
        {
            _cpSync = true;
            try
            {
                Color c = CpColor();
                if (_cpPreviewNew != null) _cpPreviewNew.Background = new SolidColorBrush(c);
                if (_cpCursor != null)
                {
                    Canvas.SetLeft(_cpCursor, _cpS * (CpW - 1.0) - 7.0);
                    Canvas.SetTop(_cpCursor, (1.0 - _cpV) * (CpH - 1.0) - 7.0);
                }
                if (_cpHueMark != null) _cpHueMark.Margin = new Thickness(_cpH / 360.0 * (CpW - 10.0), 0, 0, 0);
                if (_cpAlphaMark != null) _cpAlphaMark.Margin = new Thickness(_cpA / 255.0 * (CpW - 10.0), 0, 0, 0);
                if (_cpSetR != null) _cpSetR(c.R);
                if (_cpSetG != null) _cpSetG(c.G);
                if (_cpSetB != null) _cpSetB(c.B);
                if (_cpSetA != null) _cpSetA(_cpA);
                if (_cpRBox != null) _cpRBox.Text = c.R.ToString(CultureInfo.InvariantCulture);
                if (_cpGBox != null) _cpGBox.Text = c.G.ToString(CultureInfo.InvariantCulture);
                if (_cpBBox != null) _cpBBox.Text = c.B.ToString(CultureInfo.InvariantCulture);
                if (_cpABox != null) _cpABox.Text = _cpA.ToString(CultureInfo.InvariantCulture);
                if (_cpHex != null) _cpHex.Text = ColorPicker.FormatHex(c, _cpAlphaOk);
            }
            finally { _cpSync = false; }
        }

        /// <summary>Preview on the card (throttled; config is NOT written while the page is open).</summary>
        void CpLiveApply()
        {
            if (_cpSync) return;
            CpSyncUi();
            DateTime now = DateTime.UtcNow;
            if ((now - _cpLastLive).TotalMilliseconds < 60.0) return;
            _cpLastLive = now;
            if (_cpApply != null) _cpApply(ColorPicker.FormatHex(CpColor(), _cpAlphaOk));
        }

        void CpFlushLive()
        {
            _cpLastLive = DateTime.MinValue;
            CpSyncUi();
            if (_cpApply != null) _cpApply(ColorPicker.FormatHex(CpColor(), _cpAlphaOk));
        }

        /// <summary>One RGB channel edit (slider or text box). Keeps hue stable where possible.</summary>
        void CpSetChannel(int which, int v)
        {
            v = Math.Max(0, Math.Min(255, v));
            if (which == 3) { _cpA = v; CpLiveApply(); return; }
            Color c = CpColor();
            int r = c.R, g = c.G, b = c.B;
            if (which == 0) r = v; else if (which == 1) g = v; else b = v;
            ColorPicker.RgbToHsv(r / 255.0, g / 255.0, b / 255.0, out _cpH, out _cpS, out _cpV);
            CpLiveApply();
        }

        FrameworkElement CpChannelRow(string label, int value, int which, out TextBox box, out Action<double> setter)
        {
            Action<double> set = null;
            Grid bar = CpBar(255.0, value, delegate(double d) { CpSetChannel(which, (int)Math.Round(d)); }, out set);
            setter = set;
            TextBox tb = CpBox(value.ToString(CultureInfo.InvariantCulture), 46.0);
            box = tb;
            tb.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { CpCommitBox(tb, which); e.Handled = true; }
            };
            tb.LostFocus += delegate { CpCommitBox(tb, which); };
            var wrap = new StackPanel { Orientation = Orientation.Horizontal };
            wrap.Children.Add(bar);
            TextBlock sp = new TextBlock { Width = 8.0 };
            wrap.Children.Add(sp);
            wrap.Children.Add(tb);
            return Row(label, wrap);
        }

        void CpCommitBox(TextBox tb, int which)
        {
            if (_cpSync) return;
            int v;
            if (!int.TryParse(tb.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
            {
                CpSyncUi();
                return;
            }
            CpSetChannel(which, v);
            CpFlushLive();
        }

        UIElement ColorStop(StackPanel box)
        {
            box.Children.Add(Section(_cpTitle));

            // preview: current | new | hex
            var prev = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            Border cur = CpSwatch(CpColorOf(_cpOriginal));
            prev.Children.Add(cur);
            var sp1 = new TextBlock { Width = 10.0 };
            prev.Children.Add(sp1);
            _cpPreviewNew = CpSwatch(CpColor());
            prev.Children.Add(_cpPreviewNew);
            var sp2 = new TextBlock { Width = 12.0 };
            prev.Children.Add(sp2);
            _cpHex = CpBox(ColorPicker.FormatHex(CpColor(), _cpAlphaOk), 112.0);
            _cpHex.VerticalAlignment = VerticalAlignment.Center;
            _cpHex.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { CpCommitHex(); e.Handled = true; }
            };
            _cpHex.LostFocus += delegate { CpCommitHex(); };
            prev.Children.Add(_cpHex);
            box.Children.Add(prev);

            // the HSV square + hue/alpha bars
            _cpBmp = new WriteableBitmap((int)CpW, (int)CpH, 96, 96, PixelFormats.Bgra32, null);
            ColorPicker.FillSquare(_cpBmp, _cpH);
            var img = new Image { Width = CpW, Height = CpH, Stretch = Stretch.Fill, Source = _cpBmp };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var layer = new Canvas { Width = CpW, Height = CpH, Background = Brushes.Transparent, Cursor = Cursors.Cross };
            _cpCursor = new Border
            {
                Width = 14.0, Height = 14.0, CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(2),
                BorderBrush = new SolidColorBrush(Color.FromRgb(255, 255, 255)),
                IsHitTestVisible = false
            };
            layer.Children.Add(_cpCursor);
            var square = new Grid { Width = CpW, Height = CpH, HorizontalAlignment = HorizontalAlignment.Left };
            square.Children.Add(img);
            square.Children.Add(layer);

            bool sqDown = false;
            layer.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                sqDown = true;
                layer.CaptureMouse();
                CpSquareFromPoint(layer, e);
            };
            layer.MouseMove += delegate(object s, MouseEventArgs e) { if (sqDown) CpSquareFromPoint(layer, e); };
            layer.MouseLeftButtonUp += delegate
            {
                if (!sqDown) return;
                sqDown = false;
                layer.ReleaseMouseCapture();
                CpFlushLive();
            };

            // hue gradient bar
            var hueBrush = new LinearGradientBrush();
            hueBrush.StartPoint = new Point(0, 0.5);
            hueBrush.EndPoint = new Point(1, 0.5);
            for (int i = 0; i <= 6; i++)
                hueBrush.GradientStops.Add(new GradientStop(ColorPicker.FromHsv(i * 60.0, 1.0, 1.0, 255), i / 6.0));
            hueBrush.Freeze();
            Border hueTrack = CpGradientBar(hueBrush);
            _cpHueMark = CpBarMark(hueTrack);
            var hueHost = new Grid { Width = CpW, Height = 16, HorizontalAlignment = HorizontalAlignment.Left, Cursor = Cursors.Hand, Margin = new Thickness(0, 10, 0, 0) };
            hueHost.Children.Add(hueTrack);
            hueHost.Children.Add(_cpHueMark);
            bool hueDown = false;
            hueHost.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { hueDown = true; hueHost.CaptureMouse(); CpHueFromPoint(hueHost, e); };
            hueHost.MouseMove += delegate(object s, MouseEventArgs e) { if (hueDown) CpHueFromPoint(hueHost, e); };
            hueHost.MouseLeftButtonUp += delegate { if (hueDown) { hueDown = false; hueHost.ReleaseMouseCapture(); CpFlushLive(); } };

            var bars = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(12, 0, 0, 0) };
            bars.Children.Add(hueHost);

            if (_cpAlphaOk)
            {
                Color c = CpColor();
                var ab = new LinearGradientBrush();
                ab.StartPoint = new Point(0, 0.5);
                ab.EndPoint = new Point(1, 0.5);
                ab.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0.0));
                ab.GradientStops.Add(new GradientStop(Color.FromArgb(255, c.R, c.G, c.B), 1.0));
                ab.Freeze();
                Border alphaTrack = CpGradientBar(ab);
                _cpAlphaMark = CpBarMark(alphaTrack);
                var alphaHost = new Grid { Width = CpW, Height = 16, HorizontalAlignment = HorizontalAlignment.Left, Cursor = Cursors.Hand, Margin = new Thickness(0, 8, 0, 0) };
                alphaHost.Children.Add(alphaTrack);
                alphaHost.Children.Add(_cpAlphaMark);
                bool alDown = false;
                alphaHost.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { alDown = true; alphaHost.CaptureMouse(); CpAlphaFromPoint(alphaHost, e); };
                alphaHost.MouseMove += delegate(object s, MouseEventArgs e) { if (alDown) CpAlphaFromPoint(alphaHost, e); };
                alphaHost.MouseLeftButtonUp += delegate { if (alDown) { alDown = false; alphaHost.ReleaseMouseCapture(); CpFlushLive(); } };
                bars.Children.Add(alphaHost);
            }

            var pickRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            pickRow.Children.Add(square);
            pickRow.Children.Add(bars);
            box.Children.Add(pickRow);

            int r = CpColor().R, g = CpColor().G, b = CpColor().B;
            box.Children.Add(CpChannelRow(Strings.T("lbl.pickR"), r, 0, out _cpRBox, out _cpSetR));
            box.Children.Add(CpChannelRow(Strings.T("lbl.pickG"), g, 1, out _cpGBox, out _cpSetG));
            box.Children.Add(CpChannelRow(Strings.T("lbl.pickB"), b, 2, out _cpBBox, out _cpSetB));
            if (_cpAlphaOk) box.Children.Add(CpChannelRow(Strings.T("lbl.pickAlpha"), _cpA, 3, out _cpABox, out _cpSetA));

            // recent colours
            box.Children.Add(Section(Strings.T("lbl.pickRecent")));
            var recents = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            string[] rs = (_cfg.RecentColors ?? "").Split(';');
            for (int i = 0; i < rs.Length; i++)
            {
                Color rc;
                if (!ColorPicker.ParseHex(rs[i], out rc)) continue;
                Border dot = CpDot(rc, 24.0);
                dot.Margin = new Thickness(0, 0, 6, 6);
                dot.Cursor = Cursors.Hand;
                string pick = rs[i].Trim();
                dot.MouseLeftButtonUp += delegate
                {
                    Color pc;
                    if (!ColorPicker.ParseHex(pick, out pc)) return;
                    _cpA = _cpAlphaOk ? (int)pc.A : 255;
                    ColorPicker.RgbToHsv(pc.R / 255.0, pc.G / 255.0, pc.B / 255.0, out _cpH, out _cpS, out _cpV);
                    CpFlushLive();
                    RefreshAlphaPreview();
                };
                recents.Children.Add(dot);
            }
            if (recents.Children.Count == 0)
                recents.Children.Add(Hint(Strings.T("lbl.pickNoRecent")));
            box.Children.Add(recents);

            var foot = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            foot.Children.Add(Pill(Strings.T("common.cancel"), delegate { CloseColorPage(false); }, false));
            var spc = new TextBlock { Width = 10.0 };
            foot.Children.Add(spc);
            foot.Children.Add(Pill(Strings.T("common.ok"), delegate { CloseColorPage(true); }, true));
            box.Children.Add(foot);

            CpSyncUi();
            return box;
        }

        static Color CpColorOf(string hex)
        {
            Color c;
            if (!ColorPicker.ParseHex(hex, out c)) return Color.FromRgb(0xF2, 0xF3, 0xF5);
            return c;
        }

        Border CpGradientBar(Brush fill)
        {
            return new Border
            {
                Width = CpW,
                Height = 14.0,
                CornerRadius = new CornerRadius(4),
                Background = fill,
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Left
            };
        }

        Border CpBarMark(FrameworkElement host)
        {
            return new Border
            {
                Width = 10.0,
                Height = 18.0,
                CornerRadius = new CornerRadius(3),
                BorderThickness = new Thickness(2),
                BorderBrush = new SolidColorBrush(Color.FromRgb(255, 255, 255)),
                Background = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        Border CpDot(Color c, double size)
        {
            var outer = new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(4),
                Background = CpChecker(),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255))
            };
            outer.Child = new Border { CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(c) };
            return outer;
        }

        void CpSquareFromPoint(Canvas layer, MouseEventArgs e)
        {
            Point p = e.GetPosition(layer);
            _cpS = ColorPicker.Clamp(p.X / (CpW - 1.0), 0.0, 1.0);
            _cpV = 1.0 - ColorPicker.Clamp(p.Y / (CpH - 1.0), 0.0, 1.0);
            CpLiveApply();
        }

        void CpHueFromPoint(Grid host, MouseEventArgs e)
        {
            Point p = e.GetPosition(host);
            double t = ColorPicker.Clamp((p.X - 5.0) / (CpW - 10.0), 0.0, 1.0);
            _cpH = t * 360.0;
            ColorPicker.FillSquare(_cpBmp, _cpH);
            CpLiveApply();
        }

        void CpAlphaFromPoint(Grid host, MouseEventArgs e)
        {
            Point p = e.GetPosition(host);
            double t = ColorPicker.Clamp((p.X - 5.0) / (CpW - 10.0), 0.0, 1.0);
            _cpA = (int)Math.Round(t * 255.0);
            CpLiveApply();
        }

        void CpCommitHex()
        {
            if (_cpSync || _cpHex == null) return;
            Color c;
            if (!ColorPicker.ParseHex(_cpHex.Text, out c))
            {
                CpSyncUi();
                _cpHex.Text = ColorPicker.FormatHex(CpColor(), _cpAlphaOk);
                return;
            }
            _cpA = _cpAlphaOk ? (int)c.A : 255;
            ColorPicker.RgbToHsv(c.R / 255.0, c.G / 255.0, c.B / 255.0, out _cpH, out _cpS, out _cpV);
            CpFlushLive();
        }

        void RefreshAlphaPreview()
        {
            CpSyncUi();
        }
    }
}
