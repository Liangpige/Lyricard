# Lyricard v0.5.12

两件事：修好内置更新器「明明有签名却说没签名」的误报，并按作者决定**去掉更新包的离线签名**，改成只校验 SHA-256 摘要。

## 更新器

- **误报已修**：`Updater.Check()` 遍历 release 的资产列表时，找到第一个 `.zip` 就 `break`。GitHub 返回的资产是**按名字排序**的（`Lyricard-….exe`、`Lyricard-….zip`、`sha256sums.txt`、`sig.txt`），`sig.txt` 永远排在 zip 后面，循环提前退出，签名 URL 一直为空，于是任何一次「检查更新」都只得到 `release is not signed (no sig.txt)`。现在扫完整个资产列表再决定。
- **不再要求离线签名**：更新器只校验 GitHub API 给出的 SHA-256 摘要与下载到的 zip 是否一致；摘要缺失或对不上仍然拒绝安装。`src/UpdateSig.cs`、`src/UpdateKey.g.cs`、`tools/sign-release.ps1`、`tools/make-signing-key.ps1` 与 `docs/release-signing.md` 一并移除，发行包不再附带 `sig.txt`。
- **安全边界说清楚**：去掉签名后，更新链的信任锚是「谁能修改这个 GitHub release」+ 下载时校验摘要，能挡住传输损坏与包被替换，但挡不住有仓库权限的人；这是作者本人拍板的取舍，已知并接受。
- **对老版本的影响**：v0.5.10 / v0.5.11 的更新器都带前面的误报 BUG，**这两版收不到自动更新**，需要手动下载一次本版；从 v0.5.12 起恢复正常。

## 兼容性

- 配置文件、模板、预设与外观键全部沿用上一版，旧 `config.ini` 不需要改。
- 旧 release 上残留的 `sig.txt` 资产会被忽略，不影响检查更新。
- 100% / 125% / 150% DPI、双屏、Win10 与 Win11 的既有行为未改。
- 安装包结构与上一版一致：`INSTALL.md` / `LICENSE` / `README.md` / `Make shortcut.cmd` / `Lyricard.exe` / `SOURCE.txt`。

## 完整变更

```
git log v0.5.11..v0.5.12 --oneline
```
