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

## 二、酷狗：读它自己的 ini

酷狗 UI 是 Skia 自绘：没有 CDP（带 `--remote-debugging-port` 也不监听）、
UIA 树是空的、SMTC 只给歌名和状态。但它每约 30 秒会把真实位置写进：

```
%APPDATA%\KuGou8\KuGou.ini      UTF-16 LE + BOM
[PlaybackState]
LastPlayingSongPos=235958       毫秒
LastPlayingTitleName=李荣浩 - 不遗憾
LastPlayingSongHash=40ce38d5db930f404eb26f58978bec3d
```

读法（`src/KugouState.cs`）：只在 mtime/length 变化时重新解析；`age > 40 s` 视为旧文件；
`TitleMatches()` 取最后一个 `" - "` 之后的歌名跟 SMTC 的歌名比，避免把别的歌的位置套上来。

锚点规则（`src/Smtc.cs` 酷狗块）：**每次新写入都直接采纳**，其余 tick 让自走时钟走。

**一次读失败不许把时钟交出去（2026-12-11 修，提交待补）**：酷狗把 ini 重写是非原子的，且 `age > 40 s` 会被判成旧文件，于是某个 poll 的 `TryRead` 可能失败，`kugouDriven` 跟着变 false。那一瞬间 `smtc seek-follow` 的判据（`!kugouDriven && IsLaggyTimeline && Playing && delta < -6`）就成立了 —— ini 里的位置本来就比自走时钟落后十几秒，于是被当成「用户往回拖」，时钟跳回去，歌词退回 `♪ Waiting` 再重新开始，表现就是「刷新」一下。现在：`_kugouIniKey` 记住这首已由 ini 驱动的歌，读失败也保持 `kugouDriven=true`（只记一行 `kugou ini unreadable; clock keeps free-running (no seek)`），并且 `seekBack` 还要求 `reported` 相对上一 poll 变化≥0.5 s（真的拖动才给新数字，重复同一个数是漂移不是跳变）。

### 那个「三秒」的故事（别再加回去，也别再删掉）

| 时间 | 结论 | 证据 |
| --- | --- | --- |
| 2026-12-01 上午 | 文件里就是实时位置，没有滞后 | 两次写入间隔 30.0 s，位置前进 30.157 s；`pos + age` 与下一次写入差 <0.5 s |
| 2026-12-01 下午 | **文件比音频落后约 3 秒** | 关闭 ini 读取时歌词偏移 0 全对；开 ini 后要手工设 +3 才对得上 |

两次结论互相矛盾，问题出在**测量方法**：上午那次是「文件自己跟自己比」（`pos+age` 对下一次
写入），只能证明写入间隔稳定，证明不了它和音频对齐。下午那次是**对照视听**（关掉 ini 听一遍、
开 ini 再听一遍），才知道文件落后。

所以现在 `KugouState.UILag = 3.0`，`live = kpos + age + 3.0`。

**以后要改这个数，只认一种量法**：把 ini 读出来的位置和酷狗窗口自己显示的 `mm:ss`
（或听感）放在同一秒对照，至少三个采样点，且要能解释「开头几秒没锚点」的差异。
不要再用「文件自洽」证明它准 —— 已经栽过一次。

诊断日志（每次写入一行，别删）：

```
kugou anchor pos=171.0 age=0.0 live=174.0 err=-0.20
kugou big jump -3.40s          |err| > 2 s 才打，说明这次采纳跳得远
```

`err` = 本次采纳值 − 自走时钟预测值。修好之后实测在 ±0.2 s 内浮动，不累积。

### 暂停

酷狗暂停后仍可能通过 SMTC 报 `Playing`，而 ini 停在原地。若继续 `pos + age`，
卡片会一路超前。当前实现：**暂停时不加 age**（只取落点），恢复播放再加。

曾经做过「暂停就完全不读 ini」的版本，结果是「暂停状态启动 Lyricard」时卡片显示 0.34 秒
（ini 里没有新写入，永远不锚）。所以现在是「读，但不延伸」，并且**换歌必锚一次**
（`_kugouLogged != np.Key`）。

### 位置可以整体关掉

`config.ini` 的 `KugouIni=False` 时：不读 ini、不锚位置，时钟退回 SMTC/自走；
**时长链照旧**（`durs.txt` → 歌词末行 → 探针），只有「按 hash 问目录」那条依赖 ini 会跳过。
用户自己测试时会用这个开关。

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
