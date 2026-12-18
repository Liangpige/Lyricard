# 附加歌词行设计草案（issue #3）

对应 issue：<https://github.com/Liangpige/Lyricard/issues/3>

目标：多行歌词开启后，在「在唱行」下方增加可配置的附加行，类型为「当前句翻译 / 下一句歌词 / 当前句音译」，并允许调整三者的优先级。外语歌有翻译时显示翻译；中文歌没有翻译时按优先级回退到下一句歌词。

本草案只讨论设计与改动边界，不是已实现功能。

## 1. 范围与原则

- **只作用于多行歌词**。单行模式（`LyricMulti=False`）行为完全不变。
- **不改变现有行数语义**：`LyricRows` 仍是总显示行数（1..5），`LyricActiveRow` 仍是在唱行的位置。附加行只填充在唱行**下方**的行槽；上方行继续显示上一句原文。
- **默认关闭**。`LyricExtra=False` 时输出与现在逐像素一致；旧配置升级后默认不变。
- **只影响歌词模块**，不改歌名/艺人；现有文字渐变、自适应颜色、非在唱颜色/透明度、字号倍率、歌词矢量轮廓、换歌动效继续生效。
- 翻译、音译是**当前句的附属数据**，不额外算作演唱行；不参与歌词匹配打分、时长/密集度检查、上下句切换与逐字高亮。
- 不引入第三方库，保持 C# 5、无 XAML、单文件绿色输出。
- 参考成熟项目的结论：翻译/音译以语言为键挂在原句上；显示用开关和槽位控制。issue 里的「下一句歌词做回退」由显示层槽位实现，不混进解析层的原句列表。

## 2. 数据模型

修改 `src/Lyrics.Model.cs`：

```csharp
public enum LyricExtraKind
{
    Translation,
    Romanization
}

public class LyricExtra
{
    public LyricExtraKind Kind;
    /// <summary>BCP-47 语言标签（zh-Hans / zh-Hant / en / ja-Latn），来源没提供时为空字符串。</summary>
    public string Lang = "";
    public string Text = "";
}

public class LyricLine
{
    public double Time;
    public string Text = "";
    public List<LyricWord> Words;
    /// <summary>当前句的翻译/音译，按来源顺序保存；空或 null 表示没有。</summary>
    public List<LyricExtra> Extras;
}
```

补充：

- 用 `List<LyricExtra>` 而不是单一 `Translation` 字段：同一个时间戳可能存在多行翻译或多种语言（Salt/SPL 与 TTML 都允许），按 `Kind + Lang` 查询即可。
- 不把翻译/音译放进 `Words`：`Words` 只描述原文的逐词时间轴。首版不实现翻译的逐字高亮。
- `LyricDoc` 增加 `public bool ExtraChecked;`：标记这份文档是否已经尝试过获取翻译/音译（用于缓存格式升级，见 3.4）。

新增纯逻辑辅助（建议放在新文件 `src/LyricExtra.cs`，避免继续膨胀 `CardWindow.Lyric.cs`）：

- `GetExtras(line, kind, language)`：按语言偏好取文本。
  - 配置了语言（如 `zh-Hans`）：先匹配完全相同标签，再匹配语言前缀（`zh` 匹配 `zh-Hans/zh-Hant`），最后接受无标签的条目。
  - 自动/未配置：`zh-Hans` → `zh-Hant` → `zh` → 无标签 → 来源顺序中的第一条。
  - 同一语言有多条时保留全部（首版显示时按来源顺序逐行显示）。
- `HasExtra(line, kind)`、`CountExtras` 等简单查询。

## 3. 解析与数据来源

### 3.1 LRC（含本地文件与缓存）

当前 `src/Lyrics.Lrc.cs` 的 `Parse(string, string, string, string)`（约 98 行起）会主动丢弃附属行：

- 142–145 行整条丢弃 `[>zh]` / `[<...]` 扩展标签行；
- 194–264 行双语配对只保留主语言一行；
- 265–279 行同时间戳重复行只保留第一行。

改为两阶段：

