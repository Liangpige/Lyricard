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

## Bass shake (v0.4.9+, opt-in)

`src/BassReactor.cs` turns the 20-150 Hz band into a vertical offset for the whole card plus a
swell of the cover. It is a real spring, not an exponential follow:

    acc = (target - x) * K - v * C;   v += acc*dt;   x += v*dt;
    K = (2*pi*f)^2;                   C = 2*zeta*(2*pi*f);

The house feel is 2.5 Hz at zeta 0.75: one visible overshoot per kick, no wobble on a sustained
bass line. Over-damped (1.7 Hz, zeta 1.33) lost the beat; 4.8 Hz at zeta 0.57 twitched.
Everything is integrated with `dt`, so a 144 Hz panel feels the same as 60; a per-frame
`x += (target-x)*0.15` would run 2.4x faster on a 144 Hz screen.

Those two numbers, the envelope and both travel limits are user-facing since the 律动 page
(外观 → 律动, before 预设):

| control | key | range | default |
|---|---|---|---|
| 跟着低频上下浮动 | BassReact | on/off | off |
| 手感预设 | BassPreset | 0 off / 1 轻微呼吸 / 2 Q弹重低音 / 3 自定义 | 3 |
| 灵敏度 | BassGain | 0.1 – 5.0 | 1.0 |
| 起振时间 | BassAttack | 2 – 60 ms | 12 ms |
| 回落时间 | BassRelease | 30 – 500 ms | 120 ms |
| 弹簧频率 | BassFreq | 1.0 – 6.0 Hz | 2.5 Hz |
| 阻尼比 | BassZeta | 0.2 – 1.5 | 0.75 |
| 最大位移 | BassOffset | 1 – 20 DIP | 6 DIP |
| 封面缩放 | BassScale | 1 – 5 % | 1.5 % |

`BassReactor.ApplyPreset(1|2)` overwrites the seven values and the page copies them back into the
config; preset 3 means "custom" and never touches them. Moving any slider while the switch is off
turns the effect on (the old page had a dead slider in that state) and flips the preset strip to
自定义 on release. `Config.ClampAll` clamps every value, so a hand-edited `config.ini` cannot put
K/C outside what the integrator handles at 60 fps.

`AudioSpectrum.BassEnergy()` is time domain on purpose: the 1024-point FFT resolves 47 Hz per bin,
so 20-150 Hz is three bins out of a 21 ms window. Two cascaded one-pole high-passes at 20 Hz and
two low-passes at 150 Hz give a usable envelope for a few microseconds.

The offset is applied **sub-pixel**. It used to be rounded to `1/DpiScale()` steps, but the card is
itself scaled by `Scale` (0.73 by default), so those steps are 0.73 device px -- neither a pixel
grid nor smooth: at the soft preset the offset held for two or three frames and then jumped, which
reads as stuttering. Text is rasterised at the shifted position while the spring moves and settles
crisp again when it stops; that is the only way to get continuous motion in WPF, because whole-pixel
offsets always read as stepping. `dt` is clamped to 1/30 s so a stalled frame cannot kick the
explicit-Euler spring.

`BassReactor.Enabled` itself calls `AudioSpectrum.Start()`. The reactor reads the same loopback ring
as the spectrum bars; when neither the bars nor the audio probe had started capture, the ring stayed
empty and the switch appeared to do nothing. Only the translation and the cover scale live here;
text never scales (see the LayoutTransform note above).

Cost, measured on this machine: 7.8 % of one core at 60 fps versus 7.8 % with the feature off
(15.6 % vs 7.8 %) - i.e. the shake itself is about 7.8 points, mostly the layered window
recompositing every frame. If that ever matters, cap the handler at 30 fps instead of 60.
