# Lyricard 的歌词匹配：从「这首歌是谁」到「这一行什么时候唱」

这份文档讲 Lyricard（浮声）怎么给一首正在播的歌找到对应歌词，以及在拿不准时为什么选择**不显示**而不是硬塞。

代码全在 `src/Lyrics.cs`（约 1,600 行），个别常量与调用点标在别的文件里。文中所有 `文件:行号` 都对着当前 HEAD 校对过；数字（门槛、权重、超时）都是代码里的真实值。

一句话的判据：

> 歌名像、艺人像、时长对得上，三者加权过线才收；过不了线就当作「这首歌没有歌词」。宁可空着，也不显示别人的词。

---

## 1. 总览

```
Get(title, artist, duration, force)
  ├─ 本地 data\lrc\*.lrc ──命中且 ≥3 行──▶ 直接返回（Score=1.0，最高权威）
  ├─ 缓存 data\lyrics\<key>.lrc ──且 Score ≥ 0.80──▶ 直接返回
  ├─ 负缓存 data\lyrics\<key>.miss ──6 小时内──▶ 返回 null（不联网）
  └─ Pick()
       ├─ 本地再试一次（Pick 自己也查一次本地，用于 skip 逻辑）
       ├─ Sources 并行：qq / netease / kugou / lrclib（顺序按标题是否含中日韩）
       │     └─ 每源：Search（两轮查询）→ 最多 4 个候选 → Score 打分
       │            └─ 过门槛：0.80 总分 且 0.72 标题相似度
       │     └─ 取词：FetchLyric（四个源各自的接口）
       ├─ BestOf()：只比通过的源，取最高分
       ├─ 命中后再等 700 ms，让更高分的源翻盘
       └─ 全挂：本地纯音乐 → 任一源的「纯音乐」结论
  └─ 片段过滤（网络源）：歌词只唱到一半，丢弃
  └─ 写缓存 / 写负缓存（只有真的"查过但没有"才写）
```

---

## 2. 一次 `Get()` 的决策顺序

`src/Lyrics.cs:432`

```csharp
public LyricDoc Get(string title, string artist, double duration, bool force)
{
    string skipSrc = SkipSource;
    SkipSource = null;
    _netFail = false;
    bool skipLocal = (skipSrc == "local");
    string key = KeyFor(title, artist, duration);
    string file = Path.Combine(CacheDir, key + ".lrc");
    string miss = Path.Combine(CacheDir, key + ".miss");
```

三个细节值得单独说：

- `SkipSource` 是**一次性**的（"换一个歌词源"菜单项写它），本次读完立刻置 null，下一次取词恢复正常顺序。
- `skipLocal` 只在使用"换源"且点名的正是本地时成立 —— 这时连本地都不看，而且**不写缓存**，否则网络版会永久压住用户自己的 `.lrc`。
- `_netFail` 在每次调用开头清掉，用来区分「源里没有这首歌」和「这次网络挂了」。

### 2.1 本地优先

`src/Lyrics.cs:446`

```csharp
if (!skipLocal)
{
    var own = TryLocal(title, artist, duration);
    if (own != null && (own.Lines.Count >= 3 || own.Instrumental))
    {
        own.Score = 1.0;
        Log("  take local " + own.Matched + " lines=" + own.Lines.Count +
            " instr=" + own.Instrumental + " (authoritative, cache bypassed)");
        return own;
    }
}
```

用户自己放进 `data\lrc` 的文件被当作权威：**越过缓存、越过负缓存、越过网络**。行数 3 行以上就收（短文件也只警告不丢弃）。

### 2.2 缓存复用要过今天的门槛

`src/Lyrics.cs:458`

```csharp
bool localFile = (doc.Source ?? "").StartsWith("local", StringComparison.OrdinalIgnoreCase);
if (localFile || doc.Score >= 0.80) return doc;
Log("  cache stale " + key + " score=" + doc.Score.ToString("0.###", ...) + " -> searching again");
```

这是为了防止「旧的、更宽松的版本写下的缓存」永久生效：缓存里的 `Score` 低于今天的接受线就重查并覆盖。（早期版本没有写 `Score` 的缓存，会重查一次。）

### 2.3 负缓存

`src/Lyrics.cs:479`

