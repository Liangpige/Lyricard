using System;
using System.Windows.Media;

namespace Amc
{
    /// <summary>
    /// The control panel's own colour room. Desktop cards have a separate theme system
    /// (ThemeKit / the card-look presets); nothing here ever changes a card.
    ///
    /// Every studio colour is a mutable static slot so the same widgets can be repainted by
    /// rebuilding the window with another Scheme. Values must be read while constructing UI,
    /// never captured in static readonly brushes. Five dark schemes share the same contrast
    /// hierarchy and differ in temperature and accent: the default remains ink-green.
    /// </summary>
    public static class StudioPalette
    {
        public sealed class Scheme
        {
            public string Id;       // persisted in config.ini (StudioTheme=...)
            public string NameKey;  // Strings key for the display name
            public string NoteKey;  // Strings key for the short mood note

            public Color Sidebar, SidebarRaised, SidebarText, SidebarDim, SidebarFaint;
            public Color Paper, PaperDeep, Surface, SurfaceAlt, SurfaceHover;
            public Color Ink, Muted, Faint, Line, LineStrong, TrackOff;
            public Color Accent, AccentHover, AccentPress, AccentSoft, OnAccent;
            public Color Gold, GoldSoft, Brass, VinylWax, VinylGroove, VinylShade, VinylSheen;
            public Color Teal, TealFill, TealHover, TealPress, TealSoft;
            public Color Success, Danger, DangerSoft, DangerLine;
            public Color DeepCard, DeepCardAlt, DeepText, DeepMuted;
        }

        public static Color Sidebar, SidebarRaised, SidebarText, SidebarDim, SidebarFaint;
        public static Color Paper, PaperDeep, Surface, SurfaceAlt, SurfaceHover;
        public static Color Ink, Muted, Faint, Line, LineStrong, TrackOff;
        public static Color Accent, AccentHover, AccentPress, AccentSoft, OnAccent;
        public static Color Gold, GoldSoft, Brass, VinylWax, VinylGroove, VinylShade, VinylSheen;
        public static Color Teal, TealFill, TealHover, TealPress, TealSoft;
        public static Color Success, Danger, DangerSoft, DangerLine;
        public static Color DeepCard, DeepCardAlt, DeepText, DeepMuted;

        public static string CurrentId = "ink";

