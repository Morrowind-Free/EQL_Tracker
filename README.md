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
    <a href="https://afdian.com/a/morrowind-free"><img src="https://img.shields.io/badge/Sponsor-Afdian-946CE6?style=flat-square" alt="Sponsor on Afdian" /></a>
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

# Run headless UI smoke test (verifies Dark/Light theme & accent swap, MainWindow, MiniMapWindow, SettingsWindow, GuideWindow, and DonateWindow)
src\EQLTracker.App\bin\Release\net8.0-windows\EQL_Tracker.exe --smoke-test

# Regenerate all 14 bilingual documentation screenshots (docs/images/*.png)
pwsh -File scripts/generate-screenshots.ps1

# Package portable ZIP (exe + offline HTML manuals + docs + SHA-256 checksums) into dist/
pwsh -File scripts/publish.ps1
```

## Illustrated User Guides

- **[User Guide (English)](docs/USER_GUIDE.en.md)** — Complete player manual with annotated screenshots & compass diagrams.
- **[使用说明书 (简体中文)](docs/USER_GUIDE.zh-CN.md)** — 图文并茂的中文玩家说明书。

### Feature Snapshots

<details>
<summary>Preview: EPIC / Races / BiS Guide &amp; Unified Settings</summary>

![EPIC, Races and BiS Guide Overview](docs/images/guide-annotated-en.png)

![Unified Settings and Cache Sync Overview](docs/images/settings-annotated-en.png)

</details>

## Key Features

- **Automatic Memory Discovery & Self-Healing**: Scans `eqgame.exe` PE sections (`.text`, `.rdata`, `.data`) via x64 instruction signatures with a live-memory fallback locator, caches resolved offsets per client SHA-256, locates `EQWorldData` for Raid/Instance canonical map lookup, and validates every frame (`WorldFrameValidator` + `AutoRelocationMonitor`) to auto-relocate on corruption.
- **Strictly Read-Only**: Opens `eqgame.exe` exclusively with `PROCESS_VM_READ | PROCESS_QUERY_INFORMATION` (`0x0410`)—never writes memory, injects DLLs, or sends simulated input.
- **Target Tracking & Per-Zone Presets**:
  - Track targets by clicking rows, clicking mini-map markers, quick-tracking from search, selecting targets from the EPIC/Race/BiS guide, or adding comma-separated rules (`Exact` or `Contains` mode; normalizes `#`/`*` prefixes, backticks/curly apostrophes, underscores, and trailing digits) even before a mob spawns.
  - Rules and multi-source annotations (Manual, EPIC, Race, BiS, PH) are automatically saved and restored per zone/instance (`ZoneTrackPresets`), including pre-zone rules queued before entering a zone.
  - Plays a chime when a tracked target transitions from absent to present.
- **EPIC / Races / BiS Guide & Local Wiki Cache**:
  - Independent non-activating guide window (`[EPIC]`, `[Races]`, `[BiS]`) with per-class BiS ranking (`Kunark Lv55` / `Classic Lv50`), independent EPIC vs. BiS 16-class filters, race & multi-slot filters, multi-NPC Epic step chips, placeholder (PH) quick-track chips, `/way` & `/say` chips, and a shortcut to the external EPIC Route Planner (`eql-epic-atlas`).
  - Polite, rate-limited GZip cache (`eqlegendstools.com` & `eqlwiki.com/api.php`) powering unified non-activating **Live Telemetry + EQL Wiki Hover Cards** (`WikiHoverCardService`) and row context menus (`Open EQL Wiki`, `Track / Untrack`, `Copy /way`, `Copy Name`).
  - Built-in **Version & Auto-Update** via GitHub Releases with main-window update banner, optional mirror boost (with automatic fallback), strict HTTPS allowlisting, mandatory dual SHA-256 verification (ZIP + extracted executable), and one-click portable replacement in Settings.
