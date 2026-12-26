<p align="right">
  <a href="README.md">English</a> &nbsp;|&nbsp;
  <strong>简体中文</strong>
</p>

<div align="center">
  <img src="docs/images/logo.svg" alt="EQL Tracker Logo" width="88" height="88" />
  <h1>EQL Tracker</h1>
  <p><strong>面向《EverQuest Legends》玩家的轻量级只读 WPF 雷达悬浮窗与实时小地图</strong></p>
  <p>
    <img src="https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square" alt=".NET 8.0" />
    <img src="https://img.shields.io/badge/Platform-Windows%20x64-0078D6?style=flat-square" alt="Windows x64" />
    <img src="https://img.shields.io/badge/Memory-Strictly%20Read--Only-34D399?style=flat-square" alt="严格只读" />
    <img src="https://img.shields.io/badge/UI-%E7%AE%80%E4%BD%93%E4%B8%AD%E6%96%87%20%2F%20EN-F0B849?style=flat-square" alt="中英双语" />
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-blue?style=flat-square" alt="MIT License" /></a>
    <a href="https://afdian.com/a/morrowind-free"><img src="https://img.shields.io/badge/%E8%B5%9E%E5%8A%A9-%E7%88%B1%E5%8F%91%E7%94%B5-946CE6?style=flat-square" alt="在爱发电支持作者" /></a>
  </p>
</div>

---

![EQL Tracker 主界面与独立小地图预览](docs/images/hero-zh.png)

## 快速开始

### 方式一：直接下载压缩包（推荐玩家使用）

无需安装 .NET 运行库，下载即可使用：

1. 前往 **Releases** 页面下载最新的 `EQL_Tracker-vX.Y.Z-win-x64.zip`（附带 `SHA256SUMS.txt` 校验文件）。
2. 将压缩包完整解压到任意目录，内含：
   - `EQL_Tracker.exe` —— 独立单文件可执行程序
   - `使用说明书.html` / `User_Guide.html` —— 离线版图文说明书（浏览器打开）
   - `docs/` —— Markdown 文档与图片资源
   - `LICENSE`、`CHANGELOG.md`、`README.txt`
3. 双击运行 `EQL_Tracker.exe`，启动 **EverQuest Legends**（`eqgame.exe`）即可自动连接。

### 方式二：从源码自行编译

系统要求：**Windows 10 / 11 (x64)** 与 **.NET 8 SDK**。

```powershell
# 编译 Release 版本
dotnet build EQL_Tracker.sln -c Release

# 运行全部单元测试
dotnet test EQL_Tracker.sln -c Release

# 直接启动程序
dotnet run --project src/EQLTracker.App/EQLTracker.App.csproj -c Release

# 运行无头 UI 冒烟测试（验证主题/强调色切换、主窗口、小地图、设置、Guide 与捐赠子窗口）
src\EQLTracker.App\bin\Release\net8.0-windows\EQL_Tracker.exe --smoke-test

# 重新生成全部 14 张中英双语文档插图（docs/images/*.png）
pwsh -File scripts/generate-screenshots.ps1

# 打包便携版 ZIP（含独立 exe、离线 HTML 说明书、文档与 SHA-256 校验，输出到 dist/）
pwsh -File scripts/publish.ps1
```

## 图文使用说明书

- **[使用说明书（简体中文）](docs/USER_GUIDE.zh-CN.md)** —— 面向玩家的完整图文指南，包含功能分区注解、联动指南、蹲守技巧与方位罗盘图解。
- **[User Guide (English)](docs/USER_GUIDE.en.md)** —— Complete illustrated player manual in English.

### 核心模块图览

<details>
<summary>展开预览：EPIC / 种族 / BiS 联动窗与统一设置面板</summary>

![EPIC / 种族 / BiS 联动窗功能图解](docs/images/guide-annotated-zh.png)

![统一设置与本地缓存同步图解](docs/images/settings-annotated-zh.png)

</details>

## 核心特性

- **全自动内存定位与自愈校验**：通过 x64 指令特征扫描 `eqgame.exe` PE 段（`.text`、`.rdata`、`.data`），并配备运行时回退扫描器与按客户端 SHA-256 偏移缓存；自动读取 `EQWorldData` 识别 Raid/副本权威地图名，并通过逐帧校验（`WorldFrameValidator` + `AutoRelocationMonitor`）在异常时自动重定位。
- **严格只读安全承诺**：仅使用 `PROCESS_VM_READ | PROCESS_QUERY_INFORMATION`（`0x0410`）打开游戏进程——绝不写内存、绝不注入 DLL、绝不发送模拟按键。
- **目标蹲守与按区域/副本记忆**：
  - 支持点击列表行、点击小地图点位、搜索快捷添加、在 EPIC/种族/BiS 联动窗一键勾选，或通过 `+ 跟踪` 抽屉批量添加逗号分隔规则（支持 **精准** / **包含** 模式，自动规范化 `#`/`*` 前缀、反引号/弯引号、下划线与末尾数字），未刷出也可提前蹲守。
  - 每个区域/副本（Normal vs. Raid）的跟踪规则与多来源注释（手动、EPIC、种族、BiS、PH）自动保存与恢复，进区前队列也会自动合并。
  - 目标从「未刷出」变为「刷出」时自动播放提示音。
