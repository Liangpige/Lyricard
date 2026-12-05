# 界面渲染笔记（文字为什么糊、截图怎么量）

> 开发日志 · 2026-12-01。这份记的是「WPF 上看起来像玄学、其实是机制」的几件事，
> 以及验证它们的方法（都能复现，不靠肉眼）。

## 一、缩放会把文字拉糊：RenderTransform vs LayoutTransform

WPF 里给元素挂 `RenderTransform = ScaleTransform(0.96, 1)`，GPU 拿到的是**已经栅格化好的**
那张图，然后整体拉伸。文字在这个过程里会：

- `TextFormattingMode=Ideal` → 边缘出锯齿（笔画只有部分像素被覆盖）；
- `TextFormattingMode=Display` → 像素对齐了，但整块被插值放大 → **糊**。

两种都试过，都不行（卡片入场动画 0.965 那一帧的实拍对比在 `docs/` 同期的提交里）。

**正确做法**：换成 `LayoutTransform`。它参与排版，每帧重新栅格化，字形按真实尺寸渲染，
所以任何缩放比例下都是清晰的。代价是每帧要重新测量排版，只适合短时、少量元素。

卡片入场现在的写法（`src/CardWindow.cs` 的 `EnsureIntroTransforms()`）：

```csharp
_card.HorizontalAlignment = HorizontalAlignment.Right;   // 保住「右上角为原点」的观感
_card.VerticalAlignment   = VerticalAlignment.Top;
_card.LayoutTransform     = _inScale;                    // 缩放走排版
_card.RenderTransform     = _inShift;                    // 位移仍走渲染变换（位移不糊）
TextOptions.SetTextRenderingMode(_card, TextRenderingMode.Grayscale);
RenderOptions.SetBitmapScalingMode(_card, BitmapScalingMode.HighQuality);
```

调试钩子（只读环境变量，不影响正式运行）：

- `AMC_SCALE_TEST=0.965` —— 把入场冻结在指定缩放，方便截「最差那一帧」做 A/B；
- `AMC_TEXT_MODE=display` —— 切回像素对齐字，用来复现另一种糊法。

## 二、带文字的控件：按下反馈不要缩

导航 tab、「最小化/关闭」、`UiKit.Button` 这些**带文字**的控件，按下反馈原来是
`UiMotion.Scale(…, 0.96, 90)`。它们一样会被拉伸 —— 0.04 的缩放也够让字发虚。

现在一律改成**不透明度反馈**：

| 控件 | 按下 | 抬起 |
| --- | --- | --- |
| 导航 tab | `Opacity 0.72 / 90 ms` | `1.0 / 200 ms` |
| 窗口按钮（— □ ×） | `Opacity 0.68 / 90 ms` | `1.0 / 200 ms` |
| `UiKit.Button` | `Opacity 0.72 / 90 ms` | `1.0 / 200 ms` |

**只有没有文字的纯图形继续用 `Scale`**：`UiKit` 的圆点生长、开关旋钮回弹、封面外圈 hover。
它们拉伸不会被人眼读成「糊」。

### 怎么证明「没缩放」

别看感觉，量墨迹外框：按住控件与松开各截一帧，取标签区域的阈值图求 bbox。

```
按住：ink 181 px，bbox (10,5)-(37,18)
松开：ink 174 px，bbox (10,5)-(37,18)     ← 完全一致 = 没有缩放
```

缩放会让 bbox 按比例变小，这个判据比肉眼可靠得多。

## 三、背景明暗采样必须用设备像素

卡片的外圈采样（`src/Backdrop.cs`）用 `Graphics.CopyFromScreen`，它的输入是**设备像素**；
而 `SystemParameters.VirtualScreenWidth` 是 **DIP**。缩放 150% 时 DIP 宽只有屏宽的 2/3，
卡片落在右侧那 1/3 就裁出一个空矩形 → `Measure` 返回 −1 → 永远判「暗」，
用户看到的就是「亮暗感知不生效」（issue #2）。

