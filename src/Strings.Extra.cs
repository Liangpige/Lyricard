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
            Both("lbl.lyricExtra", "歌词附加行", "Extra lyric rows");
            Both("lbl.lyricSingleExtra", "单行歌词显示译文", "Show translation for single-line lyrics");
            Both("lyricSingleExtra.hint",
                "单行歌词模式下生效。开启后歌词模块显示两行：第一行原文，第二行译文；没有译文时保持两行高度，原文垂直居中。下方可调译文不透明度、字号倍率和行距。",
                "Single-line lyric mode only. Shows two rows: the original line above and its translation below; without a translation the original stays vertically centred in the two-row height. Opacity, size and row gap below control the translation row.");
            Both("lbl.lyricSingleOpacity", "译文不透明度", "Translation opacity");
            Both("lbl.lyricSingleScale", "译文字号倍率", "Translation size");
            Both("lbl.lyricSingleGap", "译文行距", "Translation gap");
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
