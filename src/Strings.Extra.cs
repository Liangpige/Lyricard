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
            Both("lbl.lyricExtra", "歌词附加行", "Extra lyric rows");
            Both("lyricExtra.hint",
                "开启后在唱歌词下方显示当前句翻译、下一句歌词或当前句音译；需要歌词数据里有翻译或音译。行数仍由上面的「歌词显示行数」控制。",
                "Adds translation, next-line or romanization rows below the active line when the lyric data has them. Row count stays controlled by Lyric lines above.");
            Both("lbl.lyricExtraOrder", "附加行顺序（可启用或停用）", "Extra row order (enable or disable)");
            Both("extra.translation", "当前句翻译", "Translation");
            Both("extra.next", "下一句歌词", "Next lyric line");
            Both("extra.romanization", "当前句音译", "Romanization");
            Both("extra.up", "上移", "Up");
            Both("extra.down", "下移", "Down");
        }
    }
}