现在裁剪用 `GetSystemMetrics(SM_XVIRTUALSCREEN / SM_YVIRTUALSCREEN / SM_CXVIRTUALSCREEN / SM_CYVIRTUALSCREEN)`，
取不到（无桌面会话）才退回调用方矩形。

顺带两个数：一次 `CopyFromScreen` 固定约 **5.5 ms**（跟矩形大小几乎无关），
所以**一次抓整个外框**再只统计「卡片矩形之外」的像素；10 Hz 采样约 5% 单核。

窗口现在给律动溢出留了 128 DIP 的透明边（`ShadowPad`），如果还按整个窗口矩形去采，
6 px 环会被推到卡片外 100 多 DIP，取到的就不是「卡片紧邻的背景」了。所以
`CardWindow.PollBackdrop()` 传的是**卡片内缩矩形**（`pad = _pad * _cfg.Scale`，
`p0=(pad,pad)`、`p1=(ActualWidth-pad,ActualHeight-pad)`），
`Backdrop.Measure` 照旧在它外面扩 6 px；与旧版相比只多了「溢出模块可能落进环里」这一项差异。

## 四、截图/自动化：哪种窗口能用哪种方法

| 窗口类型 | 方法 | 备注 |
| --- | --- | --- |
| 本项目自己的 WPF 窗口（主页面/卡片） | `PrintWindow(hwnd, hdc, 2)` | 被别的窗口遮挡也能抓到内容 |
| Skia/CEF 自绘（酷狗、网易云播放器） | 屏幕抓取（`ImageGrab`） | `PrintWindow` 返回**全黑**，别浪费时间 |
| 全屏游戏 / 独占全屏 | —— | 只能拿到游戏画面，别指望叠在上面 |

其它坑：

- 抓屏幕前先 `ShowWindow(SW_RESTORE)` + `SetForegroundWindow`，否则抓到的是挡在前面的别的窗口；
- 元素坐标按**物理像素**算（本机 125%：窗口 800×540 DIP → 截图 1000×675 px）；
- 左栏项中心实测 `y = 123, 173, …, 573`（步长 50 px），「标签在 y、开关在 y 下方 48 px」这种
  差一行的坑踩过不止一次 —— 点之前先截一张对位置，别照旧坐标点。

## Reactor matrix (v0.4.9+, opt-in)

`src/Reactor.cs` and `src/ReactorTargets.cs` replace the old single-purpose `BassReactor` with a
small modulation matrix. The 律动 page is a list of connections: `来源频段 → 模块 · 属性`, one
expandable row each. The engine runs every row's envelope and spring once per frame and composes
the results onto dedicated transform channels owned by `CardWindow`.

    # one row's scalar travel:
    offset = Base + (Invert ? -1 : 1) * Amount * x

    # free offsets are vectors: project by the row's angle, then sum every row
    rad    = Angle * pi / 180
    X     += offset * cos(rad)
    Y     += offset * sin(rad)

    # scalar properties (scale/opacity/rotation): first row's Base anchors,
    # add rows sum Amount*x, scale rows multiply by 1 + Amount*x
    value  = clamp(anchor * mul + add, Min, Max)   # no row -> target.Base

`Base` is the resting value (0 for offsets/rotation, 1 for scale/opacity), `Amount` is the
maximum travel, and `Invert` flips the row's direction. `Angle` only matters for free offsets:
0° is right, 90° down, 180° left, 270° up. The old 下限/上限 UI is gone; `Min`/`Max` survive
only as hidden safety rails (per axis for offsets).

The spring is the same one the old shake used:

    acc = (target - x) * K - v * C;   v += acc*dt;   x += v*dt;
    K = (2*pi*f)^2;                   C = 2*zeta*(2*pi*f);

Default 2.5 Hz at zeta 0.75 (one visible overshoot per beat). Each row owns its attack/release
envelope; `dt` is clamped to 1/30 s so a stalled frame cannot kick the explicit-Euler spring;
`x` is clamped to [-0.6, 1.4]. Everything integrates with `dt`, so 144 Hz behaves like 60 Hz.

