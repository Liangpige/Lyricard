// Config.Reactors.cs - part of the partial Config class; see Config.cs for the data fields.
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
        void ApplyReactorKey(string k, string v)
        {
            _reactorConfigured = true;
            if (string.Equals(k, "ReactorCount", StringComparison.OrdinalIgnoreCase))
            {
                int n;
                if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                {
                    if (n < 0) n = 0;
                    if (n > 12) n = 12;
                    _reactorDeclared = n;
                }
                return;
            }

            int dot = k.IndexOf('.');
            if (dot <= 7) return;
            int idx;
            if (!int.TryParse(k.Substring(7, dot - 7), NumberStyles.Integer, CultureInfo.InvariantCulture, out idx)) return;
            if (idx < 0 || idx > 11) return;

            Reactor r = ReactorAt(idx);
            string f = k.Substring(dot + 1);
            double d;
            switch (f)
            {
                case "Source":
                {
                    r.Source = ReactorBands.KeyOf((v == null ? "" : v.Trim().ToLowerInvariant()));
                    double lo, hi;
                    if (r.Source == "custom")
                    {
                        // A row that only says custom gets the old mid band as a starting point;
                        // the StartFreq/EndFreq lines that follow override it.
                        if (r.StartFreq < 20.0 || r.EndFreq <= r.StartFreq) { r.StartFreq = 100.0; r.EndFreq = 2000.0; }
                    }
                    else
                    {
                        ReactorBands.Range(r.Source, out lo, out hi);
                        r.StartFreq = lo;
                        r.EndFreq = hi;
                    }
                    break;
                }
                case "StartFreq": if (ParseD(v, out d)) r.StartFreq = d; break;
                case "EndFreq": if (ParseD(v, out d)) r.EndFreq = d; break;
                case "Target":
                {
                    bool legacyX = v.EndsWith("/offsetX", StringComparison.OrdinalIgnoreCase);
                    bool legacyY = v.EndsWith("/offsetY", StringComparison.OrdinalIgnoreCase);
                    string tv = ReactorCatalog.NormalizeId(v);
                    if (ReactorCatalog.Exists(tv))
                    {
                        r.Target = tv;
                        // Reset to the target's neutral base unless an explicit Base key follows.
                        r.Base = ReactorCatalog.Get(tv).Base;
                        r.HasBase = false;
                        // The first matrix stored direction as separate X/Y targets; keep the
                        // axis the user picked as a 0/90 degree angle.
                        if (legacyX || legacyY)
                        {
                            r.Angle = legacyX ? 0.0 : 90.0;
                            r.HasAngle = true;
                        }
                    }
                    break;
                }
                case "Targets":
                {
                    // Extra targets for this row, comma separated. Unknown ids are dropped
                    // so a typo (or a preset from a newer build) cannot wedge the engine.
                    var keep = new List<string>();
                    if (!string.IsNullOrEmpty(v))
                    {
                        string[] parts = v.Split(',');
                        for (int i = 0; i < parts.Length; i++)
                        {
                            string id = ReactorCatalog.NormalizeId(parts[i].Trim());
                            if (id.Length > 0 && ReactorCatalog.Exists(id) && keep.IndexOf(id) < 0) keep.Add(id);
                        }
                    }
                    r.Targets = string.Join(",", keep.ToArray());
                    break;
                }
                case "Mode": r.Mode = string.Equals(v, "scale", StringComparison.OrdinalIgnoreCase) ? "scale" : "add"; break;
                case "Base": if (ParseD(v, out d)) { r.Base = d; r.HasBase = true; } break;
                case "OriginX": if (ParseD(v, out d)) r.OriginX = d; break;
                case "OriginY": if (ParseD(v, out d)) r.OriginY = d; break;
                case "Angle":
                    if (ParseD(v, out d))
                    {
                        d = d % 360.0;
                        if (d < 0.0) d += 360.0;
                        r.Angle = d;
                        r.HasAngle = true;
                    }
                    break;
                case "Amount":
                    if (ParseD(v, out d))
                    {
                        // 0.4.9 configs encoded "fade down" as a negative amount. The editor has a
                        // direction switch now, so fold the sign into Invert and keep Amount >= 0.
                        if (d < 0.0) { d = -d; r.Invert = true; }
                        r.Amount = d;
                    }
                    break;
                case "Attack": if (ParseD(v, out d)) r.Attack = d; break;
                case "Release": if (ParseD(v, out d)) r.Release = d; break;
                case "Freq": if (ParseD(v, out d)) r.Freq = d; break;
                case "Zeta": if (ParseD(v, out d)) r.Zeta = d; break;
                case "Threshold": if (ParseD(v, out d)) r.Threshold = d; break;
                case "Gain": if (ParseD(v, out d)) r.Gain = d; break;
                case "Curve": if (ParseD(v, out d)) r.Curve = d; break;
                case "Smoothing": if (ParseD(v, out d)) r.Smoothing = d; break;
                case "Invert": r.Invert = v == "True" || v == "true" || v == "1"; break;
                case "On": r.On = v == "True" || v == "true" || v == "1"; break;
                case "Beat": r.Beat = v == "True" || v == "true" || v == "1"; break;
                // Min/Max are safety rails now; older configs still parse, the values are ignored.
            }
        }

        static bool ParseD(string v, out double d)
        {
            return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
        }

        /// <summary>
        /// Called once after loading. A config without any Reactor keys is the old single-band
        /// shake: turn it into the two rows that reproduce it (card Y and cover swell), both
        /// sharing the old spring. A config with a ReactorCount is trimmed to that count so a
        /// preset that removed a row does not leave orphan fields behind.
        /// </summary>
        void FinishReactors()
        {
            if (!_reactorConfigured)
            {
                double gain = BassGain > 0.0 ? BassGain : 1.0;
                Reactor slide = Reactor.Create("card/offset");
                slide.Angle = 90.0;
                slide.HasAngle = true;
                slide.Amount = BassOffset * gain;
                slide.Attack = BassAttack;
                slide.Release = BassRelease;
                slide.Freq = BassFreq;
                slide.Zeta = BassZeta;
                slide.On = BassReact;

                Reactor swell = Reactor.Create("cover/scale");
                swell.Amount = BassScale * gain;
                swell.Attack = BassAttack;
                swell.Release = BassRelease;
                swell.Freq = BassFreq;
                swell.Zeta = BassZeta;
                swell.On = BassReact;

                Reactors.Clear();
                Reactors.Add(slide);
                Reactors.Add(swell);
                _reactorConfigured = true;
            }

            if (_reactorDeclared >= 0)
            {
                while (Reactors.Count > _reactorDeclared) Reactors.RemoveAt(Reactors.Count - 1);
                while (Reactors.Count < _reactorDeclared) Reactors.Add(Reactor.Create("cover/offset"));
            }
        }

        void ClampReactors()
        {
            for (int i = 0; i < Reactors.Count; i++)
            {
                Reactor r = Reactors[i];
                r.Target = ReactorCatalog.NormalizeId(r.Target);
                if (!ReactorCatalog.Exists(r.Target)) r.Target = "card/offset";
                ReactorTarget t = ReactorCatalog.Get(r.Target);
                r.Source = ReactorBands.KeyOf(r.Source);
                double bandLo, bandHi;
                if (r.Source == "custom")
                {
                    r.StartFreq = Clamp(r.StartFreq, 20.0, 16000.0);
                    r.EndFreq = Clamp(r.EndFreq, 20.0, 16000.0);
                    if (r.EndFreq < r.StartFreq + 5.0) r.EndFreq = r.StartFreq + 5.0;
                    if (r.EndFreq > 16000.0) { r.EndFreq = 16000.0; r.StartFreq = r.EndFreq - 5.0; }
                }
                else
                {
                    ReactorBands.Range(r.Source, out bandLo, out bandHi);
                    r.StartFreq = bandLo;
                    r.EndFreq = bandHi;
                }
                if (r.Mode != "scale" && r.Mode != "add") r.Mode = "add";
                if (r.Mode == "scale" && !t.Scalable) r.Mode = "add";
                if (!r.HasBase) { r.Base = t.Base; r.HasBase = true; }
                r.Base = Clamp(r.Base, t.BaseMin, t.BaseMax);
                if (t.Property == "offset" && !r.HasAngle) { r.Angle = 90.0; r.HasAngle = true; }
                r.Angle = r.Angle % 360.0;
                if (r.Angle < 0.0) r.Angle += 360.0;
                r.OriginX = Clamp(r.OriginX, 0.0, 1.0);
                r.OriginY = Clamp(r.OriginY, 0.0, 1.0);
                r.Amount = Clamp(r.Amount, 0.0, t.AmountMax);
                r.Attack = Clamp(r.Attack, 0.002, 0.500);
                r.Release = Clamp(r.Release, 0.002, 0.500);
                r.Freq = Clamp(r.Freq, 0.5, 8.0);
                r.Zeta = Clamp(r.Zeta, 0.1, 2.0);
                r.Threshold = Clamp(r.Threshold, 0.0, 1.0);
                r.Gain = Clamp(r.Gain, 0.1, 5.0);
                r.Curve = Clamp(r.Curve, 0.1, 2.0);
                r.Smoothing = Clamp(r.Smoothing, 0.0, 0.95);
            }
        }

        void ClampAll()
        {
            Scale = Clamp(Scale, 0.55, 2.2);
            Opacity = Clamp(Opacity, 0.25, 1.0);
            ArtSat = Clamp(ArtSat, 0.0, 1.0);
            ArtBlur = Clamp(ArtBlur, 0.0, 40.0);
            ArtBlackAlpha = Clamp(ArtBlackAlpha, 0.0, 1.0);
            ArtHiCut = Clamp(ArtHiCut, 0.0, 0.6);
            TitleScale = Clamp(TitleScale, 0.60, 1.60);
            ArtistScale = Clamp(ArtistScale, 0.60, 1.60);
            LyricScale = Clamp(LyricScale, 0.60, 1.60);
            LyricRows = LyricWindow.ClampRows(LyricRows);
            LyricActiveRow = LyricWindow.ClampActive(LyricActiveRow, LyricRows);
            LyricInactiveOpacity = Clamp(LyricInactiveOpacity, 0.1, 1.0);
            LyricActiveScale = Clamp(LyricActiveScale, 1.0, 2.0);
            LyricLineGap = Clamp(LyricLineGap, 0, 24);
            LyricSingleOpacity = Clamp(LyricSingleOpacity, 0.1, 1.0);
            LyricSingleScale = Clamp(LyricSingleScale, 0.5, 1.5);
            LyricSingleGap = Clamp(LyricSingleGap, 0, 24);
            LyricExtraOrder = LyricExtraUtil.NormalizeOrder(LyricExtraOrder);
            if (LyricExtraLang == null) LyricExtraLang = "";
            if (LyricExtraLang.Length > 32) LyricExtraLang = LyricExtraLang.Substring(0, 32);
            LyricsService.ExtraWanted = LyricExtra || LyricSingleExtra;
            LyricsService.PlaceholderWanted = LyricExtraPlaceholderOriginal;
            LyricsService.SameTextWanted = LyricExtraSameText;
            TitleWeight = ClampWeight(TitleWeight);
            ArtistWeight = ClampWeight(ArtistWeight);
            LyricWeight = ClampWeight(LyricWeight);
            if (TitleFont != null && TitleFont.Length > 128) TitleFont = TitleFont.Substring(0, 128);
            if (ArtistFont != null && ArtistFont.Length > 128) ArtistFont = ArtistFont.Substring(0, 128);
            if (LyricFont != null && LyricFont.Length > 128) LyricFont = LyricFont.Substring(0, 128);
            TitleGradientAngle = Clamp(TitleGradientAngle, 0.0, 360.0);
            ArtistGradientAngle = Clamp(ArtistGradientAngle, 0.0, 360.0);
            LyricGradientAngle = Clamp(LyricGradientAngle, 0.0, 360.0);
            BarThickness = Clamp(BarThickness, 2.0, 8.0);
            ProgressBarStyle = ProgressBar.Normalize(ProgressBarStyle);
            ProgressBarRadius = Clamp(ProgressBarRadius, 0.0, 20.0);
            BarScale = Clamp(BarScale, 0.5, 3.0);
            ArtSize = Clamp(ArtSize, 56.0, 160.0);
            RadialLength = Clamp(RadialLength, 0.0, 80.0);
            RadialThickness = Clamp(RadialThickness, 0.5, 6.0);
            RadialGap = Clamp(RadialGap, 0.0, 40.0);
            RadialGain = Clamp(RadialGain, 0.2, 3.0);
            RadialMinLength = Clamp(RadialMinLength, 0.0, 10.0);
            if (RadialBandsMode != "bands64" && RadialBandsMode != "center") RadialBandsMode = "mirror";
            if (RadialEdgeStyle != "bottom" && RadialEdgeStyle != "topbottom" && RadialEdgeStyle != "left"
                && RadialEdgeStyle != "right" && RadialEdgeStyle != "leftright") RadialEdgeStyle = "top";
            if (RadialDualSymmetry != "center") RadialDualSymmetry = "mirror";
            BarsMinHeight = Clamp(BarsMinHeight, 0.0, 10.0);
            if (BarsAdaptMode != "backdrop" && BarsAdaptMode != "cover") BarsAdaptMode = "off";
            AdaptBars = BarsAdaptMode != "off";
            if (RadialAdaptMode != "backdrop" && RadialAdaptMode != "cover") RadialAdaptMode = "off";
            ArtistMaxChars = (int)Clamp(ArtistMaxChars, 4, 40);
            BassGain = Clamp(BassGain, 0.1, 5.0);
            BassAttack = Clamp(BassAttack, 0.002, 0.060);
            BassRelease = Clamp(BassRelease, 0.030, 0.500);
            BassFreq = Clamp(BassFreq, 1.0, 6.0);
            BassZeta = Clamp(BassZeta, 0.2, 1.5);
            BassOffset = Clamp(BassOffset, 1.0, 20.0);
            BassScale = Clamp(BassScale, 0.010, 0.050);
            BassPreset = (int)Clamp(BassPreset, 0, 3);
            ClampReactors();
        }

        /// <summary>Font weight lives on a five step ladder; anything else folds onto it.</summary>
        static int ClampWeight(int w)
        {
            if (w <= 300) return 300;
            if (w >= 700) return 700;
            if (w < 350) return 300;
            if (w < 450) return 400;
            if (w < 550) return 500;
            if (w < 650) return 600;
            return 700;
        }
    }
}
