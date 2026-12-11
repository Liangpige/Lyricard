using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;

namespace Amc
{
    /// <summary>
    /// The one thing still read from KuGou's ini: the hash of the song it is playing.
    ///
    /// KuGou draws its whole UI with Skia - no debug port, an empty accessibility tree, and a
    /// media session that carries a title and nothing else - but its own catalogue answers a
    /// hash with an exact timeLength, and the hash is the one identifier its ini does expose.
    ///
    /// The position used to be read from the same file too. That was removed on 2026-12-11:
    /// KuGou rewrites the ini non-atomically, so a single unreadable poll used to hand the
    /// track to the generic seek detector and the lyrics jumped back to "waiting" on the first
    /// line. The position is now our own clock and nothing else (docs/clock-and-position.md).
    /// </summary>
    public static class KugouState
    {
        const string Section = "PlaybackState";
        const string HashKey = "LastPlayingSongHash";

        static readonly string[] Names = { @"Kugou8\Kugou.ini", @"KuGou8\Kugou.ini" };

        static string _path;
        static bool _pathTried;
        static DateTime _stamp;
        static long _length = -1;
        static string _hash = "";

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
        /// Hash of the song KuGou last wrote. Returns false when the file is missing,
        /// unreadable, or has no PlaybackState. Never throws.
        /// </summary>
        public static bool TryHash(out string hash)
        {
            hash = null;
            string path = IniPath();
            if (path == null) return false;
            try
            {
                var fi = new FileInfo(path);
                DateTime stamp = fi.LastWriteTime;
                long length = fi.Length;
                if (stamp == _stamp && length == _length)
                {
                    if (string.IsNullOrEmpty(_hash)) return false;
                    hash = _hash;
                    return true;
                }
                string text = Decode(File.ReadAllBytes(path));
                string h = ParseHash(text);
                _stamp = stamp;
                _length = length;
                _hash = h;
                if (string.IsNullOrEmpty(h)) return false;
                hash = h;
                return true;
            }
            catch
            {
                // A half-written file (KuGou rewrites it about every thirty seconds) simply
                // means "no hash this tick"; the caller already has a fallback for no length.
                return false;
            }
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

        /// <summary>Reads [PlaybackState] LastPlayingSongHash; empty when absent.</summary>
        static string ParseHash(string text)
        {
            bool inSection = false;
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
                if (key.Equals(HashKey, StringComparison.OrdinalIgnoreCase))
                    return line.Substring(eq + 1).Trim();
            }
            return "";
        }
    }
}
