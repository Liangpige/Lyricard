# 可复现构建（字节一致的 exe 与 zip）

目标：**同一份源码 + 同一台机器的同一个 csc**，编译两次得到 sha256 完全相同的
`Lyricard.exe`；`bash build.sh dist` 两次得到哈希相同的发布 zip。这样发布物可以被第三方
独立重建、逐字节比对，不必只信 GitHub 上那一个二进制。

## 为什么不能只靠编译器开关

项目用的是系统自带的 `csc.exe`（`Framework64/v4.0.30319`，pre-Roslyn，只有 C# 5）。
它**没有** `/deterministic` 开关——实测 `csc /deterministic+` 直接报：

```
error CS2007: 无法识别的选项:"/deterministic+"
```

所以两次编译的产物会在三个地方不同，合计 44 字节：

| 位置 | 说明 |
| --- | --- |
| PE 头 `e_lfanew + 8` 的 `TimeDateStamp` | 编译时间 |
| Module 表的 MVID（16 字节） | 每次编译随机生成 |
| `#Strings` 堆里的 `<PrivateImplementationDetails>{GUID}` | 类名里嵌了 MVID，36 个字符 |

## 做法：`tools/normalize-pe.exe`

编译完成后由 `build.sh` 自动调用：

```
tools/normalize-pe.exe bin/Lyricard.exe 0.5.9
```

它把上面三处改写成**只由版本号决定**的值：

- 时间戳清零（`0`）；
- MVID = `MD5("Lyricard/" + version)` 形状化成 v4 GUID（置好 variant/version 位）；
- 把字符串堆里的类名和 Module 表里的 16 字节 GUID 一起替换。

MVID 由版本号推导，所以不同版本天然不会撞同一个 MVID，而同一版本重建必然一致。
改写只动这 44 个字节，改完的 exe 仍然能正常跑（`tools/smoke.sh` 16/16）。

工具是 `tools/normalize-pe.cs`，随 `build.sh` 自动编译成 `tools/normalize-pe.exe`
（`*.exe` 在 `.gitignore` 里，不入库）。

## 验证方法

```bash
bash build.sh            # 第一次
# 记下 "exe sha256: ..."
bash build.sh            # 第二次
# 两次必须是同一个值
```

当前（v0.5.9 源码 + 本机 csc）稳定值：

```
8fd38354c370ea9859f88185bb0b530262e51ee2899c5a461bf3f3bdc8d2f5e0
```

注意：这个值依赖**编译器的具体构建**。换一台机器、换一个 csc 版本，字节会变；
SOURCE.txt 里记了编译器自身的 sha256，那才是跨机器的对照依据。

## 发布包里的 SOURCE.txt

`build.sh` 每次编译都会生成仓库根目录的 `SOURCE.txt`（`dist` 时复制进 zip），内容：

- 版本号、仓库地址、`commit`（工作区不干净时写成 `abcdef1+dirty`）；
- `compiler:` 本机 `csc.exe` 的 sha256，以及编译参数；
- `src/*.cs` 每个文件的 sha256（按文件名排序）。

**故意不写编译时间**：SOURCE.txt 进 zip，一旦有墙钟时间，两次构建的 zip 就不可能一致。

## zip 也是确定的

zip 会存每个条目的修改时间，所以打包前把 staging 目录里所有文件的 mtime 统一设成
`2020-01-01 00:00:00`：

```bash
find "$OUT" -type f -exec touch -d "2020-01-01 00:00:00" {} +
```

配合固定的文件清单（`Compress-Archive -Path "$OUT\*"` 的枚举顺序稳定），两次
`bash build.sh dist` 产出的 zip 哈希相同。实测本版本为 `3b2807ab...`（会在改动
SOURCE.txt 内容后变化，例如版本号或 commit）。

## 已发布版本的护栏

`build.sh dist` 发现 `dist/released/Lyricard-v<版本>.zip` 存在时（说明这个版本已经发过），
**不再覆盖桌面上的同名 zip**，只提示一句。因为发版之后源码继续往前走，本地重编出来的
"v0.5.9" 已经不是线上那份资产了。要更正桌面这份，用：

```bash
gh release download v0.5.9 -p Lyricard-v0.5.9.zip -D dist/released
```

## 局限

- 同一台机器、同一个 `csc.exe`、同一份源码，才保证字节一致；跨机器用 SOURCE.txt 对照。
- `bash build.sh dist` 同时把同一个 exe 复制成 `dist/Lyricard-v<版本>.exe`，并写两行
  `dist/sha256sums.txt`（zip + exe，纯十六进制，可 `sha256sum -c` 校验）；发布时三个附件一起传。
- 签名（`sig.txt`，见 `docs/release-signing.md`）签的是**摘要**，所以重编产物只要摘要一致，
  签名照样有效；重编得到不同摘要则说明源码或工具链对不上，应当拒绝。
