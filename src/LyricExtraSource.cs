// ---------------------------------------------------------------------------
// LyricExtraSource.cs
//
// Helpers that bring translations/romanizations from the lyric providers and
// TTML into the LyricLine.Extras list. Network responses are turned into plain
// timed rows here; this file has no WPF dependency and is smoke-testable.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Amc
{
    static class LyricExtraSource
    {
        static readonly Regex StampRx = new Regex(@"\[(\d{1,3}):(\d{2})(?:[.:](\d{1,3}))?\]");

        /// <summary>
        /// Attach timed extra rows (tlyric / trans / romalrc and the like) to the matching
        /// sung rows. A row is matched by nearest timestamp within 0.25 s; an unmatched row
        /// is ignored rather than becoming a main lyric line.
        /// </summary>
        public static int AttachLrc(LyricDoc doc, string raw, LyricExtraKind kind, string lang)
        {
            if (doc == null || doc.Lines == null || string.IsNullOrEmpty(raw)) return 0;
            double offset = 0;
            int added = 0, missed = 0;
            foreach (string rawLine in raw.Replace("\r", "").Split('\n'))
            {
                string s = rawLine.Trim();
                if (s.Length == 0) continue;
                if (s.StartsWith("[offset:", StringComparison.OrdinalIgnoreCase))
                {
                    Match off = Regex.Match(s, @"^\[offset:\s*([+-]?\d+)\]\s*$", RegexOptions.IgnoreCase);
                    double ms;
                    if (off.Success && double.TryParse(off.Groups[1].Value, NumberStyles.Float,
                        CultureInfo.InvariantCulture, out ms)) offset = ms / 1000.0;
                    continue;
                }
                MatchCollection ms2 = StampRx.Matches(s);
                if (ms2.Count == 0) continue;
                string body = StampRx.Replace(s, "").Trim();
                if (body.Length == 0 || (body[0] == '[' && body[body.Length - 1] == ']')) continue;
                foreach (Match m in ms2)
                {
                    double t = Stamp(m) + offset;
                    LyricLine line = Nearest(doc.Lines, t);
                    if (line != null && LyricExtraUtil.Add(line, kind, lang, body)) added++;
                    else if (line == null) missed++;
                }
            }
            if (added > 0 || missed > 0)
                LyricsService.Log("  " + LyricExtraUtil.KindToken(kind) + " extras=" +
                    added.ToString(CultureInfo.InvariantCulture) +
                    " missed=" + missed.ToString(CultureInfo.InvariantCulture));
            return added;
        }

        static LyricLine Nearest(List<LyricLine> lines, double t)
        {
            LyricLine best = null;
            double bestGap = 0.25;
            for (int i = 0; i < lines.Count; i++)
            {
                double gap = Math.Abs(lines[i].Time - t);
                if (gap <= bestGap) { best = lines[i]; bestGap = gap; }
            }
            return best;
        }

        static double Stamp(Match m)
        {
            int min = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            int sec = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            double frac = 0;
            if (m.Groups[3].Success)
            {
                double v;
                if (double.TryParse("0." + m.Groups[3].Value, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out v)) frac = v;
            }
            return min * 60 + sec + frac;
        }

        /// <summary>QQ's musicu endpoint base64-wraps every text field; older shapes are plain.</summary>
        public static string DecodeField(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = s.Trim();
            if (t.IndexOf('[') >= 0) return t;
            try
            {
                string decoded = Encoding.UTF8.GetString(Convert.FromBase64String(t));
                if (decoded.IndexOf('[') >= 0) return decoded;
            }
            catch { }
            return t;
        }

        /// <summary>
        /// Copy only extras that the primary document lacks (same Kind + Lang is never
        /// overwritten). Lines are paired by close timestamp and matching sung text, so a
        /// translation block cannot land on the wrong row when the two sources differ in
        /// line count.
        /// </summary>
        public static int Merge(LyricDoc primary, LyricDoc other)
        {
            if (primary == null || other == null || primary.Lines == null || other.Lines == null) return 0;
            int n = primary.Lines.Count, m = other.Lines.Count;
            if (n == 0 || m == 0) return 0;
            // Align the two sheets in order instead of demanding the same timestamp.
            // Providers differ by up to a second or two and sometimes merge two sung
            // lines into one (QQ's "Ohhhh you make me" vs lrclib's two rows), so a
            // pairwise time window alone dropped nearly every cross-source extra.
            var dp = new double[n + 1, m + 1];
            var back = new int[n + 1, m + 1];
            for (int i = 1; i <= n; i++)
            {
                LyricLine p = primary.Lines[i - 1];
                for (int j = 1; j <= m; j++)
                {
                    double best = dp[i - 1, j];
                    int dir = 0;
                    if (dp[i, j - 1] > best) { best = dp[i, j - 1]; dir = 1; }
                    double sc = MatchScore(p, other.Lines[j - 1]);
                    if (sc > 0 && dp[i - 1, j - 1] + sc > best)
                    {
                        best = dp[i - 1, j - 1] + sc;
                        dir = 2;
                    }
                    dp[i, j] = best;
                    back[i, j] = dir;
                }
            }
            int copied = 0;
            int pi = n, oj = m;
            while (pi > 0 && oj > 0)
            {
                int dir = back[pi, oj];
                if (dir == 2)
                {
                    copied += CopyExtras(primary.Lines[pi - 1], other.Lines[oj - 1]);
                    pi--; oj--;
                }
                else if (dir == 0) pi--;
                else oj--;
            }
            // A line merged by the other provider covers the span until its next
            // line. Fill unmatched primary lines inside that span too, otherwise
            // the second half of a split chorus row would show no translation.
            for (int j = 0; j < m; j++)
            {
                LyricLine o = other.Lines[j];
                if (o == null || o.Extras == null || o.Extras.Count == 0) continue;
                double start = o.Time;
                double end = (j + 1 < m && other.Lines[j + 1] != null)
                    ? other.Lines[j + 1].Time : o.Time + 10.0;
                if (end <= start) end = start + 10.0;
                for (int i = 0; i < n; i++)
                {
                    LyricLine p = primary.Lines[i];
                    if (p == null) continue;
                    if (p.Time < start - 0.35 || p.Time >= end - 0.001) continue;
                    copied += CopyExtras(p, o);
                }
            }
            if (copied > 0) LyricsService.Log("  merge extras copied=" + copied.ToString(CultureInfo.InvariantCulture));
            return copied;
        }

        static int CopyExtras(LyricLine p, LyricLine o)
        {
            if (p == null || o == null || o.Extras == null) return 0;
            int copied = 0;
            for (int k = 0; k < o.Extras.Count; k++)
            {
                LyricExtra x = o.Extras[k];
                if (x == null || string.IsNullOrEmpty(x.Text)) continue;
                if (HasKindLang(p, x.Kind, x.Lang)) continue;
                if (LyricExtraUtil.Add(p, x.Kind, x.Lang, x.Text)) copied++;
            }
            return copied;
        }

        static double MatchScore(LyricLine p, LyricLine o)
        {
            if (p == null || o == null) return -1;
            double gap = Math.Abs(p.Time - o.Time);
            if (gap > 2.5) return -1;
            double sim = TextUtil.Similar(p.Text, o.Text);
            if (sim < 0.25) return -1;
            if (gap > 0.6 && sim < 0.45) return -1;
            if (gap > 1.2 && sim < 0.65) return -1;
            return sim + 0.5 * (1.0 - gap / 2.5);
        }

        static bool HasKindLang(LyricLine line, LyricExtraKind kind, string lang)
        {
            if (line == null || line.Extras == null) return false;
            string want = (lang ?? "").Trim();
            for (int i = 0; i < line.Extras.Count; i++)
            {
                LyricExtra e = line.Extras[i];
                if (e != null && e.Kind == kind &&
                    string.Equals((e.Lang ?? "").Trim(), want, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

    }
}
