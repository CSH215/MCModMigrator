# MCModMigrator

> 换 MC 正式版以后，把旧版本 `mods` 里的 MOD 按新版本重新从 Modrinth 下载好 —— 一个个手动重下的活儿交给它。

C# / .NET 10 / WPF 的 Windows 桌面小工具。读取 PCL2（或任意启动器）的 `.minecraft` 目录约定，
**只读扫描**旧版本的 `mods\`，按「目标 MC 版本 + 目标加载器」在 Modrinth 上找每个 MOD 的新版本，并发下载、校验、写入目标版本的 `mods\`，并给出分类清晰的迁移报告。

**核心红线：不动你的任何一个游戏文件** —— 只往目标版本的 `mods\` 里新增；冲突只改名 `.bak`，绝不删除；
写盘前先给你看清单。

**平台**：Windows x64 ｜ **运行时**：.NET 10（发布包自包含，目标机无需安装）｜ **下载源**：Modrinth ｜ **加载器**：Fabric / NeoForge / Forge / Quilt

---

## 界面预览

| 首页 | 迁移 |
| --- | --- |
| ![首页](docs/images/preview-home.png) | ![迁移](docs/images/preview-migration.png) |
| **设置** | **折叠侧边栏** |
| ![设置](docs/images/preview-settings.png) | ![折叠](docs/images/preview-collapsed.png) |
| **浅色主题** | **计划确认清单** |
| ![浅色](docs/images/preview-light.png) | ![计划](docs/images/preview-plan.png) |
| **迁移报告** | |
| ![报告](docs/images/preview-report.png) | |

> 截图都是程序自己渲染的（`--screenshot` 诊断开关），当前配色只用黑白灰，跟随系统深浅色。

---

## 特性

- **按 SHA-1 识别 MOD**：算 jar 的 SHA-1 去 Modrinth 反查，不看文件名 —— 中文名、方括号、emoji、被改过名的 jar 都能认。
- **一步匹配**：`POST /version_files/update` 一次带上「哈希 + 目标加载器 + 目标 MC 版本」，直接返回该换成哪个版本；没返回的哈希就是「无适配」。
- **四种加载器全认**：Fabric / NeoForge / Forge / Quilt（含 NeoForge 优先于 Forge 判定），版本号取自版本 json 而不是文件夹名。
- **依赖自动补齐**：`required` 依赖递归补装（Fabric API / JEI / Architectury 这类漏了游戏直接起不来）。
- **七态分类**：可迁移 / 无适配 / 本地构建 / 未知来源 / 加载器不符 / 已存在 / 失败，每条都带原因，不混成「下载失败」。
- **可取消、可重跑**：下载先落暂存目录，校验 sha1 通过才移入目标 `mods\`；取消或断网重跑不留半成品，目标里已有的同项目自动跳过。
- **中文名前缀复用**：`[钠] sodium-fabric-mc26.2-0.9.1.jar` 迁移后是 `[钠] sodium-…-26.3.jar`。
- **名单 / 计划 / 报告导出**：`modlist.json + csv`、`plan.json + csv`、报告 txt / csv / json；名单还能再导入。
- **黑白灰 UI**：主题跟随系统 / 浅色 / 深色；左侧菜单可折叠；行悬浮与选中统一半透明覆盖色。
- **单文件 exe**：自包含发布，目标机不用装 .NET；也提供非单文件的文件夹版（见[打包方案](docs/打包方案.md)）。

---

## 红线（写死在代码里）

> **不要动我的任何一个游戏文件。**

1. **写入面积只有一个**：目标版本的 `mods\` 目录，且只新增文件；
2. **绝不删除**：同名 / 同项目冲突时把旧文件改名为 `<原名>.bak` 备份；
3. **不碰启动器**：不改 `PCL.exe`、PCL 的 ini 配置、`versions\<id>\*.json`、`options.txt`、存档、`config`；
4. **写盘前必确认**：每次迁移前弹出「要写哪些文件」的清单，可逐项勾选；首次运行还会单独提示一次红线。

---

## 下载与安装

去 [Releases](../../releases) 下载 zip，解压即用，不需要安装：

| 包 | 大小 | 说明 | 需要 .NET 10 吗 |
| --- | --- | --- | --- |
| `...-single-win-x64.zip` | ~57 MB | **推荐**。一个 exe，双击即用 | 不用 |
| `...-folder-win-x64.zip` | ~61 MB | 自包含文件夹（非单文件），启动更快；整个文件夹放一起 | 不用 |
| `...-framework-win-x64.zip` | ~0.4 MB | 框架依赖版，最小；需装 [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) | **要** |

> **SmartScreen**：exe 没有代码签名，第一次运行会被 Windows 拦（「Windows 已保护你的电脑」）。
> 点「更多信息」→「仍要运行」即可。这是未签名程序的正常现象。

---

## 使用

1. **选 `.minecraft`**：自动定位（上次记住的 → 程序同目录 → `%APPDATA%\.minecraft`），找不到就点「浏览…」选里面有 `versions` 的那一层。
2. **点一个源版本**：左边列表选旧版本，右边列出它的 MOD（图标 / 名称 / 版本 / 加载器 / 状态），支持搜索、点列头排序、导出名单。
3. **选目标版本**：下面下拉框选新版本，会显示它对应的 `mods` 写在哪。
   - 两边加载器不一致 → 明确提示，此时只能导出名单；
   - 某个版本读不到 MC 版本号 → 点「手动指定 MC 版本」；
   - 想写到别处 → 「手动指定 mods 路径」。
4. **开始迁移**：先看到计划确认清单（哪些文件会被写入、哪些没适配、为什么），勾选后点「确认写入」→ 下载 → 报告。
5. 迁移前建议关掉游戏和 PCL，避免 jar 被占用。

**设置页**可以：切主题、改日志 / 暂存 / 导出目录、调并发数、填 User-Agent 联系方式、开关「只匹配正式版」。

### 迁移结果七态

| 状态 | 含义 | 你该做什么 |
| --- | --- | --- |
| 可迁移 | 已匹配到目标版本，会自动下载 | 等它下完 |
| 已存在 | 目标 mods 里已有同一项目，默认跳过 | 想覆盖就勾上（旧文件会改名 `.bak`） |
| 无适配 | 项目在 Modrinth，但没有目标 MC 版本 + 加载器的版本 | 等作者适配 |
| 本地构建 | 文件名带 `-local` / `-snapshot` / 没版本号，是整合包作者本地编译的 | 找整合包作者要 |
| 未知来源 | 哈希在 Modrinth 查不到（CurseForge 独占 / 私有修改版） | 手动搜索下载 |
| 加载器不符 | jar 声明的加载器与目标加载器不一致（多半是放错目录） | 把源目录里的文件挪对位置 |
| 失败 | 网络 / 校验 / 写盘失败，报告里有具体原因 | 看原因重试 |

### 常见问题

- **提示「Modrinth 尚未收录该游戏版本」**：新版本号刚发布、Modrinth 还没收录，过几天再试 —— 这不是 MOD 的问题。
- **显示「无适配」一片**：先确认上面的提示是不是「未收录」；如果两边加载器不一致，也只能导出名单。
- **被 SmartScreen 拦**：见上面的说明，未签名必然会被拦。
- **下到一半断网**：取消或失败都不会留下半成品（暂存目录会清理），重跑即可，已写入的会自动算「已存在」。
- **想复原某次迁移**：写盘前冲突的旧文件都在原地改名成了 `.bak`，改回原名即可。

### 日志与配置

| 内容 | 位置（可在设置里改） |
| --- | --- |
| 日志 | `%LOCALAPPDATA%\MCModMigrator\logs\mcmodmigrator-yyyyMMdd.log` |
| 设置 | `%LOCALAPPDATA%\MCModMigrator\settings.json` |
| 下载暂存 | `%LOCALAPPDATA%\MCModMigrator\staging\`（启动时清理残留） |
| 导出目录 | `%LOCALAPPDATA%\MCModMigrator\exports\` |

界面里首页 / 设置 / 报告窗口都有「打开日志文件夹」按钮。

---

## 打包 / 发布

三种模式一个脚本，详见 [docs/打包方案.md](docs/打包方案.md)：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File publish.ps1                  # 单文件（默认）
powershell -NoProfile -ExecutionPolicy Bypass -File publish.ps1 -Mode folder      # 自包含文件夹（非单文件）
powershell -NoProfile -ExecutionPolicy Bypass -File publish.ps1 -Mode framework   # 框架依赖（非单文件，0.7 MB）
```