```csharp
if (File.Exists(miss))
{
    var age = DateTime.Now - File.GetLastWriteTime(miss);
    if (age.TotalHours < 6) return null;
}
```

6 小时。写的时候有前提（见 §3.2）：只有「所有源都正常回答、确实没有」才写；网络失败不写。

### 2.4 片段过滤

`src/Lyrics.cs:497`

```csharp
bool trusted = found != null && (found.Source ?? "").StartsWith("local", ...);
if (found != null && !trusted && !found.Instrumental && found.Lines.Count > 0)
{
    double ends = found.Lines[found.Lines.Count - 1].Time;
    if (duration >= 120.0)      floor = Math.Max(55.0, duration * 0.5);
    else if (duration <= 0.0)   floor = 90.0;
    if (floor > 0 && ends < floor)
    {
        Log("  drop fragment lyric " + found.Matched + " " + why);
        found = null;
    }
}
```

两种尺度，因为时长不一定知道：

| 已知时长 | 要求歌词覆盖 | 例子 |
| --- | --- | --- |
| `duration ≥ 120 s` | 到最后一行 ≥ `max(55, duration/2)` | 240 s 的歌，歌词至少要唱到 120 s |
| `duration ≤ 0`（未知） | 到最后一行 ≥ 90 s | 防止「TV size」「30 秒试听」混进来 |
| `0 < duration < 120` | 不检查 | 短歌/纯音乐正常 |

本地文件永远不过滤：用户自己做的 `.lrc` 可能只抄了副歌。

---

## 3. 键、缓存与负缓存

### 3.1 键

`src/Lyrics.cs:336`

```csharp
static string KeyFor(string title, string artist, double dur)
{
    string k = TextUtil.Clean(title) + "|" + TextUtil.Clean(artist) + "|" + ((int)(dur / 5)).ToString(...);
    using (var md5 = MD5.Create())
    {
        byte[] h = md5.ComputeHash(Encoding.UTF8.GetBytes(k));
        var sb = new StringBuilder();
        for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2"));
        return sb.ToString();
    }
}
```

- `TextUtil.Clean` 会把大小写、全角/半角、标点差异抹平（见 §7.1）。
- 时长按 **5 秒一档**取整：同一首歌不同来源报 239 与 241 秒，命中同一个键。
- 文件：`data\lyrics\<key>.lrc`（命中）、`data\lyrics\<key>.miss`（空结果）。

### 3.2 什么时候写负缓存

`src/Lyrics.cs:535`

```csharp
if (!_netFail) File.WriteAllText(miss, DateTime.Now.ToString("o"));
else Log("  no negative cache (network failure) " + key);
```

这是 v0.4.7 之后的行为。之前只要查不到就写 `.miss`，于是**一次网络抖动 = 这首歌六小时内没歌词**。这条修掉的正是「经常没有歌词」——本机实测 `.miss` 里 18 条，其中多半是当时的网络失败。

`_netFail` 的来源：`GetBytes` 只在 `WebException` 上置位（重试一次仍失败），别的异常（解析失败、JSON 变了）不算网络失败。

---

## 4. 本地文件

### 4.1 目录与读取

`src/Lyrics.cs:826` 起 `LocalDir` = `Config.Dir\lrc`（程序目录下的 `data\lrc`）。

`src/Lyrics.cs:839`

```csharp
static string ReadTextSmart(string path)
{
    byte[] raw = File.ReadAllBytes(path);
    if (BOM UTF-8) ... ; if (BOM UTF-16LE) ... ; if (BOM UTF-16BE) ... ;
    try { return new UTF8Encoding(false, true).GetString(raw); } catch { }
    try { return Encoding.GetEncoding(936).GetString(raw); } catch { }
    return Encoding.UTF8.GetString(raw);
}
```

下载站的 `.lrc` 大量是 GBK/GB18030，也有 UTF-16 的。先认 BOM，再试**严格** UTF-8（带 `throwOnInvalidBytes`，坏字节会抛），失败退 GBK(936)，最后才硬解 UTF-8。严格模式是关键：宽松 UTF-8 会把 GBK 字节解成一串 `�`，看着「读到了」，其实整篇是垃圾。

### 4.2 文件名匹配

`src/Lyrics.cs:855`

