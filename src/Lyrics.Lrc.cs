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
                        if (line.StartsWith("#score=")) continue;
                        if (line.StartsWith("#extra=")) continue;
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
            var raw = new List<LrcRowRaw>();
            LrcRowRaw lastTimed = null;
            int order = 0;
            // Counters for the one diagnostic line at the end: a translated file is the
            // common shape, and knowing how many rows each rule ate turns a report of
            // "the first line is missing" into something we can check against the .lrc.
            int untimedDrop = 0, tagDrop = 0, extrasN = 0, dupDrop = 0;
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
                    else if (line.StartsWith("#extra="))
                    {
                        int ev;
                        if (int.TryParse(line.Substring(7).Trim(), NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out ev) && ev > 0)
                        {
                            doc.ExtraChecked = true;
                            doc.ExtraFormat = ev;
                        }
                    }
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
                    Match tag = LrcTagRx.Match(line);
                    if (tag.Success)
                    {
                        string tagText = tag.Groups[3].Value.Trim();
                        if (tagText.Length == 0 || IsIgnorableLrcBody(tagText)) { tagDrop++; continue; }
                        if (lastTimed == null) { tagDrop++; continue; }
                        raw.Add(new LrcRowRaw
                        {
                            Time = lastTimed.Time,
                            Text = tagText,
                            Order = order++,
                            Tagged = true,
                            Kind = tag.Groups[1].Value == ">" ? LyricExtraKind.Translation : LyricExtraKind.Romanization,
                            Lang = tag.Groups[2].Value.Trim()
                        });
                        continue;
                    }
                    if (line[0] != '[')
                    {
                        if (lastTimed == null) { untimedDrop++; continue; }
                        if (IsIgnorableLrcBody(line)) continue;
                        raw.Add(new LrcRowRaw { Time = lastTimed.Time, Text = line, Order = order++, Tagged = false });
                    }
                    continue;
                }
                string body = TimeRx.Replace(line, "").Trim();
                if (body.Length == 0) continue;
                // Extended LRC ("A2 extension") sub-lines carry the translation/romanization
                // right after the original's stamp -- "[00:12.34][>zh]译文" or a bare
                // "[>zh]译文". They are kept as extras on the sung line, never as its own line.
                bool tagged = false;
                LyricExtraKind kind = LyricExtraKind.Translation;
                string lang = "";
                Match tm = LrcTagRx.Match(body);
                if (tm.Success)
                {
                    tagged = true;
                    kind = tm.Groups[1].Value == ">" ? LyricExtraKind.Translation : LyricExtraKind.Romanization;
                    lang = tm.Groups[2].Value.Trim();
                    body = tm.Groups[3].Value.Trim();
                    if (body.Length == 0) { tagDrop++; continue; }
                }
                else if (body.IndexOf("[>") >= 0 || body.IndexOf("[<") >= 0) { tagDrop++; continue; }
                if (IsIgnorableLrcBody(body))
                {
                    if (tagged) tagDrop++;
                    continue;
                }
                foreach (Match m in ms)
                {
                    double t = Stamp(m);
                    var row = new LrcRowRaw { Time = t + offset, Text = body, Order = order++, Tagged = tagged, Kind = kind, Lang = lang };
                    raw.Add(row);
                    if (!tagged) lastTimed = row;
                }
            }
            var orderIdx = new int[raw.Count];
            for (int i = 0; i < orderIdx.Length; i++) orderIdx[i] = i;
            Array.Sort(orderIdx, delegate (int a, int b)
            {
                int cmp = raw[a].Time.CompareTo(raw[b].Time);
                return cmp != 0 ? cmp : raw[a].Order.CompareTo(raw[b].Order);
            });
            var sorted = new List<LrcRowRaw>(raw.Count);
            foreach (int i in orderIdx) sorted.Add(raw[i]);

            // Group identical stamps first. The first untagged row is the sung line; every
            // other row in the group becomes its translation/romanization extra. Identical
            // text is dropped so repeated karaoke rows do not create duplicate extras.
            var list = new List<LyricLine>();
            bool repeated = false;
            for (int i = 0; i < sorted.Count; )
            {
                int j = i + 1;
                while (j < sorted.Count && sorted[j].Time - sorted[i].Time <= DupWindow) j++;
                int mainIdx = -1;
                for (int k = i; k < j; k++)
                    if (!sorted[k].Tagged) { mainIdx = k; break; }
                if (mainIdx < 0)
                {
                    tagDrop += j - i;
                    i = j;
                    continue;
                }
                if (j - i > 1) repeated = true;
                LrcRowRaw rm = sorted[mainIdx];
                var main = new LyricLine { Time = rm.Time, Text = rm.Text };
                for (int k = i; k < j; k++)
                {
                    if (k == mainIdx) continue;
                    LrcRowRaw r = sorted[k];
                    LyricExtraKind xk = r.Tagged ? r.Kind : GuessExtraKind(main.Text, r.Text);
                    // Keep a same-text translation for its display switch; identical romanization still drops.
                    if (r.Text == main.Text && xk != LyricExtraKind.Translation) { dupDrop++; continue; }
                    string xl = r.Tagged ? r.Lang : "";
                    if (LyricExtraUtil.Add(main, xk, xl, r.Text)) extrasN++;
                }
                list.Add(main);
                i = j;
            }

            // A repeated stamp is the signature of a file that keeps the originals in one
            // block and the translation block after it (or of a karaoke file that prints a
            // line twice). Those are resolved by the duplicate pass alone: the first row on
            // a stamp is the song's own line. The script pairing below exists for the other
            // shape, where the translation sits on its own, slightly later stamp; running it
            // on a repeated-stamp file mistakes a genuinely mixed-language original for a
            // translation and eats the English rows of a Japanese/English rap.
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
                            LyricLine old = filtered[last];
                            LyricExtraKind xk = GuessExtraKind(cur.Text, old.Text);
                            if (LyricExtraUtil.Add(cur, xk, "", old.Text)) extrasN++;
                            if (old.Extras != null)
                                foreach (var x in old.Extras)
                                    if (LyricExtraUtil.Add(cur, x.Kind, x.Lang, x.Text)) extrasN++;
                            Log("  lrc skip secondary t=" + F2(old.Time) + " text=" + Clip(old.Text));
                            filtered[last] = cur;
                            filteredKind[last] = ck;
                        }
                        else
                        {
                            LyricExtraKind xk = GuessExtraKind(filtered[last].Text, cur.Text);
                            if (LyricExtraUtil.Add(filtered[last], xk, "", cur.Text)) extrasN++;
                            Log("  lrc skip secondary t=" + F2(cur.Time) + " text=" + Clip(cur.Text));
                        }
                        continue;
                    }
                }
                filtered.Add(cur);
                filteredKind.Add(ck);
            }
            if (dupDrop + untimedDrop + tagDrop + extrasN > 0)
                Log("  lrc parse kept=" + filtered.Count.ToString(CultureInfo.InvariantCulture)
                    + " same-stamp=" + dupDrop.ToString(CultureInfo.InvariantCulture)
                    + " extras=" + extrasN.ToString(CultureInfo.InvariantCulture)
                    + " untimed=" + untimedDrop.ToString(CultureInfo.InvariantCulture)
                    + " tags=" + tagDrop.ToString(CultureInfo.InvariantCulture));
            doc.Lines = filtered;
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
            int credits = 0, extraDropped = 0;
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
                // Extras are display-only attachments: clean them here without letting them
                // affect the main document's notice / synced / timing checks.
                if (l.Extras != null && l.Extras.Count > 0)
                {
                    var clean = new List<LyricExtra>();
                    foreach (var x in l.Extras)
                    {
                        if (x == null) { extraDropped++; continue; }
                        string xt = (x.Text ?? "").Trim();
                        // Keep a punctuation-only translation (QQ uses "//" on interjections).
                        // The display layer hides it when the placeholder switch is off and
                        // can fall back to the sung text when the switch is on.
                        bool placeholder = x.Kind == LyricExtraKind.Translation &&
                            LyricExtraUtil.IsPlaceholderText(xt);
                        // Same-text translations are kept: an optional display switch decides
                        // whether they are shown, and the cache can still be reused if that
                        // switch is turned on later. Same-text romanization is still dropped.
                        bool sameTranslation = x.Kind == LyricExtraKind.Translation && xt == t;
                        if (xt.Length == 0 || (!sameTranslation && xt == t) ||
                            (!placeholder && !HasWordChar(xt)) ||
                            PlaceholderRx.IsMatch(xt) || TextUtil.LooksLikeInfoLine(xt))
                        {
                            extraDropped++;
                            continue;
                        }
                        if (xt.IndexOf("QQ音乐", StringComparison.Ordinal) >= 0 ||
                            xt.IndexOf("网易云音乐", StringComparison.Ordinal) >= 0 ||
                            xt.IndexOf("酷狗", StringComparison.Ordinal) >= 0)
                        {
                            extraDropped++;
                            continue;
                        }
                        bool dup = false;
                        foreach (var e in clean)
                            if (e.Kind == x.Kind && e.Lang == x.Lang && e.Text == xt) { dup = true; break; }
                        if (dup) { extraDropped++; continue; }
                        clean.Add(new LyricExtra { Kind = x.Kind, Lang = x.Lang ?? "", Text = xt });
                    }
                    l.Extras = clean;
                }
                keep.Add(l);
            }
            if (credits > 0) Log("  lyrics dropped " + credits + " credit line(s)");
            if (extraDropped > 0) Log("  lyrics dropped " + extraDropped + " extra line(s)");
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