产物在 `publish\`、`publish-folder\`、`publish-framework\`，同时自动压成 `dist\MCModMigrator-1.0.0-<mode>-win-x64.zip`（含 `使用说明.txt`）。

**绝对不要加 `-p:PublishTrimmed=true`** —— WPF 的 XAML 靠反射找类型，裁剪后启动即崩。
`-Mode folder` 与 `-Mode single` 都快、都不用装运行时；`single` 是一个 62 MB 的 exe，
`folder` 是 132 MB 的文件夹但启动更快、更不容易被杀软启发式误报。

发 1.0 版本的完整步骤见 [docs/打包方案.md](docs/打包方案.md) 的「1.0 发行版怎么打」，
Release 正文草稿见 [docs/RELEASE_NOTES_v1.0.0.md](docs/RELEASE_NOTES_v1.0.0.md)，版本变更见 [CHANGELOG.md](CHANGELOG.md)。

---

## 从源码构建

要求：.NET 10 SDK（`dotnet --list-sdks` 能看到 `10.x`）。

```powershell
dotnet build                        # 整个解决方案
dotnet test                         # 72 项单元测试

dotnet run --project src/MCModMigrator.App     # 跑界面
```

### 命令行（CLI）

适合先验证 Core、或者批量跑（读取只读，`migrate` 才写目标 `mods\`）：

```powershell
dotnet run --project src/MCModMigrator.Cli -- where
dotnet run --project src/MCModMigrator.Cli -- scan   "E:\MC\PCL2\.minecraft"
dotnet run --project src/MCModMigrator.Cli -- list   "E:\MC\PCL2\.minecraft" "<版本名>"
dotnet run --project src/MCModMigrator.Cli -- export "E:\MC\PCL2\.minecraft" "<版本名>" [输出目录]
dotnet run --project src/MCModMigrator.Cli -- plan   "E:\MC\PCL2\.minecraft" <源版本> <目标版本>
dotnet run --project src/MCModMigrator.Cli -- migrate "E:\MC\PCL2\.minecraft" <源版本> <目标版本> --yes
```

### 诊断开关

```powershell
MCModMigrator.exe --ui-smoke                                   # 只加载三个窗口，不碰文件，确认 exe 能起来
MCModMigrator.exe --screenshot=C:\temp\ui.png --page=home       # 渲染 PNG 核对对比度
# 可选：--page=home|migration|settings  --nav=collapsed|expanded  --theme=light|dark
```

---

## 项目结构

```
src/MCModMigrator.Core/          # 零 UI 依赖，可单测、可被 CLI 复用
├── Minecraft/                   # VersionScanner / LoaderDetector / ModsPathResolver / VersionJsonReader
├── Mods/                        # JarInspector / ModMetadataReader / TomlLite / ModFileNamePrefix
├── Sources/                     # IModSource + ModrinthSource（唯一实现）
├── Migration/                   # MigrationPlanner / MigrationExecutor / MigrationReport
├── Storage/                     # 设置、名单读写、计划导出、报告导出、程序目录
├── Logging/                     # 文件日志（只用 Logging.Abstractions，自己实现工厂）
└── Util/                        # FileHash（sha1）

