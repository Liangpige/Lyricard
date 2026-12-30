// ---------------------------------------------------------------------------
// Strings.Extra.cs
//
// Text for the configurable extra lyric rows. Kept out of Strings.cs so its
// line-count baseline does not grow with this feature.
// ---------------------------------------------------------------------------
namespace Amc
{
    public static partial class Strings
    {
        static void ExtraStrings()
        {
            Both("page.look.lyricExtra", "显示译文", "Show translations");
            Both("lbl.lyricExtra", "多行歌词显示译文", "Show translation for multi-line lyrics");
            Both("lbl.lyricSingleExtra", "单行歌词显示译文", "Show translation for single-line lyrics");
            Both("lyricSingleExtra.hint",
                "单行模式显示两行：原文在上，译文在下。",
                "Single-line mode shows two rows: original above, translation below.");
            Both("lbl.lyricSingleOpacity", "译文不透明度", "Translation opacity");
            Both("lbl.lyricSingleScale", "译文字号倍率", "Translation size");
            Both("lbl.lyricSingleGap", "译文行距", "Translation gap");
            Both("lbl.lyricExtraScroll", "长译文滚动", "Scroll long translations");
            Both("lyricExtraScroll.hint",
                "长译文独立横向滚动，不影响原文。",
                "A long translation pans independently of the original.");
            Both("lbl.lyricExtraPlaceholderOriginal", "占位译文显示原文", "Show original for placeholder translations");
            Both("lyricExtraPlaceholderOriginal.hint",
                "译文是占位符时，改为显示原文。",
                "Show the original when the translation is a placeholder.");
            Both("lbl.lyricExtraSameText", "相同译文也显示", "Show same-text translations");
            Both("lyricExtraSameText.hint",
                "译文与原文相同也显示；不影响音译。",
                "Show translations identical to the original; romanization is unaffected.");
            Both("lyricExtra.hint",
                "多行模式在唱词下附加译文、下一句或音译。",
                "Adds translation, next-line or romanization rows in multi-line mode.");
            Both("lbl.lyricExtraOrder", "附加行顺序", "Extra row order");
            Both("extra.translation", "当前句翻译", "Translation");
            Both("extra.next", "下一句歌词", "Next lyric line");
            Both("extra.romanization", "当前句音译", "Romanization");
            Both("extra.up", "上移", "Up");
            Both("extra.down", "下移", "Down");
        }
    }
}