1. **原始行阶段**：解析出 `Time / Body / RawIndex / 显式标签`，不再在扫描时就丢掉翻译/音译。
   - 支持扩展 LRC 的 `[mm:ss.xx][>zh]译文`（翻译）与 `[mm:ss.xx][<ja-Latn]音译`（音译）。空标签也接受：`[>]` / `[<]`，表示语言未知。
   - 支持紧跟在一句带时间戳原文后的无时间戳行（Salt/SPL 风格）：如果上一行是演唱原文且该行不是制作者信息/版权/空行，挂为上一行的翻译（可带标签）；连续多行也接受。**整首都没有时间戳的纯文本文件仍然拒绝**，不改变 2026-11-28 的决定。
   - 元数据、作词作曲等署名行继续过滤，不进入附加行。
2. **分组阶段**：
   - 同时间戳（相差 ≤ `DupWindow=0.05s`）的一组：按文件顺序第一行为原文，其后每行为附属行；文本与原文相同则丢弃（防止重复唱段/重复打印）。
   - 非重复时间戳但接近的另一种文字（现有的 `bilingual` 检测、`PairWindow=5.0`）：沿用当前主语言判定选出原文，把败下来的行存为该原文的 `LyricExtra`（而不是 `lrc skip secondary` 丢弃）。
   - 附属行类型：
     - 显式 `[>]` = Translation，`[<]` = Romanization；
     - 无显式标签时，原文是假名/谚文且附属行是纯拉丁文字 → 猜 Romanization；
     - 其余按 Translation。
     - 不确定的情况保留为 Translation 且日志记录，避免影响原句列表。
   - 保持 `Pairs >= 4`、`Pairs*10 >= (n-1)*7` 这类保守阈值，防止真正的多语种原唱（日英混唱、韩英混唱）被误当翻译。
   - 日志从 `lrc parse kept=… same-stamp=… tags=…` 增加 `extras=`，方便现场判断文件格式。

`Sanitize`（约 354 行起）要对附加行也做过滤：空文本、占位文案、署名/制作信息、纯标点丢弃；主歌词的片段过滤、整体 notice 判定、首尾时间戳判定只看 `Lines`，不看 `Extras`。

### 3.2 TTML

`src/TtmlSource.cs` 当前 `Parse` 只遍历 `<p>` 拼主行，`AppendTimed` / `AppendText` 会跳过所有 `role` 以 `x-` 开头的元素（313–338 行注释已明确说明它们是翻译/音译，只是没保存）。

改动：

1. 解析 `<p>` 时单独收集子元素：
   - `ttm:role="x-translation"` → Translation；
   - `ttm:role="x-roman"` → Romanization；
   - 读取 `xml:lang` 作为 `Lang`；没有语言标签存空串。
   - `x-bg`（背景人声）保持忽略，不并入翻译。
2. 支持 Apple Music 风格头部：
   - `<p>` 上记录 `itunes:key="L1"`；
   - `<head>`/`iTunesMetadata` 下 `<translations>` / `<transliterations>` 读取 `xml:lang`；
   - `<text for="L1">…</text>` 按 key 挂到对应行；
   - `<text type="replacement">` 是替换文本，不作为翻译显示；首版只收 subtitle/transliteration。
3. TIMED span 翻译文本按原顺序拼接，保留词间空格；不把翻译混入 `Words`。
4. 日志 `ttml … lines=N wordlines=M` 增加 `extras=E`。

### 3.3 网络源

现有 `src/Lyrics.Sources.cs` `FetchLyric`：

