using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Net;

namespace Amc
{
    /// <summary>
    /// KuGou's own play position, read from the ini file it keeps rewriting.
    ///
    /// KuGou draws its whole UI with Skia: it has no debug port, its accessibility tree is
    /// empty and the media session it publishes carries a title and nothing else (position
    /// and duration stay at zero, and it often says "paused" while it is audibly playing).
    /// What it does do is write the real position into %APPDATA%\Kugou8\Kugou.ini roughly
    /// every 30 seconds, as milliseconds, next to the song name.
    ///
    /// So the file is an anchor, not a clock: the caller adds the time elapsed since the
    /// file was last written and the ~3 s the window itself trails behind. Two things this
    /// class deliberately does not do: it never guesses the play state from how fresh the
    /// file is (a paused player simply stops writing while the clock keeps running), and it
    /// never caches a reading from a file older than <see cref="MaxAge"/> seconds.
    /// </summary>
    public static class KugouState
    {
        /// <summary>A position written longer ago than this says nothing about now.</summary>
        public const double MaxAge = 40.0;

        /// <summary>
        /// Extra seconds added on top of the file value. Measured 2026-12-01: it is zero.
        /// KuGou writes the position it is at right now, so "pos + age" already equals the
        /// live position - consecutive writes thirty seconds apart differ by thirty seconds
        /// of audio. The old value of 3.0 came from watching the window's own clock and
        /// assuming the file lagged it; it does not, and the surplus pushed every lyric
        /// three seconds early for the rest of the song (the first anchor lands about
        /// half a minute in, which is why the opening lines looked right).
        /// </summary>
        public const double UILag = 0.0;

        const string Section = "PlaybackState";
        const string PosKey = "LastPlayingSongPos";
        const string TitleKey = "LastPlayingTitleName";
        const string HashKey = "LastPlayingSongHash";

        static readonly string[] Names = { @"Kugou8\Kugou.ini", @"KuGou8\Kugou.ini" };

        static string _path;
        static bool _pathTried;
        static DateTime _stamp;
        static long _length = -1;
        static double _pos;
        static string _title = "";
        static string _hash = "";
        static bool _ok;

        // One entry is enough: the same song is the one being asked about, and a
        // re-query only costs one request when the track does change.
        static string _durHash;
        static double _durSec;
        static DateTime _durAt;
        static string _durPending = "";

        /// <summary>Full path of the ini we are reading, or null when KuGou never ran here.</summary>
        public static string IniPath()
        {
            if (_pathTried) return _path;
            _pathTried = true;
            string[] roots = { Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                               Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) };
            for (int i = 0; i < roots.Length && _path == null; i++)
            {
                if (string.IsNullOrEmpty(roots[i])) continue;
                for (int j = 0; j < Names.Length; j++)
                {
                    try
                    {
                        string p = Path.Combine(roots[i], Names[j]);
                        if (File.Exists(p)) { _path = p; break; }
                    }
                    catch { }
                }
            }
            return _path;
        }

        /// <summary>
        /// Last position KuGou wrote, plus how old that reading is. Returns false when the
        /// file is missing, unreadable, has no PlaybackState, or the value is stale.
        /// </summary>
        public static bool TryRead(out double posSeconds, out double ageSeconds, out string titleName)
        {
            return TryRead(out posSeconds, out ageSeconds, out titleName, false);
        }

        /// <summary>
        /// Same read, but <paramref name="allowStale"/> keeps a file that has not been touched for
        /// a while. KuGou only rewrites it on change, so a paused player leaves the file hours old;
        /// the number in it is still the position it stopped at, which is exactly what a paused
        /// card should show. Never extrapolate from a stale read - only take it as-is.
        /// </summary>
        public static bool TryRead(out double posSeconds, out double ageSeconds, out string titleName, bool allowStale)
        {
            posSeconds = 0;
            ageSeconds = 0;
            titleName = "";
            string path = IniPath();
            if (path == null) return false;

            DateTime stamp;
            long length;
            try
            {
                var fi = new FileInfo(path);
                stamp = fi.LastWriteTime;
                length = fi.Length;
                ageSeconds = Math.Max(0.0, (DateTime.Now - stamp).TotalSeconds);
                if (ageSeconds > MaxAge && !allowStale) return false;   // too old to place the bar
                if (stamp == _stamp && length == _length && _ok)
                {
                    posSeconds = _pos;
                    titleName = _title;
                    return true;
                }
                byte[] raw = File.ReadAllBytes(path);
                string text = Decode(raw);
                double ms;
                string hash;
                if (!Parse(text, out ms, out titleName, out hash)) { _ok = false; return false; }
                _stamp = stamp;
                _length = length;
                _pos = ms / 1000.0;
                _title = titleName;
                _hash = hash;
                _ok = true;
                posSeconds = _pos;
                return true;
            }
            catch
            {
                _ok = false;
                return false;
            }
        }