- **EPIC / 种族 / BiS 毕业装联动与 Wiki 悬停面板**：
  - 独立非激活联动窗（`[EPIC]`、`[种族]`、`[BiS]`），内置 `Kunark 55级` / `旧大陆 50级` 分职业 BiS 评分、EPIC 与 BiS 独立 16 职业过滤、种族与多槽位过滤、多 NPC 史诗步骤一键跟踪芯片、占位怪（PH）快捷跟踪与 `/way`、`/say` 快捷复制，并提供外部 EPIC 路线规划器（`eql-epic-atlas`）入口。
  - 内置基于 GitHub Releases 的**版本检查与自动更新**（支持主窗口新版提醒横幅、官方直连 / 镜像加速自动回退、严格 HTTPS 白名单 + ZIP/EXE 双重 SHA-256 校验 + 一键替换重启）。
  - 礼貌限速的本地 GZip 缓存（`eqlegendstools.com` 与 `eqlwiki.com/api.php`），为列表与联动条目提供集成了实时遥测与 Wiki 属性/刷新时间/PH/掉落的悬停详情卡片（`WikiHoverCardService`）与右键菜单。
- **实时刷怪列表**：按类型（怪/NPC、玩家、宠）、等级区间、距离区间、包含/排除关键词筛选；支持按距离/等级/名字排序；可拖拽调整列顺序与列宽；一键切换界面名与内部名。
- **独立实时小地图**：解析游戏 `maps/*.txt` 地形线与地标，自动发现 `Default`、`Brewall`、`Good` 等地图包，支持滚轮缩放、拖拽平移、自动居中、全目标点位、同名怪防重叠聚合（`智能防重叠 ×N` / `同名仅标最近` / `精简小字全显`）、悬停显名与点击跟踪。
- **悬浮窗人体工学与统一设置**：点击按钮与列表不抢游戏焦点（仅输入框激活，按 `Enter`/`Esc` 自动归还焦点）；支持收起成迷你栏、深/浅色主题、8 套强调色与自定义 HEX 配色、透明度调节（`35%–98%`）、中英双语切换、自适应刷新率、多开 PID 切换及系统托盘集成。

## 项目结构

```text
EQL_Tracker.sln
├── src/
│   ├── EQLTracker.Core/          # 无 UI 框架依赖的核心逻辑 (net8.0)
│   │   ├── Config/               # AppSettings、SettingsStore、FileStorage
│   │   ├── Data/                 # BisRankingEngine、EPIC/种族/BiS 解析器、EqlWikiClient、CacheStore、SyncService、ZoneIdentity
│   │   ├── Localization/         # 中英双语词条与方位描述
│   │   ├── Map/                  # EverQuest maps/*.txt 解析、地图包发现、MiniMapLabelLayout
│   │   ├── Memory/               # PE32+ 解析、特征与回退定位器、SnapshotReader、WorldFrameValidator、OffsetCache
│   │   ├── Tracking/             # DirectionMath、NameMatcher、TrackSet、FilterSortEngine、RefreshScheduler
│   │   └── UI/                   # ThemePalettes（主题与强调色令牌）、WindowPlacementMath
│   └── EQLTracker.App/           # WPF 悬浮窗桌面程序 (net8.0-windows)
│       ├── Platform/             # Win32ProcessMemory、OverlayFocusBehavior、TrayIconManager、ElevationHelper、ChimePlayer
│       └── UI/                   # MainWindow、MiniMapWindow、MiniMapCanvas、GuideWindow、SettingsWindow、DonateWindow、WikiHoverCardService
├── tests/
│   └── EQLTracker.Tests/         # xUnit 单元测试套件
├── tools/
│   └── DocScreenshots/           # 离线 WPF 文档截图生成器
├── docs/                         # 中英双语图文说明书与矢量图解
└── scripts/                      # 图标生成、截图生成、离线 HTML 说明书与 ZIP 发布打包脚本
```

## 运行时数据

用户设置、客户端偏移缓存、可选游戏数据缓存与错误日志均保存在 `%LOCALAPPDATA%\EQL_Tracker\`：

- `settings.json` —— 界面偏好、筛选条件、列布局与各区域跟踪预设（`ZoneTrackPresets`）
- `offsets-cache.json` —— 按 `eqgame.exe` SHA-256 缓存的自动定位偏移
- `cache/` —— GZip 压缩的 EPIC（`epic.json.gz`）、种族（`races.json.gz`）、区域索引（`zones-index.json.gz`）、分区域 BiS（`zones/*.json.gz`）及 Wiki 摘要缓存（`manifest.json`、`wiki-entities.json.gz`）
- `error.log` —— 未捕获异常日志

## 参与贡献与安全政策

- 开发者请参阅 [CONTRIBUTING.md](CONTRIBUTING.md) 了解架构规范、测试方法与截图更新流程。
- 安全承诺与漏洞反馈请参阅 [SECURITY.md](SECURITY.md)。
- 版本变更记录请参阅 [CHANGELOG.md](CHANGELOG.md)。

## 支持作者

如果 EQL Tracker 对你的《EverQuest Legends》游戏体验有所帮助，欢迎前往 [爱发电主页（afdian.com/a/morrowind-free）](https://afdian.com/a/morrowind-free) 支持项目持续维护（支持微信与支付宝）。

## 开源协议

[MIT](LICENSE)