- **网易云**：URL 为 `.../api/song/lyric?id=…&lv=1&tv=-1`，当前只读 `lrc.lyric`。改为同时请求翻译/音译字段并读取响应里的 `tlyric`、`romalrc`（参数如 `tv=1`、`rv=1` 需先用真实请求确认接口字段，不能猜）。按时间戳把翻译/音译行合并到对应的 `lrc` 原句；找不到原句的附属行忽略并记日志。
- **QQ**：当前响应只读 `lyric`。补读响应中的翻译/音译字段（如 `trans`、`roma`，同样先用实际响应确认字段名和是否 base64），按时间戳合并。
- **酷狗 / lrclib**：现有接口没有已验证的翻译/音译字段，首版不伪造、不额外抓取；没有就是没有。
- **TTML 与 LRC 的合并**：网易云/QQ 同时拿 TTML 与 LRC，`Better` 现在整份二选一。首版保留 `DocScore` 选主文档，再调用 `MergeExtras(primary, other)`：
  - 只在时间差 ≤ 0.05s（必要时放宽到 0.25s）且去掉空白后的主文本一致/高度相似时合并；
  - 只补缺少的 `Kind + Lang`，不覆盖主文档已有条目；
  - 日志 `merge extras copied=N`。
  - 文档质量分数不变，避免翻译存在与否影响歌词匹配选择。

### 3.4 缓存与导出

缓存 `data\lyrics\<key>.lrc` 由 `FormatLrc` 写出，当前只有 `[mm:ss.xx]原文`。改为：

```text
#src=netease
#matched=…
#score=…
#extra=1
[00:12.34]原文行
[00:12.34][>zh-Hans]翻译行
[00:12.34][<ja-Latn]音译行
```

