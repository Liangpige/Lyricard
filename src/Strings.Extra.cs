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
                "单行歌词模式下生效。开启后歌词模块显示两行：第一行原文，第二行译文；没有译文时保持两行高度，原文垂直居中。",
                "Single-line lyric mode only. Shows two rows: the original line above and its translation below; without a translation the original stays vertically centred in the two-row height.");
            Both("lbl.lyricSingleOpacity", "译文不透明度", "Translation opacity");
            Both("lbl.lyricSingleScale", "译文字号倍率", "Translation size");
            Both("lbl.lyricSingleGap", "译文行距", "Translation gap");
            Both("lbl.lyricExtraScroll", "长译文滚动", "Scroll long translations");
            Both("lyricExtraScroll.hint",
                "译文超出歌词宽度时按译文自身长度滚动，与原文滚动互不影响。",
                "Pans a translation wider than the lyric box by its own length; the original lyric's scroll is independent.");
            Both("lbl.lyricExtraPlaceholderOriginal", "占位译文显示原文", "Show original for placeholder translations");
            Both("lyricExtraPlaceholderOriginal.hint",
                "译文只有 // 这类占位符时，在译文行显示该句原文；关闭时隐藏这条译文。",
                "When a translation is only a placeholder such as //, show the original line in the translation row instead; when off, the placeholder stays hidden.");
            Both("lbl.lyricExtraSameText", "相同译文也显示", "Show same-text translations");
            Both("lyricExtraSameText.hint",
                "译文与原文完全相同时是否显示译文行；关闭时隐藏与原文相同的译文。只影响译文，不影响音译。",
                "Show the translation row even when its text is identical to the original line; when off, identical translations stay hidden. Affects translations only, not romanization.");
            Both("lyricExtra.hint",
                "多行歌词开启时生效。开启后在唱歌词下方显示当前句翻译、下一句歌词或当前句音译；需要歌词数据里有对应内容。行数由「歌词显示行数」控制。",
                "Multi-line lyrics only. Adds translation, next-line or romanization rows below the active line when the lyric data has them. Row count stays controlled by Lyric lines.");
            Both("lbl.lyricExtraOrder", "附加行顺序（可启用或停用）", "Extra row order (enable or disable)");
            Both("extra.translation", "当前句翻译", "Translation");
            Both("extra.next", "下一句歌词", "Next lyric line");
            Both("extra.romanization", "当前句音译", "Romanization");
            Both("extra.up", "上移", "Up");
            Both("extra.down", "下移", "Down");
        }
    }
}
