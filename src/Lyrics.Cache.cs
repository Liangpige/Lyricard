// ---------------------------------------------------------------------------
// Lyrics.cs
//
/// Lyric fetching, parsing and matching: local .lrc first, then QQ / NetEase / lrclib
/// in parallel. Also holds the scoring rules that decide whether a candidate is good
/// enough to show (a wrong lyric is worse than no lyric).
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Amc
{
    public partial class LyricsService
    {

        /// <summary>Delete every cached .lrc and return how many files went away. Used by both
        /// the manual button on the Lyrics page and the scheduled cleanup below.</summary>
        public static int ClearCache()
        {
            int n = LyricCache.Clear();
            if (n > 0) Log("cache cleared " + n + " files");
            return n;
        }

        /// <summary>Scheduled housekeeping: only runs when the user turned it on and the interval
        /// has actually elapsed. Returns true when it deleted something.</summary>
        public static bool AutoCleanIfDue(Config cfg)
        {
            if (cfg == null || !cfg.AutoCleanCache || cfg.CacheCleanDays <= 0) return false;
            DateTime last;
            bool haveLast = DateTime.TryParse(cfg.LastCacheClean, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out last);
            DateTime now = DateTime.Now;
            if (!haveLast)
            {
                // First time we see the option enabled: stamp today instead of wiping the cache the
                // user accumulated so far. The interval starts counting from here.
                cfg.LastCacheClean = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                cfg.Save();
                Log("cache autoclean armed (every " + cfg.CacheCleanDays + "d, starting today)");
                return false;
            }
            if ((now - last).TotalDays < cfg.CacheCleanDays) return false;
            int n = ClearCache();
            cfg.LastCacheClean = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            cfg.Save();
            Log("cache autoclean removed " + n + " files (interval " + cfg.CacheCleanDays + "d)");
            return true;
        }

        /// <summary>Total bytes currently held by the network lyric cache (answers and .miss markers).</summary>
        public static long CacheBytes() { return LyricCache.Bytes(); }

        /// <summary>
        /// Keeps <c>data\lyrics</c> under <see cref="Config.CacheMaxMb"/> by deleting the oldest
        /// files first. Runs at startup and on the hourly sweep. The user's own <c>data\lrc</c> is a
        /// different folder and is never touched here. Returns the number of files removed.
        /// </summary>
        public static int EnforceCacheCap(Config cfg)
        {
            if (cfg == null) return 0;
            int removed = LyricCache.EnforceCap(cfg.CacheMaxMb);
            if (removed > 0) Log("cache cap " + cfg.CacheMaxMb + "MB: removed " + removed + " files");
            return removed;
        }

        /// <summary>
        /// Delete every "no lyrics" marker in the cache and report how many went away.
        /// Markers written by older builds cannot be told apart from real answers, and one
        /// network blip used to buy a song six hours of silence - clearing them once after an
        /// upgrade is cheaper than asking the user to wait it out.
        /// </summary>
        public static int PurgeMisses() { return LyricCache.PurgeMisses(); }

        static string KeyFor(string title, string artist, double dur) { return LyricCache.KeyFor(title, artist, dur); }

        static string DurKey(string title, string artist)
        {
            return ((title ?? "").Trim().ToLowerInvariant()) + "|" + ((artist ?? "").Trim().ToLowerInvariant());
        }

        // Kept on disk too: a track usually comes back from the lyric cache, so a fresh process
        // would otherwise forget the length it learned yesterday and the bar would stay scaleless.
        static string DurFile { get { return System.IO.Path.Combine(CacheDir, "durs.txt"); } }

        static void LoadDurSeen()
        {
            if (_durLoaded) return;
            _durLoaded = true;
            try
            {
                if (!System.IO.File.Exists(DurFile)) return;
                foreach (string line in System.IO.File.ReadAllLines(DurFile))
                {
                    string[] parts = line.Split('|');
                    if (parts.Length != 3) continue;
                    double d;
                    if (!double.TryParse(parts[2], System.Globalization.NumberStyles.Float,
                                         System.Globalization.CultureInfo.InvariantCulture, out d)) continue;
                    if (d < 30.0) continue;
                    _durSeen[DurKey(parts[0], parts[1])] = d;
                }
            }
            catch (Exception ex) { Log("  dur cache read fail " + ex.GetType().Name); }
        }

        static void SaveDurSeen()
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                foreach (var kv in _durSeen)
                {
                    string[] k = kv.Key.Split('|');
                    if (k.Length != 2) continue;
                    sb.AppendLine(k[0] + "|" + k[1] + "|" +
                                  kv.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                }
                System.IO.File.WriteAllText(DurFile, sb.ToString());
            }
            catch (Exception ex) { Log("  dur cache write fail " + ex.GetType().Name); }
        }

        public static void RememberDuration(string title, string artist, double dur)
        {
            if (dur < 30.0) return;      // previews and jingles say nothing about the real song
            LoadDurSeen();
            lock (_durLock)
            {
                string key = DurKey(title, artist);
                double old;
                if (_durSeen.TryGetValue(key, out old) && Math.Abs(old - dur) < 0.5) return;
                _durSeen[key] = dur;
            }
            SaveDurSeen();
        }

        // The lyric cache short-circuits the search, so a track that was matched before never
        // teaches us its length. Ask the search engines once, in the background, and remember it.
        public static void PrimeDurationAsync(string title, string artist)
        {
            if (string.IsNullOrEmpty(title)) return;
            if (DurationOf(title, artist) > 1) return;
            string key = DurKey(title, artist);
            lock (_durLock) { if (_durTried.Contains(key)) return; _durTried.Add(key); }
            var th = new System.Threading.Thread(delegate()
            {
                try
                {
                    foreach (string src in new string[] { "kugou", "qq", "netease", "itunes" })
                    {
                        var cands = Search(src, title, artist, 0);
                        foreach (var c in cands)
                        {
                            if (c.Dur < 30) continue;
                            RememberDuration(title, artist, c.Dur);
                            Log("  dur probe " + src + " " + F2(c.Dur) + " for " + title);
                            return;
                        }
                    }
                    Log("  dur probe none for " + title);
                }
                catch (Exception ex) { Log("  dur probe fail " + ex.GetType().Name); }
            });
            th.IsBackground = true;
            th.Start();
        }

        static void RememberDoc(string title, string artist, LyricDoc doc)
        {
            if (doc == null || doc.Lines == null || doc.Lines.Count == 0) return;
            _lastTitle = title ?? "";
            _lastArtist = artist ?? "";
            _lastEnd = doc.Lines[doc.Lines.Count - 1].Time;
        }

        /// <summary>Last timestamp of the lyric for this track, or 0 when it is not the one we hold.</summary>
        public static double LastLineSeconds(string title, string artist)
        {
            if (string.IsNullOrEmpty(title)) return 0.0;
            if (!string.Equals(_lastTitle, title, StringComparison.OrdinalIgnoreCase)) return 0.0;
            if (!string.IsNullOrEmpty(artist) && !string.IsNullOrEmpty(_lastArtist) &&
                !string.Equals(_lastArtist, artist, StringComparison.OrdinalIgnoreCase)) return 0.0;
            return _lastEnd;
        }

        public static double DurationOf(string title, string artist)
        {
            LoadDurSeen();
            double d;
            lock (_durLock) { if (_durSeen.TryGetValue(DurKey(title, artist), out d)) return d; }
            return 0.0;
        }

    }
}
