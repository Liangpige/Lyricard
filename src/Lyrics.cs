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
        static readonly object LogLock = new object();
        const long LogMaxBytes = 5L * 1024 * 1024;   // rotate once at 5 MB
        const string LogRotated = "amc.log.1";

        // Log lines end up pasted into public issues, so knock out the machine layout
        // (drive paths, user folder, addresses) before they hit the disk.
        static readonly Regex UserPathRx = new Regex(@"[A-Za-z]:\\Users\\[^\\\s""'<>|]+", RegexOptions.Compiled);
        static readonly Regex EmailRx = new Regex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.Compiled);
        static readonly Regex DrivePathRx = new Regex(@"[A-Za-z]:\\(?:[^\s\\""<>|:*?;,)]+\\)*[^\s\\""<>|:*?;,)]+", RegexOptions.Compiled);




        static readonly Regex TimeRx = new Regex(@"\[(\d{1,3}):(\d{1,2})(?:[\\.:](\d{1,3}))?\]", RegexOptions.Compiled);
        static readonly Regex MetaRx = new Regex("^[\\w\\s\\.\\-]{0,20}?(作词|作詞|作曲|编曲|編曲|制作人|制作|混音|母带|录音|监制|出品|企划|企劃|策划|策劃|统筹|統籌|推广|推廣|视觉|視覺|设计|設計|音频编辑|音頻編輯|合唱编写|合唱編寫|童声|童聲|人声|人聲|配唱|发行|發行|导演|導演|词|詞|曲|演唱|原唱|和声|吉他|贝斯|鼓|键盘|弦乐|OP|SP|Lyrics?|Lyricist|Song|Composed|Composer|Arranged|Produced|Producer|Written|Mixed|Mastered|Performed|Vocals|Guitar|Bass|Drums|Piano|Strings)\\s*[:：]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        // trailing credit blocks that show up as the last "line" of an LRC file
        static readonly Regex CreditRx = new Regex("(recorded (at|by)|engineered|published by|under license|courtesy of|released on|label\\s*[:：]|℗|©)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex CreditWordRx = new Regex("(作词|作詞|作曲|编曲|編曲|制作|混音|母带|录音|监制|出品|企划|企劃|策划|策劃|统筹|統籌|推广|推廣|视觉|視覺|设计|設計|音频编辑|音頻編輯|合唱编写|合唱編寫|童声|童聲|人声|人聲|配唱|发行|發行|导演|導演|演唱|和声|吉他|贝斯|弦乐|鼓|键盘|词|詞|曲|Album|Label|Copyright|Vocals|Guitar|Bass|Drums|Timpani|Gong|Piano|Strings|Percussion|Engineer|Producer|Composed|Arranged|Written|Performed|Mixed|Mastered|Lyrics)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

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






        public static string CacheDir { get { return LyricCache.Dir; } }


        // Set by the "换一个歌词源" menu item: one-shot, ignored after this call.
        public static string SkipSource;
        // Set by Config when the user turns on extra lyric rows. Old cache entries without
        // #extra=1 get one network re-search; fresh entries always carry the marker.
        public static bool ExtraWanted;
        // Set by Config when placeholder translations should show the original line.
        // Caches written before #extra=2 already dropped placeholder extras, so they get
        // one network re-search when this switch is on.
        public static bool PlaceholderWanted;
        // Set by Config when translations identical to the original line should show.
        // Caches written before #extra=3 already dropped those extras, so they get one
        // network re-search when this switch is on.
        public static bool SameTextWanted;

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

        // Provider titles often label an instrumental release only in brackets, e.g.
        // "December Will Shine (Instrumental)" or "晴天（伴奏）". Those tracks have no sung
        // lyrics by definition; asking the text sources tends to return a namesake vocal
        // version instead. Keep the Latin markers qualifier-shaped so a real song whose
        // title merely contains "Instrumental" is not swallowed by this shortcut.
        static readonly Regex InstrumentalTitleRx = new Regex(
            @"[\(（\[【]\s*(?:instrumental|off[\s\-]?vocal|karaoke|inst\.?)\b[^）\)\]】]*[）\)\]】]",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        static bool TitleIsInstrumental(string title)
        {
            if (string.IsNullOrEmpty(title)) return false;
            if (title.IndexOf("纯音乐", StringComparison.Ordinal) >= 0) return true;
            if (title.IndexOf("純音樂", StringComparison.Ordinal) >= 0) return true;
            if (title.IndexOf("纯音", StringComparison.Ordinal) >= 0) return true;
            if (title.IndexOf("純音", StringComparison.Ordinal) >= 0) return true;
            if (title.IndexOf("伴奏", StringComparison.Ordinal) >= 0) return true;
            return InstrumentalTitleRx.IsMatch(title);
        }







        public LyricDoc Get(string title, string artist, double duration, bool force, string album = null)
        {
            string skipSrc = SkipSource;
            SkipSource = null;
            _netFail = false;
            // "another source" while the local folder was serving: don't persist the result,
            // otherwise the network copy would shadow the user's own file forever.
            bool skipLocal = (skipSrc == "local");
            string key = KeyFor(title, artist, duration);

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

            // Local files are authoritative and were already given the first chance above.
            // A pure-instrumental title needs no lookup at all; doing one before the cache
            // also hides a wrong same-title vocal that an older release may have cached.
            if (TitleIsInstrumental(title))
            {
                var ins = new LyricDoc();
                ins.Source = "title";
                ins.Matched = title;
                ins.Instrumental = true;
                Log("  instrumental title -> no lookup: " + title);
                return ins;
            }

            if (!force)
            {
                string cached = LyricCache.ReadLrc(key);
                if (cached != null)
                {
                    try
                    {
                        var doc = Parse(cached, key);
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
                            else if (!localFile && ExtraWanted && !doc.ExtraChecked && _extraRetried.Add(key))
                            {
                                Log("  cache extra " + key + " -> searching again");
                            }
                            else if (!localFile && ExtraWanted && PlaceholderWanted &&
                                doc.ExtraFormat < 2 && _extraRetried.Add(key))
                            {
                                Log("  cache placeholder " + key + " -> searching again");
                            }
                            else if (!localFile && ExtraWanted && SameTextWanted &&
                                doc.ExtraFormat < 3 && _sameRetried.Add(key))
                            {
                                Log("  cache same translation " + key + " -> searching again");
                            }
                            else if (localFile || doc.Score >= 0.80) { RememberDoc(title, artist, doc); return doc; }
                            else Log("  cache stale " + key + " score=" + doc.Score.ToString("0.###", CultureInfo.InvariantCulture) + " -> searching again");
                        }
                    }
                    catch { }
                }
                // A marker is only good while it is fresh; an expired one just means "ask again".
                if (LyricCache.MissFresh(key)) return null;
            }

            var found = Pick(title, artist, duration, skipSrc, album);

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
                    if (!skipLocal) LyricCache.WriteLrc(key, FormatLrc(found));
                    LyricCache.ClearMiss(key);
                    RememberDoc(title, artist, found);
                    return found;
                }
                // Only remember a real answer. If the sources died on the wire, the next tick
                // (or the next play of this song) deserves another try instead of six hours of
                // "no lyrics available".
                if (!_netFail) LyricCache.WriteMiss(key);
                else Log("  no negative cache (network failure) " + key);
            }
            catch { }
            return null;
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







        // How far apart the original and its translation may sit and still count as one
        // sung line. Translators key the translation to the moment the line ends, so the
        // gap is routinely 1.5-3 s; anything wider starts merging real lines.
        const double PairWindow = 5.0;

        // Two rows closer than this are the same stamp: an original and its translation are
        // written by the same generator, sometimes a hundredth of a second apart.
        const double DupWindow = 0.05;





        // ---------------- selection ----------------



        /// <summary>Keys whose cached Traditional copy already got one re-search this run.</summary>
        static readonly HashSet<string> _tradRetried = new HashSet<string>();
        static readonly HashSet<string> _extraRetried = new HashSet<string>();
        static readonly HashSet<string> _sameRetried = new HashSet<string>();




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






        static LyricDoc Pick(string title, string artist, double duration, string skipSrc, string album = null)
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
            // The race itself (parallel launch, earliest passing copy, grace window, best copy
            // by Effective score) lives in LyricResolver so it can be tested without a network.
            // TrySource stays here: it is the per-source protocol, not scheduling.
            List<SrcResult> results;
            int started;
            SrcResult best = LyricResolver.Race(prefs, skipSrc,
                delegate(string src) { return TrySource(src, title, artist, duration, album); },
                Log, out started, out results);
            if (started == 0)
            {
                // the user asked for "another source" on every source: start over from scratch
                return Pick(title, artist, duration, null, album);
            }

            if (best != null)
            {
                // The winning sheet supplies the sung lines, but another source may have the
                // translation/romanization for those same lines (KuGou has no translation
                // endpoint, QQ does). Merge extras from every other passing source; Merge
                // pairs by close time and matching text, so mismatched sheets do not cross over.
                for (int ri = 0; ri < results.Count; ri++)
                {
                    SrcResult other = results[ri];
                    if (other == null || other.Doc == null || other.Doc == best.Doc) continue;
                    int copied = LyricExtraSource.Merge(best.Doc, other.Doc);
                    if (copied > 0)
                        Log("  extras merged from " + other.Src + " copied=" + copied.ToString(CultureInfo.InvariantCulture));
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

            LyricDoc instr = null;
            for (int i = 0; i < results.Count; i++) if (results[i].Instr != null) { instr = results[i].Instr; break; }
            return instr;
        }

        // A player can refuse to publish the length of the song it is playing (KuGou does:
        // its timeline is all zeros). The search that finds the lyrics also learns the real
        // length, so keep it per title/artist and let the clock borrow it when needed.
        static readonly Dictionary<string, double> _durSeen = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        static readonly object _durLock = new object();


        static bool _durLoaded;




        static readonly HashSet<string> _durTried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);


        // The lyric we last handed to the card, kept only so a player that reports no length
        // can borrow the last timestamp as a rough end. It is a guess and the caller marks it
        // as one; nothing else reads it.
        static string _lastTitle = "";
        static string _lastArtist = "";
        static double _lastEnd = 0.0;







        // ---------------- providers: search ----------------





        // ---------------- providers: lyric body ----------------






        /// <summary>Version tags that make "the same song" a different recording.</summary>
        /// <summary>Names that admit to being an excerpt of the real song.</summary>
        static readonly Regex FragmentRx = new Regex(
            @"(片段|试听|铃声|tv\s*size|short\s*ver|snippet|preview|edit\s*version)",
            RegexOptions.IgnoreCase);

        static readonly Regex VersionTagRx = new Regex(
            @"(?<![a-z])(live|remix|dj|acoustic|instrumental|karaoke|off vocal|cover|slowed|reverb|nightcore|sped up|concert|remaster(?:ed)?|demo|session)(?![a-z])|\d\.\d+x|(?:伴奏|纯音乐|纯音|铃声|抖音版|女声版|男声版|粤语版|钢琴版|指弹版|演唱会|现场版|现场|音乐节|原声带|变速|倍速|加速版|降速版|慢速|快速|混音|翻唱|cover版|合唱版|3d|环绕|母带|重制)",
            RegexOptions.IgnoreCase);



        static string Get(string url, string referer)
        {
            return Get(url, referer, 4);
        }







    }
}
