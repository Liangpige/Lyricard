using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml.Linq;

namespace Amc
{
    /// <summary>
    /// TTML lyric source backed by the public AMLL database (CC0 data). A file is looked up by
    /// the song id that the search step already gives us (NetEase numeric id, QQ songmid), so no extra lookup is needed.
    /// Only line timing is kept: the card draws one line at a time and the existing offset knob
    /// stays the only timing control, so per-word timing would add cost without changing a pixel.
    /// Downloads are cached under data\ttml; a second play never touches the network.
    /// </summary>
    static class TtmlSource
    {
        /// <summary>Set from the config file at load; the settings page flips it live.</summary>
        public static bool Enabled = true;

        // jsDelivr first: it is reachable from mainland networks where raw.githubusercontent
        // is not, and it serves the same file with a long cache. Raw is the fallback.
        static readonly string[] Hosts =
        {
            "https://cdn.jsdelivr.net/gh/amll-dev/amll-ttml-db@main/",
            "https://raw.githubusercontent.com/amll-dev/amll-ttml-db/main/"
        };

        /// <summary>
        /// Directory inside the database for a lyric provider. The database keeps one folder per
        /// platform and names each file after the id that platform uses, so the id we already hold
        /// from the search step is all we need. Providers without a folder (kugou, lrclib) have no
        /// TTML copy and answer null here.
        /// </summary>
        static string FolderOf(string source)
        {
            if (string.Equals(source, "netease", StringComparison.OrdinalIgnoreCase)) return "ncm-lyrics/";
            if (string.Equals(source, "qq", StringComparison.OrdinalIgnoreCase)) return "qq-lyrics/";
            return null;
        }

        static string Dir
        {
            get { return Path.Combine(Path.GetDirectoryName(LyricsService.CacheDir), "ttml"); }
        }

        /// <summary>
        /// Returns a line-timed document for the given NetEase song id, or null when the file is
        /// missing, unreachable or carries nothing usable. Callers fall back to the LRC endpoint.
        /// </summary>
        public static LyricDoc Fetch(string songId, string source)
        {
            if (!Enabled) return null;
            string folder = FolderOf(source);
            if (folder == null) return null;
            string id = CleanId(songId);
            if (id.Length == 0) return null;

            string dir = Dir;
            string path = Path.Combine(dir, id + ".ttml");
            string xml = null;
            try { if (File.Exists(path)) xml = File.ReadAllText(path, Encoding.UTF8); }
            catch { xml = null; }
            bool cached = !string.IsNullOrEmpty(xml);

            if (!cached)
            {
                // A miss is remembered for a week: without this every NetEase track pays the
                // full timeout twice when the mirrors are unreachable, and lyrics arrive late.
                string miss = Path.Combine(dir, id + ".miss");
                try
                {
                    if (File.Exists(miss) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(miss)).TotalDays < 7.0)
                        return null;
                }
                catch { }

                for (int i = 0; i < Hosts.Length; i++)
                {
                    string body = LyricsService.FetchText(Hosts[i] + folder + id + ".ttml", 2);
                    if (string.IsNullOrEmpty(body)) continue;
                    // A miss answers with an html error page; a real file carries a tt element.
                    if (body.IndexOf("<tt", StringComparison.Ordinal) < 0) continue;
                    xml = body;
                    try
                    {
                        Directory.CreateDirectory(dir);
                        File.WriteAllText(path, body, new UTF8Encoding(false));
                    }
                    catch { }
                    break;
                }
                if (string.IsNullOrEmpty(xml))
                {
                    try { Directory.CreateDirectory(dir); File.WriteAllText(miss, "1"); }
                    catch { }
                    return null;
                }
            }
            if (string.IsNullOrEmpty(xml)) return null;

            LyricDoc doc = Parse(xml);
            if (doc == null) return null;
            doc.Source = cached ? "ttml-cache" : "ttml";
            LyricsService.Log("  ttml " + (cached ? "cache" : "net") + " id=" + id +
                              " lines=" + doc.Lines.Count.ToString(CultureInfo.InvariantCulture));
            return doc;
        }