- 原文行后紧跟附属行，时间戳相同；标签遵循 3.1 的 `[>lang]` / `[<lang]`。
- 旧缓存没有 `#extra=1`：开启附加行功能且读取到旧缓存时，对网络来源允许重新检索一次；新写入（即使没找到翻译）也写 `#extra=1`，避免反复重搜。未开启附加行时旧缓存行为不变（不强制重搜）。
- 本地 `data\lrc\` 文件本来就是权威源，直接按新解析器解析，不因缓存标记重搜。
- `ExportToLocal`（`Lyrics.Lrc.cs` 约 24 行）只剥内部头，扩展行会原样保留，所以导出/分享的 `.lrc` 仍带翻译/音译，回读也能还原。`FormatLrc` / `Parse` 需要配对测试。
- TTML 缓存存的是原始 XML（`data\ttml`），已包含附属 span，无需改缓存格式；只是新版本重新解析时才读得出。

## 4. 显示规则

### 4.1 槽位定义

设当前在唱行索引为 `idx`：

- 上方行（第 1 行到 `LyricActiveRow-1` 行）：沿用现状，显示 `idx-1, idx-2…` 的原文。
- 在唱行：原文（`_lyric` 的主行或 `LyricActiveRow`；开启长歌词滚动时仍由 `_lyricActive` 覆盖显示）。
- 下方行（`LyricActiveRow+1` 到 `LyricRows` 行）：共 `S = LyricRows - LyricActiveRow` 个槽位，由附加行配置填充。

开启 `LyricExtra` 后，配置是一个有序类型列表 `LyricExtraOrder`，默认：

```text
translation, next, romanization
```

它同时表达「每行类型」和「优先级」：

- 第 k 个下方槽位（从 0 计数）首先尝试列表第 k 项；若该项没有内容/已被使用，再按列表顺序尝试其余项。
- 没有对应项（k 超出列表长度）时默认用 `next`。
- `translation` / `romanization` 对当前句最多各出现一次；已显示后后续槽位跳过。
- `next` 每次使用都会消耗下一句原文（从 `idx+1` 开始依次向后），不会重复同一行。
- 所有候选都没有时该槽位留空，不移动在唱行的位置（保持与现有空行占位逻辑一致）。
- 用户只能禁用/启用/调整这三种类型；至少保留一种，解析到空列表时回退默认列表。

示例（`LyricExtra=True`）：

| 配置 | 歌曲情况 | 下方槽位结果（有空行时按槽位留空） |
|---|---|---|
| rows=3, activeRow=2（1 个下方槽） | 外语歌有翻译 | 槽 0 = 翻译 |
| rows=3, activeRow=2（1 个下方槽） | 中文歌无翻译，有下一句 | 槽 0 = 下一句 |
| rows=4, activeRow=2（2 个下方槽） | 外语歌有翻译 + 下一句 + 音译 | 槽 0 = 翻译；槽 1 = 下一句 |
| rows=4, activeRow=2，顺序 `translation,romanization,next` | 外语歌有翻译 + 音译 | 槽 0 = 翻译；槽 1 = 音译 |
| rows=4, activeRow=2，顺序 `translation,next,romanization` | 中文歌无翻译 | 槽 0 = 下一句(idx+1)；槽 1 = 下一句(idx+2) |
| rows=3, activeRow=3（0 个下方槽） | 任意 | 没有附加行（提示用户把在唱行上移或增加行数） |

关闭 `LyricExtra` 时下方槽位恢复现状：依次显示下一句原文。

### 4.2 渲染

- 新增纯逻辑类 `LyricRowPlan`（可放在 `src/LyricRows.cs` 旁边的新文件）：
  - 输入：`LyricDoc doc`、`int idx`、`int rows`、`int activeRow`、`bool extra`、`string order`、`string lang`、长度上限回调/参数；
  - 输出：每行 `{ Text, Kind, SourceKind, LineIndex, IsActive }`；
  - 无 WPF 依赖，smoke 可直接反射测。
- `CardWindow.Lyric.cs` 的 `SetLyricContent`（178–278 行）改为用 `LyricRowPlan` 生成行：
  - 上方和下方非在唱行用现有 `Run`（非在唱字号/颜色/透明度）：
    - 原文行、翻译行、音译行先都按非在唱样式；首版不为翻译新增独立样式键。
    - 每个 run 仍按 `CapChars(ModuleKind.Lyrics)` 截断；空槽显示空 Run。
  - 在唱行保持现有 `Run` 逻辑及 `_lyricActive` 覆盖层（`LyricScroll` 打开时滚动）。
  - 行高继续由 `LyricWindow.RowHeight(baseSize, LyricLineGap, LyricActiveScale)` 统一决定，模块高度仍由 `LyricRows` 决定（`CardWindow.Model.cs:142`、`LayoutEngine.cs:402`），所以附加行不会改变画板尺寸。
  - `LyricTextBlock` 的 `LyricOutline`、渐变前景、自适应颜色不需要新代码，沿用 `Inlines` 路径即可。
  - `_lyricRendered`（给 API/Stream 的文字）包含最终行文本；`_doc.Lines` 的索引和在唱行判定不变。
- `HopLyric`、换歌动效、歌词淡出不动；行切换时附加行与原文同帧更新。

## 5. 配置与界面

### 5.1 新配置键

全部加入 `Config` 的既有五处（否则启动自检 `Config.SelfCheck()` 会报「写了没人读」）：

```text
LyricExtra=False
LyricExtraOrder=translation,next,romanization
```

可选预留键（首版可只写默认、不暴露 UI，后续加语言选择直接可用）：

```text
LyricExtraLang=
```

- `src/Config.cs`: 字段声明（紧跟现有 274 行附近的 `LyricMulti` 等歌词键）。
- `src/Config.Defaults.cs`: `ResetLookDefaults()` 里 `LyricExtra=false`、`LyricExtraOrder="translation,next,romanization"`、`LyricExtraLang=""`。
- `src/Config.Keys.cs`: `ApplyKey` 显式 case，校验 `LyricExtraOrder` 只允许 `translation,next,romanization` 三种 token（去重、至少一项，否则回退默认）。
- `src/Config.Persistence.cs`: `Dump()` 写出新键。
- `src/Config.Presets.cs`: `LookPairs()` 加入 `LyricExtra`、`LyricExtraOrder`、`LyricExtraLang`，进入外观预设。按现有规则，旧预设没写这些键时应用预设会把它们当作「关」，这是预设覆盖全部外观键的既定行为。
- `src/Config.Reactors.cs` 若现有歌词键有范围/合法性修正，这里一并补充。

### 5.2 界面（【外观 → 歌词】）

在 `src/LookPages.Lyric.cs` 的【多行歌词】卡片里、`multiRows` 折叠组内增加（`LyricMulti=False` 时随现有逻辑折叠隐藏）：

1. 开关行：`启用附加歌词行`（`Toggle(_cfg.LyricExtra, …)`），提示说明只影响多行歌词、只作用于在唱行下方。
2. 开启后显示「附加行类型与优先级」三行列表，每行有启用复选框和上移/下移按钮（或用现有控件的紧凑行）：
   - `当前句翻译`
   - `下一句歌词`
   - `当前句音译`
   - 顺序即「在唱行下方第 1 行、第 2 行…的首选类型」，同时是缺内容时的回退顺序；默认顺序如上。
3. 一行说明文字（中英都要写），告诉用户：
   - 例：`当前句翻译 > 下一句歌词 > 当前句音译` 时，外语歌有翻译显示翻译，中文歌没有翻译自动显示下一句；
   - 行数仍由上面的「歌词显示行数」控制，在唱行位置仍由「在唱歌词显示在第几行」控制；
   - 没有下方行时（在唱行是最后一行）把在唱行上移或增加行数即可看到附加行。
4. `src/Strings.cs` 增加中英两套键（如 `page.look.lyricExtra`、`lbl.lyricExtra`、`lbl.lyricExtraOrder`、`lyricExtraTr`、`lyricExtraNext`、`lyricExtraRom`、`lyricExtra.hint`）。当前 `Strings.cs` 行数接近基线，新增文案要压缩现有长文案或合并说明，保持 `tools/check-size.sh` 通过。

不新增独立设置页，遵循现有归属：歌词类型设置归【歌词】页。

## 6. 改动文件清单（预计）

| 文件 | 改动 |
|---|---|
| `src/Lyrics.Model.cs` | `LyricExtra` / `LyricLine.Extras` / `LyricDoc.ExtraChecked` |
| 新 `src/LyricExtra.cs` | 语言选择、附加行查询、`LyricExtraOrder` 规范化 |
| 新 `src/LyricRowPlan.cs`（或并入 `LyricRows.cs`） | 生成上下方显示行（纯逻辑，无 WPF） |
| `src/Lyrics.Lrc.cs` | 两阶段解析；扩展标签/无时间戳翻译；双语配对存 extra；`Sanitize` 清理 extra；`FormatLrc` 写扩展行 |
| `src/TtmlSource.cs` | 收集 `x-translation` / `x-roman` 与 Apple 头部 translations/transliterations |
| `src/Lyrics.Sources.cs` | 网易云/QQ 请求与字段读取；`MergeExtras`；`Better` 保留合并 |
| `src/Lyrics.cs` | 缓存 `#extra=1` 判定与重搜策略 |
| `src/LyricCache.cs` | 必要时只加注释/常量，不改变 key 规则 |
| `src/CardWindow.Lyric.cs` | `SetLyricContent` 改用 `LyricRowPlan`，填充 Run/LineBreak |
| `src/CardWindow.Look.cs` / `Model.cs` / `LayoutEngine.cs` | 一般不需要改；确认行高和模块高度仍按 `LyricRows` |
| `src/Config.cs` / `Defaults.cs` / `Keys.cs` / `Persistence.cs` / `Presets.cs` / `Reactors.cs` | 新键五处 + 校验 |
| `src/LookPages.Lyric.cs` + `src/Strings.cs` | 设置界面和中英文案 |
| `build.sh` | 新 `.cs` 文件加入 csc 源文件清单 |
| `tools/smoke.cs` + `tools/check-size.sh` | 新回归用例；如新文件超预算按现有规则处理，不静默放宽 |

