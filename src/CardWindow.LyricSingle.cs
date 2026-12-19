// ---------------------------------------------------------------------------
// CardWindow.LyricSingle.cs
//
// Single-line mode with a translation row: two reserved rows, original first,
// translation second; without a translation the original is vertically centred.
// Kept out of CardWindow.Lyric.cs so the main lyric file stays below its budget.
// ---------------------------------------------------------------------------
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Amc
{
    public partial class CardWindow : Window
    {
        /// <summary>Anchor the single-line original: top when a translation exists,
        /// otherwise the vertical centre of the reserved two-row box.</summary>
        void RefreshSingleExtraOffset()
        {
            if (_lyric == null) return;
            if (_cfg.LyricMulti || !_cfg.LyricSingleExtra)
            {
                Canvas.SetTop(_lyric, 0);
                return;
            }
            double rowH = LyricSingle.RowHeightFor(false, true, _lyric.FontSize, _cfg.LyricSingleGap, _cfg.LyricSingleScale);
            double boxH = _hostLyric != null && !double.IsNaN(_hostLyric.Height) ? _hostLyric.Height : 0;
            if (_lyricActive != null)
            {
                double boxW = _hostLyric != null ? _hostLyric.Width : 0;
                if (boxW > 2.0) _lyricActive.Width = boxW;
                Canvas.SetLeft(_lyricActive, 0);
                Canvas.SetTop(_lyricActive, rowH);
                if (!_cfg.LyricExtraScroll) _lyricActivePan.X = 0;
            }
            Canvas.SetTop(_lyric, LyricSingle.VerticalTop(_singleExtraHasTranslation, rowH, boxH));
        }

        /// <summary>Render the original lyric (word-coloured when scrolling is off) and,
        /// when available, its translation as a second row in the same TextBlock.</summary>
        void DrawSingleExtra(int idx, string activeText)
        {
            string tr = (_doc != null && idx >= 0 && idx < _doc.Lines.Count)
                ? LyricSingle.Translation(_doc.Lines[idx], _cfg.LyricExtraLang,
                    _cfg.LyricExtraPlaceholderOriginal, _cfg.LyricExtraSameText) : "";
            if (tr.Length > 0 && !_cfg.LyricExtraScroll) tr = CapChars(tr, ModuleKind.Lyrics);
            if (tr.Length > 0) tr = tr.TrimEnd();
            string origText = activeText == null ? "" : activeText;
            string orig = _cfg.LyricScroll ? origText.TrimEnd() : CapChars(origText, ModuleKind.Lyrics);
            List<LyricWord> words = _cfg.LyricScroll ? null : WordsFor(idx, activeText);
            _lyric.Inlines.Clear();
            _wordActiveBrush = _lyric.Foreground;
            _wordInactiveBrush = InactiveBrush(_wordActiveBrush);
            if (words != null)
            {
                AddWordRuns(words, _lyric.FontSize);
            }
            else
            {
                var origRun = new Run(orig);
                origRun.FontSize = _lyric.FontSize;
                origRun.Foreground = _wordActiveBrush;
                _lyric.Inlines.Add(origRun);
            }
            _lyric.InvalidateOutline();
            bool hasTranslation = tr.Length > 0;
            if (_lyricActive != null)
            {
                if (hasTranslation)
                {
                    double rowH = LyricSingle.RowHeightFor(false, true, _lyric.FontSize, _cfg.LyricSingleGap, _cfg.LyricSingleScale);
                    double trFont = _lyric.FontSize * LyricSingle.ScaleOf(_cfg.LyricSingleScale);
                    _lyricActive.Visibility = Visibility.Visible;
                    _lyricActive.Text = tr;
                    _lyricActive.FontSize = trFont;
                    _lyricActive.LineHeight = rowH;
                    _lyricActive.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                    _lyricActive.Foreground = SingleTranslationBrush(_wordActiveBrush);
                    _lyricActive.Height = rowH;
                    _lyricActive.TextTrimming = _cfg.LyricExtraScroll ? TextTrimming.None : TextTrimming.CharacterEllipsis;
                    _lyricActive.TextWrapping = TextWrapping.NoWrap;
                    _lyricActivePan.X = 0;
                    _panTransKey = null;
                }
                else
                {
                    _lyricActive.Visibility = Visibility.Collapsed;
                    _lyricActivePan.X = 0;
                }
            }
            _lyricRendered = tr.Length > 0 ? orig + "\n" + tr : orig;
            _singleExtraHasTranslation = hasTranslation;
            RefreshSingleExtraOffset();
        }

        /// <summary>The single-line translation keeps the inactive colour rule but has its
        /// own opacity multiplier, so changing it does not dim unsung original words.</summary>
        Brush SingleTranslationBrush(Brush active)
        {
            Color? custom = TryHex(_cfg.LyricInactiveColor);
            double dim = _cfg.LyricSingleOpacity < 0.1 ? 0.1 : (_cfg.LyricSingleOpacity > 1.0 ? 1.0 : _cfg.LyricSingleOpacity);
            if (custom.HasValue)
            {
                var solid = new SolidColorBrush(custom.Value);
                solid.Opacity = dim;
                return solid;
            }
            Brush copy = active.Clone();
            copy.Opacity = dim;
            return copy;
        }
    }
}
