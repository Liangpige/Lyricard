# Lyricard · 浮声

[![Build](https://github.com/Liangpige/Lyricard/actions/workflows/build.yml/badge.svg)](https://github.com/Liangpige/Lyricard/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-3da639.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078d6.svg)](docs/compatibility.md)
[![Version](https://img.shields.io/badge/version-v1.1.3-blue.svg)](https://github.com/Liangpige/Lyricard/releases)
[![Runtime](https://img.shields.io/badge/runtime-.NET%20Framework%204.x-512bd4.svg)](docs/compatibility.md)

**一张浮在桌面上的歌词卡片。**

![](docs/readme/card.png)

Lyricard（中文名「浮声」）是一个 Windows 10/11 桌面歌词工具。它通过系统媒体会话（SMTC）读取正在播放的歌曲，把歌名、歌词、封面、进度条和按钮画成一张可自由排版的桌面卡片。程序是单个 exe，使用系统自带的 .NET Framework 4.x，不安装、不要管理员权限、没有第三方运行库；配置、模板、歌词缓存和日志都放在 exe 旁边的 `data\` 里。

它支持 Apple Music（Windows 版）、Spotify、网易云音乐、QQ 音乐、酷狗音乐、MD3Music、Salt Player、LX Music、MusicBee、Myune Music 和 Windows 媒体播放器共 11 家播放器。只读取系统媒体会话，不注入播放器，也不读取播放器内存。

![Lyricard 工作室 · 主页](docs/readme/home.png)

中控是一间安静的夜间工作室：深墨绿作底，旧金只留给细小的标题与刻度，青瓷色只标记当前选中的一项。左侧是书脊式导航，右侧每一页都有独立的页头、留白与节奏；切换与展开都只做轻微、可预期的动效。想换一种光线，可以在「主题配色」里给中控自己挑一套暗色——桌面卡片仍保有自己的配色。

---

## 快速开始

Release 页面有三类文件：

| 文件 | 说明 |
| --- | --- |
| `Lyricard-v<版本>.zip` | 完整包，含 `INSTALL.md`、`LICENSE`、`README.md`、`Make shortcut.cmd`、`SOURCE.txt` 等 |
| `Lyricard-v<版本>.exe` | 只有程序本体；放到任意有写权限的目录即可运行 |
| `sha256sums.txt` | 上面两个文件的 SHA-256 |

1. 解压到有写权限的目录，例如 `%USERPROFILE%\Apps\Lyricard`；不建议放在 `C:\Program Files` 这类需要管理员权限的位置。
2. 运行 `Lyricard.exe`。主页面第一次手动打开时会提示一次「免费开源软件」说明，关掉后不再出现。
3. 需要桌面快捷方式时运行包里的 `Make shortcut.cmd`（等价于 `Lyricard.exe --shortcut desktop`）。程序启动时还会在 exe 同目录生成并校验 `Lyricard.lnk`，可以直接使用。
4. 打开播放器播放歌曲，卡片会出现在屏幕右上角。没有播放会话时桌面保持干净；托盘图标和主页面是入口。
5. 主页打开「开机自动启动」后，会在 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 写入自启项；自启时只驻留托盘，不弹主页面。

完整安装、卸载和排错说明见 [INSTALL.md](INSTALL.md)。

## 卡片操作

| 操作 | 效果 |
| --- | --- |
| 左键拖动空白区域 | 移动卡片，位置会被记住 |
| 滚轮 | 由「设置 → 常规 → 卡片滚轮」决定：缩放卡片（0.55×–2.2×）/ 系统总音量 / 无操作 |
| 点击进度条 | 跳转播放位置（播放器支持时） |
| 右键卡片 | 打开主页面、重新获取歌词、换一个歌词源、选择歌词…、歌词提前/延后、交互穿透、关闭卡片、取消 |
| 托盘图标 | 双击打开主页面，右键是与卡片相同的菜单 |
| Esc | 关闭当前打开的面板 |

右键里的「歌词提前/延后」默认改的是总体偏移；打开「单曲歌词偏移单独调节」后，它会改成只改当前这首歌，并记下来。

**交互穿透** 有三档：

- 关闭：卡片正常响应鼠标。
- 全部穿透：卡片完全不接鼠标，点击落到下层窗口，适合放在壁纸或全屏游戏上。
- 只留按钮：卡片其余部分透传，只有底部「上一首 / 播放暂停 / 下一首」还能点。

两种穿透下滚轮都不可用；从托盘菜单或主页面可以改回来。

**暂停与全屏**：

- 「暂停播放时隐藏」默认开启：暂停后卡片约 70 ms 收缩淡出，继续播放后恢复显示。没有播放会话时仍按空闲规则处理。
- 「有窗口全屏时隐藏卡片」只针对卡片所在的那块屏幕，退出全屏后卡片自己回来。
- 显示缩放改变后，隐藏着的卡片收不到 `WM_DPICHANGED`。程序会对比窗口的真实 DPI 与 WPF 认为的 DPI，一旦不一致就带原参数自动重启一次；日志里会留下 `dpi drift` 和 `dpi restart`。双击快捷方式同样会先检查一次。

## 外观

中控窗口是 800×540 DIP 的自绘界面，默认是深墨绿与旧金的夜间配色：左侧是主页 / 卡片外观 / 主题配色 / 律动 / 歌词 / 设置 / 关于七项书脊导航，右侧是内容区。卡片外观与设置把子页做成页头下方的横排编号索引——卡片外观有十个独立页面（从「01 画板」到「10 预设」），设置分「01 常规 / 02 兼容」——选中的索引以青瓷色轻轻亮起。窗口四角有 14 px 圆角，关闭只隐藏到托盘，不退出进程。

### 中控主题配色

![中控 · 主题配色](docs/readme/studio-theme.png)

一级导航「主题配色」换的是**中控自己**的光线：侧栏、页头、卡片底色、文字、按钮、开关、取色页与浮层一起换装。它不会改写桌面卡片的颜色、布局或卡片外观预设，也不参与「跟随封面取色」。

五套预设都压低了饱和度，颜色只落在墙面、书脊、标题与小面积的强调上：

- **松墨**（默认）：墨绿墙面、陶土与旧铜，像一本精装书的夜读灯。
- **靛夜**：夜蓝墙面与瓷蓝点缀，适合偏爱冷调的工作台。
- **梅绛**：深紫褐配一丝杏色，安静但略带暖意。
- **栗棕**：咖啡色墙面与旧铜、蜂蜜色，像木桌上的暖灯。
- **石墨**：中性炭灰与银灰，几乎只剩下明暗、纸张纹理与排版的秩序。

点选即换，侧栏、页头、按钮与各设置页立即一起变色，并以一段很短的明暗落定收尾。选择保存在 `config.ini` 的 `StudioTheme`（`ink` / `indigo` / `plum` / `amber` / `slate`），未知值回退到 `ink`。它**不在** `LookPairs()` 或外观预设中；桌面歌词卡片自己的五套配色仍在「卡片外观 → 卡片 → 主题配色」。

### 画板与模板

![](docs/readme/board.png)

卡片版式是一份可编辑的模板（`data\layout.ini`）。画板上能看到所有模块：封面、歌名、艺人、专辑、歌词、进度条、按钮、频谱条。拖动模块、改尺寸上限、增删模块之后，按「应用」才会写进模板并重排卡片。

- 拖到一半的改动是草稿：切去别的外观页再回来还在，只有「应用」或「取消」会清掉草稿。
- 画板与卡片按同一尺度绘制；画板放不下会横向滚动，不会缩小。
- 同一套尺寸上限也放在画板页：歌名/艺人/歌词长度、封面大小、进度条长度、按钮大小、频谱长度和最大高度。
- 「封面样式」在画板页选择圆形或方形；方形在画板上立即生效。
- 右键画板上的模块可以显示/隐藏、删除或添加模块。删掉的模块在模板里真的消失，不会下一帧又被恢复出来。
- 对齐、同框、长度上限、尺寸这类直接写模板的改动，会同步刷新画板草稿；之后再去拖动画板不会把刚改的值顶回去。

### 卡片外观 · 卡片、主题与面板

| 外观 · 卡片 | 主题配色 |
| --- | --- |
| ![](docs/readme/appearance-card.png) | ![](docs/readme/theme.png) |

**卡片页**：整体缩放、整体不透明度、文字阴影、换歌动效。换歌动效总开关在卡片页，下面分别控制「标题上滑淡入」「封面缩放淡入」「歌词淡入」，默认打开。触发时机是内容真正换到新歌的那一刻，不是切歌请求发出的瞬间。

**卡片自身的主题配色**：暗金 / 薄荷 / 樱粉 / 冷灰 / 天青五套预设，以及「跟随封面取色（换歌自动变色）」。一键套色会同时写歌名、艺人、歌词、按钮、进度条填充和频谱/环绕频谱颜色；之后仍可逐项手调。打开跟随封面后，每次换封面都会重新取色，手调的颜色会在下一首歌被覆盖（这是设计行为）。这里的颜色属于桌面卡片；中控的五套配色在上一节，两者互不影响。

**面板**在卡片页下方的同一张卡里：

- 「透明背景（只留文字）」是整张面板的总开关；勾上时下面各项整个收起。
- 可调背景不透明度、圆角大小、背景样式：跟随封面 / 纯色 / 渐变 / 柔雾。跟随封面会用封面主色渐变到底色，「跟随程度」0 等于完全用底色。
- 柔雾背景把封面放大后模糊再铺到面板下方，可调模糊半径和颜色混合；它和封面图一样在换封面时算一次。
- 背景描边可选实线 / 虚线 / 渐变 / 发光，可调描边粗细（1–4 DIP）与颜色；渐变模式用第二个颜色作终点。发光是叠一层更宽的半透明轮廓，不用每帧运行的模糊特效。
- 「背景边缘余量」把面板向四周多留一点空白，模块位置不动；调 0 就是贴着内容。
- 卡片整体没有投影，只有封面外圈可选的柔光（`ArtHalo`，挂在不旋转的封面容器上）。

### 歌名、艺人与歌词

| 外观 · 歌名 | 外观 · 歌词 |
| --- | --- |
| ![](docs/readme/appearance-name.png) | ![](docs/readme/appearance-lyrics.png) |

歌名、艺人、歌词三页结构相同：字号、五档粗细（细 / 常规 / 中等 / 半粗 / 粗）、字体族、对齐（左 / 中 / 右）、颜色、文字渐变。字体选择器列出系统已安装的字体，每行用自己的字体预览，并带搜索框；选「默认字体」会回到卡片内置字体。测量文字宽度和裁剪省略号时用的粗细与字体族，和实际绘制是同一个，所以长标题不会提前截断。

- 歌名页有「歌名与艺人同框」。
- 文字渐变开启后，用当前文字色作起点、尾色作终点，按 0–360° 角度生成渐变；自适应明暗开关仍然生效。
- 颜色行的色块可以直接点，也可以按旁边的 `…` 进入取色页手工调（见下文）。
- **歌词矢量轮廓**（默认关闭）：开启后歌词改用矢量轮廓绘制，切换动效结束回到静止时不会再出现像素级轻微跳动；笔画比系统文字略柔。只影响歌词，不改变标题和艺人，支持多行歌词、长歌词滚动、逐字高亮、文字渐变和自适应颜色，配置键为 `LyricOutline`，也会随外观预设保存。
- **多行歌词**是一个总开关，打开后才会显示行数 1–5、在唱行、非在唱颜色/不透明度、在唱字号倍率、行距这些设置。只有开启且行数大于 1 时模块才会变高，紧接着把下方模块一起下移，画板和卡片使用同一份尺寸计算。在唱行固定在设定的那一行，前后行补空行，切歌时不会上下跳。
- **显示译文**（外观 → 歌词的独立卡片）：打开「多行歌词显示译文」后，在唱行下方按「附加行顺序」填入当前句翻译、下一句歌词或当前句音译。三项可分别启用/停用、上移下移；优先取排在前面的类型，该句没有内容就按顺序回退。翻译和音译作为原文的附属行，不参与演唱行计数、滚动和逐字高亮。需要歌词数据里带有翻译/音译（QQ、网易云部分歌曲、本地 LRC 的 `[>zh]` / `[<ja-Latn]` 扩展行与同时间戳译文、TTML 的 `x-translation` / `x-roman`）。
- **单行歌词显示译文**：同在「显示译文」卡片里，只对单行歌词模式生效。开启后歌词模块固定为两行高度，第一行原文、第二行译文；没有译文时保持两行高度，原文垂直居中。原文长句横向滚动时译文保持不动。下方可调译文不透明度、字号倍率和行距。
- 两个显示译文开关展开/收起设置时会像其他卡片一样平滑过渡，不整页重排。
- 「显示译文」卡片最下方有三个可选开关（默认关闭）：**长译文滚动**让超出宽度的译文按自身长度横向滚动，与原文滚动互不影响；**占位译文显示原文**在译文只有 `//` 这类占位符时，于译文行显示该句原文；**相同译文也显示**允许显示与原文完全相同的译文（只影响译文，不影响音译）。对应配置键为 `LyricExtraScroll`、`LyricExtraPlaceholderOriginal`、`LyricExtraSameText`，都会随外观预设保存；旧歌词缓存升级后会用 `#extra=3` 重新取一次。
- **长歌词滚动**默认开启：单行歌词超出框宽时不用省略号截断，而是随当前行的进度把整行从左侧平移到右侧，末尾正好露出最后一句。首句、末句都不会被甩出框外。
- 连续两行文字相同也会正常滚动（按行号或文字变化判断），不会卡住。

### 进度条、按钮、频谱

- 进度条有四种样式：细线 / 胶囊 / 发光 / 分段；可调圆角、粗细、填充色、轨道色，填充与轨道还支持背景明暗自适应。轨道色留空时使用 30% 透明度的洗色（暗背景 30% 白 / 亮背景 30% 深灰），不会和填充色混成一条线。
- 按钮颜色只认按钮颜色键，不再跟着歌词色走；频谱颜色只认频谱颜色键。空值就是各自的默认色。
- 频谱条是真实音频：WASAPI loopback 采集系统输出 → 1024 点 FFT → 对数分箱（约 40 Hz–16 kHz）→ 缓冲区峰值，快起慢落。采集失败、设备切换或静音时整排归零，不会伪造波形。
- 频谱页可调条数、线宽、最小高度、上升/回落速度、颜色、渐变尾色，以及样式（线条 / 圆点 / 镜面）和「峰值保持」。镜面样式从竖直中线向两边延伸；峰值保持会在每根条顶部加一顶短帽，回落速度跟主体自己走。切换样式或峰顶帽时会重建几何缓存。
- 六个外观页（歌名 / 艺人 / 歌词 / 进度条 / 按钮 / 频谱）都有「背景明暗变化时颜色变化」：一个开关加亮/暗两色（进度条分填充与轨道两对）。采样的是卡片外圈 6 px 的真实屏幕像素，约 10 Hz，用 0.55/0.47 回差；开关打开时对应的手选颜色行变灰，手选值不会删除。卡片隐藏或关闭透明背景时不采样。

### 封面与封面频谱

| 封面 | 封面频谱 |
| --- | --- |
| ![](docs/readme/appearance-cover.png) | ![](docs/readme/cover-spectrum.png) |

封面可以是圆形唱片（会慢慢转）或方形封套（不转），形状在画板页选。封面页可调：旋转开关、模糊（0–40）、饱和度、高光压制、色调开关（暖红 / 冷蓝 / 紫罗兰预设、混合程度）、亮度、对比度、色温、色相、暗角。所有像素处理都在新封面的那一次解码里完成（192×192），之后逐帧没有成本；模糊烘进位图，圆盘/封套的边缘和环始终是矢量。

「封面频谱」不是单独模块，而是挂在封面容器里的环形频谱：可开关、可放圈外或圈内、可 180° 反向、条幅可选 64 条独立 / 32 条中线对称 / 32 条过圆心对称、方形封面可选六种贴边与双边对称、跟随封面旋转、长度、最低高度、线宽、间距、灵敏度、颜色，以及亮/暗颜色变化。打开「隐藏封面（只留频谱环）」后只藏封面图像本身，环和频谱仍留着；隐藏时封面柔光也会清掉，不会悬空留一圈光。

### 律动

| 律动矩阵 | 展开一行 |
| --- | --- |
| ![](docs/readme/motion.png) | ![](docs/readme/motion-detail.png) |

律动矩阵把音频频段映射到卡片属性：每一行选频段（全频段 20 Hz–16 kHz、低频 20–150 Hz、中频 150 Hz–2 kHz、高频 4–16 kHz，或自定义起止频率）、作用模块（卡片 / 封面 / 歌名 / 艺人 / 歌词 / 进度条 / 按钮 / 频谱）和属性（自由位移、缩放、旋转、不透明度），再调方向角度、基准值、最大偏移、反相、弹簧起振/回落、阈值、灵敏度、响应曲线、包络平滑。

- 「触发」可选连续或踩点。踩点是检测一次鼓点脉冲一下（能量上升沿、带不应期），阈值在「物理手感」里调；首帧只播种不触发，避免开唱瞬间连打十几下。
- 属性行右侧的「多目标…」可以让同一行同时驱动其他属性；主目标锁定不可改，幅度共用，混用 px 和 ° 时要自己调小。
- 顶部总开关一次停用全部律动，目标回到基准值，外观预设和卡片的样子不受影响。旁边实时显示帧率和矩阵每帧耗时。
- 行可以新增、删除、单行启停；最多 12 行，带实时电平条、「测试一下」（不用放歌也能看动作）和折叠的物理手感/幅度范围。律动预设单独保存，最多 10 条，不改变外观。

### 取色页

![](docs/readme/color-picker.png)

任何颜色行右边的 `…` 现在会在中控里打开一个独立的取色页，不再弹旧式小窗口：

- HSV 方块 + 色相条 + 红/绿/蓝滑杆，可以直接拖，也可以改 HEX 值和 RGB 数值框。
- 填充类颜色（进度条、频谱、封面频谱、面板、描边）额外有透明度滑杆；文字颜色只有不透明色。
- 拖动时实时预览在卡片上，但打开页面期间不写配置；点「确定」才保存并把颜色记入「最近使用」，点「取消」把原值写回，配置和最近使用都不变。
- 最近使用颜色以 `;` 分隔保存，去重、最新在前，最多 12 条。
- 取色页有自己的返回位置，取消或确定后回到原先的颜色页面。

### 预设

![](docs/readme/presets.png)

预设保存的是整套外观状态（`LookPairs()` 里的所有外观键 + 模板 base64），最多 10 条。

- 起名点「保存当前」，表格里可点名称直接改名（回车或点空白处保存），「套用」应用，「×」删除。
- 套用预设时先把所有外观开关置为关，再覆盖预设里写下的键；预设里没有的新功能一律是关的，不会继承上一次套用的残留。因此想要「透明卡片」，套用后打开透明背景，再「保存当前」覆盖即可。
- 「恢复默认」只重置外观数值，不动卡片模板，也不删已保存的预设。
- 律动预设单独一页保存，不混进外观预设。

### 背景明暗、字体与其它

- 背景明暗自适应见「频谱」一节的说明；阈值和采样是基于真实屏幕像素做的，不读取壁纸文件。
- 卡片透明背景的点击按逐像素 alpha 穿透：透明背景时只有文字和控件能点，空白区域会落到下层窗口。
- 新用户第一次运行的默认值就是一套完整外观（0.73 缩放、0.94 不透明度、92 px 封面、封面形状圆形等），另外预置 5 套外观预设（老版本布局 / 作者自用2 / 作者自用3 / 作者自用 / 作者自用4）和 1 套律动预设（01）；旧用户的 `config.ini` / `layout.ini` 不会被覆盖，已有预设也不会被改。
- 中控「主页」可以切界面语言：跟随系统 / 中文 / English。`auto` 使用 Windows 显示语言（`GetUserDefaultUILanguage`），不是 .NET 的当前线程文化。

## 播放器

![](docs/readme/players.png)

主页「监听的播放器」总是列出全部 11 家：Apple Music、Spotify、网易云音乐、QQ 音乐、酷狗音乐、MD3Music、Salt Player、LX Music、MusicBee、Myune Music、Windows 媒体播放器。没装的显示「未检测到」、开关不可点；默认勾选 Apple Music，当前正在运行的会显示「运行中」。

- 检测走两路：运行中的 SMTC 会话进程，以及开始菜单 / App Paths / 卸载注册信息。列表每 4 秒对一次进程表，播放器开或关都会自己刷新，不用点「重新扫描」。
- 绿色版播放器（例如 LX Music 的压缩包版）不写开始菜单和卸载项。它第一次**运行过**之后，程序会把 main module 的 exe 路径记进 `config.ini` 的 `PlayerPath.<key>`，之后关着也显示「已安装」，还能用主页的调试模式启动。
- 「添加其它播放器…」可以自己填 exe 路径或 AUMID。浏览器媒体会话永远不会自动加入名单；要绑定可以手动加，但默认不显示 B 站之类的网页媒体。
- 所有播放器共用系统 SMTC；不会向播放器注入代码或读取内存。**有的播放器要先在它自己的设置里打开「系统媒体控制 / SMTC / 任务栏歌词」**，否则这里收不到会话。Apple Music、Spotify、Windows 媒体播放器默认开启；网易云、QQ 音乐、酷狗通常要去各自设置里打开。

### 会话、按钮与容错

一个 AUMID 可能挂多个 SMTC 会话（网易云常见：真会话 + 几个空壳）。选会话时按「播放状态 + 时间轴 + 位置是否在前进」打分，并且要求挑战者连续两轮领先才切换；位置正在前进的会话不会被抢走。每次切会话都会重置封面管线，所以粘滞判定是必要的。

- 单次属性读取上限 1500 ms；属性或时间轴读取失败时，同一播放器沿用上次的标题、艺人、时长，只有换播放器才丢弃。
- 同一播放器的多个会话共用签名时，优先用对象引用判断当前会话，不用签名认错人。
- `transport` 发出前/暂停/下一首/上一首命令后，会在同 AUMID 的候选会话上重试一次（**不跨播放器**），并比对状态和位置是否真的动了；日志里写 `transport <cmd> ok= moved= aumid=`。
- 占位标题（`Loading`、`加载中`、`缓冲中` 等）当作「无新信息」，沿用上一次真实歌名，只记一行日志。
- 暂停/播放状态切换不依赖事件回调：轮询线程正常每 1 秒/2 秒等一次，但每 200 ms 用一次轻量探针 `GetPlaybackInfo()` 看状态，一变就立即读取。实测从按系统媒体键到卡片恢复约 0.4–0.55 秒（剩余延迟在播放器和系统侧）；探针间隔再小不会再快，只会多花 CPU。

### 进度、时钟与偏移

卡片不直接显示播放器的原始位置，而是用自己的时钟走：

- 会话报告一个位置时，记下锚点和锚点时间；之后靠时钟推算，SMTC 的值只在跳变足够大时重锚。普通歌曲 2 秒死区、2–4 秒按 40% 拉，超过 4 秒才硬对齐。
- **换歌从 0 开始**：切歌那一轮先播种 0，随后 8 秒内只接受与本时钟相差 2.5 秒以内的上报，其余用自己预测的位置并记一行 `zero-start hold`。这样从中间续播的前一两秒可能先显示 0，之后追上；好处是任何「切歌后还报上一首位置」的播放器都不会把进度条甩到中间。
- 被钉死位置的播放器（网易云、Myune Music 等）不会触发 resync：`Players.ShouldResync` 要求报数真的跳变或移动才重锚；旧版「只前进 / 3 秒不后退」的守卫已经删掉，它正是越到后面歌词越提前的根因。
- 播放器报告的延迟按播放器单独补偿：Apple Music 1.6 秒，Myune Music 1.0 秒，其他播放器为 0。这是实测后按播放器调的固定值，不是全局补偿。Myune 的桌面歌词比它自己发出的 SMTC 上报早约 1 秒，同一份 LRC 在它那里对、在卡片上整首晚 1 秒；苹果 3~8 秒才跳一次位置，也有自己的上报滞后。
- Apple Music 的时间轴按整秒刷新、间隔不均，单独用 8 个按 LastUpdatedTime 归一化的采样做平均时钟（AppleMusicClock）：同类时轴发布才累加，换歌、暂停/恢复、跳变 ≥1.5 秒时立即重置；平均后才加 1.6 秒报告延迟。播放期间完整 SMTC 读取间隔为 500 毫秒（其他播放器 1 秒，空闲 2 秒）。
- 酷狗不发布可靠位置，进度只走自己的时钟，不读 `%APPDATA%\Kugou8\Kugou.ini` 里的位置；它的 ini 只在需要时取 `LastPlayingSongHash` 查时长。
- 曲末锁存位置，等下一首真的开始再解锁，避免结尾抖动。

**手动偏移**分两层：

- 歌词页「总体时间轴微调」：提前 0.5 / 提前 0.1 / 延后 0.1 / 延后 0.5，写全局 `LyricOffset`。
- 「单曲歌词偏移单独调节」：打开后，卡片右键菜单和下面的四个按钮只改当前这首歌的单曲偏移，并记在 `config.ini` 里；「查看已有…」列出所有调过的歌，可改名、逐条改偏移、删除。最终偏移 = 总体偏移 + 单曲偏移（例：总体 1.0、单曲 -0.5 → 这首用 0.5）。关掉开关只是不生效，已保存的单曲值不会删。

程序不做自动偏移猜测：试过按播放器滞后建模、自由运行时钟等方案，都没能统一，最后保留手动两层偏移。

### 网易云：调试模式启动与高精度进度（实验）

有些客户端不把真实进度写进系统会话（网易云、酷狗、以及部分版本的 QQ 音乐），卡片只能靠自走时钟估算。主页的「调试模式启动『网易云音乐』」会用播放器自己的 exe 带 `--remote-debugging-port=9222` 重新启动，并顺手打开设置 → 兼容 → 进度读取（实验）：

- 正在播放的网易云会先退出，播放会中断；如果它已经在跑、又没带调试端口，程序会先请手动退出再重试，不会偷偷强杀。
- 按钮会通过 `PlayerLaunch` 校验端口、等待就绪，并等确认页面里的进度在走之后才启用「进度读取：已开启」。启动成功的窗口会折到任务栏。
- 读取的是页面里的 `<input type="range">` 的 `value`/`max`（单位秒）；只有正在驱动卡片的播放器才生效。在播放器里拖进度条，卡片会立刻跳过去。读取每 400 ms 轮询，采样按年龄补偿；连不上或数值不刷新时自动退回系统时间轴。
- 调试端口没有鉴权，同机程序都能连，所以默认关闭。
- 思路与四层探测参考了 [Lilt2](https://github.com/shanger-shimeng/Lilt2)（上若拾梦 / Finnley_evokia），在此致谢。

如果网易云的 SMTC 完全不可用，`config.ini` 里保留了 `NetEaseWindowMode=True` 这个兜底开关（界面没有入口）：它改读网易云窗口标题里的「歌名 - 艺人」，播放状态看进程音频，时长从播放队列或歌词末行推算。代价是按钮失效、封面走 QQ 兜底、时长可能估错，所以不推荐日常使用。

## 歌词

![](docs/readme/lyrics.png)

### 来源与本地文件

歌词来源优先级：本地 `data\lrc\` 是**最高且权威**的来源，命中就直接用，绕过网络缓存和负缓存；其余并行问 QQ 音乐、网易云音乐、酷狗、lrclib（中文歌顺序 QQ → 网易云 → 酷狗 → lrclib，英文歌 lrclib 优先）。lrclib 的精确接口查不到时会自动退到搜索接口，再按同一套打分与门槛筛选。第一个过门槛的胜出，再给 0.7 秒宽限让更高分翻盘；单个源 4 秒超时。命中缓存后不联网。

- 本地歌词放在程序目录下的 `data\lrc\`，文件名用 `歌名 - 艺人.lrc`。只写时间轴歌词：每行以 `[mm:ss.xx]` 开头，纯文本歌词不接受（日志会写 `local file has no timed lines (plain text?)`）。
- 播放中往 `data\lrc` 放、改、删 `.lrc` 会自动静默热更新当前歌曲歌词（1 秒内生效，不联网、不闪「正在搜索歌词」）；文件改坏时保留上一份可用歌词并记日志。
- 歌词页的「导入本地歌词…」可以直接把电脑里的 `.lrc` 复制进 `data\lrc`，自动命名为当前歌的「歌名 - 艺人.lrc」；导入后按上面的热更新规则立刻生效，不用手改文件名。
- 本地文件按 BOM → 严格 UTF-8 → GBK(936) 依次解码，中文不会乱码。
- 本地文件不受「片段过滤」影响（那是给网络结果的），只覆盖半首也照用。
- 同名歌曲按**原始文件名**在 ` - ` / ` – ` / ` — ` 处拆标题和艺人：艺人相似度 ≥0.45 才算命中；同名但不同艺人的文件压到 0.60，低于门槛，自动退回网络源。标题本身含分隔符时会扫描所有分隔符位置取标题相似度最高的切法；文件名没有分隔符的保留一个标题前缀兜底（0.90）。
- 双语的 `.lrc`（原文、译文、罗马音分行并列，或译文晚 1–3 秒）：原文仍是演唱行，同时间戳的译文/音译和 `[>zh]` / `[<ja-Latn]` 扩展行作为附加行保留，由「显示译文」决定是否展示；时间戳错开的译文按文字体系判主语言后也存为附加行，不再直接丢弃。
- 「换一个歌词源」跳过当前源重取一次，这次不写缓存；跳过本地文件也不写，避免网络版永久压住自己的 `.lrc`。
- 「导出歌词（分享用）」把缓存导出到 `data\lrc-export\`（`歌名 - 艺人.lrc`，剥掉内部头），**不会写进 `data\lrc`**，避免被本地源接管导致换源失效；想自用请手动挪过去。
- 「选择歌词…」列出候选与匹配度（≥0.88 绿色、≥0.70 琥珀色），选中后固定下来。

### 匹配、打分与清洗

- 网络结果按五维打分：歌名（原名 / 去括号 / 去装饰等形态取最高）×2、艺人 ×1、时长 ×1、专辑 ×0.4。只有两边都报专辑时专辑维度才计入，否则这一维整体消失，分数与旧版一致。专辑侧目前只有网易云和 iTunes 提供；播放器侧的专辑从会话的 `Album` 一路传进歌词查询。
- 接受门槛：歌名 ≥0.80 且（艺人 ≥0.45，或艺人 ≥0.30 且时长差 ≤8 秒）。另有一扇「专辑加成」门：标题 ≥0.95、专辑 ≥0.90 且时长不冲突时可放行同名翻唱；时长差 >3.5 倍直接判 0；不到 60 秒的试听版丢弃；版本标签（live / DJ / 伴奏等）不同打 0.92；拿不到时长封顶 0.78。
- 明确写着纯音乐的标题直接显示「纯音乐」状态，不联网找词：中文标题含「纯音乐 / 纯音 / 伴奏」（繁简均可），或括号内带 `Instrumental`、`Off Vocal`、`Karaoke`、`Inst.` 标记。只识别括号里的版本限定，不误伤只是名字里带 Instrumental 的普通歌曲；本地 `.lrc` 仍然优先。
- 同名异艺人的兜底只用于「完全没有同艺人候选」的情况。如果已经通过艺人/专辑门槛的同曲候选返回空歌词、不足 3 行或明确标了纯音乐，就不再拿同名异艺人的歌词来补，宁可显示无词也不贴错词。
- 分数映射成七档（完美 / 极高 / 很高 / 高 / 中 / 低 / 很低），日志记录 `mt=`，方便对账。歌词若把三行以上塞进三秒会被降权，避免「挤成一团」的假歌词胜出。
- 搜索分三级：`歌名 + 艺人 + 专辑` → `歌名 + 艺人` → 只搜歌名；三级结果按「歌名 + 艺人 + 时长」去重后统一打分，末级兜底不会把翻唱当原唱。
- 歌名和艺人的繁简归一化只作用于汉字；韩文、日文假名、拉丁、带重音的希腊字母等非汉字字符保持原样，因此韩语本地歌词和网络匹配不会被破坏。
- **署名行与演唱标注行不是歌词**，解析阶段就丢掉：以作词/作曲/编曲/制作/监制/出品/混音/母带/和声/各类乐器/特别支持/鸣谢/感谢/Lyrics by 等开头且不超过 30 字的行；不超过 8 字且以冒号结尾的人名标注（例如「银：」）；整行在括号里且包含「未经许可 / 授权 / 版权 / 著作权 / 翻录 / ALL RIGHTS」等法定措辞。日志会记 `lyrics dropped N credit line(s)`。
- 网络失败（连接重置、超时等）会立即重试一次；仍失败时不会写成「没有歌词」的 6 小时负缓存，取词后 4 秒和 12 秒各再试一次，换歌即放弃。切歌后网络失败清除旧的 `.miss`。
- 本地歌词没有时间轴时不会平均铺开；2026-11-28 已确认不做静态铺满。

### 歌词增强：AMLL TTML 与音频辅助

设置 → 兼容里有两项实验功能：

- **歌词增强（优先使用 AMLL 的 TTML 词库）**：按各平台歌曲 ID 从 AMLL 公开词库取 TTML（CC0，只取数据不并代码），和平台 LRC 一起打分（行数 + 覆盖时长，分低的让位），没命中就照旧用平台 LRC。TTML 命中后按每个字/词的时间逐字点亮，不需要等整行。缓存 `data\ttml\`，未命中记 7 天负缓存。长歌词滚动开启时该项会暂时锁定为关。
- **音频辅助同步（实验性，按人声开口切词）**：到点先不切词，分析系统声音 300–3400 Hz 电平，等它从「安静谷」里抬起来再切（最多等 0.8 秒，不需要麦克风）。纯乐器段或念白多的歌可能误判，被等满整窗的行超过三分之一就自动关掉这一首。只影响歌词，不动进度条。

## 设置

| 设置 · 常规 | 设置 · 兼容 |
| --- | --- |
| ![](docs/readme/settings-general.png) | ![](docs/readme/settings-compat.png) |

- **常规**：交互穿透三档、卡片滚轮三档、全屏时隐藏、暂停播放时隐藏。
- **兼容**：AMLL 歌词增强、音频辅助同步、进度读取（实验）、插件状态（网易云 BetterNCM 等检测）。
- 主页：界面语言、开机自动启动、调试模式启动「网易云音乐」、监听的播放器列表、重新扫描、添加其它播放器。
- 关于：检查更新、启动时检查更新、导出诊断日志、卸载、反馈入口。
- 歌词页底部：「播放帧率」30/60 两档，默认 60。只有在长句正在平移、且上限为 60 时才按 60 fps 绘制，其余时候是 30 fps。60 时卡片分层窗口每帧推整张位图，长句平移更顺，CPU/GPU 占用更高；30 更省电但长句会有轻微台阶。实际帧率还会受显示器刷新率限制，改完立即生效，不用重启。
- 歌词页中部：总体时间轴微调、单曲歌词偏移单独调节、缓存统计/上限（MB，超限按最旧删除；手放在 `data\lrc` 的不动）、导出歌词、打开数据目录、选择当前歌曲歌词、按间隔自动清理。

## 隐私、更新与卸载

- **无遥测、无账号、无统计**。联网只发生在取歌词（本地文件、QQ、网易云、酷狗、lrclib、AMLL 词库）、封面兜底（iTunes、QQ）和更新（GitHub Releases API 及其 CDN）。
- 日志 `data\amc.log` 会记录歌名、艺人、专辑名和歌词接口的请求结果（查询串里带有歌名），排错时需要这些；贴到 issue 前请先自行确认能否公开。日志不记账号，不做播放历史汇总；本机路径在写盘前替换为 `%APPDATA%` / `%APPDIR%` 这类占位符，超过 5 MB 自动轮转为 `amc.log.1`。关于 → 导出诊断日志导出的是同一份内容。
- 注册表只写 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Lyricard`（开机自启，可在主页或托盘关闭）。权限是 `asInvoker`，不需要管理员。
- **exe 没有代码签名**，SmartScreen 或杀软首次运行可能提示。请只从本仓库 Releases 下载并用发行页的 SHA-256 校验。内置更新器检查 GitHub 最新 release，只下载 zip 里的 exe 并核对 GitHub asset 的 SHA-256 摘要，缺摘要或校验不过直接拒绝并提示手动下载；旧的离线签名校验已在 v0.5.12 整套删除。更新包优先通过 GitHub Releases API 的资产地址（由 API 302 到 CDN）下载，避开 `github.com` 直链；检查与下载超时分别为 30 秒和 60 秒，下载失败自动重试一次，启动时的静默检查失败会在 30 秒后再试一次；下载阶段失败显示「下载失败：…」。
- 卸载：托盘菜单「卸载…」或 `Lyricard.exe --uninstall [--silent]`。它会停掉所有副本、删除开机自启、把 `data\lrc`、`data\lrc-export`、`layout.ini`/`layout.ini.prev` 移到同目录的 `Lyricard-Backup-<时间戳>\`，再删除其余 `data\`、exe（延时删除）和变空的目录；旧版留在 `%APPDATA%` 的文件夹不会动。
- 第一次手动打开主页面时会提示一次这是免费开源软件；付费购买请退款并举报卖家。自启和 `--background` 不弹这个提示。

## 性能与限制

- 卡片是分层窗口，透明背景时每帧把整张画面推给桌面合成器；13% 左右单核 CPU 的占用主要来自这里，改用更低帧率只能省一部分。真正要省得改渲染架构，目前没做。
- 帧率只有两档：`FrameCap >= 60 && 长句正在平移 ? 60 : 30`（长句滚动时按上限走，其余时候不降帧）。
- 只认 Windows 媒体会话（SMTC）；浏览器标签永不自动入列。网易云、酷狗和部分 QQ 音乐版本不报位置，进度靠本地推算；歌词拿不到时会明确显示三种状态：`♪ Waiting for music`、`♪ Instrumental · no lyrics`、`♪ No lyrics available`。
- 封面处理只在换封面时做一次；自动背景采样只在卡片可见时运行。双屏、混合 DPI、150% 缩放和 Win10 的实测组合见 [docs/compatibility.md](docs/compatibility.md)。
- 更多能力边界见 [docs/known-limitations.md](docs/known-limitations.md)。

## 自己编译

仓库没有工程文件，用 Windows 自带的 C# 编译器直接构建：

```bash
# 在 Git Bash / MSYS 中：只编译到 bin\
bash build.sh

# 编译并部署到指定目录（先结束正在运行的 Lyricard）
LYRICARD_INSTALL="/path/to/install" bash build.sh

# 另外打发行 zip（并复制到桌面、清掉桌面其它版本的 Lyricard-v*.zip）
bash build.sh dist

# 没有 bash 时：读取 build.sh 的版本号和源文件清单进行编译
powershell -NoProfile -ExecutionPolicy Bypass -File tools\build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\build.ps1 -Deploy "E:\path\to\install"
```

- 纯 C# 5、WPF 无 XAML、无第三方库、无 NuGet。`build.sh` 里是显式源文件清单，新增 `.cs` 记得加进去；版本号只在 `build.sh` 的 `VERSION` 一处，构建脚本会生成 `src/VersionInfo.g.cs`。
- `bash tools/smoke.sh` 编译后跑冒烟测试（解析、多行窗口、更新器换文件、卸载保留歌词与版式、配置回退、取色/封面等）。`cmd /c tools\test.cmd` 是本地和 CI 共用的完整入口：配置往返 + 布局自检 + 冒烟，任一失败返回 1。
- 构建字节可复现：同一份源码和同一个 `csc.exe` 编译两次，exe 的 SHA-256 相同；`build.sh dist` 两次得到同一个 zip。原理和验证见 [docs/reproducible-build.md](docs/reproducible-build.md)，发行 zip 里有 `SOURCE.txt` 记录版本、commit、编译器哈希和每个源文件的 SHA-256。
- 拆分重构有守卫：`bash tools/motion-check.sh` 比较两个 revision 的方法名多重集和代码行增长，`.git/hooks/pre-commit` 会在看起来像拆分的提交上强制跑；`tools/install-hooks.sh` 可安装钩子。`MOTION_SKIP=1 git commit` 可跳过一次。
- CI（`.github/workflows/build.yml`）在 `windows-latest` 上跑 `tools/test.cmd`；Git-Bash 会改写 `/r:...` 这类参数，`build.sh` 里已设 `MSYS2_ARG_CONV_EXCL="*"`。

## 文档

| 想知道什么 | 看这里 |
| --- | --- |
| 支持哪些系统 / 播放器 / DPI、哪些组合没测过 | [docs/compatibility.md](docs/compatibility.md) |
| 它在我电脑上写了什么、会把什么发到网上 | [docs/privacy.md](docs/privacy.md) |
| 为什么某些事「就是这样」、哪些是能力边界 | [docs/known-limitations.md](docs/known-limitations.md) |
| 卡片不出现 / 没歌词 / 对不上时间，怎么查 | [docs/troubleshooting.md](docs/troubleshooting.md) |
| 构建为什么可复现、SOURCE.txt 怎么用 | [docs/reproducible-build.md](docs/reproducible-build.md) |
| 歌词匹配与可靠性、时钟与位置模型 | [docs/lyric-reliability.md](docs/lyric-reliability.md)、[docs/clock-and-position.md](docs/clock-and-position.md) |
| 模块化分层与扩展点 | [docs/MODULAR-PLAN.md](docs/MODULAR-PLAN.md) |
| 每个版本的对外说明 | [docs/release-notes-v*.md](docs/) |

## 许可与致谢

MIT，见 [LICENSE](LICENSE)。

歌词来自 QQ 音乐 / 网易云音乐 / 酷狗 / lrclib 的公开接口与 AMLL 公开词库（只取数据不并代码），均为非官方接口，仅供个人同步显示；图标与界面素材自绘，字体使用系统已安装字体。

调试端口读取（`src/CdpBridge.cs`）的四层探测思路参考 [Lilt2](https://github.com/shanger-shimeng/Lilt2)（上若拾梦 / Finnley_evokia），按其「不用署名」的意愿保留行内致谢。

## English

**Lyricard** is a floating lyrics card for Windows 10/11. It reads the current track from the system media session (SMTC), so it never injects into or reads memory from the player. One exe, no installer, no admin rights, no third-party runtime — it uses the .NET Framework 4.x that ships with Windows. Everything it writes lives in a `data\` folder next to the exe.

![card](docs/readme/card.png)

- **11 players**: Apple Music, Spotify, NetEase Cloud Music, QQ Music, Kugou, MD3Music, Salt Player, LX Music, MusicBee, Myune Music and Windows Media Player. The home page lists all of them and refreshes every 4 seconds; portable players (e.g. LX Music) are remembered once they have actually run once.
- **Editable layout**: the card is driven by `data\layout.ini`; the Board page lets you drag every module (cover, title, artist, album, lyrics, progress bar, buttons, spectrum bars), apply/cancel, add or remove modules, and change size limits and the cover shape. Unsaved drags survive switching pages; only Apply or Cancel drops them.
- **Appearance has ten independent pages**: Board, Card, Title, Artist, Lyrics, Progress bar, Buttons, Spectrum, Cover, Presets. The Card page has a panel with cover-tinted / solid / gradient / frost backgrounds, solid / dashed / gradient / glow outlines, rounded corners, opacity and margin, five colour themes and a "follow cover" toggle; the Cover page has a circular spectrum widget around the cover and a "hide cover artwork" switch that leaves only the ring.
- **Colour picker**: every colour row opens an in-app HSV picker page with hue / saturation / brightness, RGB and HEX input, an optional alpha slider for fill colours, live preview on the card, 12 recent colours, and a Cancel/Apply confirmation.
- **Lyrics**: local `data\lrc\*.lrc` files are authoritative and checked first (UTF-8 or GBK, must be time-tagged); otherwise QQ Music, NetEase, Kugou and lrclib are queried in parallel. Matching uses title, artist, duration and album with a seven-tier match type; credit lines (作词/作曲/编曲/制作/混音/…, short "name:" labels and copyright notices) are dropped during parsing. Optional AMLL TTML lyrics (CC0) can add per-character karaoke timing. Per-song and global lyric offsets are adjustable.
- **Clock**: progress comes from an anchor plus a free-running clock, not from raw SMTC values. The first eight seconds after a track change only accept reports near the predicted position, so fake early positions from players like QQ Music are ignored. Per-player report-lag compensation is applied for Apple Music (1.6 s) and Myune Music (1.0 s). Pause/play changes are picked up by a light 200 ms probe instead of waiting for the full poll.
- **Motion**: a WASAPI-loopback → 1024-point FFT → log-band spectrum drives a reactor matrix that can modulate card / cover / title / artist / lyrics / progress / buttons / spectrum properties (offset, scale, rotation, opacity), with continuous or beat-triggered mode and multi-target rows.
- **Privacy / updates**: no telemetry, no accounts. The only network calls are lyric lookups, cover fallbacks and the GitHub Releases API. `data\amc.log` records titles, artists and albums for diagnosis; paths are redacted and the file rotates at 5 MB. The only registry write is the per-user `Run` entry for autostart. The exe is not code-signed; verify the SHA-256 from the release page. The built-in updater verifies GitHub's SHA-256 asset digest.
- **Build**: `bash build.sh` compiles with the in-box `csc.exe` and an explicit source list; set `LYRICARD_INSTALL` to deploy. `bash build.sh dist` produces the release zip. Builds are byte-reproducible. MIT licensed.
