// ---------------------------------------------------------------------------
// CardWindow.Paint.cs
//
/// Painting: layout push, module colours, the progress bar, bars/radial reads and the glyph shapes.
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

        static SolidColorBrush White(double a)
        {
            return new SolidColorBrush(Color.FromArgb((byte)(a * 255), 255, 255, 255));
        }

        // "#RRGGBB" or "#AARRGGBB"; null / empty means "use the built-in colour".
        static Color? TryHex(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            string t = s.Trim();
            if (t.StartsWith("#")) t = t.Substring(1);
            try
            {
                if (t.Length == 6)
                    return Color.FromArgb(255,
                        Convert.ToByte(t.Substring(0, 2), 16),
                        Convert.ToByte(t.Substring(2, 2), 16),
                        Convert.ToByte(t.Substring(4, 2), 16));
                if (t.Length == 8)
                    return Color.FromArgb(
                        Convert.ToByte(t.Substring(0, 2), 16),
                        Convert.ToByte(t.Substring(2, 2), 16),
                        Convert.ToByte(t.Substring(4, 2), 16),
                        Convert.ToByte(t.Substring(6, 2), 16));
            }
            catch { }
            return null;
        }

        // Solid colour unless the module has a gradient: the start is always the resolved module
        // colour (manual or adaptive), so turning the backdrop switch on recolours the gradient
        // without losing the chosen end colour.
        Brush TextBrush(bool follow, string light, string dark, string handPicked, Color fallback,
                        bool gradient, string endHex, double angle)
        {
            Color start = Adapt(follow, light, dark, handPicked, fallback);
            if (!gradient) return new SolidColorBrush(start);
            Color end = start;
            Color picked;
            if (ParseHex(endHex, out picked)) end = picked;
            var br = new LinearGradientBrush(start, end, angle);
            br.MappingMode = BrushMappingMode.RelativeToBoundingBox;
            double rad = angle * Math.PI / 180.0;
            br.StartPoint = new Point(0.5 - 0.5 * Math.Cos(rad), 0.5 - 0.5 * Math.Sin(rad));
            br.EndPoint = new Point(0.5 + 0.5 * Math.Cos(rad), 0.5 + 0.5 * Math.Sin(rad));
            return br;
        }

        Brush BarTrackBrush()
        {
            if (_cfg.AdaptBar)
            {
                // A solid track would merge with a solid fill and the bar would read as one line,
                // so an unset track follows the fill's hue at arm's length instead.
                Color tc;
                if (ParseHex(_bgBright ? _cfg.BarTrackLight : _cfg.BarTrackDark, out tc)) return new SolidColorBrush(tc);
                return _bgBright ? new SolidColorBrush(Color.FromArgb(0x4D, 0x1B, 0x1B, 0x1F)) : White(0.30);
            }
            Color? c = TryHex(_cfg.BarColor);
            if (c.HasValue) return new SolidColorBrush(c.Value);
            return _cfg.ClearBg ? White(0.30) : White(0.16);
        }

        Brush BarFillBrush()
        {
            if (_cfg.AdaptBar) return new SolidColorBrush(AdaptPairColour(_cfg.BarFillLight, _cfg.BarFillDark, 0.92));
            Color? c = TryHex(_cfg.BarFillColor);
            if (c.HasValue) return new SolidColorBrush(c.Value);
            return White(0.92);
        }

        /// <summary>
        /// Recompute the layout and push it onto the living elements. Called after a look change
        /// and once when the window is built; nothing here creates or destroys visuals.
        /// </summary>
        void Render()
        {
            if (_canvas == null || _card == null) return;
            CardConfig model = Model;
            // Character caps live in the template as "may show N characters"; resolve them to a
            // width on a copy so the saved file keeps W auto and the cap stays live.
            CardConfig effective = model.Clone();
            effective.ResolveMaxCharsWidths();
            LayoutResult lay = LayoutEngine.Compute(effective, Metrics());
            // 背景边缘余量: LayoutEngine grows the card and pushes the boxes inward by the
            // margin. Move the window back by the same delta so the outer edge expands and the
            // text stays put. The very first pass only records the value -- the window has not
            // been placed yet and its saved position already matches this margin.
            double marginNow = _cfg.BgMargin > 0 ? _cfg.BgMargin : 0;
            if (!double.IsNaN(_marginShown))
            {
                double dm = marginNow - _marginShown;
                if (Math.Abs(dm) > 0.001 && !double.IsNaN(Left) && !double.IsNaN(Top))
                {
                    Left -= dm;
                    Top -= dm;
                }
            }
            _marginShown = marginNow;
            if (_suspendSize)
            {
                // content only; CommitCardSize() runs when the drag ends
                _pendingW = lay.CardW;
                _pendingH = lay.CardH;
            }
            else
            {
                ApplyCardSize(lay.CardW, lay.CardH, true);
            }
            if (_elem == null) _elem = new CardElements();
            _elem.Title = _hostTitle;
            _elem.Lyrics = _hostLyric;
            _elem.Progress = _barRow;
            _elem.Controls = _content;
            _elem.Cover = _artHost;
            _layout = lay;
            ModuleRenderer.Apply(_canvas, model, lay, _elem);
            ApplyControlsScale();
            ApplyControlsPos();
            PlaceArtist(model, lay);
            ApplyModuleCaps(lay);
            ApplyBars(lay);
            NotifyLayoutChanged();
        }

        void DrawDebugRects(LayoutResult lay)
        {
            if (_dbg == null)
            {
                _dbg = new Canvas { IsHitTestVisible = false };
                Panel root = null;
                if (_hostTitle != null) root = _hostTitle.Parent as Panel;
                if (root == null && Content is Panel) root = (Panel)Content;
                if (root != null) root.Children.Add(_dbg);
            }
            _dbg.Children.Clear();
            foreach (ModuleKind k in new ModuleKind[] { ModuleKind.Title, ModuleKind.Artist, ModuleKind.Lyrics, ModuleKind.Progress, ModuleKind.Cover, ModuleKind.Controls })
            {
                ModuleRect r;
                if (!lay.TryFind(k, out r)) continue;
                var b = new System.Windows.Shapes.Rectangle
                {
                    Width = Math.Max(1.0, r.W), Height = Math.Max(1.0, r.H),
                    Stroke = k == ModuleKind.Title ? Brushes.Red : k == ModuleKind.Artist ? Brushes.Lime : Brushes.DeepSkyBlue,
                    StrokeThickness = 1.0
                };
                Canvas.SetLeft(b, r.X); Canvas.SetTop(b, r.Y);
                _dbg.Children.Add(b);
            }
        }

        void LogGeometry(LayoutResult lay)
        {
            if (lay == null) return;
            ModuleRect rr;
            string parts = "";
            if (lay.TryFind(ModuleKind.Title, out rr)) parts += string.Format(" title={0:F0},{1:F0} {2:F0}x{3:F0}", rr.X, rr.Y, rr.W, rr.H);
            if (lay.TryFind(ModuleKind.Artist, out rr)) parts += string.Format(" artist={0:F0},{1:F0} {2:F0}x{3:F0}", rr.X, rr.Y, rr.W, rr.H);
            if (lay.TryFind(ModuleKind.Lyrics, out rr)) parts += string.Format(" lyrics={0:F0},{1:F0} {2:F0}x{3:F0}", rr.X, rr.Y, rr.W, rr.H);
            if (lay.TryFind(ModuleKind.Cover, out rr)) parts += string.Format(" cover={0:F0},{1:F0} {2:F0}x{3:F0}", rr.X, rr.Y, rr.W, rr.H);
            LyricsService.Log(string.Format("geo content={0:F0}x{1:F0} win={2:F0}x{3:F0} card={4:F0}x{5:F0} scale={6:F2} clear={7}{8}",
                lay.BoundsW, lay.BoundsH,
                Width, Height,
                _card == null ? -1 : _card.ActualWidth, _card == null ? -1 : _card.ActualHeight,
                _cfg.Scale, _cfg.ClearBg, parts));
        }

        /// <summary>Hex the radial spectrum should use for the current light/dark rule.</summary>
        string ResolveRadialColour()
        {
            string mode = _cfg.RadialAdaptMode;
            if (mode == "backdrop" || mode == "cover")
            {
                bool bright = mode == "cover" ? _artBright : _bgBright;
                return bright ? _cfg.RadialLight : _cfg.RadialDark;
            }
            return _cfg.RadialColor;
        }

        /// <summary>Changes whenever the colour the bars are painted with changes.</summary>
        string BarsColourKey()
        {
            // the key decides when the bars get rebuilt: following the backdrop means the verdict
            // itself is part of the key
            string state = "";
            if (_cfg.BarsAdaptMode == "cover") state = _artBright ? "|cover-light" : "|cover-dark";
            else if (_cfg.BarsAdaptMode == "backdrop") state = _bgBright ? "|light" : "|dark";
            return (_cfg.BarsColor ?? "") + "|" + (_cfg.BarsGradient ? "grad:" + (_cfg.BarsColor2 ?? "") : "solid") + "|" + _cfg.BarsAdaptMode + state;
        }

        /// <summary>Sizes and rebuilds the bar row from the template rect.</summary>
        void ApplyBars(LayoutResult lay)
        {
            if (_barsHost == null) return;
            ModuleRect r;
            if (lay == null || !lay.TryFind(ModuleKind.MusicBars, out r) || r.W < 8.0 || r.H < 4.0)
            {
                _barsHost.Visibility = Visibility.Collapsed;
                _bars = null;
                return;
            }
            _barsHost.Visibility = Visibility.Visible;
            _barsHost.Width = r.W;
            _barsHost.Height = r.H;
            Canvas.SetLeft(_barsHost, r.X);
            Canvas.SetTop(_barsHost, r.Y);

            // Count: the user's number wins; otherwise as many bars as the width can hold at the
            // configured thickness. Either way the bars must still fit, so the width is the ceiling.
            double barW = _cfg.BarsThickness;
            if (barW < 2.0) barW = 2.0;
            int fit = (int)(r.W / (barW * 1.9));
            if (fit < 2) fit = 2;
            int n = _cfg.BarsCount > 0 ? _cfg.BarsCount : fit;
            if (n > fit) n = fit;
            if (n < 2) n = 2;
            if (n > 96) n = 96;
            Color c = ResolveBarsColour();
            string ckey = BarsColourKey();
            string style = Config.NormalizeBarsStyle(_cfg.BarsStyle);
            bool wantPeak = _cfg.BarsPeak;
            if (_bars != null && _bars.Length == n && Math.Abs(_barsLastW - r.W) < 0.5 && Math.Abs(_barsLastH - r.H) < 0.5
                && Math.Abs(_barsLastT - barW) < 0.01 && style == _barsLastStyle && wantPeak == (_barPeaks != null))
            {
                // Same geometry, different colour: retint in place. This early return used to swallow
                // colour edits, so the row kept its old colour until the app was restarted.
                if (ckey != _barsColorKey)
                {
                    for (int i = 0; i < _bars.Length; i++) _bars[i].Fill = new SolidColorBrush(ResolveBarColour(i, _bars.Length));
                    _barsColorKey = ckey;
                    LyricsService.Log("bars recolour " + ckey + " -> #" + c.A.ToString("X2") + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"));
                }
                return;
            }

            _barsLastW = r.W;
            _barsLastStyle = style;
            _barsLastH = r.H;
            _barsLastT = barW;
            _bars = new Rectangle[n];
            _barsEnv = new double[n];
            _barsHost.Children.Clear();
            _barsColorKey = ckey;
            _barPeaks = wantPeak ? new Rectangle[n] : null;
            _barPeakV = wantPeak ? new double[n] : null;
            double bw = barW;
            // Spread the leftover over the n-1 gaps BETWEEN the bars, not over n slots, so the first
            // bar starts at the box's left edge and the last one ENDS ON the right edge. With the old
            // n-slot split the row always fell short by one gap (at 320 DIP that is ~4.7 DIP), so the
            // spectrum's right end never lined up with a full-width progress bar (2026-12-09).
            double gap = n > 1 ? (r.W - n * bw) / (n - 1) : 0;
            if (gap < 0.5) gap = 0.5;
            // Three looks, one row: line grows up from the floor, dot keeps a square footprint so
            // the cap reads as a round tick, mirror grows out of the vertical centre in both
            // directions. The mirror gap is what makes the row read as a waveform rather than a
            // spectrum, so it is a style of its own rather than a flag.
            double radius = style == "dot" ? bw * 0.5 : bw * 0.35;
            for (int i = 0; i < n; i++)
            {
                Rectangle q = new Rectangle { Width = bw, Height = 1.0, Fill = new SolidColorBrush(ResolveBarColour(i, n)), RadiusX = radius, RadiusY = radius };
                Canvas.SetLeft(q, i * (bw + gap));
                Canvas.SetTop(q, r.H - 1.0);
                _barsHost.Children.Add(q);
                _bars[i] = q;
            }
            if (_barPeaks != null)
            {
                for (int i = 0; i < n; i++)
                {
                    double capH = Math.Max(1.0, bw * 0.42);
                    Rectangle cap = new Rectangle
                    {
                        Width = bw,
                        Height = capH,
                        Fill = new SolidColorBrush(ResolveBarColour(i, n)),
                        Opacity = 0.85,
                        RadiusX = Math.Min(radius, capH * 0.5),
                        RadiusY = Math.Min(radius, capH * 0.5)
                    };
                    Canvas.SetLeft(cap, i * (bw + gap));
                    Canvas.SetTop(cap, r.H - capH);
                    _barsHost.Children.Add(cap);
                    _barPeaks[i] = cap;
                }
            }
        }

        /// <summary>
        /// One step of the bars. The level is the device peak (not a spectrum), so the shape comes from
        /// a fixed arch across the row plus a slow wobble per bar; attack is quick, release is slow, so
        /// the row breathes instead of flickering.
        /// </summary>
        void StepBars(bool playing, double dt)
        {
            if (_bars == null || _bars.Length == 0 || _barsEnv == null) return;
            // The row's colour is compared here, on the frame path, because every other entry point
            // (ApplyLook, Render) can be skipped while the card is idle or hidden. Cheap: one string
            // compare unless the colour actually changed.
            string ckeyNow = BarsColourKey();
            if (ckeyNow != _barsColorKey)
            {
                Color cNow = ResolveBarsColour();
                for (int i = 0; i < _bars.Length; i++) _bars[i].Fill = new SolidColorBrush(ResolveBarColour(i, _bars.Length));
                _barsColorKey = ckeyNow;
                LyricsService.Log("bars retint " + ckeyNow + " -> #" + cNow.A.ToString("X2") + cNow.R.ToString("X2") + cNow.G.ToString("X2") + cNow.B.ToString("X2"));
            }
            int n = _bars.Length;
            double h = _barsHost.Height;

            // Real band levels, and nothing but real band levels. When the capture is unavailable the
            // row reads as silence (all bars down) rather than switching to an invented shape: a row
            // that guesses is worse than a row that admits it has nothing to show.
            float[] bands = playing ? AudioSpectrum.Bands(n) : null;
            double t = _stepBarsClock++;
            double mid = (n - 1) / 2.0;

            for (int i = 0; i < n; i++)
            {
                double target;
                if (bands != null)
                {
                    // Bands arrive as linear amplitudes and a loud mix still only reaches ~0.4, so a
                    // straight mapping draws a low dashed line. A gamma lifts the middle of the range
                    // where most music lives, which is what makes the row read as a spectrum.
                    target = Math.Pow(bands[i], 0.62) * 1.05;
                    // A touch of the arch keeps the row from looking like noise on quiet passages.
                    double arch = 1.0 - Math.Abs(i - mid) / Math.Max(1.0, mid) * 0.18;
                    target *= arch;
                }
                else
                {
                    target = 0.0;
                }
                if (target > 1.0) target = 1.0;
                if (target < 0.0) target = 0.0;
                double cur = _barsEnv[i];
                // The attack/release coefficients are tuned per 30 fps frame (the rate the
                // presets were made on). Raising the tick must not make the row twice as jumpy,
                // so re-derive the per-frame alpha from dt: same curve per second.
                double k = target > cur ? _cfg.BarsAttack : _cfg.BarsRelease;
                double alpha = 1.0 - Math.Pow(1.0 - k, dt * 30.0);
                if (alpha < 0.0) alpha = 0.0; else if (alpha > 1.0) alpha = 1.0;
                cur += (target - cur) * alpha;
                _barsEnv[i] = cur;
                bool dot = _barsLastStyle == "dot";
                double minH = Math.Min(h, Math.Max(0.0, _cfg.BarsMinHeight));
                if (dot) minH = Math.Max(minH, _bars[i].Width);
                double bh = cur * h;
                if (bh < minH) bh = minH;
                _bars[i].Height = bh;
                if (_barsLastStyle == "mirror")
                {
                    // Out of the centre: a symmetric growth reads as a waveform even though the
                    // numbers are the same spectrum.
                    Canvas.SetTop(_bars[i], (h - bh) * 0.5);
                }
                else
                {
                    Canvas.SetTop(_bars[i], h - bh);
                }

                if (_barPeaks != null)
                {
                    // Hold the highest point for a moment, then let it fall at a fixed rate. Faster
                    // than the bar's release on purpose: a slow cap would sit on top of the row and
                    // hide the music.
                    double pv = _barPeakV[i];
                    if (cur >= pv) pv = cur;
                    else
                    {
                        pv -= dt * 0.55;
                        if (pv < cur) pv = cur;
                    }
                    _barPeakV[i] = pv;
                    double ph = pv * h;
                    if (ph < minH) ph = minH;
                    double capH = Math.Max(1.0, _bars[i].Width * 0.42);
                    _barPeaks[i].Height = capH;
                    if (_barsLastStyle == "mirror") Canvas.SetTop(_barPeaks[i], (h - ph) * 0.5);
                    else Canvas.SetTop(_barPeaks[i], h - ph - capH * 0.55);
                }
            }
        }

        void ApplyModuleCaps(LayoutResult lay)
        {
            ModuleRect t, l;
            if (lay.TryFind(ModuleKind.Title, out t) && _title != null)
            {
                // The host is exactly the module rect. Without that the TextBlock is measured
                // against the whole canvas and MaxWidth never has anything to trim.
                if (_hostTitle != null) { _hostTitle.Width = Math.Max(1.0, t.W); _hostTitle.Height = Math.Max(1.0, t.H); _hostTitle.ClipToBounds = true; }
                // Width, not MaxWidth: the box *is* the text box, so the TextBlock has to be told
                // the exact measure or WPF sizes it against the whole canvas and never trims.
                if ((_geoLog++ % 15) == 0) LogGeometry(lay);
                // AMC_DEBUG_RECTS=1 draws the module rects straight on the card, so a screenshot
                // shows whether the text actually lives where the template says it does.
                if (Environment.GetEnvironmentVariable("AMC_DEBUG_RECTS") == "1") DrawDebugRects(lay);
                _boxTitleW = Math.Max(1.0, t.W);
                _title.Width = Math.Max(1.0, t.W);
                _title.TextTrimming = TextTrimming.CharacterEllipsis;
                _title.TextWrapping = TextWrapping.NoWrap;
            }
            if (lay.TryFind(ModuleKind.Lyrics, out l) && _lyric != null)
            {
                if (_hostLyric != null) { _hostLyric.Width = Math.Max(1.0, l.W); _hostLyric.Height = Math.Max(1.0, l.H); _hostLyric.ClipToBounds = true; }
                if (_lyricCanvas != null) { _lyricCanvas.Width = Math.Max(1.0, l.W); _lyricCanvas.Height = Math.Max(1.0, l.H); }
                if (_lyricActiveCanvas != null) { _lyricActiveCanvas.Width = Math.Max(1.0, l.W); _lyricActiveCanvas.Height = Math.Max(1.0, l.H); }
                if (_lyricTransCanvas != null) { _lyricTransCanvas.Width = Math.Max(1.0, l.W); _lyricTransCanvas.Height = Math.Max(1.0, l.H); }
                _lyric.Width = Math.Max(1.0, l.W);
                _lyric.TextTrimming = _cfg.LyricScroll && !_cfg.LyricMulti ? TextTrimming.None : TextTrimming.CharacterEllipsis;
                _lyric.TextWrapping = TextWrapping.NoWrap;
                RefreshSingleExtraOffset();
            }
        }

        /// <summary>Font size a module asks for, or the fallback the look settings imply.</summary>
        public double ModuleFontSize(ModuleKind kind)
        {
            ModuleConfig m = Model == null ? null : Model.Find(kind);
            if (m == null || m.FontSize <= 0) return 0.0;
            return m.FontSize;
        }

        double ModuleFont(ModuleKind kind, double fallback)
        {
            double pinned = ModuleFontSize(kind);
            return pinned > 0 ? pinned : fallback;
        }

        public void ApplyAlign()
        {
            if (_title == null || _lyric == null || _barRow == null) return;
            var taTitle = ModuleAlignment(ModuleKind.Title);
            _title.TextAlignment = taTitle;
            _title.HorizontalAlignment = HostAlign(taTitle);
            _title.Margin = new Thickness(0);
            var taLyric = ModuleAlignment(ModuleKind.Lyrics);
            _lyric.TextAlignment = taLyric;
            _lyric.HorizontalAlignment = HostAlign(taLyric);
            _lyric.Margin = new Thickness(0);
            if (_lyricActive != null)
            {
                _lyricActive.TextAlignment = taLyric;
                _lyricActive.HorizontalAlignment = HostAlign(taLyric);
                _lyricActive.Margin = new Thickness(0);
            }
            if (_lyricTrans != null)
            {
                _lyricTrans.TextAlignment = taLyric;
                _lyricTrans.HorizontalAlignment = HostAlign(taLyric);
                _lyricTrans.Margin = new Thickness(0);
            }
            if (_artist != null)
            {
                var taArtist = ModuleAlignment(ModuleKind.Artist);
                _artist.TextAlignment = taArtist;
                _artist.HorizontalAlignment = HostAlign(taArtist);
            }
            _barRow.Margin = new Thickness(0);
            UpdateLayout();
        }

        /// <summary>Transport-button colour: user-picked, otherwise the built-in white.</summary>
        Brush GlyphBrush()
        {
            return new SolidColorBrush(GlyphColor());
        }

        Brush GlyphTint(byte alpha)
        {
            Color b = GlyphColor();
            return new SolidColorBrush(Color.FromArgb(alpha, b.R, b.G, b.B));
        }

        void FillGlyph(Canvas c, string kind)
        {
            c.Children.Clear();
            if (kind == "pause")
            {
                c.Children.Add(GlyphBar(2.9, 2.5, 3.4, 10.9));
                c.Children.Add(GlyphBar(9.6, 2.5, 3.4, 10.9));
            }
            else if (kind == "play")
            {
                c.Children.Add(GlyphTri("M 3.4,2.2 L 12.9,7.95 L 3.4,13.7 Z"));
            }
            else if (kind == "prev")
            {
                c.Children.Add(GlyphBar(1.2, 2.5, 2.5, 10.9));
                c.Children.Add(GlyphTri("M 13.0,2.4 L 13.0,13.5 L 5.3,7.95 Z"));
            }
            else
            {
                c.Children.Add(GlyphBar(12.3, 2.5, 2.5, 10.9));
                c.Children.Add(GlyphTri("M 3.0,2.4 L 3.0,13.5 L 10.7,7.95 Z"));
            }
        }


        double EdgeX0(FrameworkElement el)
        {
            try { return el.PointToScreen(new Point(0, 0)).X; }
            catch { return -1; }
        }

        double EdgeX(FrameworkElement el)
        {
            try
            {
                return Math.Round(el.PointToScreen(new Point(el.ActualWidth, 0)).X, 1);
            }
            catch { return -1; }
        }

        double EdgeY(FrameworkElement el)
        {
            try
            {
                return Math.Round(el.PointToScreen(new Point(0, 0)).Y, 1);
            }
            catch { return -1; }
        }

        double DpiScale()
        {
            var src = PresentationSource.FromVisual(this);
            if (src == null || src.CompositionTarget == null) return 1.0;
            return src.CompositionTarget.TransformToDevice.M11;
        }

        double MeasureW(string text, double size, FontWeight weight, double pw)
        {
            return MeasureW(text, size, weight, pw, _title.FontFamily);
        }

        double MeasureW(string text, double size, FontWeight weight, double pw, FontFamily family)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                                       new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal),
                                       size, Brushes.White, pw);
            return ft.WidthIncludingTrailingWhitespace;
        }
    }
}