## 7. 边界情况

- 同时间戳翻译行与原文行：永远只保留一条演唱行，其余归属 extra；完全相同的文本丢弃。
- 假名/谚文原文 + 拉丁文字行猜音译；真正的日英混唱由现有 `bilingual` 阈值保护，不把下一句英文原唱吞成翻译。
- 翻译语言：无标签（网易云/QQ 的 `tlyric` 常见）在偏好语言找不到时作为兜底使用，不能因为缺 `xml:lang` 就不显示。
- 歌曲结尾：`next` 没有下一句时按优先级回退到音译/空白；不会把在唱行往上顶。
- 单行模式开启附加行配置但 `LyricMulti=False`：配置保存但视觉不变。
- 长歌词滚动（`LyricScroll=True`）+ 多行：在唱行由 `_lyricActive` 覆盖显示，下方附加行仍画在主 `_lyric` 中对应行槽；`LyricActive` 高度与字幕行位置算法不变。
- 主题取色/自适应明暗/文字渐变影响的是歌词整体前景，附加行自动跟随；非在唱颜色/透明度统一使用现有两项设置，首版不新增逐类型样式键。
- 本地文件热更新：修改 `data\lrc` 后现有 1 秒签名监听会重载并重新解析，翻译/音译随之更新。
- 隐私：不新增日志输出用户路径/歌词全文；只在调试日志记录数量、来源、类型。