```csharp
string want = TextUtil.Clean(TextUtil.StripBrackets(title));
foreach (string f in Directory.GetFiles(dir, "*.lrc"))
{
    string n = TextUtil.Clean(Path.GetFileNameWithoutExtension(f));
    double sim = TextUtil.Similar(want, n);
    int dash = n.IndexOf(" - ", StringComparison.Ordinal);
    if (dash > 0)   // "歌名 - 艺人" 或 "艺人 - 歌名"
    {
        sim = Math.Max(sim, TextUtil.Similar(want, n.Substring(0, dash)));
        sim = Math.Max(sim, TextUtil.Similar(want, n.Substring(dash + 3)));
    }
    if (n.StartsWith(want)) sim = Math.Max(sim, 0.95);
    if (sim > bestSim) { bestSim = sim; bestPath = f; }
}
if (bestPath == null || bestSim < 0.80) return null;
```

只认歌名，**不看艺人**（本地文件是用户自己整理的，文件名里常常没有艺人）。门槛 0.80，和网络源一致。

代价说清楚：同名的两首歌（比如两个「晴天」）在本地目录里会撞。这是刻意的取舍 —— 用户放的文件的优先级高于猜。

### 4.3 本地文件不过滤

`TryLocal` 里最后一步是 `Sanitize(doc, title, artist, 0)`，传 `duration = 0`，等于跳过片段过滤。文本没有时间轴时记一行 `local file has no timed lines (plain text?)` 并返回空文档（于是卡片显示"没有歌词"而不是乱猜）。

---

## 5. 源、顺序与并发

### 5.1 顺序

`src/Lyrics.cs:819`

```csharp
static string[] PreferredSources(string title)
{
    if (HasCjk(title)) return new string[] { "qq", "netease", "kugou", "lrclib" };
    return new string[] { "lrclib", "qq", "netease", "kugou" };
}
```

中日韩标题优先中文库（QQ → 网易云 → 酷狗），拉丁标题优先 lrclib。**顺序只影响谁先被问到，不影响谁被采用**：四个源并行，最后按分数选。

### 5.2 并行与两个超时

`src/Lyrics.cs:897` `Pick()`：

```csharp
foreach (string src in PreferredSources(title))
{
    string s = src;
    Thread th = new Thread(delegate ()
    {
        try { var r = TrySource(s, title, artist, duration); lock (results) results.Add(r); }
        catch { }
    });
    th.IsBackground = true;
    th.Start();
}
```

总等待 `SourceTimeoutMs = 6000`（`:803`）；第一个过门槛的结果出现后，再给 `GraceMs = 700`（`:804`）让更高分的源赶上来：

```csharp
DateTime until = DateTime.Now.AddMilliseconds(GraceMs);
while (DateTime.Now < until)
{
    var better = BestOf(results);
    if (better != null && better.Score > best.Score + 0.02) { best = better; break; }
    Thread.Sleep(20);
}
```

单次 HTTP 的超时是各源自己定的（QQ/网易云 4 s，酷狗 6 s，lrclib 4 s），所以最坏情况是 6 s 总闸先到。

### 5.3 一个源死了不影响别的

`TrySource` 整个包在 try 里，异常只记一行，返回空结果；`Pick` 不看失败，只看「谁的分数最高且过门槛」。四个源全挂时返回 null，此时 `_netFail` 为真，**不写负缓存**，四秒后（`CardWindow` 的歌词重试）再来一次。

---

## 6. 搜索

### 6.1 两轮查询

`src/Lyrics.cs:1198`

```csharp
list = SearchRaw(src, (t + " " + artist).Trim(), title, artist, duration);
SortCands(list);
if (list.Count == 0 || list[0].Score < 0.85)
{
    var more = SearchRaw(src, t, title, artist, duration);   // 只搜歌名
    ... 去重合并 ...
}
```

先搜「歌名 + 艺人」，最高分不到 0.85 再用「纯歌名」搜一次。第二轮的候选会一起参与打分，`Id` 相同的去重。

`TextUtil.SearchTitle`（`:81`）会先去掉括号内容（`(Live)`、`(feat. X)`）再搜，因为搜索引擎对括号里的词很敏感。

### 6.2 四个源的接口

