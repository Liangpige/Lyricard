using System;
using System.Globalization;
using System.Windows.Media;

namespace Amc
{
    /// <summary>
    /// One-click colour themes. A theme is a single seed colour; every text/control/bar key is
    /// derived from it, so the card keeps its contrast: text goes near-white on a dark backdrop and
    /// near-black on a light one, and the artist line stays dimmer than the title.
    ///
    /// Kept separate from Config on purpose: Config owns the values, this file only decides what
    /// they should be. Applying a theme writes the normal colour keys, so every theme stays
    /// hand-editable afterwards (and presets capture it like any other look).
    /// </summary>
    static class ThemeKit
    {
        public sealed class Preset
        {
            public string Key;
            public string Hex;
        }

        public static readonly Preset[] Presets =
        {
            new Preset { Key = "theme.gold",   Hex = "#FFE0B44A" },
            new Preset { Key = "theme.mint",   Hex = "#FF5BD6B6" },
            new Preset { Key = "theme.rose",   Hex = "#FFF07AA0" },
            new Preset { Key = "theme.steel",  Hex = "#FFB9C6D6" },
            new Preset { Key = "theme.sky",    Hex = "#FF6FB2FF" }
        };

        public static Color Parse(string hex, Color fallback)
        {
            Color c;
            return TryParse(hex, out c) ? c : fallback;
        }

        public static bool TryParse(string hex, out Color c)
        {
            c = Colors.White;
            if (string.IsNullOrEmpty(hex)) return false;
            string s = hex.Trim();
            if (s.StartsWith("#")) s = s.Substring(1);
            if (s.Length != 6 && s.Length != 8) return false;
            int a = 255, off = 0;
            if (s.Length == 8)
            {
                if (!int.TryParse(s.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out a)) return false;
                off = 2;
            }
            int r, g, b;
            if (!int.TryParse(s.Substring(off, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)) return false;
            if (!int.TryParse(s.Substring(off + 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)) return false;
            if (!int.TryParse(s.Substring(off + 4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b)) return false;
            c = Color.FromArgb((byte)a, (byte)r, (byte)g, (byte)b);
            return true;
        }

        public static string Hex(Color c)
        {
            return "#" + c.A.ToString("X2", CultureInfo.InvariantCulture)
                       + c.R.ToString("X2", CultureInfo.InvariantCulture)
                       + c.G.ToString("X2", CultureInfo.InvariantCulture)
                       + c.B.ToString("X2", CultureInfo.InvariantCulture);
        }

        static Color Mix(Color a, Color b, double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb(
                (byte)Math.Round(a.A + (b.A - a.A) * t),
                (byte)Math.Round(a.R + (b.R - a.R) * t),
                (byte)Math.Round(a.G + (b.G - a.G) * t),
                (byte)Math.Round(a.B + (b.B - a.B) * t));
        }

        /// <summary>
        /// Saturates a muddy cover average: album art is usually grey-ish, and a grey "theme" would
        /// just dim everything without changing the mood.
        /// </summary>
        public static Color Punch(Color c, double amount)
        {
            double avg = (c.R + c.G + c.B) / 3.0;
            return Color.FromArgb(c.A,
                (byte)Math.Max(0, Math.Min(255, avg + (c.R - avg) * amount)),
                (byte)Math.Max(0, Math.Min(255, avg + (c.G - avg) * amount)),
                (byte)Math.Max(0, Math.Min(255, avg + (c.B - avg) * amount)));
        }

        /// <summary>
        /// Writes the derived palette into the config. <paramref name="lightBackdrop"/> flips the
        /// text towards dark ink, which is the only way the card stays readable on pale wallpapers.
        /// </summary>
        public static void Apply(Config cfg, Color seed, bool lightBackdrop)
        {
            if (cfg == null) return;
            seed = Punch(seed, 1.45);

            Color ink = lightBackdrop ? Colors.Black : Colors.White;
            Color text = Mix(seed, ink, 0.78);        // readable, still tinted by the seed
            Color artist = Mix(text, ink, 0.22);      // the secondary line sits a touch dimmer
            Color controls = Mix(seed, text, 0.55);
            Color bars = Mix(seed, ink, 0.35);
            Color radial = controls;

            cfg.TitleColor = Hex(text);
            cfg.ArtistColor = Hex(artist);
            cfg.LyricColor = Hex(artist);
            cfg.ControlsColor = Hex(controls);
            cfg.BarFillColor = Hex(seed);
            cfg.BarsColor = Hex(bars);
            cfg.RadialColor = Hex(radial);
        }
    }
}
