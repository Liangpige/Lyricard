# Lyricard v1.0.2

本版修复内置更新器在部分网络环境下「下载并安装」超时失败的问题，并让启动时的后台更新检查更可靠。

## 更新器

- 更新包下载改为通过 GitHub Releases API 的资产地址（`assets[].url`，`Accept: application/octet-stream`）跳转到 CDN，不再直连 `github.com`；在 `github.com` 被 DNS 污染或解析异常、但 `api.github.com` 可用的网络下仍能正常更新。
- 检查更新超时由 15 秒延长到 30 秒，下载超时延长到 60 秒；下载中途断开或连接重置会自动重试一次，并清理残缺文件后再重试。
- 下载到的内容长度与响应或发布信息不符时立即报错（`download truncated`），不再把半截 zip 留到解压阶段才失败。
- 启动时静默检查更新若因网络未就绪失败，会在 30 秒后自动重试一次；手动点击「检查更新」的行为保持不变。
- 下载阶段失败现在显示「下载失败：…」，检查阶段失败仍显示「检查失败：…」，不再把下载错误误报成检查失败。

## 升级与兼容

- 继续使用内置更新器：只下载 release 中的 zip，核对 GitHub asset 的 SHA-256 摘要后取出其中的 `Lyricard.exe`；本版仍不带离线签名。
- 已有 `config.ini`、`layout.ini`、外观预设和歌词缓存不受影响，升级不会修改。
- 其余已知限制见 [docs/known-limitations.md](known-limitations.md)。

## 测试

- `tools\test.cmd` 全部通过（配置往返、布局自检、冒烟测试与 motion guard）；`tools\smoke.sh` 共 43 项通过，新增 4 项更新器回归：资产端点解析、请求超时与 Accept 头、启动检查重试一次、失败文案区分。
- 实测通过 GitHub Releases API 的资产端点下载 v1.0.1 发行 zip（318,025 字节），下载内容 SHA-256 与发布摘要一致。
