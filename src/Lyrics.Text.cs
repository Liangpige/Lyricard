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
    /// <summary>
    /// String helpers shared by the matcher: fold case / width / punctuation, strip bracketed
    /// suffixes like "(Live)" or "(From \"…\")", split Apple's "artist - album" artist field, and
    /// score two titles by longest-common-substring similarity.
    /// </summary>
    public static class TextUtil
    {
        static readonly Regex BracketRx = new Regex(@"[\(\[（【][^)\]）】]*[\)\]）】]", RegexOptions.Compiled);

        public static string StripBrackets(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string r = BracketRx.Replace(s, " ");
            return r;
        }

        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace('®', ' ').Replace('™', ' ').Replace('©', ' ');
            s = s.Replace('“', ' ').Replace('”', ' ').Replace('’', ' ');
            s = s.ToLowerInvariant();
            var sb = new StringBuilder(s.Length);
            bool space = true;
            foreach (char c in s)
            {
                if (char.IsLetterOrDigit(c))
                {
                    sb.Append(c);
                    space = false;
                }
                else if (c > 0x2E80)
                {
                    sb.Append(c);
                    space = false;
                }
                else if (!space)
                {
                    sb.Append(' ');
                    space = true;
                }
            }
            return sb.ToString().Trim();
        }

        public static string SearchTitle(string title)
        {
            string t = StripBrackets(title);
            t = t.Replace('®', ' ').Replace('™', ' ');
            t = Regex.Replace(t, @"\s+", " ");
            return t.Trim();
        }

        // "Artist — Album" is how the Apple Music app fills the Artist field.
        public static void SplitArtistAlbum(string raw, out string artist, out string album)
        {
            artist = raw ?? "";
            album = "";
            if (string.IsNullOrEmpty(artist)) return;
            string[] seps = new string[] { " — ", " – ", " - " };
            foreach (string sep in seps)
            {
                int i = artist.IndexOf(sep, StringComparison.Ordinal);
                if (i > 0)
                {
                    album = artist.Substring(i + sep.Length).Trim();
                    artist = artist.Substring(0, i).Trim();
                    return;
                }
            }
        }

        public static double Similar(string a, string b)
        {
            a = Clean(a);
            b = Clean(b);
            if (a.Length == 0 || b.Length == 0) return 0;
            if (a == b) return 1;
            int max = Math.Max(a.Length, b.Length);
            double lev = 1.0 - (double)Levenshtein(a, b) / max;
            // Levenshtein punishes insertions twice (feat. lines, "(抖音版)" tails that survive
            // Clean), while LCS tolerates them. Lyricify's helper scores short titles with LCS
            // for exactly this reason, so take the friendlier of the two.
            double lcs = (double)LcsLength(a, b) / max;
            return lev > lcs ? lev : lcs;
        }

        static int LcsLength(string a, string b)
        {
            int n = a.Length, m = b.Length;
            if (n == 0 || m == 0) return 0;
            var prev = new int[m + 1];
            var cur = new int[m + 1];
            for (int i = 1; i <= n; i++)
            {
                for (int j = 1; j <= m; j++)
                    cur[j] = a[i - 1] == b[j - 1] ? prev[j - 1] + 1 : Math.Max(prev[j], cur[j - 1]);
                var tmp = prev; prev = cur; cur = tmp;
                Array.Clear(cur, 0, cur.Length);
            }
            return prev[m];
        }

        /// <summary>
        /// Drop the decorative tails that online catalogues add and that make a perfect title
        /// look like a different song: "- Remastered 2011", "(Explicit)", "feat. Someone",
        /// "- Single", "OST", trailing "/xxx version". Only outside-vs-inside brackets matter,
        /// so this runs on the already stripped text.
        /// </summary>
        public static string StripDecorations(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = Regex.Replace(s, @"\s*[-–—]\s*(remaster(ed)?|digital remaster|explicit|single|ep|ost|soundtrack|live|acoustic|deluxe)(\s*\d{4})?\s*$",
                " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s+(feat\.?|ft\.?|featuring)\s+[^,;]+$", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s*[-–—]\s*$", " ");
            s = Regex.Replace(s, @"\s+", " ");
            return s.Trim();
        }

        public static double ArtistSimilar(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return 0;
            string[] pa = Regex.Split(a, @"\s*(?:&|,|、|/|feat\.?|ft\.?|x)\s*", RegexOptions.IgnoreCase);
            string[] pb = Regex.Split(b, @"\s*(?:&|,|、|/|feat\.?|ft\.?|x)\s*", RegexOptions.IgnoreCase);
            double best = Similar(a, b);
            foreach (string x in pa)
            {
                if (x.Trim().Length == 0) continue;
                foreach (string y in pb)
                {
                    if (y.Trim().Length == 0) continue;
                    double s = Similar(x, y);
                    if (s > best) best = s;
                }
            }
            return best;
        }

        static int Levenshtein(string s, string t)
        {
            int n = s.Length, m = t.Length;
            if (n == 0) return m;
            if (m == 0) return n;
            var prev = new int[m + 1];
            var cur = new int[m + 1];
            for (int j = 0; j <= m; j++) prev[j] = j;
            for (int i = 1; i <= n; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= m; j++)
                {
                    int cost = s[i - 1] == t[j - 1] ? 0 : 1;
                    int a = cur[j - 1] + 1;
                    int b = prev[j] + 1;
                    int c = prev[j - 1] + cost;
                    cur[j] = Math.Min(a, Math.Min(b, c));
                }
                var tmp = prev; prev = cur; cur = tmp;
            }
            return prev[m];
        }
    }
}
