# Lyricard v0.5.12

只有一个修复：**内置更新器不再把已签名的发行版当成「没签名」**。

## 更新器

- **根因**：`Updater.Check()` 遍历 release 的资产列表时，找到第一个 `.zip` 就 `break`。而 GitHub 返回的资产是**按名字排序**的（`Lyricard-….exe`、`Lyricard-….zip`、`sha256sums.txt`、`sig.txt`），`sig.txt` 永远排在 zip 后面 —— 循环在 zip 处就退出，签名 URL 一直为空，于是判定「release is not signed (no sig.txt)」，任何人点「检查更新」都只得到这一句提示。
- **修法**：扫完全部资产再决定（保留第一个 zip、顺手收下 `sig.txt`），不再提前退出。
- **已知影响**：v0.5.10 与 v0.5.11 的更新器都带这个 BUG，**这两版收不到自动更新**，需要手动下载一次本版的 zip 或 exe；从 v0.5.12 起恢复正常。签名校验本身没有变弱：没有有效 `sig.txt`、或签名对不上时，仍然拒绝更新。

## 兼容性

- 配置文件、模板、预设与外观键全部沿用上一版，旧 `config.ini` 不需要改。
- 100% / 125% / 150% DPI、双屏、Win10 与 Win11 的既有行为未改。
- 安装包结构与上一版一致：`INSTALL.md` / `LICENSE` / `README.md` / `Make shortcut.cmd` / `Lyricard.exe` / `SOURCE.txt`。

## 完整变更

```
git log v0.5.11..v0.5.12 --oneline
```