| 源 | 搜索 | 取词 | 备注 |
| --- | --- | --- | --- |
| QQ | `c.y.qq.com/soso/fcgi-bin/client_search_cp?format=json&n=10&w=…` | `c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?songmid=…&nobase64=1` | `songmid` 同时是 TTML 词库的键 |
| 网易云 | `music.163.com/api/search/get/web?type=1&limit=12&s=…` | `music.163.com/api/song/lyric?id=…&lv=1&tv=-1` | `id` 同时是 TTML 词库的键 |
| 酷狗 | `mobiles.kugou.com/api/v3/search/song?…` | `krcs.kugou.com/search` → `lyrics.kugou.com/download`（base64） | 中文标题**直接跳过**，见 §13.1 |
| lrclib | 无搜索（按歌名+艺人直查） | `lrclib.net/api/get?track_name=…&artist_name=…&duration=…` | 优先 `syncedLyrics`，没有才用 `plainLyrics` |

酷狗的搜索响应**同一批结果里字段编码可能不同**（UTF-8 与 GB18030 混着），所以 `SearchRaw` 把字节读回来分别按两种编码解析，哪个解析出的标题能匹配上就用哪个：

`src/Lyrics.cs:1080`

```csharp
if (HasCjk(title) || HasCjk(artist)) { Log("  kugou skip cjk t=" + title); return outp; }
byte[] bytes = GetBytes(url, "http://www.kugou.com/", 6);
string asUtf8 = Encoding.UTF8.GetString(bytes);
string asGbk = null;
try { asGbk = Encoding.GetEncoding(936).GetString(bytes); } catch { }
AddKugou(outp, asUtf8, title, artist, duration);
if (outp.Count == 0 && asGbk != null) AddKugou(outp, asGbk, title, artist, duration);
```

---

## 7. 候选打分

`src/Lyrics.cs:1382` `Score(title, artist, duration, Cand c)` —— 三个量：标题相似 `ts`、艺人相似 `asim`、时长相似 `dsim`，加权平均。

### 7.1 标题：四种形态取最大

```csharp
double ts = TextUtil.Similar(TextUtil.StripBrackets(title), c.Name);
double t;
t = TextUtil.Similar(title, c.Name);                                              if (t > ts) ts = t;
t = TextUtil.Similar(TextUtil.StripBrackets(title), TextUtil.StripBrackets(c.Name)); if (t > ts) ts = t;
t = TextUtil.Similar(TextUtil.StripDecorations(TextUtil.StripBrackets(title)),
                     TextUtil.StripDecorations(TextUtil.StripBrackets(c.Name)));   if (t > ts) ts = t;
```

`TextUtil.Similar`（`:108`）是「Levenshtein 相似度」与「LCS 相似度」取大者：

```csharp
int max = Math.Max(a.Length, b.Length);
double lev = 1.0 - (double)Levenshtein(a, b) / max;
double lcs = (double)LcsLength(a, b) / max;
return lev > lcs ? lev : lcs;
```

原因写在注释里：Levenshtein 对插入惩罚两次，而目录里常有 `feat.`、`(抖音版)` 这类尾巴；LCS 对此宽容。Lyricify 也是这么做的（长标题用编辑距离，短标题用 LCS）。

`TextUtil.Clean`（`:52`）会：去 `®™©`、去引号、转小写、把非字母数字的 ASCII 折叠成单个空格、**保留 CJK（`> 0x2E80`）**。所以「稻香 (Live)」→ `稻香`。

### 7.2 版本标签：同名不同录音

```csharp
string vt = VersionTags(title), vc = VersionTags(c.Name);
bool verDiff = vt != vc;
if (verDiff && ts > 0.90) ts *= 0.92;
```

`VersionTagRx`（`:1360`）抓 `live / remix / dj / acoustic / instrumental / karaoke / cover / slowed / reverb / nightcore / sped up / concert / remaster / demo / session / 0.9x / 伴奏 / 纯音乐 / 铃声 / 抖音版 / 女声版 / 男声版 / 粤语版 / 钢琴版 / 指弹版 / 演唱会 / 现场版 / 现场 / 音乐节 / 原声带 / 变速 / 倍速 / 加速版 / 降速版 / 慢速 / 快速 / 混音 / 翻唱 / cover版 / 合唱版 / 3d / 环绕 / 母带 / 重制`。

先扣 8%，再用时长判生死（§7.5）。

### 7.3 括号尾巴但核心相同

