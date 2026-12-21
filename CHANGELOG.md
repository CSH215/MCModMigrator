# Changelog

本文件记录每个版本的变化。格式参考 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)，版本号用语义化版本。

## [1.0.0] - 2026-12-21

第一个正式版本。

### Added
- 扫描 `.minecraft\versions\*`，读版本 json 判定加载器（Fabric / NeoForge / Forge / Quilt / 原版）与 MC 版本号，支持 `inheritsFrom` 继承与无 json 的残缺版本。
- 读取 `mods\*.jar`：SHA-1、元数据（`fabric.mod.json` / `neoforge.mods.toml` / `mods.toml` / `mcmod.info` / `quilt.mod.json`）、图标。
- Modrinth 一步匹配（`POST /version_files/update`）+ 二次反查（`POST /version_files`）区分「无适配」和「未知来源」。
- 七态分类：`ready / no-adaptation / local-build / unknown-source / loader-mismatch / already-present / failed`。
- required 依赖递归补齐（最多 3 层）。
- 计划确认窗口：列出目标文件清单，可逐项勾选/取消、全选/只选可迁移、导出计划。
- 并发下载（1~16，默认 8）→ 暂存目录 → SHA-1 校验 → `File.Move` 原子写入；冲突旧文件改名 `.bak`；取消清理暂存。
- 写盘前强制确认目标 mods 目录（命中共享目录会额外警告）；保留「手动指定 mods 路径」入口。
- 报告窗口：按状态分组，可导出 txt / csv / json，可打开目标目录与日志目录。
- 名单导出 / 导入（`modlist.json` + `modlist.csv`）。
- 中文名前缀复用：`[钠] xxx.jar` 迁移后保留 `[钠] ` 前缀（`ModFileNamePrefix`）。
- WPF 界面三页：首页（介绍 + 状态 + 快捷入口）、迁移、设置（版本/运行环境、主题切换、可自定义的日志/暂存/导出目录、并发数、User-Agent、匹配策略）。
- 左侧导航可折叠（☰），「设置」固定在侧边栏底部。
- 黑白灰配色，主题支持跟随系统 / 浅色 / 深色；行悬浮与选中统一半透明覆盖色。
- 应用图标（`tools/make-icon.ps1` 生成多尺寸 ICO）。
- 日志写到 `%LOCALAPPDATA%\MCModMigrator\logs\`，设置写到 `settings.json`，启动时自动清理残留暂存。
- 发布脚本 `publish.ps1`：单文件（`single`）/ 自包含文件夹（`folder`）/ 框架依赖（`framework`）三种模式，自动打 zip。
- 诊断开关：`--ui-smoke`（只加载各窗口）、`--screenshot=`（渲染 PNG，可 `--page` / `--nav` / `--theme`）、CLI 子命令（`scan` / `list` / `export` / `plan` / `migrate`）。
- 72 项 xUnit 单测。

### Notes
- 下载源只有 Modrinth；CurseForge 独占 MOD 归「未知来源」。
- 不迁移 config / 存档 / 光影 / 资源包，不解析整合包 zip。
- 发布形态不做 Trim（WPF 不支持裁剪）。