src/MCModMigrator.App/           # WPF 界面（MVVM Toolkit）
├── Views/                       # MainWindow / HomeView / MigrationView / SettingsView / PlanWindow / ReportWindow
├── ViewModels/                  # MainViewModel / PlanViewModel / ReportViewModel / NavigationItem / ThemeOption
├── Converters/                  # 图标字节→ImageSource、状态不透明度、可见性转换
├── Services/                    # AppServices / AppInfo / AppTheme
├── Assets/app.ico               # 应用图标（tools/make-icon.ps1 生成）
└── app.manifest                 # 高 DPI / 长路径

src/MCModMigrator.Cli/           # 命令行模式
tests/MCModMigrator.Core.Tests/  # xUnit（72 项）
docs/                            # 使用说明.txt / 打包方案.md / RELEASE_NOTES / images
tools/make-icon.ps1              # 生成 app.ico
publish.ps1                      # 打包脚本（single / folder / framework）
```

依赖只有两个第三方包：`CommunityToolkit.Mvvm`（App）、`Microsoft.Extensions.Logging.Abstractions`（Core）。

---

## 关键实现点

| 点 | 做法 |
| --- | --- |
| 加载器判定 | 版本 json 的 `libraries[].name`（group + artifact **完全匹配**）+ `arguments.game` 的 `--fml.*Version` + `mainClass` 兜底；顺序 NeoForge → Quilt → Forge → Fabric |
| MC 版本号 | `clientVersion` → `launcher.minecraftVersion` → `inheritsFrom` 父版本 → json 的 `id` → 取不到就让用户手选；**绝不从文件夹名推断** |
| MOD 识别 | jar 的 **sha1 反查 Modrinth**，文件名只作兜底 |
| 一步匹配 | `POST /version_files/update`；没返回的 hash 就是「无适配」 |
| 状态七态 | 分类统计，各带原因；不混成「下载失败」 |
| 依赖 | `required` 依赖递归补齐（上限 3 层，去重） |
| 写盘 | 下载到暂存目录 → 校验 sha1 → `File.Move` 提交；取消/失败清理暂存 |
| 限速 | 读 `X-Ratelimit-Remaining` / `X-Ratelimit-Reset`，剩余 < 20 就睡；429 读 `Retry-After` |
| 超时 | `HttpClient.Timeout = 无限`，每次请求各自 `CancelAfter`（API 100 秒 / 下载 10 分钟） |
| 单文件 | 不 Trim；`IncludeNativeLibrariesForSelfExtract` 把 WPF 原生库也塞进 exe |
| 主题 | `ThemeMode="System"` + 代码切换（.NET 10 已不再报 WPF0001）；窗口必须显式设 `Background`，否则深色下白底白字 |

### 实测修正（和最初方案不一致的地方）

1. **NeoForge 1.21.1 的版本 json 没有 `net.neoforged:neoforge`**，只有 `net.neoforged.fancymodloader:loader`，真正的版本号在 `--fml.neoForgeVersion` 参数里 —— 只按库坐标匹配会把 NeoForge 判成原版。
2. **Forge 1.20.1 的版本 json 也没有 `net.minecraftforge:forge`**，只有 `net.minecraftforge:fmlloader:1.20.1-47.4.20`；而 `net.minecraftforge:forgespi:7.0.1` 用前缀包含判断会被当成 Forge 本体（版本号读成 7.0.1）—— 改成按 artifact 精确匹配。
3. **版本目录可能没有 json**（如整合包安装残缺）：不丢弃，照样列出并提示手动指定 MC 版本。
4. **大文件下载曾被 `HttpClient.Timeout` 掐断并误报「已取消」**：改成每次操作各自的超时，并单独归类为下载失败。
5. **WPF 不支持 `ResourceDictionary.ThemeDictionaries`**：自定义配色只能走主题自带的键；被主题模板写死的强调色（如滑块）直接换控件。

---

## 数据与隐私

- 只访问 `https://api.modrinth.com` 与 `cdn.modrinth.com`；
- 请求带 `User-Agent: MCModMigrator/1.0.0 (联系方式)`，联系方式可在设置页填写；
- 不收集、不上传任何本地数据；所有设置 / 日志 / 暂存在 `%LOCALAPPDATA%\MCModMigrator\`。

## 免责与许可

个人项目，与 Mojang / Microsoft / Modrinth / PCL 均无关联。使用本工具迁移 MOD 请遵守对应 MOD 的许可与 Modrinth 的使用条款。

仓库暂未附加开源许可证文件；如需开源请自行添加（如 MIT）。
