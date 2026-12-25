// Config.Keys.cs - part of the partial Config class; see Config.cs for the data fields.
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
        /// <summary>Darkens "#RRGGBB" by k; returns the input untouched when it is not a plain hex colour.</summary>
        static string Dim(string hex, double k)
        {
            if (string.IsNullOrEmpty(hex) || hex.Length != 7 || hex[0] != '#') return hex;
            int r, g, b;
            if (!int.TryParse(hex.Substring(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)) return hex;
            if (!int.TryParse(hex.Substring(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)) return hex;
            if (!int.TryParse(hex.Substring(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b)) return hex;
            return "#" + ((int)(r * k)).ToString("X2") + ((int)(g * k)).ToString("X2") + ((int)(b * k)).ToString("X2");
        }

        /// <summary>Compatibility wrapper for callers that do not care whether the key was known.</summary>
        void ApplyKey(string k, string v) { ApplyKeyCore(k, v); }

        /// <summary>
        /// Applies one config line. Returns false when this build does not read that key at
        /// all, which is what the startup self-check reports: a key Save() keeps writing but
        /// nobody parses silently snaps back to its default on the next save.
        /// </summary>
        bool ApplyKeyCore(string k, string v)
        {
                    if (k != null && k.StartsWith("Reactor", StringComparison.OrdinalIgnoreCase))
                    {
                        ApplyReactorKey(k, v);
                        return true;
                    }
                    if (k != null && k.StartsWith("SongName.", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!string.IsNullOrEmpty(v)) SongNames[k.Substring("SongName.".Length)] = v;
                        return true;
                    }
                    if (k != null && k.StartsWith("SongOffset.", StringComparison.OrdinalIgnoreCase))
                    {
                        double sd;
                        if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out sd) && Math.Abs(sd) > 0.001)
                            SongOffsets[k.Substring("SongOffset.".Length)] = sd;
                        return true;
                    }
                    if (k != null && k.StartsWith("PlayerPath.", StringComparison.OrdinalIgnoreCase))
                    {
                        Players.LearnPath(k.Substring("PlayerPath.".Length), v);
                        return true;
                    }
                    double d;
                    bool b;
                    int n;
                    switch (k)
                    {
                        case "Left": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) Left = d; break;
                        case "Top": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) Top = d; break;
                        case "Scale": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) Scale = d; break;
                        case "Opacity": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) Opacity = d; break;
                        case "LyricOffset": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) LyricOffset = d; break;
                        case "SongOffsetOn": SongOffsetOn = !(string.Equals(v, "False", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "0", StringComparison.Ordinal)); break;
                        // Only two states exist; anything else (missing, garbage) means 60.
                        case "FrameCap": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n < 45) FrameCap = 30; else FrameCap = 60; break;
                        case "ClickThrough":
                            if (bool.TryParse(v, out b)) { ClickThrough = b; if (b && ClickThroughMode == "off") ClickThroughMode = "full"; }
                            break;
                        case "NetEaseWindowMode":
                            if (bool.TryParse(v, out b)) NetEaseWindowMode = b;
                            SmtcService.WindowMode = NetEaseWindowMode;
                            break;
                        case "TtmlLyrics":
                            if (bool.TryParse(v, out b)) TtmlLyrics = b;
                            TtmlSource.Enabled = TtmlLyrics;
                            break;
                        case "KugouIni":
                            // Removed 2026-12-11: KuGou's ini is no longer read for its
                            // position. Old configs keep the key; it is ignored.
                            break;

                        case "AudioProbe":
                            if (bool.TryParse(v, out b)) AudioProbe = b;
                            break;
                        case "AudioGate":
                            if (bool.TryParse(v, out b)) AudioGate = b;
                            break;
                        case "FirstRunShown":
                            if (bool.TryParse(v, out b)) FirstRunShown = b;
                            break;
                        case "MissPurge":
                            MissPurge = v ?? "";
                            break;
                        case "CdpProgress":
                            if (bool.TryParse(v, out b)) CdpProgress = b;
                            CdpProgress_Apply();
                            break;
                        case "CdpPort":
                            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) CdpPort = n;
                            CdpProgress_Apply();
                            break;
                        case "HideFullscreen":
                            if (bool.TryParse(v, out b)) HideFullscreen = b;
                            break;
                        case "HidePaused":
                            if (bool.TryParse(v, out b)) HidePaused = b;
                            break;
                        case "ClickThroughMode":
                            if (v == "off" || v == "full" || v == "transport") ClickThroughMode = v;
                            break;
                        case "WheelAction":
                            if (v == "scale" || v == "volume" || v == "off") WheelAction = v;
                            break;
                        // legacy: "Locked=..." only disabled dragging; ignore it so old files
                        // do not silently turn the card into a non-interactive overlay.
                        case "Locked": break;
                        case "AutoStart": if (bool.TryParse(v, out b)) AutoStart = b; break;
                        case "AutoCheckUpdate": if (bool.TryParse(v, out b)) AutoCheckUpdate = b; break;
                        case "SkippedVersion": SkippedVersion = v; break;
                        case "AutoCleanCache": if (bool.TryParse(v, out b)) AutoCleanCache = b; break;
                        case "CacheCleanDays": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) CacheCleanDays = n; break;
                        case "CacheMaxMb":
                            // 0 = no cap; anything else is clamped to a sane 10..500 MB so a typo
                            // cannot wipe the cache on every start.
                            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                                CacheMaxMb = n <= 0 ? 0 : Math.Max(10, Math.Min(500, n));
                            break;
                        case "LastCacheClean": LastCacheClean = v; break;
                        case "ListenAll": if (bool.TryParse(v, out b)) ListenAll = b; break;
                        case "BoundPlayers":
                            BoundConfigured = true;
                            BoundPlayers.Clear();
                            if (!string.IsNullOrEmpty(v))
                            {
                                string[] parts = v.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                                for (int i = 0; i < parts.Length; i++)
                                {
                                    string one = parts[i].Trim();
                                    // A plain key is only meaningful while that player is still in
                                    // the built-in table. Dropping stale ones here is what keeps a
                                    // removed player (AIMP, foobar2000 ...) from lingering as a
                                    // ghost "custom" row after an upgrade. aumid:/exe: entries are
                                    // the user's own and always survive.
                                    if (one.Length == 0) continue;
                                    if (one.StartsWith(Players.AumidPrefix, StringComparison.Ordinal) ||
                                        one.StartsWith(Players.ExePrefix, StringComparison.Ordinal))
                                    {
                                        BoundPlayers.Add(one);
                                        continue;
                                    }
                                    if (Players.ByKey(one) != null) BoundPlayers.Add(one);
                                    else { Pruned = true; LyricsService.Log("config: dropped retired player binding " + one); }
                                }
                            }
                            break;
                        case "ClearBg": if (bool.TryParse(v, out b)) ClearBg = b; break;
                        case "StudioTheme": StudioTheme = StudioPalette.Normalize(v); break;
                        case "ThemeFromCover": if (bool.TryParse(v, out b)) ThemeFromCover = b; break;
                        case "BgMargin":
                            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                                BgMargin = Math.Max(0.0, Math.Min(40.0, d));
                            break;
                        case "BgBorder": if (bool.TryParse(v, out b)) BgBorder = b; break;
                        case "BgBorderStyle":
                            {
                                string bs = (v ?? "").Trim().ToLowerInvariant();
                                BgBorderStyle = (bs == "dashed" || bs == "gradient" || bs == "glow") ? bs : "solid";
                            }
                            break;
                        case "BgBorderColor": BgBorderColor = v; break;
                        case "BgBorderColor2": BgBorderColor2 = v; break;
                        case "BgFrostBlur":
                            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                                BgFrostBlur = Math.Max(0.0, Math.Min(40.0, d));
                            break;
                        case "BgFrostMix":
                            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                                BgFrostMix = Math.Max(0.0, Math.Min(1.0, d));
                            break;
                        case "BgBorderWidth":
                            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                                BgBorderWidth = Math.Max(1.0, Math.Min(4.0, d));
                            break;
                        case "BgOpacity":
                            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                                BgOpacity = Math.Max(0.0, Math.Min(1.0, d));
                            break;
                        case "BgSource":
                            BgSource = (v == "solid" || v == "gradient" || v == "frost") ? v : "art";
                            break;
                        case "BgColor": BgColor = v ?? ""; break;
                        case "BgGradColor": BgGradColor = v ?? ""; break;
                        case "BgGradAngle":
                            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                                BgGradAngle = Math.Max(0, Math.Min(360, d));
                            break;
                        case "BgFollow":
                            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                                BgFollow = Math.Max(0.0, Math.Min(1.0, d));
                            break;
                        case "BgRadius":
                            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                                BgRadius = Math.Max(0.0, Math.Min(40.0, d));
                            break;
                        case "ArtSat": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtSat = d; break;
                        case "BassReact": BassReact = (v == "True" || v == "true" || v == "1"); break;
                        case "MotionEnabled": MotionEnabled = (v == "True" || v == "true" || v == "1"); break;
                        case "PresetSeedRev":
                            {
                                int rev;
                                if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out rev)) PresetSeedRevision = rev;
                            }
                            break;
                        case "BassGain": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BassGain = d; break;
                        case "BassAttack": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BassAttack = d; break;
                        case "BassRelease": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BassRelease = d; break;
                        case "BassFreq": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BassFreq = d; break;
                        case "BassZeta": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BassZeta = d; break;
                        case "BassOffset": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BassOffset = d; break;
                        case "BassScale": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BassScale = d; break;
                        case "BassPreset": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) BassPreset = n; break;
                        case "ArtBlur": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtBlur = d; break;
                        case "ArtBlackAlpha": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtBlackAlpha = d; break;
                        case "ArtHiCut": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtHiCut = d; break;
                        case "ArtSpin": if (bool.TryParse(v, out b)) ArtSpin = b; break;
                        case "ArtShape":
                            ArtShape = string.Equals(v, "square", StringComparison.OrdinalIgnoreCase) ? "square" : "circle";
                            break;
                        case "ArtShadow": if (bool.TryParse(v, out b)) ArtShadow = b; break;
                        case "TextShadow": if (bool.TryParse(v, out b)) TextShadow = b; break;
                        case "ControlsColor": ControlsColor = v; break;
                        case "Lang":
                            {
                                string lv = (v ?? "").Trim().ToLowerInvariant();
                                if (lv == "zh" || lv == "cn" || lv == "1") Lang = 1;
                                else if (lv == "en" || lv == "2") Lang = 2;
                                else Lang = 0;
                            }
                            break;
                        case "TitleScale": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) TitleScale = d; break;
                        case "TitleWeight": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) TitleWeight = n; break;
                        case "ArtistWeight": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) ArtistWeight = n; break;
                        case "LyricWeight": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) LyricWeight = n; break;
                        case "TitleFont": TitleFont = v ?? ""; break;
                        case "ArtistFont": ArtistFont = v ?? ""; break;
                        case "LyricFont": LyricFont = v ?? ""; break;
                        case "TitleGradient": if (bool.TryParse(v, out b)) TitleGradient = b; break;
                        case "ArtistGradient": if (bool.TryParse(v, out b)) ArtistGradient = b; break;
                        case "LyricGradient": if (bool.TryParse(v, out b)) LyricGradient = b; break;
                        case "TitleGradientColor": TitleGradientColor = v ?? ""; break;
                        case "ArtistGradientColor": ArtistGradientColor = v ?? ""; break;
                        case "LyricGradientColor": LyricGradientColor = v ?? ""; break;
                        case "TitleGradientAngle": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) TitleGradientAngle = d; break;
                        case "ArtistGradientAngle": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtistGradientAngle = d; break;
                        case "LyricGradientAngle": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) LyricGradientAngle = d; break;
                        case "ArtistScale": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtistScale = d; break;
                        case "LyricScale": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) LyricScale = d; break;
                        case "LyricScroll": LyricScroll = v == "True" || v == "true" || v == "1"; break;
                        case "LyricOutline": LyricOutline = v == "True" || v == "true" || v == "1"; break;
                        case "AnimSongChange": if (bool.TryParse(v, out b)) AnimSongChange = b; break;
                        case "AnimTitleSlide": if (bool.TryParse(v, out b)) AnimTitleSlide = b; break;
                        case "AnimCoverFade": if (bool.TryParse(v, out b)) AnimCoverFade = b; break;
                        case "AnimLyricFade": if (bool.TryParse(v, out b)) AnimLyricFade = b; break;
                        case "LyricMulti": LyricMulti = v == "True" || v == "true" || v == "1"; break;
                        case "LyricRows": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) LyricRows = n; break;
                        case "LyricActiveRow": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) LyricActiveRow = n; break;
                        case "LyricInactiveColor": LyricInactiveColor = v; break;
                        case "LyricInactiveOpacity": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) LyricInactiveOpacity = d; break;
                        case "LyricActiveScale": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) LyricActiveScale = d; break;
                        case "LyricLineGap": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) LyricLineGap = d; break;
                        case "LyricExtra": LyricExtra = v == "True" || v == "true" || v == "1"; LyricsService.ExtraWanted = LyricExtra || LyricSingleExtra; break;
                        case "LyricSingleExtra": LyricSingleExtra = v == "True" || v == "true" || v == "1"; LyricsService.ExtraWanted = LyricExtra || LyricSingleExtra; break;
                        case "LyricSingleOpacity": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) LyricSingleOpacity = d; break;
                        case "LyricSingleScale": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) LyricSingleScale = d; break;
                        case "LyricSingleGap": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) LyricSingleGap = d; break;
                        case "LyricExtraScroll": LyricExtraScroll = v == "True" || v == "true" || v == "1"; break;
                        case "LyricExtraPlaceholderOriginal":
                            LyricExtraPlaceholderOriginal = v == "True" || v == "true" || v == "1";
                            LyricsService.PlaceholderWanted = LyricExtraPlaceholderOriginal;
                            break;
                        case "LyricExtraSameText":
                            LyricExtraSameText = v == "True" || v == "true" || v == "1";
                            LyricsService.SameTextWanted = LyricExtraSameText;
                            break;
                        case "LyricExtraOrder": LyricExtraOrder = LyricExtraUtil.NormalizeOrder(v); break;
                        case "LyricExtraLang": LyricExtraLang = v ?? ""; break;
                        case "TitleColor": TitleColor = v; break;
                        case "ArtistColor": ArtistColor = v; break;
                        case "LyricColor": LyricColor = v; break;
                        case "BarsCount": { int bn; if (int.TryParse(v, out bn)) BarsCount = bn; } break;
                        case "BarsAttack": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BarsAttack = d; break;
                        case "BarsRelease": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BarsRelease = d; break;
                        case "BarsStyle": BarsStyle = NormalizeBarsStyle(v); break;
                        case "BarsPeak": BarsPeak = v == "True" || v == "true" || v == "1"; break;
                        case "BarsThickness": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BarsThickness = d; break;
                        case "BarsLength": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BarsLength = d; break;
                        case "BarsMaxHeight": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BarsMaxHeight = d; break;
                        case "BarsMinHeight": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BarsMinHeight = d; break;
                        case "BarsColor": BarsColor = v; break;
                        case "AdaptTitle": if (bool.TryParse(v, out b)) AdaptTitle = b; break;
                        case "AdaptArtist": if (bool.TryParse(v, out b)) AdaptArtist = b; break;
                        case "AdaptLyric": if (bool.TryParse(v, out b)) AdaptLyric = b; break;
                        case "AdaptBar": if (bool.TryParse(v, out b)) AdaptBar = b; break;
                        case "AdaptBtn": if (bool.TryParse(v, out b)) AdaptBtn = b; break;
                        case "AdaptBars":
                            if (bool.TryParse(v, out b)) AdaptBars = b;
                            if (string.IsNullOrEmpty(BarsAdaptMode)) BarsAdaptMode = b ? "backdrop" : "off";
                            break;
                        case "BarsAdaptMode":
                            BarsAdaptMode = v;
                            if (BarsAdaptMode != "backdrop" && BarsAdaptMode != "cover") BarsAdaptMode = "off";
                            AdaptBars = BarsAdaptMode != "off";
                            break;
                        case "TitleLight": TitleLight = v; break;
                        case "TitleDark": TitleDark = v; break;
                        case "ArtistLight": ArtistLight = v; break;
                        case "ArtistDark": ArtistDark = v; break;
                        case "LyricLight": LyricLight = v; break;
                        case "LyricDark": LyricDark = v; break;
                        case "BarFillLight": BarFillLight = v; break;
                        case "BarFillDark": BarFillDark = v; break;
                        case "BarTrackLight": BarTrackLight = v; break;
                        case "BarTrackDark": BarTrackDark = v; break;
                        case "ControlsLight": ControlsLight = v; break;
                        case "ControlsDark": ControlsDark = v; break;
                        case "BarsLight": BarsLight = v; break;
                        case "BarsDark": BarsDark = v; break;
                case "BarThickness": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BarThickness = d; break;
                case "BarsGradient": if (bool.TryParse(v, out b)) BarsGradient = b; break;
                case "BarsColor2": BarsColor2 = v; break;
                case "ProgressBarStyle": ProgressBarStyle = ProgressBar.Normalize(v); break;
                case "ProgressBarRadius": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ProgressBarRadius = d; break;
                        case "BarScale": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) BarScale = d; break;
                        case "BarColor": BarColor = v; break;
                        case "BarFillColor": BarFillColor = v; break;
                        case "ArtSize": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtSize = d; break;
                        case "ArtBrightness": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtBrightness = d; break;
                        case "ArtContrast": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtContrast = d; break;
                        case "ArtWarmth": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtWarmth = d; break;
                        case "ArtHue": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtHue = d; break;
                        case "ArtVignette": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtVignette = d; break;
                        case "RadialOn": if (bool.TryParse(v, out b)) RadialOn = b; break;
                    case "HideCover": if (bool.TryParse(v, out b)) HideCover = b; break;
                    case "RecentColors": RecentColors = v ?? ""; break;
                        case "RadialFollowSpin": if (bool.TryParse(v, out b)) RadialFollowSpin = b; break;
                        case "RadialInside": if (bool.TryParse(v, out b)) RadialInside = b; break;
                        case "RadialLength": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) RadialLength = d; break;
                        case "RadialThickness": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) RadialThickness = d; break;
                        case "RadialGap": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) RadialGap = d; break;
                        case "RadialGain": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) RadialGain = d; break;
                        case "RadialMinLength": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) RadialMinLength = d; break;
                        case "RadialBandsMode": RadialBandsMode = v; break;
                        case "RadialEdgeStyle": RadialEdgeStyle = v; break;
                        case "RadialDualSymmetry": RadialDualSymmetry = v; break;
                        case "RadialReverse": if (bool.TryParse(v, out b)) RadialReverse = b; break;
                        case "RadialColor": RadialColor = v; break;
                        case "RadialAdaptMode": RadialAdaptMode = v; break;
                        case "RadialLight": RadialLight = v; break;
                        case "RadialDark": RadialDark = v; break;
                        case "ArtTint": if (bool.TryParse(v, out b)) ArtTint = b; break;
                        case "ArtTintDark": ArtTintDark = v; break;
                        case "ArtTintLight": ArtTintLight = v; break;
                        case "ArtTintMix": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) ArtTintMix = d; break;
                        case "ArtistMaxChars": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) ArtistMaxChars = n; break;

                        default: return false;
                    }
            return true;
        }

        /// <summary>Only the three known bar styles get through; anything else falls back to line.</summary>
        internal static string NormalizeBarsStyle(string v)
        {
            if (string.IsNullOrEmpty(v)) return "line";
            string s = v.Trim().ToLowerInvariant();
            if (s == "dot" || s == "mirror") return s;
            return "line";
        }

        public static double Clamp(double v, double lo, double hi)
        {
            if (v < lo) return lo;
            if (v > hi) return hi;
            return v;
        }
    }
}