        /// <summary>
        /// Write time of the reading returned by <see cref="TryRead"/>. The caller compares it
        /// between ticks: a value that has not changed carries no new information, and planting
        /// it again would drag the bar backwards by the time we already ran on our own clock.
        /// </summary>
        public static DateTime Stamp
        {
            get { return _stamp; }
        }

        /// <summary>The song hash the player last wrote (empty when the file was cleared).</summary>
        public static string Hash
        {
            get { return _hash; }
        }

        /// <summary>
        /// Exact length in seconds for a KuGou song hash.
        ///
        /// KuGou never publishes a duration through the system media session, and its ini has
        /// no length key either, so the caller used to guess from the last lyric timestamp.
        /// The player's own catalogue endpoint answers the same question by hash, which is the
        /// one identifier the ini does give us - no title matching, no version guessing. Cached
        /// for half an hour: a track that is asked about twice costs one request.
        /// </summary>
        public static double DurationByHash(string hash)
        {
            if (string.IsNullOrEmpty(hash) || hash.Length != 32) return 0.0;
            if (_durHash == hash && (DateTime.Now - _durAt).TotalMinutes < 30.0) return _durSec;
            // Never block the poll thread on HTTP: kick one background lookup per hash and let
            // the next tick read the cached answer. The bar simply has no scale for a moment.
            if (_durPending != hash)
            {
                _durPending = hash;
                string ask = hash;
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    double s = LookupHash(ask);
                    if (s > 1.0)
                    {
                        _durHash = ask;
                        _durSec = s;
                        _durAt = DateTime.Now;
                    }
                    _durPending = "";
                });
            }
            return 0.0;
        }

        static double LookupHash(string hash)
        {
            try
            {
                Net.EnsureTls();
                string url = "https://m.kugou.com/app/i/getSongInfo.php?cmd=playInfo&hash=" + hash.ToLowerInvariant();
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36";
                req.Timeout = 4000;
                req.ReadWriteTimeout = 4000;
                using (var resp = req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    J root = J.Parse(sr.ReadToEnd());
                    if (root == null) return 0.0;
                    J len = root["timeLength"];
                    if (len == null || len.Kind != J.K.Num || len.N <= 1.0) return 0.0;
                    return len.N;
                }
            }
            catch
            {
                // No network, blocked, or the endpoint changed: the caller falls back to the
                // lyric-derived estimate, which is why this returns zero instead of throwing.
                return 0.0;
            }
        }

        /// <summary>Forgets the cached reading (used when a test rewrites the file).</summary>
        public static void Forget()
        {
            _stamp = DateTime.MinValue;
            _length = -1;
            _ok = false;
            _pathTried = false;
            _path = null;
        }

        /// <summary>
        /// The file keeps "artist - title"; the session title is just the title. Compare the
        /// tail after the last " - " so a different window's song never lands on this card.
        /// An empty session title is accepted (nothing to contradict).
        /// </summary>
        public static bool TitleMatches(string fileTitle, string sessionTitle)
        {
            if (string.IsNullOrEmpty(fileTitle)) return false;
            if (string.IsNullOrEmpty(sessionTitle)) return true;
            string tail = fileTitle;
            int cut = fileTitle.LastIndexOf(" - ", StringComparison.Ordinal);
            if (cut >= 0) tail = fileTitle.Substring(cut + 3);
            return Norm(tail) == Norm(sessionTitle);
        }

        static string Norm(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (char.IsWhiteSpace(ch)) continue;
                sb.Append(char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }

        static string Decode(byte[] raw)
        {
            if (raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE)
                return Encoding.Unicode.GetString(raw, 2, raw.Length - 2);
            if (raw.Length >= 2 && raw[0] == 0xFE && raw[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(raw, 2, raw.Length - 2);
            if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
                return Encoding.UTF8.GetString(raw, 3, raw.Length - 3);
            try { return new UTF8Encoding(false, true).GetString(raw); }
            catch { return Encoding.GetEncoding(936).GetString(raw); }
        }

        static bool Parse(string text, out double ms, out string titleName, out string hash)
        {
            ms = 0;
            titleName = "";
            hash = "";
            bool inSection = false;
            bool gotPos = false;
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                if (line[0] == '[')
                {
                    inSection = line.Equals("[" + Section + "]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!inSection) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim();
                string val = line.Substring(eq + 1).Trim();
                if (key.Equals(PosKey, StringComparison.OrdinalIgnoreCase))
                {
                    double parsed;
                    if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) && parsed >= 0)
                    {
                        ms = parsed;
                        gotPos = true;
                    }
                }
                else if (key.Equals(TitleKey, StringComparison.OrdinalIgnoreCase))
                {
                    titleName = val;
                }
                else if (key.Equals(HashKey, StringComparison.OrdinalIgnoreCase))
                {
                    hash = val;
                }
            }
            return gotPos;
        }
    }
}
