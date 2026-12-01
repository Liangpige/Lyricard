using System;
using System.Globalization;
using System.IO;
using System.Text;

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

        /// <summary>The player window trails the value written to disk by about three seconds.</summary>
        public const double UILag = 3.0;

        const string Section = "PlaybackState";
        const string PosKey = "LastPlayingSongPos";
        const string TitleKey = "LastPlayingTitleName";

        static readonly string[] Names = { @"Kugou8\Kugou.ini", @"KuGou8\Kugou.ini" };

        static string _path;
        static bool _pathTried;
        static DateTime _stamp;
        static long _length = -1;
        static double _pos;
        static string _title = "";
        static bool _ok;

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
                if (ageSeconds > MaxAge) return false;      // too old to place the bar
                if (stamp == _stamp && length == _length && _ok)
                {
                    posSeconds = _pos;
                    titleName = _title;
                    return true;
                }
                byte[] raw = File.ReadAllBytes(path);
                string text = Decode(raw);
                double ms;
                if (!Parse(text, out ms, out titleName)) { _ok = false; return false; }
                _stamp = stamp;
                _length = length;
                _pos = ms / 1000.0;
                _title = titleName;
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

        static bool Parse(string text, out double ms, out string titleName)
        {
            ms = 0;
            titleName = "";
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
            }
            return gotPos;
        }
    }
}
