// Config.Presets.cs - part of the partial Config class; see Config.cs for the data fields.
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
        // Give a brand-new install the two presets above. Only called when there is no
        // config.ini at all, so someone who clears the list keeps it cleared.
        void SeedBuiltInPresets()
        {
            foreach (string line in BuiltInPresets)
            {
                int bar = line.IndexOf('|');
                if (bar <= 0) continue;
                var p = new LookPreset();
                p.Name = line.Substring(0, bar);
                p.Data = line.Substring(bar + 1);
                Presets.Add(p);
            }
        }

        public System.Collections.Generic.List<string> LookPairs()
        {
            var l = new System.Collections.Generic.List<string>();
            l.Add("Scale=" + Scale.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("Opacity=" + Opacity.ToString("0.###", CultureInfo.InvariantCulture));
            // The panel switch and the follow-the-cover theme are appearance too: keep every look
            // key in the payload so a preset always describes the whole card (2026-12-12).
            l.Add("ClearBg=" + ClearBg);
            l.Add("ThemeFromCover=" + ThemeFromCover);
            l.Add("BgMargin=" + BgMargin.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BgBorder=" + BgBorder);
            l.Add("BgBorderWidth=" + BgBorderWidth.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BgBorderStyle=" + (BgBorderStyle ?? "solid"));
            l.Add("BgBorderColor=" + (BgBorderColor ?? ""));
            l.Add("BgBorderColor2=" + (BgBorderColor2 ?? ""));
            l.Add("BgFrostBlur=" + BgFrostBlur.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BgFrostMix=" + BgFrostMix.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BgOpacity=" + BgOpacity.ToString("0.####", CultureInfo.InvariantCulture));
            l.Add("BgSource=" + BgSource);
            l.Add("BgColor=" + BgColor);
            l.Add("BgGradColor=" + BgGradColor);
            l.Add("BgGradAngle=" + BgGradAngle.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BgFollow=" + BgFollow.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BgRadius=" + BgRadius.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtSat=" + ArtSat.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtBlur=" + ArtBlur.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtBlackAlpha=" + ArtBlackAlpha.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtHiCut=" + ArtHiCut.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtSpin=" + ArtSpin);
            l.Add("ArtShape=" + ArtShape);
            l.Add("ArtShadow=" + ArtShadow);
            l.Add("TextShadow=" + TextShadow);
            l.Add("ControlsColor=" + ControlsColor);
            l.Add("AdaptTitle=" + AdaptTitle);
            l.Add("AdaptArtist=" + AdaptArtist);
            l.Add("AdaptLyric=" + AdaptLyric);
            l.Add("AdaptBar=" + AdaptBar);
            l.Add("AdaptBtn=" + AdaptBtn);
            l.Add("AdaptBars=" + AdaptBars);
            l.Add("BarsAdaptMode=" + BarsAdaptMode);
            l.Add("TitleLight=" + TitleLight);
            l.Add("TitleDark=" + TitleDark);
            l.Add("ArtistLight=" + ArtistLight);
            l.Add("ArtistDark=" + ArtistDark);
            l.Add("LyricLight=" + LyricLight);
            l.Add("LyricDark=" + LyricDark);
            l.Add("BarFillLight=" + BarFillLight);
            l.Add("BarFillDark=" + BarFillDark);
            l.Add("BarTrackLight=" + BarTrackLight);
            l.Add("BarTrackDark=" + BarTrackDark);
            l.Add("ControlsLight=" + ControlsLight);
            l.Add("ControlsDark=" + ControlsDark);
            l.Add("BarsLight=" + BarsLight);
            l.Add("BarsDark=" + BarsDark);
            l.Add("TitleScale=" + TitleScale.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtistScale=" + ArtistScale.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("LyricScale=" + LyricScale.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("LyricScroll=" + (LyricScroll ? "True" : "False"));
            l.Add("LyricOutline=" + (LyricOutline ? "True" : "False"));
            l.Add("AnimSongChange=" + (AnimSongChange ? "True" : "False"));
            l.Add("AnimTitleSlide=" + (AnimTitleSlide ? "True" : "False"));
            l.Add("AnimCoverFade=" + (AnimCoverFade ? "True" : "False"));
            l.Add("AnimLyricFade=" + (AnimLyricFade ? "True" : "False"));
            l.Add("LyricMulti=" + (LyricMulti ? "True" : "False"));
            l.Add("LyricRows=" + LyricRows.ToString(CultureInfo.InvariantCulture));
            l.Add("LyricActiveRow=" + LyricActiveRow.ToString(CultureInfo.InvariantCulture));
            l.Add("LyricInactiveColor=" + LyricInactiveColor);
            l.Add("LyricInactiveOpacity=" + LyricInactiveOpacity.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("LyricActiveScale=" + LyricActiveScale.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("LyricLineGap=" + LyricLineGap.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("LyricExtra=" + (LyricExtra ? "True" : "False"));
            l.Add("LyricSingleExtra=" + (LyricSingleExtra ? "True" : "False"));
            l.Add("LyricSingleOpacity=" + LyricSingleOpacity.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("LyricSingleScale=" + LyricSingleScale.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("LyricSingleGap=" + LyricSingleGap.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("LyricExtraScroll=" + (LyricExtraScroll ? "True" : "False"));
            l.Add("LyricExtraPlaceholderOriginal=" + (LyricExtraPlaceholderOriginal ? "True" : "False"));
            l.Add("LyricExtraSameText=" + (LyricExtraSameText ? "True" : "False"));
            l.Add("LyricExtraOrder=" + LyricExtraOrder);
            l.Add("LyricExtraLang=" + LyricExtraLang);
            l.Add("TitleWeight=" + TitleWeight.ToString(CultureInfo.InvariantCulture));
            l.Add("ArtistWeight=" + ArtistWeight.ToString(CultureInfo.InvariantCulture));
            l.Add("LyricWeight=" + LyricWeight.ToString(CultureInfo.InvariantCulture));
            l.Add("TitleFont=" + TitleFont);
            l.Add("ArtistFont=" + ArtistFont);
            l.Add("LyricFont=" + LyricFont);
            l.Add("TitleGradient=" + (TitleGradient ? "True" : "False"));
            l.Add("ArtistGradient=" + (ArtistGradient ? "True" : "False"));
            l.Add("LyricGradient=" + (LyricGradient ? "True" : "False"));
            l.Add("TitleGradientColor=" + TitleGradientColor);
            l.Add("ArtistGradientColor=" + ArtistGradientColor);
            l.Add("LyricGradientColor=" + LyricGradientColor);
            l.Add("TitleGradientAngle=" + TitleGradientAngle.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtistGradientAngle=" + ArtistGradientAngle.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("LyricGradientAngle=" + LyricGradientAngle.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("TitleColor=" + TitleColor);
            l.Add("ArtistColor=" + ArtistColor);
            l.Add("LyricColor=" + LyricColor);
            l.Add("BarThickness=" + BarThickness.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarsGradient=" + (BarsGradient ? "True" : "False"));
            l.Add("BarsColor2=" + (BarsColor2 ?? ""));
            l.Add("ProgressBarStyle=" + ProgressBar.Normalize(ProgressBarStyle));
            l.Add("ProgressBarRadius=" + ProgressBarRadius.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarScale=" + BarScale.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarColor=" + BarColor);
            l.Add("BarFillColor=" + BarFillColor);
            l.Add("ArtSize=" + ArtSize.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtBrightness=" + ArtBrightness.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtContrast=" + ArtContrast.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtWarmth=" + ArtWarmth.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtHue=" + ArtHue.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("ArtVignette=" + ArtVignette.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("RadialOn=" + RadialOn);
            l.Add("HideCover=" + HideCover);
            l.Add("RadialFollowSpin=" + RadialFollowSpin);
            l.Add("RadialInside=" + RadialInside);
            l.Add("RadialLength=" + RadialLength.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("RadialThickness=" + RadialThickness.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("RadialGap=" + RadialGap.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("RadialGain=" + RadialGain.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("RadialMinLength=" + RadialMinLength.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("RadialBandsMode=" + RadialBandsMode);
            l.Add("RadialEdgeStyle=" + RadialEdgeStyle);
            l.Add("RadialDualSymmetry=" + RadialDualSymmetry);
            l.Add("RadialReverse=" + (RadialReverse ? "True" : "False"));
            l.Add("RadialColor=" + RadialColor);
            l.Add("RadialAdaptMode=" + RadialAdaptMode);
            l.Add("RadialLight=" + RadialLight);
            l.Add("RadialDark=" + RadialDark);
            l.Add("ArtTint=" + ArtTint);
            l.Add("ArtTintDark=" + ArtTintDark);
            l.Add("ArtTintLight=" + ArtTintLight);
            l.Add("ArtTintMix=" + ArtTintMix.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarsCount=" + BarsCount);
            l.Add("BarsAttack=" + BarsAttack.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarsRelease=" + BarsRelease.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarsThickness=" + BarsThickness.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarsStyle=" + BarsStyle);
            l.Add("BarsPeak=" + (BarsPeak ? "True" : "False"));
            l.Add("BarsLength=" + BarsLength.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarsMaxHeight=" + BarsMaxHeight.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarsMinHeight=" + BarsMinHeight.ToString("0.###", CultureInfo.InvariantCulture));
            l.Add("BarsColor=" + BarsColor);
            l.Add("ArtistMaxChars=" + ArtistMaxChars);
            return l;
        }

        public LookPreset CaptureLook(string name)
        {
            var p = new LookPreset();
            p.Name = name;
            p.Data = string.Join(";", LookPairs().ToArray());
            return p;
        }

        /// <summary>The matrix as config lines. Shared by Save and the motion presets.</summary>
        public List<string> ReactorPairs()
        {
            var l = new List<string>();
            l.Add("ReactorCount=" + Reactors.Count.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < Reactors.Count; i++)
            {
                Reactor r = Reactors[i];
                l.Add("Reactor" + i + ".Source=" + r.Source);
                l.Add("Reactor" + i + ".StartFreq=" + r.StartFreq.ToString("0.#", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".EndFreq=" + r.EndFreq.ToString("0.#", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Target=" + r.Target);
                l.Add("Reactor" + i + ".Mode=" + r.Mode);
                l.Add("Reactor" + i + ".Base=" + r.Base.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Angle=" + r.Angle.ToString("0.##", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".OriginX=" + r.OriginX.ToString("0.###", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".OriginY=" + r.OriginY.ToString("0.###", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Amount=" + r.Amount.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Attack=" + r.Attack.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Release=" + r.Release.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Freq=" + r.Freq.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Zeta=" + r.Zeta.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Threshold=" + r.Threshold.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Gain=" + r.Gain.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Curve=" + r.Curve.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Smoothing=" + r.Smoothing.ToString("0.####", CultureInfo.InvariantCulture));
                l.Add("Reactor" + i + ".Invert=" + (r.Invert ? "True" : "False"));
                l.Add("Reactor" + i + ".On=" + (r.On ? "True" : "False"));
                l.Add("Reactor" + i + ".Beat=" + (r.Beat ? "True" : "False"));
                if (!string.IsNullOrEmpty(r.Targets)) l.Add("Reactor" + i + ".Targets=" + r.Targets);
            }
            return l;
        }

        public MotionPreset CaptureMotion(string name)
        {
            var p = new MotionPreset();
            p.Name = name;
            p.Data = string.Join(";", ReactorPairs().ToArray());
            return p;
        }

        public void ApplyMotionPreset(MotionPreset pres)
        {
            if (pres == null || pres.Data == null) return;
            Reactors.Clear();
            _reactorConfigured = true;
            _reactorDeclared = -1;
            foreach (string pair in pres.Data.Split(';'))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                string k = pair.Substring(0, eq).Trim();
                string v = pair.Substring(eq + 1).Trim();
                // The master switch is not part of a motion preset (owner 2026-12-02).
                // Old presets still contain it; ignore instead of applying.
                if (k.StartsWith("Motion", StringComparison.OrdinalIgnoreCase)) continue;
                ApplyReactorKey(k, v);
            }
            ClampReactors();
        }

        public void ApplyLookPreset(LookPreset pres)
        {
            if (pres == null || pres.Data == null) return;
            // Start from the documented defaults so a preset saved before a new appearance key
            // existed still describes the whole look. Without this, applying an old preset left
            // whatever font/gradient/bar-style happened to be selected, so presets were not
            // reproducible across versions. Position and the motion matrix are not touched by
            // ResetLookDefaults.
            ResetLookOff();
            foreach (string pair in pres.Data.Split(';'))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                string k = pair.Substring(0, eq).Trim();
                // Presets saved by the brief period when the matrix lived under 外观 still carry
                // Reactor keys. Applying a look must not reshuffle the 律动 page, so skip them;
                // the motion presets have their own store now.
                if (k.StartsWith("Reactor", StringComparison.OrdinalIgnoreCase)) continue;
                // The master switch belongs to 律动 too; an old look preset must never flip it.
                if (k.StartsWith("Motion", StringComparison.OrdinalIgnoreCase)) continue;
                // Timing calibration is not an appearance property; presets must not reset it.
                if (string.Equals(k, "LyricOffset", StringComparison.OrdinalIgnoreCase)) continue;
                // Same reason: the frame budget is a machine setting, not part of a look.
                if (string.Equals(k, "FrameCap", StringComparison.OrdinalIgnoreCase)) continue;
                ApplyKey(k, pair.Substring(eq + 1).Trim());
            }
            ClampAll();
        }
    }
}
