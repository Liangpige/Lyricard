# 不靠 CDP，怎么知道「在放什么、放到哪了」

这份文档写给做同类工具的人（尤其是 Lilt2 的作者）：当一个播放器**没有**调试端口、或者你不打算开端口时，Lyricard 是怎么从系统里把「曲名 / 艺人 / 播放态 / 当前位置 / 总时长」抠出来的，哪些是硬信息、哪些是推测、推测错了怎么兜。

代码全部在 `src/Smtc.cs`（约 1400 行），配合 `src/Players.cs`、`src/AudioPeak.cs`、`src/NetEaseQueue.cs`、`src/CdpBridge.cs`。行号以 2026-11-30 的 `main` 为准。

---

## 1. 数据来源分三层

| 层 | 来源 | 拿到什么 | 可靠性 |
|---|---|---|---|
| 1 | WinRT `GlobalSystemMediaTransportControlsSession`（SMTC） | 标题、艺人、专辑、封面字节、播放态、时间轴 `StartTime/EndTime/Position`、可用的按钮集合 | 取决于播放器，网易云会撒谎 |
| 2 | 进程与音频会话（`Process` + `IAudioMeterInformation`） | 谁在跑、谁在出声 | 出声=真在播，很硬；但音量 0 或静音段会误判成没播 |
| 3 | 播放器自己的窗口标题（网易云专有） | `歌名 - 歌手` | 硬，但只有个别播放器这么做 |

第 2、3 层不是补充，是**纠错层**：第 1 层报的东西网易云常年不对，光靠它做出来的东西会「卡片停住、歌词不滚、按钮点了没反应」。

---

## 2. 拿播放信息

### 2.1 会话枚举与绑定过滤

```csharp
// src/Smtc.cs:370
var sessions = _mgr.GetSessions();
```

`GetSessions()` 的顺序**没有文档保证**，每次调用都可能不同；同一个 AUMID 可以挂多个会话（网易云就有「真会话 + 几个空壳」并存的情况，见 2.3）。所以不能取第一个。

绑定过播放器的用户，先按 AUMID 过滤：

```csharp
// src/Smtc.cs:381
var bound = BoundMatch;
if (bound != null)
{
    // Bindings win: anything the user did not bind is ignored entirely (that is
    // also how browsers stay out of the card).
```

浏览器永远不进名单——它们的 SMTC 会话会跟着标签页乱跳，且不会给时间轴。

### 2.2 读取本身：超时、stale 沿用

WinRT 的异步操作没有超时参数，必须自己等：

```csharp
// src/Smtc.cs:218
public static T Wait<T>(Windows.Foundation.IAsyncOperation<T> op, int limitMs = 20000)
{
    int guard = 0;
    while (op.Status == Windows.Foundation.AsyncStatus.Started && guard < limitMs)
        { Thread.Sleep(1); guard++; }
    if (op.Status != Windows.Foundation.AsyncStatus.Completed)
        throw new Exception("winrt async " + op.Status);
    return op.GetResults();
}
```

**属性读取只给 1.5 秒**（`src/Smtc.cs:749`）：

```csharp
props = Wait(s.TryGetMediaPropertiesAsync(), 1500);
```

原来的默认值是 20 秒，网易云某些版本一次属性请求能卡十几秒，整条轮询线程（200 ms 一轮）就被钉死了——表现出来的就是「卡片卡住、按钮全没反应」。1.5 秒之后放弃，下一轮再来。

读失败**不能丢整份快照**，否则卡片会在歌中间消失：

```csharp
// src/Smtc.cs:762
catch (Exception ex)
{
    // Keep the last title on a hiccup, but only for the same player: showing the
    // previous player's song under a new AUMID would be a lie the user can see.
    if (!samePlayer) throw;
    np.Title = _fbTitle; np.Artist = _fbArtist; np.Album = _fbAlbum;
    LogStale("props", np.Aumid, ex);
}
```

`_fbTitle/_fbArtist/_fbAlbum/_fbDur` 是「上一次读成功的数据」，每轮末尾更新；`LogStale` 按「播放器+类型」只记一行，不会刷屏。

### 2.3 多会话打分与粘滞