        /// <summary>Linear channel blend used for derived tokens (lighter accent hover etc.).</summary>
        public static Color Mix(Color a, Color b, double amount)
        {
            double t = Math.Max(0, Math.Min(1, amount));
            return Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * t),
                (byte)Math.Round(a.G + (b.G - a.G) * t),
                (byte)Math.Round(a.B + (b.B - a.B) * t));
        }

        static Color C(int rgb)
        {
            return Color.FromRgb((byte)((rgb >> 16) & 255), (byte)((rgb >> 8) & 255), (byte)(rgb & 255));
        }

        static Color C(int r, int g, int b)
        {
            return Color.FromRgb((byte)r, (byte)g, (byte)b);
        }

        // Ink-green charcoal: the original atelier. Sparse clay and celadon stay as quiet
        // editorial accents on warmer slate planes.
        static Scheme InkGreen()
        {
            var s = new Scheme();
            s.Id = "ink"; s.NameKey = "studio.theme.ink"; s.NoteKey = "studio.theme.ink.note";
            s.Sidebar = C(0x070C0B); s.SidebarRaised = C(0x14201C); s.SidebarText = C(0xECE6D8);
            s.SidebarDim = C(0x97A79E); s.SidebarFaint = C(0x64776E);
            s.Paper = C(0x0C1210); s.PaperDeep = C(0x121B18); s.Surface = C(0x16201D);
            s.SurfaceAlt = C(0x1C2923); s.SurfaceHover = C(0x26372F);
            s.Ink = C(0xECE6DA); s.Muted = C(0xA9B4AB); s.Faint = C(0x84938B);
            s.Line = C(0x2A3832); s.LineStrong = C(0x41544B); s.TrackOff = C(0x2F3E37);
            s.Accent = C(0xBC806C); s.AccentHover = C(0xCD9581); s.AccentPress = C(0xA16958);
            s.AccentSoft = C(0x31221D); s.OnAccent = C(0xFAF5E9);
            s.Gold = C(0xCFB88D); s.GoldSoft = C(0x27231B); s.Brass = C(0xB5996F);
            s.VinylWax = C(0x533D34); s.VinylGroove = C(119, 94, 79);
            s.VinylShade = C(24, 16, 12); s.VinylSheen = C(202, 172, 148);
            s.Teal = C(0x7FB0A0); s.TealFill = C(0x306053); s.TealHover = C(0x3C7565);
            s.TealPress = C(0x254C42); s.TealSoft = C(0x19312A);
            s.Success = C(0x73B199); s.Danger = C(0xD38671); s.DangerSoft = C(0x311F1A); s.DangerLine = C(0x5E3A2F);
            s.DeepCard = C(0x122721); s.DeepCardAlt = C(0x223D34);
            s.DeepText = C(0xF4EEE1); s.DeepMuted = C(0xADC1B6);
            return s;
        }

        // Night-navy with a quiet porcelain-blue ink and rose-quartz clay: cool, clear,
        // and still unmistakably dark.
        static Scheme IndigoNight()
        {
            var s = new Scheme();
            s.Id = "indigo"; s.NameKey = "studio.theme.indigo"; s.NoteKey = "studio.theme.indigo.note";
            s.Sidebar = C(0x070B14); s.SidebarRaised = C(0x162033); s.SidebarText = C(0xE6E8EF);
            s.SidebarDim = C(0x929CB5); s.SidebarFaint = C(0x5E6A86);
            s.Paper = C(0x0B101A); s.PaperDeep = C(0x111827); s.Surface = C(0x151D2D);
            s.SurfaceAlt = C(0x1C273B); s.SurfaceHover = C(0x283650);
            s.Ink = C(0xE7E8ED); s.Muted = C(0xA6ADC0); s.Faint = C(0x808BA5);
            s.Line = C(0x283247); s.LineStrong = C(0x405171); s.TrackOff = C(0x2A3650);
            s.Accent = C(0xB98E9E); s.AccentHover = C(0xD2A6B5); s.AccentPress = C(0x9D7384);
            s.AccentSoft = C(0x32212E); s.OnAccent = C(0xF8F4EE);
            s.Gold = C(0xD6C59B); s.GoldSoft = C(0x2E2C24); s.Brass = C(0xB5A57F);
            s.VinylWax = C(0x344261); s.VinylGroove = C(0x7686A3);
            s.VinylShade = C(0x101625); s.VinylSheen = C(0xC6CCDD);
            s.Teal = C(0x8CAFD8); s.TealFill = C(0x345D83); s.TealHover = C(0x42739E);
            s.TealPress = C(0x284A6A); s.TealSoft = C(0x1B2E43);
            s.Success = C(0x78B3AA); s.Danger = C(0xD59398); s.DangerSoft = C(0x34232B); s.DangerLine = C(0x684550);
            s.DeepCard = C(0x15263D); s.DeepCardAlt = C(0x2B4463);
            s.DeepText = C(0xF1EFE9); s.DeepMuted = C(0xABBBD3);
            return s;
        }

        // Aubergine black with plum-lacquer panels, a dusty orchid primary and warm apricot
        // details. Softer and more inward than a conventional "pink" theme.
        static Scheme PlumDusk()
        {
            var s = new Scheme();
            s.Id = "plum"; s.NameKey = "studio.theme.plum"; s.NoteKey = "studio.theme.plum.note";
            s.Sidebar = C(0x0E090E); s.SidebarRaised = C(0x211520); s.SidebarText = C(0xEEE4E5);
            s.SidebarDim = C(0xAE97A6); s.SidebarFaint = C(0x7F6978);
            s.Paper = C(0x120B11); s.PaperDeep = C(0x1A1119); s.Surface = C(0x21161F);
            s.SurfaceAlt = C(0x2B1D29); s.SurfaceHover = C(0x3E2A3A);
            s.Ink = C(0xF0E7E2); s.Muted = C(0xBBA8B1); s.Faint = C(0x96808C);
            s.Line = C(0x3E2C3A); s.LineStrong = C(0x5F4557); s.TrackOff = C(0x443241);
            s.Accent = C(0xC98975); s.AccentHover = C(0xDBA18E); s.AccentPress = C(0xAB6E5D);
            s.AccentSoft = C(0x402620); s.OnAccent = C(0xFCF5EE);
            s.Gold = C(0xD8BE96); s.GoldSoft = C(0x322922); s.Brass = C(0xB89A79);
            s.VinylWax = C(0x4E3348); s.VinylGroove = C(0x7D6577);
            s.VinylShade = C(0x1C1220); s.VinylSheen = C(0xDAC0CC);
            s.Teal = C(0xC095B6); s.TealFill = C(0x6D4668); s.TealHover = C(0x83587D);
            s.TealPress = C(0x593855); s.TealSoft = C(0x2C1B2B);
            s.Success = C(0x8FB49C); s.Danger = C(0xD58E86); s.DangerSoft = C(0x3C2428); s.DangerLine = C(0x714851);
            s.DeepCard = C(0x281B2D); s.DeepCardAlt = C(0x46304A);
            s.DeepText = C(0xF5ECE6); s.DeepMuted = C(0xD0BDC7);
            return s;
        }

        // Espresso and wild honey: warm umber planes, aged-bronze controls and a restrained
        // rust accent. Low light, like a reading lamp in a timber room.
        static Scheme AmberStudy()
        {
            var s = new Scheme();
            s.Id = "amber"; s.NameKey = "studio.theme.amber"; s.NoteKey = "studio.theme.amber.note";
            s.Sidebar = C(0x0C0A07); s.SidebarRaised = C(0x221C13); s.SidebarText = C(0xF1EADC);
            s.SidebarDim = C(0xB0A48F); s.SidebarFaint = C(0x837762);
            s.Paper = C(0x120E0A); s.PaperDeep = C(0x1B150F); s.Surface = C(0x231C14);
            s.SurfaceAlt = C(0x2E251A); s.SurfaceHover = C(0x403324);
            s.Ink = C(0xF1E9DA); s.Muted = C(0xBCB19B); s.Faint = C(0x978971);
            s.Line = C(0x403428); s.LineStrong = C(0x62503A); s.TrackOff = C(0x45392C);
            s.Accent = C(0xCE8A63); s.AccentHover = C(0xE0A37D); s.AccentPress = C(0xB0704E);
            s.AccentSoft = C(0x412B1E); s.OnAccent = C(0xFFF7EA);
            s.Gold = C(0xE0C28E); s.GoldSoft = C(0x3A2D1C); s.Brass = C(0xC2A46E);
            s.VinylWax = C(0x5A4030); s.VinylGroove = C(0x89705A);
            s.VinylShade = C(0x1C130C); s.VinylSheen = C(0xDCC4A5);
            s.Teal = C(0xD2B273); s.TealFill = C(0x7A5D2D); s.TealHover = C(0x93713B);
            s.TealPress = C(0x614A24); s.TealSoft = C(0x2E2518);
            s.Success = C(0xA9B88C); s.Danger = C(0xD99376); s.DangerSoft = C(0x3D2418); s.DangerLine = C(0x714633);
            s.DeepCard = C(0x2D2114); s.DeepCardAlt = C(0x4A3622);
            s.DeepText = C(0xF6ECDE); s.DeepMuted = C(0xD4C3A3);
            return s;
        }

        // Flint-grey graphite with silvered light and a touch of oatmeal stone. Almost
        // monochrome, for when any colour at all would feel loud.
        static Scheme SlateStone()
        {
            var s = new Scheme();
            s.Id = "slate"; s.NameKey = "studio.theme.slate"; s.NoteKey = "studio.theme.slate.note";
            s.Sidebar = C(0x08090A); s.SidebarRaised = C(0x181B1E); s.SidebarText = C(0xE9EAEA);
            s.SidebarDim = C(0x9EA3A8); s.SidebarFaint = C(0x6F777D);
            s.Paper = C(0x0D0E10); s.PaperDeep = C(0x141619); s.Surface = C(0x1B1D20);
            s.SurfaceAlt = C(0x24272B); s.SurfaceHover = C(0x33373D);
            s.Ink = C(0xEAE8E2); s.Muted = C(0xAAAEB4); s.Faint = C(0x868C92);
            s.Line = C(0x30343A); s.LineStrong = C(0x4C525A); s.TrackOff = C(0x353A40);
            s.Accent = C(0xB7A995); s.AccentHover = C(0xCFC2AF); s.AccentPress = C(0x978B7A);
            s.AccentSoft = C(0x2E2B27); s.OnAccent = C(0xFAF7F0);
            s.Gold = C(0xDED4C0); s.GoldSoft = C(0x2E2C27); s.Brass = C(0xB6AB97);
            s.VinylWax = C(0x48494D); s.VinylGroove = C(0x747679);
            s.VinylShade = C(0x151618); s.VinylSheen = C(0xC7C8C9);
            s.Teal = C(0xC5CED6); s.TealFill = C(0x4B5B68); s.TealHover = C(0x5C6E7D);
            s.TealPress = C(0x3B4954); s.TealSoft = C(0x232C34);
            s.Success = C(0x8FB7A6); s.Danger = C(0xD18F81); s.DangerSoft = C(0x382728); s.DangerLine = C(0x674B4D);
            s.DeepCard = C(0x20252B); s.DeepCardAlt = C(0x36404A);
            s.DeepText = C(0xF2F0EB); s.DeepMuted = C(0xB9C0C7);
            return s;
        }

        public static readonly Scheme[] Schemes = new Scheme[] { InkGreen(), IndigoNight(), PlumDusk(), AmberStudy(), SlateStone() };

        /// <summary>Config values are ids. Unknown / old values quietly fall back to the default.</summary>
        public static string Normalize(string id)
        {
            string key = (id ?? "").Trim().ToLowerInvariant();
            for (int i = 0; i < Schemes.Length; i++) if (Schemes[i].Id == key) return key;
            return "ink";
        }

        /// <summary>Looks up a scheme without changing the live palette (used by preview tiles).</summary>
        public static Scheme Find(string id)
        {
            string key = Normalize(id);
            for (int i = 0; i < Schemes.Length; i++) if (Schemes[i].Id == key) return Schemes[i];
            return Schemes[0];
        }

        /// <summary>Switches the live control-room colours. Callers rebuild the window afterwards.</summary>
        public static void Apply(string id)
        {
            Scheme s = Find(id);
            CurrentId = s.Id;
            Sidebar = s.Sidebar; SidebarRaised = s.SidebarRaised; SidebarText = s.SidebarText;
            SidebarDim = s.SidebarDim; SidebarFaint = s.SidebarFaint;
            Paper = s.Paper; PaperDeep = s.PaperDeep; Surface = s.Surface; SurfaceAlt = s.SurfaceAlt; SurfaceHover = s.SurfaceHover;
            Ink = s.Ink; Muted = s.Muted; Faint = s.Faint; Line = s.Line; LineStrong = s.LineStrong; TrackOff = s.TrackOff;
            Accent = s.Accent; AccentHover = s.AccentHover; AccentPress = s.AccentPress; AccentSoft = s.AccentSoft; OnAccent = s.OnAccent;
            Gold = s.Gold; GoldSoft = s.GoldSoft; Brass = s.Brass; VinylWax = s.VinylWax;
            VinylGroove = s.VinylGroove; VinylShade = s.VinylShade; VinylSheen = s.VinylSheen;
            Teal = s.Teal; TealFill = s.TealFill; TealHover = s.TealHover; TealPress = s.TealPress; TealSoft = s.TealSoft;
            Success = s.Success; Danger = s.Danger; DangerSoft = s.DangerSoft; DangerLine = s.DangerLine;
            DeepCard = s.DeepCard; DeepCardAlt = s.DeepCardAlt; DeepText = s.DeepText; DeepMuted = s.DeepMuted;
        }

        public const string UiFont = "Microsoft YaHei UI, Segoe UI";
        public const string DisplayFont = "Georgia, Microsoft YaHei UI, Segoe UI";
    }
}
