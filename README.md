<p align="right">
  <strong>English</strong> &nbsp;|&nbsp;
  <a href="README.zh-CN.md">简体中文</a>
</p>

<div align="center">
  <img src="docs/images/logo.svg" alt="EQL Tracker Logo" width="88" height="88" />
  <h1>EQL Tracker</h1>
  <p><strong>A lightweight, strictly read-only WPF radar overlay and real-time mini-map for EverQuest Legends</strong></p>
  <p>
    <img src="https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square" alt=".NET 8.0" />
    <img src="https://img.shields.io/badge/Platform-Windows%20x64-0078D6?style=flat-square" alt="Windows x64" />
    <img src="https://img.shields.io/badge/Memory-Strictly%20Read--Only-34D399?style=flat-square" alt="Strictly Read-Only" />
    <img src="https://img.shields.io/badge/UI-EN%20%2F%20%E7%AE%80%E4%BD%93%E4%B8%AD%E6%96%87-F0B849?style=flat-square" alt="Bilingual UI" />
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-blue?style=flat-square" alt="MIT License" /></a>
  </p>
</div>

---

![EQL Tracker Main Overlay and Mini-Map Preview](docs/images/hero-en.png)

## Getting Started

### Option 1: Download Pre-Built ZIP Archive (Recommended for Players)

No .NET installation is required. Download the portable archive from **Releases**, extract it, and run:

1. Download `EQL_Tracker-vX.Y.Z-win-x64.zip` from the Releases page (with `SHA256SUMS.txt` for verification).
2. Extract the archive to any folder—inside you will find:
   - `EQL_Tracker.exe` — Self-contained single-file executable
   - `User_Guide.html` / `使用说明书.html` — Offline illustrated user manuals
   - `docs/` — Markdown documentation & diagrams
   - `LICENSE`, `CHANGELOG.md`, `README.txt`
3. Double-click `EQL_Tracker.exe` and launch **EverQuest Legends** (`eqgame.exe`).

### Option 2: Build from Source

Requires **Windows 10 / 11 (x64)** and **.NET 8 SDK**.

```powershell
# Build Release
dotnet build EQL_Tracker.sln -c Release

# Run unit tests
dotnet test EQL_Tracker.sln -c Release

# Run the overlay app
dotnet run --project src/EQLTracker.App/EQLTracker.App.csproj -c Release

# Run headless UI smoke test (verifies theme swap, MainWindow, and MiniMapWindow layout)
src\EQLTracker.App\bin\Release\net8.0-windows\EQL_Tracker.exe --smoke-test

# Package portable ZIP (exe + offline HTML manuals + docs + SHA-256 checksums) into dist/
pwsh -File scripts/publish.ps1
```

## Illustrated User Guides

- **[User Guide (English)](docs/USER_GUIDE.en.md)** — Complete player manual with annotated screenshots & compass diagrams.
- **[使用说明书 (简体中文)](docs/USER_GUIDE.zh-CN.md)** — 图文并茂的中文玩家说明书。

## Key Features

- **Automatic Memory Discovery**: Scans `eqgame.exe` PE sections (`.text`, `.rdata`, `.data`) via x64 instruction signatures with a live-memory fallback locator, caching resolved offsets per client build SHA-256.
- **Strictly Read-Only**: Opens `eqgame.exe` exclusively with `PROCESS_VM_READ | PROCESS_QUERY_INFORMATION` (`0x0410`)—never writes memory, injects DLLs, or sends simulated input.
- **Target Tracking & Per-Zone Presets**:
  - Track targets by clicking rows, clicking mini-map markers, quick-tracking from search, or adding comma-separated rules (`Exact` or `Contains` mode) even before a mob spawns.
  - Rules are automatically saved and restored per zone, including pre-zone rules queued before entering a zone.
  - Plays a chime when a tracked target transitions from absent to present.
- **Live Spawn List**: Filter by kind (`NPC` / `Player` / `Pet`), level range, distance range, contain/exclude text, or tracked-only; sort by distance, level, or name; drag to reorder/resize columns; toggle display vs. internal names.
- **Standalone Mini-Map**: Renders EverQuest `maps/*.txt` geometry and labels across map packs (`Default`, `Brewall`, `Good`, etc.) with zoom, pan, auto-center, optional all-spawn dots, and click-to-track markers.
- **Overlay Ergonomics**: Non-activating focus behavior (keeps `eqgame.exe` active except when typing in inputs), collapsible mini-bar, Dark/Light themes with adjustable opacity, `en-US` / `zh-CN` UI, adaptive polling intervals, multi-client PID switcher, and system tray integration.

## Solution Layout

```text
EQL_Tracker.sln
├── src/
│   ├── EQLTracker.Core/          # Framework-free core logic (net8.0)
│   │   ├── Config/               # AppSettings, SettingsStore, FileStorage
│   │   ├── Localization/         # Bilingual (zh-CN / en-US) strings and direction phrases
│   │   ├── Map/                  # EverQuest maps/*.txt parser and pack discovery
│   │   ├── Memory/               # PE32+ parser, signature & fallback locators, SnapshotReader, OffsetCache
│   │   ├── Tracking/             # DirectionMath, NameMatcher, TrackSet, FilterSortEngine, RefreshScheduler
│   │   └── UI/                   # ThemePalettes (Dark / Light color tokens)
│   └── EQLTracker.App/           # WPF overlay application (net8.0-windows)
│       ├── Platform/             # Win32ProcessMemory, OverlayFocusBehavior, TrayIconManager, ElevationHelper
│       └── UI/                   # MainWindow, MiniMapWindow, MiniMapCanvas, TrackerListView, ViewModels, Themes
├── tests/
│   └── EQLTracker.Tests/         # xUnit test suite
├── tools/
│   └── DocScreenshots/           # Off-screen WPF documentation screenshot generator
├── docs/                         # Bilingual illustrated user manuals & visual assets
└── scripts/                      # Icon, screenshot, offline HTML manual, and ZIP release scripts
```

## Runtime Data

User settings, per-build offset cache, and error logs are stored under `%LOCALAPPDATA%\EQL_Tracker\`:

- `settings.json` — UI preferences, filters, column layout, and per-zone track presets
- `offsets-cache.json` — Auto-located memory offsets keyed by `eqgame.exe` SHA-256
- `error.log` — Unhandled exception log

## Contributing & Security

- Read [CONTRIBUTING.md](CONTRIBUTING.md) for development guidelines, testing, and regenerating documentation screenshots.
- Read [SECURITY.md](SECURITY.md) for our strictly read-only architecture guarantees and vulnerability reporting policy.
- See [CHANGELOG.md](CHANGELOG.md) for release history.

## License

[MIT](LICENSE)
