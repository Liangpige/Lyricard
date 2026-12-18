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
            Both("lyricExtra.hint",
                "需要先开启「多行歌词」。开启后在唱歌词下方显示当前句翻译、下一句歌词或当前句音译；需要歌词数据里有对应内容。行数由「歌词显示行数」控制。",
                "Turn on Multi-line lyrics first. Adds translation, next-line or romanization rows below the active line when the lyric data has them. Row count stays controlled by Lyric lines.");
            Both("lbl.lyricExtraOrder", "附加行顺序（可启用或停用）", "Extra row order (enable or disable)");
            Both("extra.translation", "当前句翻译", "Translation");
            Both("extra.next", "下一句歌词", "Next lyric line");
            Both("extra.romanization", "当前句音译", "Romanization");
            Both("extra.up", "上移", "Up");
            Both("extra.down", "下移", "Down");
        }
    }
}
