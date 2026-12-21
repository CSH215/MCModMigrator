# MCModMigrator v1.0.1

换 MC 正式版以后，把旧版本 `mods\` 里的 MOD 按新版本重新从 Modrinth 下载好 —— 一个个手动重下的活儿交给它。

> v1.0.1 是首个公开发布版本（v1.0.0 未单独发布，本页说明已包含全部功能）。

## 本次更新（相对 1.0.0）

- 新增 **MIT 开源协议**（`LICENSE`），README 增加许可说明。
- 设置页的 **User-Agent 联系方式** 输入框加了一行用途说明：Modrinth 要求每个请求带联系方式、不能只报 HTTP 库名，否则可能被限流；现在程序发送的 User-Agent 会自动带上真实版本号（`MCModMigrator/1.0.1 (你的联系方式)`）。
- 新增文档 [docs/发行版打包方式与上传说明.md](https://github.com/CSH215/MCModMigrator/blob/main/docs/发行版打包方式与上传说明.md)：三种打包方式（单文件 / 自包含文件夹 / 框架依赖）各自是什么、适合发给谁、怎么上传到 Releases。
- 版本号 `1.0.1`（设置页「软件信息 → 版本」显示 `v1.0.1`）。

## 下载哪个包

| 文件 | 解压后大小 | 说明 | 要装 .NET 10 吗 |
| --- | --- | --- | --- |
| `MCModMigrator-1.0.1-single-win-x64.zip` | 一个 exe，62 MB | **推荐**。自包含单文件，解压出来双击 `MCModMigrator.exe` | 不用 |
| `MCModMigrator-1.0.1-folder-win-x64.zip` | 文件夹 132 MB | 自包含文件夹（非单文件），启动更快、不易被杀软启发式误报；**整个文件夹要放一起** | 不用 |
| `MCModMigrator-1.0.1-framework-win-x64.zip` | 文件夹 0.8 MB | 框架依赖版，体积最小；需要先装 [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) | **要** |

> 未签名的 exe 第一次运行会被 Windows SmartScreen 拦，点「更多信息」→「仍要运行」即可。
> 三个包都附带 `使用说明.txt`。

## 功能

### 核心能力
- **按 SHA-1 识别 MOD**：算 jar 的 SHA-1 去 Modrinth 反查，不看文件名 —— 中文名、方括号、emoji、被整合包作者改过名的 jar 都能认。
- **一步匹配**：`POST /version_files/update` 一次带上「哈希 + 目标加载器 + 目标 MC 版本」，直接返回该换成哪个版本。
- **四种加载器**：Fabric / NeoForge / Forge / Quilt 都能判，加载器版本号从版本 json 里取（不是从文件夹名抠）。
- **依赖自动补齐**：`required` 依赖递归补装（Fabric API / JEI / Architectury 这类漏了游戏直接起不来）。
- **七态分类**：可迁移 / 无适配 / 本地构建 / 未知来源 / 加载器不符 / 已存在 / 失败 —— 分开统计，不混成「下载失败」，每条都给原因。
- **可取消、可重跑**：下载先落暂存目录，校验 sha1 通过才 `File.Move` 进 mods；取消或断网重跑不留半成品，目标里已有的同项目自动跳过。
- **中文名前缀复用**：`[钠] sodium-fabric-mc26.2-0.9.1.jar` 迁移后变成 `[钠] sodium-…-26.3.jar`，中文名跟着走。
- **名单 / 计划 / 报告导出**：`modlist.json + csv`、`plan.json + csv`、报告 txt / csv / json，名单还能再导入。

### 界面
- 首页 / 迁移 / 设置三页，左侧导航可折叠（顶部 ☰），「设置」固定在侧边栏底部。
- 黑白灰配色，主题支持跟随系统 / 浅色 / 深色。
- MOD 列表支持搜索、点列头排序、悬浮看详情；所有列表的悬浮与选中高亮统一成半透明覆盖色。
- 写盘前的**计划确认清单**：列出每个要写入的文件，可逐项勾选/取消，也可导出计划。
- 设置页可改日志 / 暂存 / 导出目录，可调并发数、User-Agent 联系方式、「只匹配正式版」。
- 软件图标（深色圆角方块 + 白色 MC）。

### 红线（写死在代码里）
- 写入面积只有一个：**目标版本的 `mods\` 目录**，且只新增文件；
- 同名 / 同项目冲突时把旧文件改名为 `<原名>.bak` 备份，**绝不删除**；
- 不碰 `PCL.exe`、PCL 的 ini、`versions\<id>\*.json`、`options.txt`、存档、`config`；
- 首次运行弹一次红线说明，每次写盘前都有清单确认。

## 已知限制（不是 bug，是刻意砍掉的）
- **下载源只有 Modrinth**：只在 CurseForge 上架的 MOD 会落到「未知来源」，工具给原因，需要手动下。
- **整合包作者本地编译的 jar**（名字带 `-local` / `-snapshot`）归到「本地构建」，Modrinth 上没有同哈希文件，只能找作者要。
- **不迁 config / 存档 / 光影 / 资源包**，也不解析整合包 zip 里的 mods。
- **不做 MOD 去重/冲突分析**，只按 project 去重。
- 某个版本的 json 读不到 MC 版本号时，要在界面上手动指定（不猜、不从文件夹名推断）。

## 快速开始
1. 解压 zip。
2. 双击 `MCModMigrator.exe`；SmartScreen 拦的话「更多信息 → 仍要运行」。
3. 首页看过介绍后点「开始迁移」：
   - 选 `.minecraft` 目录（自动定位，找不到点「浏览…」选有 `versions` 的那一层）；
   - 左边点一个**源版本**，右边列出它的 MOD；
   - 下面选**目标版本**（加载器不一致会提示，此时只能导出名单）；
   - 点「开始迁移…」→ 看清单 → 「确认写入」→ 等报告。
4. 迁移前建议先关掉游戏和 PCL，避免 jar 被占用。

详细使用说明见包里的 `使用说明.txt`；打包方式见仓库 `docs/发行版打包方式与上传说明.md`。

## 日志位置
`%LOCALAPPDATA%\MCModMigrator\logs\mcmodmigrator-yyyyMMdd.log`
（设置页 / 首页都有「打开日志文件夹」按钮）

## 开源协议
[MIT License](https://github.com/CSH215/MCModMigrator/blob/main/LICENSE)
