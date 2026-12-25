// ---------------------------------------------------------------------------
// Strings.cs
//
/// Every user-visible string, in Chinese and English, behind one lookup. Language is
/// resolved once at startup (auto follows the Windows UI language).
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Amc
{
    /// <summary>
    /// All user-visible interface text lives here. Adding a language means adding one
    /// dictionary below - nothing else in the UI has to change.
    /// The three lyric placeholder lines are NOT in here: they are intentionally always
    /// English ("Waiting for music" style), see CardWindow.TxtWait/TxtInstr/TxtNone.
    /// </summary>
    public static partial class Strings
    {
        public const int LangAuto = 0;
        public const int LangZh = 1;
        public const int LangEn = 2;

        public static int Preference = LangAuto;   // what the user picked
        public static int Current = LangZh;        // resolved, never Auto

        static readonly Dictionary<string, string> Zh = new Dictionary<string, string>();
        static readonly Dictionary<string, string> En = new Dictionary<string, string>();

        static void Z(string k, string v) { Zh[k] = v; }
        static void E(string k, string v) { En[k] = v; }
        static void Both(string k, string zh, string en) { Z(k, zh); E(k, en); }


        static Strings()
        {
            AddStudioStrings();
            Both("app.title", "Lyricard", "Lyricard");
            // board + module editor
            Both("board.addModule", "添加模块…", "Add module...");
            Both("board.refresh", "刷新", "Refresh");
            Both("board.dragHint",
                "鼠标拖动画板上的模块可改变其位置，大小在下面的选项改",
                "Drag a module on the board to move it; sizes are changed with the options below.");
            Both("board.applyNote", "以上修改需要点击【应用】才会生效；以下设置改动立即生效。",
                 "Changes above need Apply; everything below takes effect at once.");
            Both("mod.cover", "封面", "Cover");
            Both("mod.title", "歌名", "Title");
            Both("mod.artist", "艺人", "Artist");
            Both("mod.album", "专辑", "Album");
            Both("mod.lyrics", "歌词", "Lyrics");
            Both("mod.progress", "进度条", "Progress");
            Both("mod.controls", "暂停/播放", "Play/pause");
            Both("mod.bars", "律动条", "Bars");
            Both("mod.button", "按钮", "Button");
            Both("menu.showModule", "显示这个模块", "Show this module");
            Both("menu.hideModule", "隐藏这个模块", "Hide this module");
            Both("menu.deleteModule", "删除这个模块", "Remove this module");
            Both("menu.addModule", "添加模块", "Add module");
            Both("menu.allPlaced", "所有模块都在卡片上了", "Every module is already on the card");
            // template controls above the divider
            Both("page.look.size", "模板尺寸", "Template size");
            Both("cap.title", "歌名长度上限", "Title max chars");
            Both("cap.artist", "艺人长度上限", "Artist max chars");
            Both("cap.lyrics", "歌词长度上限", "Lyrics max chars");
            Both("lbl.alignTitle", "歌名对齐", "Title align");
            Both("lbl.alignArtist", "艺人对齐", "Artist align");
            Both("lbl.alignLyrics", "歌词对齐", "Lyrics align");
            Both("page.look.scroll", "长歌词", "Long lyrics");
            Both("lbl.lyricScroll", "长歌词横向滚动", "Pan long lyrics horizontally");
            Both("scroll.hint", "只影响单行歌词：超出框宽时不再用“…”截断，而是随本行进度从左侧横向移到右侧，唱到结尾正好露出最后一句。多行歌词仍然按行裁剪。", "Single-line mode only: a line wider than its box is no longer cut with an ellipsis; it pans from left to right as the line is sung, ending exactly at the last word. Multi-line mode still clips each row.");
            Both("lbl.lyricOutline", "歌词矢量轮廓", "Vector lyric outlines");
            Both("lyricOutline.hint", "开启后歌词按矢量轮廓绘制，切换动效结束回到静止时不会再轻微跳动；笔画比系统文字略柔。只影响歌词，不改变标题和艺人。", "Draw lyrics as vector outlines so a line no longer shifts by a fraction of a pixel when its animation settles; strokes look slightly softer than system text. Applies to lyrics only, not title or artist.");
            Both("page.look.multilyric", "多行歌词", "Multi-line lyrics");
            Both("lbl.multiLyric", "启用多行歌词", "Enable multi-line lyrics");
            Both("lbl.lyricRows", "歌词显示行数", "Lyric lines");
            Both("lbl.lyricActiveRow", "在唱歌词显示在第几行", "Active line row");
            Both("lbl.lyricInactiveColor", "非在唱颜色", "Inactive colour");
            Both("lbl.lyricInactiveOpacity", "非在唱不透明度", "Inactive opacity");
            Both("lbl.lyricActiveScale", "在唱字号倍率", "Active size");
            Both("lbl.lyricLineGap", "行距", "Line gap");
            Both("multi.hint", "多行时歌词模块会自动变高，画板里的模块同步；开头/结尾用空行占位，在唱歌词不会上下跳。", "Multi-line grows the lyric module and the board with it; blank rows pad the start and end so the active line never jumps.");
            Both("align.left", "居左", "Left");
            Both("align.center", "居中", "Center");
            Both("align.right", "右", "Right");
            Both("weight.light", "细", "Light");
            Both("weight.regular", "常规", "Regular");
            Both("weight.medium", "中等", "Medium");
            Both("weight.semibold", "半粗", "Semibold");
            Both("weight.bold", "粗", "Bold");
            Both("lbl.sameLine", "歌名艺人同框", "Title and artist on one line");
            // spectrum
            Both("sec.spectrum", "频谱", "Spectrum");
            Both("lbl.barsLength", "频谱长度", "Spectrum length");
            Both("lbl.barsHeight", "频谱最大高度", "Spectrum height");
            Both("lbl.barsCount", "条数（0=自动）", "Bar count (0 = auto)");
            Both("lbl.barsThickness", "线条粗细", "Bar thickness");
            Both("lbl.barsAttack", "上升速度", "Attack");
            Both("lbl.barsRelease", "回落速度", "Release");
            Both("lbl.barsGradient", "频谱渐变", "Spectrum gradient");
            Both("lbl.barsEnd", "渐变尾色", "Gradient end");
            Both("lbl.barsColor", "频谱颜色", "Spectrum colour");
            Both("firstrun.title", "关于这个软件", "About this software");
            Both("firstrun.text",
                "您正在使用的是免费开源软件（Lyricard / 浮声），任何人都可以免费下载、使用和查看源代码。\n\n" +
                "如果您是付费购买的，说明卖家在倒卖免费软件：请申请退款并举报该商家。\n\n" +
                "项目地址：https://github.com/Liangpige/Lyricard",
                "Lyricard is free and open source: anyone can download it, run it and read the code.\n\n" +
                "If you paid for it, the seller is reselling free software: ask for a refund and report them.\n\n" +
                "https://github.com/Liangpige/Lyricard");
            Both("app.version", VersionInfo.App, VersionInfo.App);
            Both("app.tip", "Lyricard " + VersionInfo.App + " · 桌面歌词卡片", "Lyricard " + VersionInfo.App + " · desktop lyric card");
            Both("err.settings", "外观设置页打不开，具体原因写在 data\\amc.log 里。", "The appearance page could not be opened; see data\\amc.log for the reason.");

            Both("menu.showHide", "显示 / 隐藏", "Show / hide");
            Both("menu.settings", "个性化设置…", "Appearance…");
            Both("menu.main", "打开主页面", "Open main page");
            Both("nav.home", "主页", "Home");
        Both("nav.appearance", "卡片外观", "Card Look");
        Both("nav.theme", "主题配色", "Theme");
            Both("nav.lyrics", "歌词", "Lyrics");
            Both("nav.settings", "设置", "Settings");
            Both("nav.about", "关于", "About");
            Both("page.home.language", "界面语言", "Language");
            Both("page.settings.fullscreen", "全屏时隐藏", "Fullscreen");
            Both("lbl.hideFullscreen", "有窗口全屏时隐藏卡片", "Hide the card when a window is fullscreen");
            Both("page.settings.ttml", "歌词增强", "Lyric boost");
            Both("lbl.ttml", "优先使用 AMLL 的 TTML 词库", "Prefer the AMLL TTML database");
            Both("ttml.forced",
                "长歌词滚动开启时强制使用 TTML 词库，此项暂时锁定；关掉滚动即可恢复手动设置。",
                "While long-line scrolling is on, the TTML database is forced on and this switch is locked. Turn scrolling off to edit it again.");
            Both("ttml.hint",
                "按播放器给出的歌曲 ID 从 AMLL 公开词库（CC0，只取数据不并代码）取逐词 TTML：它和普通 LRC 一样参与打分（行数与覆盖时长，分数低的让位），没命中自动回落。命中后按每个字/词的时间逐字点亮，不用再等整行。网易云与 QQ 音乐有直接对应，已缓存 {0} 个文件，存放在 data\\ttml。",
                "Looks the player's song id up in the public AMLL TTML database (CC0 data only): a hit is scored against the plain LRC (line count and span, lower score steps aside) instead of overriding it; a miss falls back silently. A hit lights each character/word as its own timestamp arrives, instead of waiting for the whole line. NetEase and QQ Music map directly; {0} file(s) cached in data\\ttml.");
            Both("page.settings.agate", "音频辅助同步（实验性）", "Audio-assisted sync (experimental)");
            Both("lbl.agate", "按人声开口切词", "Wait for the voice before switching");
            Both("agate.hint",
                "到点先不切词：分析系统声音的 300–3400 Hz 电平，等它从「安静的谷」里抬起来再切（最多等 0.8 秒）。不需要麦克风；纯乐器段、念白多的歌可能误判，被等满整窗的行超过三分之一就自动关掉这一首。只影响歌词，不动进度条。",
                "A due line waits: the 300-3400 Hz level of what the machine is playing has to climb out of a quiet gap first (0.8 s cap). No microphone is used; instrumental or spoken-word tracks can be misread, and if more than a third of a song's lines run into the cap the gate switches itself off for that song. Lyrics only — the progress bar is untouched.");
            Both("sec.bass", "低音震动", "Bass shake");
            Both("lbl.bassreact", "跟着低频上下浮动", "Ride the bass");
            Both("lbl.basspreset", "手感预设", "Feel preset");
            Both("bass.preset.off", "关闭", "Off");
            Both("bass.preset.soft", "轻微呼吸", "Soft");
            Both("bass.preset.punch", "Q弹重低音", "Punchy");
            Both("bass.preset.custom", "自定义", "Custom");
            Both("bass.presetHint",
                "换预设会覆盖下面七个值；拖动任意滑块就变成「自定义」。松手才写入 config.ini。",
                "Picking a preset overwrites the seven values below; touching any slider switches the strip to Custom. Values are saved when the mouse is released.");
            Both("lbl.bassgain", "灵敏度", "Sensitivity");
            Both("lbl.bassattack", "起振时间", "Attack");
            Both("lbl.bassrelease", "回落时间", "Release");
            Both("lbl.bassfreq", "弹簧频率", "Spring rate");
            Both("lbl.basszeta", "阻尼比", "Damping");
            Both("lbl.bassoffset", "最大位移", "Max travel");
            Both("lbl.bassscale", "封面缩放", "Cover swell");
            Both("bass.hint",
                "取 20–150 Hz 的低频，整张卡片轻轻上下浮动、封面轻微缩放（文字不缩放）。弹簧式跟随有回弹感，不是简单的线性跟随；按真实时间积分，144 Hz 屏上也是同一个手感。只影响画面，不动进度条。",
                "The 20-150 Hz band nudges the whole card up and down and lets the cover swell; text never scales. The spring overshoots once per kick instead of easing linearly, and it is integrated with real time, so a 144 Hz screen feels the same as 60 Hz. Visual only — the progress bar is untouched.");
            Both("reactor.hint",
                "按频段驱动模块：每个律动器挑一个频段、一个模块属性，独立调弹簧手感。低频取 20–150 Hz，高频取 4–16 kHz；一条连接一行，展开调参数，改完松手才写入 config.ini。",
                "Each reactor connects one band to one module property with its own spring. Low is 20-150 Hz and high is 4-16 kHz; one connection per row, expand to tune it, values are saved when the mouse is released.");
            Both("reactor.add", "新增律动器", "Add reactor");
            Both("reactor.empty", "还没有律动器。点下面按钮加一条，或把旧的低音震动迁移过来。",
                "No reactors yet. Add one below, or migrate the old bass shake.");
            Both("reactor.max", "最多 12 条连接。", "Up to 12 connections.");
            Both("reactor.source", "频段预设", "Band preset");
            Both("reactor.band.full", "全频段", "Full");
            Both("reactor.band.low", "低频", "Low");
            Both("reactor.band.mid", "中频", "Mid");
            Both("reactor.band.high", "高频", "High");
            Both("reactor.band.custom", "自定义", "Custom");
            Both("reactor.startFreq", "起始频率", "Start");
            Both("reactor.endFreq", "结束频率", "End");
            Both("reactor.bandHint", "自定义频段按 FFT 频点取 RMS 能量；拖动时会自动保持至少 5 Hz 间隔。", "Custom bands use the RMS energy of the FFT bins in range; a 5 Hz gap is kept automatically.");
            Both("reactor.low", "低频", "Low");
            Both("reactor.high", "高频", "High");
            Both("reactor.trigger", "触发", "Trigger");
            Both("reactor.trigger.continuous", "连续", "Level");
            Both("reactor.trigger.beat", "踩点", "Beats");
            Both("reactor.trigger.hint", "连续：跟着频段能量走；踩点：每检测到一次鼓点脉冲一下（阈值在「物理手感」里调）。", "Level follows the band energy; Beats fires a pulse per detected kick (threshold lives under Feel).");
            Both("reactor.target", "作用模块", "Module");
            Both("reactor.prop", "属性", "Property");
            Both("reactor.mod.card", "卡片", "Card");
            Both("reactor.mod.cover", "封面", "Cover");
            Both("reactor.mod.lyrics", "歌词", "Lyrics");
            Both("reactor.mod.progress", "进度条", "Progress");
            Both("reactor.mod.title", "歌名", "Title");
            Both("reactor.mod.artist", "艺人", "Artist");
            Both("reactor.mod.controls", "按钮", "Buttons");
            Both("reactor.mod.bars", "频谱", "Bars");
            Both("reactor.prop.offset", "自由位移", "Free offset");
            Both("reactor.angle", "方向角度", "Direction");
            Both("reactor.origin", "基准点", "Anchor");
            Both("reactor.originHint", "缩放和旋转绕这个点发生，默认正中。", "Scale and rotation pivot here; centre by default.");
            Both("reactor.angleHint", "0° 向右，90° 向下，180° 向左，270° 向上。", "0° right, 90° down, 180° left, 270° up.");
            Both("reactor.prop.offsetY", "上下位移", "Offset Y");
            Both("reactor.prop.scale", "缩放", "Scale");
            Both("reactor.prop.opacity", "不透明度", "Opacity");
            Both("reactor.prop.rotation", "旋转", "Rotation");
            Both("reactor.targets.title", "多目标（一行驱动多个属性）", "Several targets");
            Both("reactor.targets.hint",
                 "勾上的属性都会跟着这一行的音量和手感走。幅度是共用的：6 在位移上是 6 px、在旋转上是 6°，混合「px」和「°」记得调小。",
                 "Every ticked property follows this row's signal and feel. Amount is shared: 6 means 6 px on an offset and 6 degrees on a rotation, so keep it small when you mix units.");
            Both("reactor.targets.btn", "多目标…", "Targets…");
            Both("common.ok", "确定", "OK");
            Both("common.cancel", "取消", "Cancel");
            Both("reactor.targets.more", "另加 {0} 个", "+{0}");
            Both("lbl.barsStyle", "频谱样式", "Bar style");
            Both("bars.style.line", "线条", "Bars");
            Both("bars.style.dot", "圆点", "Dots");
            Both("bars.style.mirror", "镜面", "Mirror");
            Both("lbl.barsPeak", "峰值保持", "Peak hold");
            Both("lbl.bgBorderStyle", "描边样式", "Border style");
            Both("border.solid", "实线", "Solid");
            Both("border.dashed", "虚线", "Dashed");
            Both("border.gradient", "渐变", "Gradient");
            Both("border.glow", "发光", "Glow");
            Both("lbl.bgBorderColor", "描边颜色", "Border colour");
            Both("lbl.bgBorderColor2", "描边渐变末端", "Border gradient end");
            Both("reactor.mode", "模式", "Mode");
            Both("reactor.mode.add", "叠加", "Add");
            Both("reactor.mode.scale", "缩放", "Scale");
            Both("reactor.invert", "反相", "Invert");
            Both("reactor.amount", "幅度", "Amount");
            Both("reactor.min", "下限", "Min");
            Both("reactor.max", "上限", "Max");
            Both("reactor.on", "启用", "On");
            Both("reactor.meter", "实时电平", "Live level");

            Both("nav.motion", "律动", "Motion");
            Both("motion.caption", "律动矩阵", "Motion matrix");
            Both("motion.hint",
                "每个律动器挑一个频段、一个模块属性。预设是低频 20–150 Hz、中频 150 Hz–2 kHz、高频 4–16 kHz、全频段 20 Hz–16 kHz，也可以自己填起止频率。调完松手就写入 config.ini。",
                "Each reactor picks a band and a module property. Presets: low 20-150 Hz, mid 150 Hz-2 kHz, high 4-16 kHz, full 20 Hz-16 kHz, or a custom range. Changes save when you let go.");
            Both("motion.test", "测试一下", "Test");
            Both("motion.testHint", "不用放歌，也能看到这一下", "Works without music");
            Both("motion.master", "总开关", "Master");
            Both("motion.masterHint",
                "关闭后所有律动器都不生效，目标回到基准值；外观预设和卡片的样子不受影响。",
                "Turns every reactor off at once and parks targets at their base; look presets and the card's static appearance are untouched.");
            Both("motion.perfFmt", "帧率 {0} fps · 矩阵每帧 {1} ms", "{0} fps · matrix {1} ms/frame");
            Both("motion.perfOff", "总开关已关，矩阵不参与每帧计算（帧率仍在采样）", "Master off; the matrix is parked (frame rate still sampled)");
            Both("motion.perfWait", "正在采样帧率…", "Sampling the frame rate...");
            Both("motion.add", "新增律动器", "Add reactor");
            Both("motion.addHint", "最多 12 行", "Up to 12 rows");
            Both("motion.max", "已经到 12 行上限", "12 rows is the limit");
            Both("motion.empty", "还没有律动器。点下面按钮加一行。", "No reactors yet. Add a row below.");
            Both("motion.conflict.title", "多个控制器作用于同一属性，效果将叠加", "Several reactors share one property; their effects stack");
            Both("motion.preset", "律动预设", "Motion presets");
            Both("motion.presetHint", "只存律动，不动外观；最多 10 条。", "Saves the matrix only, up to 10 presets.");
            Both("motion.presetName", "预设名字", "Preset name");
            Both("motion.save", "保存当前", "Save current");
            Both("motion.defaultName", "律动 {0}", "Motion {0}");
            Both("motion.presetEmpty", "还没有律动预设。", "No motion presets yet.");
            Both("motion.sec.trigger", "触发规则", "Trigger");
            Both("motion.sec.feel", "物理手感", "Feel");
            Both("motion.sec.range", "幅度范围", "Range");
            Both("motion.base", "基准值", "Rest");
            Both("motion.amount", "最大偏移量", "Amount");
            Both("motion.invert", "方向反相", "Invert");
            Both("motion.invertHint", "关闭 = 基准 + 偏移；开启 = 基准 − 偏移。", "Off = rest + amount; on = rest - amount.");
            Both("motion.inverted", "反相", "Inverted");
            Both("motion.stiffness", "弹簧刚度", "Stiffness");
            Both("motion.feel", "手感预设", "Feel preset");
            Both("reactor.threshold", "触发阈值", "Threshold");
            Both("reactor.gain", "灵敏度", "Gain");
            Both("reactor.curve", "响应曲线", "Curve");
            Both("reactor.smoothing", "包络平滑", "Smoothing");
            Both("motion.feel.bouncy", "Q 弹", "Bouncy");
            Both("motion.feel.smooth", "平滑", "Smooth");
            Both("motion.feel.hard", "硬切", "Hard");
            Both("motion.addOnly", "位移和旋转只有叠加模式。", "Offsets and rotation only add.");
            Both("reactor.mid", "中频", "Mid");
            Both("reactor.prop.offsetX", "左右位移", "Offset X");
            Both("page.home.cef", "调试模式启动", "Debug-port start");
            Both("cef.hint",
                "Chromium 内核的播放器带调试端口启动后，能直接读到页面里的播放进度条，比系统媒体时间轴准得多。点按钮会用 --remote-debugging-port 启动它，并顺手打开「进度读取」；如果它已经在播放，会先退出再启动，播放会中断。",
                "A Chromium player started with a DevTools port can be read straight off its own progress bar, far finer than the system media timeline. The button restarts it with --remote-debugging-port and switches the reader on; a player that is already playing is closed first, so playback is interrupted.");
            Both("cef.start", "以调试模式启动「{0}」", "Start \"{0}\" with the debug port");
            Both("cef.state.on", "进度读取：已开启", "Reader: on");
            Both("cef.state.off", "进度读取：未开启", "Reader: off");
            Both("cef.title", "调试模式启动", "Debug-port start");
            Both("cef.needClose",
                "需要先退出「{0}」才能带调试端口重新启动，当前播放会中断。\n\n继续吗？",
                "\"{0}\" has to close before it can restart with the debug port, so playback will be interrupted.\n\nContinue?");
            Both("cef.closeFail", "「{0}」没有在 6 秒内退出，已取消。请手动退出后再点一次。", "\"{0}\" did not close within 6 seconds; nothing was started. Quit it yourself and try again.");
            Both("cef.launchFail", "启动失败：{0}", "Could not start the player: {0}");
            Both("cef.portFail", "已启动，但端口 {0} 在 10 秒内没有响应。可能被占用，或被安全软件拦下。", "The player started but port {0} did not answer within 10 seconds. It may be taken or blocked by security software.");
            Both("cef.verifyFail", "端口是通的，但从「{0}」的页面里读不到在走的进度，已把开关关回去。这个版本可能没把进度写进页面。", "The port answered, but no moving position could be read from \"{0}\", so the switch has been turned back off. This version may not publish progress to the page.");

            Both("page.settings.cdp", "进度读取（实验）", "Progress (experimental)");
            Both("lbl.cdp", "从播放器调试端口读进度", "Read progress from the player's debug port");
            Both("cdp.hint",
                "需要先用 {0} 参数启动播放器（网易云、LX Music 这类 CEF 播放器支持），再打开本开关。读的是页面里的播放进度条（value/max 是浮点秒，比 SMTC 的时间轴准），读不到媒体元素时才退回时间文本；只对当前正在驱动卡片的那个播放器生效，不会串台。调试端口没有鉴权，同机任何程序都能连，所以默认关闭；连不上会自动退回 SMTC，不会报错。",
                "Start the player with {0} first (CEF players such as NetEase or LX Music), then switch this on. The reader takes the page's own progress bar (value/max are float seconds, finer than an SMTC timeline) and only falls back to the time text when there is no media element; it applies to the player driving the card and never to another one. The debug port has no authentication and any local program can connect, so it stays off by default; a failed connection silently falls back to SMTC.");
            Both("page.settings.plugins", "插件状态", "Plugins");
            Both("plugin.none", "未检测到播放器插件（目前只认网易云的 BetterNCM）。装 InfLink-rs 这类插件能让播放器自己给出准确时间轴，比任何绕过方案都稳。", "No player plugins found (only NetEase's BetterNCM is recognised so far). A plugin such as InfLink-rs makes the player publish a real timeline, which beats any workaround.");
            Both("plugin.found", "检测到 BetterNCM：{0} 个插件。{1}", "BetterNCM found: {0} plugin(s). {1}");
            Both("plugin.inflink", "其中包含 InfLink（SMTC 时间轴补全）。", "Including InfLink (timeline fix).");
            Both("plugin.plain", "未见 InfLink；装它可补齐 SMTC 时间轴。", "No InfLink; installing it fixes the timeline.");
            Both("page.settings.fullscreen.hint", "前台窗口铺满卡片所在的那块屏幕时，卡片自动收起，退出全屏后自己回来。其它屏幕上的全屏不影响。", "When a fullscreen window covers the monitor the card sits on, the card steps aside and comes back when you leave fullscreen. Fullscreen on another monitor does not count.");
            Both("page.settings.pausehide", "暂停播放时隐藏", "Hide when paused");
            Both("lbl.hidePaused", "暂停播放时隐藏卡片", "Hide the card while playback is paused");
            Both("page.settings.pausehide.hint", "默认开启。播放器暂停时卡片自动收起，继续播放立刻回来。没有播放会话时仍按原来的空闲规则显示。", "On by default. The card steps aside while the player is paused and returns as soon as playback resumes. With no session at all, the normal idle rules still apply.");
            Both("page.settings.wheel", "卡片滚轮", "Mouse wheel on the card");
            Both("wheel.scale", "缩放卡片", "Scale the card");
            Both("wheel.volume", "系统音量", "System volume");
            Both("wheel.off", "无操作", "Do nothing");
            Both("page.settings.wheel.hint",
                "只对桌面卡片生效。音量指系统总音量（等同音量键），不是单独调某个播放器。",
                "Applies to the desktop card only. Volume is the system master level (same as the volume keys), not one player's slider.");
            Both("page.settings.clickthrough", "交互穿透（让点击落到下层）", "Click-through (let clicks fall through)");
            Both("page.home.startup", "启动", "Startup");
            Both("page.home.autostart", "开机自动启动", "Start at logon");
            Both("page.home.autostart.hint",
                "自启时只驻留托盘：中控页面不会弹，桌面卡片也会等到播放器开始播放才出现。",
                "At logon Lyricard stays in the tray: no main window, and the desktop card only appears once a player starts.");
            // Only used when a *known* player is making sound without publishing a session --
            // i.e. its SMTC switch is off. Someone else's audio (a video, a game) never gets here.
            Both("idle.nosession.line", "♪ 没上报曲目，请开启系统媒体控制",
                 "♪ {0} is playing but publishes no track — turn on its SMTC switch");
            Both("idle.unbound.line", "♪ {0} 未绑定 — 在主页面里勾上它", "♪ {0} is not bound — tick it on the Home page");
            Both("page.home.players", "监听的播放器", "Players");
            Both("page.home.players.hint",
                "勾上的播放器才会驱动卡片；一个都不勾，卡片就不出现。浏览器不会自动加入名单。",
                "Only ticked players drive the card. Tick nothing and no card appears. Browsers are never added automatically.");
            Both("page.home.players.rescan", "重新扫描", "Rescan");
            Both("page.home.players.add", "添加其它播放器…", "Add another player…");
            Both("page.home.players.hide", "收起其它播放器", "Hide others");
            Both("page.home.players.running", "运行中", "running");
            Both("page.home.players.installed", "已安装", "installed");
            Both("page.home.players.missing", "未检测到", "not detected");
            Both("page.home.players.none", "没找到已安装或正在运行的播放器", "No installed or running player found");
            Both("page.home.players.exe", "或输入程序名（如 spotify.exe）", "or type an executable name (e.g. spotify.exe)");
            Both("page.home.players.custom", "自定义", "custom");
            Both("lbl.artTint", "封面色调", "Cover tint");
            Both("lbl.artTintPreset", "色调预设", "Tint preset");
            Both("tint.warm", "暖红", "Warm red");
            Both("tint.cool", "冷蓝", "Cool blue");
            Both("tint.violet", "紫罗兰", "Violet");
            Both("lbl.artTintMix", "色调混合", "Tint mix");
            Both("artSat.off", "饱和度：封面色调开启时不生效", "Saturation: disabled while cover tint is on");
            Both("lbl.artBright", "封面亮度", "Cover brightness");
            Both("lbl.artContrast", "封面对比度", "Cover contrast");
            Both("lbl.artWarmth", "封面色温", "Cover warmth");
            Both("lbl.artHue", "封面色相", "Cover hue");
            Both("lbl.artVignette", "封面暗角", "Cover vignette");
            Both("page.look.radial", "封面频谱", "Cover spectrum");
            Both("lbl.radialOn", "显示", "Show");
            Both("lbl.hideCover", "隐藏封面（只留频谱环）", "Hide the cover (ring only)");
            Both("lbl.pickR", "红", "Red");
            Both("lbl.pickG", "绿", "Green");
            Both("lbl.pickB", "蓝", "Blue");
            Both("lbl.pickAlpha", "透明度", "Alpha");
            Both("lbl.pickRecent", "最近使用", "Recent");
            Both("lbl.pickNoRecent", "还没有用过取色", "No recent colours yet");
            Both("lbl.radialPlace", "位置", "Placement");
        Both("lbl.radialBands", "条幅模式", "Band mode");
        Both("lbl.radialEdge", "条幅样式", "Bar style");
        Both("radial.edge.top", "上", "Top");
        Both("radial.edge.bottom", "下", "Bottom");
        Both("radial.edge.topbottom", "上+下", "Top+bottom");
        Both("radial.edge.left", "左", "Left");
        Both("radial.edge.right", "右", "Right");
        Both("radial.edge.leftright", "左+右", "Left+right");
        Both("lbl.radialReverse", "反向", "Reverse");
        Both("lbl.radialDual", "双频谱对称", "Dual symmetry");
        Both("radial.dual.mirror", "中线对称", "Mirror");
        Both("radial.dual.center", "中心对称", "Centred");
        Both("radial.squareHint", "方形封面：条幅沿所选的一条或两条边排列，跟随封面旋转不适用。", "Square cover: bars grow from the selected edge(s); follow-spin does not apply.");
        Both("radial.b64", "64 条幅", "64 bands");
        Both("radial.mirror", "中线对称", "Mirror");
        Both("radial.center", "中心对称", "Centred");
        Both("radial.outside", "圈外", "Outside");
        Both("radial.inside", "圈内", "Inside");
        Both("lbl.radialFollow", "跟随封面旋转", "Follow cover spin");
            Both("lbl.radialLength", "长度", "Length");
            Both("lbl.radialThick", "线宽", "Thickness");
            Both("lbl.radialGap", "内间距", "Gap");
            Both("lbl.radialGain", "灵敏度", "Gain");
            Both("lbl.minHeight", "最低高度", "Min height");
            Both("lbl.radialColor", "颜色", "Colour");
            Both("radial.hint", "64 条幅各自独立；中线对称是左右镜像；中心对称是隔 180° 成对。都绑在封面上，跟着封面移动、缩放、旋转。", "64 bands are independent; Mirror reflects across the centreline; Centred pairs opposite lines. All bound to the cover.");
            Both("lbl.artshape", "封面样式", "Cover style");
            Both("artshape.circle", "圆形", "Circle");
            Both("artshape.square", "方形", "Square");
            Both("page.lyr.title", "歌词来源", "Lyric sources");
            Both("page.lyr.order", "优先级：本地文件 → QQ → 网易云 → lrclib（英文歌还会额外问酷狗）", "Order: local file → QQ → NetEase → lrclib (Kugou is also asked for Latin titles)");
            Both("page.lyr.local", "本地文件歌词放在：程序目录下的 data\\lrc\\ 文件夹\n歌词文件需要带有时间轴（.lrc，每行以 [mm:ss.xx] 开头）", "Local lyric files go in data\\lrc\\ next to the program\nThe .lrc file needs a timeline (each line starts with [mm:ss.xx])");
            Both("page.lyr.fps", "播放帧率", "Frame rate");
            Both("page.lyr.fps.hint", "卡片刷新上限。60 更顺滑，代价是分层窗口每帧要推一张整图，CPU 与 GPU 占用更高；30 更省电，长句滚动会有轻微台阶。显示器刷新率低于所选项时，实际帧率会跟着显示器走。改完立即生效，不需要重启。", "Upper bound on the card's own refresh. 60 keeps a long line's pan smooth, at the cost of pushing a full bitmap through the layered window every frame; 30 is lighter on the machine and the pan steps slightly. When the monitor runs below the chosen value the card follows the monitor. Takes effect immediately, no restart.");
            Both("page.lyr.cache", "缓存", "Cache");
            Both("page.lyr.cacheval", "首歌词，占用", "tracks, on disk");
            Both("page.lyr.cap", "缓存上限（MB）", "Cache limit (MB)");
            Both("page.lyr.cap.hint", "网络抓来的歌词缓存超过这个大小，就从最旧的开始删；data\\lrc 里你自己放的歌词永远不动。", "When the downloaded lyric cache grows past this size the oldest entries are dropped first. The files you put in data\\lrc are never touched.");
            Both("page.lyr.export", "导出歌词…", "Export lyrics…");
            Both("page.lyr.export.hint", "导出的文件只适合自己备份；整首歌词对外发布涉及版权。", "The exported file is meant for your own backup; publishing whole lyrics has copyright implications.");
            Both("page.lyr.clearcache", "清除歌词缓存", "Clear lyric cache");
            Both("page.lyr.opendir", "打开数据目录", "Open data folder");
            Both("page.lyr.confirm", "确定要清掉全部歌词缓存吗？下次播放会重新联网取词。", "Clear the whole lyric cache? They will be fetched again on next play.");
            Both("page.about.blurb", "Lyricard —— 一张浮在桌面上的歌词卡片。版式是模板，画板里拖出你自己的一张；默认跟 Apple Music，也可以同时盯 11 家播放器。", "Lyricard — a floating lyric card whose layout is a template you drag together. It follows Apple Music by default and can watch any of ten players.");
            Both("page.about.credits", "第三方：歌词来自 QQ 音乐 / 网易云音乐 / lrclib / 酷狗的公开接口，非官方，仅供个人同步显示；图标自绘；字体使用系统字体。", "Third party: lyrics come from the public QQ Music / NetEase / lrclib / Kugou endpoints — unofficial, for personal display only. Icon drawn in code, system fonts.");
            Both("page.about.shortcuts", "快捷键与入口：托盘双击打开主页面 · 右键卡片出菜单 · Esc 关闭当前面板", "Gestures: double-click the tray icon for this page · right-click the card for its menu · Esc closes the current panel");
            Both("page.about.license", "许可", "License");
            Both("sec.feedback", "反馈", "Feedback");
            Both("page.about.feedback",
                "发现了 BUG？或者有什么建议？欢迎到 GitHub 的 issue 区反馈，附上复现步骤和 data\\amc.log 会更快定位。",
                "Found a bug, or have an idea? Open an issue on GitHub; steps to reproduce and data\\amc.log help a lot.");
            Both("about.github", "前往 GitHub", "Open GitHub");
            Both("about.diag", "导出诊断日志…", "Export diagnostics…");
            Both("about.diag.done", "已保存到：\n{0}\n\n日志已脱敏（不含本机路径），可以直接贴进 issue。", "Saved to:\n{0}\n\nThe log is already redacted (no machine paths), so it can be pasted into an issue as is.");
            Both("sec.uninstall", "卸载", "Uninstall");
            Both("page.about.uninstall", "卸载会结束程序、删除 data\\（配置、预设与歌词缓存）以及 exe 本身。你自己放在 data\\lrc、data\\lrc-export 的歌词和 data\\layout.ini（版式模板）会先移到 Lyricard-Backup-… 文件夹，不会被删。", "Uninstalling stops the app, deletes data\\ (settings, presets and the lyric cache) and removes the exe itself. Your own lyrics (data\\lrc, data\\lrc-export) and the layout template (data\\layout.ini) are moved to a Lyricard-Backup-… folder first, not deleted.");
            Both("about.uninstall", "卸载 Lyricard…", "Uninstall Lyricard…");
            Both("menu.refetch", "重新获取歌词", "Fetch lyrics again");
            Both("menu.export", "导出歌词（分享用）", "Export lyrics (for sharing)");
            Both("menu.switchSrc", "换一个歌词源", "Try another source");
            Both("menu.pickLyric", "选择歌词…", "Pick lyrics…");
            Both("color.title", "颜色", "Colour");
            Both("color.hint", "下面是完整色库；也可以直接输 #RRGGBB", "Full palette below; a #RRGGBB value works too");
            Both("color.apply", "应用", "Apply");
            Both("color.reset", "恢复内置色", "Built-in");
            Both("color.bad", "颜色写错了，试试 #RRGGBB 或 #RGB", "Unreadable colour, try #RRGGBB or #RGB");
            Both("sec.update", "更新", "Updates");
            Both("upd.check", "检查更新", "Check for updates");
            Both("upd.checking", "正在检查…", "Checking…");
            Both("upd.latest", "已是最新 {0}", "Up to date ({0})");
            Both("upd.found", "发现新版 {0}（{1} KB）", "New version {0} ({1} KB)");
            Both("upd.download", "下载并安装", "Download & install");
            Both("upd.downloading", "正在下载 {0}%", "Downloading {0}%");
            Both("upd.ready", "下载完成，即将重启安装…", "Downloaded, restarting to install…");
            Both("upd.fail", "检查失败：{0}", "Update check failed: {0}");
            Both("upd.dlFail", "下载失败：{0}", "Download failed: {0}");
            Both("upd.skip", "跳过这个版本", "Skip this version");
            Both("upd.skipped", "已跳过 {0}", "Skipped {0}");
            Both("nav.update", "更新", "Update");
            Both("upd.navTip", "发现新版本 v{0}", "Version {0} is available");
            Both("upd.auto", "启动时检查更新", "Check for updates at startup");
            Both("page.lyr.timing", "总体时间轴微调", "Overall timing");
            Both("lyr.early05", "提前 0.5s", "-0.5s");
            Both("lyr.early01", "提前 0.1s", "-0.1s");
            Both("lyr.late01", "延后 0.1s", "+0.1s");
            Both("lyr.late05", "延后 0.5s", "+0.5s");
            Both("lyr.offset", "总体偏移：{0} 秒（正数=歌词提前）", "Overall offset: {0}s (positive = lyrics earlier)");
            Both("page.lyr.autoclean", "定期清理缓存", "Scheduled cleanup");
            Both("page.lyr.autoclean.on", "按间隔自动清理", "Clean up automatically");
            Both("page.lyr.autoclean.days", "间隔（天）", "Every (days)");
            Both("page.lyr.autoclean.last", "上次清理：{0}", "Last cleaned: {0}");
            Both("page.lyr.autoclean.never", "还没清理过", "never yet");
            Both("page.lyr.autoclean.hint", "到期后会在启动时清一次，之后每小时复查一次。", "Checked once at startup, then hourly.");
            Both("page.lyr.pick", "选择当前歌曲的歌词…", "Pick lyrics for this song…");
        Both("page.lyr.import", "导入本地歌词…", "Import local lyrics…");
        Both("page.lyr.import.filter", "歌词文件 (*.lrc)|*.lrc", "Lyrics files (*.lrc)|*.lrc");
        Both("page.lyr.import.ok", "已导入到 data\\lrc：{0}", "Imported to data\\lrc: {0}");
        Both("page.lyr.import.none", "当前没有正在播放的歌曲。", "No song is playing right now.");
        Both("page.lyr.import.fail", "导入失败：{0}", "Import failed: {0}");
            Both("cand.loading", "正在搜索…", "Searching…");
            Both("cand.empty", "没有找到候选歌词", "No candidates found");
            Both("cand.count", "共 {0} 个候选，按匹配度排序", "{0} candidates, best match first");
            Both("cand.unknownArtist", "未知艺人", "Unknown artist");
            Both("menu.lyricEarly", "歌词提前 0.1s", "Lyrics 0.1s earlier");
            Both("menu.thisEarly", "这首歌词提前 0.1s", "This song 0.1s earlier");
            Both("menu.thisLate", "这首歌词延后 0.1s", "This song 0.1s later");
            Both("page.look.songoff", "单曲歌词偏移单独调节", "Per-song lyric offset");
            Both("lbl.songOffOn", "启用单曲偏移", "Enable per-song offsets");
            Both("page.look.songoff.hint", "最终偏移 = 总体偏移 + 单曲偏移（例：总体 1.0、单曲 -0.5 → 这首用 0.5）。开关关着时，下面的按钮和右键菜单都只改总体值；已保存的单曲值不会被删，只是暂时不生效。", "Final offset = overall + per-song (e.g. overall 1.0 with a -0.5 song gives 0.5). With the switch off, the buttons below and the right-click nudge change the overall value only; saved per-song values are kept but ignored.");
            Both("btn.songOffList", "查看已有…", "Saved offsets…");
            Both("lbl.songOffNow", "这首：{0} 秒", "This song: {0}s");
            Both("menu.lyricLate", "歌词延后 0.1s", "Lyrics 0.1s later");
            Both("menu.bigger", "放大", "Bigger");
            Both("menu.smaller", "缩小", "Smaller");
            Both("menu.fadeMore", "更透明", "More transparent");
            Both("menu.fadeLess", "更不透明", "Less transparent");
            Both("menu.clickthrough", "交互穿透（屏蔽卡片交互）", "Click-through (ignore the mouse)");
            Both("ct.off", "关闭", "Off");
            Both("ct.full", "全部穿透", "Everything");
            Both("ct.transport", "只留按钮", "Buttons only");
            Both("ct.hint", "「全部穿透」时卡片完全不接鼠标；「只留按钮」时卡片透传，只有下面那排按钮（上一首/播放/下一首）还能点。滚轮在两种穿透下都用不了。",
                 "\"Everything\" makes the whole card transparent to the mouse. \"Buttons only\" pushes clicks through everywhere except the transport row, so pause/next still work. The wheel is off in both.");
            Both("menu.autostart", "开机自启", "Start with Windows");
            Both("menu.close", "关闭卡片", "Close card");
            Both("menu.cancel", "取消", "Cancel");
            Both("menu.quit", "退出", "Quit");

            Both("export.title", "歌词已导出", "Lyrics exported");
            Both("export.body", "导出 {0} 首，已存在跳过 {1} 首，纯音乐/空文件跳过 {2} 首。\n想看效果就把文件挪到 data\\lrc",
                 "Exported {0}, skipped {1} already present, {2} instrumental/empty.\nMove them into data\\lrc to use them.");

            Both("settings.title", "个性化设置", "Appearance");

            Both("sec.ui", "界面", "Interface");
            Both("sec.entry", "入口与快捷键", "Entry & shortcuts");
            Both("sec.text", "文字", "Text");
            Both("sec.bar", "进度条", "Progress bar");
            Both("sec.art", "封面", "Artwork");
            Both("sec.card", "卡片", "Card");
            Both("sec.behavior", "行为", "Behaviour");
            Both("sec.presets", "预设", "Presets");

            Both("sec.text", "文字", "Text");
            Both("rail.board", "画板", "Canvas");
            Both("sec.general", "常规", "General");
            Both("sec.compat", "兼容", "Compatibility");
            Both("rail.title", "歌名", "Title");
            Both("rail.artist", "艺人", "Artist");
            Both("rail.lyrics", "歌词", "Lyrics");
            Both("rail.buttons", "按钮", "Buttons");
            Both("rail.preset", "预设", "Presets");
            Both("rail.card", "卡片", "Card");
            Both("rail.art", "封面", "Cover");
            Both("rail.motion", "律动", "Motion");
                        Both("sec.art", "封面", "Artwork");
            Both("sec.card", "卡片", "Card");
            Both("lbl.lang", "界面语言", "Language");
            Both("lang.auto", "跟随系统", "System");
            Both("lang.zh", "中文", "中文");
            Both("lang.en", "English", "English");

            Both("uninst.title", "卸载", "Uninstall");
            Both("uninst.confirm",
                 "将退出卡片、删除开机自启、删除配置与歌词缓存，并删除程序本身。\n你自己放在 data\\lrc、data\\lrc-export 的歌词和 data\\layout.ini（版式模板）会先移到 Lyricard-Backup-… 文件夹，不会被删。\n确定要卸载吗？",
                 "This stops the card, removes the startup entry, deletes the config and lyric cache, and deletes the program itself.\nYour own lyrics (data\\lrc, data\\lrc-export) and the layout template (data\\layout.ini) are moved to a Lyricard-Backup-… folder first, not deleted.\nUninstall now?");
            Both("uninst.done",
                 "已卸载：关闭了 {0} 个运行中的副本，开机自启已清除（{1}），删除了 {2} 个数据目录。",
                 "Uninstalled: closed {0} running copy(ies), startup entry cleared ({1}), {2} data folder(s) removed.");
            Both("uninst.kept",
                 "你的歌词已移到：\n{0}",
                 "Your lyrics were moved to:\n{0}");


            Both("lbl.titleSize", "歌名字号", "Title size");
            Both("lbl.titleWeight", "歌名粗细", "Title weight");
            Both("lbl.titleFont", "歌名字体", "Title font");
            Both("lbl.artistFont", "作者字体", "Artist font");
            Both("lbl.lyricFont", "歌词字体", "Lyrics font");
            Both("font.title", "选择字体", "Choose a font");
            Both("font.default", "默认字体", "Default font");
            Both("font.search", "搜索字体", "Search fonts");
            Both("font.empty", "没有匹配的字体", "No matching fonts");
            Both("font.hint", "选择系统已安装的字体；默认字体跟随系统。歌词与歌名可以分别设置。",
                 "Pick an installed font; the default follows the system. Title and lyrics can differ.");
            Both("lbl.gradient", "文字渐变", "Text gradient");
            Both("lbl.gradientEnd", "渐变尾色", "Gradient end");
            Both("lbl.gradientAngle", "渐变角度", "Gradient angle");
            Both("gradient.hint", "起点是本页选的文字颜色；角度 0° 从左到右，90° 从上到下。",
                 "The start is this page's text colour; 0° runs left→right, 90° top→bottom.");
            Both("lbl.titleColor", "歌名颜色", "Title colour");
            Both("lbl.artistSize", "作者字号", "Artist size");
            Both("lbl.artistWeight", "作者粗细", "Artist weight");
            Both("lbl.artistMax", "作者长度上限", "Artist max chars");
            Both("align.left", "左", "L");
            Both("align.center", "中", "C");
            Both("align.right", "右", "R");
            Both("lbl.artistColor", "作者颜色", "Artist colour");
            Both("lbl.lyricSize", "歌词字号", "Lyrics size");
            Both("lbl.lyricWeight", "歌词粗细", "Lyrics weight");
            Both("lbl.adapt", "背景明暗变化时颜色变化", "Colours follow the backdrop");
            Both("lbl.adaptFollow", "跟随背景明暗", "Follow the backdrop");
            Both("lbl.toneMode", "明暗颜色变化", "Light / dark colours");
            Both("tone.backdrop", "跟随背景明暗", "Follow backdrop");
            Both("tone.cover", "跟随封面明暗", "Follow cover");
            Both("tone.off", "关", "Off");
            Both("lbl.toneLight", "亮时颜色", "On light");
            Both("lbl.toneDark", "暗时颜色", "On dark");
            Both("tone.hint", "按来源亮度在亮/暗两色之间切换；关掉就用手选颜色。", "Switches between the two colours by source brightness; Off uses the hand-picked colour.");
            Both("lbl.adaptLight", "亮背景时颜色", "On a light backdrop");
            Both("lbl.adaptDark", "暗背景时颜色", "On a dark backdrop");
            Both("lbl.adaptFillLight", "填充条 · 亮背景", "Fill on light");
            Both("lbl.adaptFillDark", "填充条 · 暗背景", "Fill on dark");
            Both("lbl.adaptTrackLight", "轨道条 · 亮背景", "Track on light");
            Both("lbl.adaptTrackDark", "轨道条 · 暗背景", "Track on dark");
            Both("lbl.adaptTrackHint", "轨道色留空 = 半透明洗色（暗背景 30% 白 / 亮背景 30% 深灰），不会和填充条混成一条。", "Leave the track empty for a 30% wash (white on dark, dark grey on light) so it never melts into the fill.");
            Both("lbl.lyricColor", "歌词颜色", "Lyrics colour");

            Both("lbl.barLength", "进度条长度", "Bar length");
            Both("lbl.barScale", "长度", "Length");
            Both("lbl.progressStyle", "进度条样式", "Progress style");
            Both("bar.style.line", "细线", "Line");
            Both("bar.style.pill", "胶囊", "Pill");
            Both("bar.style.glow", "发光", "Glow");
            Both("bar.style.segment", "分段", "Segments");
            Both("lbl.barRadius", "圆角", "Corner radius");
            Both("lbl.barThickness", "粗细", "Thickness");
            Both("lbl.barColor", "轨道颜色", "Track colour");
            Both("lbl.barFill", "填充颜色", "Fill colour");

            Both("lbl.artSize", "大小", "Size");
            Both("lbl.coverSize", "封面大小", "Cover size");
            Both("lbl.btnSize", "按钮大小", "Button size");
            Both("lbl.artSat", "饱和度", "Saturation");
            Both("lbl.artHiCut", "高光压制", "Highlight cut");
            Both("lbl.textShadow", "文字阴影（浅色壁纸用）", "Text shadow (for light wallpapers)");
            Both("sec.songAnim", "换歌动效", "Track change");
            Both("hint.songAnim", "换歌时让几个模块各自入场，而不是整卡重来。总开关关掉就全部不动。",
                 "Animate the modules as a new track starts. The master switch turns all of them off.");
            Both("lbl.songAnim", "换歌时播放动效", "Play on track change");
            Both("lbl.animTitle", "标题上滑淡入", "Title slides in");
            Both("lbl.animCover", "封面缩放淡入", "Cover grows in");
            Both("lbl.animLyric", "歌词淡入", "Lyrics fade in");

            Both("lbl.scale", "整体缩放", "Scale");
            Both("lbl.opacity", "整体不透明度", "Opacity");
            Both("lbl.controlsColor", "下方按钮颜色", "Button colour");
            Both("lbl.clearBg", "透明背景（只留文字）", "Transparent background");
            Both("lbl.bgMargin", "背景边缘余量", "Background margin");
            Both("lbl.bgBorder", "背景描边", "Card outline");
            Both("lbl.bgBorderWidth", "描边粗细", "Outline width");
            Both("look.bgMargin.hint", "面板向四周多留的空白（DIP），0 = 贴着内容。只改面板大小，不动模板里的模块位置；透明背景打开时随整组收起。",
                 "Empty space the panel keeps on every side (DIP). 0 hugs the content. Only the panel grows; module positions never change, and the setting is inert while the background is transparent.");
            Both("sec.bg", "面板", "Panel");
            Both("lbl.bgOpacity", "背景不透明度", "Panel opacity");
            Both("lbl.bgSource", "背景样式", "Panel style");
            Both("opt.bgArt", "跟随封面", "From cover");
            Both("opt.bgSolid", "纯色", "Solid");
            Both("opt.bgGrad", "渐变", "Gradient");
            Both("opt.bgFrost", "柔雾", "Frost");
            Both("lbl.bgFrostBlur", "柔雾模糊", "Frost blur");
            Both("lbl.bgFrostMix", "颜色混合", "Colour mix");
            // Card colours. These belong to 卡片外观 and its presets; the control room has
            // its own StudioTheme (the studio.theme.* keys below) and never touches these.
            Both("sec.theme", "主题配色", "Colour theme");
            Both("hint.theme", "一键把文字、按钮、进度条、频谱都换成同一套色；打开下面的开关后，每换一首歌都会按新封面重新取色。", "Re-colours the text, buttons, bar and spectrum in one go; switch the follow option on to re-sample the artwork on every track.");
            Both("theme.gold", "暗金", "Gold");
            Both("theme.mint", "薄荷", "Mint");
            Both("theme.rose", "樱粉", "Rose");
            Both("theme.steel", "冷灰", "Steel");
            Both("theme.sky", "天青", "Sky");
            Both("theme.follow", "跟随封面取色（换歌自动变色）", "Follow cover colours (re-tints each track)");

            // Control-room themes (StudioPalette). Desktop cards are deliberately absent:
            // this is the lighting of the editor, not a look preset for the lyric card.
            Both("studio.theme.hero.title", "给这间工作室，换一种光线。", "A new light for the studio.");
            Both("studio.theme.hero.subtitle", "五套沉静的暗色，只属于中控。桌面卡片保持原样。", "Five muted palettes for the control room alone. Desktop cards stay as they are.");
            Both("studio.theme.pick", "选择一种气质", "Choose a mood");
            Both("studio.theme.current", "使用中 · {0}", "In use · {0}");
            Both("studio.theme.lead", "点选即换。侧栏、标题、按钮与各个设置页一起换色；桌面卡片不受影响。", "Click to switch. The sidebar, headings, buttons and settings pages follow; desktop cards are untouched.");
            Both("studio.theme.ink", "松墨", "Pine Ink");
            Both("studio.theme.ink.note", "墨绿 · 陶土", "Bottle green · clay");
            Both("studio.theme.indigo", "靛夜", "Indigo Night");
            Both("studio.theme.indigo.note", "靛蓝 · 瓷光", "Indigo · porcelain");
            Both("studio.theme.plum", "梅绛", "Plum Dusk");
            Both("studio.theme.plum.note", "绛紫 · 杏色", "Aubergine · apricot");
            Both("studio.theme.amber", "栗棕", "Chestnut");
            Both("studio.theme.amber.note", "咖啡 · 旧铜", "Coffee · old brass");
            Both("studio.theme.slate", "石墨", "Graphite");
            Both("studio.theme.slate.note", "石墨 · 银灰", "Graphite · silver");
            Both("lbl.bgRadius", "圆角大小", "Corner radius");
            Both("lbl.bgFollow", "跟随程度", "Cover blend");
            Both("lbl.bgColor", "底色", "Base colour");
            Both("lbl.bgGradColor", "渐变末端", "Gradient end");
            Both("lbl.bgGradAngle", "渐变角度", "Gradient angle");
             Both("look.bg.hint", "跟随封面：用封面主色渐变到底色，跟随程度 0 = 完全用底色；纯色只用底色；渐变从底色到渐变末端。上面的透明背景是这张卡的总开关：打开时面板不存在，下面的项会收起；关掉就回来。",
                 "From cover blends the album colour into the base colour (0 = base colour only). Solid uses the base colour alone. Gradient runs base -> end at the given angle. The transparent-background switch above is this card's master switch: turn it on and the panel is gone, so everything below collapses; turn it off to bring it back.");
            Both("lbl.artBlur", "封面模糊", "Cover blur");
            Both("lbl.spin", "封面旋转", "Spin artwork");

            Both("lbl.autostart", "开机自启", "Start with Windows");
            Both("lbl.listenAll", "监听所有播放器", "Listen to all players");

            Both("preset.prompt", "给这套外观起个名字", "Name this look");
            Both("preset.save", "保存当前", "Save current");
            Both("preset.reset", "恢复默认", "Reset defaults");
            Both("preset.clearAll", "全部删除", "Delete all");
            Both("songoff.empty", "还没有单独调过的歌。播放时用卡片右键的「这首歌词提前 / 延后」，或者歌词页的按钮调一下，就会出现在这里。", "Nothing tuned yet. Nudge a song from the card's right-click menu (or the lyrics page) while it plays and it will show up here.");
            Both("songoff.count", "共 {0} 首", "{0} song(s)");
            Both("songoff.clearAsk", "确定删除全部单曲偏移吗？删除后这些歌会回到全局偏移。", "Delete every per-song offset? Those songs will fall back to the global one.");
            Both("preset.resetHint", "只把外观数值恢复成默认，不动卡片布局，也不删预设。",
                 "Resets the look values only; the card layout and the presets stay as they are.");
            Both("preset.defaultName", "预设 {0}", "Preset {0}");
            Both("preset.empty", "还没有预设 —— 上面起个名字，点「保存当前」把现在这套外观存下来",
                 "No presets yet — type a name above, then hit “Save current”.");
            Both("preset.table", "已保存的预设", "Saved presets");
            Both("preset.tableHint", "点名称可以直接改名；改完点空白处或按回车保存。", "Click a name to rename it; click away or press Enter to save.");
            Both("preset.col.name", "名称", "Name");
            Both("preset.col.action", "操作", "Action");
            Both("preset.apply", "套用", "Apply");
            Both("preset.renameHint", "点击改名，最多 14 个字", "Click to rename, 14 characters max");

            Both("footer.live", "改动即时生效", "Changes apply instantly");
            Both("btn.done", "完成", "Done");
            Both("btn.reset", "恢复默认", "Restore defaults");
            Both("board.apply", "应用", "Apply");
            Both("board.cancel", "取消", "Cancel");
            ExtraStrings();
        }

        // CultureInfo.CurrentUICulture follows the system locale, which can differ from the
        // Windows display language (this machine reports en-US there while the UI is zh-CN),
        // so "follow the system" has to ask Win32 for the UI language instead.
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern ushort GetUserDefaultUILanguage();

        public static bool SystemIsChinese()
        {
            try
            {
                int primary = GetUserDefaultUILanguage() & 0x3FF;
                return primary == 0x04;   // LANG_CHINESE
            }
            catch
            {
                try { return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh"; }
                catch { return false; }
            }
        }

        public static void Resolve(int pref)
        {
            Preference = pref;
            if (pref == LangAuto) Current = SystemIsChinese() ? LangZh : LangEn;
            else Current = (pref == LangZh) ? LangZh : LangEn;
        }

        public static string T(string key)
        {
            Dictionary<string, string> d = (Current == LangZh) ? Zh : En;
            string v;
            if (d.TryGetValue(key, out v)) return v;
            if (Zh.TryGetValue(key, out v)) return v;
            return key;
        }

        public static string F(string key, params object[] args)
        {
            return string.Format(T(key), args);
        }
    }
}