```csharp
if (!verDiff && ts > 0.90)
{
    string plainCand = TextUtil.StripDecorations(TextUtil.StripBrackets(c.Name)).Trim();
    string plainOurs = TextUtil.StripDecorations(TextUtil.StripBrackets(title)).Trim();
    bool nameDiffers = !string.Equals(c.Name.Trim(), title.Trim(), StringComparison.OrdinalIgnoreCase);
    bool sameCore = string.Equals(plainCand, plainOurs, StringComparison.OrdinalIgnoreCase)
                    || TextUtil.Similar(plainCand, plainOurs) > 0.95;
    if (nameDiffers && sameCore) ts *= 0.90;
}
```

"稻香 (3D环绕版)" 去括号后正好等于「稻香」，这是「同一个核心、多一个后缀」的典型，再扣 10%。注意方向：**只有当候选比我们多东西时才扣**（第一版写反了，把所有变体都放进来了，注释里留着这段教训）。

### 7.4 艺人

`TextUtil.ArtistSimilar`（`:156`）：先把两边按 `& , 、 / feat. ft. x` 拆开，取所有组合里最高的相似度。这样 `SABAI / Ridgely` 与 `SABAI` 能拿到 1.0，而 `周杰伦` 与 `周杰伦 / 费玉清` 也不会掉到 0。

### 7.5 时长：分档 + 一票否决

```csharp
bool bothKnown = duration > 20 && c.Dur > 20;
double gap = Math.Abs(duration - c.Dur);
if (gap <= 0.3) dsim = 1.0;
else if (gap < 0.7) dsim = 0.9;
else if (gap < 1.5) dsim = 0.75;
else if (gap < 3.5) dsim = 0.45;
else dsim = 0.0;
```

一票否决与封顶：

```csharp
if (bothKnown && dsim == 0.0 && !(ts >= 0.98 && asim >= 0.85)) c.Score = 0;   // 差 >3.5 s
if (verDiff)
{
    if (bothKnown && gap > 1.5) c.Score = 0;                                    // 版本不同且差 >1.5 s
    else if (!bothKnown && c.Score > 0.78) c.Score = 0.78;                       // 版本不同且不知时长，封顶
}
```

### 7.6 权重

```csharp
double wsum = 2.0 + (bothKnown ? 1.0 : 0.0);
double raw = ts + asim + (bothKnown ? dsim : 0.0);
c.Score = raw / wsum;
```

标题权重 2、艺人 1、时长 1 —— 归一化后标题占一半，「艺人和时长」分另一半。只有一边知道时长时，分母退化成 3，时长不参与（这比给它一个假的 0 分公平）。

### 7.7 直接判 0 的几类

```csharp
if (FragmentRx.IsMatch(c.Name) || FragmentRx.IsMatch(c.Artist)) { c.Score = 0; return 0; }   // 片段/试听/TV size
if (c.Dur > 0 && c.Dur < 60) { Log("  skip preview ..."); c.Score = 0; return 0; }            // 30 秒预览、铃声
```

`FragmentRx`（`:1356`）：`片段|试听|铃声|tv\s*size|short\s*ver|snippet|preview|edit\s*version`。注意和 `VersionTagRx` 不同：片段是「只有一部分」，版本是「另一个录音」。

---

## 8. 接受门槛与兜底

`src/Lyrics.cs:1019`

```csharp
bool accept = c.Score >= 0.80 && c.TitleSim >= 0.72;
```

两个条件必须同时满足：

- **总分 ≥ 0.80**：把「标题很像但艺人对不上」挡在外面（标题 1.0、艺人 0.0、时长未知 → 0.5）。
- **标题 ≥ 0.72**：把「艺人对、标题完全不同」也挡在外面（防止同艺人别的歌）。

每个源最多试 **4** 个候选（`if (tried >= 4) break;`），因为后面的候选分数只会更低，多试只是多花时间。

### 8.1 exact-title 兜底

翻唱、冷门上传常常「歌名一模一样，艺人完全不同」。为了不让这类歌整首没词，代码会记下**标题 ≥ 0.98** 的候选，全部挂掉时用它：

```csharp
if (fallback != null)
{
    var fb = FetchLyric(fallback);
    fb = Sanitize(fb, title, artist, duration);
    if (fb.Lines.Count >= 3)
    {
        Log("  fallback exact-title " + fallback.Name + " - " + fallback.Artist + " (no artist match)");
        res.Doc = fb;
        res.Score = fallback.Score - 0.15;   // 降 0.15，低于正常命中
        return res;
    }
}
```

