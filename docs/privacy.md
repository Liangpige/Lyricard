# 隐私与数据流

Lyricard 没有账号、没有遥测、没有云端同步。它做的事只有三件：读系统的媒体会话（SMTC）、
按歌名去公开歌词库查歌词、把结果画在桌面上。

## 一、本机写了什么

全部在程序目录的 `data\` 下（绿色版＝解压目录，安装版＝安装目录）：

| 文件 / 目录 | 内容 | 说明 |
| --- | --- | --- |
| `config.ini` | 界面语言、外观键、歌词偏移、暂停隐藏等设置；`PlayerPath.<key>=<exe 全路径>`（学习到的播放器路径） | **只在本机**，不上传。里面含本机磁盘路径。 |
| `layout.ini` | 卡片模板：每个模块的位置与尺寸 | 同上 |
| `lyrics\` | 网络歌词缓存（约 100 首，超 `CacheMaxMb` 从最旧删） | 命中缓存不联网 |
| `lyrics\*.miss` | 查不到的歌的负缓存（6 小时） | |
| `lrc\` | 你自己放的 `.lrc`（权威来源） | 卸载时**保留** |
| `lrc-export\` | 「导出歌词（分享用）」的输出 | 卸载时**保留** |
| `layout.ini` / `layout.ini.prev` | 可编辑版式模板（画板拖出来的结果、预设写回这里） | 卸载时**保留** |
| `amc.log` / `amc.log.1` | 运行日志，5 MB 轮转 | 写入即脱敏，见下 |
| `smtc.txt` / `lyrtest.txt` / `proccount.txt` / `cdpprobe.txt` / `origin.txt` | 仅在对应调试开关打开时生成 | |

此外还有两处系统位置：

- 开机自启：`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Lyricard`（可在设置里关）。
- 快捷方式：桌面 / 开始菜单的 `Lyricard.lnk`（`--shortcut` 或「Make shortcut.cmd」生成）。

## 二、哪些数据会出网

只有歌词和封面查询，以及更新检查。

| 用途 | 目标域 | 发出的内容 |
| --- | --- | --- |
| 歌词：QQ 音乐 | `c.y.qq.com`、`y.qq.com` | 歌名 + 艺人（作搜索关键词） |
| 歌词：网易云 | `music.163.com` | 歌名 + 艺人 + 时长 |
| 歌词：lrclib | `lrclib.net` | 歌名 + 艺人 + 时长（>20 秒才带） |
| 歌词：酷狗 | `lyrics.kugou.com`、`krcs.kugou.com`、`m.kugou.com` | 歌名 + 艺人 + 时长 |
| 封面兜底 | `y.gtimg.cn`、`itunes.apple.com` | 歌名 + 艺人 / 歌曲 ID |
| TTML 增强（实验） | `cdn.jsdelivr.net`、`raw.githubusercontent.com`（amll-ttml-db） | 平台歌曲 ID |
| 更新检查 | `api.github.com`、`github.com` | User-Agent `Lyricard-Updater (+仓库地址)` 与 `Accept: application/vnd.github+json`；不发送设备或曲目信息 |

说明：

- 查询用的是明文的歌曲元数据，**不含**机器名、用户名、IP 以外的任何标识；这些第三方服务仍然
  会看到你的 IP，这是任何在线歌词查询都无法避免的。
- 浏览器永远不加入播放器名单，不会读浏览器标签页。
- 「调试模式启动」会让播放器带 `--remote-debugging-port` 重启，`CdpBridge` 只连
  `127.0.0.1` 的本机端口，不对外监听。
- 更新下载走 `github.com` 的 release 资产，装之前校验 SHA-256（0.5.10 起还要求
  `sig.txt` 的 RSA 签名，见 `docs/release-signing.md`）。

## 三、日志与诊断包的脱敏

0.5.10 起，`Logger` 在**写盘时**就把本机路径换成占位符：

| 原始 | 写成 |
| --- | --- |
| `C:\Users\<你>\...` | `%USERPROFILE%\...` |
| `C:\Users\<你>\AppData\Roaming\...` | `%APPDATA%\...` |
| `C:\Users\<你>\AppData\Local\...` | `%LOCALAPPDATA%\...` |
| `C:\ProgramData\...` | `%PROGRAMDATA%\...` |
| 桌面 / 音乐目录 | `%DESKTOP%` / `%MUSIC%` |
| 程序自己的目录 | `%APPDIR%` |
| 其他 `X:\a\b\c` | `...\c`（只留最后一段） |
| 邮箱地址 | `<email>` |

替换顺序不能改：`%APPDATA%` 在 `%USERPROFILE%` 之下，先换长的才对。

「关于 → 导出诊断日志…」把版本、关键设置和日志尾（最后 6000 行）打成一个 txt，**整份再过一遍
同样的脱敏**；`config.ini` 故意不打包（它带学习到的播放器路径）。

需要注意的两点：

1. 日志里仍然会出现**歌名、艺人、专辑名**（排错必需）。公开粘贴前自己扫一眼，介意就把歌名删掉。
2. 0.5.9 及更早版本的日志没有脱敏。升级前的旧 `amc.log` 里可能有完整路径，贴之前先删掉或换新日志。

## 四、卸载会删什么、留什么

`卸载 Lyricard…`（或 `Lyricard.exe --uninstall`）会：

- 结束所有副本、删除自启键、删除 `data\` 下的配置与网络歌词缓存；
- **先把 `data\lrc`、`data\lrc-export` 与 `data\layout.ini`（含 `.prev`）** 移到同级目录的 `Lyricard-Backup-<时间戳>\`，不会删；任何一项挪不动就整个 `data\` 都不删；
- 再延时删除 exe 与空目录。

也就是说：你自己做的歌词、以及拖出来的版式，永远不会被卸载删掉，只是被挪到备份文件夹。
