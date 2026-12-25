# 歌词为什么会对不上（以及我们做过的所有补救）

> 开发日志 · 2026-12-01。歌词这一层的失败模式比代码本身多，这篇按「症状 → 真实原因 → 现在的做法」写。

## 症状清单（用户报过的原文）

1. 「放了 lrc 文件还是 No lyrics available」
2. 「经常没有歌词」
3. 「后面歌词早了点」（酷狗，越往后越早）
4. 「进度条直接满 / 从中间开始，和歌词匹配问题」
5. 「歌词是繁体，能不能屏蔽」

下面逐条对。

## 1. 本地文件不生效

三个原因叠在一起（已修）：

- 片段过滤：`ends < max(55, 时长/2)` 本来只该拦网络上的试听版，却把本地文件也拦了；
- 负缓存：`.miss`（6 小时）先于本地文件检查，一次网络失败就把这首锁死；
- 编码：GBK 文件按 UTF-8 读 → 全是乱码 → 解析出 0 行。

现在：`Get()` 起手先查 `data\lrc`，命中且 ≥3 行就直接返回（绕过缓存与片段过滤）；
`ReadTextSmart` 按 BOM → 严格 UTF-8 → GBK(936) 解；纯文本（没有 `[mm:ss]`）明确不接受，
日志写 `local file has no timed lines (plain text?)`。

**本地热更新（2026-12-14）**：播放中往 `data\lrc` 放/改/删 `.lrc`，卡片会自动静默重载当前歌的本地词，不用手点「重新获取歌词」，不联网、不闪「正在搜索歌词」。实现：`LyricsService.LocalSignature()` 对目录里 `.lrc` 的 `名字|长度|LastWriteTimeUtc.Ticks` 做 FNV-1a 64 位签名，`CardWindow.LocalWatch.cs` 在 settle 后每 1 秒比一次；变化时只在 `_docKey == 当前歌 key` 时后台调 `GetLocalOnly()`，加载成功才换 `_doc` 并用 `doc apply via=local-watch` 记日志。文件被删/改坏时保留旧歌词并记 `local watch: changed but no usable local lyric`。闸门是 `_docKey != key` 而不是 `_pendingKey`（`_pendingKey` 表示最近请求的 key，完成后不清空）；in-flight 时 `_docKey` 为空字符串，所以也不会打架。

**导入本地歌词（2026-12-14）**：歌词页「导入本地歌词…」让用户选任意 `.lrc`，`LyricsService.ImportLocalFile` 复制到 `data\lrc\<歌名> - <艺人>.lrc`（文件名过滤非法字符，只记目标文件名、不记源路径）；没有正在播放的歌时提示失败，成功后由上面的热更新在 1 秒内重载当前歌。`TryLocal` 匹配文件名时扫描所有 ` - ` / ` – ` / ` — ` 分隔符位置，取标题相似度最高的切法，避免「Title - Part 2 - Artist.lrc」这类标题自带分隔符的文件被误拆。

## 2. 经常没有歌词

- `GetBytes` 断网**重试一次**（250 ms），仍失败才记 `http fail`；
- 网络失败的那次查找**不写 `.miss`**（否则一次抖动锁 6 小时）；
- 卡片拿到 `null` 且上一轮是网络失败 → 4 s、12 s 各重试一次，换歌即放弃；
- 旧版本写下的坏 `.miss` 由 `MissPurge` 迁移清一次。

排障顺序：`grep 'http fail' data\amc.log` → `grep 'skip preview'` → `grep 'take '`。

## 3. 越到后面越早

两个独立原因，别混：

**(a) 时钟漂了。** 见 `docs/clock-and-position.md` 的「三秒的故事」。
酷狗的 ini 比音频落后 3 秒，锚点一落整首就早三秒，听感正是「开头准、后面越来越早」。

**(b) 那一版歌词本身挤。** 有的 LRC 会把一串句子塞在几秒里：

```
2:48.42  I'm crying
2:48.69  Missing my lover
2:51.36  I don't have the power
2:51.81  On my side forever
2:52.35  Oh where is my lover
```

每句的开始时间都对，但下一句立刻到，看起来就是「越唱越早」。
同曲的另一份（QQ，26 行）没有这个毛病。

修法：簇检测。`MaxCluster(doc)` 统计任意 3 s 窗口内的最大行数，
`Effective = Score − min(0.60, 0.20 × (MaxCluster − 2))`；
竞速和 0.7 s 宽限都用 `Effective`，`take` 日志带 `burst=`；
缓存命中时 `burst >= 3` 也重新搜（`cache bursty …`）。

