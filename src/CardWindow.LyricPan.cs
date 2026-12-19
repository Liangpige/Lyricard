// ---------------------------------------------------------------------------
// CardWindow.LyricPan.cs
//
// Horizontal pan for the original lyric row and the independent translation
// pan hook. Kept out of CardWindow.Lyric.cs so that file stays under the line
// budget without weakening the active-text and translation-row separation.
// ---------------------------------------------------------------------------
using System;
using System.Globalization;
using System.Windows;

namespace Amc
{
    public partial class CardWindow : Window
    {
        /// <summary>Re-evaluate the current line's width/pan right after a look toggle.</summary>
        public void RefreshLyricGeometry() { PanLyric(_lastPos); }

        /// <summary>Word-level pan progress for TTML lines: 0 at the first sung word, 1 at
        /// the last word's end, interpolated by the word's character span. Returns -1 when
        /// the line has no usable word timing, so the caller falls back to line timestamps.</summary>
        internal static double WordPanProgress(LyricLine line, double t)
        {
            if (line == null || line.Words == null || line.Words.Count < 2) return -1;
            double total = 0;
            foreach (var w in line.Words) if (w != null && w.Text != null) total += w.Text.Length;
            if (total <= 0) return -1;
            double before = 0;
            bool seenTimed = false;
            for (int i = 0; i < line.Words.Count; i++)
            {
                var w = line.Words[i];
                if (w == null || w.Text == null) continue;
                if (w.Start < 0 || double.IsNaN(w.Start)) { before += w.Text.Length; continue; }
                seenTimed = true;
                double a = w.Start;
                double b = w.End > a ? w.End : a + 0.4;
                double next = i + 1 < line.Words.Count && line.Words[i + 1].Start >= a
                    ? line.Words[i + 1].Start : b;
                double p0 = before / total;
                double p1 = (before + w.Text.Length) / total;
                if (t <= a) return seenTimed ? p0 : 0;
                double segEnd = Math.Min(next, b);
                // Reach the tail a hair before the final word ends so the next line cannot
                // replace it before the last glyph has been painted.
                if (i == line.Words.Count - 1) segEnd = b - Math.Min(0.10, Math.Max(0.02, (b - a) * 0.20));
                if (segEnd <= a) segEnd = a + 0.02;
                if (t < segEnd)
                    return p0 + (p1 - p0) * ((t - a) / (segEnd - a));
                before += w.Text.Length;
            }
            return seenTimed ? 1.0 : -1;
        }