```csharp
// src/Smtc.cs:637
int ScoreSession(GlobalSystemMediaTransportControlsSession s, out string sig,
                 out bool advancing, out bool playing, out bool solid)
{
    ...
    bool hasTl = end > start && (end - start).TotalSeconds >= 1.0;
    // A session that carries a loaded track and a position is evidence of a real player;
    // a shell can report Playing too, but it never has both.
    solid = hasTl && pos > TimeSpan.Zero;
    ...
    if (hasTl) score += 6;
    if (pos > TimeSpan.Zero) score += 1;
    if (s.GetPlaybackInfo().PlaybackStatus == Playing) score += 8;
    if (hasTl && pos.TotalSeconds > last + 0.4) { score += 6; advancing = true; }
}
```

权重是踩出来的：

- **`Playing` 必须压过「有时间轴」**。反例：暂停的 Apple Music（有完整时间轴 6+1+…）会稳压正在播的网易云（无时间轴，只有 8 分），卡片于是跟一个暂停的播放器。
- **位置在前进 +6** 是最强证据（`pos > last + 0.4`），但它只在有时间轴时可用。
- `solid` 用来挡空壳：空壳也会喊 `Playing`，但它**同时**没有时间轴、位置恒 0。

选出来之后**不能每轮都换**：

```csharp
// src/Smtc.cs:464
bool promote = !curPlaying && bestPlaying && bestSolid;
if (!curAdvancing && (promote || bestScore >= curScore + 3))
{
    if (bestSig == _challengerSig) _challengerPolls++;
    else { _challengerSig = bestSig; _challengerPolls = 1; }
    if (_challengerPolls >= 2) switchNow = true;
}
```

两条规则：

1. **`promote`**：现在这个没在播、挑战者在播且是 solid → 连续两轮就换（不要求 +3）。
2. 其余情况要 **`bestScore >= curScore + 3`** 且连续两轮领先。
3. 当前会话**位置在前进**时，一律不换。

「按引用认会话」这个细节也别省：

```csharp
// src/Smtc.cs:415
bool curByRef = false;
for (...) if (ReferenceEquals(probe, _sess) && bound(...)) { curByRef = true; break; }
bool isCur = curByRef ? ReferenceEquals(cand, _sess)
                      : (curSess == null && sig == _pickSig);
```

同播放器的多个空壳签名完全相同（`aumid|整秒|end`），用签名认「当前会话」会认到枚举顺序里的第一个，而不是我们真正在读的那个。

### 2.4 「说没在播，其实在响」：音频表纠错

网易云会一直报 `Paused` 却在放歌，光信状态会让歌词时钟冻住，看起来像「歌词没加载」。

```csharp
// src/Smtc.cs:602
static bool SessionAudible(string aumid)
{
    string exe = Players.ExeFor(aumid);
    if (exe.Length == 0) return false;
    return AudioPeak.IsProcessAudible(exe, 0.010);
}
```

`AudioPeak` 走 `IAudioSessionManager2` 枚举默认输出设备上的所有会话，按进程 ID 匹配，读 `IAudioMeterInformation.GetPeakValue()`：

```csharp
// src/AudioPeak.cs
int[] pids = PidsOf(exe);            // 同名进程的全部 pid，缓存 900 ms
...
sess2.GetProcessId(out uint pid);
if (!map.ContainsKey(pid)) continue;
float peak; meter.GetPeakValue(out peak);
if (peak >= threshold) return true;
```

**只认 `ps[0]` 是错的**：网易云同时开着 UI / renderer / downloader 好几个 `cloudmusic.exe`，音频会话挂在哪个上不确定；按名字取第一个 pid，会在这类机器上永远返回 false（这就是「网易云状态永远暂停」的成因之一）。

纠错规则（`src/Smtc.cs:818`）：

```csharp
if (SessionAudible(np.Aumid)) _audiblePolls++;
else _audiblePolls = 0;
// ~1 s of real sound before we overrule a "paused" report; a short fade-out or a beep
// from another app must not resurrect the play icon.
if (!np.Playing && _audiblePolls >= 5) np.Playing = true;
```

5 轮 × 200 ms ≈ 1 秒。反过来**不成立**：报 Playing 但没声音时不改判（静音、前奏、淡出都会误杀），让下面的进度逻辑去处理。

### 2.5 「标题是 Loading」：占位标题

网易云某些版本整场把 `Loading`（无艺人、无时长）当正式元数据上报，真名只在暂停/切歌闪一两帧。

