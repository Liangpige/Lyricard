# v0.4.4 — 网易云的 "Loading"

## 修了什么

有用户反馈：主页勾了网易云、SMTC 也开着，卡片却一直认不出歌，只有暂停/播放那一瞬间能闪一下曲名。

拿到对方的 `data\amc.log` 后真相清楚了：那些版本会把标题 **`Loading`**（没有艺人、时长为 0）当成正式元数据一直往系统里写，真实曲名只在暂停或切歌的瞬间出现一两帧。整场 890 条进度记录里，`Loading` 占了 819 条。

现在这类占位标题被当作「没有新信息」：

- `Loading` / `loading...` / `buffering` / `connecting` / `加载中` / `正在加载` / `…` 都算占位；
- 同一个播放器命中占位时，沿用上一次真实的标题、艺人、专辑，时长不足时用上一次的时长补上；
- 日志只在首次记一行 `smtc placeholder ignored <aumid>`，不刷屏；
- 标题不会再因为占位来回跳，进度条的时钟锚点也不会被重置。

## 升级

解压覆盖 `Lyricard.exe` 即可，配置与模板都兼容。若仍有播放器认不出来，请把 `data\amc.log` 发来，重点看这几行：

- `smtc pick aumid=… status=…`
- `smtc placeholder ignored …`（说明对方在报占位标题）
- `smtc props stale …` / `smtc timeline stale …` / `smtc poll fail …`
