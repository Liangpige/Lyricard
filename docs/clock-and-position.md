# 播放位置是怎么来的（以及为什么每个播放器都不一样）

> 开发日志 · 2026-12-01。写给以后接手的人：这一层改一次就会牵动进度条、歌词当前行、
> 自动切页，动之前先把这篇读完。

## 一句话

**没有任何一个播放器会老实把「现在唱到第几秒」交给我们。** 卡片上的进度条是三条路拼出来的：
播放器自己报的（能信就用）→ 播放器写盘/页面里的（能读就用）→ 秒表（都不行才用）。
每条路都有自己的坑，下面按播放器列。

## 一、SMTC（Windows 系统媒体会话）

大多数播放器只通过 SMTC 告诉我们「在放、歌名、艺人、封面」，位置要么不给、要么给得很稀：

- Apple Music：位置 3~8 秒才跳一次，直接喂给进度条会一顿一顿。它的时间轴还比音频输出落后约 **1.6 秒**，并且只按整秒上报 —— 这两条补偿**只在 Apple Music 上开**（`Players.NeedsSecondCompensation` / `Players.ReportLagSeconds`，由 AUMID 判定）。其它播放器报的是精确输出位置，补偿一旦外溢，它们的前几句歌词会整体提前半秒左右。
- 网易云：`position` 经常恒 0，但 `End−Start` 是准的；
- 汽水音乐：`end` 准、`pos` 恒 0（该播放器已按用户要求移出内置名单）。

所以 SMTC 的位置只当**锚点**用：拿到一次可信值就记下来，之后用自走时钟推，
每隔一段时间用新值纠偏。纠偏的死区是 **2 秒**，纠偏幅度按 **40%** 走，
避免锚点抖动直接把进度条拽回去。

## 一·五、Apple 反复播放的相位钉（2026-12-14）

Apple Music 的 SMTC 时间轴只按整秒跳，而且**换歌后第一次变化可能在 1–8 秒之间才来**。
以前时钟在播种时强制 `zero-start`（从 0 开始自走），但随后第一次 `reportedMoved` 会做一次
`phase pin`：直接把锚点写成 `reported + 1.6 + 0.05`，完全不看离播种已经过去多久。
于是同一首歌每一遍的 pin 延迟不同 → 卡片的歌词时钟被凭空推早或拉晚（实测日志里相对流逝
时间差了 +0.62 s 到 -5.44 s），用户看到「这一遍偏早、下一遍偏晚」。

修复：

1. fresh track 的 `phase pin` 只在**中途附着**时使用（`Players.ShouldPinAppleFirstReport`）：
   `zeroStart && reported < 1.5` 不做 pin，自走时钟从 0 跑；`reported >= 1.5` 才说明程序是
   中途接上已经播了一会儿的歌，需要按 `reported + 1.6 + 0.05` 对齐。
2. 同曲 replay（同 Key、Apple、`reported <= 1.0`、`prevReported >= 5.0`、`repJump > 2.5`）
   走 `smtc replay-start` 分支：锚 `reported + 0.35`，重设 8 秒 `_zeroHoldUntil`，清 frozen，
   `_phasePending=false`、`_trusted=true`，并跳过 `fakeZero`；不再用 `0 + 1.6`，也不会让
   整首歌保持 untrusted。
3. 回归用例：`tools/smoke.cs` 的 `apple fresh starts skip the first-report pin and replays restart at zero`。

实测（22:27:15）：`transport prev` 后日志出现 `smtc replay-start reported=0.0 prev=285.0`，
歌词行号从 `-1`（Waiting）正常走到 `at=1.34`；随后下一首只出现 `smtc seed reported=0.00
lead=2.15 -> 0.00`，不再出现 `smtc phase pin`，时钟稳定跟随。

## 一·六、Apple 的 8 样本平均时钟（2026-12-14，方案 C）

Apple Music 只按整秒刷新、发布间隔 3~8 秒且不均匀；只靠一次上报当锚点，任何一帧的延迟都会变成整首歌的相位误差。现在 Apple 的 SMTC 时间轴可读时（	lOk）走独立路径，不再使用旧的 phase pin / eplay-start：

