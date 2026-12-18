// ---------------------------------------------------------------------------
// LyricSingle.cs
//
// Pure helpers for the single-line translation mode. When enabled it reserves
// two lyric rows (original + translation) even if a line has no translation;
// the original is then vertically centred in the reserved block.
// ---------------------------------------------------------------------------
using System;

namespace Amc
{
    public static class LyricSingle
    {
        public const int Rows = 2;

        public static int RowCount(bool multi, int multiRows, bool singleExtra)
        {
            if (multi) return LyricWindow.ClampRows(multiRows);
            return singleExtra ? Rows : 1;
        }

        public static double RowHeightFor(bool multi, bool singleExtra, double font,
            double gap, double activeScale)
        {
            if (multi) return LyricWindow.RowHeight(font, gap, activeScale);
            if (singleExtra) return LyricWindow.RowHeight(font, gap, 1.0);
            return 0;
        }

        public static string Translation(LyricLine line, string language)
        {
            string text = LyricExtraUtil.PickText(line, LyricExtraKind.Translation, language);
            return text == null ? "" : text.TrimEnd();
        }

        /// <summary>Top of the original row inside the reserved lyric box. A translated
        /// line starts at the top; a line without translation sits centred vertically.</summary>
        public static double VerticalTop(bool hasTranslation, double rowHeight, double boxHeight)
        {
            if (hasTranslation || rowHeight <= 0) return 0;
            if (boxHeight > rowHeight) return (boxHeight - rowHeight) * 0.5;
            return rowHeight * 0.5;
        }
    }
}