```csharp
// src/Smtc.cs:209
static bool IsPlaceholderTitle(string t)
{
    string s = (t ?? "").Trim().ToLowerInvariant();
    return s.Length == 0 || s == "loading" || s == "loading..." || s == "buffering"
        || s == "connecting" || s == "加载中" || s == "正在加载" || s == "…" || s == "...";
}
```

命中之后的优先顺序（`src/Smtc.cs:774`）：**播放器自己的窗口标题 → 上一次的真名 → 保持原样**。

```csharp
string wnArtist = "";
string wnTitle = Players.IsNetEase(np.Aumid) ? NetEaseWindowTrack(out wnArtist) : null;
if (!string.IsNullOrEmpty(wnTitle)) { np.Title = wnTitle; np.Artist = wnArtist; np.Album = ""; }
else if (samePlayer) { np.Title = _fbTitle; np.Artist = _fbArtist; np.Album = _fbAlbum; }
```

`NetEaseWindowTrack` 就是 `EnumWindows` + `GetWindowThreadProcessId` 找 `cloudmusic` 的 `OrpheusBrowserHost` 窗口，读标题按**最后一个** `" - "` 拆歌名/艺人。这条路比 SMTC 硬，且跟着播放走。

### 2.6 传输命令：发完要验收

```csharp
// src/Smtc.cs:1274
void Transport(string label, GlobalSystemMediaTransportControlsSession s,
               Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> call,
               Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> flip = null)
{
    RunOnWorker(delegate {
        string before = SessionState(s);
        bool ok = WaitAction(call(s));
        Thread.Sleep(420);
        bool moved = SessionState(s) != before;
        LyricsService.Log("transport " + label + " ok=" + ok + " moved=" + moved + " aumid=" + ...);
        if (ok && moved) return;
        if (flip != null) { /* 反向再来一次，状态撒谎时自愈 */ }
        var alt = _altSess;                       // 同 AUMID 的次优会话
        if (alt == null || ReferenceEquals(alt, s)) return;
        if ((alt.SourceAppUserModelId ?? "") != (s.SourceAppUserModelId ?? "")) return;  // 绝不跨播放器
        ...
    });
}
```

三个要点：

1. **返回值不算数**。空壳会话 `TryPlayAsync()` 也返回 true，但什么都不做；必须 420 ms 后比对 `状态|位置毫秒`。
2. **`flip`**：`PlayPause` 先问音频表「是不是在响」再决定发 play 还是 pause；发错了这条会反向再来一次。
3. **单线程串行**：`RunOnWorker` 用 `Interlocked` 挡并发，一个命令没回来之前其余点击丢弃（不排队），否则连点会堆线程。

命令本身的上限也收紧了：

```csharp
// src/Smtc.cs:246
// 2.5 s is the ceiling: a media command that has not answered by then will not.
while (a.Status == AsyncStatus.Started && guard < 2500) ...
```

20 秒的旧上限会让一个卡住的命令占住传输线程一分钟的三分之一，用户看到的就是「按钮死了」。

### 2.7 封面

封面字节来自 `props.Thumbnail.OpenReadAsync()`，用 FNV-1a 哈希判断「是不是同一张」：

```csharp
// src/Smtc.cs:1242
static string ArtHash(byte[] data)
{
    ulong h = 14695981039346656037UL;
    for (int i = 0; i < data.Length; i++) { h ^= data[i]; h *= 1099511628211UL; }
    return h.ToString("x16");
}
```

有些播放器**晚一拍**才给封面（先给上一首的），所以「新歌来了但图还是旧的」这种情况会再观察一段时间（1.5 s 或 4 s，看字节大小），拿到不同哈希才换图。

### 2.8 播放态切换时不能重读位置

这是最反直觉的一条，写在锚点那段：

```csharp
// src/Smtc.cs:922
else if (np.Playing != _anchorPlaying)
{
    // Play state changed. Do NOT re-read the reported position here: clients that lie
    // report 0.35 while playing and 0.0 the moment you pause, which used to restart the
    // bar. Freeze the clock where our own estimate says it is.
    double est = _anchorPos.TotalSeconds + (_anchorPlaying ? (nowLocal - _anchorAt).TotalSeconds : 0.0);
    ...
}
```

暂停/继续的时候，**用我们自己算出来的位置**，不碰播放器报的数。

---

## 3. 推测进度：锚点 + 自走时钟

### 3.1 一句话