- src/AppleMusicClock.cs：用 LastUpdatedTime.Ticks 当时间轴 token；每个新 token 的 eported 按共同 reference 归一化为 eported - (nowMs - referenceMs)/1000，保留最多 8 个样本取平均，再按真实流逝时间外推。key 变化、播放/暂停变化、暂停时位置变化 ≥0.05 s、或新上报与预测偏差 ≥1.5 s（seek/重播）时重置；暂停时不外推。
- Smtc.Read.cs 的 ppleClockPath：锚点 = AppleMusicClock.Observe(...) + ReportLagSeconds（Apple 仍为 1.6 s），每 10 秒记 smtc clock pos=… reported=… lag_used=1.60 err=… samples=…；重置时记 smtc apple clock reset reported=… smoothed=… samples=…。	lOk=false 时回退旧锚点逻辑。
- Smtc.Loop.cs：Apple Music 正在播放时完整 SMTC 读取间隔由 1000 ms 缩短为 500 ms；200 ms 的播放状态轻探针和 2 秒空闲等待保持不变。
- 探索参考：accompanist-lyrics-ui 的 DesktopPlaybackClock.kt / windows_media.cpp（8 样本平均、LastUpdatedTime token、播放中 500 ms 采样）；BetterLyrics 用 PositionOffset=1000 + 1 秒同步阈值；Lyricify 的 Apple 稳定器闭源。回归用例：	ools/smoke.cs 的 pple clock averages eight timeline publications and resets on jumps。

## 二、酷狗：只读 hash，不读位置（2026-12-11 起）

酷狗 UI 是 Skia 自绘：没有 CDP（带 `--remote-debugging-port` 也不监听）、UIA 树是空的、
SMTC 只给歌名和状态。它每约 30 秒把位置写进 `%APPDATA%\KuGou8\KuGou.ini`（UTF-16 LE + BOM，
`[PlaybackState] LastPlayingSongPos=毫秒`），但这个文件**不能当位置源，已经整段删掉**。

删掉的理由（都有 log 证据）：
1. 重写非原子，`TryRead` 时好时坏；`age > 40 s` 也会被判成旧文件。
2. 一次读失败就让 `kugouDriven=false`，`smtc seek-follow` 立刻把「本来就落后十几秒的 ini 值」
   当成用户往回拖：时钟跳回、歌词退回 `♪ Waiting` 再从头来。2026-12-11「起风了」实测
   `smtc seek-follow reported=17.1 predicted=23.2`。
3. 即便读成功，文件也比音频落后约 3 秒（当时的 `UILag`），要用户自己拿歌词偏移去补。

现在：**位置完全用自走时钟** —— 换歌从 0 起、按真实时间走，每首记一行 `smtc clock pos=`；
ini 只在换歌时读一次 `LastPlayingSongHash`（`src/KugouState.cs` 的 `TryHash`），拿去问酷狗
目录要精确时长（`DurationByHash`，后台线程、30 分钟缓存）；没有 hash 就退回「歌词末行 +4 s」
估算，再不行 `PrimeDurationAsync` 探针。

`config.ini` 里的 `KugouIni` 键保留但不生效（老配置照常读取、不再落盘）。

历史教训（别再走回头路）：`UILag = 3.0` 那套「锚点 + 跑表」当年实测误差 ±0.2 s，但它的前提是
文件可靠 —— 前提不成立，整条链就该拆掉，而不是继续打补丁。两次自相矛盾的「三秒」结论也说明：
拿「文件自洽」证明它准是错的，只认对照视听。

## 三、CDP（Chromium 内核播放器）

网易云的 `<audio>` 是空壳（`currentTime` 恒 0），但**播放条是 `<input type=range>`**，
`value/max` 是浮点秒。探测顺序：media → range → `mm:ss` 文本 → 按钮 `title`。

两条必须守的规则：

1. **一个样本锚一次**：缓存最多 2.5 s 旧，每个 tick 重锚会让进度条来回跳；
   只在 `SampleSeq` 变化时锚、按 `SampleAt` 补年龄。
2. **CDP 报的跳变直接跟随**：用户在播放器里拖进度条，跳变就是真 seek。

`--cdpprobe <端口>` 会把四层各自读到什么写进 `data\cdpprobe.txt`，末行是 verdict。

## 四、换歌、seek、结尾

- **换歌必须从零开始**：`_pos`（播放头）、`_endHold`（播完停在末尾的闩）、`_lineIdx`
  都只属于上一首。位置不可信的播放器（网易云/酷狗/汽水）走「只前进」分支，
  拉不回 0 —— 于是进度条「从中间开始」或「直接满」，首行歌词按旧偏移选。
  现在 `rawKey`（AUMID|歌名）一变就 `_pos = -1; _endHold = false; _lineIdx = -1;`。
- **seek**：可信位置用 `|target − _pos| > 0.8` 判跳变；不可信那几家由各自的锚点/样本触发。
- **结尾**：`_pos > total − 0.4` 就钉到 `total` 并置 `_endHold`，解除需要
  `target < total − 5.0` 且持续 2.5 s。

## 五、没有任何来源时

`tlOk = false` → 时钟链落到秒表兜底：换歌从 0 起、按真实时间走，每首记一行
`kugou running on the fallback clock (no ini)`（酷狗）或 `clock source -> smtc/walker`（通用）。
进度条会走，但和音频对不齐 —— 这是可接受的降级，不要为了「看起来对」去猜。