Between the band analysis and the envelope follower every row runs four feel controls:

    smooth = smooth * Smoothing + band * (1 - Smoothing)   # 0 = raw, 0.95 = very lazy
    e      = smooth * Gain
    if (e < Threshold) e = 0                               # rest below the floor
    e      = pow(e, Curve)                                 # 0.5 lifts quiet hits, 2 = peaky

| control | range | default | note |
|---|---|---|---|
| 触发阈值 Threshold | 0–1 | 0 | kills room-tone jitter; a hard gate, so above it the value is unchanged |
| 灵敏度 Gain | 0.1–5 | 1 | evens out quiet and loud tracks |
| 响应曲线 Curve | 0.1–2 | 1 | 1 = linear, <1 boosts small hits, >1 only lets peaks through |
| 包络平滑 Smoothing | 0–0.95 | 0 | per-frame EMA on the band; high values trail the beat |

The three handfeel presets fill all eight values, so switching a preset is reproducible:

| preset | threshold | gain | curve | smoothing | attack | release | stiffness | zeta |
|---|---|---|---|---|---|---|---|---|
| Q弹 | 0.02 | 1.0 | 1.0 | 0.20 | 8 ms | 100 ms | ~310 (2.8 Hz) | 0.50 |
| 平滑 | 0.03 | 0.8 | 0.90 | 0.55 | 30 ms | 260 ms | ~128 (1.8 Hz) | 0.90 |
| 硬切 | 0.06 | 1.6 | 1.25 | 0.05 | 4 ms | 60 ms | ~632 (4.0 Hz) | 0.70 |

### Bands

Bands are now plain frequency ranges over the same 1024-point FFT (46.9 Hz/bin at 48 kHz), so a
custom range and a preset behave identically:

    perBin = sampleRate / FFTSize
    i0     = clamp(floor(startHz / perBin), 1, half - 1)
    i1     = clamp(ceil(endHz / perBin),   i0, half - 1)
    rms    = sqrt(sum(mag[i0..i1]^2) / (i1 - i0 + 1))
    level  = pow(clamp((20*log10(rms) + 50) / 40, 0, 1.1), 0.85)

`AudioSpectrum.BandRms` returns that linear RMS and caches one magnitude array per audio frame
(`BandRms` for the four preset rows plus any number of custom rows costs one FFT). A silent or
stale ring returns `ok=false`; the caller treats it as 0. The low preset is no longer a
time-domain filter — at 3 bins the FFT is coarse, but it is stable enough for a kick and keeps
every band on one code path.

- **全频段 20 Hz–16 kHz**, **低频 20–150**, **中频 150 Hz–2 kHz**, **高频 4–16 kHz**; custom
  rows store `StartFreq` / `EndFreq` and clamp to 20..16000 with end >= start + 5 Hz.
- The 20 Hz floor avoids DC/rumble; 16 kHz cap avoids the device rolloff near Nyquist.
- High energy is much quieter than bass in normal music — raise the row's Amount or use "scale".

### Targets

| id | base | safety clamp | default amount |
|---|---|---|---|
| card/offset | 0 | ±48 px per axis | 6 px |
| card/rotation | 0 | ±8° | 2° |
| cover/offset | 0 | ±48 px per axis | 6 px |
| cover/scale | 1 | 0.5–1.5 | 0.03 (3 %) |
| cover/rotation | 0 | ±15° | 3° |
| title/offset | 0 | ±48 px per axis | 4 px |
| title/opacity | 1 | 0.05–1 | 0.30 (invert on) |
| artist/offset | 0 | ±48 px per axis | 4 px |
| artist/opacity | 1 | 0.05–1 | 0.30 (invert on) |
| lyrics/offset | 0 | ±48 px per axis | 4 px |
| lyrics/opacity | 1 | 0.05–1 | 0.30 (invert on) |
| progress/offset | 0 | ±48 px per axis | 4 px |
| progress/scale | 1 | 0.5–1.5 | 0.05 (5 %) |
| progress/rotation | 0 | ±20° | 1.5° |
| progress/opacity | 1 | 0.05–1 | 0.30 (invert on) |
| controls/offset | 0 | ±48 px per axis | 4 px |
| controls/scale | 1 | 0.5–1.5 | 0.06 (6 %) |
| controls/rotation | 0 | ±20° | 2° |
| controls/opacity | 1 | 0.05–1 | 0.30 (invert on) |
| bars/offset | 0 | ±48 px per axis | 6 px |
| bars/scale | 1 | 0.5–1.5 | 0.06 (6 %) |
| bars/rotation | 0 | ±30° | 2.5° |
| bars/opacity | 1 | 0.05–1 | 0.30 (invert on) |