**音频门控治不了这个**：密段（伴奏满）里 300–3400 Hz 包络一直高，测出来的「爆发」是鼓点。

## 4. 换歌不清位置

`_pos`/`_endHold`/`_lineIdx` 是上一首的状态，不可信位置的播放器不会自动重锚 →
进度条「从中间开始」或「直接满」，首行歌词按旧偏移选。详见 `docs/clock-and-position.md` 第四节。

## 5. 繁体抢简体

`src/ZhScript.cs` 的 `LooksTraditional()`：命中只在繁体出现的高频字 ≥3 个且占汉字 ≥2.5% 判繁体；
出现假名直接判非繁体（不处理日文）。

`SrcResult.Trad` 参与 `Effective`，扣 **0.14**（与簇扣分叠加），`take` 日志带 `trad=1`。
缓存命中若是繁体（且不是本地文件），每进程每首重搜一次。

**故意不做硬屏蔽**：全库只有繁体时仍然显示，否则会变成「没有歌词」——
港台老歌、早期资源全在那边。要硬屏蔽得先想清楚这批用户。

## 6. TTML（逐行/逐字词典）

`amll-ttml-db`（CC0，只取数据）按平台 ID 提供 `ncm-lyrics/<id>.ttml`、`qq-lyrics/<songmid>.ttml`。
缓存 `data\ttml\`，未命中写 `.miss` 7 天，单 host 2 s 超时（否则每次白等两个超时）。

**它和 LRC 一起打分，不天然优先**：

```
DocScore = min(行数, 200) × 0.01 + min(跨度, 600) / 600 × 0.50
```

不足 3 行记 −1；平局留 TTML（时间来自音频轨道）。两方都在时记一行
`ttml vs lrc ttml=0.75(50) lrc=0.39(20) -> ttml`。

## 7. 音频辅助同步（实验性，默认关）

目的只有一个：**LRC 比人声早时，到点先不切，等人声真的开口再切**。

- 分析系统声音 300–3400 Hz 的包络（`AudioSpectrum.BandDb`，1024 点 FFT、21 ms 窗、约 30 µs）；
- `InGap()`：比近 0.8 s 峰值低 ≥6 dB，**且**该窗有 ≥8 dB 动态（否则响段会被误判成谷）；
- `Recovered()`：回到峰值 4 dB 内，或高于近 0.8 s 谷底 7 dB；
- 上限 0.8 s 必切（`GateCapMs`）；只拦前进；跳 >2 行不拦；换歌/seek 清状态；
- 一首里「被等满整窗」的行超过 1/3 → 本曲关闭（按 cap 计数，不按 hold ——
  整首都早的歌正是门控该管的，那里每次都会跟着人声释放）。

实测（35 次行切换）：判到才延迟，中位 **35 ms**、p90 **258 ms**，多数行不受影响。

它做不到的事，别指望：

- **只能推迟，不能提前**（「词晚了」它救不了）；
- 密段伴奏会填满谷，准的行也可能被晚切 100–250 ms；
- 纯乐器、念白、和声多的歌容易误判，所以有「本曲自动关」的刹车。

根治要靠逐字/逐行 TTML，不靠这一层。

## lrclib 超时与负缓存（2026-12-06）

- lrclib 的 `/api/get` 是**精确**接口（标题+艺人+可选时长），没有搜索兜底；从本机实测同一首歌有时 4.5 s、11.7 s 甚至 25 s 才回，原 4 s 超时会直接放弃。
- `Get` 的单请求超时从 4 s 提到 **6 s**（仅 lrclib；其他源仍走各自的 4/6 s）。
- `GetBytes` 现在区分 **HTTP 404** 和**传输失败**：404 只记 `http status`，不再触发重试、不置 `_netFail`（它只是一个“没有”的回答）；超时/断网/重置才置 `_netFail` 并重试一次。
- `TryLrclib` 遇到 JSON 解析等异常不再静默：置 `_netFail` 并记 `lrclib failed`，避免把一次坏响应写成 6 小时 `.miss`。
- **搜索兜底已上（2026-12-14）**：`/api/get` 精确接口返回空/404（或拿到的歌词不足 3 行、非纯音乐）时，`TryLrclib` 退到 `/api/search?track_name=&artist_name=`（4 s 超时，不发 `album_name` 以免被专辑名过滤掉）；搜索结果按同一套 `Score` + 接受门槛打分，只接受带 `syncedLyrics` 的命中，纯音乐响应单独保留为 `Instrumental`。`PickLrclibSearch` 是纯选择逻辑，`tools/smoke.cs` 有 `lrclib search fallback picks the best scored hit` 回归；搜索命中保留真实 `Matched` 名和打分进竞速（不再一律改成 0.90 / 查询词）。日志 `lrclib search fallback` / `lrclib search pick … score=`。

## 双语歌词：只留原文（2026-12-08）

带译文的 LRC 把「原文 / 译文 / 罗马音」写成连续几行，时间戳相同、晚 0.2–1 s，或者晚到 1.5–3 s。

- **主语言判定** `PrimaryScript()`：kana ≥ 2 行（或文件很短）→ 日语；hangul ≥ 汉字 1/3 → 韩语；否则看标题+艺人的文字体系；再不行按行数。网络四源现在都把 `c.Name/c.Artist` 传进 `Parse`，标题缺省时不会再让汉字译文顶掉英文原文。
- **排序**：稳定排序，同一时间戳保留文件里的先后（原文通常在前）。
- **双语文件判定**：≥70% 的相邻行文字体系不同。翻译文件几乎逐行交替，天然满足；正常的韩语主歌 + 英语副歌是分段交替，达不到门槛，**一行都不删**。
- **窗口**：双语文件 5 s（译文常被键到行尾），普通文件 1 s。逐行跟"上一条保留行"比，主语言行胜出，其余记 `lrc skip secondary t=… text=…`。
- **已知取舍**：真实存在「每句都换语言」的歌词会被当成译文文件而只留一半；分段换语言的歌不受影响。

## 译文与音译作为附加行（2026-12-18，v1.1.0）

上述「只留原文」的规则保留为演唱行的筛选方式，但被筛掉的译文/音译不再直接丢弃：

- LRC 解析分两阶段：先按原规则分出演唱行，再把同时间戳的译文/音译、紧跟原文的无时间戳译文、
  `[>zh]` / `[<ja-Latn]` 扩展行，以及双语配对里的非主语言行保存到 `LyricLine.Extras`。
- TTML 保留 `x-translation` / `x-roman` 和 Apple 头部 translations / transliterations；
  QQ 音乐与新接口的 `trans`、网易云的 `tlyric` / `romalrc` 按时间戳和文本对齐到主歌词，
  不同来源的行会做近似时间与文本的匹配（最多 0.25 s，文本相似度 ≥ 0.92）。
- 主歌词行仍然只表示演唱行；附加行由外观 → 歌词的「显示译文」卡片决定是否显示，
  不参与歌词匹配打分、演唱行计数和逐字高亮。旧缓存没有 `#extra=1` 标记时，开启译文后会自动重搜一次。
