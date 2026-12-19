// Config.Defaults.cs - part of the partial Config class; see Config.cs for the data fields.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace Amc
{
    public partial class Config
    {
        /// <summary>
        /// Baseline for applying a look preset: the tuned geometry, but every appearance *switch*
        /// forced off and every style key left at its neutral value. A preset then only turns on
        /// what it explicitly stores -- keys added after a preset was saved must read as "off"
        /// instead of inheriting whatever the previous preset happened to leave behind
        /// (2026-12-12, at the owner's request).
        /// </summary>
        public void ResetLookOff()
        {
            ResetLookDefaults();
            // Data-driven on purpose: LookPairs() is the definition of "appearance", so a key added
            // there is automatically part of the off-baseline. Non-boolean keys keep the tuned value.
            foreach (string pair in LookPairs())
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                string v = pair.Substring(eq + 1).Trim();
                if (!string.Equals(v, "True", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(v, "False", StringComparison.OrdinalIgnoreCase)) continue;
                ApplyKey(pair.Substring(0, eq), "False");
            }
        }

        // restore every appearance / behaviour value to the tuned defaults (position is kept)
        public void ResetLookDefaults()
        {
            Scale = 0.73;
            Opacity = 0.94;
            // ClearBg is deliberately NOT reset here: whether the card draws a plate is a habit the
            // user sets once, not part of a colour scheme. Resetting it (or letting a preset carry
            // it) made the background "come back by itself" after 恢复默认 / 套用预设 (2026-12-12).
            BgMargin = 0;
            BgBorder = false;
            BgBorderWidth = 1;
            BgBorderStyle = "solid";
            BgBorderColor = "";
            BgBorderColor2 = "";
            BgFrostBlur = 18;
            BgFrostMix = 0.35;
            BgOpacity = 238.0 / 255.0;
            BgSource = "art";
            BgColor = "";
            BgGradColor = "";
            BgGradAngle = 45;
            BgFollow = 1.0;
            BgRadius = 18;
            ArtSpin = true;
            ArtShape = "circle";
            ArtShadow = true;
            TextShadow = false;
            ControlsColor = "";
            AdaptTitle = false;
            AdaptArtist = false;
            AdaptLyric = false;
            AdaptBar = false;
            AdaptBtn = false;
            AdaptBars = false;
            BarsAdaptMode = "off";
            TitleLight = "#FF1B1B1F"; TitleDark = "#FFFFFFFF";
            ArtistLight = "#FF1B1B1F"; ArtistDark = "#FFFFFFFF";
            LyricLight = "#FF1B1B1F"; LyricDark = "#FFFFFFFF";
            BarFillLight = "#FF4A4F57"; BarFillDark = "#FFFFFFFF";
            BarTrackLight = ""; BarTrackDark = "";
            ControlsLight = "#FF1B1B1F"; ControlsDark = "#FFFFFFFF";
            BarsLight = "#FF1B1B1F"; BarsDark = "#FFFFFFFF";
            ArtSat = 0.2;
            ArtBlur = 0.0;
            ArtBlackAlpha = 1.0;
            ArtHiCut = 0.08;
            TitleScale = 1.0;
            ArtistScale = 1.0;
            LyricScale = 1.0;
            LyricScroll = true;
            LyricOutline = false;
            AnimSongChange = true;
            AnimTitleSlide = true;
            AnimCoverFade = true;
            AnimLyricFade = true;
            LyricMulti = false;
            LyricRows = LyricWindow.DefaultRows;
            LyricActiveRow = LyricWindow.DefaultActiveRow;
            LyricInactiveColor = "";
            LyricInactiveOpacity = 0.45;
            LyricActiveScale = 1.15;
            LyricLineGap = 4;
            LyricExtra = false;
            LyricSingleExtra = false;
            LyricSingleOpacity = 0.45;
            LyricSingleScale = 1.0;
            LyricSingleGap = 4;
            LyricExtraScroll = false;
            LyricExtraPlaceholderOriginal = false;
            LyricExtraSameText = false;
            LyricExtraOrder = LyricExtraUtil.DefaultOrder;
            LyricExtraLang = "";
            TitleWeight = 600;
            ArtistWeight = 400;
            LyricWeight = 400;
            TitleFont = "";
            ArtistFont = "";
            LyricFont = "";
            TitleGradient = false; TitleGradientColor = ""; TitleGradientAngle = 0;
            ArtistGradient = false; ArtistGradientColor = ""; ArtistGradientAngle = 0;
            LyricGradient = false; LyricGradientColor = ""; LyricGradientAngle = 0;
            TitleColor = "";
            ArtistColor = "";
            LyricColor = "";
            BarThickness = 3.0;
            BarsGradient = false;
            BarsColor2 = "";
            ProgressBarStyle = "line";
            ProgressBarRadius = 0.0;
            BarScale = 1.0;
            BarColor = "";
            BarFillColor = "";
            ArtSize = 92.0;
            ArtBrightness = 1.0;
            ArtContrast = 1.0;
            ArtWarmth = 0.0;
            ArtHue = 0.0;
            ArtVignette = 0.0;
            RadialOn = true;
            RadialFollowSpin = true;
            RadialInside = true;
            RadialLength = 12.0;
            RadialThickness = 1.0;
            RadialGap = 0.0;
            RadialGain = 0.9;
            RadialMinLength = 0.5;
            RadialBandsMode = "mirror";
            RadialEdgeStyle = "top";
            RadialDualSymmetry = "mirror";
            RadialReverse = false;
            RadialColor = "#FFC9CCD2";
            RadialAdaptMode = "cover";
            RadialLight = "#4A4F57";
            RadialDark = "#C9CCD2";
            ArtTint = false;
            ArtTintDark = "#3A0A0A";
            ArtTintLight = "#FFB4B4";
            ArtTintMix = 1.0;
            ArtistMaxChars = 15;
            BarsCount = 0;
            BarsAttack = 0.6;
            BarsRelease = 0.4;
            BarsThickness = 4.0;
            BarsLength = 320.0;
            BarsMaxHeight = 14.0;
            BarsMinHeight = 1.0;
            BarsStyle = "line";
            BarsPeak = false;
            BarsColor = "";
        }

        /// <summary>
        /// Both keys behind the "follow" rules used to be derived from another colour: the transport
        /// row borrowed the lyric colour, the spectrum borrowed the bar colours. That coupling is
        /// gone, but an old config that never set the key would jump to white — so freeze the value
        /// it has been showing into its own key, once, and save.
        /// </summary>
        void PinFollowedColours()
        {
            bool dirty = false;
            if (string.IsNullOrEmpty(ControlsColor) && !string.IsNullOrEmpty(LyricColor))
            {
                ControlsColor = LyricColor;
                dirty = true;
            }
            if (string.IsNullOrEmpty(BarsColor))
            {
                if (!string.IsNullOrEmpty(BarFillColor)) { BarsColor = BarFillColor; dirty = true; }
                else if (!string.IsNullOrEmpty(BarColor)) { BarsColor = Dim(BarColor, 0.8); dirty = true; }
            }
            if (dirty) Save();
        }
    }
}