Free offsets are one option per module, with a per-row `Angle` slider; the two old X/Y targets
normalise to it. All seven rendered modules are covered: 卡片 / 封面 / 歌名 / 艺人 / 歌词 / 进度条 /
按钮 / 频谱 (`ModuleKind.Album` exists in the template but `CardWindow` does not build an album host,
so it is not a target). Text modules (title / artist / lyrics) and the button row are only offered
offset / opacity — never scale or rotate. Scaling a split glyph run
through `RenderTransform` softens it (the `LayoutTransform` note above), and rotating a text box
around its centre looks like a tilt, not a shake. The button row already scales via
`ApplyControlsScale()`'s `LayoutTransform`; a second RenderTransform scale would fight it.
Card rotation rotates the whole card including
its background (origin 0.5) so the row labelled "卡片" is not secretly moving only the text.
Every row also carries `OriginX`/`OriginY` (0–1, default 0.5/0.5). Before a module's scale/rotate
is written, `ReactorTargets.Apply` sets that host's `RenderTransformOrigin` from the row's values,
so cover swell expands around the centre instead of growing from the top edge. The editor exposes
a 3×3 dot grid (基准点) for scale/rotation rows; the chosen dot is white and saves immediately.

### Config and migration

Rows live in `config.ini` as flat keys, like the preset capsules:

    ReactorCount=2
    Reactor0.Source=custom
    Reactor0.StartFreq=80
    Reactor0.EndFreq=600
    Reactor0.Target=card/offset
    Reactor0.Mode=add
    Reactor0.Base=0
    Reactor0.Angle=90
    Reactor0.OriginX=0.5
    Reactor0.OriginY=0.5
    Reactor0.Amount=16
    Reactor0.Attack=0.02
    Reactor0.Release=0.15
    Reactor0.Freq=2
    Reactor0.Zeta=0.9
    Reactor0.Invert=False
    Reactor0.On=True

Look presets no longer carry the matrix: 律动 has its own capsules, stored as
`MotionPresetCount=N` and `MotionPresetN=名字|pairs` (the same flat pairs, joined by `;`).
`Config.ClampAll()` validates target/source/mode, clamps Base to the target's resting range,
Amount to 0..maximum, attack/release to 0.002–0.5 s, freq to 0.5–8 Hz, zeta to 0.1–2,
Threshold to 0..1, Gain to 0.1..5, Curve to 0.1..2, Smoothing to 0..0.95. Sources are
`full | low | mid | high | custom`; preset rows force their canonical range on load, custom rows
keep 20..16000 with at least 5 Hz between the edges.

A config with no `Reactor*` key is migrated once in `Config.Load`: the legacy
`BassReact/BassGain/BassAttack/BassRelease/BassFreq/BassZeta/BassOffset/BassScale` become two rows —
`card/offset` (Angle 90) with `Amount = BassOffset * BassGain`, and `cover/scale` with
`Amount = BassScale * BassGain` — sharing the old envelope/spring values and `On = BassReact`,
with `Base` taken from each target. Legacy negative amounts are converted to `Invert` + absolute
`Amount`; legacy `Min`/`Max` keys are ignored. Rows still saved as `card/offsetX` / `*/offsetY`
are rewritten to `*/offset` with Angle 0 / 90 (an explicit `Angle` key wins because it follows
`Target` in the save order).
The migrated rows are written back immediately, so the next launch starts from `Reactor*`. The old
`Bass*` keys are left in the file for rollback; the old four-pill preset strip is gone.

### UI behaviour

- Header shows `低频 → 卡片`, property + amount + angle/mode; click the title to expand.
- Three folds per row: 触发规则 (band/module/property/mode), 物理手感 (Q弹/平滑/硬切 + attack,
  release, stiffness, zeta), 幅度范围 (Base, Amount, Invert + meter).
