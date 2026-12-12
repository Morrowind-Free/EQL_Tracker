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

# 运行无头 UI 冒烟测试（验证主题切换、主窗口与小地图布局）
src\EQLTracker.App\bin\Release\net8.0-windows\EQL_Tracker.exe --smoke-test

# 打包便携版 ZIP（含独立 exe、离线 HTML 说明书、文档与 SHA-256 校验，输出到 dist/）
pwsh -File scripts/publish.ps1
```

## 图文使用说明书

- **[使用说明书（简体中文）](docs/USER_GUIDE.zh-CN.md)** —— 面向玩家的完整图文指南，包含功能分区注解、蹲守技巧与方位罗盘图解。
- **[User Guide (English)](docs/USER_GUIDE.en.md)** —— Complete illustrated player manual in English.

## 核心特性

- **全自动内存定位**：通过 x64 指令特征扫描 `eqgame.exe` PE 段（`.text`、`.rdata`、`.data`），并配备运行时回退扫描器，按客户端 SHA-256 哈希自动缓存偏移。
- **严格只读安全承诺**：仅使用 `PROCESS_VM_READ | PROCESS_QUERY_INFORMATION`（`0x0410`）打开游戏进程——绝不写内存、绝不注入 DLL、绝不发送模拟按键。
- **目标蹲守与按区域记忆**：
  - 支持点击列表行、点击小地图点位、搜索快捷添加、以及通过 `+ 跟踪` 抽屉批量添加逗号分隔规则（支持 **精准** / **包含** 两种模式），未刷出也可提前蹲守。
  - 每个地图区域（Zone）的跟踪规则自动保存与恢复，进区前队列也会自动合并。
  - 目标从「未刷出」变为「刷出」时自动播放提示音。
- **实时刷怪列表**：按类型（怪/NPC、玩家、宠）、等级区间、距离区间、包含/排除关键词筛选；支持按距离/等级/名字排序；可拖拽调整列顺序与列宽；一键切换界面名与内部名。
- **独立实时小地图**：解析游戏 `maps/*.txt` 地形线与地标，自动发现 `Default`、`Brewall`、`Good` 等地图包，支持滚轮缩放、拖拽平移、自动居中、全目标点位与点击跟踪。
- **悬浮窗人体工学**：点击按钮与列表不抢游戏焦点（仅输入框激活，按 `Enter`/`Esc` 自动归还焦点）；支持收起成迷你栏、深/浅色主题与透明度调节（`35%–98%`）、多开 PID 切换及系统托盘集成。

## 项目结构

```text
EQL_Tracker.sln
├── src/
│   ├── EQLTracker.Core/          # 无 UI 框架依赖的核心逻辑 (net8.0)
│   │   ├── Config/               # AppSettings、SettingsStore、FileStorage
│   │   ├── Localization/         # 中英双语词条与方位描述
│   │   ├── Map/                  # EverQuest maps/*.txt 解析与地图包发现
│   │   ├── Memory/               # PE32+ 解析、特征与回退定位器、SnapshotReader、OffsetCache
│   │   ├── Tracking/             # DirectionMath、NameMatcher、TrackSet、FilterSortEngine、RefreshScheduler
│   │   └── UI/                   # ThemePalettes（深色 / 浅色配色令牌）
│   └── EQLTracker.App/           # WPF 悬浮窗桌面程序 (net8.0-windows)
│       ├── Platform/             # Win32ProcessMemory、OverlayFocusBehavior、TrayIconManager、ElevationHelper
│       └── UI/                   # MainWindow、MiniMapWindow、MiniMapCanvas、TrackerListView、ViewModels、Themes
├── tests/
│   └── EQLTracker.Tests/         # xUnit 单元测试套件
├── tools/
│   └── DocScreenshots/           # 离线 WPF 文档截图生成器
├── docs/                         # 中英双语图文说明书与矢量图解
└── scripts/                      # 图标生成、截图生成、离线 HTML 说明书与 ZIP 发布打包脚本
```

## 运行时数据

用户设置、客户端偏移缓存与错误日志均保存在 `%LOCALAPPDATA%\EQL_Tracker\`：

- `settings.json` —— 界面偏好、筛选条件、列布局与各区域跟踪预设（`ZoneTrackPresets`）
- `offsets-cache.json` —— 按 `eqgame.exe` SHA-256 缓存的自动定位偏移
- `error.log` —— 未捕获异常日志

## 参与贡献与安全政策

- 开发者请参阅 [CONTRIBUTING.md](CONTRIBUTING.md) 了解架构规范、测试方法与截图更新流程。
- 安全承诺与漏洞反馈请参阅 [SECURITY.md](SECURITY.md)。
- 版本变更记录请参阅 [CHANGELOG.md](CHANGELOG.md)。

## 开源协议

[MIT](LICENSE)
