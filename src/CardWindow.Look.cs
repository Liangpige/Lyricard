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
        /// 【主题配色】跟随封面: re-derives text/buttons/bar/spectrum from the cover average.
        /// Called from ApplyArt(), so it also covers the first cover of a run; the seed is cached so
        /// re-decoding the same artwork neither repaints nor re-saves.
        /// </summary>
        void FollowCoverColour()
        {
            if (_cfg == null || !_cfg.ThemeFromCover) return;
            Color seed;
            if (!CoverSeed(out seed)) return;
            string hex = ThemeKit.Hex(seed);
            if (hex == _themeSeed) return;
            _themeSeed = hex;
            ThemeKit.Apply(_cfg, seed, Backdrop.Bright);
            ApplyLook();
            _cfg.SaveDebounced();
            LyricsService.Log("theme follow seed=" + hex + " light=" + Backdrop.Bright);
        }

        /// <summary>Public entry for the settings toggle: colour the current song immediately.</summary>
        public void FollowCoverNow()
        {
            _themeSeed = null;
            FollowCoverColour();
        }

        public void ApplyLook()
        {
            ApplyCoverVisible();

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
            bool singleExtra = !_cfg.LyricMulti && _cfg.LyricSingleExtra;
            if (_cfg.LyricMulti)
            {
                _lyric.LineHeight = LyricWindow.RowHeight(ls, _cfg.LyricLineGap, _cfg.LyricActiveScale);
                _lyric.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            }
            else if (singleExtra)
            {
                _lyric.LineHeight = LyricSingle.RowHeightFor(false, true, ls, _cfg.LyricSingleGap, _cfg.LyricSingleScale);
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
            // Lyric-only opt-in: vector outlines keep the glyphs at the same subpixel
            // position while a hop animation translates them and after it settles.
            _lyric.Outline = _cfg.LyricOutline;
            if (_lyricActive != null)
            {
                _lyricActive.Foreground = lyricBrush;
                _lyricActive.Outline = _cfg.LyricOutline;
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
    }
}
