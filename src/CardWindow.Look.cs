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
        /// <summary>
        /// Re-apply every appearance setting to live elements: font sizes and colours, progress bar
        /// thickness/colours, artwork size, text margins/alignment, control placement. Called once
        /// after the UI is built and again whenever the settings panel changes something.
        /// </summary>
        public void ApplyLook()
        {
            // Colour edits change no geometry, so nothing used to push them through ApplyBars().
            // Repaint first, before the "not built yet" guard, or an idle card swallows the change.
            if (_layout != null) ApplyBars(_layout);
            if (_title == null) return;
            double ts = _baseTitleSize * _cfg.TitleScale;
            double asz = _baseArtistSize * _cfg.ArtistScale;
            double ls = _baseLyricSize * _cfg.LyricScale;
            _title.FontSize = ts;
            _runTitle.FontSize = ts;
            _runArtist.FontSize = asz;
            _lyric.FontSize = ls;
            if (_cfg.LyricMulti)
            {
                _lyric.LineHeight = LyricWindow.RowHeight(ls, _cfg.LyricLineGap, _cfg.LyricActiveScale);
                _lyric.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            }
            else
            {
                _lyric.LineHeight = double.NaN;
                _lyric.LineStackingStrategy = LineStackingStrategy.MaxHeight;
            }
            // Weight is a look choice like size: applied here so the sliders and presets both land.
            _runTitle.FontWeight = WeightOf(_cfg.TitleWeight);
            _runArtist.FontWeight = WeightOf(_cfg.ArtistWeight);
            if (_artist != null) _artist.FontWeight = WeightOf(_cfg.ArtistWeight);
            _lyric.FontWeight = WeightOf(_cfg.LyricWeight);
            // Family is a look choice too. Keep the runs and the blocks in step so the inline
            // artist does not inherit the title face while the standalone one uses its own.
            _title.FontFamily = FontFor(_cfg.TitleFont);
            _runTitle.FontFamily = _title.FontFamily;
            _runArtist.FontFamily = FontFor(_cfg.ArtistFont);
            if (_artist != null) _artist.FontFamily = _runArtist.FontFamily;
            _lyric.FontFamily = FontFor(_cfg.LyricFont);
            _lyric.TextTrimming = _cfg.LyricScroll && !_cfg.LyricMulti ? TextTrimming.None : TextTrimming.CharacterEllipsis;
            // alignment + breathing room are layout, they do not follow from FontSize,
            // so re-apply them here (forgetting this is what made the indent slider dead)
            ApplyAlign();
            ApplyControlsPos();
            // the cover's shape is a look choice too: applying it here is what lets a preset change
            // circle <-> square, instead of only the next BuildUi noticing the new value
            ApplyArtShape();

            _runTitle.Foreground = TextBrush(_cfg.AdaptTitle, _cfg.TitleLight, _cfg.TitleDark, _cfg.TitleColor, White(0.97).Color,
                _cfg.TitleGradient, _cfg.TitleGradientColor, _cfg.TitleGradientAngle);
            // The artist lives in one of two places: a run on the title line while the two share a
            // row, or its own TextBlock once it carries coordinates. Painting only the run is why the
            // colour picker did nothing with "same line" switched off.
            Brush artistBrush = TextBrush(_cfg.AdaptArtist, _cfg.ArtistLight, _cfg.ArtistDark, _cfg.ArtistColor, White(0.62).Color,
                _cfg.ArtistGradient, _cfg.ArtistGradientColor, _cfg.ArtistGradientAngle);
            _runArtist.Foreground = artistBrush;
            if (_artist != null) _artist.Foreground = artistBrush;
            Brush lyricBrush = TextBrush(_cfg.AdaptLyric, _cfg.LyricLight, _cfg.LyricDark, _cfg.LyricColor, White(0.95).Color,
                _cfg.LyricGradient, _cfg.LyricGradientColor, _cfg.LyricGradientAngle);
            _lyric.Foreground = lyricBrush;
            if (_lyricActive != null)
            {
                _lyricActive.Foreground = lyricBrush;
                _lyricActive.FontFamily = _lyric.FontFamily;
                _lyricActive.FontWeight = _lyric.FontWeight;
                double activeSz = ls * (_cfg.LyricActiveScale < 1.0 ? 1.0 : (_cfg.LyricActiveScale > 2.0 ? 2.0 : _cfg.LyricActiveScale));
                _lyricActive.FontSize = activeSz;
                _lyricActive.LineHeight = LyricWindow.RowHeight(ls, _cfg.LyricLineGap, _cfg.LyricActiveScale);
                _lyricActive.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            }
            RefreshLyricText();

            double thick = _cfg.BarThickness;
            _barTrack.Height = thick;
            _barFill.Height = thick;
            double barRadius = ProgressBar.Radius(_cfg.ProgressBarStyle, thick, _cfg.ProgressBarRadius);
            _barTrack.CornerRadius = new CornerRadius(barRadius);
            _barFill.CornerRadius = new CornerRadius(barRadius);
            _barTrack.Background = BarTrackBrush();
            _barFill.Background = BarFillBrush();
            _barFill.Effect = ProgressBar.Glow(_cfg.ProgressBarStyle, _barFill.Background);

            if (_buttons != null)
            {
                foreach (Btn b in _buttons)
                {
                    // Recolour must not reset the transport glyph to its factory kind: the play
                    // button's kind is "play", but while music is playing it shows "pause", and
                    // wiping it here made the card fall back to a triangle after every colour or
                    // backdrop pass.
                    FillGlyph(b.Glyph, b == _btnPlay && _playingShown ? "pause" : b.Kind);
                    b.Glow.Background = GlyphTint(31);
                    b.Ring.BorderBrush = GlyphTint(140);
                }
            }

            // The template owns the cover size. ArtSize is only the fallback used when the Cover
            // module is auto-sized, so a size set in the template and a size dragged in the board
            // stay the same number (they used to disagree: layout said W, the disc drew ArtSize).
            double artSide = _cfg.ArtSize;
            ModuleRect coverRc;
            if (_layout != null && _layout.TryFind(ModuleKind.Cover, out coverRc) && coverRc.W > 1)
                artSide = Math.Min(coverRc.W, coverRc.H > 1 ? coverRc.H : coverRc.W);
            _artHost.Width = artSide;
            _artHost.Height = artSide;
            _artHost.InvalidateVisual();
            if (_coverSpectrum != null)
            {
                _coverSpectrum.Resize(artSide);
                _coverSpectrum.Configure(_cfg.RadialOn, _cfg.RadialFollowSpin && IsRoundArt, _cfg.RadialInside, _cfg.RadialLength,
                    _cfg.RadialThickness, _cfg.RadialGap, _cfg.RadialGain, _cfg.RadialMinLength, _cfg.RadialBandsMode,
                    !IsRoundArt, _cfg.RadialEdgeStyle, _cfg.RadialDualSymmetry, _cfg.RadialReverse, ResolveRadialColour());
            }

            // Card size belongs to the template now (LayoutEngine), applied by Render/ApplyCardSize.
            // This used to recompute the width here from the old column formula and then nudge Left
            // by the difference, "to keep the right edge glued" -- with the template driving the size
            // that difference was pure noise, so every look change slid the card left by a pixel or two.

            Render();
            try { UpdateLayout(); } catch { }
            if (!double.IsNaN(Left)) ClampToScreen();
            if (LookChanged != null) LookChanged();
        }

        void BuildUi()
        {
            _card = new Border
            {
                Width = CardW,
                Height = double.NaN,   // grows with the content / cover size
                CornerRadius = new CornerRadius(Math.Max(0, Math.Min(40, _cfg.BgRadius))),
                Padding = new Thickness(0),   // coordinates are absolute: no inset anywhere
                Background = new SolidColorBrush(Color.FromArgb(238, 18, 18, 21)),
                // The hairline is drawn by ApplyBackdrop when BgBorder is on. At scale 0.75
                // the 1 px stroke is sub-pixel and its coverage crawls while reactors rotate
                // the card; BorderThickness still stays 1 so the content inset never moves.
                BorderBrush = null,
                BorderThickness = new Thickness(1)
            };

            _shadowHost = new Border
            {
                // Gutter around the card inside its own window. Reactor offsets/rotation/scale
                // can push modules past the card box; the window reserves 2*_pad so they are not
                // clipped. The gutter is not hit-testable (null background) so it never eats a
                // desktop click.
                Padding = new Thickness(_pad),
                Background = null,
                Child = _card,
                LayoutTransform = new ScaleTransform(_cfg.Scale, _cfg.Scale)
            };
            _bassShift = new TranslateTransform(0, 0);
            _reactorCardRotate = new RotateTransform(0);
            // No drop shadow on the card itself: the only shadow in this window is the
            // cover halo (ApplyBackdrop decides whether it is on).
            Content = _shadowHost;

            // The card is one canvas with a host per module. Hosts keep the exact alignment
            // behaviour of the old stack (right-aligned text, margins, clipping) but their
            // rectangles now come from LayoutEngine instead of stack order.
            var root = new Canvas { ClipToBounds = false };
            _root = root;
            _canvas = root;
            // The outline is a sibling overlay: BorderThickness is a layout property, so a
            // thicker stroke drawn by the card itself would inset the content. The overlay
            // fills the same box, so the stroke grows inward and nothing ever moves.
            _outline = new Border
            {
                IsHitTestVisible = false,
                BorderBrush = null,
                BorderThickness = new Thickness(1)
            };
            _card.Child = new Grid { Children = { root, _outline } };

            // --- title + artist on one line: title bold, artist dimmer and smaller ---
            var titleHost = new Grid { ClipToBounds = true };
            _hostTitle = titleHost;
            _reactorTitleShift = new TranslateTransform(0, 0);
            titleHost.RenderTransform = _reactorTitleShift;
            _title = new TextBlock
            {
                FontSize = 15.5,
                Foreground = White(0.97),
                TextTrimming = TextTrimming.None,
                TextWrapping = TextWrapping.NoWrap,
                HorizontalAlignment = HorizontalAlignment.Right,
                TextAlignment = TextAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0)
            };
            _runTitle = new Run("Apple Music") { FontSize = 15.5, FontWeight = FontWeights.SemiBold, Foreground = White(0.97) };
            // The artist rides on the title line with a smaller face. Baseline alignment leaves its
            // bottom edge floating above the title's; sitting both on the line's bottom reads as one
            // block of text, which is what "same line" is supposed to look like.
            _runArtist = new Run("") { FontSize = 11.5, Foreground = White(0.62), BaselineAlignment = BaselineAlignment.TextBottom };
            _title.Inlines.Add(_runTitle);
            _title.Inlines.Add(_runArtist);
            titleHost.Children.Add(_title);
            root.Children.Add(titleHost);

            // --- artist as its own draggable module (hidden while it rides on the title line) ---
            var artistHost = new Grid { ClipToBounds = true, Visibility = Visibility.Collapsed };
            _hostArtist = artistHost;
            _artist = new TextBlock
            {
                FontSize = 11.5,
                Foreground = White(0.62),
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                HorizontalAlignment = HorizontalAlignment.Left,
                TextAlignment = TextAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Text = ""
            };
            // Parent the TextBlock itself. Wrapping it in a Grid looked harmless, but the wrapper was
            // measured by the canvas while the block was measured by the Grid, and the artist ended up
            // laid out with real coordinates yet never painted.
            root.Children.Add(_artist);
            _hostArtist = _artist;
            _reactorArtistShift = new TranslateTransform(0, 0);
            _artist.RenderTransform = _reactorArtistShift;

            // --- lyrics ---
            var lyricHost = new Grid { ClipToBounds = true };
            // A Canvas measures its child with infinite width. A TextBlock inside a plain Grid
            // gets measured at the box width, so it formats only the visible part and the tail
            // simply does not exist even when the transform moves it into view.
            var lyricCanvas = new Canvas { ClipToBounds = false };
            _lyricCanvas = lyricCanvas;
            _hostLyric = lyricHost;
            _lyric = new TextBlock
            {
                FontSize = 15,
                Foreground = White(0.95),
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                Margin = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Right,
                TextAlignment = TextAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Text = "",
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            // Two shifts: the hop animation owns _lyricShift, the reactor owns _reactorLyricShift.
            // Keeping them apart means a bass kick and a "new line" slide can happen together.
            _lyricShift = new TranslateTransform(0, 0);
            _lyricPan = new TranslateTransform(0, 0);
            _reactorLyricShift = new TranslateTransform(0, 0);
            var lyricGroup = new TransformGroup();
            lyricGroup.Children.Add(_reactorLyricShift);
            lyricGroup.Children.Add(_lyricShift);
            lyricGroup.Children.Add(_lyricPan);
            _lyric.RenderTransform = lyricGroup;
            lyricCanvas.Children.Add(_lyric);
            lyricHost.Children.Add(lyricCanvas);

            // The active row of the multi-line view gets its own TextBlock on a Canvas, so a
            // long line can pan horizontally without moving the surrounding rows.
            _lyricActiveCanvas = new Canvas { ClipToBounds = true, IsHitTestVisible = false };
            _lyricActive = new TextBlock
            {
                FontSize = 15,
                Foreground = White(0.95),
                TextTrimming = TextTrimming.None,
                TextWrapping = TextWrapping.NoWrap,
                Margin = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Left,
                TextAlignment = TextAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Visibility = Visibility.Collapsed,
                Text = ""
            };
            _lyricActivePan = new TranslateTransform(0, 0);
            var activeGroup = new TransformGroup();
            activeGroup.Children.Add(_reactorLyricShift);
            activeGroup.Children.Add(_lyricShift);
            activeGroup.Children.Add(_lyricActivePan);
            _lyricActive.RenderTransform = activeGroup;
            _lyricActiveCanvas.Children.Add(_lyricActive);
            lyricHost.Children.Add(_lyricActiveCanvas);
            root.Children.Add(lyricHost);

            // --- progress ---
            var barGrid = new Grid();
            _barTrack = new Border
            {
                Height = 3,
                CornerRadius = new CornerRadius(1.5),
                Background = White(0.16),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center
            };
            _barFill = new Border
            {
                Height = 3,
                Width = 0,
                CornerRadius = new CornerRadius(1.5),
                Background = White(0.92),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            _barRow = barGrid;
            barGrid.Children.Add(_barTrack);
            barGrid.Children.Add(_barFill);
            barGrid.MouseLeftButtonDown += OnBarClick;
            _reactorBarShift = new TranslateTransform(0, 0);
            _reactorBarScale = new ScaleTransform(1, 1);
            _reactorBarRotate = new RotateTransform(0);
            var barGroup = new TransformGroup();
            barGroup.Children.Add(_reactorBarShift);
            barGroup.Children.Add(_reactorBarScale);
            barGroup.Children.Add(_reactorBarRotate);
            barGrid.RenderTransformOrigin = new Point(0.5, 0.5);
            barGrid.RenderTransform = barGroup;
            root.Children.Add(barGrid);

            // --- transport controls: their own row, right aligned ---
            var bottom = new Grid();

            _controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Opacity = ControlsIdle, HorizontalAlignment = HorizontalAlignment.Right };
            _btnPlay = MakeButton("play", delegate { CommandPlayPause(); }, 0);
            _controls.Children.Add(MakeButton("prev", delegate { _smtc.Prev(); }, -1).Root);
            _controls.Children.Add(_btnPlay.Root);
            _controls.Children.Add(MakeButton("next", delegate { _smtc.Next(); }, 1).Root);

            bottom.Children.Add(_controls);
            bottom.SizeChanged += delegate { ApplyControlsPos(); };
            _content = bottom;
            _reactorControlsShift = new TranslateTransform(0, 0);
            bottom.RenderTransform = _reactorControlsShift;
            root.Children.Add(bottom);

            // --- level bars (optional module) ---
            _barsHost = new Canvas { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            _reactorBarsShift = new TranslateTransform(0, 0);
            _reactorBarsScale = new ScaleTransform(1, 1);
            _reactorBarsRotate = new RotateTransform(0);
            var barsGroup = new TransformGroup();
            barsGroup.Children.Add(_reactorBarsShift);
            barsGroup.Children.Add(_reactorBarsScale);
            barsGroup.Children.Add(_reactorBarsRotate);
            _barsHost.RenderTransformOrigin = new Point(0.5, 0.5);
            _barsHost.RenderTransform = barsGroup;
            root.Children.Add(_barsHost);

            // --- cover ---
            var artGrid = new Grid
            {
                Width = 96,
                Height = 96,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            _artHost = artGrid;
            _coverSpectrum = new CoverSpectrum();
            artGrid.Children.Add(_coverSpectrum.Host);
            _artScale = new ScaleTransform(1, 1);
            _reactorCoverShift = new TranslateTransform(0, 0);
            _reactorCoverScale = new ScaleTransform(1, 1);
            _reactorCoverRotate = new RotateTransform(0);
            TransformGroup artGroup = new TransformGroup();
            artGroup.Children.Add(_reactorCoverShift);
            artGroup.Children.Add(_reactorCoverRotate);
            artGroup.Children.Add(_reactorCoverScale);
            artGroup.Children.Add(_artScale);
            artGrid.RenderTransform = artGroup;
            _artEllipse = new Ellipse { Fill = new SolidColorBrush(Color.FromArgb(255, 42, 42, 48)) };
            // the cover itself turns, the ring around it stays put
            _artRotate = new RotateTransform(0);
            _artEllipse.RenderTransformOrigin = new Point(0.5, 0.5);
            _artEllipse.RenderTransform = _artRotate;
            artGrid.Children.Add(_artEllipse);
            // The swap layer: a new cover is drawn here at opacity 0 and fades in. If the bitmap is
            // not yet uploaded when it is assigned, the frame shows the old cover underneath
            // instead of an empty disc -- which is what the post-load flash was.
            _artTop = new Ellipse { Fill = null, Opacity = 0.0, IsHitTestVisible = false };
            _artTop.RenderTransformOrigin = new Point(0.5, 0.5);
            _artTop.RenderTransform = _artRotate;
            artGrid.Children.Add(_artTop);
            artGrid.Children.Add(new Ellipse { Stroke = White(0.13), StrokeThickness = 1, Name = "ring" });
            // Same layout slot as the disc, so switching shape never moves or resizes the cover.
            // Hit-testable on purpose: the disc catches the press and the card drags with it, so the
            // square has to do the same or pressing the sleeve does nothing.
            _artSquare = new Rectangle { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, Fill = null, Visibility = Visibility.Collapsed, IsHitTestVisible = true };
            artGrid.Children.Add(_artSquare);
            _artSquareRing = new Rectangle { Stroke = White(0.13), StrokeThickness = 1, Visibility = Visibility.Collapsed, IsHitTestVisible = true, Fill = Brushes.Transparent };
            artGrid.Children.Add(_artSquareRing);
            root.Children.Add(artGrid);
            ApplyArtShape();

            // Every module now has a transform channel; the matrix only writes to these.
            _reactorTargets = new ReactorTargets(
                _bassShift, _reactorCardRotate, _card,
                _reactorCoverShift, _reactorCoverScale, _reactorCoverRotate, _artHost,
                _reactorLyricShift, _hostLyric,
                _reactorBarShift, _reactorBarScale, _reactorBarRotate, _barRow,
                _reactorTitleShift, _hostTitle,
                _reactorArtistShift, _hostArtist,
                _reactorControlsShift, _content,
                _reactorBarsShift, _reactorBarsScale, _reactorBarsRotate, _barsHost);

            // --- interactions ---
            _card.MouseLeftButtonDown += OnCardMouseDown;
            _card.MouseMove += OnCardMouseMove;
            _card.MouseLeftButtonUp += OnCardMouseUp;
            _card.MouseWheel += OnWheel;
            _card.MouseRightButtonUp += OnRightClick;
            _card.MouseEnter += delegate
            {
                Animate(_controls, 1.0, 120);
                if (_artScale != null) AnimScale(_artScale, 1.03, 220);
            };
            _card.MouseLeave += delegate
            {
                Animate(_controls, ControlsIdle, 220);
                if (_artScale != null) AnimScale(_artScale, 1.0, 260);
            };
            Render();
            _card.ContextMenu = BuildMenu();
            ApplyBackdrop();
        }

        // Clear background mode: nothing but text + cover on the desktop.
        // the cover sits right next to the text column, so its halo is tighter and pushed
        // down-right: a centred blur would bleed left and clip the last characters
        /// <summary>Optional halo behind text, for light wallpapers. Off by default.</summary>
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