> 我们维护 `_anchorPos`（某个时刻的位置）与 `_anchorAt`（那个时刻），界面读的是 `_anchorPos + (现在 - _anchorAt) × 播放中`。播放器报的位置只用来**纠偏**，不直接显示。

```csharp
// src/Smtc.cs:89
r.Pos = _anchorPos.TotalSeconds + (_anchorPlaying ? dt : 0.0);
```

为什么不直接显示 `tl.Position`：Apple Music 只给整秒且 3–8 秒跳一次；网易云经常给 0.35 一直不动；酷狗暂停时归零。直接显示就是「一卡一卡、来回跳」。

### 3.2 起锚多给 0.35 秒

```csharp
// src/Smtc.cs:917
// start our free-run clock slightly ahead of the truncated value: the app reports
// whole seconds, so the true position at that instant is somewhere in [P, P+1).
_anchorPos = TimeSpan.FromSeconds(reported + 0.35);
```

### 3.3 「冻结」判定：报的数一直不变

```csharp
// src/Smtc.cs:946
if (Math.Abs(reported - _lastReported) < 0.5) _frozenPolls++;
else { _frozenPolls = 0; _lastReported = reported; }
frozen = _frozenPolls > 15;   // ~3s at the 200ms poll rate
```

容差取 0.5 秒是有原因的：MD3Music 的位置会「抖十分之一秒但整体是卡住的」，用 1 ms 容差的话每一轮都像新数据，时钟就会不停往旧值上重同步，界面每几秒往回跳一下。

冻结时用自由时钟，并把自己重锚到预测值（这样等它恢复更新时不会跳）：

```csharp
// src/Smtc.cs:990
else if (frozen)
{
    _anchorPos = TimeSpan.FromSeconds(predicted);
    _anchorAt = nowLocal;
}
```

### 3.4 哪些播放器的位置「不能信」

```csharp
// src/Players.cs:159
public static bool IsLaggyTimeline(string aumid)
{
    if (IsNetEase(aumid)) return true;
    string s = (aumid ?? "").ToLowerInvariant();
    return s.IndexOf("kugou") >= 0 || s.IndexOf("kgmusic") >= 0 || s.IndexOf("md3music") >= 0;
}
```

对这类播放器，**大幅跳变一律不跟随**（除了明确的 seek，见下一条），否则歌曲中途会突然倒回去几十秒。

### 3.5 区分「真 seek」和「假跳变」

```csharp
// src/Smtc.cs:960
bool seekBack = Players.IsLaggyTimeline(np.Aumid) && np.Playing
                && reported > 1.0 && delta < -6.0;
```

三个条件同时满足才算用户拖动：laggy 名单 + **正在播** + 报的值是一个像样的数（>1 秒，排除 0.3 秒那种谎）+ 比预测小 6 秒以上。暂停时的 0.35/0 不会误判成 seek。

### 3.6 普通播放器的纠偏梯度

```csharp
// src/Smtc.cs:1005
else if (ad > 4.0 && !Players.IsLaggyTimeline(np.Aumid))       // 真跳变：重锚
else if (ad > 2.0 && !Players.IsLaggyTimeline(np.Aumid))       // 小偏差：补 40%，单次上限 ±1.5s
else { _deltaSum += delta; _deltaN++; if (_deltaN >= 20) ... } // 只统计平均偏差，不动手
```

`ad` 是「报的值 − 我们预测的值」。2 秒以内当噪声，2–4 秒按 40% 慢慢拉，4 秒以上才认为是新起点。

### 3.7 如果有 CDP：一个样本锚一次

```csharp
// src/Smtc.cs:972
long seq = CdpBridge.SampleSeq;
if (seq != _cdpSeq)
{
    _cdpSeq = seq;
    double age = (nowLocal - CdpBridge.SampleAt).TotalSeconds;
    if (age < 0) age = 0; if (age > 1.5) age = 1.5;
    _anchorPos = TimeSpan.FromSeconds(reported + age);
    _anchorAt = nowLocal;
    _frozenPolls = 0; _lastReported = reported; frozen = false;
}
```

这里踩过一个坑：缓存最多 2.5 秒旧，如果**每个 tick** 都按缓存重锚，界面先跑到缓存前面、下个样本落地再往回跳，进度条会来回动。按「样本序号」锚一次，并用样本年龄补偿，才单调。

### 3.8 什么时候判定「这个播放器的位置是假的」