- 频段预设 is a five-pill group (全频段 / 低频 / 中频 / 高频 / 自定义). Choosing 自定义 reveals
  log-scaled 起始频率 / 结束频率 sliders (20 Hz–16 kHz) and a 264x46 static log grid with the
  selected range painted as a translucent blue band; dragging one edge past the other carries the
  far edge so the band keeps its width instead of collapsing to 5 Hz.
- 新增律动器 creates a `cover/offset` row (max 12); `×` deletes; the header switch toggles `On`.
- 作用模块 (card/cover/lyrics/progress) and 属性 filter each other; changing either resets
  Base/Amount/Invert to that target's defaults. Picking 自由位移 reveals a 0–360° slider with
  the hint "0° 向右，90° 向下"; the value is per row, not per target. Scale/rotation rows show a
  3×3 基准点 grid (default centre); the pivot is per row and saved as OriginX/OriginY.
- Values save on mouse-up; a target change saves immediately. The row meter (50 ms timer,
  `Reactor.Meter = Env`) shows the envelope, not raw audio.
- Two enabled rows on one target show a warning card and a `⚠` prefix: effects add up.
- 测试一下 injects a synthetic 4 Hz beat for 1.4 s (`ReactorEngine.TestPulse`), so the shake can
  be tuned with no music playing.
- 总开关 (`MotionEnabled`, default on) sits above it: off parks every row (`Reactor.Reset()` +
  `ReactorTargets.Apply(null)`), leaves `OnBassFrame` running only as a frame counter, and greys
  out 测试一下. It is saved in `config.ini` but **not** captured by 律动 presets (old presets that still
  contain `MotionEnabled` are ignored when applied); look presets skip every `Motion*`/`Reactor*`
  key, so neither preset type can flip the matrix.
- A 500 ms timer prints `帧率 97 fps · 矩阵每帧 0.10 ms` under the test row: `MotionPerf` counts
  `CompositionTarget.Rendering` calls and the `ReactorEngine.Step` + `ReactorTargets.Apply`
  `Stopwatch` span; with the master off it says the matrix is parked (frame rate still sampled).
- Only the first module of a kind is driven; `layout.ini` keeps one section per kind, but the
  preview can add duplicates.

### Rendering and debugging

The card offset stays **sub-pixel**. Rounding it to `1/DpiScale()` steps looks like a pixel grid
but is not: the card itself is scaled 0.73, so one step is 0.73 device px — neither snapped nor
smooth. At soft settings the offset then held for two or three frames and jumped, which read as
stuttering. Text is rasterised at the shifted position while the spring moves and settles crisp
when it stops; whole-pixel offsets always read as stepping. Card/cover rotations pivot at the row's `OriginX/OriginY` (0.5 default); the card is clamped
inside the work area, not the window, so the transparent gutter may hang off-screen while the
card still reaches an edge. Dragging is a manual delta drag (mouse capture on the card, `Left/Top` = start + cursor delta),
not `DragMove`: the OS drag pins the window under the cursor and Windows effectively keeps the
window top at 0, so with the 93.6 DIP gutter the card could only reach a few “magic” heights.
`SnapToScreenEdge()` (release handler, 6 DIP threshold) additionally snaps the **card** to the
work-area edge and lets the window hang outside (`edge snap left=6.4 top=-93.6`). The gutter is 128 DIP (`ShadowPad`) and uses a null Background so
it never eats a desktop click. A layered window cannot do ClearType, so
`TextRenderingMode.Grayscale` is deliberate.

`AMC_REACTOR_LOG=1` (or the old `AMC_BASS_LOG=1`) logs 10x/s:
`reactor low=0.36 mid=0.00 high=0.81 rows=2 x0=0.51 y=8.10 rot=0.00`.

Cost: the old shake measured 7.8 points of one core at 60 fps, mostly the layered-window
recomposite. The matrix adds per-row arithmetic (max 12 rows) and ten transform writes per frame —
negligible next to that. If it ever matters, cap `OnBassFrame` at 30 fps.

