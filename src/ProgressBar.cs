// Progress-bar presentation helpers: style names, corner radius, segment snapping and glow.
// Kept out of CardWindow so the preview and the live bar agree on the same geometry.
using System;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Amc
{
    public static class ProgressBar
    {
        public const string Line = "line";
        public const string Pill = "pill";
        public const string GlowStyle = "glow";
        public const string Segment = "segment";

        public static string Normalize(string style)
        {
            if (style == Pill || style == GlowStyle || style == Segment) return style;
            return Line;
        }

        // Pill and glow are always fully rounded; the other two respect the custom radius.
        public static double Radius(string style, double thickness, double custom)
        {
            style = Normalize(style);
            if (style == Pill || style == GlowStyle) return Math.Max(0, thickness / 2.0);
            return Math.Max(0, custom);
        }

        // Segmented mode only paints whole blocks, so a length change happens in 8 px steps.
        public static double FillWidth(double track, double frac, string style)
        {
            if (track <= 0) return 0;
            frac = frac < 0 ? 0 : (frac > 1 ? 1 : frac);
            if (Normalize(style) == Segment)
            {
                const double block = 8.0;
                double filled = Math.Floor(track * frac / block) * block;
                return Math.Min(track, Math.Max(0, filled));
            }
            return Math.Round(track * frac);
        }

        public static Effect Glow(string style, Brush fill)
        {
            if (Normalize(style) != GlowStyle) return null;
            SolidColorBrush solid = fill as SolidColorBrush;
            Color colour = solid != null ? solid.Color : Color.FromRgb(0xF2, 0xF3, 0xF5);
            return new DropShadowEffect
            {
                Color = colour,
                BlurRadius = 12,
                ShadowDepth = 0,
                Opacity = 0.75,
                Direction = 0
            };
        }
    }
}
