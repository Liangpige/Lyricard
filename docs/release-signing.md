# 发布签名方案调研（更新器 / 代码签名）

> 状态：调研 + 第一层落地（SHA-256 清单）。Authenticode 是否上，等主人拍板。
> 对应审查文档：`E:\DSH02\lyricard-review.md` P2-2「更新器无签名、摘要可选」、路线图「更新器签名/代码签名调研」。

## 1. 现状（对着代码核过）

| 项 | 现状 | 位置 |
|---|---|---|
| 更新包摘要 | **必须有**：从 releases API 的 `digest` 取 `sha256:`，缺了直接拒绝 | `src/Updater.cs:124-126`、`:177-183` |
| 下载后校验 | 解出 exe 后比对 sha256，不一致丢弃 | `src/Updater.cs:145` 起 |
| 更新包签名 | 无 | — |
| exe 签名 | 无（Authenticode 空白） | 构建只调 csc，见 `build.sh` |
| 发布附件 | `Lyricard-vX.zip` + `Lyricard-vX.exe`（与 zip 内同一个二进制）+ `sha256sums.txt`，由 `build.sh dist` 产出后一起上传 | — |
| `signtool` | **本机未安装**（没有 Windows SDK） | 实测 `Get-ChildItem "C:\Program Files (x86)\Windows Kits"` 为空 |

## 2. 威胁模型：摘要挡得住什么、挡不住什么

- **A. 传输 / 镜像篡改、CDN 投毒**：TLS + GitHub 给的 `digest` 挡得住。下载的 zip 与 API 返回的摘要对不上就拒绝，已经做了。
- **B. 发布被篡改（账号被盗、release 被替换）**：**挡不住**。摘要和 zip 来自同一个发布，攻击者一起换即可。更新器的 sha256 只能证明「我下到的就是这次发布的东西」。
- **C. 作者机器被入侵 / 误操作（打错包，或本地 exe 被替换）**：**挡不住**。签名私钥如果和构建在同一台机器上，也一起被拿走。
- **D. 用户手动下载**：README 里的 zip 没有任何可核对的指纹，用户只能信域名。

结论：真正要补的是 **B/C** —— 需要一把**离线**的签名密钥，签「版本号 + 摘要」，更新器里内置公钥验证。

## 3. 方案对比

| 方案 | 现金成本 | 工作量 | 挡住 | 用户体验 | 备注 |
|---|---|---|---|---|---|
| S1 `sha256sums.txt` 进 release | 0 | 半小时 | A（公开可核对） | 无变化 | 现在就能做，已做 |
| S2 离线授权签名（minisign / ed25519，或 .NET 自带的 RSA-SHA256） | 0 | 约 1 天 | A + **B/C** | 无变化（后台验签） | 私钥离线、不进 CI；公钥写进源码 |
| S3 Authenticode OV 证书 | 每年几百元～一千多元（按 CA 报价，需询价） | 1–2 天 + 采购 | SmartScreen 警告减少（要积累声誉） | 首次运行少一次「未知发布者」 | 2023-06 起私钥必须在 **硬件令牌/HSM**；需要 Windows SDK 的 `signtool` |
| S4 Authenticode EV 证书 | 比 OV 贵，通常一两千元以上/年 | 同 S3 | 历史上可**立即**拿到 SmartScreen 声誉 | 同上 | 实体验证更严；仍要硬件令牌 |
| S5 MSIX / 商店分发 | 0（商店账号另算） | 大改 | 由商店签名 | 改变安装方式 | 与「绿色单文件」冲突，不建议 |

价格与 SmartScreen 声誉规则都**以 CA / 微软当期口径为准**，上表是量级，不给精确数字。

本机现实：没有 `signtool`（无 Windows SDK）。走 S3/S4 要先装 SDK（约 1 GB），或改用 PowerShell 调 `SignTool` 的社区封装 —— 都要额外依赖。

## 4. 建议路线

1. **S1 立刻做**（已完成）：`bash build.sh dist` 额外产出 `dist/sha256sums.txt`，发 release 时一起传；README/INSTALL 写一句「核对 sha256」。
2. **S2 下一版做**：这解决审查文档最在意的「更新链路可被替换」问题，且零现金成本：
   - 用 .NET 自带 `RSACryptoServiceProvider`（RSA-2048 / SHA-256）做**离线签名**，不引第三方库，符合「纯 C# 5、无第三方依赖」的底线。
   - 签名对象固定为 `version + "\n" + sha256`（防止把签名挪到别的版本上）。
   - release 里额外放 `sig.txt`（base64）或写进更新 JSON；更新器内置公钥，验签失败拒绝更新。
   - 私钥只放在主人自己保管的离线位置（建议 U 盘 + 密码保护的 PFX），**绝不进仓库、绝不进 CI**；CI 只跑构建与测试。
   - 密钥轮换：`src/UpdateKey.g.cs` 允许放多把公钥（`KeyId` 前缀），轮换时新旧并存一个版本。