```csharp
// src/Smtc.cs:1061
bool frozenIsLying = frozen && Players.IsLaggyTimeline(np.Aumid);
bool fakeZero = reported < 1.0 && predicted > 5.0;
if (np.Playing && (frozenIsLying || fakeZero))
{
    _trusted = false;
    LyricsService.Log("pos untrusted t=" + np.Title + " reported=... predicted=...");
}
```

`_trusted == false` 之后这首歌就不再信它报的数，纯自走时钟 + 真实时长撑到下一首。注意只有**在播**时才敢这么判：暂停的时候位置本来就不动。

---

## 4. 总时长

### 4.1 基本公式

```csharp
// src/Smtc.cs:842
np.Dur = tlEnd > tlStart ? (tlEnd - tlStart) : TimeSpan.Zero;
np.Start = tlOk ? tlStart : TimeSpan.Zero;
```

`EndTime - StartTime` 才是长度；`StartTime` 不为 0 的流（直播回看、某些 CDN）必须减掉，否则歌词与进度条整体偏。

同理，**我们把位置换算成「相对时间轴起点」来显示与定位歌词**：

```csharp
double reported = tlOk ? (tlPos - tlStart).TotalSeconds : (_anchorValid ? _anchorPos.TotalSeconds : 0.0);
```

而发 seek 的时候要加回去：

```csharp
// src/Smtc.cs:1382
// The card's position is relative to the timeline start; the session wants absolute.
var snap = Current;
if (snap != null && snap.Has) t += snap.Start;
```

### 4.2 网易云：EndTime 报 0，用它的播放队列补

```csharp
// src/Smtc.cs:848
if (np.Dur.TotalSeconds < 1 && Players.IsNetEase(np.Aumid))
{
    double known = NetEaseQueue.LookupDuration(np.Title, np.Artist);
    if (known > 1) { np.Dur = TimeSpan.FromSeconds(known); ... }
}
```

`NetEaseQueue` 读的是网易云自己的本地播放队列文件，按「标题+艺人」查时长。

### 4.3 占位标题不丢时长

```csharp
// src/Smtc.cs:860
if (placeholder && np.Dur.TotalSeconds < 1 && _fbDur.TotalSeconds > 1) np.Dur = _fbDur;
```

### 4.4 其它兜底

- CDP 层的 `range.max`（网易云进度条的 `max` 属性就是总秒数）。
- 窗口模式（不读 SMTC）下用「网易云队列 → 歌词最后一行时间 + 4 秒」。
- 时长 < 1 秒一律当「未知」，不参与进度条比例计算（否则每次除零或满格）。

### 4.5 三家都搜不到时问 Apple 的公开目录

`PrimeDurationAsync` 的顺序是 `kugou → qq → netease → itunes`（`src/Lyrics.cs:1086`）。iTunes Search API
不需要 key：`https://itunes.apple.com/search?media=music&entity=song&limit=12&term=…`，返回
`trackTimeMillis`。

但 Apple 的中文目录里塞满了翻唱和卡拉 OK，一条 `小半` 能同时给出「Chloe Er 300.9 s」和真正的
「Chen Li 297.2 s」，而艺人名还被罗马化（中文名匹配不上），逐条打分分不出真假。能分出来的是
**一致性**：真母带会以同一长度重复出现好几次，翻唱各占一个长度。所以只接受「标题归一化后完全
相同、且至少两条命中长度相差 ≤1.5 秒」的结果；只有一条命中时必须艺人相似度 ≥0.5。否则宁可不给
（调用方会退回歌词末行估算）。

实测（2026-12-01）：

| 查询 | iTunes 返回 | 采用? |
|---|---|---|
| 小半 / 陈粒 | 300.9（Chloe Er 翻唱）、297.2（Chen Li 真母带） | 否 —— 各自孤立，无法判定 |
| 红色高跟鞋 / 蔡健雅 | 242.6、189.9（都是翻唱） | 否 |
| Levitating / Dua Lipa | 203.8 ×3、203.1 ×3、250.3（remix）、264.5（live） | 是 —— 原版簇 203.8 |

`score` 相同时仍按「标题相似度 → 艺人相似度 → 时长」排序，所以簇内任取一条都不影响结果。

---

## 5. 降级矩阵

