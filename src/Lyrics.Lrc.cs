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

        static string FormatLrc(LyricDoc doc)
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
            return sb.ToString();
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

        static LyricDoc Sanitize(LyricDoc doc, string title, string artist, double duration)
        {
            if (doc == null) return null;
            var keep = new List<LyricLine>();
            bool instr = doc.Instrumental;
            int credits = 0;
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
                // Credit lines ("作词: 某某", "混音: 某某") are real timed lines in many Chinese
                // LRC files, so they used to be shown as lyrics for a second or two. They are
                // never sung, so drop them outright. The helper keeps this conservative on
                // purpose: only short lines that start with a known role word match.
                if (TextUtil.LooksLikeInfoLine(t)) { credits++; continue; }
                keep.Add(l);
            }
            if (credits > 0) Log("  lyrics dropped " + credits + " credit line(s)");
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

        /// <summary>Largest number of lines found inside any 3 s window of this document.</summary>
        internal static int MaxCluster(LyricDoc doc)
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

        static bool LooksInstrumental(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string s = name.ToLowerInvariant();
            return s.Contains("纯音乐") || s.Contains("纯音") || s.Contains("伴奏")
                || s.Contains("instrumental") || s.Contains("karaoke") || s.Contains("off vocal");
        }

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

    }
}