这是**唯一**可能把「别人的歌词」放到屏幕上的路径，所以：分数压低、日志单独一行、只在标题几乎完全相同时触发。

---

## 9. 取词

`src/Lyrics.cs:1226` `FetchLyric(Cand c)`：

- **QQ**：`fcg_query_lyric_new.fcg?songmid=…&format=json&nobase64=1`，返回 JSON 里取 `lyric`；同时用 `songmid` 去 AMLL 的 `qq-lyrics/<songmid>.ttml` 取一份 TTML，两者交给 `Better()` 按 `DocScore` 比较（TTML 只是候选，不是硬优先）。
- **网易云**：`/api/song/lyric?id=…&lv=1&tv=-1`；响应里 `"pureMusic":true` 直接返回纯音乐文档；同时试 `ncm-lyrics/<id>.ttml`。
- **酷狗**：两跳 —— `krcs.kugou.com/search` 拿 `id`+`accesskey`，再 `lyrics.kugou.com/download?fmt=lrc&charset=utf8` 拿 base64，UTF-8 解出来再 `Parse`。
- **lrclib**：`TryLrclib`（`:1326`）按 `track_name` + `artist_name` +（时长已知时）`duration` 查，先 `syncedLyrics` 后 `plainLyrics`。

取到之后统一进 `Sanitize`，再要求 `Lines.Count >= 3` 才算命中；1–2 行的结果只可能是「纯音乐」或「通知」，走三态判定。

---

## 10. Sanitize：把「占位」和「通知」变成三态

`src/Lyrics.cs:713`

逐行处理：

```csharp
foreach (var l in doc.Lines)
{
    string t = l.Text.Trim();
    if (t.Length == 0) continue;
    if (PlaceholderRx.IsMatch(t)) { instr = true; continue; }                       // 纯音乐声明
    if (t.Contains("QQ音乐") || t.Contains("网易云音乐") || t.Contains("酷狗")) continue;  // 来源水印
    if (l.Time <= 1.5 && t.IndexOf(" - ", StringComparison.Ordinal) > 0)
        if (含歌名或艺人) continue;                                                  // 首行「歌名 - 艺人」
    keep.Add(l);
}
```

`PlaceholderRx`（`:270`）：

```
纯音乐|纯音|没有填词|没有歌词|暂无歌词|无歌词|歌词未|敬请欣赏|请欣赏|此歌曲|该歌曲|
instrumental|no\s*lyri|lyric.{0,8}not|not available
```

整篇只有 1–2 行时，再用更宽的 `NoticeRx`（`:275`）判一次：

```csharp
if (keep.Count > 0 && keep.Count <= 2)
{
    string joined = keep[0].Text.Trim() + (keep.Count > 1 ? " " + keep[1].Text.Trim() : "");
    if (joined.Length <= 80 && NoticeRx.IsMatch(joined))
    {
        Log("  notice-only doc -> instrumental: " + joined);
        keep.Clear(); instr = true;
    }
}
```

`NoticeRx`：`暂无|未有|未提供|还没有|暂时没有|karaoke|off[\s\-]?vocal|纯音乐|instrumental|no\s*lyri` —— 比 `PlaceholderRx` 宽，因为它只在「整篇就一两行」时用，误杀成本低。

最后的判定：

```csharp
doc.Lines = keep;
doc.Instrumental = instr && keep.Count < 8;
```

「声明了纯音乐但还有 8 行以上正文」= 歌词里提到了「纯音乐」这个词（比如歌名就叫《纯音乐》），不按纯音乐处理。

还有一条容易忽略的：

```csharp
// 全篇同一时间戳（≥3 行）判无效
```

有些源给的「同步歌词」所有行时间都是 0，播起来是同一句永远不动 —— 空着比卡住诚实。

### 10.1 三种状态的文案

匹配失败但确实有纯音乐结论 → 「纯音乐」；什么都没查到 → 「暂无歌词」。文案由卡片统一渲染（`CardWindow` 的常量），四个源的空结果都归一到这里，用户看到的永远是一句话，而不是四种不同的「空」。

---

## 11. 片段过滤（网络源）