- **Live Spawn List**: Filter by kind (`NPC` / `Player` / `Pet`), level range, distance range, contain/exclude text, or tracked-only; sort by distance, level, or name; drag to reorder/resize columns; toggle display vs. internal names.
- **Standalone Mini-Map**: Renders EverQuest `maps/*.txt` geometry and labels across map packs (`Default`, `Brewall`, `Good`, etc.) with zoom, pan, auto-center, optional all-spawn dots, anti-crowding label clustering (`Smart Cluster ×N`, `Nearest Only`, `Compact All`), hover peek, and click-to-track markers.
- **Overlay Ergonomics & Unified Settings**: Non-activating focus behavior (keeps `eqgame.exe` active except when typing in inputs), collapsible mini pill bar, Dark/Light themes with 8 accent presets + custom `#RRGGBB` HEX and opacity (`35%–98%`), `en-US` / `zh-CN` UI, adaptive polling intervals, multi-client PID switcher, and system tray integration.

## Solution Layout

```text
EQL_Tracker.sln
├── src/
│   ├── EQLTracker.Core/          # Framework-free core logic (net8.0)
│   │   ├── Config/               # AppSettings, SettingsStore, FileStorage
│   │   ├── Data/                 # BisRankingEngine, Epic/Race/BiS parsers, EqlWikiClient, CacheStore, SyncService, ZoneIdentity
│   │   ├── Localization/         # Bilingual (zh-CN / en-US) strings and direction phrases
│   │   ├── Map/                  # EverQuest maps/*.txt parser, pack discovery, MiniMapLabelLayout
│   │   ├── Memory/               # PE32+ parser, signature & fallback locators, SnapshotReader, WorldFrameValidator, OffsetCache
│   │   ├── Tracking/             # DirectionMath, NameMatcher, TrackSet, FilterSortEngine, RefreshScheduler
│   │   └── UI/                   # ThemePalettes (Dark/Light + accents) and WindowPlacementMath
│   └── EQLTracker.App/           # WPF overlay application (net8.0-windows)
│       ├── Platform/             # Win32ProcessMemory, OverlayFocusBehavior, TrayIconManager, ElevationHelper, ChimePlayer
│       └── UI/                   # MainWindow, MiniMapWindow, MiniMapCanvas, GuideWindow, SettingsWindow, DonateWindow, WikiHoverCardService
├── tests/
│   └── EQLTracker.Tests/         # xUnit test suite
├── tools/
│   └── DocScreenshots/           # Off-screen WPF documentation screenshot generator
├── docs/                         # Bilingual illustrated user manuals & visual assets
└── scripts/                      # Icon, screenshot, offline HTML manual, and ZIP release scripts
```

## Runtime Data

User settings, per-build offset cache, optional game-data cache, and error logs are stored under `%LOCALAPPDATA%\EQL_Tracker\`:

- `settings.json` — UI preferences, filters, column layout, and per-zone track presets (`ZoneTrackPresets`)
- `offsets-cache.json` — Auto-located memory offsets keyed by `eqgame.exe` SHA-256
- `cache/` — GZip-compressed EPIC (`epic.json.gz`), Race (`races.json.gz`), Zone Index (`zones-index.json.gz`), per-zone BiS (`zones/*.json.gz`), and Wiki summary cache (`manifest.json`, `wiki-entities.json.gz`)
- `error.log` — Unhandled exception log

## Contributing & Security

- Read [CONTRIBUTING.md](CONTRIBUTING.md) for development guidelines, testing, and regenerating documentation screenshots.
- Read [SECURITY.md](SECURITY.md) for our strictly read-only architecture guarantees and vulnerability reporting policy.
- See [CHANGELOG.md](CHANGELOG.md) for release history.

## Support

If EQL Tracker improves your *EverQuest Legends* experience, you can support ongoing maintenance on [Afdian](https://afdian.com/a/morrowind-free).

## License

[MIT](LICENSE)
