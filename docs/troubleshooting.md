# 故障排查

先定位问题在哪一层，再动手。日志永远在 **程序目录下 `data\amc.log`**（超过 5 MB 轮转到
`amc.log.1`，写入时已脱敏）。

不想翻日志就用**关于 → 导出诊断日志…**：它在桌面生成一个 `Lyricard-diag-<时间>.txt`，
含版本、关键设置和最后 6000 行日志，可直接贴到 issue。

## 0. 一眼看全貌

```powershell
# 最近一次会话识别
Select-String -Path "data\amc.log" -Pattern "smtc pick" | Select-Object -Last 5

# 时钟与歌词行
Select-String -Path "data\amc.log" -Pattern "clock pos=|line idx=" | Select-Object -Last 10

# 歌词网络失败
Select-String -Path "data\amc.log" -Pattern "http fail|no candidate|skip preview" | Select-Object -Last 10
```

## 1. 卡片根本不出现

按顺序排除：

1. **有没有在播？** 没有播放会话时卡片本来就不出现（自启 `--background` 尤其如此）。
   暂停状态下如果开了「暂停播放时隐藏」，卡片也是收起的。
2. **播放器勾选了吗？** 主页 →「监听的播放器」，没勾的不驱动卡片；一个都没勾＝卡片不出。
3. **被全屏隐藏了吗？** 设置 → 常规 →「有窗口全屏时隐藏卡片」。
4. **进程权限。** 把 exe 放在沙箱/同步盘/工作区里跑会被降权，读不到其它进程 → 识别不到播放器。
   换到普通目录（例如 `C:\Tools\Lyricard`）再试。
5. **日志里有没有会话。** 运行：

   ```powershell
   .\Lyricard.exe --smtcdump      # 写 data\smtc.txt，列出当前所有媒体会话
   .\Lyricard.exe --proccount     # 写 data\proccount.txt，看进程可见性
   ```

   `smtc.txt` 里没有你的播放器 → 是播放器没发布会话（见 `docs/compatibility.md`），
   或进程权限不足。
6. **旧实例卡住。** 托盘右键 → 退出，再启动。单实例互斥体是 `Local\Lyricard-m7Q2`。

## 2. 卡片在，但没有歌词

先看卡片上那句话，它区分了三种状态：

| 显示 | 含义 |
| --- | --- |
| `♪ Waiting for music` | 还在取词，或前奏还没到第一句 |
| `♪ Instrumental · no lyrics` | 拿到了歌词，但整篇是「纯音乐」占位 |
| `♪ No lyrics available` | 四个源都没给出可用的词 |

排查：

1. **你自己放了 `.lrc` 吗？** 放在 `data\lrc\`，每行必须 `[mm:ss.xx]` 开头；纯文本不行，
   日志会写 `local file has no timed lines (plain text?)`。文件名建议 `歌名 - 艺人.lrc`。
2. **是不是负缓存。** 查不到的歌会写 `data\lyrics\<key>.miss`，6 小时内不再联网。
   删掉对应的 `.miss` 再播一遍。
3. **是不是网络断了。** `http fail` / `no candidate` 会出现在日志里；一次网络抖动不写 `.miss`
   （0.5.3 起），但如果整段网都不通，就只有本地文件能用。
4. **代理/加速器。** Steam++ 之类会把系统代理设成只放行自家域名，网易云请求会超时；
   0.5.3 起网易云会先直连、失败再走代理。
5. **只搜到试听版。** 日志 `skip preview ... dur=` 表示拿到的词是 30 秒试听版，被有意丢弃。
6. **换一个源试试。** 卡片右键 →「换一个歌词源」（这次不写缓存）。

## 3. 歌词和声音对不上 / 越到后面越提前

1. 先确认播放器报不报位置：`clock pos=... target=... smtc=...`。`smtc` 长时间不动 =
   播放器只给整秒或干脆不给 → 用自走时钟，本来就有误差。
2. 手动调偏移：歌词页「时间轴微调」的 ±0.1 / ±0.5 秒。**偏移会全体歌词一起走**。
3. 网易云/酷狗这类不报位置的，暂停再继续会有几秒偏差，重新开始播放即可复位。
4. 网易云想要精确进度：主页「以调试模式启动【网易云音乐】」（CDP 读页面进度条）。

## 4. 前几句歌词抽搐、来回重复滚动（0.5.9 及更早）

已知 BUG，0.5.10 修了：Apple Music 刚开播时锚点预测偏快 2 秒多，每个轮询又往回修 40%，
每次都超过卡片 0.8 秒的重锚阈值，于是歌词行来回翻。升级即可。

## 5. 封面不对 / 不刷新

1. **占位图误判**：纯色、画出来的「盘」会被当成占位图而继续显示上一首的封面。日志里找
   `cover placeholder`；如果是真封面被误杀，把那张图发到 issue。
2. **封面尺寸/样式**：外观 → 画板（封面大小、圆形/方形）、封面页（模糊、饱和度、暗角）。
3. **换封面延迟**：`art wait` 表示在等下一张图，通常 1–2 秒。

## 6. CPU / GPU 占用高

1. **帧率上限**：歌词页最下面「播放帧率」改 30（默认 60 只在长歌词滚动时才真正跑到 60）。
2. **频谱**：频谱条数/封面频谱是逐帧重绘的大头，关掉试试。
3. **背景明暗采样**：只在卡片可见且六个自适应开关至少开一个时采样；关掉自适应或开
   「透明背景」就不再采样。

## 7. 更新失败

| 报错（原样） | 原因 | 处理 |
| --- | --- | --- |
| `checksum mismatch` | 下载的包和 GitHub 给的 SHA-256 不一致 | 重试；反复失败就手动下载 zip |
| `release has no sha256 digest - ...` | 这个 release 没给 digest | 手动从 GitHub 下载安装 |
| `release is not signed (no sig.txt) - ...` | 这个 release 没有签名文件 | 手动从 GitHub 下载安装 |
| `update signature is not valid` | 签名对不上（包被改过 / 版本号不符） | **不要装**，去仓库确认版本 |
| `download truncated (a/b bytes)` | 网络中途断了 | 重试 |
| 检查更新没反应 | 已经是最新，或 `api.github.com` 不可达 | 浏览器打开 release 页面看看 |

手动升级：下载 zip → 退出 Lyricard → 解压覆盖 exe → 启动。`data\` 不要动。

## 8. 卸载后有残留

- 正常的保留物：桌面/开始菜单的 `Lyricard.lnk`（手动删）、`Lyricard-Backup-<时间戳>\`
  （里面是**你自己的歌词**，故意留着）。
- 自启键：`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Lyricard`。
- exe 删不掉：先确认托盘里没有实例在跑（卸载流程会先结束副本，但如果它刚好被占用会延时再删）。

## 9. 给我排错时最好带什么

1. 导出的诊断日志（关于 → 导出诊断日志…），或 `data\amc.log` 的相关片段；
2. 用的哪个播放器、什么版本；
3. 「现象 + 时间点」，例如「22:10 切到下一首后，前 5 秒歌词来回跳」；
4. 如果是歌词内容问题，附上具体的歌名/艺人，以及 `data\lrc` 里那个文件（如果用了本地词）。
