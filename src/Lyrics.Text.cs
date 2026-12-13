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

        // ---------------------------------------------------------------------
        // 匹配分档（照 Lyricify 的 MatchType）：0.80 这条线只回答「收不收」，分档回答
        // 「有多确信」。日志里带一档、界面以后想显示「匹配质量」时也用这个，不必再造一套阈值。
        // 阈值来自 Lyricify 的 25.2 分制换算成 0..1：21/25.2≈0.833、19/25.2≈0.754、
        // 17≈0.675、15≈0.595、11≈0.437、8≈0.317、3≈0.119。
        // ---------------------------------------------------------------------
        public enum MatchType { None = 0, VeryLow, Low, Medium, PrettyHigh, High, VeryHigh, Perfect }

        public static MatchType MatchTypeOf(double score01)
        {
            if (score01 <= 0.119) return MatchType.None;
            if (score01 <= 0.317) return MatchType.VeryLow;
            if (score01 <= 0.437) return MatchType.Low;
            if (score01 <= 0.595) return MatchType.Medium;
            if (score01 <= 0.675) return MatchType.PrettyHigh;
            if (score01 <= 0.754) return MatchType.High;
            if (score01 <= 0.833) return MatchType.VeryHigh;
            return MatchType.Perfect;
        }

        // 创作信息行（作词/作曲/编曲/制作人/Lyrics by…）。它们不是歌词，显示出来只会让
        // 卡片在开头几秒闪一行「作词：XXX」。判定要求「够短 + 以锚点开头」，避免误杀
        // 正文里恰好含「词」字的句子。
        static readonly Regex InfoLineRx = new Regex(
            @"^\s*(作\s*词|作\s*曲|编\s*曲|词\s*[:：]|曲\s*[:：]|原\s*唱|翻\s*唱|演\s*唱|制\s*作\s*人|制\s*作|监\s*制|出\s*品|"
            + @"录\s*音|混\s*音|母\s*带|和\s*声|配\s*唱|伴\s*唱|吉\s*他|吉\s*它|贝\s*斯|低\s*音|钢\s*琴|键\s*盘|弦\s*乐|鼓\s*[:：]|"
            + @"小\s*提\s*琴|中\s*提\s*琴|大\s*提\s*琴|二\s*胡|琵\s*琶|古\s*筝|笛|箫|萨\s*克\s*斯|小\s*号|长\s*号|圆\s*号|"
            + @"打\s*击\s*乐|架\s*子\s*鼓|合\s*成\s*器|口\s*琴|手\s*风\s*琴|编\s*程|"
            + @"O[PNSP]\s*[:：]|SP\s*[:：]|录音室|工作室|发\s*行|策\s*划|统\s*筹|美\s*术|封\s*面|设\s*计|"
            + @"特\s*别\s*支\s*持|特\s*别\s*鸣\s*谢|鸣\s*谢|感\s*谢|协\s*力|协\s*助|指\s*导|"
            + @"lyrics?\s*(by|:)|\bcompos(er|ed by)|\barrang(er|ed by)|\bproduc(er|ed by)|"
            + @"\bmixed by|\bmastered by|\bwritten by|\bperformed by|\bvocal(s|ist)?\s*(by|:))",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // 版权/使用声明行：整行被括号包住、且含法定措辞。整行括号是关键 —— 正文里
        // 「（未经我的允许）你走了」这种不会命中。
        static readonly Regex LegalRx = new Regex(
            @"未经|许可|授权|版权|著作权|翻录|禁止|授权使用|ALL RIGHTS|UNAUTHORIZED|COPYRIGHT",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static bool LooksLikeInfoLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string t = s.Trim();
            // 长句不可能是署名行；30 字足够覆盖「作词：XXX / 作曲：XXX」这类中英混排。
            if (t.Length > 30) return false;
            if (InfoLineRx.IsMatch(t)) return true;
            // 合唱标注行（"银：" / "Aki："）：极短、以冒号结尾、没有别的内容。它们是
            // 歌词文件里标「这句谁唱」的行，不是歌词本身。
            if (t.Length <= 8 && (t.EndsWith("：", StringComparison.Ordinal) || t.EndsWith(":", StringComparison.Ordinal)))
                return true;
            bool wrapped = t.Length > 3 &&
                (t[0] == '（' || t[0] == '(') &&
                (t[t.Length - 1] == '）' || t[t.Length - 1] == ')');
            return wrapped && LegalRx.IsMatch(t);
        }

        // 专辑加成：同标题 + 同专辑 + 时长不冲突 = 同一录音，即使艺人一栏是合辑名
        // （"Various Artists" / "群星"）。只放开这一扇门，别的一律还是 0.80 门槛。
        public static bool AlbumBonus(double titleSim, double albumSim, double durSim)
        {
            return albumSim >= 0.90 && titleSim >= 0.95 && (durSim < 0 || durSim >= 0.75);
        }
        public static string StripBrackets(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string r = BracketRx.Replace(s, " ");
            return r;
        }

        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            // 繁简折叠放在最前面：周杰倫 与 周杰伦 必须落到同一个串上，否则相似度是 0，
            // 候选会被当成「不同歌」直接扔掉。只折叠比较用的文本，卡片显示走的不是这里。
            s = ZhScript.Fold(s);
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

        // ---------------------------------------------------------------------
        // 搜索关键词阶梯（照 Lyricify 的三级降级做的，只是我们多一档「折叠版」）。
        //
        // 各家搜索接口对「标题 + 艺人 + 专辑」这种长词几乎都搜不到东西：艺人写
        // "A & B"、标题带 "(feat. X)" 或 " - Remastered 2011" 都会让结果为空。
        // 所以按「信息从多到少」逐级退化，第一档命中够好就停（Search 里判 0.85）。
        //
        // 注意：这里的折叠只影响**搜索关键词**，返回结果仍用原始 title/artist 打分，
        // 所以折叠不会让「繁体标题的歌」错配到简体同名词上。
        // ---------------------------------------------------------------------
        public static string[] SearchQueries(string title, string artist)
        {
            string t = StripDecorations(SearchTitle(title) ?? "");
            if (t.Length == 0) t = SearchTitle(title) ?? "";
            string a = StripDecorations(artist ?? "");
            string tf = ZhScript.Fold(t);
            string af = ZhScript.Fold(a);

            var list = new List<string>(4);
            AddQuery(list, a.Length == 0 ? t : t + " " + a);
            AddQuery(list, af.Length == 0 ? tf : tf + " " + af);
            AddQuery(list, t);
            AddQuery(list, tf);
            return list.ToArray();
        }

        static void AddQuery(List<string> list, string q)
        {
            q = Regex.Replace(q ?? "", @"\s+", " ").Trim();
            if (q.Length == 0) return;
            foreach (string x in list) if (string.Equals(x, q, StringComparison.Ordinal)) return;
            list.Add(q);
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
