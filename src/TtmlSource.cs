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
    /// Line timing plus word/character spans are kept; the card uses the spans for karaoke
    /// highlighting while the existing offset knob remains the only timing control.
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
            int wordLines = 0;
            for (int i = 0; i < doc.Lines.Count; i++) if (doc.Lines[i].Words != null) wordLines++;
            int extraLines = LyricExtraUtil.CountExtras(doc.Lines);
            LyricsService.Log("  ttml " + (cached ? "cache" : "net") + " id=" + id +
                              " lines=" + doc.Lines.Count.ToString(CultureInfo.InvariantCulture) +
                              " wordlines=" + wordLines.ToString(CultureInfo.InvariantCulture) +
                              " extras=" + extraLines.ToString(CultureInfo.InvariantCulture));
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
            try { x = XDocument.Parse(xml, LoadOptions.PreserveWhitespace); }
            catch { return null; }
            if (x.Root == null) return null;

            var lines = new List<LyricLine>();
            Dictionary<string, List<TtmlHeadExtra>> headExtras = ReadHeadExtras(x);
            foreach (XElement el in x.Descendants())
            {
                if (!string.Equals(el.Name.LocalName, "p", StringComparison.Ordinal)) continue;
                XAttribute begin = el.Attribute("begin");
                if (begin == null) continue;
                double t = ParseTime(begin.Value);
                if (t < 0) continue;

                var tokens = new List<LyricWord>();
                var text = new StringBuilder();
                AppendTimed(el, text, tokens);
                string raw = text.ToString();
                string line = raw.Trim();
                if (line.Length == 0) continue;

                List<LyricWord> words = BuildWords(raw, tokens);
                var one = new LyricLine();
                one.Time = t;
                one.Text = line;
                one.Words = words;
                CollectExtras(el, one);
                string key = ItunesKey(el);
                List<TtmlHeadExtra> hs;
                if (key.Length > 0 && headExtras.TryGetValue(key, out hs))
                {
                    for (int j = 0; j < hs.Count; j++)
                    {
                        TtmlHeadExtra h = hs[j];
                        if (h != null) LyricExtraUtil.Add(one, h.Kind, h.Lang, h.Text);
                    }
                }
                lines.Add(one);
            }
            if (lines.Count < 3) return null;
            lines.Sort(delegate(LyricLine a, LyricLine b) { return a.Time.CompareTo(b.Time); });

            var doc = new LyricDoc();
            doc.Lines = lines;
            return doc;
        }

        /// <summary>Walks the p element in document order. Timed spans become word tokens; text
        /// nodes (notably the spaces between English words) become untimed tokens so the visible
        /// line can be rebuilt without losing separators.</summary>
        static void AppendTimed(XElement el, StringBuilder sb, List<LyricWord> tokens)
        {
            foreach (XNode node in el.Nodes())
            {
                var child = node as XElement;
                if (child == null)
                {
                    string t = node.ToString();
                    // Pretty-printed XML adds newline/indent text nodes between spans. Real
                    // separators (the spaces in an English line) are compact and must survive.
                    if (t.IndexOf('\n') >= 0 || t.IndexOf('\r') >= 0) t = "";
                    else if (t.Trim().Length == 0) t = " ";
                    sb.Append(t);
                    if (t.Length > 0) tokens.Add(new LyricWord { Start = -1, Text = t });
                    continue;
                }
                string role = Role(child);
                if (role != null && role.StartsWith("x-", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(child.Name.LocalName, "br", StringComparison.Ordinal))
                {
                    sb.Append(' ');
                    tokens.Add(new LyricWord { Start = -1, Text = " " });
                    continue;
                }
                XAttribute begin = child.Attribute("begin");
                if (begin != null && string.Equals(child.Name.LocalName, "span", StringComparison.Ordinal))
                {
                    double st = ParseTime(begin.Value);
                    if (st < 0) continue;
                    double en = st + 0.4;
                    XAttribute end = child.Attribute("end");
                    if (end != null)
                    {
                        double v = ParseTime(end.Value);
                        if (v > st) en = v;
                    }
                    var txt = new StringBuilder();
                    AppendText(child, txt);
                    string body = txt.ToString();
                    if (body.Length == 0) continue;
                    sb.Append(body);
                    tokens.Add(new LyricWord { Start = st, End = en, Text = body });
                }
                else
                {
                    // A timed container without its own begin, or an unknown wrapper: keep walking.
                    AppendTimed(child, sb, tokens);
                }
            }
        }

        /// <summary>Turns raw tokens into words whose concatenated text is exactly the visible
        /// line. Untimed text is attached to its nearest word; fewer than two words is not worth
        /// karaoke mode, so the caller keeps the plain line.</summary>
        static List<LyricWord> BuildWords(string raw, List<LyricWord> tokens)
        {
            string line = raw.Trim();
            if (line.Length == 0) return null;
            int lead = 0;
            while (lead < raw.Length && char.IsWhiteSpace(raw[lead])) lead++;
            int tail = raw.Length;
            while (tail > lead && char.IsWhiteSpace(raw[tail - 1])) tail--;

            // Trim the same span of whitespace from the token list so the join still equals line.
            int cut = 0;
            var kept = new List<LyricWord>();
            foreach (LyricWord tok in tokens)
            {
                string t = tok.Text;
                int tokenStart = cut;
                int tokenEnd = cut + t.Length;
                cut = tokenEnd;
                int a = Math.Max(tokenStart, lead);
                int b = Math.Min(tokenEnd, tail);
                if (b <= a) continue;
                var copy = new LyricWord { Start = tok.Start, End = tok.End, Text = t.Substring(a - tokenStart, b - a) };
                if (copy.Text.Length > 0) kept.Add(copy);
            }

            var words = new List<LyricWord>();
            string pending = "";
            foreach (LyricWord tok in kept)
            {
                if (tok.Start < 0)
                {
                    if (words.Count > 0) words[words.Count - 1].Text += tok.Text;
                    else pending += tok.Text;
                    continue;
                }
                if (pending.Length > 0) { tok.Text = pending + tok.Text; pending = ""; }
                words.Add(tok);
            }
            if (pending.Length > 0 && words.Count > 0) words[words.Count - 1].Text += pending;
            if (words.Count < 2) return null;

            var joined = new StringBuilder();
            for (int i = 0; i < words.Count; i++)
            {
                if (words[i].End <= words[i].Start) words[i].End = words[i].Start + 0.4;
                joined.Append(words[i].Text);
            }
            if (!string.Equals(joined.ToString(), line, StringComparison.Ordinal)) return null;
            return words;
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

        sealed class TtmlHeadExtra
        {
            public LyricExtraKind Kind;
            public string Lang = "";
            public string Text = "";
        }

        static string ItunesKey(XElement el)
        {
            foreach (XAttribute a in el.Attributes())
                if (string.Equals(a.Name.LocalName, "key", StringComparison.OrdinalIgnoreCase)) return a.Value.Trim();
            return "";
        }

        static string XmlLang(XElement el)
        {
            XAttribute a = el.Attribute(XName.Get("lang", "http://www.w3.org/XML/1998/namespace"));
            if (a != null) return a.Value.Trim();
            a = el.Attribute("lang");
            return a == null ? "" : a.Value.Trim();
        }

        static string AttrByLocal(XElement el, string name)
        {
            foreach (XAttribute a in el.Attributes())
                if (string.Equals(a.Name.LocalName, name, StringComparison.OrdinalIgnoreCase)) return a.Value.Trim();
            return "";
        }

        // Apple Music style head metadata:
        // <translations><translation xml:lang="zh-Hans"><text for="L1">…</text></translation></translations>
        static Dictionary<string, List<TtmlHeadExtra>> ReadHeadExtras(XDocument x)
        {
            var map = new Dictionary<string, List<TtmlHeadExtra>>(StringComparer.Ordinal);
            foreach (XElement block in x.Descendants())
            {
                string name = block.Name.LocalName;
                bool trans = string.Equals(name, "translations", StringComparison.OrdinalIgnoreCase);
                bool roma = string.Equals(name, "transliterations", StringComparison.OrdinalIgnoreCase);
                if (!trans && !roma) continue;
                LyricExtraKind kind = trans ? LyricExtraKind.Translation : LyricExtraKind.Romanization;
                string blockLang = XmlLang(block);
                foreach (XElement textEl in block.Descendants())
                {
                    if (!string.Equals(textEl.Name.LocalName, "text", StringComparison.OrdinalIgnoreCase)) continue;
                    string key = AttrByLocal(textEl, "for");
                    if (key.Length == 0) continue;
                    string type = AttrByLocal(textEl, "type");
                    XElement parent = textEl.Parent;
                    while (type.Length == 0 && parent != null && parent != block)
                    {
                        type = AttrByLocal(parent, "type");
                        parent = parent.Parent;
                    }
                    if (type.Length > 0 && !string.Equals(type, "subtitle", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(type, "transliteration", StringComparison.OrdinalIgnoreCase)) continue;
                    string lang = XmlLang(textEl);
                    if (lang.Length == 0)
                    {
                        XElement p = textEl.Parent;
                        while (lang.Length == 0 && p != null && p != block)
                        {
                            lang = XmlLang(p);
                            p = p.Parent;
                        }
                    }
                    if (lang.Length == 0) lang = blockLang;
                    var sb = new StringBuilder();
                    AppendText(textEl, sb);
                    string body = sb.ToString().Trim();
                    if (body.Length == 0) continue;
                    List<TtmlHeadExtra> list;
                    if (!map.TryGetValue(key, out list)) { list = new List<TtmlHeadExtra>(); map[key] = list; }
                    list.Add(new TtmlHeadExtra { Kind = kind, Lang = lang, Text = body });
                }
            }
            return map;
        }

        static void CollectExtras(XElement el, LyricLine line)
        {
            foreach (XElement child in el.Elements())
            {
                string role = Role(child);
                if (string.Equals(role, "x-translation", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(role, "x-roman", StringComparison.OrdinalIgnoreCase))
                {
                    var sb = new StringBuilder();
                    AppendText(child, sb);
                    string body = sb.ToString().Trim();
                    if (body.Length > 0)
                        LyricExtraUtil.Add(line,
                            string.Equals(role, "x-roman", StringComparison.OrdinalIgnoreCase)
                                ? LyricExtraKind.Romanization : LyricExtraKind.Translation,
                            XmlLang(child), body);
                    continue;
                }
                if (role != null && role.StartsWith("x-", StringComparison.OrdinalIgnoreCase)) continue;
                CollectExtras(child, line);
            }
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