3. **S3/S4 视预算再定**：它改善的是「用户第一次双击时少一次 SmartScreen 警告」，与 S2 的供应链保护是两件事。买之前先确认：愿意每年付费 + 保管硬件令牌 + 接受签名后换机器要迁移证书。

## 5. S2 已实现（2026-12-10）

组件：

- `tools/make-signing-key.ps1`：`New-SelfSignedCertificate` 生成 RSA-2048，私钥导出成**密码保护的 PFX**（默认 `E:\DSH02\lyricard-signing\lyricard-signing.pfx`，仓库外），公钥参数打印成常量；生成完立刻从证书库删掉证书，PFX 是唯一私钥副本。
- `tools/sign-release.ps1 -Zip <zip> -Version vX.Y.Z`：算 zip 的 sha256，签 `vX.Y.Z\nsha256`（UTF-8、PKCS#1 v1.5、SHA-256），写 `dist\sig.txt`（base64，单行）和 `dist\sha256sums.txt`；签完立刻用证书公钥自检一次。
- `src/UpdateKey.g.cs`（生成物，进仓库的只有**公钥**）：`PublicModulus` / `PublicExponent` / `KeyId = 4991e16b6c7c7a1f`。
- `src/UpdateSig.cs`：`Payload(version, sha)` 与 `Verify` / `VerifyWith`；签名长度必须 256 字节，任何异常都按失败。
- `src/Updater.cs`：release 的资产里找 `sig.txt`；**有内置公钥时**，缺签名或验签失败都拒绝安装（删掉临时 zip 并报错）；没有公钥的开发者构建仍走「只验摘要」，并记一行日志。
- `tools/smoke.cs`：「验签通过 / 篡改摘要被拒 / 版本号被换被拒 / 垃圾/空签名被拒」+ 断言本构建确实带公钥，smoke 现为 **16/16**。
- `build.sh`：源清单已加 `UpdateSig.cs`、`UpdateKey.g.cs`；`dist` 分支照旧写 `sha256sums.txt`。

发布流程（从 0.5.10 起）：

1. `bash build.sh dist` → 得到 zip 与 `sha256sums.txt`。
2. `powershell -NoProfile -ExecutionPolicy Bypass -File tools/sign-release.ps1 -Zip dist\Lyricard-vX.Y.Z.zip -Version vX.Y.Z`
3. `gh release create vX.Y.Z dist/Lyricard-vX.Y.Z.zip dist/sig.txt dist/sha256sums.txt ...`
4. 上传完用 `gh release download` 下回 `sig.txt`，在本地任意一份新构建上跑一次验签（或直接跑 `tools/smoke.exe`）。

密钥保管：

- PFX 与 `password.txt` 只放在离线介质（U 盘 / 加密盘）与这台机器的一个非仓库目录；**绝不进仓库、不进 CI、不进云同步**。
- 密码轮换：重新 `Export` 一次 PFX 即可，公钥不变，已发布版本的签名仍然有效。
- 私钥丢失/泄露：立刻 `make-signing-key.ps1` 生成新密钥、替换 `UpdateKey.g.cs`、**涨版本号**发布；旧版本的用户会因「验签失败」而拒绝自动更新，需要手动下载 —— 这是预期的失败方向。

## 6. 若走 S3/S4 的具体改动清单

- 采购：CA（DigiCert / Sectigo / GlobalSign 等）→ 组织/个人验证 → 硬件令牌寄送（OV/EV 都要）。
- 构建机装 Windows SDK（`signtool.exe`），`build.sh` 增加可选签名步骤：
  `signtool sign /fd sha256 /tr http://timestamp.digicert.com /td sha256 /f cert.pfx /p <pass> Lyricard.exe`
  **签名要在打 zip 之前**，否则 zip 里的 exe 还是未签名的。
- 每次发布都要打时间戳（否则证书过期后旧包签名失效）。
- 验证：`signtool verify /pa /v Lyricard.exe`；资源管理器属性里应出现「数字签名」页。
- SmartScreen：新证书初期仍可能提示，OV 要攒下载量；EV 通常立即放行 —— 以微软当期文档为准。
- 卸载/更新逻辑不受影响（更新器下载的仍是 zip 里的 exe，签名随 exe 一起走）。

## 7. 验收对照（审查文档第 5 节）

- [x] 更新：无 digest 拒绝（P0-3 已做）
- [x] 代码签名或至少发布 SHA-256 + 签名文件 → **SHA-256 清单 + `sig.txt` 离线 RSA 签名已加（S2）**
- [x] 发布流程有签名方案 → 本文档第 5 节 + `tools/sign-release.ps1`
