# Lyricard

**一张浮在桌面上的歌词卡片。** 默认盯着 Apple Music，也能跟网易云、QQ 音乐、酷狗、MD3Music、LX Music、Spotify、Myune Music 等 11 家播放器 —— 谁在播就显示谁。

[![Build](https://github.com/Liangpige/Lyricard/actions/workflows/build.yml/badge.svg)](https://github.com/Liangpige/Lyricard/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-3da639.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078d6.svg)](#快速使用)
[![Version](https://img.shields.io/badge/version-v0.5.16-blue.svg)](https://github.com/Liangpige/Lyricard/releases)
[![Dependencies](https://img.shields.io/badge/dependencies-none-success.svg)](#自己编译)

![](docs/card.png)

零安装、零管理员权限、无外部运行时依赖：单个 exe + 系统自带的 .NET Framework 4.x，配置与歌词缓存都放在 exe 同目录的 `data\`。

---

## 外观页：十个停靠点

v0.4 把「外观」拆成左栏十个独立页面，v0.4.9 把「律动」独立成主导航的一栏，v0.5.0 又把它扩成调制矩阵 —— 外观仍是 **画板 / 卡片 / 歌名 / 艺人 / 歌词 / 进度条 / 按钮 / 频谱 / 封面 / 预设**。点哪一项换哪一页，标题跟着写成「外观 · 画板」；左栏逐条淡入，切页有一瞬间的淡入。

- **画板**：拖动、应用/取消、添加模块、刷新，以及全部「模板尺寸」（歌名/艺人/歌词长度上限、封面大小、进度条长度、**按钮大小**、频谱长度与最大高度）和**封面样式（圆形/方形）** —— 选方形，画板里的封面框当场变方。
- 板上的拖动是**草稿**：没点「应用」就切去别的页再回来，位置还在；只有「应用」「取消」会清掉它。
- **预设**：保存当前 / 点胶囊套用 / ×删除 / **恢复默认**（只重置外观数值，不动模板，也不删预设）。

## 一张卡片，由你自己摆

v0.3 起，卡片的版式不再是写死的，而是**一份可编辑的模板**（`data\layout.ini`）。

- 「外观」页顶部既是**画板**：卡片上的每个模块（封面 / 歌名 / 艺人 / 专辑 / 歌词 / 进度条 / 按钮 / 律动条）都用虚线框画出来，拖到哪就是哪。
- 拖完点 **应用** 才写进模板并重排卡片；**取消** 撤销上一次应用；**刷新** 让画板重新读取当前模板（丢掉没应用的拖动）。
- 画板与卡片是 **1:1 同尺度**，同一个框在两边像素数一致；画板放不下就横向滚动，不会偷偷缩小。
- 卡片大小跟着内容走：模块移到哪，卡片就长到哪，不再保留空白边。
- 右键任意框：显示/隐藏、删除、添加模块。
- 三个「长度上限」把文字模块的框宽按字符数算好 —— 框就是文本框，超出部分加省略号。

![](docs/board-centered.png)

## 外观

分割线上方是需要点「应用」的模板项（模块几何、长度上限），下方是改动立即生效的外观项：

| 分组 | 可调 |
| --- | --- |
| 画板 | 模块几何、长度上限、封面大小、进度条长度、按钮大小、频谱尺寸、封面样式 |
| 卡片 | 整体缩放、整体不透明度、透明背景、文字阴影、**背景边缘余量**（面板到内容的空白）、**背景描边开关与粗细**（1–4 DIP，加粗不挤内容）、**换歌动效**（标题上滑淡入 / 封面缩放淡入 / 歌词淡入）、**主题配色**（5 套预设 + 跟随封面取色） |
| 面板 | **背景不透明度**、**背景样式**（跟随封面 / 纯色 / 双色渐变 / 封面柔雾）、**圆角大小**、**跟随程度**、底色、渐变末端、渐变角度（0–360°）、**描边样式**（实线 / 虚线 / 渐变 / 发光）与描边颜色、柔雾的模糊半径与混合程度 |
| 进度条 | 样式（细线/胶囊/发光/分段）、圆角、粗细、填充色、轨道色、背景明暗自适应 |
| 文字 | 歌名 / 艺人 / 歌词各自：字号、**粗细（细/常规/中等/半粗/粗五档）**、**字体族（系统字体，带预览和搜索）**、颜色（可开**文字渐变**：尾色 + 0–360° 角度）、对齐（居左/居中/居右）；歌词另有**多行歌词**（1–5 行、在唱行固定，可调非在唱颜色/不透明度、在唱字号倍率、行距；开启后卡片和画板模块自动变高）；**长歌词横向滚动**（单行超出框宽时不再用省略号截断，随本行进度从左侧平移到右侧，末尾正好露出最后一句）；歌名另有「歌名与艺人同框」 |
| 进度条 | 粗细、轨道色、填充色 |
| 按钮 | 下方按钮颜色（空 = 白色） |
| 封面 | **高斯模糊**、旋转（仅圆形）、饱和度、高光压制、亮度、对比度、色温、色相、暗角、双色调（暗部色 + 高光色 + 混合）、48 色调色板 |
| 封面频谱 | 开关、圈内/圈外、64 条幅 / 中线对称 / 中心对称、方形封面六种贴边、双边对称、反向、跟随封面旋转、长度/最低高度/线宽/间距/灵敏度/颜色、明暗颜色变化（背景/封面/关） |
| 律动条 | 条数、线条粗细、上升/回落速度、颜色、**样式（线条 / 圆点 / 镜面）**、**峰值保持** |
| 背景明暗 | 歌名/艺人/歌词/进度条/按钮/频谱各自：跟随背景明暗 + 亮背景色 + 暗背景色（进度条另有轨道色）；开着时本页手选颜色变灰 |
| 频谱渐变 | 频谱页：起点用「频谱颜色」、终点选尾色，按条从左到右插值；背景/封面自适应颜色也可作起点 |
| 律动 | 频段 → 模块属性的调制矩阵：每行挑全频段（20 Hz–16 kHz）/ 低频（20–150 Hz）/ 中频（150 Hz–2 kHz）/ 高频（4–16 kHz）或自定义起止频率（FFT bin RMS）、卡片/封面/歌名/艺人/歌词/进度条/按钮/频谱、自由位移（0–360° 方向）/缩放/旋转/不透明度，再调基准值、最大偏移、方向反相、起振回落、弹簧刚度、阻尼比、触发阈值、灵敏度、响应曲线、包络平滑；**触发**可选「连续」或「踩点」（低频能量上升沿）、属性行右边可开「多目标」让一行同时驱动几个属性；三个折叠块收纳，行可增删，带实时电平和「测试一下」；同名属性多行会提示叠加，律动预设单独保存；页顶总开关可一键停用全部律动（目标回到基准值），旁边实时显示帧率与矩阵每帧耗时 |
| 预设 | 保存/套用/删除/恢复默认，最多 10 套 |

**窗口本身也是圆角的**：中控窗口四角 10px 圆角、1px 发丝边，内容不会被切到角外（切页、换语言后依旧）。

**颜色各管各的**：按钮颜色不再跟着歌词色走，律动条颜色也不再跟着进度条走 —— 空就是白色，点了哪个色就只有那一行变。

**预设保存的是整套状态**：外观键 + 模板（base64 内嵌在预设行里）。套用会写回 `layout.ini` 并刷新卡片与画板，不只是换个颜色。

### 背景明暗：颜色跟着桌面走

壁纸忽明忽暗时，白字会糊、深字会闷。六个外观页（歌名 / 艺人 / 歌词 / 进度条 / 按钮 / 频谱）各有一张「背景明暗变化时颜色变化」卡：

- 一个**跟随背景明暗**开关 + **亮背景时颜色** + **暗背景时颜色**；进度条多两格（填充条、轨道条各一组亮/暗）。
- 检测的是**卡片外圈 6 px 的真实像素**（不是读壁纸文件）—— 卡片是分层透明窗口，问不到「我背后是什么」；外圈是用户真正看到的画面，壁纸和窗口都能感知。
- 亮度按 sRGB 加权算，0.55 / 0.47 双阈值（回差，避免渐变边界来回抖）；每秒采样 **10 次**，只在卡片可见时采；移动或改尺寸会立刻重采。
- 单次采样约 **5.5 ms**（一次屏幕抓取 + 只统计卡片外的像素），卡片可见时约占单核 5%。
- 开关打开时，本页那行**手选颜色会变灰且点不动**；关掉马上恢复，手选的颜色值一个都不删。
- 轨道色留空 = 半透明洗色（暗背景 30% 白 / 亮背景 30% 深灰），这样填充条和轨道永远有明暗差，不会混成一条线。

### 封面

- 圆形 = 唱片，会慢慢转；方形 = 唱片封套，不转。形状在**画板**页选，和封面大小放在一起。
- 所有调节都在「换封面时跑一遍」的那次像素遍历里完成（192×192，约 3.7 万像素），逐帧零成本。
- 双色调把亮度映射到「暗部色 → 高光色」的渐变上（0.85 gamma，暗部不会糊成纯黑），再按混合比例叠回原图；色调开启时饱和度置灰，避免两个控件打架。
- **高斯模糊**（0–40，默认关）：糊的是**图案**，圆盘/封套的轮廓和那圈环始终是矢量、始终清晰 —— 模糊是烘进那张 192×192 位图的（先 3×3 平铺再裁中心，边缘不会透明），所以不花每帧的性能。

### 律动条

不是装饰动画，是真的频谱：WASAPI loopback 采集系统输出 → 1024 点 FFT → 对数分箱（40 Hz–16 kHz）→ 每带峰值 + 快起慢落。

- 采集失败、设备切换、静音时**整排归零**（看起来就是静音），**不会**退回一个假的波形 —— 拿不到数据就说拿不到。
- 带宽、FFT、缓动都算在卡片本来就在跑的那个 33 ms tick 上；实测 20 秒 CPU 0.8 秒（单核 4%）。

## 卡片操作

| 操作 | 效果 |
| --- | --- |
| 左键拖拽 | 移动卡片（位置会记住） |
| 滚轮 | 主页面可选：缩放卡片（0.55×–2.2×，默认）/ 系统总音量 / 无操作 |
| 点击进度条 | 跳转播放位置（播放器支持 seek 时） |
| 右键 | 卡片菜单：打开主页面、重新获取歌词、换歌词源、选择歌词、歌词提前/延后、交互穿透、关闭卡片 |
| 托盘图标双击 | 打开主页面；右键菜单与卡片菜单同款 |
| Esc | 关闭当前面板 |

**交互穿透**（卡片菜单或主页三档）：`全部穿透` 时卡片完全不接鼠标，点击落到下层窗口，适合配壁纸或全屏游戏；`只留按钮` 时整张卡片照样透传，只有下面那排「上一首 / 播放暂停 / 下一首」还能点 —— 别人看是全透明的歌词，你随时能暂停。两种穿透下滚轮都用不了（滚轮是卡片的，不是系统的）；要关掉从托盘菜单或主页面来。

**显示缩放改了会自动重启**：卡片是隐藏着的分层窗口，收不到 Windows 的 DPI 通知，以前只能靠手动重启、而且双击快捷方式只会唤出老进程。现在它会自己比对真实缩放和界面缩放，一旦对不上就带原参数重启一次（日志 `dpi drift` → `dpi restart`）；双击快捷方式也会先判一次，必要时换成新进程再显示。

**暂停时隐藏卡片**（设置 → 常规，新安装默认开）：播放器一暂停，卡片 70 ms 内收缩淡出，继续播放立刻回来；老配置里这条键原本是关的，不会自己打开。

## 播放器

内置 11 家，主页里**常显全部**（没装的那几项标「未检测到」、开关点不动），勾选谁就听谁：

Apple Music（Windows 版）、Spotify、网易云音乐、QQ 音乐、酷狗音乐、MD3Music、Salt Player、LX Music、MusicBee、Myune Music、Windows 媒体播放器。

- 会话来自系统 SMTC（System Media Transport Controls），不注入进程、不读内存。
- 主页可「重新扫描」或「添加其它播放器…」（自己指定 exe 路径），勾选状态存进配置。
- 浏览器的媒体会话也会被系统登记成「Music」，默认不绑定浏览器（否则看 B 站也会弹卡片）。
- 读取不稳的播放器（网易云某些版本一次请求要等很久）不会被一两次失败打断：单次读取 1.5 秒超时，失败时沿用**当前播放器**上一次的标题与进度，换播放器才重置。
- 同一个播放器可能同时挂着好几个系统会话（网易云常见：真会话 + 几个空壳）。选会话时按「正在播放 + 时间轴 + 位置是否在前进」打分，并且要求换人连续两轮领先，避免在会话之间来回跳（每跳一次封面都要重新等几秒）。按钮发出去的命令会回头核对播放器状态，没反应就在同一播放器上换一个会话/反向再试一次，日志里记 `transport <命令> ok= moved=`。
- 有的网易云版本整场只上报标题 `Loading`（没有艺人、时长为 0）。这种占位标题会被当成「没有新信息」丢掉，同一播放器沿用上一次真实的歌名，所以卡片不会在播放中途变成 `Loading`。
- 主页那份播放器列表每 4 秒对一次进程表：播放器开/关都会自己变，不用点「重新扫描」。
- 绿色版播放器（例如 LX Music 的压缩包版）不写开始菜单、不写卸载项，第一次**运行过**之后会把它的 exe 路径记进配置（`PlayerPath.<key>`），之后关着也照样显示「已安装」，还能用主页的「调试模式启动」。
- 如果网易云的 SMTC 干脆不可用，设置页顶部有个
**「网易云读窗口标题识曲」**开关（默认关）：打开后不再读 SMTC，改读网易云自己的窗口标题（歌名 + 艺人）、靠声音判断播放、时长从播放队列或歌词时间戳推。代价是卡片上的播放/暂停/上下曲按钮失效、封面改走 QQ 音乐联网兜底、时长偶尔不准 —— 所以它只是备选，最佳解仍然是给网易云装个把 SMTC 补充完整的插件。

> **有的播放器要先在它自己的设置里打开 SMTC**，否则 Lyricard 根本收不到它。
> Apple Music、Spotify、Windows 媒体播放器默认就是开的；**网易云 / QQ 音乐 / 酷狗** 要在各自的
> 「设置 → 系统/常规」里把「系统媒体控制」「SMTC」「任务栏歌词」一类的开关打开。

## 时间轴

Apple Music 的进度是 3~8 秒才跳一次，所以卡片不用「每次轮询都对齐」：

- 用会话给的锚点 + 自己的秒表走时间；只在真正跳变时重锚（2 秒死区，2~4 秒最多拉 40%，>4 秒才硬对齐）。
- 网易云这类完全不报位置的客户端：判据冻结 0.5 秒、跳过重锚，只走自走时钟，并放弃「可信位置」判断。
- 曲末不抽搐：接近结尾时锁存位置，等下一首真的开始再解锁。
- 手动微调：歌词页【总体时间轴微调】的四个按钮改的是**全局偏移**；【单曲歌词偏移单独调节】打开后，卡片右键菜单与那四个按钮只改**当前这首**，并且记住（「查看已有…」里可以逐条改/删）。两值是叠加的：最终偏移 = 总体 + 单曲（例：总体 1.0、单曲 -0.5 → 这首用 0.5）。

## 歌词

- 四源并行：QQ 音乐 / 网易云 / 酷狗 / lrclib（中文歌先问 QQ 与网易云，英文歌先问 lrclib）；本地 `data\lrc\*.lrc` **优先且权威** —— 命中就直接用，越过网络缓存和「找不到」的负缓存。
- 本地文件按 BOM → UTF-8（严格）→ GBK 依次尝试解码，中文 `.lrc` 不会乱码；只覆盖半首、尾巴很长的歌词也照用（片段过滤只针对网络结果）。
- 本地 `.lrc` 必须带时间轴（每行以 `[mm:ss.xx]` 开头）；纯文本歌词不接受。
- 带译文的 `.lrc`（原文、译文、罗马音逐行并列，或译文晚 1~3 秒）**只显示原文**：文件里有重复或极近的时间戳（≤1 秒）时，同一时间戳只保留第一条 —— 原文一块、译文一块的文件按结构调整；时间戳错开的译文文件保留「按文字体系判主语言」的旧算法，但只在没有重复时间戳时启用，分段换语言的歌（韩语主歌 + 英语副歌）一行都不删。`[>zh]译文` 这类 A2 扩展行整行丢弃；每首解析完会记一行 `lrc parse kept=… same_stamp=… untimed=… tags=…` 方便对账。
- 网络结果打分是**五维**的：标题（原名 / 去括号 / 去装饰四种形态取最高）×2 + 艺人 ×1 + 时长 ×1 + **专辑 ×0.4**（两边都报专辑时才算，否则这一维整体消失、分数与旧版一致）；专辑、标题、时长三项对得上时还有一扇「专辑加成」门（标题 ≥0.95 且专辑 ≥0.90），专治同名翻唱。时长差 >3.5 倍直接判 0，不到 60 秒的试听版直接丢，版本标签不同（live / DJ / 伴奏…）打 0.92；拿不到时长时封顶 0.78。最终分数还会映射成七档（完美 / 极高 / 很高 / 高 / 中 / 低 / 很低），日志记 `mt=` 方便对账。单时间戳的整篇丢掉。
- 网络抖动（连接被重置、超时）会立刻重试一次；这一次仍然失败的话**不会**写成「没有歌词」的负缓存，10 秒、12 秒后各再试一次 —— 否则一次断网就会让这首歌沉默六小时。升级到本版时会把旧版误写的这类标记清空一次。
- 「选择歌词…」列出候选并显示匹配度（≥0.88 绿、≥0.70 琥珀），挑一个就固定下来。
- **署名行不算歌词**：以 `作词 / 作曲 / 编曲 / 制作 / 混音 / 母带 / 和声 / 各类乐器 / 特别支持 / 鸣谢 / Lyrics by` 开头且不超过 30 字的行、`银：` 这种 ≤8 字的人名标注行、以及整行被括号包住且含「未经许可 / 著作权 / ALL RIGHTS」这类法定措辞的行，解析阶段就丢掉（日志 `lyrics dropped N credit line(s)`）。实测《起风了》61 行压到 58 行、首行从「小提琴：须磨和声」变成「这一路上走走停停」。
- 搜索是**三级阶梯**：`歌名 + 艺人 + 专辑` → `歌名 + 艺人` → 只搜歌名；三级结果按「歌名 + 艺人 + 时长」去重后一起打分，末级兜底也不会把翻唱当成原唱（艺人分太低照样过不了门槛）。
- 缓存按需清理（间隔天数可设，默认只记日期不自动删），可导出到 `data\lrc-export\`。
- **播放帧率**（歌词页最下方）：卡片自己的刷新上限，30 / 60 两档，默认 60。60 让长句平移更顺滑，但分层窗口每帧要推一张整图，CPU 与 GPU 占用更高；30 更省电，长句滚动会有轻微台阶。改完立即生效、不用重启；显示器刷新率低于所选项时，实际帧率跟着显示器走。同一上限也管多行歌词、卡拉 OK 高亮、进度条与频谱条（它们共用卡片那一拍）。
- 另有一路 **AMLL 公开词库**（`amll-dev/amll-ttml-db`，CC0、只取数据不并代码）：按各平台自己的歌曲 ID 去 `ncm-lyrics/`、`qq-lyrics/` 取 TTML，和平台 LRC **一起打分**（行数 + 覆盖时长，分低的让位），没命中就照旧走平台接口。缓存在 `data\ttml\`，未命中记 7 天负缓存，不会每次都白等超时。设置页「歌词增强」可以关掉。

## 高精度进度（实验，默认关）

网易云这类客户端不把真实进度写进系统会话，卡片只能靠自走时钟估。设置页「进度读取（实验）」打开后，改用播放器**自带调试端口**直接读页面：

- 最省事的用法：主页「调试模式启动」卡里的按钮 —— 它用网易云自己的 exe 带 `--remote-debugging-port=9222` 重新启动（**正在播的会先退出，播放会中断**），启动后把它的窗口折到任务栏，并顺手打开进度读取。成功不弹窗，按钮旁直接显示「进度读取：已开启」；失败会告诉你卡在哪一步。
- 也可以自己给快捷方式加 `--remote-debugging-port=9222` 再启动；播放器已经在跑时再带参启动只会唤醒旧实例，端口不会开。
- 读的是页面里的播放进度条（`<input type="range">` 的 `value`/`max` 是浮点秒），没有媒体元素时退回时间文本；只对**正在驱动卡片的那个播放器**生效，另一个播放器的端口不会影响它。
- 在播放器里拖动进度条，卡片会立刻跟过去（这条跳变直接采信页面的进度条，不再受「网易云时间轴不可信」那套启发式限制）。
- 读取是 400 ms 轮询 + 2.5 s 缓存，卡片只在新样本到达时对齐一次、并按样本年龄补偿，所以进度条不会来回跳。
- 端口没有鉴权，同机任何程序都能连，所以默认关闭；连不上、数值不刷新都会自动退回系统时间轴，不报错。
- 思路与四层探测参考了 [Lilt2](https://github.com/shanger-shimeng/Lilt2)（上若拾梦 / Finnley_evokia）的 CEF 读取器，在此致谢。

## 更新

「关于」页 → 检查更新：读 GitHub Releases 的最新版本，比版本号；有新版会显示大小，点「下载并安装」静默下载到临时目录，先校验资产摘要（sha256），再验 `sha256sums.txt.sig` 的 RSA-2048 签名，两者都过才替换 exe 并重启；缺摘要或缺签名一律拒绝。不改注册表、不写系统目录。

## 隐私

- **无遥测、无账号、无统计**：只在取歌词/封面和检查更新时联网：歌词源（本地文件、QQ、网易云、lrclib、酷狗）、封面兜底（iTunes、QQ）与 GitHub Releases API；没有任何后台上报。
- 日志（`data\amc.log`）**会记录歌名、艺人、专辑名**，以及歌词接口的请求结果（查询串里带着歌名）—— 排错必需，贴到 issue 之前请先自己看一眼能否公开；不记账号，也不做播放历史汇总。本机路径在写入前会被替换成 `%APPDATA%` / `%APPDIR%` 这类占位符，超过 5 MB 自动轮转成 `amc.log.1`；「关于 → 导出诊断日志」打包的是同一份内容。
- 注册表只写 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Lyricard`（开机自启，可在主页关）。
- 权限是 `asInvoker`：不需要管理员。
- **exe 没有代码签名**：SmartScreen / 杀软可能对首次运行提示；请只从本仓库 Releases 下载，并用发行页的 sha256 自行校验。内置更新器只会覆盖「摘要与签名都校验通过」的文件，资产缺摘要或签名时直接拒绝并提示手动下载。
- 第一次**手动**打开主页面时会提示一次「这是免费开源软件，付费购买请退款并举报商家」，之后不再弹（`--background` 自启不会弹）。

## 快速使用

Release 页给三个文件，按需要挑一个：

| 文件 | 适合 |
| --- | --- |
| `Lyricard-v0.5.16.zip` | 完整包（`INSTALL.md` / `LICENSE` / `README.md` / `Make shortcut.cmd` 都在里面） |
| `Lyricard-v0.5.16.exe` | 只要程序本体；放进任意有写权限的目录就能跑，`data\` 会建在它旁边 |
| `sha256sums.txt` | 上面两个文件的 SHA-256，想核对就核对 |

1. 解压到**自己有写权限**的目录（例如 `%USERPROFILE%\Apps\Lyricard`），别放 `C:\Program Files`。
2. 双击 `Lyricard.exe`。第一次会问你放个桌面快捷方式（也可以稍后双击 `Make shortcut.cmd`）。
3. 打开播放器开始播，卡片出现在屏幕右上角；没有播放器时卡片不显示，托盘图标在。
4. 想改版式：托盘双击 → 「外观」→ 画板。

单文件 exe 不附带 `INSTALL.md`，安装/卸载/排错的完整说明见仓库里的 [INSTALL.md](INSTALL.md)；内置更新器只认 zip，手动装 exe 的话以后自己下载新版覆盖即可。

## 自己编译

仓库里没有工程文件，用系统自带的 csc 直接编译：

```bash
LYRICARD_INSTALL="/path/to/your/install" bash build.sh   # 编译 + 部署（不设变量只编译）
bash build.sh dist       # 另外生成 dist/Lyricard-v0.5.16.zip（并复制到桌面、清掉桌面上其它版本的 zip）
bash build.sh desktop    # 同 dist
bash tools/smoke.sh      # 编译完跑一遍冒烟测试（解析/多行窗口/更新器换文件/卸载保留歌词与版式/配置回退）
cmd /c tools\test.cmd     # 全套测试：cfg 往返 + 布局自检 + 冒烟（CI 对 PR 跑的就是这一条）
```

- 纯 C# 5、无 XAML、无第三方库、无 NuGet 依赖；`build.sh` 里显式列出源文件，新增文件记得加进去。
- 构建是**字节可复现**的：同一份源码 + 同一个 `csc.exe` 编译两次，`exe sha256` 相同；`build.sh dist` 两次得到同一个 zip。做法与验证见 [docs/reproducible-build.md](docs/reproducible-build.md)。
- 发布 zip 里带 `SOURCE.txt`（版本、commit、编译器哈希、每个源文件的 sha256），用来在别处重建并逐字节对照。
- `tools\test.cmd` 是本地和 CI 共用的唯一测试入口：依次跑 `run-cfgtest.cmd`、`run-layouttest.cmd`、冒烟测试，任一失败即退出码 1；两个 `.cs` 测试夹具编译到 `%TEMP%`，不弄脏工作区。
- `tools/smoke.cs` 通过反射加载 `bin/Lyricard.exe`，只用临时目录、不联网、不开窗口；改动这四块逻辑时先跑它。
- CI（`.github/workflows/build.yml`）在 `windows-latest` 上跑同一份脚本；Git-Bash 会改写 `/r:...` 这类参数，脚本里 `export MSYS2_ARG_CONV_EXCL="*"` 关掉了这个行为。

## 文档

| 想知道什么 | 看这里 |
| --- | --- |
| 支持哪些系统 / 播放器 / DPI、哪些组合没测过 | [docs/compatibility.md](docs/compatibility.md) |
| 它在我电脑上写了什么、会把什么发到网上 | [docs/privacy.md](docs/privacy.md) |
| 为什么某些事「就是这样」、哪些是能力边界 | [docs/known-limitations.md](docs/known-limitations.md) |
| 卡片不出现 / 没歌词 / 对不上时间，怎么查 | [docs/troubleshooting.md](docs/troubleshooting.md) |
| 构建为什么可复现、SOURCE.txt 怎么用 | [docs/reproducible-build.md](docs/reproducible-build.md) |
| 更新包怎么校验（只认 SHA-256 摘要，不再有离线签名） | [docs/known-limitations.md](docs/known-limitations.md) |
| 歌词匹配与可靠性、时钟与位置 | [docs/lyric-reliability.md](docs/lyric-reliability.md)、[docs/clock-and-position.md](docs/clock-and-position.md) |

## 已知限制

只认 Windows 媒体会话（SMTC）；浏览器标签永不入列；网易云 / 酷狗不报位置，进度靠本地推算；
透明卡片的点击按逐像素 alpha 穿透；封面调节只在换封面时算一次。

完整的 18 条（含同名歌、译文交替、无前奏歌、未签名 exe 等）见
[docs/known-limitations.md](docs/known-limitations.md)。

### High-precision position (experimental, off by default)

Players such as NetEase never publish a real position through the system session, so the card estimates it with its own clock. Turning on **Progress readout (experimental)** in Settings makes it read the player's own debug port instead:

- start the player with `--remote-debugging-port=9222` (9223 for LX Music). The player must be started with that flag; the switch never restarts a running player.
- the reader takes the page's progress bar (`value`/`max` of an `<input type="range">` are float seconds) and falls back to the time text; it only applies to the player that is driving the card.
- the port has no authentication and any local program can connect, so it stays off by default; a failed or frozen read falls back to the system timeline silently.
- credit: the four-layer approach follows [Lilt2](https://github.com/shanger-shimeng/Lilt2) (上若拾梦 / Finnley_evokia).

## English

**Lyricard** is a floating lyrics card for Windows 10/11, built with plain C# 5 + WPF and nothing else: one exe, no installer, no admin rights, no third-party libraries.

- **Ten look pages** (v0.4): a left rail splits the Look tab into board / card / title / artist / lyrics / progress / buttons / spectrum / cover / presets; the heading reads "Appearance · Board". The rail fades in row by row and every page switch fades, with no flicker on in-place rebuilds. Unsaved board edits survive the switch (only Apply / Cancel drop them).
- **Defaults mirror the author's own card**, so a fresh install already looks right: 0.73 scale, no wheel action, cover saturation 0.2 / highlight 0.08, spectrum 300 px wide on 18 px, button colour `#FFC9CCD2`, three built-in presets, and a Reset-defaults button on the Presets page that only touches look values.
- **Template, not hard-coded layout.** v0.3 moved the card's geometry into `data\layout.ini`. The Look page starts with a sketch pad: every module (cover, title, artist, album, lyrics, progress, controls, spectrum) is a dashed box you can drag; Apply commits it to the card, Cancel reverts the last apply, Refresh re-reads the template. Board and card render at the same scale, and the card grows to fit its content instead of keeping margins.
- **Per-module controls**: alignment, char-count width caps (the box is the text box, overflow ellipsizes), optional single-line title + artist, per-module font size and **weight** (five steps).
- **Colours follow the backdrop**: six look pages can each switch on a light/dark pair, sampled from a 6 px ring around the card ten times a second (0.55/0.47 hysteresis). While it runs, that page's hand-picked colour row dims out; the values stay. Empty track colour means a 30% wash so the fill never merges into the track.
- **One player can expose several sessions** (NetEase often shows one real session plus a few shells). Lyricard scores them by playing state, timeline and whether the position is advancing, and only switches when a challenger leads for two polls — every switch restarts the cover pipeline. Media commands are verified after sending: if nothing moved, it retries on another session of the same player or flips the command, logging `transport <cmd> ok= moved=`.
- **NetEase quirks are handled, not hidden**: some builds report the title `\"Loading\"` for a whole session (no artist, zero duration) — such placeholder titles are dropped and the last real track is kept. If NetEase offers no working metadata at all, a switch at the top of Settings reads the client's own window title instead, taking playing state from its audio and the duration from its queue or the lyric timestamps; it costs the transport buttons and a network-fetched cover, so it is a fallback.
- **The home page keeps itself honest**: the player list re-checks the process table every 4 s, so starting or closing a player updates the row without pressing Rescan; a portable build that never registered itself (LX Music's zip) is remembered the first time it actually runs, and then stays "installed" even when closed.
- **The settings tab has its own rail too**: General (click-through, wheel, full-screen hiding) and Compatibility (lyrics boost, progress readout, plugin status).
- **Debug-port reading, one click**: with NetEase selected, the *Debug-mode launch* card on the home page restarts it with `--remote-debugging-port=9222`, folds its window away and switches the reader on — silently, because success is visible in the card itself. Dragging the player's progress bar moves the card immediately, and the readout is anchored once per sample (age-compensated), so the bar never bounces.
- **Presets** store the look *and* the template, so applying one restores the whole card, not just its colours.
- **Cover treatment**: circle/square, spin (round only), size, saturation, highlight rolloff, brightness, contrast, warmth, hue, vignette, and a duotone ramp (dark stop → light stop, with mix). All of it runs inside the single pass that already happens when the art changes, so it costs nothing per frame.
- **Spectrum bars** are real: WASAPI loopback → 1024-point FFT → log-spaced bands, with configurable count, thickness, attack, release and colour. If capture is unavailable the row reads silence rather than faking a waveform.
- **Ten players** out of the box (Apple Music, Spotify, NetEase, QQ Music, Kugou, MD3Music, Salt Player, LX Music, MusicBee, Windows Media Player); the home page always lists every one of them and dims the ones it cannot see on this machine; positions come from SMTC anchors plus the card's own clock, with per-player handling for clients that lie about state or never report a position.
- **Lyrics** come from QQ Music, NetEase, Kugou and lrclib in parallel, plus local `.lrc` files; a picker lists candidates with match percentages. An optional AMLL corpus (CC0) adds TTML timing for NetEase and QQ Music, scored against the platform lyric instead of always winning. A fetch that dies on the wire is retried once and never cached as "no lyrics"; upgrading to this build clears the stale markers earlier versions left behind. Bilingual LRC files that list the original, its translation and a romanization as separate rows now show **the original only**: the song's own script is detected first (or taken from the title/artist), and only files where nearly every row alternates scripts are treated as translations — a Korean verse followed by an English chorus keeps every line.
- **First run** shows one notice when the window is opened by hand: this is free and open source, so a paid copy means a reseller — ask for a refund and report them. It never appears on autostart.
- **Privacy**: no telemetry, no account, no analytics. The only network calls are lyric lookups and the GitHub Releases API for the updater; the only registry write is the `HKCU\...\Run` autostart entry. The log (`data\amc.log`) **does record song titles, artists and album names**, along with lyric lookup results whose URLs carry the title — that is what makes a bug report diagnosable, so read it before posting. Paths are replaced with `%APPDATA%` / `%APPDIR%` placeholders before writing, and the file rotates at 5 MB.

Build: `bash build.sh` (in-box csc, explicit file list; set `LYRICARD_INSTALL` to deploy), `bash build.sh dist` for a zip. MIT licensed.

## 许可

MIT，见 [LICENSE](LICENSE)。歌词来自 QQ 音乐 / 网易云音乐 / lrclib 的公开接口，非官方，仅供个人同步显示；图标与界面素材自绘，字体使用系统字体。

调试端口读取（`src/CdpBridge.cs`）的四层探测思路参考 Lilt2（上若拾梦 / Finnley_evokia），按 MIT 与作者「不用署名」的意愿保留行内致谢。

### 酷狗：位置来自它自己的 ini（v0.4.9）

酷狗不发布播放位置，Lyricard 读它每 30 秒写入 `%APPDATA%\KuGou8\KuGou.ini` 的
`LastPlayingSongPos`，再补三秒（实测文件比扬声器落后约三秒；关掉这个补偿时，同一首歌需要
把歌词偏移调到 +3 才对得上）。**读不到 ini 时不会卡住**：位置退回秒表（换歌从 0 起、按真实
时间前进），进度条、歌词、封面照常，只是拖进度条后要等下一首才重新对齐。

歌词里额外有两道闸：同一份歌词若把三行以上塞进三秒会被降权换源；繁体版只有在没有同等质量
的简体版时才显示。

预设完整性：预设覆盖**全部**外观设置（颜色、字体、渐变、面板与描边、频谱样式、换歌动效、透明背景、跟随封面取色都算），套用时先把所有外观开关置为「关」，再覆盖预设里写下的键。所以旧预设里没有的新功能一律是关的，不会继承上一次套用的残留。想要透明卡片，就在套用后打开「透明背景」再「保存当前」覆盖那个预设。
