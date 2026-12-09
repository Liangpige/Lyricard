// ---------------------------------------------------------------------------
// CardWindow.Api.cs
//
/// Read-only surface for the preview board and the tray: layout, size and the scene.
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

        /// <summary>The card itself — the preview board samples this visual, it does not redraw it.</summary>
        public FrameworkElement CardVisual
        {
            get { return _card; }
        }

        /// <summary>The artwork element itself (a rotating Ellipse, or null while it has no art).</summary>
        public FrameworkElement CardArt
        {
            get { return _artEllipse; }
        }

        /// <summary>The configured overall scale, so a sketch can draw at the same factor.</summary>
        public double ScaleValue
        {
            get { return _cfg.Scale; }
        }

        /// <summary>Playback position as 0..1, read straight from the clock the card shows.</summary>
        public double Progress01
        {
            get { return _durShown > 1 ? _pos / _durShown : 0; }
        }

        /// <summary>Vertical padding between the card edge and its content canvas.</summary>
        public double CardPadTop
        {
            get { return 12.0; }
        }

        /// <summary>Last computed layout, so a view can reuse the card's own rects.</summary>
        public LayoutResult CardLayout
        {
            get { return _layout; }
        }

        /// <summary>Logical size of the card right now (without the shadow margin).</summary>
        public double CardWidth
        {
            get { return _card != null && _card.Width > 1 ? _card.Width : CardW; }
        }

        public double CardHeight
        {
            get { return _card != null && _card.Height > 1 ? _card.Height : 122.0; }
        }

        /// <summary>Point the board at this card. Content follows automatically.</summary>
        /// <summary>Current content, style and artwork as plain data; the board paints from this.</summary>
        public CardScene Scene()
        {
            var sc = new CardScene();
            sc.Title = _runTitle == null ? "" : _runTitle.Text;
            sc.Artist = _runArtist == null ? "" : _runArtist.Text.Trim();
            sc.Lyric = _lyric == null ? "" : _lyricRendered;
            sc.Progress01 = _durShown > 1 ? _pos / _durShown : 0;
            sc.Playing = _playingShown;
            sc.Artwork = _artEllipse == null ? null : _artEllipse.Fill;
            sc.Spin = _artRotate == null ? 0 : _artRotate.Angle;
            sc.Halo = false;   // the cover glow was removed
            // A module may pin its own size; otherwise the global look scale decides.
            sc.TitleSize = ModuleFont(ModuleKind.Title, _baseTitleSize * _cfg.TitleScale);
            sc.ArtistSize = ModuleFont(ModuleKind.Artist, _baseArtistSize * _cfg.ArtistScale);
            sc.LyricSize = ModuleFont(ModuleKind.Lyrics, _baseLyricSize * _cfg.LyricScale);
            sc.BarThickness = _cfg.BarThickness;
            sc.TitleBrush = _runTitle == null ? Brushes.White : _runTitle.Foreground;
            sc.ArtistBrush = _artist != null && _artist.Visibility == Visibility.Visible
                ? _artist.Foreground
                : (_runArtist == null ? Brushes.White : _runArtist.Foreground);
            sc.LyricBrush = _lyric == null ? Brushes.White : _lyric.Foreground;
            sc.BarTrackBrush = _barTrack == null ? Brushes.White : _barTrack.Background;
            sc.BarFillBrush = _barFill == null ? Brushes.White : _barFill.Background;
            sc.ControlsBrush = _btnPlay == null || _btnPlay.Glyph == null || _btnPlay.Glyph.Children.Count == 0
                ? Brushes.White : ((Shape)_btnPlay.Glyph.Children[0]).Fill;
            return sc;
        }

        /// <summary>
        /// Text sits at the left edge of its module box and is cut by the box width. Alignment and
        /// the old indent settings are gone: the template's rectangle is the only thing that decides
        /// where text starts, so nothing is left to re-apply except the neutral values.
        /// </summary>
        /// <summary>Text alignment inside a module box, straight from the template.</summary>
        public TextAlignment ModuleAlignment(ModuleKind kind)
        {
            ModuleConfig mc = Model == null ? null : Model.Find(kind);
            if (mc == null) return TextAlignment.Left;
            switch (mc.Align)
            {
                case ModuleAlign.Center: return TextAlignment.Center;
                case ModuleAlign.Right: return TextAlignment.Right;
                default: return TextAlignment.Left;
            }
        }

        /// <summary>Horizontal placement of the block itself, so a centred line centres in the box.</summary>
        static HorizontalAlignment HostAlign(TextAlignment ta)
        {
            if (ta == TextAlignment.Center) return HorizontalAlignment.Center;
            if (ta == TextAlignment.Right) return HorizontalAlignment.Right;
            return HorizontalAlignment.Left;
        }

    }
}