`MotionPerf` on the dev machine (125%, 144 Hz panel, idle card) reads 96–97 fps and 0.09–0.10 ms
per matrix frame, with the master either on or off (off only skips the step). The timer runs only
while the 律动 page is built and stops on `Unloaded`; leave it in — it is the fastest way to catch
a regression on someone else's machine.


## Cover pendant spectrum (2026-12-04)

`CoverSpectrum` is a cover pendant, not a `ModuleKind`: it lives inside `_artHost`, below the cover
ellipse, so cover offset / scale / rotation / origin carry it for free and the layout template never
sees it. 32 bands are mirrored left/right into 64 `Line` controls created once; each frame only
`X1/Y1/X2/Y2` change, never the visual tree. Base radius is `side/2 + gap`, outer radius
`side/2 + gap + length*env`; angles `-π/2 ± (i+0.5)·π/32`. Each band reads
`AudioSpectrum.BandRms(f0, f1)` (one cached FFT per frame) instead of `Bands(32)`: `Bands` takes the
loudest bin and square-roots it, which compresses every band to a similar height. The RMS path adds
a high-frequency tilt `1 + 1.8·i/31`, a `0.002` gate and `target = pow(min(1, rms·14·Gain·tilt), 0.8)`;
`env` is a per-band exponential envelope (`attack 30/s`, `release 9/s`). `RadialBandsMode` = `bands64` (64 independent bands), `mirror` (32 bands mirrored across the vertical centreline, default) or `center` (32 bands mirrored through the centre; opposite lines share a band). `RadialAdaptMode`（off|backdrop|cover）、`RadialLight`、`RadialDark`、`RadialMinLength` (default 1.5 DIP) keeps a silent band visible as a short line; the bottom `MusicBars` uses `BarsMinHeight` (default 1 DIP) for the same reason. `Configure(on, …)` starts the
loopback capture when enabled, because the band spectrum can be off while the pendant is on. Style keys: `RadialOn`, `RadialInside`, `RadialFollowSpin`, `RadialLength`,
`RadialThickness`, `RadialGap`, `RadialGain`, `RadialMinLength`, `RadialBandsMode`, `RadialColor`; UI lives in the 封面 page's
【封面频谱】 card. The host is `IsHitTestVisible=false`, `ClipToBounds=false`; with the 128 DIP
window gutter, lengths up to ~90 DIP stay inside the window at 100 % scale.
`RadialFollowSpin` (default true) copies the cover photo's own `_artRotate.Angle` (the 36 s/turn
ArtSpin) onto the pendant canvas each frame; reactor `cover/rotation` is already inherited from
`_artHost`, so it must not be applied twice. Turn the switch off when the cover spins but the
spectrum should stay axis-aligned.
`RadialInside` (default false) switches the bars to the inside of the disc: base radius becomes
`side/2 - gap`, outer radius `base - length*env` clamped to 2 DIP, and the canvas moves to z-index 10
so the bars draw **above** the cover photo; outside mode keeps the canvas behind the cover and grows
`side/2 + gap + length*env`.


封面频谱总开关只动**整张卡的高度**：关闭时 220 ms 把卡片从当前高度收到只剩开关、再收起行；打开时 240 ms 从卡片原高度长回去。行本身不做高度动画，所以不会逐行重排、发抖；动画结束会清掉 Height/Clip，回到自然布局。明暗相关的置灰仍是 160 ms 透明度渐变。封面频谱的「明暗颜色变化」只作用于封面频谱：`RadialAdaptMode=cover` 用 `AverageLuma(shown)`（64×64 抽样，0.56/0.46 回差）在 `RadialLight`/`RadialDark` 之间切换，`backdrop` 沿用背景判别，`off` 用 `RadialColor` 手选色。原有的底部频谱保持原样（`AdaptBars` + 亮/暗背景颜色），不受这个设置影响。

所有「明暗颜色变化」都遵守同一条交互规则：开关打开时手选颜色行置灰，开关关闭时下方的亮/暗颜色行置灰（`AdaptSection` 的 `adaptive` 参数与 `ToneRow` 的 `adaptive` 参数负责登记、`DimRows` 负责置灰）。

