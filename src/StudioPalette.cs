using System;
using System.Windows.Media;

namespace Amc
{
    /// <summary>
    /// The control panel's after-hours library palette: ink-green charcoal,
    /// warm slate cards, antique brass and a restrained celadon ink. Kept apart
    /// from the desktop card's theme on purpose -- the card keeps its own look,
    /// this is only the room where it is configured.
    /// </summary>
    public static class StudioPalette
    {
        public static readonly Color Sidebar = Color.FromRgb(7, 12, 11);
        public static readonly Color SidebarRaised = Color.FromRgb(20, 32, 28);
        public static readonly Color SidebarText = Color.FromRgb(236, 230, 216);
        public static readonly Color SidebarDim = Color.FromRgb(151, 167, 158);
        public static readonly Color SidebarFaint = Color.FromRgb(100, 119, 110);

        // Elevation is expressed with small warm-slate steps, never white overlays.
        // The page is the quietest plane; cards and wells lift by only a few values.
        public static readonly Color Paper = Color.FromRgb(12, 18, 16);
        public static readonly Color PaperDeep = Color.FromRgb(18, 27, 24);
        public static readonly Color Surface = Color.FromRgb(22, 32, 29);
        public static readonly Color SurfaceAlt = Color.FromRgb(28, 41, 35);
        public static readonly Color SurfaceHover = Color.FromRgb(38, 55, 47);
        public static readonly Color Ink = Color.FromRgb(236, 230, 218);
        public static readonly Color Muted = Color.FromRgb(169, 180, 171);
        public static readonly Color Faint = Color.FromRgb(132, 147, 139);
        public static readonly Color Line = Color.FromRgb(42, 56, 50);
        public static readonly Color LineStrong = Color.FromRgb(65, 84, 75);
        public static readonly Color TrackOff = Color.FromRgb(47, 62, 55);

        // Muted clay and antique brass stay as small editorial marks. Celadon is
        // the one working accent: bright enough to read on charcoal, never neon.
        public static readonly Color Accent = Color.FromRgb(188, 128, 108);
        public static readonly Color AccentHover = Color.FromRgb(205, 149, 129);
        public static readonly Color AccentPress = Color.FromRgb(161, 105, 88);
        public static readonly Color AccentSoft = Color.FromRgb(49, 34, 29);
        public static readonly Color OnAccent = Color.FromRgb(250, 245, 233);
        public static readonly Color Gold = Color.FromRgb(207, 184, 141);
        public static readonly Color GoldSoft = Color.FromRgb(39, 35, 27);
        public static readonly Color Brass = Color.FromRgb(181, 153, 111);
        public static readonly Color VinylWax = Color.FromRgb(83, 61, 52);
        public static readonly Color Teal = Color.FromRgb(127, 176, 160);
        public static readonly Color TealFill = Color.FromRgb(48, 96, 83);
        public static readonly Color TealHover = Color.FromRgb(60, 117, 101);
        public static readonly Color TealPress = Color.FromRgb(37, 76, 66);
        public static readonly Color TealSoft = Color.FromRgb(25, 49, 42);
        public static readonly Color Success = Color.FromRgb(115, 177, 153);
        public static readonly Color Danger = Color.FromRgb(211, 134, 113);
        public static readonly Color DangerSoft = Color.FromRgb(49, 31, 26);
        public static readonly Color DangerLine = Color.FromRgb(94, 58, 47);

        public static readonly Color DeepCard = Color.FromRgb(18, 39, 33);
        public static readonly Color DeepCardAlt = Color.FromRgb(34, 61, 52);
        public static readonly Color DeepText = Color.FromRgb(244, 238, 225);
        public static readonly Color DeepMuted = Color.FromRgb(173, 193, 182);

        public const string UiFont = "Microsoft YaHei UI, Segoe UI";
        public const string DisplayFont = "Georgia, Microsoft YaHei UI, Segoe UI";
    }
}