- 已知边界：没有翻译数据时不会伪造翻译；歌词源字段变化或接口限流仍可能导致拿不到附加行。

## 纯音乐不再套用同名异艺人的歌词（2026-12-25，Issue #4）

- **已通过门槛的同曲候选没有词，就不再走同名兜底。** `TrySource` 里 `matchedNoLyric` 会由两种结果置真：
  `FetchLyric` 返回空，或清洗后不足 3 行（包括明确标了 `Instrumental` 的答案）。循环结束发现这个标记时，
  记 `skip exact-title fallback <候选> (the matched recording has no lyrics)` 并丢弃同名异艺人 `fallback`；
  同一艺人或已通过专辑门的其他候选如果确实有词，照常会先赢。既有的 `fallback exact-title` 只保留给
  **没有匹配到任何同曲候选** 的情形。
- **标题本身就是纯音乐声明时无需查询。** `LyricsService.TitleIsInstrumental` 识别标题中的「纯音乐 / 纯音 / 伴奏」
  （含繁体「純音樂 / 純音」），以及括号里的 `Instrumental`、`Off Vocal`、`Karaoke`、`Inst.`
  （支持 `()` / `[]` / 全角括号，限定词后带 Version 等说明也识别；不把只是名字含 Instrumental 的正常歌名算进来）。
  `Get` 在本地 `.lrc` 检查之后、缓存和网络之前直接返回 `Source=title, Instrumental=true, Lines=[]` 的文档，
  所以旧版本已缓存的错词也不会再被取回；手工本地歌词仍然最优先。日志 `instrumental title -> no lookup: …`。
- 回归：`tools/smoke.cs` 新增 `instrumental titles are recognised without swallowing namesakes` 和
  `an instrumental title skips lyrics lookup before cache and network`；实测 `Letter / Yosi Horikawa / 263` 为
  `lines=0 instr=True` 且日志出现 `skip exact-title fallback Letter - SHE'S`；
  `December Will Shine (Instrumental)` 为 `src=title lines=0 instr=True`；`Hello / Adele / 295` 仍正常取到 45 行。
