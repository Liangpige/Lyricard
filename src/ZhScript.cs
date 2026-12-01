using System;
using System.Collections.Generic;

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