见 §2.4。这里补一句为什么不用「最后一行的停留时间」：`.lrc` 的最后一行常常没有下一行做差，`Time` 只是它开始的时间，用它算「唱到多久」会系统性偏短，所以只和总时长比。

---

## 12. 换一个歌词源 & 偏移

### 12.1 换源

`src/Lyrics.cs:349` `public static string SkipSource;` —— 菜单项写一个源名，下一次 `Get` 读到就跳过它：

```csharp
public LyricDoc Get(...)
{
    string skipSrc = SkipSource;
    SkipSource = null;                       // 一次性
    bool skipLocal = (skipSrc == "local");
```

规则：

- 跳过的源不参与本轮，其他源照常并行。
- 结果**不写缓存**（否则跳过网络源拿到的那份会永久顶掉你原来的缓存）。
- 点名 `local` 时连本地文件也跳过。

### 12.2 偏移

`src/CardWindow.cs:3262`

```csharp
double t = _pos + _cfg.LyricOffset;
```

`LyricOffset` 由菜单调整（`CardWindow.cs:2049`）：

```csharp
_cfg.LyricOffset = Config.Clamp(_cfg.LyricOffset + delta, -10.0, 10.0);
```

范围 ±10 秒，步进 0.1 s（菜单四个按钮：提前 0.5 / 提前 0.1 / 延后 0.1 / 延后 0.5）。

偏移有两层，最终值**叠加**：

- **总体偏移**（`LyricOffset`）：对所有歌、所有播放器生效，歌词页【总体时间轴微调】那四个按钮改的是它；
- **单曲偏移**（`SongOffset.<hash>`，键含 AUMID）：只对当前这首、当前这个播放器生效，阈值 ±10 s，【单曲歌词偏移单独调节】打开后卡片右键菜单与那四个按钮改的是它，并把歌名一起记在 `SongName.<hash>` 里方便在「查看已有…」里改/删；关掉开关只是暂时不生效，已存的值不删。

最终偏移 = 总体 + 单曲（例：总体 1.0、单曲 -0.5 → 这首用 0.5）。

---

## 13. 已知局限（都是取舍，不是 bug）

### 13.1 酷狗跳过所有中日韩标题

`src/Lyrics.cs:1076`

```csharp
if (HasCjk(title) || HasCjk(artist)) { Log("  kugou skip cjk t=" + title); return outp; }
```

酷狗的搜索响应编码混乱，同一批结果里中文字段可能是 UTF-8 也可能是 GB18030，且逐条不同。与其显示「铏氭嫙」这样的乱码标题（分数接近 0，还会污染日志），不如只让酷狗处理拉丁/数字查询。

**代价**：中文歌少了一个源。**收益**：中文歌的匹配质量不下降（另外三个源够用）。

### 13.2 同名不同版本

`(Live)`、`(DJ版)`、`(0.8x)`、`(伴奏)`、`(翻唱)` 与录音室版是两首歌。当前策略：版本标签不同扣 8%，再靠时长拉开（差 >1.5 s 直接判 0）。**时长未知时只能封顶 0.78**，此时如果标题与艺人都在 0.9 以上，仍可能收下 —— 这是「宁可显示近似版本，也不空着」的取舍。

### 13.3 30 秒预览

`Dur < 60` 直接判 0。但有些源的 `Dur` 字段就是错的（报 0），这时走「未知时长」分支，靠片段过滤兜底（歌词唱不到 90 s 就丢）。

### 13.4 标题里的 `feat.`

`Clean` 不会删 `feat.`，靠 `Similar` 的 LCS 部分抵消。`ArtistSimilar` 会把 `feat.` 当分隔符拆开，所以「A feat. B」与「A」能匹上。

### 13.5 纯音乐与「没有歌词」

两者在界面上是两句话，但来源同一层：`PlaceholderRx` 命中即 `instr`。真正无法区分的是「用户想要歌词但源里只有纯音乐声明」——那种情况显示「纯音乐」而不是「暂无歌词」，因为源确实给了结论。

### 13.6 歌词偏移的两层

见 §12.2：总体偏移全局，单曲偏移按「播放器 + 歌名 + 艺人」的哈希记一张表（`SongOffset.<hash>`），两者叠加。
关掉【单曲歌词偏移单独调节】后只按总体偏移走，已存条目保留。

