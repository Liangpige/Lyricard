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
    /// <summary>One timed lyric line (row-level LRC, no per-word timing).</summary>
    public class LyricLine
    {
        public double Time;
        public string Text = "";
        /// <summary>Per-character/phrase timing from AMLL TTML; empty for plain LRC.</summary>
        public List<LyricWord> Words;
    }

    /// <summary>One timed span inside a lyric line (a character or a short phrase).</summary>
    public class LyricWord
    {
        public double Start;
        public double End;
        public string Text = "";
    }

    public class LyricDoc
    {
        public List<LyricLine> Lines = new List<LyricLine>();
        public string Source = "";
        public string Matched = "";
        public bool Instrumental;
        /// <summary>Score the matcher gave this document when it was picked (0 when unknown).</summary>
        public double Score;
    }

    /// <summary>
    /// String helpers shared by the matcher: fold case / width / punctuation, strip bracketed
    /// suffixes like "(Live)" or "(From \"…\")", split Apple's "artist - album" artist field, and
    /// score two titles by longest-common-substring similarity.
    /// </summary>
    public static class TextUtil
    {
        static readonly Regex BracketRx = new Regex(@"[\(\[（【][^)\]）】]*[\)\]）】]", RegexOptions.Compiled);

        public static string StripBrackets(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string r = BracketRx.Replace(s, " ");
            return r;
        }

        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace('®', ' ').Replace('™', ' ').Replace('©', ' ');
            s = s.Replace('“', ' ').Replace('”', ' ').Replace('’', ' ');
            s = s.ToLowerInvariant();
            var sb = new StringBuilder(s.Length);
            bool space = true;
            foreach (char c in s)
            {
                if (char.IsLetterOrDigit(c))
                {
                    sb.Append(c);
                    space = false;
                }
                else if (c > 0x2E80)
                {
                    sb.Append(c);
                    space = false;
                }
                else if (!space)
                {
                    sb.Append(' ');
                    space = true;
                }
            }
            return sb.ToString().Trim();
        }

        public static string SearchTitle(string title)
        {
            string t = StripBrackets(title);
            t = t.Replace('®', ' ').Replace('™', ' ');
            t = Regex.Replace(t, @"\s+", " ");
            return t.Trim();
        }

        // "Artist — Album" is how the Apple Music app fills the Artist field.
        public static void SplitArtistAlbum(string raw, out string artist, out string album)
        {
            artist = raw ?? "";
            album = "";
            if (string.IsNullOrEmpty(artist)) return;
            string[] seps = new string[] { " — ", " – ", " - " };
            foreach (string sep in seps)
            {
                int i = artist.IndexOf(sep, StringComparison.Ordinal);
                if (i > 0)
                {
                    album = artist.Substring(i + sep.Length).Trim();
                    artist = artist.Substring(0, i).Trim();
                    return;
                }
            }
        }

        public static double Similar(string a, string b)
        {
            a = Clean(a);
            b = Clean(b);
            if (a.Length == 0 || b.Length == 0) return 0;
            if (a == b) return 1;
            int max = Math.Max(a.Length, b.Length);
            double lev = 1.0 - (double)Levenshtein(a, b) / max;
            // Levenshtein punishes insertions twice (feat. lines, "(抖音版)" tails that survive
            // Clean), while LCS tolerates them. Lyricify's helper scores short titles with LCS
            // for exactly this reason, so take the friendlier of the two.
            double lcs = (double)LcsLength(a, b) / max;
            return lev > lcs ? lev : lcs;
        }

        static int LcsLength(string a, string b)
        {
            int n = a.Length, m = b.Length;
            if (n == 0 || m == 0) return 0;
            var prev = new int[m + 1];
            var cur = new int[m + 1];
            for (int i = 1; i <= n; i++)
            {
                for (int j = 1; j <= m; j++)
                    cur[j] = a[i - 1] == b[j - 1] ? prev[j - 1] + 1 : Math.Max(prev[j], cur[j - 1]);
                var tmp = prev; prev = cur; cur = tmp;
                Array.Clear(cur, 0, cur.Length);
            }
            return prev[m];
        }

        /// <summary>
        /// Drop the decorative tails that online catalogues add and that make a perfect title
        /// look like a different song: "- Remastered 2011", "(Explicit)", "feat. Someone",
        /// "- Single", "OST", trailing "/xxx version". Only outside-vs-inside brackets matter,
        /// so this runs on the already stripped text.
        /// </summary>
        public static string StripDecorations(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = Regex.Replace(s, @"\s*[-–—]\s*(remaster(ed)?|digital remaster|explicit|single|ep|ost|soundtrack|live|acoustic|deluxe)(\s*\d{4})?\s*$",
                " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s+(feat\.?|ft\.?|featuring)\s+[^,;]+$", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s*[-–—]\s*$", " ");
            s = Regex.Replace(s, @"\s+", " ");
            return s.Trim();
        }

        public static double ArtistSimilar(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return 0;
            string[] pa = Regex.Split(a, @"\s*(?:&|,|、|/|feat\.?|ft\.?|x)\s*", RegexOptions.IgnoreCase);
            string[] pb = Regex.Split(b, @"\s*(?:&|,|、|/|feat\.?|ft\.?|x)\s*", RegexOptions.IgnoreCase);
            double best = Similar(a, b);
            foreach (string x in pa)
            {
                if (x.Trim().Length == 0) continue;
                foreach (string y in pb)
                {
                    if (y.Trim().Length == 0) continue;
                    double s = Similar(x, y);
                    if (s > best) best = s;
                }
            }
            return best;
        }

        static int Levenshtein(string s, string t)
        {
            int n = s.Length, m = t.Length;
            if (n == 0) return m;
            if (m == 0) return n;
            var prev = new int[m + 1];
            var cur = new int[m + 1];
            for (int j = 0; j <= m; j++) prev[j] = j;
            for (int i = 1; i <= n; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= m; j++)
                {
                    int cost = s[i - 1] == t[j - 1] ? 0 : 1;
                    int a = cur[j - 1] + 1;
                    int b = prev[j] + 1;
                    int c = prev[j - 1] + cost;
                    cur[j] = Math.Min(a, Math.Min(b, c));
                }
                var tmp = prev; prev = cur; cur = tmp;
            }
            return prev[m];
        }
    }

    /// <summary>One search hit before the lyric body is fetched, with its match components.</summary>
    public class Cand
    {
        public string Src = "";
        public string Id = "";
        public string Name = "";
        public string Artist = "";
        public double Dur;
        public double Score;
        public double TitleSim;
        public double ArtistSim;
        public double DurSim;    // -1 when either side has no running time
        public bool VersionDiff; // same base title but different version tag (live/remix/伴奏…)
        public bool InstrName;   // provider says "纯音乐 / 伴奏 / instrumental" in the title
    }

    /// <summary>
    /// The lyric pipeline: local .lrc first, then QQ / NetEase / lrclib queried in parallel, the
    /// first acceptable result wins (with a short grace window for a better one), everything is
    /// sanitised and cached under <c>data\lyrics</c>.
    /// </summary>
    /// <summary>One row in the manual lyric picker.</summary>
    public class LyricChoice
    {
        public string Source = "";
        public string Id = "";
        public string Title = "";
        public string Artist = "";
        public double Dur;
        public double Score;
    }

    public class LyricsService
    {
        static readonly object LogLock = new object();
        const long LogMaxBytes = 5L * 1024 * 1024;   // rotate once at 5 MB
        const string LogRotated = "amc.log.1";

        // Log lines end up pasted into public issues, so knock out the machine layout
        // (drive paths, user folder, addresses) before they hit the disk.
        static readonly Regex UserPathRx = new Regex(@"[A-Za-z]:\\Users\\[^\\\s""'<>|]+", RegexOptions.Compiled);
        static readonly Regex EmailRx = new Regex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.Compiled);
        static readonly Regex DrivePathRx = new Regex(@"[A-Za-z]:\\(?:[^\s\\""<>|:*?;,)]+\\)*[^\s\\""<>|:*?;,)]+", RegexOptions.Compiled);

        public static string Redact(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            try
            {
                string dir = Config.Dir;
                if (!string.IsNullOrEmpty(dir)) s = s.Replace(dir, "%APPDIR%");
                // longest first: %APPDATA% lives under %USERPROFILE%
                ReplaceFolder(ref s, Environment.SpecialFolder.ApplicationData, "%APPDATA%");
                ReplaceFolder(ref s, Environment.SpecialFolder.LocalApplicationData, "%LOCALAPPDATA%");
                ReplaceFolder(ref s, Environment.SpecialFolder.CommonApplicationData, "%PROGRAMDATA%");
                ReplaceFolder(ref s, Environment.SpecialFolder.Desktop, "%DESKTOP%");
                ReplaceFolder(ref s, Environment.SpecialFolder.MyMusic, "%MUSIC%");
                ReplaceFolder(ref s, Environment.SpecialFolder.UserProfile, "%USERPROFILE%");
                s = UserPathRx.Replace(s, "%USERPROFILE%");
                s = EmailRx.Replace(s, "[email]");
                // anything still looking like "X:\a\b\c" keeps only its leaf name
                s = DrivePathRx.Replace(s, delegate(Match m)
                {
                    string p = m.Value;
                    int cut = p.LastIndexOf('\\');
                    return cut > 0 && cut + 1 < p.Length ? "...\\" + p.Substring(cut + 1) : "...";
                });
                return s;
            }
            catch { return s; }
        }

        static void ReplaceFolder(ref string s, Environment.SpecialFolder which, string token)
        {
            string p = Environment.GetFolderPath(which);
            // skip drive roots and empty results: replacing "E:\" would wreck the line
            if (!string.IsNullOrEmpty(p) && p.Length > 3) s = s.Replace(p, token);
        }

        public static void Log(string s)
        {
            try
            {
                string f = Path.Combine(Config.Dir, "amc.log");
                string line = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + Redact(s) + "\r\n";
                lock (LogLock)
                {
                    try
                    {
                        var fi = new FileInfo(f);
                        if (fi.Exists && fi.Length > LogMaxBytes)
                        {
                            string old = Path.Combine(Config.Dir, LogRotated);
                            try { if (File.Exists(old)) File.Delete(old); } catch { }
                            try { File.Move(f, old); } catch { }
                        }
                    }
                    catch { }
                    File.AppendAllText(f, line, Encoding.UTF8);
                }
            }
            catch { }
        }

        static readonly Regex TimeRx = new Regex(@"\[(\d{1,3}):(\d{1,2})(?:[\\.:](\d{1,3}))?\]", RegexOptions.Compiled);
        static readonly Regex MetaRx = new Regex("^[\\w\\s\\.\\-]{0,20}?(作词|作詞|作曲|编曲|編曲|制作人|制作|混音|母带|录音|监制|出品|企划|企劃|策划|策劃|统筹|統籌|推广|推廣|视觉|視覺|设计|設計|音频编辑|音頻編輯|合唱编写|合唱編寫|童声|童聲|人声|人聲|配唱|发行|發行|导演|導演|词|詞|曲|演唱|原唱|和声|吉他|贝斯|鼓|键盘|弦乐|OP|SP|Lyrics?|Lyricist|Song|Composed|Composer|Arranged|Produced|Producer|Written|Mixed|Mastered|Performed|Vocals|Guitar|Bass|Drums|Piano|Strings)\\s*[:：]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        // trailing credit blocks that show up as the last "line" of an LRC file
        static readonly Regex CreditRx = new Regex("(recorded (at|by)|engineered|published by|under license|courtesy of|released on|label\\s*[:：]|℗|©)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex CreditWordRx = new Regex("(作词|作詞|作曲|编曲|編曲|制作|混音|母带|录音|监制|出品|企划|企劃|策划|策劃|统筹|統籌|推广|推廣|视觉|視覺|设计|設計|音频编辑|音頻編輯|合唱编写|合唱編寫|童声|童聲|人声|人聲|配唱|发行|發行|导演|導演|演唱|和声|吉他|贝斯|弦乐|鼓|键盘|词|詞|曲|Album|Label|Copyright|Vocals|Guitar|Bass|Drums|Timpani|Gong|Piano|Strings|Percussion|Engineer|Producer|Composed|Arranged|Written|Performed|Mixed|Mastered|Lyrics)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        // "Operatic Vocals : Freddie Mercury" style credit lines
        static bool IsCredit(string body)
        {
            int i = body.IndexOf(':');
            int j = body.IndexOf('：');
            int idx = i < 0 ? j : (j < 0 ? i : Math.Min(i, j));
            if (idx <= 0 || idx > 40) return false;
            string head = body.Substring(0, idx).Trim();
            if (head.Length == 0) return false;
            return CreditWordRx.IsMatch(head);
        }

        // Placeholder lines that providers return for tracks without lyrics.
        // Per-line filter: only wording that can never be a real lyric line.
        static readonly Regex PlaceholderRx = new Regex(
            "纯音乐|纯音|没有填词|没有歌词|暂无歌词|无歌词|歌词未|敬请欣赏|请欣赏|此歌曲|该歌曲|"
            + "instrumental|no\\s*lyri|lyric.{0,8}not|not available",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        // Whole-document check: broader, only applied when the doc is 1~2 short lines.
        static readonly Regex NoticeRx = new Regex(
            "暂无|未有|未提供|还没有|暂时没有|karaoke|off[\\s\\-]?vocal|纯音乐|instrumental|no\\s*lyri",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>Delete every cached .lrc and return how many files went away. Used by both
        /// the manual button on the Lyrics page and the scheduled cleanup below.</summary>
        public static int ClearCache()
        {
            int n = 0;
            try
            {
                string dir = CacheDir;
                if (Directory.Exists(dir))
                {
                    foreach (string f in Directory.GetFiles(dir))
                    {
                        try { File.Delete(f); n++; } catch { }
                    }
                }
            }
            catch (Exception ex) { Log("cache clear failed: " + ex.Message); }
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
        public static long CacheBytes()
        {
            long total = 0;
            try
            {
                string dir = CacheDir;
                if (!Directory.Exists(dir)) return 0;
                foreach (string f in Directory.GetFiles(dir))
                {
                    try { total += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }
            return total;
        }

        /// <summary>
        /// Keeps <c>data\lyrics</c> under <see cref="Config.CacheMaxMb"/> by deleting the oldest
        /// files first. Runs at startup and on the hourly sweep. The user's own <c>data\lrc</c> is a
        /// different folder and is never touched here. Returns the number of files removed.
        /// </summary>
        public static int EnforceCacheCap(Config cfg)
        {
            if (cfg == null || cfg.CacheMaxMb <= 0) return 0;
            long cap = (long)cfg.CacheMaxMb * 1024L * 1024L;
            try
            {
                string dir = CacheDir;
                if (!Directory.Exists(dir)) return 0;
                var files = new List<FileInfo>();
                long total = 0;
                foreach (string f in Directory.GetFiles(dir))
                {
                    try { FileInfo fi = new FileInfo(f); total += fi.Length; files.Add(fi); } catch { }
                }
                if (total <= cap) return 0;
                files.Sort(delegate(FileInfo a, FileInfo b) { return a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc); });
                int removed = 0;
                foreach (FileInfo fi in files)
                {
                    if (total <= cap) break;
                    try { long len = fi.Length; fi.Delete(); total -= len; removed++; } catch { }
                }
                if (removed > 0) Log("cache cap " + cfg.CacheMaxMb + "MB: removed " + removed + " files");
                return removed;
            }
            catch (Exception ex) { Log("cache cap failed: " + ex.Message); return 0; }
        }

        /// <summary>
        /// Delete every "no lyrics" marker in the cache and report how many went away.
        /// Markers written by older builds cannot be told apart from real answers, and one
        /// network blip used to buy a song six hours of silence - clearing them once after an
        /// upgrade is cheaper than asking the user to wait it out.
        /// </summary>
        public static int PurgeMisses()
        {
            int n = 0;
            try
            {
                string dir = CacheDir;
                if (!Directory.Exists(dir)) return 0;
                foreach (string f in Directory.GetFiles(dir, "*.miss"))
                {
                    try { File.Delete(f); n++; }
                    catch { }
                }
            }
            catch { }
            return n;
        }

        public static string CacheDir
        {
            get
            {
                string d = Path.Combine(Config.Dir, "lyrics");
                try { if (!Directory.Exists(d)) Directory.CreateDirectory(d); }
                catch { return Config.Dir; }
                return d;
            }
        }

        static string KeyFor(string title, string artist, double dur)
        {
            string k = TextUtil.Clean(title) + "|" + TextUtil.Clean(artist) + "|" + ((int)(dur / 5)).ToString(CultureInfo.InvariantCulture);
            using (var md5 = System.Security.Cryptography.MD5.Create())
            {
                byte[] h = md5.ComputeHash(Encoding.UTF8.GetBytes(k));
                var sb = new StringBuilder();
                for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        // Set by the "换一个歌词源" menu item: one-shot, ignored after this call.
        public static string SkipSource;

        // A transport failure is not the same answer as "the sources do not have this song":
        // the first is worth retrying, the second is worth remembering. Get() clears this flag,
        // and the negative cache is skipped whenever a lookup died on the wire.
        // Volatile: the parallel source threads set it, the lookup/card threads read it.
        static volatile bool _netFail;
        public static bool LastLookupNetworkFail { get { return _netFail; } }

        // 429/5xx/403 are "come back later", not "this song has no lyrics", but they used to fall
        // into the same bucket as a 404 and were cached as "no lyrics" for six hours. Each host
        // now gets a short exponential backoff (5s doubling to 2min, plus jitter) so a rate
        // limited source cannot be hammered once per tick either.
        static readonly Dictionary<string, DateTime> _hostRetry = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, int> _hostStrikes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        static readonly object _hostLock = new object();
        static readonly Random _hostJitter = new Random();

        static string HostOf(string url)
        {
            try { return new Uri(url).Host.ToLowerInvariant(); }
            catch { return ""; }
        }

        static bool HostBackedOff(string url)
        {
            string host = HostOf(url);
            if (host.Length == 0) return false;
            lock (_hostLock)
            {
                DateTime until;
                return _hostRetry.TryGetValue(host, out until) && until > DateTime.UtcNow;
            }
        }

        /// <summary>Retryable answer: back the host off and mark the lookup transient so the
        /// negative cache is not written. 404/410 does not come through here.</summary>
        static void MarkHostStrike(string url, string why)
        {
            string host = HostOf(url);
            if (host.Length == 0) return;
            _netFail = true;
            int strikes = 0;
            int seconds = 5;
            lock (_hostLock)
            {
                _hostStrikes.TryGetValue(host, out strikes);
                strikes = Math.Min(strikes + 1, 5);
                _hostStrikes[host] = strikes;
                seconds = 5 << (strikes - 1);          // 5, 10, 20, 40, 80
                if (seconds > 120) seconds = 120;
                seconds += _hostJitter.Next(0, 2);     // spread retries of parallel sources
                _hostRetry[host] = DateTime.UtcNow.AddSeconds(seconds);
            }
            Log("  host backoff " + host + " " + why + " " + seconds + "s");
        }

        static void ClearHostStrike(string url)
        {
            string host = HostOf(url);
            if (host.Length == 0) return;
            lock (_hostLock)
            {
                if (!_hostRetry.ContainsKey(host) && !_hostStrikes.ContainsKey(host)) return;
                _hostRetry.Remove(host);
                _hostStrikes.Remove(host);
            }
        }

        /// <summary>
        /// Search every source for the current track and hand back the ranked candidates instead
        /// of silently picking one. The card only shows a single line, so when the guess is wrong
        /// the user has no way to tell which song we actually matched - this list is that view.
        /// </summary>
        public List<LyricChoice> Candidates(string title, string artist, double duration)
        {
            // Every source is queried in parallel: each one may need a second, looser attempt,
            // and doing them one after another kept the picker on "searching" for ~8 seconds.
            // The slot arrays must follow the list length: they were hard-coded to two while the
            // third source was added, so the loop threw IndexOutOfRangeException on "kugou" and
            // the candidate list stayed empty (v0.5.9 and earlier).
            string[] sources = new string[] { "qq", "netease", "kugou" };
            var results = new List<Cand>[sources.Length];
            var threads = new System.Threading.Thread[sources.Length];
            for (int i = 0; i < sources.Length; i++)
            {
                int slot = i;
                string src = sources[i];
                threads[i] = new System.Threading.Thread(delegate()
                {
                    try { results[slot] = Search(src, title, artist, duration); }
                    catch (Exception ex) { Log("  " + src + " search fail " + ex.GetType().Name + " " + ex.Message + " | " + Frames(ex)); results[slot] = new List<Cand>(); }
                });
                threads[i].IsBackground = true;
                threads[i].Start();
            }
            var outp = new List<LyricChoice>();
            for (int i = 0; i < threads.Length; i++)
            {
                threads[i].Join(3500);
                List<Cand> list = results[i];
                if (list == null) continue;
                foreach (Cand c in list)
                {
                    // Below this the entry is noise (same word in an unrelated title); keeping it
                    // would only make the list longer, not more useful.
                    if (c.Score < 0.35) continue;
                    outp.Add(new LyricChoice
                    {
                        Source = sources[i],
                        Id = c.Id,
                        Title = c.Name,
                        Artist = c.Artist,
                        Dur = c.Dur,
                        Score = c.Score
                    });
                }
            }
            outp.Sort(delegate (LyricChoice x, LyricChoice y) { return y.Score.CompareTo(x.Score); });
            // The same recording is usually offered by both sources; keep the higher score once.
            var seen = new Dictionary<string, bool>();
            var dedup = new List<LyricChoice>();
            foreach (LyricChoice c in outp)
            {
                string k = TextUtil.Clean(c.Title) + "|" + TextUtil.Clean(c.Artist);
                if (seen.ContainsKey(k)) continue;
                seen[k] = true;
                dedup.Add(c);
            }
            if (dedup.Count > 12) dedup.RemoveRange(12, dedup.Count - 12);
            Log("  candidates " + dedup.Count + " for " + title);
            return dedup;
        }

        /// <summary>Fetch the body for one explicit candidate (the user picked it).</summary>
        public LyricDoc Fetch(LyricChoice ch, string title, string artist, double duration)
        {
            if (ch == null) return null;
            var c = new Cand { Src = ch.Source, Id = ch.Id, Name = ch.Title, Artist = ch.Artist, Dur = ch.Dur };
            LyricDoc doc = FetchLyric(c);
            if (doc == null) return null;
            doc = Sanitize(doc, title, artist, duration);
            doc.Matched = ch.Title + " - " + ch.Artist;
            Log("  manual pick " + ch.Source + " " + doc.Matched + " lines=" + doc.Lines.Count);
            return doc;
        }

        public LyricDoc Get(string title, string artist, double duration, bool force)
        {
            string skipSrc = SkipSource;
            SkipSource = null;
            _netFail = false;
            // "another source" while the local folder was serving: don't persist the result,
            // otherwise the network copy would shadow the user's own file forever.
            bool skipLocal = (skipSrc == "local");
            string key = KeyFor(title, artist, duration);
            string file = Path.Combine(CacheDir, key + ".lrc");
            string miss = Path.Combine(CacheDir, key + ".miss");

            // The user's own folder wins over everything: cache, "no lyrics" markers, network.
            // A hand-made .lrc is trusted as-is, so a short one is not thrown away as a fragment.
            if (!skipLocal)
            {
                var own = TryLocal(title, artist, duration);
                if (own != null && (own.Lines.Count >= 3 || own.Instrumental))
                {
                    own.Score = 1.0;
                    Log("  take local " + own.Matched + " lines=" + own.Lines.Count +
                        " instr=" + own.Instrumental + " (authoritative, cache bypassed)");
                    RememberDoc(title, artist, own);
                    return own;
                }
            }

            if (!force)
            {
                if (File.Exists(file))
                {
                    try
                    {
                        var doc = Parse(File.ReadAllText(file, Encoding.UTF8), Path.GetFileNameWithoutExtension(file));
                        if (doc.Lines.Count > 0 || doc.Instrumental)
                        {
                            // A cache entry is only as good as the decision that produced it. Older
                            // entries predate the stricter matcher (and some were written from half a
                            // snapshot), so re-use them only when the score says they would still be
                            // accepted today. Without a score we cannot tell, so look again once and
                            // rewrite it with one. Local files stay authoritative.
                            bool localFile = (doc.Source ?? "").StartsWith("local", StringComparison.OrdinalIgnoreCase);
                            int burst = MaxCluster(doc);
                            if (!localFile && burst >= 3)
                            {
                                // Written before the cluster rule existed: a copy that crams three
                                // lines into three seconds reads as "lyrics run ahead of the voice",
                                // so let it be re-decided instead of serving it for ever.
                                Log("  cache bursty " + key + " burst=" + burst.ToString(CultureInfo.InvariantCulture) + " -> searching again");
                            }
                            else if (!localFile && ZhScript.LooksTraditional(doc.Lines) && _tradRetried.Add(key))
                            {
                                // Written when the race did not know about scripts: let one
                                // search per song per run look for a Simplified copy.
                                Log("  cache traditional " + key + " -> searching again");
                            }
                            else if (localFile || doc.Score >= 0.80) { RememberDoc(title, artist, doc); return doc; }
                            else Log("  cache stale " + key + " score=" + doc.Score.ToString("0.###", CultureInfo.InvariantCulture) + " -> searching again");
                        }
                    }
                    catch { }
                }
                if (File.Exists(miss))
                {
                    try
                    {
                        var age = DateTime.Now - File.GetLastWriteTime(miss);
                        if (age.TotalHours < 6) return null;
                    }
                    catch { }
                }
            }

            var found = Pick(title, artist, duration, skipSrc);

            // Judge the lyric by how far it reaches. A real song keeps going for minutes; a
            // preview / TV-size edit / ringtone stops early. Two scales, because we don't always
            // know the song's length:
            //   * duration known and long  -> the lyric must reach at least half of it
            //   * duration unknown         -> a lyric that ends inside 90 s is a clip
            bool trusted = found != null &&
                (found.Source ?? "").StartsWith("local", StringComparison.OrdinalIgnoreCase);
            if (found != null && !trusted && !found.Instrumental && found.Lines.Count > 0)
            {
                double ends = found.Lines[found.Lines.Count - 1].Time;
                double floor = 0;
                string why = "";
                if (duration >= 120.0)
                {
                    floor = Math.Max(55.0, duration * 0.5);
                    why = "ends=" + ((int)ends) + "s of " + ((int)duration) + "s";
                }
                else if (duration <= 0.0)
                {
                    floor = 90.0;
                    why = "ends=" + ((int)ends) + "s and the player reports no length";
                }
                if (floor > 0 && ends < floor)
                {
                    Log("  drop fragment lyric " + found.Matched + " " + why);
                    found = null;
                }
            }

            Log("get[" + key + "] t=" + title + " | a=" + artist + " | d=" + ((int)duration) +
                " => " + (found == null ? "NULL" : found.Source + " lines=" + found.Lines.Count + " instr=" + found.Instrumental + " matched=" + found.Matched));

            try
            {
                if (found != null && (found.Lines.Count > 0 || found.Instrumental))
                {
                    if (!skipLocal) SaveLrc(file, found);
                    if (File.Exists(miss)) File.Delete(miss);
                    RememberDoc(title, artist, found);
                    return found;
                }
                // Only remember a real answer. If the sources died on the wire, the next tick
                // (or the next play of this song) deserves another try instead of six hours of
                // "no lyrics available".
                if (!_netFail) File.WriteAllText(miss, DateTime.Now.ToString("o"));
                else Log("  no negative cache (network failure) " + key);
            }
            catch { }
            return null;
        }

        // Copy every cached lyric into data\lrc so the user can keep / share them.
        // Returns the number written; never overwrites an existing file.
        public static string ExportToLocal(out int written, out int existed, out int skipped)
        {
            written = 0; existed = 0; skipped = 0;
            try
            {
                string cache = CacheDir;
                string dest = ExportDir;
                foreach (string f in Directory.GetFiles(cache, "*.lrc"))
                {
                    string text;
                    try { text = File.ReadAllText(f, Encoding.UTF8); }
                    catch { skipped++; continue; }
                    string name = "";
                    bool instr = false;
                    var body = new StringBuilder();
                    foreach (string raw in text.Replace("\r", "").Split('\n'))
                    {
                        string line = raw;
                        if (line.StartsWith("#matched=")) { name = line.Substring(9).Trim(); continue; }
                        if (line.StartsWith("#instr=1")) { instr = true; continue; }
                        if (line.StartsWith("#src=")) continue;
                        if (line.Trim().Length == 0) continue;
                        body.AppendLine(line);
                    }
                    if (instr || body.Length == 0) { skipped++; continue; }
                    if (name.Length == 0) name = Path.GetFileNameWithoutExtension(f);
                    name = SafeFileName(name);
                    string target = Path.Combine(dest, name + ".lrc");
                    if (File.Exists(target)) { existed++; continue; }
                    try
                    {
                        File.WriteAllText(target, body.ToString(), Encoding.UTF8);
                        written++;
                    }
                    catch { skipped++; }
                }
            }
            catch { }
            return ExportDir;
        }

        // Export target: a separate folder on purpose, so a bulk export never changes
        // what the card plays back. Move files into data\lrc by hand to use them.
        public static string ExportDir
        {
            get
            {
                string d = Path.Combine(Config.Dir, "lrc-export");
                try { if (!Directory.Exists(d)) Directory.CreateDirectory(d); }
                catch { return Config.Dir; }
                return d;
            }
        }

        static string SafeFileName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "lyrics";
            foreach (char c in "\\/:*?\"<>|")
                s = s.Replace(c, ' ');
            s = s.Replace('\u2014', '-').Replace('\u2013', '-');
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
            if (s.Length > 110) s = s.Substring(0, 110).Trim();
            if (s.Length == 0) return "lyrics";
            return s;
        }

        static void SaveLrc(string file, LyricDoc doc)
        {
            var sb = new StringBuilder();
            sb.AppendLine("#src=" + doc.Source);
            sb.AppendLine("#matched=" + doc.Matched);
            sb.AppendLine("#score=" + doc.Score.ToString("0.###", CultureInfo.InvariantCulture));
            if (doc.Instrumental) sb.AppendLine("#instr=1");
            foreach (var l in doc.Lines)
            {
                int min = (int)(l.Time / 60);
                double sec = l.Time - min * 60;
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "[{0:00}:{1:00.00}]{2}", min, sec, l.Text));
            }
            File.WriteAllText(file, sb.ToString(), Encoding.UTF8);
        }

        public static LyricDoc Parse(string text, string source)
        {
            return Parse(text, source, null, null);
        }

        public static LyricDoc Parse(string text, string source, string title, string artist)
        {
            var doc = new LyricDoc();
            doc.Source = source ?? "";
            if (string.IsNullOrEmpty(text)) return doc;
            double offset = 0;
            var list = new List<LyricLine>();
            // Counters for the one diagnostic line at the end: a translated file is the
            // common shape, and knowing how many rows each rule ate turns a report of
            // "the first line is missing" into something we can check against the .lrc.
            int untimedDrop = 0, tagDrop = 0;
            foreach (string rawLine in text.Replace("\r", "").Split('\n'))
            {
                string line = rawLine.Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("#"))
                {
                    if (line.StartsWith("#src=")) doc.Source = line.Substring(5);
                    else if (line.StartsWith("#matched=")) doc.Matched = line.Substring(9);
                    else if (line.StartsWith("#score="))
                    {
                        double sc;
                        if (double.TryParse(line.Substring(7), NumberStyles.Float, CultureInfo.InvariantCulture, out sc)) doc.Score = sc;
                    }
                    else if (line.StartsWith("#instr=1")) doc.Instrumental = true;
                    continue;
                }
                var off = Regex.Match(line, @"^\[offset:\s*([+-]?\d+)\]\s*$", RegexOptions.IgnoreCase);
                if (off.Success)
                {
                    double o;
                    if (double.TryParse(off.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out o)) offset = o / 1000.0;
                    continue;
                }
                var ms = TimeRx.Matches(line);
                if (ms.Count == 0)
                {
                    // Metadata looks like "[ar:…]"; a bare row with no stamp is a continuation
                    // line -- most often the translation of the line above.
                    if (line[0] != '[') untimedDrop++;
                    continue;
                }
                string body = TimeRx.Replace(line, "").Trim();
                if (body.Length == 0) continue;
                // Extended LRC ("A2 extension") sub-lines carry the translation/romanization
                // right after the original's stamp -- "[00:12.34][>zh]译文" or a bare
                // "[>zh]译文". The card shows one row per sung line, so drop them whole.
                if (body.IndexOf("[>") >= 0 || body.IndexOf("[<") >= 0) { tagDrop++; continue; }
                // A body that is nothing but a bracketed tag ("[ar:…]", "[ti:…]") is metadata.
                if (body[0] == '[' && body[body.Length - 1] == ']') continue;
                if (MetaRx.IsMatch(body))
                {
                    continue;
                }
                if (CreditRx.IsMatch(body))
                {
                    continue;
                }
                if (IsCredit(body))
                {
                    continue;
                }
                // Credit blocks at the head of a lyric file ("Album : ...", "合声：...") are
                // caught by IsCredit above. A blanket "an early line with a colon is a credit"
                // rule used to live here and silently ate real first lines -- "Third line: with
                // a colon" was a test case that reproduced it.
                foreach (Match m in ms)
                {
                    double t = Stamp(m);
                    list.Add(new LyricLine { Time = t + offset, Text = body });
                }
            }
            // Stable sort: files that write the translation on the very same stamp as the
            // original rely on file order to keep the original first.
            var order = new int[list.Count];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, delegate (int a, int b)
            {
                int cmp = list[a].Time.CompareTo(list[b].Time);
                return cmp != 0 ? cmp : a.CompareTo(b);
            });
            var sorted = new List<LyricLine>(list.Count);
            foreach (int i in order) sorted.Add(list[i]);
            list = sorted;

            // A repeated stamp is the signature of a file that keeps the originals in one
            // block and the translation block after it (or of a karaoke file that prints a
            // line twice). Those are resolved by the duplicate pass alone: the first row on
            // a stamp is the song's own line. The script pairing below exists for the other
            // shape, where the translation sits on its own, slightly later stamp; running it
            // on a repeated-stamp file mistakes a genuinely mixed-language original for a
            // translation and eats the English rows of a Japanese/English rap.
            bool repeated = false;
            for (int i = 1; i < list.Count; i++)
                if (list[i].Time - list[i - 1].Time <= DupWindow) { repeated = true; break; }

            // Bilingual LRC files put the translation (or the romanization) on its own row:
            // same stamp, a fraction of a second later, or a couple of seconds later when the
            // translator keyed it to the end of the sung line. Keep one row per sung line --
            // the one written in the song's own language -- or the card alternates between
            // original, translation and romanization.
            // One scan classifies every row; the bilingual passes below reuse the table
            // instead of re-walking the text for each pair.
            int[] kinds = new int[list.Count];
            int kanaN = 0, hangulN = 0, hanN = 0, latinN = 0;
            for (int i = 0; i < list.Count; i++)
            {
                int k = ScriptOf(list[i].Text);
                kinds[i] = k;
                if (k == 1) kanaN++;
                else if (k == 2) hangulN++;
                else if (k == 3) hanN++;
                else if (k == 4) latinN++;
            }
            int primary = PrimaryScript(kanaN, hangulN, hanN, latinN, title, artist);
            // Only treat the file as bilingual when nearly every row has a row of another
            // script right next to it -- that is the signature of a translated file, where
            // the translation follows its original on the next row. A song that genuinely
            // mixes languages normally keeps runs of one language (a Korean verse, an English
            // chorus) and stays below this bar, so its lines are left alone.
            int pairs = 0;
            for (int i = 1; i < list.Count; i++)
            {
                int pa = kinds[i - 1], pb = kinds[i];
                if (pa != 0 && pb != 0 && pa != pb && list[i].Time - list[i - 1].Time <= PairWindow) pairs++;
            }
            bool bilingual = list.Count >= 6 && pairs >= 4 && pairs * 10 >= (list.Count - 1) * 7;
            double win = bilingual ? PairWindow : 1.0;
            // Compare each row with the last row that survived: in a bilingual file the
            // translation always trails its original, so the survivor carries the language
            // the next row must be measured against.
            var filtered = new List<LyricLine>();
            var filteredKind = new List<int>();
            if (repeated)
            {
                filtered = list;
                filteredKind.AddRange(kinds);
            }
            else
            for (int i = 0; i < list.Count; i++)
            {
                LyricLine cur = list[i];
                int ck = kinds[i];
                if (filtered.Count > 0 && ck != 0)
                {
                    int last = filtered.Count - 1;
                    int lk = filteredKind[last];
                    double dt = cur.Time - filtered[last].Time;
                    if (lk != 0 && lk != ck && dt >= 0 && dt <= win)
                    {
                        // Same sung line in two scripts: the better-ranked row wins.
                        if (ScriptRank(ck, primary) > ScriptRank(lk, primary))
                        {
                            Log("  lrc skip secondary t=" + F2(filtered[last].Time) + " text=" + Clip(filtered[last].Text));
                            filtered[last] = cur;
                            filteredKind[last] = ck;
                        }
                        else
                        {
                            Log("  lrc skip secondary t=" + F2(cur.Time) + " text=" + Clip(cur.Text));
                        }
                        continue;
                    }
                }
                filtered.Add(cur);
                filteredKind.Add(ck);
            }
            // Drop repeated stamps: on a translated file everything after the first row on a
            // stamp is the translation, so keeping the first copy keeps the original. The
            // window also catches files whose translation block is a hundredth of a second
            // off, and stays far below the tightest real gap between two sung lines.
            var uniq = new List<LyricLine>();
            int dupDrop = 0;
            for (int i = 0; i < filtered.Count; i++)
            {
                if (uniq.Count > 0 && filtered[i].Time - uniq[uniq.Count - 1].Time <= DupWindow)
                {
                    dupDrop++;
                    continue;
                }
                uniq.Add(filtered[i]);
            }
            if (dupDrop + untimedDrop + tagDrop > 0)
                Log("  lrc parse kept=" + uniq.Count.ToString(CultureInfo.InvariantCulture)
                    + " same-stamp=" + dupDrop.ToString(CultureInfo.InvariantCulture)
                    + " untimed=" + untimedDrop.ToString(CultureInfo.InvariantCulture)
                    + " tags=" + tagDrop.ToString(CultureInfo.InvariantCulture));
            doc.Lines = uniq;
            return doc;
        }


        static int ScriptOf(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            bool kana = false, hangul = false, han = false;
            int letters = 0, latin = 0;
            foreach (char c in s)
            {
                if (c >= '\u3040' && c <= '\u30FF') kana = true;
                else if (c >= '\uAC00' && c <= '\uD7AF') hangul = true;
                else if (c >= '\u3400' && c <= '\u9FFF') han = true;
                if (char.IsLetter(c)) letters++;
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')) latin++;
            }
            if (kana) return 1;
            if (hangul) return 2;
            if (han) return 3;
            if (letters > 0 && latin >= letters * 0.8) return 4;
            return 0;
        }

        // How far apart the original and its translation may sit and still count as one
        // sung line. Translators key the translation to the moment the line ends, so the
        // gap is routinely 1.5-3 s; anything wider starts merging real lines.
        const double PairWindow = 5.0;

        // Two rows closer than this are the same stamp: an original and its translation are
        // written by the same generator, sometimes a hundredth of a second apart.
        const double DupWindow = 0.05;

        /// <summary>The script the song itself is written in. Kana is decisive for Japanese:
        /// a Chinese song borrowing one Japanese phrase must not flip a whole file, so a lone
        /// kana row only wins when the file is short. Hangul needs a real share for the same
        /// reason, then the title/artist decide, then the row counts.</summary>
        static int PrimaryScript(int kanaN, int hangulN, int hanN, int latinN, string title, string artist)
        {
            if (kanaN > 0 && (kanaN >= 2 || hanN <= 6)) return 1;
            if (hangulN > 0 && hangulN * 3 >= hanN) return 2;
            int t = ScriptOf((title ?? "") + " " + (artist ?? ""));
            if (t == 3 && hanN > 0) return 3;
            if (t == 4 && latinN > 0) return 4;
            return latinN > hanN ? 4 : 3;
        }

        /// <summary>Higher wins when one sung line shows up in two scripts.</summary>
        static int ScriptRank(int kind, int preferred)
        {
            if (kind == 0) return 0;
            if (kind == preferred) return 6; // the song's own language always wins
            if (kind == 1) return 5;         // kana beats Han-only translations
            if (kind == 2) return 4;         // Hangul beats Han-only translations
            if (kind == 3) return 3;
            return 2;
        }

        static string Clip(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length > 40 ? s.Substring(0, 40) : s;
        }

        static double Stamp(Match m)
        {
            int min = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            int sec = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            double frac = 0;
            if (m.Groups[3].Success)
            {
                string f = m.Groups[3].Value;
                double v;
                if (double.TryParse("0." + f, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) frac = v;
            }
            return min * 60 + sec + frac;
        }

        // ---------------- selection ----------------

        static LyricDoc Sanitize(LyricDoc doc, string title, string artist, double duration)
        {
            if (doc == null) return null;
            var keep = new List<LyricLine>();
            bool instr = doc.Instrumental;
            string ct = TextUtil.Clean(title);
            string ca = TextUtil.Clean(artist);
            foreach (var l in doc.Lines)
            {
                string t = l.Text.Trim();
                if (t.Length == 0) continue;
                if (PlaceholderRx.IsMatch(t)) { instr = true; continue; }
                string ct2 = TextUtil.Clean(t);
                // provider credit lines ("晴天 - 周杰伦 (Jay Chou)", "QQ音乐" etc.)
                if (t.IndexOf("QQ音乐", StringComparison.Ordinal) >= 0 ||
                    t.IndexOf("网易云音乐", StringComparison.Ordinal) >= 0 ||
                    t.IndexOf("酷狗", StringComparison.Ordinal) >= 0) continue;
                if (l.Time <= 1.5 && t.IndexOf(" - ", StringComparison.Ordinal) > 0)
                {
                    if ((ct.Length > 0 && ct2.IndexOf(ct, StringComparison.Ordinal) >= 0) ||
                        (ca.Length > 0 && ct2.IndexOf(ca, StringComparison.Ordinal) >= 0)) continue;
                }
                keep.Add(l);
            }
            // Some providers answer with a one-or-two-line notice in wording nobody
            // enumerated ("这首歌还没有歌词哦"). If the whole document is tiny and looks
            // like a notice, normalise it to the instrumental state so that every source
            // ends up rendering the same line.
            if (keep.Count > 0 && keep.Count <= 2)
            {
                string joined = keep[0].Text.Trim();
                if (keep.Count > 1) joined = joined + " " + keep[1].Text.Trim();
                if (joined.Length <= 80 && NoticeRx.IsMatch(joined))
                {
                    Log("  notice-only doc -> instrumental: " + joined);
                    keep.Clear();
                    instr = true;
                }
            }
            doc.Lines = keep;
            doc.Instrumental = instr && keep.Count < 8;

            // A "synced" file whose lines all share one timestamp (or are all zero) would play
            // as a single frozen line. Providers do ship those, so refuse them: an empty lyric
            // line is honest, a stuck first sentence is not.
            if (keep.Count >= 3)
            {
                int distinct = 1;
                for (int i = 1; i < keep.Count; i++)
                    if (Math.Abs(keep[i].Time - keep[0].Time) > 0.05) { distinct = 2; break; }
                if (distinct < 2)
                {
                    Log("  unsynced doc (one timestamp for " + keep.Count + " lines)");
                    doc.Lines = new List<LyricLine>();
                    doc.Instrumental = false;
                    return doc;
                }
            }

            if (duration > 30 && keep.Count > 0)
            {
                double last = keep[keep.Count - 1].Time;
                if (last > duration + 45 || last < duration * 0.4)
                {
                    Log("  timing mismatch last=" + ((int)last) + " dur=" + ((int)duration));
                    doc.Lines = new List<LyricLine>();
                    doc.Instrumental = false;
                    return doc;
                }
            }
            return doc;
        }

        static string F2(double v)
        {
            return v.ToString("0.00", CultureInfo.InvariantCulture);
        }

        // One source's attempt: the winner doc (>=3 lines) or an "instrumental" marker.
        class SrcResult
        {
            public string Src = "";
            public LyricDoc Doc;
            public double Score;
            public LyricDoc Instr;
            public bool Passed { get { return Doc != null; } }

            /// <summary>How many lines the densest 3 s of this document holds.</summary>
            public int Cluster { get { return LyricsService.MaxCluster(Doc); } }

            /// <summary>
            /// Score used to choose between sources. A document that stuffs three or more lines
            /// into three seconds is usually a bad copy (a different verse pasted in, or a
            /// translation merged on the same timestamps): it starts every line on time but the
            /// next one arrives immediately, which reads as "the lyrics run ahead of the voice".
            /// The penalty is mild on purpose - fast songs and rap exist - but it lets a calmer
            /// copy of the same song win the race.
            /// </summary>
            /// <summary>
            /// True when this sheet is written in Traditional Chinese. A reader of Simplified
            /// text gains nothing from 們/這/說, and the copy usually exists in both scripts, so
            /// a Traditional one has to lose the race to an equally good Simplified one.
            /// </summary>
            public bool Trad { get { return ZhScript.LooksTraditional(Doc == null ? null : Doc.Lines); } }

            public double Effective
            {
                get
                {
                    int over = MaxCluster(Doc) - 2;
                    double penalty = over <= 0 ? 0.0 : Math.Min(0.60, 0.20 * over);
                    // Traditional copy: always behind a Simplified one, even at a better score.
                    if (Trad) penalty += 0.14;
                    return Score - penalty;
                }
            }
        }

        /// <summary>Largest number of lines found inside any 3 s window of this document.</summary>
        /// <summary>Keys whose cached Traditional copy already got one re-search this run.</summary>
        static readonly HashSet<string> _tradRetried = new HashSet<string>();

        static int MaxCluster(LyricDoc doc)
        {
            if (doc == null || doc.Lines == null) return 0;
            var lines = doc.Lines;
            if (lines.Count < 3) return lines.Count;
            const double window = 3.0;
            int best = 1, head = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                while (lines[i].Time - lines[head].Time > window) head++;
                int n = i - head + 1;
                if (n > best) best = n;
            }
            return best;
        }

        // Sources are queried in parallel; the first one that clears the match threshold wins,
        // but we wait a short grace window so a later (better scoring) hit can still take it.
        const int SourceTimeoutMs = 6000;
        const int GraceMs = 700;

        static bool HasCjk(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (char c in s)
            {
                if (c >= 0x3040 && c <= 0x30FF) return true;   // kana
                if (c >= 0x3400 && c <= 0x9FFF) return true;   // CJK ideographs
                if (c >= 0xAC00 && c <= 0xD7AF) return true;   // hangul
            }
            return false;
        }

        // CJK titles are best served by the Chinese services, latin titles by lrclib.
        static string[] PreferredSources(string title)
        {
            if (HasCjk(title)) return new string[] { "qq", "netease", "kugou", "lrclib" };
            return new string[] { "lrclib", "qq", "netease", "kugou" };
        }

        // A user-supplied folder of .lrc files: offline, instant, and always wins.
        public static string LocalDir
        {
            get
            {
                string d = Path.Combine(Config.Dir, "lrc");
                try { if (!Directory.Exists(d)) Directory.CreateDirectory(d); }
                catch { return Config.Dir; }
                return d;
            }
        }

        // .lrc files in the wild are UTF-8 (often with BOM) or GBK/GB18030 from Chinese
        // download sites. Read the bytes once and pick a decoder that actually fits.
        static string ReadTextSmart(string path)
        {
            byte[] raw = File.ReadAllBytes(path);
            if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
                return Encoding.UTF8.GetString(raw, 3, raw.Length - 3);
            if (raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE)
                return Encoding.Unicode.GetString(raw, 2, raw.Length - 2);
            if (raw.Length >= 2 && raw[0] == 0xFE && raw[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(raw, 2, raw.Length - 2);
            try { return new UTF8Encoding(false, true).GetString(raw); }
            catch { }
            try { return Encoding.GetEncoding(936).GetString(raw); }
            catch { }
            return Encoding.UTF8.GetString(raw);
        }

        // Apple Music sometimes reports "Artist — Album"; only the artist half identifies a song.
        static string ArtistOnly(string artist)
        {
            string a = artist ?? "";
            string album;
            TextUtil.SplitArtistAlbum(a, out a, out album);
            return a;
        }

        // "A, B" / "A feat. B" / "A & B" -> "A": the lead artist. A file name often carries just
        // the lead while the player lists every collaborator (and vice versa).
        static string PrimaryArtist(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string[] marks = new string[] { ",", "、", " feat", " ft.", " & ", " / ", " vs ", " x " };
            int cut = raw.Length;
            foreach (string m in marks)
            {
                int i = raw.IndexOf(m, StringComparison.OrdinalIgnoreCase);
                if (i > 0 && i < cut) cut = i;
            }
            return raw.Substring(0, cut);
        }

        // Position of the " - " / " – " / " — " separator in a raw file name, -1 when absent.
        // Kind is 3 chars for all three spellings.
        static int FindSep(string name, out int len)
        {
            len = 3;
            int i = name.IndexOf(" - ", StringComparison.Ordinal);
            if (i > 0) return i;
            i = name.IndexOf(" – ", StringComparison.Ordinal);
            if (i > 0) return i;
            i = name.IndexOf(" — ", StringComparison.Ordinal);
            return i;
        }

        static LyricDoc TryLocal(string title, string artist, double duration)
        {
            try
            {
                string dir = LocalDir;
                if (!Directory.Exists(dir)) return null;
                string want = TextUtil.Clean(TextUtil.StripBrackets(title));
                if (want.Length == 0) return null;
                // The playing artist, with the "Artist — Album" tail Apple Music sometimes puts
                // in the artist field removed. Used to tell two same-titled songs apart.
                string rawArtist = TextUtil.StripBrackets(ArtistOnly(artist));
                string wantArtist = TextUtil.Clean(rawArtist);
                string wantLead = TextUtil.Clean(PrimaryArtist(rawArtist));
                string bestPath = null;
                double bestSim = 0;
                double bestArtistSim = -1;
                foreach (string f in Directory.GetFiles(dir, "*.lrc"))
                {
                    string name = Path.GetFileNameWithoutExtension(f);
                    string n = TextUtil.Clean(name);
                    double sim = TextUtil.Similar(want, n);
                    // "Title - Artist.lrc" or "Artist - Title.lrc": score both halves, treating
                    // the one that matches the title as the title and the other as the artist.
                    // Clean() turns the separator into a space, so the split has to happen on the
                    // raw file name -- matching on `n` alone never finds " - " at all.
                    string artistPart = null;
                    string artistRaw = null;
                    int sepLen;
                    int cut = FindSep(name, out sepLen);
                    if (cut > 0)
                    {
                        string rawLeft = TextUtil.StripBrackets(name.Substring(0, cut));
                        string rawRight = TextUtil.StripBrackets(name.Substring(cut + sepLen));
                        string left = TextUtil.Clean(rawLeft);
                        string right = TextUtil.Clean(rawRight);
                        double sl = TextUtil.Similar(want, left);
                        double sr = TextUtil.Similar(want, right);
                        if (sl >= sr) { sim = Math.Max(sim, sl); artistPart = right; artistRaw = rawRight; }
                        else { sim = Math.Max(sim, sr); artistPart = left; artistRaw = rawLeft; }
                    }
                    else if (n.StartsWith(want, StringComparison.Ordinal))
                    {
                        // Bare "Title (Live).lrc" carries no artist: keep the prefix shortcut,
                        // but stay below the 1.0 a file naming the right artist scores.
                        sim = Math.Max(sim, 0.90);
                    }
                    double asim = -1;
                    if (artistPart != null && artistPart.Length > 0 && wantArtist.Length > 0)
                    {
                        asim = TextUtil.Similar(wantArtist, artistPart);
                        // Collabs: "A, B" vs "A feat. B" share only the lead name, so compare the
                        // leading artist too (the edit distance punishes the extra names).
                        string leadPart = TextUtil.Clean(PrimaryArtist(artistRaw));
                        if (wantLead.Length > 0 && leadPart.Length > 0)
                            asim = Math.Max(asim, TextUtil.Similar(wantLead, leadPart));
                        if (wantArtist.Length >= 2 && artistPart.Length >= 2 &&
                            (artistPart.Contains(wantArtist) || wantArtist.Contains(artistPart)))
                            asim = Math.Max(asim, 0.95);
                        if (asim < 0.45 && sim >= 0.80)
                        {
                            // Same title, a different artist: this file belongs to another song.
                            // Without this the two files tie at 0.95 and directory order decides.
                            sim = 0.60;
                            Log("  local skip same-title other artist " +
                                Path.GetFileName(f) + " asim=" + F2(asim));
                        }
                    }
                    // Equal scores: prefer the file whose artist half actually matches.
                    if (sim > bestSim + 1e-6 ||
                        (Math.Abs(sim - bestSim) <= 1e-6 && asim > bestArtistSim))
                    {
                        bestSim = sim; bestPath = f; bestArtistSim = asim;
                    }
                }
                if (bestPath == null || bestSim < 0.80) return null;
                var doc = Parse(ReadTextSmart(bestPath), "local", title, artist);
                if (doc.Lines.Count == 0 && !doc.Instrumental)
                {
                    Log("  local file has no timed lines (plain text?) " +
                        Path.GetFileName(bestPath) + " sim=" + F2(bestSim));
                    return doc;
                }
                doc.Matched = Path.GetFileNameWithoutExtension(bestPath);
                // A user-supplied file is trusted: no duration sanity check (pass 0 to skip it).
                doc = Sanitize(doc, title, artist, 0);
                Log("  local candidate " + Path.GetFileName(bestPath) + " sim=" + F2(bestSim) + " lines=" + doc.Lines.Count);
                return doc;
            }
            catch { return null; }
        }

        static LyricDoc Pick(string title, string artist, double duration, string skipSrc)
        {
            var local = (skipSrc == "local") ? null : TryLocal(title, artist, duration);
            if (local != null && local.Lines.Count >= 3)
            {
                local.Score = 1.0;
                Log("  take local " + local.Matched + " lines=" + local.Lines.Count);
                return local;
            }
            // A local file that only contains a notice ("纯音乐，请欣赏") is authoritative:
            // the user put it there, so nobody else should be asked.
            LyricDoc localInstr = (local != null && local.Instrumental) ? local : null;

            var prefs = PreferredSources(title);
            var results = new List<SrcResult>();
            var gate = new object();
            var threads = new List<Thread>();
            foreach (string src in prefs)
            {
                if (src == skipSrc) { Log("  skip source " + src + " (user asked for another one)"); continue; }
                string s2 = src;
                var t = new Thread(delegate()
                {
                    SrcResult r = TrySource(s2, title, artist, duration);
                    lock (gate) { results.Add(r); }
                });
                t.IsBackground = true;
                t.Start();
                threads.Add(t);
            }
            if (threads.Count == 0)
            {
                // the user asked for "another source" on every source: start over from scratch
                return Pick(title, artist, duration, null);
            }

            DateTime started = DateTime.Now;
            SrcResult best = null;
            while (best == null)
            {
                lock (gate) { best = BestOf(results); }
                if (best != null) break;
                if ((DateTime.Now - started).TotalMilliseconds > SourceTimeoutMs) break;
                bool alive = false;
                for (int i = 0; i < threads.Count; i++) if (threads[i].IsAlive) alive = true;
                if (!alive) break;
                Thread.Sleep(35);
            }

            if (best != null)
            {
                DateTime until = DateTime.Now.AddMilliseconds(GraceMs);
                while (DateTime.Now < until)
                {
                    SrcResult better;
                    lock (gate) { better = BestOf(results); }
                    if (better != null && better.Effective > best.Effective + 0.02) best = better;
                    bool alive = false;
                    for (int i = 0; i < threads.Count; i++) if (threads[i].IsAlive) alive = true;
                    if (!alive) break;
                    Thread.Sleep(30);
                }
                best.Doc.Score = best.Score;
                Log("  take " + best.Doc.Source + " " + best.Doc.Matched + " score=" + F2(best.Score)
                    + " burst=" + MaxCluster(best.Doc).ToString(CultureInfo.InvariantCulture)
                    + (best.Trad ? " trad=1" : "")
                    + " lines=" + best.Doc.Lines.Count);
                return best.Doc;
            }

            if (localInstr != null)
            {
                localInstr.Score = 1.0;
                Log("  take local " + localInstr.Matched + " instr");
                return localInstr;
            }

            lock (gate)
            {
                LyricDoc instr = null;
                for (int i = 0; i < results.Count; i++) if (results[i].Instr != null) { instr = results[i].Instr; break; }
                return instr;
            }
        }

        // A player can refuse to publish the length of the song it is playing (KuGou does:
        // its timeline is all zeros). The search that finds the lyrics also learns the real
        // length, so keep it per title/artist and let the clock borrow it when needed.
        static readonly Dictionary<string, double> _durSeen = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        static readonly object _durLock = new object();

        static string DurKey(string title, string artist)
        {
            return ((title ?? "").Trim().ToLowerInvariant()) + "|" + ((artist ?? "").Trim().ToLowerInvariant());
        }

        // Kept on disk too: a track usually comes back from the lyric cache, so a fresh process
        // would otherwise forget the length it learned yesterday and the bar would stay scaleless.
        static string DurFile { get { return System.IO.Path.Combine(CacheDir, "durs.txt"); } }
        static bool _durLoaded;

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

        static readonly HashSet<string> _durTried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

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

        // The lyric we last handed to the card, kept only so a player that reports no length
        // can borrow the last timestamp as a rough end. It is a guess and the caller marks it
        // as one; nothing else reads it.
        static string _lastTitle = "";
        static string _lastArtist = "";
        static double _lastEnd = 0.0;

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

        static SrcResult BestOf(List<SrcResult> results)
        {
            SrcResult best = null;
            for (int i = 0; i < results.Count; i++)
            {
                var r = results[i];
                if (!r.Passed) continue;
                if (best == null || r.Effective > best.Effective) best = r;
            }
            return best;
        }

        // Search + fetch inside one source. Stops at the first candidate that survives the
        // "same song" gate AND yields >= 3 lyric lines.
        static SrcResult TrySource(string src, string title, string artist, double duration)
        {
            var res = new SrcResult();
            res.Src = src;
            if (src == "lrclib")
            {
                var lr = TryLrclib(title, artist, duration);
                if (lr != null)
                {
                    lr = Sanitize(lr, title, artist, duration);
                    if (lr.Lines.Count >= 3) { lr.Matched = title + " - " + artist; res.Doc = lr; res.Score = 0.90; }
                    else if (lr.Instrumental) res.Instr = lr;
                }
                return res;
            }

            List<Cand> cands = Search(src, title, artist, duration);
            Cand fallback = null;
            int tried = 0;
            foreach (var c in cands)
            {
                if (tried >= 4) break;
                tried++;
                // One weighted verdict instead of three separate booleans: the old code let a
                // strong title paper over a wrong artist as long as *either* artist or length
                // looked plausible, which is how a same-name song ended up on screen.
                // Tight on purpose: 0.80 of the available signal, and the title itself must be close.
                bool accept = c.Score >= 0.80 && c.TitleSim >= 0.72;
                if (accept && c.Dur > 0) RememberDuration(title, artist, c.Dur);
                if (!accept)
                {
                    Log("  skip " + c.Src + " " + c.Name + " - " + c.Artist
                        + " ts=" + F2(c.TitleSim) + " as=" + F2(c.ArtistSim)
                        + " dd=" + (c.DurSim < 0 ? "na" : F2(c.DurSim))
                        + (c.VersionDiff ? " ver" : "") + " norm=" + F2(c.Score));
                    // Covers and obscure uploads often have no candidate with a matching
                    // artist at all. Remember the best exact-title one so that a total miss
                    // can still fall back to the original song's lyrics instead of nothing.
                    if (c.TitleSim >= 0.98 && (fallback == null || c.Score > fallback.Score))
                        fallback = c;
                    continue;
                }
                var doc = FetchLyric(c);
                if (doc == null) { Log("  nolyr " + c.Src + " " + c.Name); continue; }
                doc = Sanitize(doc, title, artist, duration);
                doc.Matched = c.Name + " - " + c.Artist;
                if (c.InstrName && doc.Lines.Count < 3) doc.Instrumental = true;
                if (doc.Lines.Count >= 3) { res.Doc = doc; res.Score = c.Score; return res; }
                if (doc.Instrumental && res.Instr == null) res.Instr = doc;
                Log("  reject " + c.Src + " " + c.Name + " lines=" + doc.Lines.Count + " instr=" + doc.Instrumental);
            }

            // Nothing looked like the same recording. A cover or a niche upload still plays
            // the same song, so show the exact-title candidate we set aside instead of an
            // empty lyric line. Logged, because this is the one path that can pair a song
            // with a different artist's lyrics.
            if (fallback != null)
            {
                // Last-resort path: skip TTML here. The LRC alone is enough for a cover or a
                // niche upload, and waiting for a second request is exactly the latency that
                // makes a song's first line miss its window.
                var fb = FetchLyric(fallback, true);
                if (fb != null)
                {
                    fb = Sanitize(fb, title, artist, duration);
                    fb.Matched = fallback.Name + " - " + fallback.Artist;
                    if (fb.Lines.Count >= 3)
                    {
                        Log("  fallback exact-title " + fallback.Name + " - " + fallback.Artist
                            + " (no artist match)");
                        res.Doc = fb;
                        res.Score = fallback.Score - 0.15;
                        return res;
                    }
                }
            }
            return res;
        }

        /// <summary>First two stack frames, for the one-line "search fail" log: enough to tell
        /// where a source broke without turning the log into a dump.</summary>
        static string Frames(Exception ex)
        {
            try
            {
                var st = new System.Diagnostics.StackTrace(ex, true);
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < st.FrameCount && i < 2; i++)
                {
                    var fr = st.GetFrame(i);
                    if (fr == null || fr.GetMethod() == null) continue;
                    if (sb.Length > 0) sb.Append(" <- ");
                    sb.Append(fr.GetMethod().Name).Append(':').Append(fr.GetFileLineNumber());
                }
                return sb.ToString();
            }
            catch { return ""; }
        }

        // ---------------- providers: search ----------------

        static List<Cand> SearchRaw(string src, string q, string title, string artist, double duration)
        {
            var outp = new List<Cand>();
            if (src == "kugou")
            {
                // Kugou's search answer mixes encodings per field: the same page can be UTF-8
                // for one song and GB18030 for the next. Both readings are parsed below and the
                // scorer decides - a mojibake title scores ~0 and is dropped, a good one is a
                // source we would otherwise not have. (Until 0.4.8 Chinese titles skipped Kugou
                // entirely, which cost one of four sources on exactly the songs that need them.)
                string url = "https://mobiles.kugou.com/api/v3/search/song?format=json&showtype=1&page=1&pagesize=12&keyword="
                             + Uri.EscapeDataString(q);
                byte[] bytes = GetBytes(url, "https://www.kugou.com/", 6);
                if (bytes == null || bytes.Length == 0) return outp;
                // The same endpoint answers UTF-8 for some songs and GB18030 for others, and a
                // wrong guess turns every title into mojibake that scores 0. Decode both ways and
                // keep whichever reading actually matches what we asked for.
                string asUtf8 = Encoding.UTF8.GetString(bytes);
                string asGbk = null;
                try { asGbk = Encoding.GetEncoding(936).GetString(bytes); }
                catch { }
                AddKugou(outp, asUtf8, title, artist, duration);
                if (outp.Count == 0 && asGbk != null) AddKugou(outp, asGbk, title, artist, duration);
                return outp;
            }

            if (src == "netease")
            {
                string url = "https://music.163.com/api/search/get/web?type=1&limit=12&s=" + Uri.EscapeDataString(q);
                string body = Get(url, null);
                if (string.IsNullOrEmpty(body)) return outp;
                var root = J.Parse(body);
                var songs = root["result"] != null ? root["result"].Arr("songs") : null;
                if (songs == null) return outp;
                foreach (var s in songs)
                {
                    string nm = s.Str("name");
                    var al = s.Arr("artists");
                    string ar = "";
                    if (al != null)
                    {
                        var names = new List<string>();
                        foreach (var a in al) names.Add(a.Str("name"));
                        ar = string.Join(" / ", names.ToArray());
                    }
                    double durMs = s.Num("duration", 0);
                    var c = new Cand();
                    c.Src = "netease";
                    c.Id = ((long)s.Num("id", 0)).ToString(CultureInfo.InvariantCulture);
                    c.Name = nm;
                    c.Artist = ar;
                    c.InstrName = LooksInstrumental(nm);
                    c.Dur = durMs / 1000.0;
                    Score(title, artist, duration, c);
                    if (c.Score >= 0.5) outp.Add(c);
                }
                return outp;
            }

            if (src == "itunes")
            {
                // Apple's public Search API: no key, no auth, one request. It carries the same
                // track length as NetEase to the millisecond (both read the label's delivery),
                // and it knows releases the Chinese catalogues miss - which is exactly the case
                // where our own probe used to give up and fall back to a lyric-timestamp guess.
                string url = "https://itunes.apple.com/search?media=music&entity=song&limit=12&term="
                             + Uri.EscapeDataString(q);
                string body = Get(url, null);
                if (string.IsNullOrEmpty(body)) return outp;
                int ib = body.IndexOf('{');
                if (ib < 0) return outp;
                var root = J.Parse(body.Substring(ib));
                var songs = root != null ? root.Arr("results") : null;
                if (songs == null) return outp;
                // Apple's catalogue carries a lot of covers and karaoke uploads of Chinese
                // titles, and those come with a different running time (a 240 s cover of a
                // 275 s song). An artist name can also arrive romanised ("Chen Li"), so a
                // per-hit score cannot tell the right one from the cover. What does hold up is
                // agreement: the real master is listed several times at the same length, while
                // the wrong uploads each sit at their own. So only accept an exact-title hit
                // when at least two of them agree within 1.5 s - otherwise hand nothing back
                // and let the caller keep its own guess.
                var hits = new List<Cand>();
                foreach (var s in songs)
                {
                    string nm = s.Str("trackName");
                    string ar = s.Str("artistName");
                    double durMs = s.Num("trackTimeMillis", 0);
                    if (string.IsNullOrEmpty(nm) || durMs <= 0) continue;
                    var c = new Cand();
                    c.Src = "itunes";
                    c.Id = ((long)s.Num("trackId", 0)).ToString(CultureInfo.InvariantCulture);
                    c.Name = nm;
                    c.Artist = ar;
                    c.InstrName = LooksInstrumental(nm);
                    c.Dur = durMs / 1000.0;
                    Score(title, artist, duration, c);
                    if (c.TitleSim >= 0.95) hits.Add(c);
                }
                for (int i = 0; i < hits.Count; i++)
                {
                    int agree = 1;
                    for (int j = 0; j < hits.Count; j++)
                    {
                        if (i == j) continue;
                        if (Math.Abs(hits[j].Dur - hits[i].Dur) <= 1.5) agree++;
                    }
                    bool solo = hits.Count == 1 && hits[i].ArtistSim >= 0.5;
                    if (agree >= 2 || solo) outp.Add(hits[i]);
                }
                return outp;
            }

            string qurl = "https://c.y.qq.com/soso/fcgi-bin/client_search_cp?format=json&n=10&w=" + Uri.EscapeDataString(q);
            string qbody = Get(qurl, "https://y.qq.com/");
            if (string.IsNullOrEmpty(qbody)) return outp;
            int kb = qbody.IndexOf('{');
            if (kb < 0) return outp;
            var qroot = J.Parse(qbody.Substring(kb));
            var qsongs = (qroot["data"] != null && qroot["data"]["song"] != null) ? qroot["data"]["song"].Arr("list") : null;
            if (qsongs == null) return outp;
            foreach (var s in qsongs)
            {
                string nm = s.Str("songname");
                var singer = s.Arr("singer");
                string ar = "";
                if (singer != null)
                {
                    var names = new List<string>();
                    foreach (var a in singer) names.Add(a.Str("name"));
                    ar = string.Join(" / ", names.ToArray());
                }
                var c = new Cand();
                c.Src = "qq";
                c.Id = s.Str("songmid");
                c.Name = nm;
                c.Artist = ar;
                c.InstrName = LooksInstrumental(nm);
                c.Dur = s.Num("interval", 0);
                Score(title, artist, duration, c);
                if (c.Score >= 0.5 && !string.IsNullOrEmpty(c.Id)) outp.Add(c);
            }
            return outp;
        }

        static void AddKugou(List<Cand> outp, string body, string title, string artist, double duration)
        {
            if (string.IsNullOrEmpty(body)) return;
            int b = body.IndexOf('{');
            if (b < 0) return;
            J parsed;
            try { parsed = J.Parse(body.Substring(b)); }
            catch { return; }
            if (parsed == null) return;
            var root = parsed;
            var info = (root["data"] != null) ? root["data"].Arr("info") : null;
            if (info == null || info.Count == 0) return;
            foreach (var s in info)
            {
                string nm = s.Str("songname");
                var c = new Cand();
                c.Src = "kugou";
                c.Id = s.Str("hash");
                c.Name = nm;
                c.Artist = s.Str("singername");
                c.InstrName = LooksInstrumental(nm);
                c.Dur = s.Num("duration", 0);
                Score(title, artist, duration, c);
                if (c.Score >= 0.5 && !string.IsNullOrEmpty(c.Id)) outp.Add(c);
            }
            Log("  kugou parse -> " + outp.Count.ToString(CultureInfo.InvariantCulture) +
                (outp.Count > 0 ? " first=" + outp[0].Name + " - " + outp[0].Artist + " d=" + F2(outp[0].Dur) : ""));
        }

        static void SortCands(List<Cand> list)
        {
            list.Sort(delegate (Cand x, Cand y) { return y.Score.CompareTo(x.Score); });
        }

        static List<Cand> Search(string src, string title, string artist, double duration)
        {
            string t = TextUtil.SearchTitle(title);
            var list = new List<Cand>();
            try
            {
                list = SearchRaw(src, (t + " " + artist).Trim(), title, artist, duration);
                SortCands(list);
                if (list.Count == 0 || list[0].Score < 0.85)
                {
                    var more = SearchRaw(src, t, title, artist, duration);
                    foreach (var c in more)
                    {
                        bool dup = false;
                        foreach (var x in list) if (x.Id == c.Id) { dup = true; break; }
                        if (!dup) list.Add(c);
                    }
                    SortCands(list);
                }
                if (list.Count > 0) Log("  " + src + " top " + list[0].Score.ToString("0.00", CultureInfo.InvariantCulture) + " " + list[0].Name + " - " + list[0].Artist + " [" + list.Count + "]");
                else Log("  " + src + " no candidate");
            }
            catch (Exception ex) { Log("  " + src + " search fail " + ex.GetType().Name + " " + ex.Message + " | " + Frames(ex)); }
            return list;
        }

        // ---------------- providers: lyric body ----------------

        static LyricDoc FetchLyric(Cand c, bool quick = false)
        {
            try
            {
                if (c.Src == "netease")
                {
                    // TTML is a candidate, not a shortcut: fetch it alongside the LRC and let
                    // DocScore decide, so a three-line stub in the database cannot displace a
                    // complete LRC just because it is "newer".
                    // Two requests (TTML + LRC) used to run back to back; on a cold first
                    // line that cost a second we did not have. Start TTML on its own thread
                    // and join it before the comparison.
                    LyricDoc tt = null;
                    System.Threading.Thread ttThread = null;
                    if (!quick)
                    {
                        ttThread = new System.Threading.Thread(delegate ()
                        {
                            try { tt = TtmlSource.Fetch(c.Id, "netease"); } catch { }
                        });
                        ttThread.IsBackground = true;
                        ttThread.Start();
                    }

                    string url = "https://music.163.com/api/song/lyric?id=" + c.Id + "&lv=1&tv=-1";
                    string body = Get(url, null);
                    if (ttThread != null) ttThread.Join(2500);
                    if (string.IsNullOrEmpty(body)) return tt;
                    var lj = J.Parse(body);
                    if (body.IndexOf("\"pureMusic\":true", StringComparison.Ordinal) >= 0)
                    {
                        var pm = new LyricDoc();
                        pm.Source = "netease";
                        pm.Instrumental = true;
                        return pm;
                    }
                    string lrc = lj["lrc"] != null ? lj["lrc"].Str("lyric") : null;
                    if (string.IsNullOrEmpty(lrc)) return tt;
                    return Better(tt, Parse(lrc, "netease", c.Name, c.Artist));
                }
                if (c.Src == "kugou")
                {
                    // Two hops: the search endpoint hands out id+accesskey, the download endpoint
                    // returns the LRC as base64 inside JSON.
                    string kw = Uri.EscapeDataString(c.Name + " - " + c.Artist);   // UTF-8, the GBK answer is on the way back
                    string ms = ((int)Math.Round(c.Dur * 1000)).ToString(CultureInfo.InvariantCulture);
                    string s1 = "https://krcs.kugou.com/search?ver=1&man=yes&client=pc&keyword=" + kw +
                                "&duration=" + ms + "&hash=" + Uri.EscapeDataString(c.Id);
                    string b1 = GetFlexible(s1, "https://www.kugou.com/", 6);
                    if (string.IsNullOrEmpty(b1)) return null;
                    var r1 = J.Parse(b1);
                    var cands = r1.Arr("candidates");
                    if (cands == null || cands.Count == 0) return null;
                    string kid = cands[0].Str("id");
                    string key = cands[0].Str("accesskey");
                    if (string.IsNullOrEmpty(kid) || string.IsNullOrEmpty(key)) return null;
                    string s2 = "https://lyrics.kugou.com/download?ver=1&client=pc&fmt=lrc&charset=utf8&id=" +
                                Uri.EscapeDataString(kid) + "&accesskey=" + Uri.EscapeDataString(key);
                    string b2 = GetFlexible(s2, "https://www.kugou.com/", 6);
                    if (string.IsNullOrEmpty(b2)) return null;
                    var r2 = J.Parse(b2);
                    string b64 = r2.Str("content");
                    if (string.IsNullOrEmpty(b64)) return null;
                    string lrc = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                    if (string.IsNullOrEmpty(lrc)) return null;
                    return Parse(lrc, "kugou", c.Name, c.Artist);
                }
                if (c.Src == "qq")
                {
                    // Same database, different folder: it is keyed by the QQ songmid we already
                    // hold, so the QQ copy of TTML costs one request and no lookup. It competes
                    // with the LRC below on DocScore, it does not replace it.
                    LyricDoc tt = null;
                    System.Threading.Thread ttThread = null;
                    if (!quick)
                    {
                        ttThread = new System.Threading.Thread(delegate ()
                        {
                            try { tt = TtmlSource.Fetch(c.Id, "qq"); } catch { }
                        });
                        ttThread.IsBackground = true;
                        ttThread.Start();
                    }

                    string url = "https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?songmid=" + Uri.EscapeDataString(c.Id) + "&format=json&nobase64=1";
                    string body = Get(url, "https://y.qq.com/");
                    if (ttThread != null) ttThread.Join(2500);
                    if (string.IsNullOrEmpty(body)) return tt;
                    int b = body.IndexOf('{');
                    if (b < 0) return null;
                    var lj = J.Parse(body.Substring(b));
                    string lrc = lj.Str("lyric");
                    if (string.IsNullOrEmpty(lrc)) return tt;
                    return Better(tt, Parse(lrc, "qq", c.Name, c.Artist));
                }
            }
            catch (Exception ex) { Log("  lyric fail " + c.Src + " " + ex.GetType().Name); }
            return null;
        }

        /// <summary>Timed lines plus the span they cover. A stub with three lines scores far
        /// below a complete file, which is the whole point of letting TTML compete.</summary>
        static double DocScore(LyricDoc d)
        {
            if (d == null || d.Lines.Count < 3) return -1.0;
            int n = d.Lines.Count;
            double span = d.Lines[n - 1].Time - d.Lines[0].Time;
            if (span < 0) span = 0;
            return Math.Min(n, 200) * 0.01 + Math.Min(span, 600.0) / 600.0 * 0.50;
        }

        /// <summary>Higher score wins; a tie keeps TTML because its timings come from the
        /// audio pass that produced them. Logs the losing side so the choice is visible.</summary>
        static LyricDoc Better(LyricDoc ttml, LyricDoc lrc)
        {
            if (ttml == null || ttml.Lines.Count < 3) return lrc;
            if (lrc == null || lrc.Lines.Count < 3) return ttml;
            double st = DocScore(ttml);
            double sl = DocScore(lrc);
            bool takeTtml = st >= sl;
            Log("  ttml vs lrc ttml=" + F2(st) + "(" + ttml.Lines.Count + ")"
                + " lrc=" + F2(sl) + "(" + lrc.Lines.Count + ") -> " + (takeTtml ? "ttml" : "lrc"));
            return takeTtml ? ttml : lrc;
        }

        static LyricDoc TryLrclib(string title, string artist, double duration)
        {
            try
            {
                string url = "https://lrclib.net/api/get?track_name=" + Uri.EscapeDataString(TextUtil.SearchTitle(title)) +
                             "&artist_name=" + Uri.EscapeDataString(artist);
                if (duration > 20) url += "&duration=" + ((int)Math.Round(duration)).ToString(CultureInfo.InvariantCulture);
                string body = Get(url, null, 6);
                if (string.IsNullOrEmpty(body)) return null;
                var root = J.Parse(body);
                string synced = root.Str("syncedLyrics");
                if (string.IsNullOrEmpty(synced)) synced = root.Str("plainLyrics");
                if (string.IsNullOrEmpty(synced)) return null;
                var doc = Parse(synced, "lrclib", title, artist);
                doc.Matched = root.Str("trackName") + " - " + root.Str("artistName");
                return doc;
            }
            catch (Exception ex)
            {
                // Do not swallow a broken lrclib response: the caller must know this song was
                // not really answered, so it is not cached as "no lyrics" for six hours.
                _netFail = true;
                Log("  lrclib failed " + ex.GetType().Name + " " + title + " - " + artist);
                return null;
            }
        }

        static bool LooksInstrumental(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string s = name.ToLowerInvariant();
            return s.Contains("纯音乐") || s.Contains("纯音") || s.Contains("伴奏")
                || s.Contains("instrumental") || s.Contains("karaoke") || s.Contains("off vocal");
        }

        /// <summary>Version tags that make "the same song" a different recording.</summary>
        /// <summary>Names that admit to being an excerpt of the real song.</summary>
        static readonly Regex FragmentRx = new Regex(
            @"(片段|试听|铃声|tv\s*size|short\s*ver|snippet|preview|edit\s*version)",
            RegexOptions.IgnoreCase);

        static readonly Regex VersionTagRx = new Regex(
            @"(?<![a-z])(live|remix|dj|acoustic|instrumental|karaoke|off vocal|cover|slowed|reverb|nightcore|sped up|concert|remaster(?:ed)?|demo|session)(?![a-z])|\d\.\d+x|(?:伴奏|纯音乐|纯音|铃声|抖音版|女声版|男声版|粤语版|钢琴版|指弹版|演唱会|现场版|现场|音乐节|原声带|变速|倍速|加速版|降速版|慢速|快速|混音|翻唱|cover版|合唱版|3d|环绕|母带|重制)",
            RegexOptions.IgnoreCase);

        static string VersionTags(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var found = new List<string>();
            foreach (Match m in VersionTagRx.Matches(s))
            {
                string t = m.Value.ToLowerInvariant();
                if (!found.Contains(t)) found.Add(t);
            }
            found.Sort(StringComparer.Ordinal);
            return string.Join(",", found.ToArray());
        }

        /// <summary>
        /// Weighted verdict, Lyricify style: title 1, artist 1, duration 1, but only over the
        /// parts both sides actually provide. Duration is a gate, not a tie-breaker: more than
        /// 3.5 s apart is a different recording, unless the title and artist are both exact.
        /// </summary>
        static double Score(string title, string artist, double duration, Cand c)
        {
            // Compare every reasonable form of the two titles and keep the best one.
            double ts = TextUtil.Similar(TextUtil.StripBrackets(title), c.Name);
            double t;
            t = TextUtil.Similar(title, c.Name); if (t > ts) ts = t;
            t = TextUtil.Similar(TextUtil.StripBrackets(title), TextUtil.StripBrackets(c.Name)); if (t > ts) ts = t;
            t = TextUtil.Similar(TextUtil.StripDecorations(TextUtil.StripBrackets(title)),
                                 TextUtil.StripDecorations(TextUtil.StripBrackets(c.Name))); if (t > ts) ts = t;

            // (Live) / (DJ版) / (伴奏) are the usual way a wrong lyric slips in: the base title is
            // identical, so the letters agree, but the recording is a minute longer or shorter.
            string vt = VersionTags(title), vc = VersionTags(c.Name);
            bool verDiff = vt != vc;
            if (verDiff && ts > 0.90) ts *= 0.92;

            // Same bait, milder form: the candidate carries a bracket or a " - tail" that our
            // title does not ("(2025北京卫视跨年之夜现场)", "(0.8x版|Single Version|变速版)").
            // The catalogue sometimes has no plain copy at all, so this is a nudge, not a veto:
            // when the studio lyric is there it wins, when it is not we still get something.
            if (!verDiff && ts > 0.90)
            {
                string plainCand = TextUtil.StripDecorations(TextUtil.StripBrackets(c.Name)).Trim();
                string plainOurs = TextUtil.StripDecorations(TextUtil.StripBrackets(title)).Trim();
                // "稻香 (3D环绕版)" strips down to exactly our title -- that IS the extra case.
                // (The first version of this test had it backwards and let every variant through.)
                bool nameDiffers = !string.Equals(c.Name.Trim(), title.Trim(), StringComparison.OrdinalIgnoreCase);
                bool sameCore = string.Equals(plainCand, plainOurs, StringComparison.OrdinalIgnoreCase)
                                || TextUtil.Similar(plainCand, plainOurs) > 0.95;
                if (nameDiffers && sameCore) ts *= 0.90;
            }

            double asim = TextUtil.ArtistSimilar(artist, c.Artist);

            bool bothKnown = duration > 20 && c.Dur > 20;
            double dsim = -1;
            double gap = 0;
            if (bothKnown)
            {
                gap = Math.Abs(duration - c.Dur);
                if (gap <= 0.3) dsim = 1.0;
                else if (gap < 0.7) dsim = 0.9;
                else if (gap < 1.5) dsim = 0.75;
                else if (gap < 3.5) dsim = 0.45;
                else dsim = 0.0;
            }

            c.TitleSim = ts;
            c.ArtistSim = asim;
            c.DurSim = dsim;
            c.VersionDiff = verDiff;

            // Some catalogues call it what it is: 片段 / 试听 / "TV size" / "short ver". The
            // length is often missing there, so the name is the only tell.
            if (FragmentRx.IsMatch(c.Name) || FragmentRx.IsMatch(c.Artist))
            {
                Log("  skip fragment name " + c.Src + " " + c.Name + " - " + c.Artist);
                c.Score = 0;
                return 0;
            }

            // A 30-second preview or a ringtone is never the lyric we want: its title matches
            // perfectly and its length tells the truth, which is exactly the trap.
            if (c.Dur > 0 && c.Dur < 60)
            {
                Log("  skip preview " + c.Src + " " + c.Name + " - " + c.Artist + " dur=" + ((int)c.Dur));
                c.Score = 0;
                return 0;
            }

            double wsum = 2.0 + (bothKnown ? 1.0 : 0.0);
            double raw = ts + asim + (bothKnown ? dsim : 0.0);
            c.Score = raw / wsum;

            // A cover or a live cut is often a minute away from the studio take. Refuse it
            // outright rather than show lyrics that drift, unless both title and artist are
            // essentially identical (a re-upload of the same recording).
            if (bothKnown && dsim == 0.0 && !(ts >= 0.98 && asim >= 0.85)) c.Score = 0;
            // "晴天" vs "晴天 (Live)": letters agree, the recording does not. Length decides;
            // when no length is known, at least stay under the accept line.
            if (verDiff)
            {
                if (bothKnown && gap > 1.5) c.Score = 0;
                else if (!bothKnown && c.Score > 0.78) c.Score = 0.78;
            }
            return c.Score;
        }

        static string Get(string url, string referer)
        {
            return Get(url, referer, 4);
        }

        /// <summary>
        /// One HTTP request, retried once on a transport error. A single blip used to poison the
        /// whole lookup: the card then cached "no lyrics" for six hours although the sources had
        /// the song. Decoding is left to the callers, which disagree about the encoding.
        /// </summary>
        static byte[] GetBytes(string url, string referer, int timeoutSeconds)
        {
            // Steam++ and similar game accelerators install themselves as the system proxy and
            // only tunnel their own domains. music.163.com then hangs until the timeout while a
            // direct connection answers in ~200 ms, so NetEase used to be dead for every song
            // whenever an accelerator was running. Give NetEase one direct attempt after the
            // proxied attempt fails; other sources keep the normal one-retry behaviour.
            bool direct = IsNeteaseHost(url);
            int retries = 0;
            if (HostBackedOff(url))
            {
                // The host told us "come back later" a moment ago; asking again would only add
                // another 429 and another stack of transient noise to the log.
                _netFail = true;
                return null;
            }
            for (;;)
            {
                try
                {
                    Net.EnsureTls();
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36";
                    req.Headers.Add("Accept-Language", "zh-CN,zh;q=0.9,en;q=0.8");
                    if (!string.IsNullOrEmpty(referer)) req.Referer = referer;
                    req.Timeout = timeoutSeconds * 1000;
                    req.ReadWriteTimeout = timeoutSeconds * 1000;
                    if (direct) req.Proxy = null;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var ms = new System.IO.MemoryStream())
                    {
                        using (var st = resp.GetResponseStream()) st.CopyTo(ms);
                        ClearHostStrike(url);
                        return ms.ToArray();
                    }
                }
                catch (Exception ex)
                {
                    var we = ex as WebException;
                    bool protocol = we != null && we.Status == WebExceptionStatus.ProtocolError;
                    // A 404/410 is an answer ("this source does not have it"), not a broken
                    // network, so it may be cached. Everything else that is still an HTTP status
                    // - 403 (referer/risk control), 429 (rate limit), 5xx - means "try later":
                    // mark the lookup transient and back the host off, or the negative cache
                    // turns a rate limit into six hours of "no lyrics".
                    if (protocol)
                    {
                        int code = 0;
                        try { code = (int)((HttpWebResponse)we.Response).StatusCode; } catch { }
                        if (code == 404 || code == 410)
                        {
                            Log("  http " + code + " (no result) " + HostOf(url));
                            return null;
                        }
                        MarkHostStrike(url, "http " + (code > 0 ? code.ToString() : "status"));
                        Log("  http " + (code > 0 ? code.ToString() : "status") + " (retry later) " + url);
                        return null;
                    }
                    if (IsNeteaseHost(url) && direct)
                    {
                        direct = false;
                        Log("  http netease proxy retry after " + ex.GetType().Name + " " + url);
                        System.Threading.Thread.Sleep(100);
                        continue;
                    }
                    if (retries == 0)
                    {
                        retries = 1;
                        Log("  http retry after " + ex.GetType().Name + " " + url);
                        System.Threading.Thread.Sleep(250);
                        continue;
                    }
                    MarkHostStrike(url, ex.GetType().Name);
                    Log("  http fail " + ex.GetType().Name + " " + url);
                    return null;
                }
            }
        }

        static bool IsNeteaseHost(string url)
        {
            try { return new Uri(url).Host.EndsWith("music.163.com", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        /// <summary>Kugou answers in GB18030, other sources in UTF-8: keep the reading that fits.</summary>
        static string GetFlexible(string url, string referer, int timeoutSeconds)
        {
            byte[] bytes = GetBytes(url, referer, timeoutSeconds);
            if (bytes == null || bytes.Length == 0) return null;
            string gb;
            try { gb = Encoding.GetEncoding(936).GetString(bytes); }
            catch { gb = null; }
            string utf = Encoding.UTF8.GetString(bytes);
            if (gb == null) return utf;
            return CountBroken(gb) <= CountBroken(utf) ? gb : utf;
        }

        /// <summary>Percent-encode as GB18030: Kugou decodes its query as GBK, not UTF-8.</summary>
        static string EscapeGbk(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            byte[] bytes = Encoding.GetEncoding(936).GetBytes(text);
            var sb = new StringBuilder();
            foreach (byte b in bytes)
            {
                if ((b >= '0' && b <= '9') || (b >= 'A' && b <= 'Z') || (b >= 'a' && b <= 'z')
                    || b == '-' || b == '_' || b == '.' || b == '~')
                    sb.Append((char)b);
                else
                    sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        static int CountBroken(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int n = 0;
            foreach (char c in s) if (c == '\uFFFD') n++;
            return n;
        }

        /// <summary>Plain text fetch for the TTML source (same TLS/UA/timeout rules as the providers).</summary>
        internal static string FetchText(string url, int timeoutSeconds)
        {
            return Get(url, null, timeoutSeconds);
        }

        static string Get(string url, string referer, int timeoutSeconds)
        {
            byte[] bytes = GetBytes(url, referer, timeoutSeconds);
            if (bytes == null) return null;
            using (var sr = new StreamReader(new System.IO.MemoryStream(bytes), Encoding.UTF8, true))
                return sr.ReadToEnd();
        }
    }
}