| 情况 | 行为 |
|---|---|
| 属性读超时（1.5 s） | 沿用同播放器上次的标题/艺人/专辑，记一行 `smtc props stale` |
| 时间轴读失败 | 沿用上次时长与上次位置，记一行 `smtc timeline stale` |
| 会话消失（播放器退出） | 连续 5 次失败才清快照，避免抖动时卡片闪烁 |
| 位置冻结 > 3 秒 | 自走时钟，不跟随报的数 |
| 位置报 0 但预测已过 5 秒 | 判 `untrusted`，整首只用自走时钟 |
| 音频在响但状态是 Paused | 5 轮（≈1 s）后强制 Playing |
| 标题是 `Loading` 之类 | 窗口标题 → 上次真名 → 原样 |
| 传输命令没生效 | 反向命令一次 → 同 AUMID 次优会话一次，全部记日志 |
| 卷 0 / 静音 | 音频表失明，只信 SMTC 的播放态 |

---

## 6. 实测数字（本机 Windows 11 / i5-12400F）

| 项目 | 数字 |
|---|---|
| 轮询周期 | 200 ms（`Thread.Sleep(200)`，`src/Smtc.cs:592`） |
| 属性读取上限 | 1500 ms |
| 时间轴/状态读取 | 同步调用，毫秒级 |
| 传输命令上限 | 2500 ms，验收再等 420 ms |
| 音频表判定 | 峰值 ≥ 0.010，连续 5 轮 |
| 冻结判定 | 15 轮 ≈ 3 s |
| 位置容差 | 0.5 s（冻结判定）/ 2 s（小偏差）/ 4 s（重锚） |
| 自走时钟与真值误差 | 网易云（无 CDP）稳定在 ±1.5 s 内，10 分钟不漂 |
| 开 CDP 后 | ±0.2 s（400 ms 轮询，2.5 s 缓存，样本年龄补偿） |

---

## 7. 明确不做的

1. **不注入播放器、不改它的文件、不读它的内存。** 只读系统 API 和它自己发布的元数据。读内存能拿到更准的数，但那需要管理员权限、会跟版本绑定、也容易被杀软当成恶意行为。
2. **不猜「没有时间轴的播放器」的进度从哪一秒开始。** 没有信息就是没有信息；网易云那种「位置永远 0.35」的情况，我们选择「从 0 开始自走 + 用真实时长压住」，而不是假装知道。
3. **不做「跨播放器」的命令重试。** 次优会话必须同 AUMID，否则用户点暂停可能暂停了另一个播放器。

---

## 8. 代码索引

| 文件:行 | 内容 |
|---|---|
| `src/Smtc.cs:89` | 快照位置 = 锚点 + 自走 |
| `src/Smtc.cs:218` | `Wait<T>` 异步上限 |
| `src/Smtc.cs:246` | 传输命令 2.5 s 上限 |
| `src/Smtc.cs:602` | `SessionAudible` |
| `src/Smtc.cs:415` | 按引用认当前会话 |
| `src/Smtc.cs:464` | 粘滞切换规则 |
| `src/Smtc.cs:637` | `ScoreSession` |
| `src/Smtc.cs:749` | 属性读取 1.5 s |
| `src/Smtc.cs:768` | 占位标题处理 |
| `src/Smtc.cs:818` | 音频表纠错 Playing |
| `src/Smtc.cs:848` | 网易云队列补时长 |
| `src/Smtc.cs:842` | `Dur = End - Start` |
| `src/Smtc.cs:880` | CDP 闸门（`cdpFits`） |
| `src/Smtc.cs:917` | 起锚 +0.35 s |
| `src/Smtc.cs:922` | 播放态变化不重读 |
| `src/Smtc.cs:946` | 冻结判定 |
| `src/Smtc.cs:960` | 真 seek 判定 |
| `src/Smtc.cs:972` | CDP 样本一次一锚 |
| `src/Smtc.cs:1005` | 纠偏梯度（4 s / 2 s） |
| `src/Smtc.cs:1061` | `untrusted` 判定 |
| `src/Smtc.cs:1274` | `Transport` 验收与重试 |
| `src/Smtc.cs:1382` | seek 加回时间轴起点 |
| `src/AudioPeak.cs:157` | 音频会话枚举与峰值（`PidsOf` 在 :126） |
| `src/Players.cs:159` | `IsLaggyTimeline` |
| `src/NetEaseQueue.cs` | 网易云队列时长 |
