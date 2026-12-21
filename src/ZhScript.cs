using System;
using System.Collections.Generic;
using System.Reflection;

namespace Amc
{
    /// <summary>
    /// Tells a Traditional-Chinese lyric sheet apart from a Simplified one.
    ///
    /// Mainland users read Simplified, but several of our sources (and some uploaders) hand
    /// back a Traditional copy of the same song. Both match the title equally well, so the
    /// race used to be decided by luck: on a good day the Simplified copy won, on another the
    /// card showed 們/這/說 for the whole song.
    ///
    /// The check is a frequency sniff, not a converter: a document that keeps using characters
    /// which only exist in Traditional Chinese is Traditional. Japanese lyrics are excluded up
    /// front because they always carry kana, and kana never appears in a Chinese sheet.
    /// </summary>
    static class ZhScript
    {
        // High-frequency characters that Simplified text never uses. Kept short on purpose:
        // every entry is a word a lyric would actually contain, so three hits are already a
        // strong signal.
        const string TradChars =
            "們這說時會來對後裡麼樣點國學發現實開關問題應該誰為與從讓覺聽聲愛還過進遠邊連運達"
            + "選錯鐘錢鐵銀鋼錄鍵長門陽陰難霧靈風飛飯飲館馬驗體髮鬥魚鳥麗黃話語讀寫課證認識"
            + "記夢憶淚擁溫離傷戀願舊業葉燈車樓層園圓團齊變戰藍綠紅妳嗎";

        static readonly HashSet<char> Set = new HashSet<char>(TradChars);

        // ---------------------------------------------------------------------
        // 繁 -> 简 折叠（只给「匹配」用，不改显示文本）
        //
        // 大陆用户读简体，但播放器上报的标题可能是繁体（Apple Music 的港台版专辑、
        // 某些上传者）。以前 周杰倫 与 周杰伦 算出来是 0 分，直接判「搜不到」。
        // 折叠只作用于比较与搜索关键词，卡片上显示的仍是原始标题。
        //
        // 转换器有三个来源，按顺序尝试：
        //   1) Microsoft.VisualBasic.Strings.StrConv（Windows 自带，覆盖 100+ 常用字），
        //      通过反射调用 —— 不往单文件构建里加引用，拿不到就静默降级；
        //   2) 内置配对表（TradPairs），保证没有 VB 运行时也一定能折；
        //   3) 两者都过一遍 FixPairs，补 StrConv 的漏字（後 -> 后、麼 -> 么）。
        // ---------------------------------------------------------------------
        const string TradCharsPair =
            "們這說時會來對後裡麼樣點國學發現實開關問題應該誰為與從讓覺聽聲愛還過進遠邊連運達"
            + "選錯鐘錢鐵銀鋼錄鍵長門陽陰難霧靈風飛飯飲館馬驗體髮鬥魚鳥麗黃話語讀寫課證認識"
            + "記夢憶淚擁溫離傷戀願舊業葉燈車樓層園圓團齊變戰藍綠紅妳嗎";

        const string SimpCharsPair =
            "们这说时会来对后里么样点国学发现实开关问题应该谁为与从让觉听声爱还过进远边连运达"
            + "选错钟钱铁银钢录键长门阳阴难雾灵风飞饭饮馆马验体发斗鱼鸟丽黄话语读写课证认识"
            + "记梦忆泪拥温离伤恋愿旧业叶灯车楼层园圆团齐变战蓝绿红你吗";

        // 常见但不在上面那组里的（以及 StrConv 会漏掉的）。
        const string ExtraPairs =
            "臺台臺台裏里裏里週周麵面鬆松註注準准範范捲卷隻只響响嚮向嚐尝儘尽佔占佈布併并"
            + "兇凶剋克唸念啞哑啟启喲哟喚唤嗎吗嘗尝囉啰囌苏擡抬鍊炼鍊炼於于與与牠它祂他"
            + "傑杰倫伦華华東东區区島岛灣湾貝贝爾尔維维亞亚歐欧龍龙鳳凤蘭兰";

        static readonly Dictionary<char, char> Fix = new Dictionary<char, char>();

        // StrConv 的反射入口；一旦确认拿不到就置 false，之后只走配对表。
        static MethodInfo _strConv;
        static bool _strConvTested;
        static readonly object _convLock = new object();

        // 折叠结果缓存：同一首歌会被 Clean 调用几十次，StrConv 是 P/Invoke 级的开销。
        static readonly Dictionary<string, string> _foldCache = new Dictionary<string, string>(StringComparer.Ordinal);
        static readonly object _cacheLock = new object();
        const int FoldCacheMax = 512;

        static ZhScript()
        {
            BuildPairs(TradCharsPair, SimpCharsPair);
            BuildPairs(ExtraPairs, ExtraPairs);   // 「繁简交错」写法的补充表
        }

        // ExtraPairs 是 "繁简繁简…" 交错写的，这里按位置两两配对。
        static void BuildPairs(string from, string to)
        {
            if (from == null || to == null) return;
            if (ReferenceEquals(from, to))
            {
                for (int i = 0; i + 1 < from.Length; i += 2)
                {
                    if (!Fix.ContainsKey(from[i])) Fix[from[i]] = from[i + 1];
                }
                return;
            }
            int n = Math.Min(from.Length, to.Length);
            for (int i = 0; i < n; i++)
            {
                if (from[i] != to[i] && !Fix.ContainsKey(from[i])) Fix[from[i]] = to[i];
            }
        }