        /// <summary>Reads the cached file without touching the network (used by the count hint).</summary>
        public static int CachedCount()
        {
            try
            {
                string dir = Dir;
                if (!Directory.Exists(dir)) return 0;
                return Directory.GetFiles(dir, "*.ttml").Length;
            }
            catch { return 0; }
        }

        static int _cachedCount = -1;
        static DateTime _cachedStamp;

        /// <summary>Cached count with a short memo, so a redraw does not hit the disk every time.</summary>
        public static int CachedCountCached()
        {
            if (_cachedCount < 0 || (DateTime.Now - _cachedStamp).TotalSeconds > 5)
            {
                _cachedCount = CachedCount();
                _cachedStamp = DateTime.Now;
            }
            return _cachedCount;
        }

        public static void DropCache()
        {
            try
            {
                string dir = Dir;
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch { }
            _cachedCount = -1;
        }

        static string CleanId(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                // NetEase ids are digits, QQ ids are alphanumeric songmids ("0000Dso20pNy35"):
                // dropping letters would make every QQ lookup empty. Anything that could climb
                // out of the cache directory is rejected instead.
                bool ok = (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || ch == '-' || ch == '_';
                if (ok && sb.Length < 64) sb.Append(ch);
            }
            return sb.ToString();
        }

        static LyricDoc Parse(string xml)
        {
            XDocument x;
            try { x = XDocument.Parse(xml); }
            catch { return null; }
            if (x.Root == null) return null;

            var lines = new List<LyricLine>();
            foreach (XElement el in x.Descendants())
            {
                if (!string.Equals(el.Name.LocalName, "p", StringComparison.Ordinal)) continue;
                XAttribute begin = el.Attribute("begin");
                if (begin == null) continue;
                double t = ParseTime(begin.Value);
                if (t < 0) continue;
                var text = new StringBuilder();
                AppendText(el, text);
                string line = text.ToString().Trim();
                if (line.Length == 0) continue;
                var one = new LyricLine();
                one.Time = t;
                one.Text = line;
                lines.Add(one);
            }
            if (lines.Count < 3) return null;
            lines.Sort(delegate(LyricLine a, LyricLine b) { return a.Time.CompareTo(b.Time); });

            var doc = new LyricDoc();
            doc.Lines = lines;
            return doc;
        }

        // Translations and romanisations are extra spans inside the same p element. They carry
        // ttm:role="x-translation" / "x-roman" and must not be glued onto the sung line.
        static void AppendText(XElement el, StringBuilder sb)
        {
            foreach (XNode node in el.Nodes())
            {
                var child = node as XElement;
                if (child == null)
                {
                    sb.Append(node.ToString());
                    continue;
                }
                string role = Role(child);
                if (role != null && role.StartsWith("x-", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(child.Name.LocalName, "br", StringComparison.Ordinal)) { sb.Append(' '); continue; }
                AppendText(child, sb);
            }
        }

        static string Role(XElement el)
        {
            XAttribute a = el.Attribute(XName.Get("role", "http://www.w3.org/ns/ttml#metadata"));
            if (a != null) return a.Value;
            a = el.Attribute("role");
            return a == null ? null : a.Value;
        }

        // TTML times look like 00:01:23.456, 01:23.456 or 12.5s.
        static double ParseTime(string s)
        {
            if (string.IsNullOrEmpty(s)) return -1;
            s = s.Trim();
            if (s.EndsWith("s", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 1);
            string[] parts = s.Split(':');
            try
            {
                if (parts.Length == 3)
                    return Seconds(parts[0]) * 3600 + Seconds(parts[1]) * 60 + Seconds(parts[2]);
                if (parts.Length == 2)
                    return Seconds(parts[0]) * 60 + Seconds(parts[1]);
                return Seconds(s);
            }
            catch { return -1; }
        }

        static double Seconds(string s)
        {
            double v;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return 0;
        }
    }
}
