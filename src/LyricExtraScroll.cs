// ---------------------------------------------------------------------------
// LyricExtraScroll.cs
//
// Pure geometry/timing helpers for the optional long-translation scroll. The
// translation row uses its own measured width and overflow; it never borrows
// the original lyric's width or pan offset.
// ---------------------------------------------------------------------------
using System;

namespace Amc
{
    public static class LyricExtraScroll
    {
        public const double FitTolerance = 0.5;

        public static bool Overflows(double textWidth, double boxWidth)
        {
            return textWidth - boxWidth > FitTolerance;
        }

        /// <summary>Width the translated TextBlock needs so its tail exists in layout
        /// while the host clips the visible window.</summary>
        public static double RequiredWidth(double textWidth, double boxWidth)
        {
            if (Overflows(textWidth, boxWidth)) return textWidth + 1.0;
            return boxWidth;
        }

        /// <summary>Horizontal offset after applying the same smoothstep curve used by
        /// the original lyric pan. Progress is clamped by the caller's timing helper.</summary>
        public static double Offset(double textWidth, double boxWidth, double progress)
        {
            if (!Overflows(textWidth, boxWidth)) return 0.0;
            double p = progress;
            if (p < 0.0) p = 0.0; else if (p > 1.0) p = 1.0;
            p = p * p * (3.0 - 2.0 * p);
            return -(textWidth - boxWidth) * p;
        }

        /// <summary>Linear 0..1 timing within one lyric line, finishing slightly before
        /// the next line swaps in so the tail is actually visible.</summary>
        public static double Progress(double t, double start, double end)
        {
            if (end <= start + 0.2) end = start + 6.0;
            double lead = Math.Min(0.20, (end - start) * 0.08);
            double denom = end - start - lead;
            if (denom < 0.2) denom = 0.2;
            double p = (t - start) / denom;
            if (p < 0.0) p = 0.0; else if (p > 1.0) p = 1.0;
            return p;
        }
    }
}
