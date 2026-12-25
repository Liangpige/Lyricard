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
        TextBlock _cpReadout;
        LinearGradientBrush _cpAlphaBrush;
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

        /// <summary>QA-only entry used by --studio-color: show the picker with any sample
        /// colour, optionally with alpha, without touching the saved configuration.</summary>
        public void ShowColorStudy(string title, string current, bool allowAlpha)
        {
            OpenColorPage(title, current, null, allowAlpha);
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
            var dark = new SolidColorBrush(StudioPalette.Mix(StudioPalette.SurfaceAlt, StudioPalette.Paper, 0.35));
            var light = new SolidColorBrush(StudioPalette.Mix(StudioPalette.SurfaceAlt, StudioPalette.Ink, 0.10));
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
                Width = 132.0,
                Height = 50.0,
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                BorderBrush = StudioKit.B(StudioPalette.LineStrong),
                Background = CpChecker()
            };
            b.Child = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(c)
            };
            return b;
        }

        TextBox CpBox(string text, double width)
        {
            var tb = new TextBox
            {
                Text = text,
                Width = width,
                Height = 28.0,
                Background = StudioKit.B(StudioPalette.SurfaceAlt),
                Foreground = StudioKit.B(StudioPalette.Ink),
                BorderBrush = StudioKit.B(StudioPalette.LineStrong),
                BorderThickness = new Thickness(1),
                CaretBrush = StudioKit.B(StudioPalette.Ink),
                SelectionBrush = StudioKit.B(StudioPalette.Accent),
                Padding = new Thickness(5, 3, 5, 2),
                FontSize = 11.2,
                FontFamily = new FontFamily("Consolas, Segoe UI"),
                TextAlignment = width <= 60 ? TextAlignment.Center : TextAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            tb.GotFocus += delegate { tb.BorderBrush = StudioKit.B(StudioPalette.Teal); };
            tb.LostFocus += delegate { tb.BorderBrush = StudioKit.B(StudioPalette.LineStrong); };
            return tb;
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
                Background = StudioKit.B(StudioPalette.PaperDeep)
            };
            g.Children.Add(track);
            var fill = new Border
            {
                Height = 4,
                CornerRadius = new CornerRadius(2),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = StudioKit.B(StudioPalette.Teal)
            };
            g.Children.Add(fill);
            var knob = new Border
            {
                Width = KNOB,
                Height = KNOB,
                CornerRadius = new CornerRadius(KNOB / 2.0),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = StudioKit.B(StudioPalette.Surface),
                BorderBrush = StudioKit.B(StudioPalette.Teal),
                BorderThickness = new Thickness(2)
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
                // The outer swatch keeps its warm checker; only the inner layer takes the live colour.
                if (_cpPreviewNew != null)
                {
                    Border inner = _cpPreviewNew.Child as Border;
                    if (inner != null) inner.Background = new SolidColorBrush(c);
                }
                if (_cpAlphaBrush != null && _cpAlphaBrush.GradientStops.Count >= 2)
                {
                    _cpAlphaBrush.GradientStops[0].Color = Color.FromArgb(0, c.R, c.G, c.B);
                    _cpAlphaBrush.GradientStops[1].Color = Color.FromArgb(255, c.R, c.G, c.B);
                }
                if (_cpReadout != null)
                {
                    _cpReadout.Text = "H " + Math.Round(_cpH).ToString("000", CultureInfo.InvariantCulture) + "\u00b0"
                        + "   S " + Math.Round(_cpS * 100.0).ToString("000", CultureInfo.InvariantCulture) + "%"
                        + "   V " + Math.Round(_cpV * 100.0).ToString("000", CultureInfo.InvariantCulture) + "%";
                }
                if (_cpCursor != null)
                {
                    Canvas.SetLeft(_cpCursor, _cpS * (CpW - 1.0) - 8.0);
                    Canvas.SetTop(_cpCursor, (1.0 - _cpV) * (CpH - 1.0) - 8.0);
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
            var wrap = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            wrap.Children.Add(bar);
            TextBlock sp = new TextBlock { Width = 8.0 };
            wrap.Children.Add(sp);
            wrap.Children.Add(tb);
            // Two channel cells share a row; a fixed 44 DIP label column keeps all
            // four bars aligned without relying on the wider generic Row helper.
            var row = new Grid { VerticalAlignment = VerticalAlignment.Center };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44.0) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock cap = StudioKit.Label(label, 10.8, StudioPalette.Muted, FontWeights.Normal);
            cap.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(cap);
            Grid.SetColumn(wrap, 1);
            row.Children.Add(wrap);
            return row;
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

        /// <summary>The colour study: an ink-green atelier with two swatches, an HSV
        /// plate, compact channel controls and one quiet footer. Everything previews live;
        /// only Confirm writes the colour and records it in recents.</summary>
        UIElement ColorStop(StackPanel box)
        {
            var main = new StackPanel();
            main.Children.Add(StudioKit.Overline("COLOR STUDY", StudioPalette.Brass));
            string title = string.IsNullOrEmpty(_cpTitle) ? Strings.T("color.studio.fallback") : _cpTitle;
            TextBlock heading = StudioKit.Label(title, 18.5, StudioPalette.Ink, FontWeights.SemiBold);
            heading.Margin = new Thickness(0, 3, 0, 9);
            main.Children.Add(heading);

            // original | live preview | hex
            var preview = new Grid();
            preview.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            preview.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            preview.ColumnDefinitions.Add(new ColumnDefinition());
            StackPanel original = CpPreviewGroup(Strings.T("color.studio.original"), CpSwatch(CpColorOf(_cpOriginal)));
            original.Margin = new Thickness(0, 0, 14, 0);
            preview.Children.Add(original);
            _cpPreviewNew = CpSwatch(CpColor());
            StackPanel live = CpPreviewGroup(Strings.T("color.studio.live"), _cpPreviewNew);
            Grid.SetColumn(live, 1);
            preview.Children.Add(live);
            var hexGroup = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            TextBlock hexCap = StudioKit.Overline(Strings.T("color.studio.hex"), StudioPalette.Faint);
            hexCap.Margin = new Thickness(0, 0, 0, 5);
            hexGroup.Children.Add(hexCap);
            _cpHex = CpBox(ColorPicker.FormatHex(CpColor(), _cpAlphaOk), 112.0);
            _cpHex.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { CpCommitHex(); e.Handled = true; }
            };
            _cpHex.LostFocus += delegate { CpCommitHex(); };
            hexGroup.Children.Add(_cpHex);
            Grid.SetColumn(hexGroup, 2);
            preview.Children.Add(hexGroup);
            main.Children.Add(preview);
            main.Children.Add(new Border { Height = 1, Background = StudioKit.B(StudioPalette.Line), Margin = new Thickness(0, 12, 0, 11) });

            // The HSV plate sits in a shallow warm well, like a colour chart on a workbench.
            var well = new Border
            {
                Background = StudioKit.B(StudioPalette.SurfaceAlt),
                BorderBrush = StudioKit.B(StudioPalette.Line),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(10)
            };
            _cpBmp = new WriteableBitmap((int)CpW, (int)CpH, 96, 96, PixelFormats.Bgra32, null);
            ColorPicker.FillSquare(_cpBmp, _cpH);
            var img = new Image { Width = CpW, Height = CpH, Stretch = Stretch.Fill, Source = _cpBmp };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var layer = new Canvas { Width = CpW, Height = CpH, Background = Brushes.Transparent, Cursor = Cursors.Cross };
            _cpCursor = new Border
            {
                Width = 16.0, Height = 16.0, CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(170, StudioPalette.Sidebar.R, StudioPalette.Sidebar.G, StudioPalette.Sidebar.B)),
                IsHitTestVisible = false,
                Child = new Border
                {
                    Margin = new Thickness(1), CornerRadius = new CornerRadius(7),
                    BorderThickness = new Thickness(2),
                    BorderBrush = new SolidColorBrush(StudioPalette.Ink)
                }
            };
            layer.Children.Add(_cpCursor);
            var square = new Grid { Width = CpW, Height = CpH, HorizontalAlignment = HorizontalAlignment.Left };
            square.Clip = new RectangleGeometry(new Rect(0, 0, CpW, CpH), 10, 10);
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

            var hueBrush = new LinearGradientBrush();
            hueBrush.StartPoint = new Point(0, 0.5);
            hueBrush.EndPoint = new Point(1, 0.5);
            for (int i = 0; i <= 6; i++)
                hueBrush.GradientStops.Add(new GradientStop(ColorPicker.FromHsv(i * 60.0, 1.0, 1.0, 255), i / 6.0));
            hueBrush.Freeze();
            Border hueTrack = CpGradientBar(hueBrush);
            _cpHueMark = CpBarMark(hueTrack);
            var hueHost = new Grid { Width = CpW, Height = 18, HorizontalAlignment = HorizontalAlignment.Left, Cursor = Cursors.Hand };
            hueHost.Children.Add(hueTrack);
            hueHost.Children.Add(_cpHueMark);
            bool hueDown = false;
            hueHost.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { hueDown = true; hueHost.CaptureMouse(); CpHueFromPoint(hueHost, e); };
            hueHost.MouseMove += delegate(object s, MouseEventArgs e) { if (hueDown) CpHueFromPoint(hueHost, e); };
            hueHost.MouseLeftButtonUp += delegate { if (hueDown) { hueDown = false; hueHost.ReleaseMouseCapture(); CpFlushLive(); } };

            var bars = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            TextBlock hueCap = StudioKit.Overline(Strings.T("color.studio.hue"), StudioPalette.Faint);
            hueCap.Margin = new Thickness(0, 0, 0, 5);
            bars.Children.Add(hueCap);
            bars.Children.Add(hueHost);

            if (_cpAlphaOk)
            {
                Color c = CpColor();
                _cpAlphaBrush = new LinearGradientBrush();
                _cpAlphaBrush.StartPoint = new Point(0, 0.5);
                _cpAlphaBrush.EndPoint = new Point(1, 0.5);
                _cpAlphaBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0.0));
                _cpAlphaBrush.GradientStops.Add(new GradientStop(Color.FromArgb(255, c.R, c.G, c.B), 1.0));
                // Alpha fades over the checker, so transparency is visible before it is applied.
                var alphaTrack = new Grid { Width = CpW, Height = 14.0, HorizontalAlignment = HorizontalAlignment.Left };
                alphaTrack.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = CpChecker() });
                alphaTrack.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = _cpAlphaBrush });
                _cpAlphaMark = CpBarMark(alphaTrack);
                var alphaHost = new Grid { Width = CpW, Height = 18, HorizontalAlignment = HorizontalAlignment.Left, Cursor = Cursors.Hand };
                alphaHost.Children.Add(alphaTrack);
                alphaHost.Children.Add(_cpAlphaMark);
                bool alDown = false;
                alphaHost.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { alDown = true; alphaHost.CaptureMouse(); CpAlphaFromPoint(alphaHost, e); };
                alphaHost.MouseMove += delegate(object s, MouseEventArgs e) { if (alDown) CpAlphaFromPoint(alphaHost, e); };
                alphaHost.MouseLeftButtonUp += delegate { if (alDown) { alDown = false; alphaHost.ReleaseMouseCapture(); CpFlushLive(); } };
                TextBlock alphaCap = StudioKit.Overline(Strings.T("color.studio.alpha"), StudioPalette.Faint);
                alphaCap.Margin = new Thickness(0, 14, 0, 5);
                bars.Children.Add(alphaCap);
                bars.Children.Add(alphaHost);
            }

            _cpReadout = StudioKit.Label("", 9.5, StudioPalette.Faint, FontWeights.Normal, "Consolas, Segoe UI");
            _cpReadout.Margin = new Thickness(0, 15, 0, 0);
            bars.Children.Add(_cpReadout);

            var pickRow = new StackPanel { Orientation = Orientation.Horizontal };
            pickRow.Children.Add(square);
            pickRow.Children.Add(bars);
            well.Child = pickRow;
            main.Children.Add(well);

            int r = CpColor().R, g = CpColor().G, b = CpColor().B;
            var channels = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            channels.ColumnDefinitions.Add(new ColumnDefinition());
            channels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            channels.ColumnDefinitions.Add(new ColumnDefinition());
            channels.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            channels.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            FrameworkElement cr = CpChannelRow(Strings.T("lbl.pickR"), r, 0, out _cpRBox, out _cpSetR);
            cr.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetColumn(cr, 0); Grid.SetRow(cr, 0); channels.Children.Add(cr);
            FrameworkElement cg = CpChannelRow(Strings.T("lbl.pickG"), g, 1, out _cpGBox, out _cpSetG);
            cg.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetColumn(cg, 2); Grid.SetRow(cg, 0); channels.Children.Add(cg);
            FrameworkElement cb = CpChannelRow(Strings.T("lbl.pickB"), b, 2, out _cpBBox, out _cpSetB);
            Grid.SetColumn(cb, 0); Grid.SetRow(cb, 1); channels.Children.Add(cb);
            if (_cpAlphaOk)
            {
                FrameworkElement ca = CpChannelRow(Strings.T("lbl.pickAlpha"), _cpA, 3, out _cpABox, out _cpSetA);
                Grid.SetColumn(ca, 2); Grid.SetRow(ca, 1); channels.Children.Add(ca);
            }
            main.Children.Add(channels);

            var foot = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            foot.ColumnDefinitions.Add(new ColumnDefinition());
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock note = StudioKit.Hint(Strings.T("color.studio.note"));
            note.VerticalAlignment = VerticalAlignment.Center;
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(0, 0, 12, 0);
            foot.Children.Add(note);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Border cancel = StudioKit.Button(Strings.T("common.cancel"), delegate { CloseColorPage(false); }, "soft");
            cancel.Margin = new Thickness(0, 0, 8, 0);
            buttons.Children.Add(cancel);
            buttons.Children.Add(StudioKit.Button(Strings.T("common.ok"), delegate { CloseColorPage(true); }, "primary"));
            Grid.SetColumn(buttons, 1);
            foot.Children.Add(buttons);
            main.Children.Add(foot);
            box.Children.Add(StudioKit.Card(main, 20, 18));

            var recentBox = new StackPanel();
            recentBox.Children.Add(StudioKit.Heading(Strings.T("lbl.pickRecent")));
            var recents = new WrapPanel { Margin = new Thickness(0, 9, 0, 0) };
            string[] rs = (_cfg.RecentColors ?? "").Split(';');
            for (int i = 0; i < rs.Length; i++)
            {
                Color rc;
                if (!ColorPicker.ParseHex(rs[i], out rc)) continue;
                Border dot = CpDot(rc, 26.0);
                dot.Margin = new Thickness(0, 0, 7, 7);
                dot.Cursor = Cursors.Hand;
                dot.ToolTip = rs[i].Trim();
                var st = new ScaleTransform(1.0, 1.0);
                dot.RenderTransformOrigin = new Point(0.5, 0.5);
                dot.RenderTransform = st;
                dot.MouseEnter += delegate { UiMotion.Scale(st, 1.08, 110); };
                dot.MouseLeave += delegate { UiMotion.Scale(st, 1.0, 160); };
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
            {
                TextBlock none = StudioKit.Hint(Strings.T("lbl.pickNoRecent"));
                none.Margin = new Thickness(0, 8, 0, 0);
                recents.Children.Add(none);
            }
            recentBox.Children.Add(recents);
            box.Children.Add(StudioKit.Card(recentBox, 20, 16));

            CpSyncUi();
            return box;
        }
    }
}
