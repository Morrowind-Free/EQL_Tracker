# Changelog

All notable changes to **EQL Tracker** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.0.1] - 2026-12-20

### Fixed
- **Raid / Group Instance Mini-Map Display**: Locate `EQWorldData` and `CurrentZoneId` (`OffWorldData` / `OffZoneId`, with `SpawnZoneId` fallback) to resolve the client's canonical map shortname (`MapZoneFile`) just like `eqgame.exe`'s own map loader, and add multi-candidate fallback resolution in `EqMapLoader` (e.g., `veeshan_eqlraidgroup` → `veeshan`, `permafrosteql` → `permafrost`) while preserving separate per-zone tracking presets.

### Improved
- **Automatic Memory Re-location on Data Corruption**: Added per-frame `WorldFrameValidator` (validating player header/names/coords, vitals, level distribution, zone strings, and spawn linked-list walk health via `SpawnWalkStats`) and `AutoRelocationMonitor` (3-frame corrupt / 12-frame stuck-incomplete thresholds, source-aware cache-vs-signature recovery, exponential cooldown backoff, and deferred `OffsetCache` persistence until first valid frame). Bumped offset cache `SchemaVersion` to `2`.

### 修复与改进（简体中文摘要）
- **修复 raid / 副本小地图无法显示**：新增 `EQWorldData` 与 `CurrentZoneId` 内存定位读取客户端权威地图名，并在 `EqMapLoader` 增加多候选回退（如 `veeshan_eqlraidgroup` → `veeshan`、`permafrosteql` → `permafrost`），同时保留原有按区域/副本区分的追踪预设。
- **确定感知数据错乱时自动重新内存定位**：新增逐帧数据完整性校验（`WorldFrameValidator` + `SpawnWalkStats`）与防抖退避重定位监控（`AutoRelocationMonitor`），过滤错乱帧不推送到界面，首次有效帧后再落盘偏移缓存，并将缓存 Schema 升级为 `v2`。

## [1.0.0] - 2026-12-12

### Added
- **Strictly Read-Only Process Reader**: Attaches to `eqgame.exe` using `PROCESS_VM_READ | PROCESS_QUERY_INFORMATION` (`0x0410`) with multi-client PID selector and optional Administrator relaunch prompt.
- **Automatic Memory Discovery**: PE32+ section scanner + x64 signature locator + runtime fallback locator, cached per client SHA-256 in `offsets-cache.json`.
- **Live Spawn Overlay**: Real-time 8-sector + 3D elevation direction math, distance/level/name sorting, kind & range filters, customizable GridView columns, Display/Internal name toggle, and non-activating overlay focus behavior.
- **Target Tracking & Per-Zone Presets**: Click-to-track rows/markers, `+ Track` drawer with comma-separated rules (`Exact` and `Contains` modes), pre-spawn camping, pre-zone queue merge, presence chime, and per-zone persistence in `settings.json`.
- **Standalone Real-Time Mini-Map**: Renders EverQuest `maps/*.txt` geometry and labels with automatic map pack discovery (`Default`, `Brewall`, `Good`, etc.), zoom/pan, auto-center, leader line, and click-to-track markers.
- **Bilingual & Themed UI**: Instant `zh-CN` / `en-US` localization, Dark / Light palettes with `35%–98%` opacity slider, collapsible mini pill bar, adaptive refresh scheduler, and system tray integration.
- **Open-Source Packaging & Documentation**: Bilingual illustrated user manuals (`docs/USER_GUIDE.en.md`, `docs/USER_GUIDE.zh-CN.md`), offline HTML manual generator (`scripts/build-manuals.ps1`), reproducible WPF screenshot generator (`tools/DocScreenshots`), portable ZIP release packager (`scripts/publish.ps1`), and GitHub Actions CI/CD workflows.

### 新增（简体中文摘要）
- **严格只读内存读取**：仅使用 `0x0410` 只读权限读取 `eqgame.exe`，支持多开 PID 切换与管理员重启提示。
- **全自动偏移定位**：PE 特征扫描 + 运行时回退扫描 + 按客户端 SHA-256 自动缓存。
- **实时雷达悬浮窗与目标蹲守**：八方位 + 三维高度差计算、精准/包含双模式跟踪、按区域自动记忆、提示音、不抢游戏焦点交互。
- **独立实时小地图**：支持 `Default` / `Brewall` / `Good` 等地图包、滚轮缩放、拖拽平移、自动居中与点击跟踪。
- **中英双语与开源发布套件**：中英双语图文说明书、离线 HTML 说明书、便携版 ZIP 一键打包与 GitHub Actions CI/CD。