        void PanLyric(double t)
        {
            _panActive = false;
            if (_lyric == null || _lyricPan == null) return;
            if (_doc == null || _lineIdx < 0 || _lineIdx >= _doc.Lines.Count)
            {
                _lyricPan.X = 0;
                _lyricActivePan.X = 0;
                ResetTranslationPan();
                if (_hostLyric != null
                    && (double.IsNaN(_lyric.Width) || Math.Abs(_lyric.Width - _hostLyric.Width) > 0.5))
                    _lyric.Width = _hostLyric.Width;
                return;
            }
            // Use the arranged width, not the requested Width: a stretched host can be wider
            // than the template value, and panning by (text - requestedWidth) would stop with
            // the last glyph near the middle instead of at the box edge.
            double boxW = _hostLyric != null
                ? (_hostLyric.ActualWidth > 2.0 ? _hostLyric.ActualWidth : _hostLyric.Width)
                : 0;
            if (boxW <= 2.0)
            {
                _lyricPan.X = 0;
                ResetTranslationPan();
                return;
            }
            double pw = 1.0;
            try
            {
                var src = PresentationSource.FromVisual(this);
                if (src != null && src.CompositionTarget != null) pw = src.CompositionTarget.TransformToDevice.M11;
            }
            catch { }
            bool transActive = PanTranslation(t, boxW, pw);
            if (!_cfg.LyricScroll)
            {
                _lyricPan.X = 0;
                if (_cfg.LyricMulti || !_cfg.LyricSingleExtra) _lyricActivePan.X = 0;
                if (_hostLyric != null
                    && (double.IsNaN(_lyric.Width) || Math.Abs(_lyric.Width - _hostLyric.Width) > 0.5))
                    _lyric.Width = _hostLyric.Width;
                _panActive = transActive;
                return;
            }
            LyricLine line = _doc.Lines[_lineIdx];
            if (_cfg.LyricMulti)
            {
                _lyricPan.X = 0;
                if (double.IsNaN(_lyric.Width) || Math.Abs(_lyric.Width - boxW) > 0.5) _lyric.Width = boxW;
                if (_lyricActive == null || _lyricActive.Visibility != Visibility.Visible)
                {
                    _panActive = transActive;
                    return;
                }
                string at = _lyricActive.Text == null ? "" : _lyricActive.Text.TrimEnd();
                string akey = _lineIdx.ToString(CultureInfo.InvariantCulture) + "|"
                            + _lyricActive.FontSize.ToString("0.###", CultureInfo.InvariantCulture) + "|"
                            + (_lyricActive.FontFamily.Source ?? "") + "|"
                            + boxW.ToString("0.##", CultureInfo.InvariantCulture) + "|" + at;
                if (akey != _panActiveKey)
                {
                    _panActiveKey = akey;
                    _panActiveW = MeasureW(at, _lyricActive.FontSize, WeightOf(_cfg.LyricWeight), pw, _lyricActive.FontFamily);
                }
                double aover = _panActiveW - boxW;
                if (aover <= 0.5)
                {
                    _lyricActivePan.X = 0;
                    if (double.IsNaN(_lyricActive.Width) || Math.Abs(_lyricActive.Width - boxW) > 0.5) _lyricActive.Width = boxW;
                    _panActive = transActive;
                    return;
                }
                double aneed = _panActiveW + 1.0;
                if (double.IsNaN(_lyricActive.Width) || Math.Abs(_lyricActive.Width - aneed) > 0.5)
                    _lyricActive.Width = aneed;
                double ap = WordPanProgress(line, t);
                if (ap < 0)
                {
                    double astart = _panStartT >= 0 ? _panStartT : line.Time;
                    double aend = _lineIdx + 1 < _doc.Lines.Count ? _doc.Lines[_lineIdx + 1].Time : astart + 6.0;
                    if (aend <= astart + 0.2) aend = astart + 6.0;
                    double alead = Math.Min(0.20, (aend - astart) * 0.08);
                    double aden = aend - astart - alead;
                    if (aden < 0.2) aden = 0.2;
                    ap = (t - astart) / aden;
                    if (ap < 0) ap = 0; else if (ap > 1) ap = 1;
                }
                ap = ap * ap * (3.0 - 2.0 * ap);
                _lyricActivePan.X = -aover * ap;
                _panActive = ap < 0.999 || transActive;
                return;
            }
            // LRC lines often carry trailing spaces; measuring them would park the last visible
            // glyph in the middle while invisible spaces sit at the right edge.
            // The single-line translation lives in _lyricActive and pans through
            // _lyricActivePan; only this block moves horizontally through _lyricPan.
            string panText = line.Text == null ? "" : line.Text.TrimEnd();
            string panKey = _lineIdx.ToString(CultureInfo.InvariantCulture) + "|"
                          + _lyric.FontSize.ToString("0.###", CultureInfo.InvariantCulture) + "|"
                          + (_lyric.FontFamily.Source ?? "") + "|"
                          + boxW.ToString("0.##", CultureInfo.InvariantCulture) + "|" + panText;
            if (panKey != _panKey)
            {
                _panKey = panKey;
                _panTextW = MeasureW(panText, _lyric.FontSize, WeightOf(_cfg.LyricWeight), pw, _lyric.FontFamily);
            }
            double overflow = _panTextW - boxW;
            if (overflow <= 0.5)
            {
                _lyricPan.X = 0;
                if (double.IsNaN(_lyric.Width) || Math.Abs(_lyric.Width - boxW) > 0.5) _lyric.Width = boxW;
                _panActive = transActive;
                return;
            }
            // A TextBlock that is only as wide as its box clips the rest of the line inside its
            // own layout, so translating it can never reveal the tail. Give it the measured line
            // width; the host still clips the visible window.
            double needW = _panTextW + 1.0;
            if (double.IsNaN(_lyric.Width) || Math.Abs(_lyric.Width - needW) > 0.5)
                _lyric.Width = needW;
            double p = WordPanProgress(line, t);
            if (p < 0)
            {
                double start = _panStartT >= 0 ? _panStartT : line.Time;
                double end = _lineIdx + 1 < _doc.Lines.Count ? _doc.Lines[_lineIdx + 1].Time : start + 6.0;
                if (end <= start + 0.2) end = start + 6.0;
                // Finish slightly before the next line swaps in, so the final position (last glyph
                // just inside the right edge) is actually shown instead of being skipped.
                double lead = Math.Min(0.20, (end - start) * 0.08);
                double denom = end - start - lead;
                if (denom < 0.2) denom = 0.2;
                p = (t - start) / denom;
                if (p < 0) p = 0; else if (p > 1) p = 1;
            }
            p = p * p * (3.0 - 2.0 * p);
            _lyricPan.X = -overflow * p;
            _panActive = p < 0.999 || transActive;
        }
    }
}