## 8. 测试与验收

### 自动测试（`tools/smoke.cs`，无网络）

1. LRC：同时间戳原文 + `[>zh-Hans]` 翻译 + `[<ja-Latn]` 音译 → 1 条 `Lines`，2 条 `Extras`，Kind/Lang 正确。
2. LRC：无标签双语配对（日文原文 + 英文/中文行）→ 主语言行保留、另一行进 Extra，`lrc parse kept=1 extras=1`。
3. LRC：同文本重复行丢弃；无时间戳全文件仍拒绝；无时间戳翻译跟在时间戳原文后可挂载。
4. TTML：`x-translation` / `x-roman` 保留语言标签且不进主文本；`x-bg` 不成为 extra；Apple `itunes:key` 映射正确。
5. 缓存：`FormatLrc` → `Parse` 往返后原文数、extra 内容/语言完全一致；`#extra=1` 写读正确；旧缓存缺标记时可触发一次重搜。
6. 来源字段：用固定 JSON 样本测试网易云 `tlyric`/`romalrc`、QQ `trans`/`roma` 合并按时间戳对齐；真实接口字段名在实现前先抓一次实际响应确认。
7. 显示规划：覆盖 4.1 示例表；顺序切换、缺翻译回退下一句、缺音译、无下一句、activeRow 在首/末、`LyricExtra=False` 与当前输出完全一致。
8. Config：新键 `ApplyKey`/`Dump`/`LookPairs` 通过 `Config.SelfCheck`；非法 `LyricExtraOrder` 回退默认。

### 手工验收

- 用一首有翻译的外语歌本地 `.lrc`（含 `[>zh]` 和双语行）验证：多行、rows/active 调整、优先级调整、切换有/无翻译的歌曲。
- 打开 `LyricOutline=True`、渐变、自适应明暗、非在唱颜色/透明度、长歌词滚动、多行 active row 移动，确认附加行不跳位/不溢出。
- 100% 与 150% DPI、双屏混合 DPI、旧 `config.ini` 升级（默认关闭）、预设保存/套用/重置、歌词页导入和热更新。
- 日志确认 `extras=`、`merge extras copied=`、`ttml vs lrc` 等计数正常，无绝对路径。

## 9. 实施顺序（每步可编译可验收）

1. 数据模型 + `LyricExtra` 查询 + `LyricRowPlan` + smoke 测试（不改变现有显示）。
2. LRC 两阶段解析 + 缓存格式 + `Sanitize` + 测试；确认原有无翻译用例回归不变。
3. TTML 与网易云/QQ 来源抓取和合并（先抓真实响应确认字段）；缓存重搜。
4. 配置键五处 + `String` + `LookPages.Lyric.cs` 设置 UI + `CardWindow.Lyric.cs` 接入 `LyricRowPlan`；编译、smoke、check-size、手工截图。
5. 更新 `docs/known-limitations.md` / README 中若有的歌词来源说明；再按主人指令决定是否提交/发版/回帖 issue #3。

## 10. 需要在实现前确认的点

- 网易云 `tlyric`/`romalrc` 与 QQ `trans`/`roma` 的实际字段名、请求参数和是否需要额外鉴权：先让真实接口返回样本再写死。
- 翻译语言首版采用自动规则（`zh-Hans` 优先，无标签兜底）；是否需要在【歌词】页加「翻译语言」选择器可留到有反馈后再做。
- 是否要在单行模式下也显示当前句翻译，属于产品扩展；本草案按 issue #3 保持只作用于多行。