### 13.7 本地目录只认歌名

见 §4.2。同名歌会撞，但用户自己的文件优先于一切猜测。

---

## 14. 日志速查

排查「这首歌为什么没歌词」时，`data\amc.log` 里看这几行（按出现顺序）：

| 日志行 | 含义 |
| --- | --- |
| `take local … (authoritative, cache bypassed)` | 本地文件命中，后面都不看了 |
| `cache stale <key> score=… -> searching again` | 旧缓存分数不够，重查 |
| `get[<key>] t=… | a=… | d=… => NULL` | 这次没拿到（`=>` 后面是结果） |
| `<src> top 0.87 歌名 - 艺人 [12]` | 该源最高分候选 |
| `<src> no candidate` | 该源没有过 0.5 的候选 |
| `skip <src> … ts=… as=… dd=… ver=` | 候选没过门槛（`ts` 标题、`as` 艺人、`dd` 时长） |
| `skip preview <src> … dur=…` | 候选是 <60 s 的预览/铃声 |
| `skip fragment name …` | 候选名字自称片段 |
| `fallback exact-title … (no artist match)` | 走了兜底（可能不是同一个艺人） |
| `drop fragment lyric …` | 歌词只覆盖一半，丢了 |
| `notice-only doc -> instrumental: …` | 整篇是「暂无歌词」通知，转纯音乐 |
| `http retry after WebException <url>` / `http fail WebException <url>` | 网络抖动（会重试一次） |
| `no negative cache (network failure) <key>` | 网络失败，不写 6 小时负缓存 |
| `kugou skip cjk t=…` | 中文标题跳过酷狗 |

---

## 15. 代码索引

| 位置 | 内容 |
| --- | --- |
| `src/Lyrics.cs:41` | `TextUtil`：`StripBrackets` / `Clean` / `SearchTitle` / `Similar`（Levenshtein+LCS）/ `StripDecorations` / `ArtistSimilar` |
| `src/Lyrics.cs:270` | `PlaceholderRx`（逐行占位判定） |
| `src/Lyrics.cs:275` | `NoticeRx`（整篇 1–2 行时的宽判定） |
| `src/Lyrics.cs:336` | `KeyFor`（缓存键） |
| `src/Lyrics.cs:349` | `SkipSource`（换源，一次性） |
| `src/Lyrics.cs:432` | `Get`（总决策：本地 → 缓存 → 负缓存 → Pick → 片段过滤 → 写缓存） |
| `src/Lyrics.cs:713` | `Sanitize`（占位/水印/通知/单时间戳） |
| `src/Lyrics.cs:803` | `SourceTimeoutMs = 6000`、`GraceMs = 700` |
| `src/Lyrics.cs:819` | `PreferredSources`（CJK 顺序） |
| `src/Lyrics.cs:826` | `LocalDir`（`data\lrc`） |
| `src/Lyrics.cs:839` | `ReadTextSmart`（BOM → 严格 UTF-8 → GBK） |
| `src/Lyrics.cs:855` | `TryLocal`（文件名匹配，门槛 0.80） |
| `src/Lyrics.cs:897` | `Pick`（并行、BestOf、宽限） |
| `src/Lyrics.cs:993` | `TrySource`（lrclib 直查 / 候选循环 / 门槛 0.80+0.72 / fallback） |
| `src/Lyrics.cs:1070` | `SearchRaw`（四源搜索接口，酷狗双编码） |
| `src/Lyrics.cs:1198` | `Search`（两轮查询 + 0.85 重搜） |
| `src/Lyrics.cs:1226` | `FetchLyric`（四源取词 + TTML 竞争） |
| `src/Lyrics.cs:1326` | `TryLrclib` |
| `src/Lyrics.cs:1356` | `FragmentRx` |
| `src/Lyrics.cs:1361` | `VersionTagRx` / `VersionTags` |
| `src/Lyrics.cs:1382` | `Score`（标题/艺人/时长加权 + 一票否决） |
| `src/CardWindow.cs:3262` | `double t = _pos + _cfg.LyricOffset;`（偏移生效处） |

补充阅读：`docs/non-cdp-playback.md` 讲的是「这首歌播到哪里」（播放位置与时长），与本文互补 —— 歌词匹配解决「唱的是哪一句」，那份文档解决「现在是第几秒」。
