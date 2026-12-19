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
            double gap, double scale)
        {
            if (multi) return LyricWindow.RowHeight(font, gap, scale);
            if (singleExtra)
                return LyricWindow.RowHeight(font, gap, ScaleOf(scale));
            return 0;
        }

        /// <summary>Clamp the single-line translation font multiplier. Values below 1 do
        /// not shrink the row itself; the row still has to fit the original line.</summary>
        public static double ScaleOf(double scale)
        {
            if (scale < 0.5) return 0.5;
            if (scale > 1.5) return 1.5;
            return scale;
        }

        public static string Translation(LyricLine line, string language, bool placeholderOriginal,
            bool showSameTranslation)
        {
            string text = LyricExtraUtil.PickDisplay(line, LyricExtraKind.Translation, language,
                placeholderOriginal, showSameTranslation);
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
