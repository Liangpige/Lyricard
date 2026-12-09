// LyricCache: everything the app knows about the network lyric cache folder.
//
// The folder is `data\lyrics` and holds two kinds of file with the same key:
//   <key>.lrc   a saved answer (the card's own format, `#src=` header included)
//   <key>.miss  "asked, nothing there" marker, good for six hours
// The user's own `data\lrc` is a different folder and is never touched from here.
//
// Why this lives in its own class: the cache is the one part of lyric handling that can be
// tested without a network, a player or a window - it is just files, keys and ages. Keeping it
// separate also means the resolver's orchestration can be read without the file plumbing in
// the middle. Callers keep using the LyricService facades (CacheDir / ClearCache / ...) so the
// public surface did not move.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Amc
{
    internal static class LyricCache
    {
        // The "no lyrics" marker is trusted for this long. Six hours was chosen back when a
        // failed lookup was indistinguishable from a real miss; it is kept so that a song that
        // truly has no lyrics does not get asked again on every play.
        public const double MissFreshHours = 6.0;

        // Tests point this at a scratch folder; production leaves it null.
        static string _dirOverride;

        public static string Dir
        {
            get
            {
                if (!string.IsNullOrEmpty(_dirOverride)) return _dirOverride;
                string d = Path.Combine(Config.Dir, "lyrics");
                try { if (!Directory.Exists(d)) Directory.CreateDirectory(d); }
                catch { return Config.Dir; }
                return d;
            }
        }

        public static void UseDirForTests(string dir) { _dirOverride = dir; }

        public static string LrcPath(string key) { return Path.Combine(Dir, key + ".lrc"); }
        public static string MissPath(string key) { return Path.Combine(Dir, key + ".miss"); }

        // Key = cleaned title | cleaned artist | duration bucket, hashed to 16 hex chars.
        // The 5 second bucket is deliberate: players report durations that wobble by a second
        // or two between polls, and a finer bucket would miss the cache on every replay.
        public static string KeyFor(string title, string artist, double dur)
        {
            string k = TextUtil.Clean(title) + "|" + TextUtil.Clean(artist) + "|" +
                       ((int)(dur / 5)).ToString(CultureInfo.InvariantCulture);
            using (var md5 = MD5.Create())
            {
                byte[] h = md5.ComputeHash(Encoding.UTF8.GetBytes(k));
                var sb = new StringBuilder();
                for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        // ---- answers -------------------------------------------------------------------

        public static string ReadLrc(string key)
        {
            try
            {
                string f = LrcPath(key);
                if (!File.Exists(f)) return null;
                return File.ReadAllText(f, Encoding.UTF8);
            }
            catch { return null; }
        }

        public static void WriteLrc(string key, string text)
        {
            try { File.WriteAllText(LrcPath(key), text, Encoding.UTF8); }
            catch { }
        }

        // ---- "no lyrics" markers -------------------------------------------------------

        public static void WriteMiss(string key)
        {
            try { File.WriteAllText(MissPath(key), DateTime.Now.ToString("o")); }
            catch { }
        }

        public static bool MissFresh(string key)
        {
            try
            {
                string f = MissPath(key);
                if (!File.Exists(f)) return false;
                return (DateTime.Now - File.GetLastWriteTime(f)).TotalHours < MissFreshHours;
            }
            catch { return false; }
        }

        public static void ClearMiss(string key)
        {
            try { string f = MissPath(key); if (File.Exists(f)) File.Delete(f); }
            catch { }
        }

        // ---- housekeeping --------------------------------------------------------------

        public static long Bytes()
        {
            long total = 0;
            try
            {
                string dir = Dir;
                if (!Directory.Exists(dir)) return 0;
                foreach (string f in Directory.GetFiles(dir))
                {
                    try { total += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }
            return total;
        }

        public static int Clear()
        {
            int n = 0;
            try
            {
                string dir = Dir;
                if (!Directory.Exists(dir)) return 0;
                foreach (string f in Directory.GetFiles(dir))
                {
                    try { File.Delete(f); n++; } catch { }
                }
            }
            catch { }
            return n;
        }

        // Keeps the folder under capMb by deleting the oldest files first (answers and markers
        // alike - an ancient marker is worthless anyway). Returns how many files went away.
        public static int EnforceCap(int capMb)
        {
            if (capMb <= 0) return 0;
            long cap = (long)capMb * 1024L * 1024L;
            try
            {
                string dir = Dir;
                if (!Directory.Exists(dir)) return 0;
                var files = new List<FileInfo>();
                long total = 0;
                foreach (string f in Directory.GetFiles(dir))
                {
                    try { FileInfo fi = new FileInfo(f); total += fi.Length; files.Add(fi); } catch { }
                }
                if (total <= cap) return 0;
                files.Sort(delegate(FileInfo a, FileInfo b)
                { return a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc); });
                int removed = 0;
                foreach (FileInfo fi in files)
                {
                    if (total <= cap) break;
                    try { long len = fi.Length; fi.Delete(); total -= len; removed++; } catch { }
                }
                return removed;
            }
            catch { return 0; }
        }

        public static int PurgeMisses()
        {
            int n = 0;
            try
            {
                string dir = Dir;
                if (!Directory.Exists(dir)) return 0;
                foreach (string f in Directory.GetFiles(dir, "*.miss"))
                {
                    try { File.Delete(f); n++; } catch { }
                }
            }
            catch { }
            return n;
        }
    }
}