        /// <summary>
        /// Folds Traditional Chinese to Simplified for comparison and for search keywords.
        /// Display text is never fed through this - only titles/artists that we match against.
        /// </summary>
        public static string Fold(string s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            string hit;
            lock (_cacheLock) { if (_foldCache.TryGetValue(s, out hit)) return hit; }

            string r;
            string viaConv = Conv(s);
            if (viaConv != null && viaConv.Length == s.Length)
            {
                // StrConv(SimplifiedChinese) 会把非汉字脚本变成 '?'（实测韩文音节、
                // 带重音的希腊字母、代理对都中招；拉丁、假名不受影响）。只接受它在
                // 汉字位置上的结果，其余字符原样保留，最后再用内置表补漏字。
                // 韩文歌名以前就是这样被换成 "?? ??"、再被 Clean 剥成空串的。
                var arr = s.ToCharArray();
                for (int i = 0; i < arr.Length; i++)
                {
                    if (!IsHan(arr[i])) continue;
                    char c = viaConv[i];
                    if (c != '?') arr[i] = c;
                }
                r = ByTable(new string(arr));
            }
            else
            {
                r = ByTable(s);
            }

            lock (_cacheLock)
            {
                if (_foldCache.Count >= FoldCacheMax) _foldCache.Clear();
                _foldCache[s] = r;
            }
            return r;
        }

        // CJK 统一表意文字（含扩展 A 与兼容表意）。代理对不是 char，保持原样，
        // 由 ByTable 原样返回即可（我们没有扩展 B 的转换需求）。
        static bool IsHan(char c)
        {
            return (c >= 0x4E00 && c <= 0x9FFF) ||
                   (c >= 0x3400 && c <= 0x4DBF) ||
                   (c >= 0xF900 && c <= 0xFAFF);
        }

        static string ByTable(string s)
        {
            bool any = false;
            for (int i = 0; i < s.Length; i++) if (Fix.ContainsKey(s[i])) { any = true; break; }
            if (!any) return s;
            var arr = s.ToCharArray();
            for (int i = 0; i < arr.Length; i++)
            {
                char c;
                if (Fix.TryGetValue(arr[i], out c)) arr[i] = c;
            }
            return new string(arr);
        }

        /// <summary>Simplified conversion through Microsoft.VisualBasic when this machine has it.
        /// Returns null once the type/method is missing or throws (CI without VB, Mono, etc.).</summary>
        static string Conv(string s)
        {
            var m = ConvMethod();
            if (m == null || _convArg == null) return null;
            try
            {
                // StrConv(string, VbStrConv, LocaleID). The middle parameter is an ENUM:
                // VbStrConv.SimplifiedChinese = 256 (2 is Lowercase, which returns the input
                // unchanged and silently "works" - that cost an hour on 2026-12-13).
                object o = m.Invoke(null, new object[] { s, _convArg, 2052 });
                return o as string;
            }
            catch { return null; }
        }

        // VbStrConv.SimplifiedChinese boxed to the method's own enum type.
        static object _convArg;

        static object ConvArg(MethodInfo m)
        {
            try
            {
                var ps = m.GetParameters();
                if (ps.Length < 2) return null;
                object arg = Enum.ToObject(ps[1].ParameterType, 256);
                // Probe once: some locales ship the type but cannot convert.
                string probe = m.Invoke(null, new object[] { "測試", arg, 2052 }) as string;
                if (probe == null || probe == "測試") return null;
                return arg;
            }
            catch { return null; }
        }

        static MethodInfo ConvMethod()
        {
            lock (_convLock)
            {
                if (_strConvTested) return _strConv;
                _strConvTested = true;
                try
                {
                    var t = Type.GetType("Microsoft.VisualBasic.Strings, Microsoft.VisualBasic, Version=10.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a", false);
                    if (t != null)
                    {
                        _strConv = t.GetMethod("StrConv", BindingFlags.Public | BindingFlags.Static);
                        if (_strConv != null) _convArg = ConvArg(_strConv);
                        if (_convArg == null) _strConv = null;
                    }
                }
                catch { _strConv = null; }
                return _strConv;
            }
        }

        /// <summary>True when this sheet reads as Traditional Chinese.</summary>
        public static bool LooksTraditional(IList<LyricLine> lines)
        {
            if (lines == null) return false;
            int hits = 0, cjk = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                string s = lines[i].Text;
                if (string.IsNullOrEmpty(s)) continue;
                for (int k = 0; k < s.Length; k++)
                {
                    char c = s[k];
                    // Hiragana / Katakana: Japanese, not Chinese - never call this Traditional.
                    if (c >= '\u3040' && c <= '\u30FF') return false;
                    if (c >= '\u4E00' && c <= '\u9FFF')
                    {
                        cjk++;
                        if (Set.Contains(c)) hits++;
                    }
                }
            }
            return hits >= 3 && cjk >= 12 && hits * 40 >= cjk;
        }
    }
}
