// ---------------------------------------------------------------------------
// CardWindow.LyricTrans.cs
//
// Translation-row overlay and its independent horizontal pan. The multi-line
// view uses _lyricTrans for the active line's translation so the original row
// (_lyricActive) and the translation can scroll independently. In the
// single-line translation mode the translation already lives in _lyricActive;
// the original stays in _lyric and pans through _lyricPan.
// ---------------------------------------------------------------------------
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Amc
{
    public partial class CardWindow : Window
    {
        void HideTranslationOverlay()
        {
            if (_lyricTrans != null)
            {
                _lyricTrans.Visibility = Visibility.Collapsed;
                if (_lyricTransPan != null) _lyricTransPan.X = 0;
            }
            _panTransKey = null;
        }

        /// <summary>Move a multi-line translation row out of the inline text block
        /// and into its own clipped overlay. slot is the row index; -1 hides it.</summary>
        void ShowMultiTranslation(int slot, string text, double rowH, double baseSize)
        {
            if (_lyricTrans == null || _lyricTransPan == null) return;
            if (slot < 0 || string.IsNullOrEmpty(text))
            {
                HideTranslationOverlay();
                return;
            }
            _lyricTrans.Visibility = Visibility.Visible;
            _lyricTrans.Text = text;
            _lyricTrans.FontSize = baseSize;
            _lyricTrans.LineHeight = rowH;
            _lyricTrans.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            _lyricTrans.FontFamily = _lyric.FontFamily;
            _lyricTrans.FontWeight = _lyric.FontWeight;
            _lyricTrans.Foreground = _wordInactiveBrush ?? InactiveBrush(_lyric.Foreground);
            _lyricTrans.Outline = _cfg.LyricOutline;
            _lyricTrans.Height = rowH;
            _lyricTrans.TextTrimming = TextTrimming.None;
            _lyricTrans.TextWrapping = TextWrapping.NoWrap;
            Canvas.SetLeft(_lyricTrans, 0);
            Canvas.SetTop(_lyricTrans, slot * rowH);
            _lyricTransPan.X = 0;
            _panTransKey = null;
        }

        void ResetTranslationPan()
        {
            if (_lyricTransPan != null) _lyricTransPan.X = 0;
            if (!_cfg.LyricMulti && _cfg.LyricSingleExtra && _lyricActivePan != null)
                _lyricActivePan.X = 0;
            _panTransKey = null;
        }

        /// <summary>Pan the translation by its own measured overflow. Returns true while
        /// it is mid-scroll so the frame limiter can keep 60 fps even if the original
        /// line fits or is not scrolling.</summary>
        bool PanTranslation(double t, double boxW, double pw)
        {
            LyricTextBlock view;
            TranslateTransform pan;
            if (_cfg.LyricMulti)
            {
                view = _lyricTrans;
                pan = _lyricTransPan;
            }
            else
            {
                view = _cfg.LyricSingleExtra ? _lyricActive : null;
                pan = _lyricActivePan;
            }
            if (view == null || pan == null) return false;
            if (!_cfg.LyricExtraScroll || boxW <= 2.0 || view.Visibility != Visibility.Visible)
            {
                pan.X = 0;
                return false;
            }
            string text = view.Text == null ? "" : view.Text.TrimEnd();
            if (text.Length == 0)
            {
                pan.X = 0;
                return false;
            }
            string key = (_cfg.LyricMulti ? "m" : "s") + "|"
                       + _lineIdx.ToString(CultureInfo.InvariantCulture) + "|"
                       + view.FontSize.ToString("0.###", CultureInfo.InvariantCulture) + "|"
                       + (view.FontFamily.Source ?? "") + "|"
                       + boxW.ToString("0.##", CultureInfo.InvariantCulture) + "|" + text;
            if (key != _panTransKey)
            {
                _panTransKey = key;
                _panTransW = MeasureW(text, view.FontSize, WeightOf(_cfg.LyricWeight), pw, view.FontFamily);
            }
            if (!LyricExtraScroll.Overflows(_panTransW, boxW))
            {
                pan.X = 0;
                if (double.IsNaN(view.Width) || Math.Abs(view.Width - boxW) > 0.5) view.Width = boxW;
                return false;
            }
            double needW = LyricExtraScroll.RequiredWidth(_panTransW, boxW);
            if (double.IsNaN(view.Width) || Math.Abs(view.Width - needW) > 0.5) view.Width = needW;
            view.TextTrimming = TextTrimming.None;
            double start = _panStartT >= 0 ? _panStartT : _doc.Lines[_lineIdx].Time;
            double end = _lineIdx + 1 < _doc.Lines.Count ? _doc.Lines[_lineIdx + 1].Time : start + 6.0;
            double p = LyricExtraScroll.Progress(t, start, end);
            pan.X = LyricExtraScroll.Offset(_panTransW, boxW, p);
            return p < 0.999;
        }
    }
}
