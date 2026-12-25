// Config.Persistence.cs - part of the partial Config class; see Config.cs for the data fields.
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
        // Portable first: keep config + lyric cache next to the exe.
        static string EnsurePortable()
        {
            try
            {
                string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
                if (string.IsNullOrEmpty(exe)) return null;
                string root = Path.GetDirectoryName(exe);
                if (string.IsNullOrEmpty(root)) return null;
                string d = Path.Combine(root, "data");
                if (!Directory.Exists(d)) Directory.CreateDirectory(d);
                string probe = Path.Combine(d, ".write-test");
                File.WriteAllText(probe, "1");
                File.Delete(probe);
                return d;
            }
            catch { return null; }
        }

        static string Ensure(Environment.SpecialFolder kind)
        {
            try
            {
                string root = Environment.GetFolderPath(kind);
                if (string.IsNullOrEmpty(root)) return null;
                string d = Path.Combine(root, "AppleMusicCard");
                if (!Directory.Exists(d)) Directory.CreateDirectory(d);
                return d;
            }
            catch { return null; }
        }

        static string[] ReadConfigLines()
        {
            bool usedBackup;
            string[] lines = ConfigStore.ReadConfig(ConfigPath, out usedBackup);
            if (usedBackup)
            {
                _loadedFromBak = true;
                LyricsService.Log("config damaged, restored from config.ini.bak");
            }
            return lines;
        }

        public static Config Load()
        {
            var c = new Config();
            try
            {
                if (!File.Exists(ConfigPath) && !File.Exists(ConfigPath + ".bak"))
                {
                    c.SeedBuiltInPresets();
                    PresetSeed.Apply(c);
                    c.FinishReactors();
                    c.ClampAll();
                    c.Save();          // write the seeds out, so the presets exist before the first edit
                    c.SelfCheck();     // same drift check as the normal path, but on the seed defaults
                    return c;
                }
                foreach (string raw in ReadConfigLines())
                {
                    string k, v;
                    if (!ConfigStore.TryParse(raw, out k, out v)) continue;
                    if (k.StartsWith("MotionPreset", StringComparison.Ordinal))
                    {
                        if (!string.Equals(k, "MotionPresetCount", StringComparison.Ordinal))
                        {
                            int bar = v.IndexOf('|');
                            var mp = new MotionPreset();
                            if (bar > 0) { mp.Name = v.Substring(0, bar).Trim(); mp.Data = v.Substring(bar + 1); }
                            else { mp.Name = v.Trim(); }
                            if (mp.Name.Length > 0) c.MotionPresets.Add(mp);
                        }
                        continue;
                    }
                    if (k == "PresetSeedRev")
                    {
                        c.ApplyKey(k, v);
                        continue;
                    }
                    if (k.StartsWith("Preset"))
                    {
                        int bar = v.IndexOf('|');
                        var p = new LookPreset();
                        if (bar > 0) { p.Name = v.Substring(0, bar).Trim(); p.Data = v.Substring(bar + 1); }
                        else { p.Name = v.Trim(); }
                        if (p.Name.Length > 0) c.Presets.Add(p);
                        continue;
                    }
                    c.ApplyKey(k, v);
                    continue;
                }
            }
            catch { }
            bool presetSeeded = PresetSeed.Apply(c);
            bool hadReactors = c._reactorConfigured;
            c.FinishReactors();
            c.ClampAll();
            c.PinFollowedColours();
            // We booted on the backup because the main file was cut short. Write the recovered
            // settings back out now, otherwise the damaged file stays behind and every launch
            // pays the fallback again.
            if (_loadedFromBak)
            {
                _loadedFromBak = false;
                c.Save();
            }
            TtmlSource.Enabled = c.TtmlLyrics || c.LyricScroll;
            LyricsService.ExtraWanted = c.LyricExtra || c.LyricSingleExtra;
            LyricsService.PlaceholderWanted = c.LyricExtraPlaceholderOriginal;
            LyricsService.SameTextWanted = c.LyricExtraSameText;
            c.CdpProgress_Apply();
            // 0.4.8: builds before c1325dd cached "no lyrics" even when the fetch died on the
            // wire. Those markers survive the upgrade and keep locking songs for six hours,
            // so clear them once per build stamp.
            if (c.MissPurge != "0.4.8")
            {
                c.MissPurge = "0.4.8";
                int purged = LyricsService.PurgeMisses();
                if (purged > 0) LyricsService.Log("purged " + purged + " stale no-lyrics markers");
                c.Save();
            }
            // Persist the one-time migration so the next launch reads Reactor keys instead of
            // re-deriving the same two rows from the legacy Bass* values.
            if (!hadReactors) c.Save();
            if (presetSeeded) c.Save();
            // Runs on every start: one dump fed back through the reader, one log line. It
            // catches the "Save() writes a key ApplyKey() does not read" class of drift.
            c.SelfCheck();
            return c;
        }

        /// <summary>
        /// Coalesce a burst of edits into one write. The appearance page calls Save() from every
        /// slider/stepper callback, so dragging one slider used to rewrite the whole file dozens
        /// of times a second. Call <see cref="FlushSave"/> before exiting.
        /// </summary>
        public void SaveDebounced()
        {
            if (SuppressAutoSave) return;
            lock (_saveLock)
            {
                if (_saveTimer != null) _saveTimer.Dispose();
                _saveTimer = new Timer(delegate
                {
                    lock (_saveLock)
                    {
                        if (_saveTimer != null) { _saveTimer.Dispose(); _saveTimer = null; }
                    }
                    Save();
                }, null, 400, Timeout.Infinite);
            }
        }

        /// <summary>Drop a pending debounced save and write now (app exit, uninstall).</summary>
        public void FlushSave()
        {
            Timer pending = null;
            lock (_saveLock)
            {
                if (_saveTimer != null) { pending = _saveTimer; _saveTimer = null; }
            }
            if (pending != null)
            {
                try { pending.Dispose(); } catch { }
            }
            Save();
        }

        /// <summary>
        /// The exact text <see cref="Save"/> would write. Kept separate so the self-check can
        /// round-trip a config through the reader without touching the disk.
        /// </summary>
        public string Dump()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Apple Music 桌面卡片配置");
            // Unset means "let the placement code decide"; writing "NaN" here only invites
            // confusion (and any strict parser downstream would choke on it).
            if (!double.IsNaN(Left)) sb.AppendLine("Left=" + Left.ToString("0.##", CultureInfo.InvariantCulture));
            if (!double.IsNaN(Top)) sb.AppendLine("Top=" + Top.ToString("0.##", CultureInfo.InvariantCulture));
            sb.AppendLine("Scale=" + Scale.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("Opacity=" + Opacity.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("LyricOffset=" + LyricOffset.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("SongOffsetOn=" + (SongOffsetOn ? "True" : "False"));
            foreach (KeyValuePair<string, double> kv in SongOffsets)
                if (Math.Abs(kv.Value) > 0.001)
                    sb.AppendLine("SongOffset." + kv.Key + "=" + kv.Value.ToString("0.##", CultureInfo.InvariantCulture));
            foreach (KeyValuePair<string, string> kv in SongNames)
                if (!string.IsNullOrEmpty(kv.Value))
                    sb.AppendLine("SongName." + kv.Key + "=" + kv.Value);
            sb.AppendLine("FrameCap=" + FrameCap);
            sb.AppendLine("ClickThrough=" + ClickThrough);
            sb.AppendLine("ClickThroughMode=" + ClickThroughMode);
            sb.AppendLine("HideFullscreen=" + HideFullscreen);
            sb.AppendLine("HidePaused=" + HidePaused);
            sb.AppendLine("NetEaseWindowMode=" + NetEaseWindowMode);
            sb.AppendLine("TtmlLyrics=" + TtmlLyrics);
            sb.AppendLine("AudioProbe=" + AudioProbe);
            sb.AppendLine("AudioGate=" + AudioGate);
            sb.AppendLine("FirstRunShown=" + FirstRunShown);
            sb.AppendLine("MissPurge=" + MissPurge);
            foreach (var kv in Players.LearnedPairs())
                sb.AppendLine("PlayerPath." + kv.Key + "=" + kv.Value);
            sb.AppendLine("CdpProgress=" + CdpProgress);
            sb.AppendLine("CdpPort=" + CdpPort.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("WheelAction=" + WheelAction);
            sb.AppendLine("AutoStart=" + AutoStart);
            sb.AppendLine("AutoCheckUpdate=" + AutoCheckUpdate);
            sb.AppendLine("SkippedVersion=" + SkippedVersion);
            sb.AppendLine("AutoCleanCache=" + AutoCleanCache);
            sb.AppendLine("CacheCleanDays=" + CacheCleanDays);
            sb.AppendLine("CacheMaxMb=" + CacheMaxMb);
            sb.AppendLine("LastCacheClean=" + LastCacheClean);
            sb.AppendLine("ListenAll=" + ListenAll);
            sb.AppendLine("ClearBg=" + ClearBg);
            sb.AppendLine("StudioTheme=" + StudioPalette.Normalize(StudioTheme));
            sb.AppendLine("ThemeFromCover=" + ThemeFromCover);
            sb.AppendLine("BgMargin=" + BgMargin.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("BgBorder=" + BgBorder);
            sb.AppendLine("BgBorderWidth=" + BgBorderWidth.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("BgBorderStyle=" + (BgBorderStyle ?? "solid"));
            sb.AppendLine("BgBorderColor=" + (BgBorderColor ?? ""));
            sb.AppendLine("BgBorderColor2=" + (BgBorderColor2 ?? ""));
            sb.AppendLine("BgFrostBlur=" + BgFrostBlur.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("BgFrostMix=" + BgFrostMix.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("BgOpacity=" + BgOpacity.ToString("0.####", CultureInfo.InvariantCulture));
            sb.AppendLine("BgSource=" + BgSource);
            sb.AppendLine("BgColor=" + BgColor);
            sb.AppendLine("BgGradColor=" + BgGradColor);
            sb.AppendLine("BgGradAngle=" + BgGradAngle.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("BgFollow=" + BgFollow.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("BgRadius=" + BgRadius.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("ArtSat=" + ArtSat.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("BassReact=" + (BassReact ? "True" : "False"));
            sb.AppendLine("BassGain=" + BassGain.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("BassAttack=" + BassAttack.ToString("0.####", CultureInfo.InvariantCulture));
            sb.AppendLine("BassRelease=" + BassRelease.ToString("0.####", CultureInfo.InvariantCulture));
            sb.AppendLine("BassFreq=" + BassFreq.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("BassZeta=" + BassZeta.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("BassOffset=" + BassOffset.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("BassScale=" + BassScale.ToString("0.####", CultureInfo.InvariantCulture));
            sb.AppendLine("BassPreset=" + BassPreset.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("MotionEnabled=" + (MotionEnabled ? "True" : "False"));
            foreach (string line in ReactorPairs()) sb.AppendLine(line);
            sb.AppendLine("MotionPresetCount=" + MotionPresets.Count.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < MotionPresets.Count; i++)
            {
                MotionPreset mp = MotionPresets[i];
                sb.AppendLine("MotionPreset" + i + "=" + mp.Name + "|" + mp.Data);
            }
            sb.AppendLine("ArtBlur=" + ArtBlur.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("ArtBlackAlpha=" + ArtBlackAlpha.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("ArtHiCut=" + ArtHiCut.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("ArtSpin=" + ArtSpin);
            sb.AppendLine("ArtShape=" + ArtShape);
            sb.AppendLine("ArtShadow=" + ArtShadow);
            sb.AppendLine("TextShadow=" + TextShadow);
            sb.AppendLine("ControlsColor=" + ControlsColor);
            sb.AppendLine("AdaptTitle=" + AdaptTitle);
            sb.AppendLine("AdaptArtist=" + AdaptArtist);
            sb.AppendLine("AdaptLyric=" + AdaptLyric);
            sb.AppendLine("AdaptBar=" + AdaptBar);
            sb.AppendLine("AdaptBtn=" + AdaptBtn);
            sb.AppendLine("AdaptBars=" + AdaptBars);
            sb.AppendLine("BarsAdaptMode=" + BarsAdaptMode);
            sb.AppendLine("TitleLight=" + TitleLight);
            sb.AppendLine("TitleDark=" + TitleDark);
            sb.AppendLine("ArtistLight=" + ArtistLight);
            sb.AppendLine("ArtistDark=" + ArtistDark);
            sb.AppendLine("LyricLight=" + LyricLight);
            sb.AppendLine("LyricDark=" + LyricDark);
            sb.AppendLine("BarFillLight=" + BarFillLight);
            sb.AppendLine("BarFillDark=" + BarFillDark);
            sb.AppendLine("BarTrackLight=" + BarTrackLight);
            sb.AppendLine("BarTrackDark=" + BarTrackDark);
            sb.AppendLine("ControlsLight=" + ControlsLight);
            sb.AppendLine("ControlsDark=" + ControlsDark);
            sb.AppendLine("BarsLight=" + BarsLight);
            sb.AppendLine("BarsDark=" + BarsDark);
            sb.AppendLine("Lang=" + (Lang == 1 ? "zh" : Lang == 2 ? "en" : "auto"));
            // Only persist the key when the user has actually made a choice. Writing an empty
            // list would read back as "configured, nobody bound", permanently killing the card.
            if (BoundConfigured || BoundPlayers.Count > 0)
                sb.AppendLine("BoundPlayers=" + string.Join(",", BoundPlayers.ToArray()));
            sb.AppendLine("TitleScale=" + TitleScale.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("ArtistScale=" + ArtistScale.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("LyricScale=" + LyricScale.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("LyricScroll=" + (LyricScroll ? "True" : "False"));
            sb.AppendLine("LyricOutline=" + (LyricOutline ? "True" : "False"));
            sb.AppendLine("AnimSongChange=" + (AnimSongChange ? "True" : "False"));
            sb.AppendLine("AnimTitleSlide=" + (AnimTitleSlide ? "True" : "False"));
            sb.AppendLine("AnimCoverFade=" + (AnimCoverFade ? "True" : "False"));
            sb.AppendLine("AnimLyricFade=" + (AnimLyricFade ? "True" : "False"));
            sb.AppendLine("LyricMulti=" + (LyricMulti ? "True" : "False"));
            sb.AppendLine("LyricRows=" + LyricRows.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("LyricActiveRow=" + LyricActiveRow.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("LyricInactiveColor=" + LyricInactiveColor);
            sb.AppendLine("LyricInactiveOpacity=" + LyricInactiveOpacity.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("LyricActiveScale=" + LyricActiveScale.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("LyricLineGap=" + LyricLineGap.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("LyricExtra=" + (LyricExtra ? "True" : "False"));
            sb.AppendLine("LyricSingleExtra=" + (LyricSingleExtra ? "True" : "False"));
            sb.AppendLine("LyricSingleOpacity=" + LyricSingleOpacity.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("LyricSingleScale=" + LyricSingleScale.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("LyricSingleGap=" + LyricSingleGap.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("LyricExtraScroll=" + (LyricExtraScroll ? "True" : "False"));
            sb.AppendLine("LyricExtraPlaceholderOriginal=" + (LyricExtraPlaceholderOriginal ? "True" : "False"));
            sb.AppendLine("LyricExtraSameText=" + (LyricExtraSameText ? "True" : "False"));
            sb.AppendLine("LyricExtraOrder=" + LyricExtraOrder);
            sb.AppendLine("LyricExtraLang=" + LyricExtraLang);
            sb.AppendLine("TitleWeight=" + TitleWeight.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("ArtistWeight=" + ArtistWeight.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("LyricWeight=" + LyricWeight.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("TitleFont=" + TitleFont);
            sb.AppendLine("ArtistFont=" + ArtistFont);
            sb.AppendLine("LyricFont=" + LyricFont);
            sb.AppendLine("TitleGradient=" + (TitleGradient ? "True" : "False"));
            sb.AppendLine("ArtistGradient=" + (ArtistGradient ? "True" : "False"));
            sb.AppendLine("LyricGradient=" + (LyricGradient ? "True" : "False"));
            sb.AppendLine("TitleGradientColor=" + TitleGradientColor);
            sb.AppendLine("ArtistGradientColor=" + ArtistGradientColor);
            sb.AppendLine("LyricGradientColor=" + LyricGradientColor);
            sb.AppendLine("TitleGradientAngle=" + TitleGradientAngle.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("ArtistGradientAngle=" + ArtistGradientAngle.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("LyricGradientAngle=" + LyricGradientAngle.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("TitleColor=" + TitleColor);
            sb.AppendLine("ArtistColor=" + ArtistColor);
            sb.AppendLine("LyricColor=" + LyricColor);
            sb.AppendLine("BarThickness=" + BarThickness.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("BarsGradient=" + (BarsGradient ? "True" : "False"));
            sb.AppendLine("BarsColor2=" + (BarsColor2 ?? ""));
            sb.AppendLine("ProgressBarStyle=" + ProgressBar.Normalize(ProgressBarStyle));
            sb.AppendLine("ProgressBarRadius=" + ProgressBarRadius.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("BarsCount=" + BarsCount.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("BarsAttack=" + BarsAttack.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("BarsRelease=" + BarsRelease.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("BarsThickness=" + BarsThickness.ToString("0.##", CultureInfo.InvariantCulture));
            sb.AppendLine("BarsStyle=" + BarsStyle);
            sb.AppendLine("BarsPeak=" + (BarsPeak ? "True" : "False"));
            sb.AppendLine("BarsLength=" + BarsLength.ToString("0.#", CultureInfo.InvariantCulture));
            sb.AppendLine("BarsMaxHeight=" + BarsMaxHeight.ToString("0.#", CultureInfo.InvariantCulture));
            sb.AppendLine("BarsColor=" + (BarsColor ?? ""));
            sb.AppendLine("BarScale=" + BarScale.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("BarColor=" + BarColor);
            sb.AppendLine("BarFillColor=" + BarFillColor);
            sb.AppendLine("ArtSize=" + ArtSize.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("RadialOn=" + RadialOn);
            sb.AppendLine("HideCover=" + HideCover);
            if (!string.IsNullOrEmpty(RecentColors)) sb.AppendLine("RecentColors=" + RecentColors);
            sb.AppendLine("RadialFollowSpin=" + RadialFollowSpin);
            sb.AppendLine("RadialInside=" + RadialInside);
            sb.AppendLine("RadialLength=" + RadialLength.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("RadialThickness=" + RadialThickness.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("RadialGap=" + RadialGap.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("RadialGain=" + RadialGain.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("RadialMinLength=" + RadialMinLength.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("RadialBandsMode=" + RadialBandsMode);
            sb.AppendLine("RadialEdgeStyle=" + RadialEdgeStyle);
            sb.AppendLine("RadialDualSymmetry=" + RadialDualSymmetry);
            sb.AppendLine("RadialReverse=" + (RadialReverse ? "True" : "False"));
            sb.AppendLine("RadialColor=" + (RadialColor ?? ""));
            sb.AppendLine("RadialAdaptMode=" + RadialAdaptMode);
            sb.AppendLine("RadialLight=" + (RadialLight ?? ""));
            sb.AppendLine("RadialDark=" + (RadialDark ?? ""));
            sb.AppendLine("ArtistMaxChars=" + ArtistMaxChars);
            sb.AppendLine("PresetSeedRev=" + PresetSeedRevision.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < Presets.Count; i++)
                sb.AppendLine("Preset" + i + "=" + Presets[i].Name + "|" + Presets[i].Data);
            return sb.ToString();
        }

        public void Save()
        {
            try { ConfigStore.WriteAtomic(ConfigPath, Dump()); }
            catch { }
        }
    }
}
