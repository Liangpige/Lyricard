// ---------------------------------------------------------------------------
// CardWindow.Build.cs  ·  BuildUi: construct the card visual tree once at startup.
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
            // A Rectangle rather than a Border: Shape carries StrokeDashArray, so the hairline can
            // be dashed. The glow style paints a second, wider and dimmer rectangle behind it.
            _outlineGlow = new Rectangle
            {
                IsHitTestVisible = false,
                Fill = null,
                StrokeThickness = 1,
                Visibility = Visibility.Collapsed,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            _outline = new Rectangle
            {
                IsHitTestVisible = false,
                Fill = null,
                StrokeThickness = 1,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            // Frost style paints the blurred cover as the card background; this rectangle sits on
            // top of it (and below the content) and holds the BgColor wash at BgFrostMix strength.
            _frostTint = new Rectangle
            {
                IsHitTestVisible = false,
                Fill = null,
                Visibility = Visibility.Collapsed,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            _card.Child = new Grid { Children = { _frostTint, root, _outlineGlow, _outline } };

            // --- title + artist on one line: title bold, artist dimmer and smaller ---
            var titleHost = new Grid { ClipToBounds = true };
            _hostTitle = titleHost;
            // Two channels on purpose: the reactor owns _reactorTitleShift and rewrites it
            // every frame, the song-change entry owns _songTitleShift. Sharing one transform
            // meant the slide was stomped mid-animation.
            _reactorTitleShift = new TranslateTransform(0, 0);
            _songTitleShift = new TranslateTransform(0, 0);
            var titleGroup = new TransformGroup();
            titleGroup.Children.Add(_songTitleShift);
            titleGroup.Children.Add(_reactorTitleShift);
            titleHost.RenderTransform = titleGroup;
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
            _lyric = new LyricTextBlock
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
                RenderTransformOrigin = new Point(0.5, 0.5),
                Outline = _cfg.LyricOutline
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
            _lyricActive = new LyricTextBlock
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
                Text = "",
                Outline = _cfg.LyricOutline
            };
            _lyricActivePan = new TranslateTransform(0, 0);
            var activeGroup = new TransformGroup();
            activeGroup.Children.Add(_reactorLyricShift);
            activeGroup.Children.Add(_lyricShift);
            activeGroup.Children.Add(_lyricActivePan);
            _lyricActive.RenderTransform = activeGroup;
            _lyricActiveCanvas.Children.Add(_lyricActive);
            lyricHost.Children.Add(_lyricActiveCanvas);

            // The active line's translation is a sibling overlay of its own, so its
            // horizontal pan is independent from both the original row and the inline
            // lyrics TextBlock (which keeps the surrounding non-active rows).
            _lyricTransCanvas = new Canvas { ClipToBounds = true, IsHitTestVisible = false };
            _lyricTrans = new LyricTextBlock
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
                Text = "",
                Outline = _cfg.LyricOutline
            };
            _lyricTransPan = new TranslateTransform(0, 0);
            var transGroup = new TransformGroup();
            transGroup.Children.Add(_reactorLyricShift);
            transGroup.Children.Add(_lyricShift);
            transGroup.Children.Add(_lyricTransPan);
            _lyricTrans.RenderTransform = transGroup;
            _lyricTransCanvas.Children.Add(_lyricTrans);
            lyricHost.Children.Add(_lyricTransCanvas);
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
    }
}
