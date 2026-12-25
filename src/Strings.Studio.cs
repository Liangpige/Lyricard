// ---------------------------------------------------------------------------
// Strings.Studio.cs · wording introduced by the studio-style control panel.
//
// Kept apart from the large Strings.cs dictionary so the older file's size
// baseline stays untouched. Both languages sit side by side for easy review.
// ---------------------------------------------------------------------------
namespace Amc
{
    public static partial class Strings
    {
        static void AddStudioStrings()
        {
            Both("reactor.targets.primary", "主目标始终保留，不能在这里取消。", "The primary target always stays on.");

            Both("motion.hero.title", "让节拍，有迹可循。", "Give every beat a shape.");
            Both("motion.hero.tagline",
                "把频段变成呼吸、位移与旋转。每一个律动器，都是卡片对音乐的一次回应。",
                "Turn frequency bands into breath, movement and turn. Every reactor is one way the card answers the music.");

            Both("color.studio.fallback", "颜色", "Colour");
            Both("color.studio.original", "原始颜色", "Original");
            Both("color.studio.live", "实时预览", "Live preview");
            Both("color.studio.hue", "色相", "Hue");
            Both("color.studio.alpha", "不透明度", "Opacity");
            Both("color.studio.hex", "色值", "HEX");
            Both("color.studio.note", "拖动时实时预览；点「确认」才会保存。", "Changes preview live; only Confirm saves them.");
        }
    }
}