方形封面时封面频谱切换成「条幅样式」：`RadialEdgeStyle=top|bottom|topbottom|left|right|leftright`，32 个频段沿所选边（或两条边各 32 段）排布；双边样式多一个 `RadialReverse=True/False` 把频段位置整体反向（低音/高音左右或上下对调，圆形和方形都生效）；`RadialDualSymmetry=mirror|center`（中线对称：两条边同一位置用同一频段；中心对称：第二条边按 `31-i` 反向排布，绕卡片中心点对称）。方形下「跟随封面旋转」整行隐藏，`圈外` 朝外、`圈内` 朝里，不再绕圆心；`跟随封面旋转` 在方形下自动置灰且不生效，`条幅模式` 行只在圆形时出现。这条由 `CardWindow.IsRoundArt` 驱动，画板改封面样式会立即重配频谱。


## Font families (2026-12-05)

`Config.TitleFont` / `ArtistFont` / `LyricFont` hold canonical `FontFamily.Source` names; an empty string means the card's built-in face, so old configs are unchanged. `CardWindow.ApplyLook` sets the family on `_title`, `_runTitle`, `_runArtist`, `_artist` and `_lyric` — the inline artist run and the standalone artist block must agree, otherwise "same line" and "own module" render different faces.

Text fitting uses the selected face: `FitToBox(text, boxW, size, weight, family)` and `MeasureW(..., family)` build their `Typeface` from it, and the memoisation key includes the weight and family. Reusing the window's `FontFamily` for measurement would truncate long titles against the wrong metrics.

The picker (`src/FontLibraryWindow.cs`) lists `Fonts.SystemFontFamilies`, renders each row in its own face, filters by localised or canonical name, offers a "default" row, and drags by its header only. It returns the canonical name so configs stay portable.

## Text gradient (2026-12-05)

Each text module has `TitleGradient/ArtistGradient/LyricGradient` (bool), `…GradientColor` (end colour) and `…GradientAngle` (0–360). When off, the normal adaptive/manual colour is used. When on, the start colour is still the page's resolved text colour (so "跟随背景明暗" keeps working), the end colour comes from the picker, and the brush is a `LinearGradientBrush` with `MappingMode=RelativeToBoundingBox`: `StartPoint=(0.5-0.5cos,0.5-0.5sin)`, `EndPoint=(0.5+0.5cos,0.5+0.5sin)`, i.e. 0° left→right, 90° top→bottom. Entered via the 文字渐变 block under each colour row; turning it on seeds an empty end colour with `#FF8FB3FF`. Do not animate these brushes; WPF gradients are frozen per TextBlock.


## Progress bar styles (2026-12-05)

`ProgressBar.cs` centralises the geometry so the live bar and the board preview agree.
`ProgressBarStyle` is `line|pill|glow|segment`; `ProgressBarRadius` (0–20) only applies to
line/segment, pill and glow force half the thickness. Segment mode snaps the fill to whole
8 px blocks (`FillWidth`), so it changes in visible steps instead of sub-pixel widths; glow
adds a `DropShadowEffect` (blur 12, depth 0) in the fill colour and is cleared for every
other style. The card writes `CornerRadius`, the effect and the snapped width in `ApplyLook`
and `RefreshBarProgress`; no extra visual tree is created.

## Spectrum gradient（2026-12-05）

- 配置：`BarsGradient`（默认 False）、`BarsColor2`（尾色，空串=关闭时不生效）。
- 渲染：`CardWindow.ResolveBarColour(i,n)` 按 `i/(n-1)` 在 `ResolveBarsColour()` 与 `BarsColor2` 之间插值，逐条 `Rectangle.Fill`；`BarsColourKey()` 含 `grad:<尾色>`/`solid`，所以改尾色会重建而不是等下一帧。
- UI：频谱页「频谱渐变」开关，打开时补尾色行；起点仍是该页的「频谱颜色」（含背景/封面自适应）。
- 不是一根 LinearGradientBrush 铺满整行：跨条逐色插值在 WPF 里更稳，也不会因为每根条自己的坐标空间而采样错位。
