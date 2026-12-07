// ---------------------------------------------------------------------------
// LyricRows.cs
//
// Pure text helper for the multi-line lyric view. The card still draws into one
// TextBlock, but that block contains N lines with blanks padded above and below
// so the active line always sits on the same row. Keeping this arithmetic out of
// CardWindow makes the row/active settings easy to test and reuse.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Text;

namespace Amc
{
    public static class LyricWindow
    {
        public const int MinRows = 1;
        public const int MaxRows = 5;
        public const int DefaultRows = 3;
        public const int DefaultActiveRow = 2;

        public static int ClampRows(int rows)
        {
            if (rows < MinRows) return MinRows;
            if (rows > MaxRows) return MaxRows;
            return rows;
        }

        public static int ClampActive(int active, int rows)
        {
            if (active < 1) return 1;
            if (active > rows) return rows;
            return active;
        }

        /// <summary>
        /// Build the window of lines around <paramref name="active"/>. Slots that fall
        /// outside the song become empty strings, so the active line never shifts up
        /// at the first line or down at the last one.
        /// </summary>
        public static string[] Window(IList<string> lines, int active, int rows, int activeRow)
        {
            rows = ClampRows(rows);
            activeRow = ClampActive(activeRow, rows);
            string[] window = new string[rows];
            for (int slot = 0; slot < rows; slot++)
            {
                int index = active - (activeRow - 1) + slot;
                window[slot] = (lines != null && index >= 0 && index < lines.Count && lines[index] != null)
                    ? lines[index] : "";
            }
            return window;
        }

        public static string Join(string[] window)
        {
            if (window == null || window.Length == 0) return "";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < window.Length; i++)
            {
                if (i > 0) sb.Append('\n');
                sb.Append(window[i]);
            }
            return sb.ToString();
        }

        public static double RowHeight(double font, double gap, double activeScale)
        {
            double scale = activeScale < 1.0 ? 1.0 : activeScale;
            return LineHeight(font, 1.271) * scale + (gap < 0 ? 0 : gap);
        }

        /// <summary>One line's height, matching LayoutEngine.LineH.</summary>
        public static double LineHeight(double font, double lineFactor)
        {
            return font * lineFactor;
        }
    }
}
