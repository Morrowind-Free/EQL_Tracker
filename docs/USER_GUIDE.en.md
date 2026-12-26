<p align="right">
  <a href="../README.md">Back to README</a> &nbsp;|&nbsp;
  <a href="USER_GUIDE.zh-CN.md">简体中文</a> &nbsp;|&nbsp;
  <strong>English</strong>
</p>

<div align="center">
  <img src="images/logo.svg" alt="EQL Tracker Logo" width="76" height="76" />
  <h1>EQL Tracker User Guide</h1>
  <p>A player-friendly manual for the strictly read-only radar overlay &amp; real-time mini-map for <strong>EverQuest Legends</strong></p>
</div>

---

## Table of Contents

- [1. Overview & Safety Guarantee](#1-overview--safety-guarantee)
- [2. Installation & Quick Start](#2-installation--quick-start)
  - [Option A: Download the Pre-Built ZIP Archive (Recommended)](#option-a-download-the-pre-built-zip-archive-recommended)
  - [Option B: Build from Source (For Developers)](#option-b-build-from-source-for-developers)
  - [First Launch & Connection Status](#first-launch--connection-status)
- [3. Interface Panorama](#3-interface-panorama)
- [4. Target Tracking & Per-Zone Auto-Memory](#4-target-tracking--per-zone-auto-memory)
- [5. Filtering, Sorting & Custom Columns](#5-filtering-sorting--custom-columns)
- [6. Understanding Directions & 3D Elevation](#6-understanding-directions--3d-elevation)
- [7. EPIC / Races / BiS Guide & EQL Wiki Hover Cards](#7-epic--races--bis-guide--eql-wiki-hover-cards)
- [8. Standalone Real-Time Mini-Map](#8-standalone-real-time-mini-map)
- [9. Overlay Ergonomics, Settings, Multi-Client & System Tray](#9-overlay-ergonomics-settings-multi-client--system-tray)
- [10. Configuration Files & Backup](#10-configuration-files--backup)
- [11. Troubleshooting & FAQ](#11-troubleshooting--faq)

---

## 1. Overview & Safety Guarantee

**EQL Tracker** is a lightweight desktop companion built for **EverQuest Legends** ([everquestlegends.com](https://www.everquestlegends.com)). It combines a **live spawn overlay** and a **standalone real-time mini-map**, with instant **English / 简体中文** and **Dark / Light** theme switching.

![EQL Tracker Main Overlay and Mini-Map Preview](images/hero-en.png)

> [!IMPORTANT]
> **Strictly Read-Only Guarantee**:
> - EQL Tracker opens `eqgame.exe` exclusively with `PROCESS_VM_READ | PROCESS_QUERY_INFORMATION` (`0x0410`).
> - It **never** writes to game memory, **never** injects DLLs, and **never** sends simulated keystrokes or mouse macros.
> - Optional game-data cache sync only performs polite, rate-limited HTTPS `GET` requests to `eqlegendstools.com` and `eqlwiki.com/api.php` (configurable in Settings), with zero telemetry and zero game-server traffic.

### Highlights

- **Zero-Config Auto-Discovery & Self-Healing**: Scans `eqgame.exe` PE sections, caches resolved offsets by client SHA-256 hash, resolves Raid/Instance canonical map names via `EQWorldData`, and validates every frame to auto-relocate if client memory shifts.
- **Pre-Spawn Camping & Per-Zone Memory**: Queue target names (`Exact` or `Contains`, `#`/`*` prefix insensitive) before a mob spawns, get an optional chime on spawn, and persist rules per zone/instance.
- **EPIC / Races / BiS Guide & Wiki Hover Cards**: Built-in quest & endgame BiS browser with per-class scoring (`Kunark Lv55` / `Classic Lv50`), placeholder (PH) tracking chips, `/way` & `/say` chips, and unified Live Telemetry + EQL Wiki hover cards.
- **Map Pack Support & Anti-Crowding**: Automatically discovers `Default`, `Brewall`, `Good`, and other map packs in your EQ `maps/` folder, with smart label clustering (`×N`) and hover peek.
- **Non-Activating Overlay**: Clicking rows, toggles, guide checkboxes, or dragging windows keeps `eqgame.exe` focused so movement and combat are never interrupted.

---

## 2. Installation & Quick Start

### Option A: Download the Pre-Built ZIP Archive (Recommended)

No .NET runtime installation is required—the release archive is completely self-contained:

1. Download the latest `EQL_Tracker-vX.Y.Z-win-x64.zip` from the GitHub Releases page.
2. *(Optional)* Verify the archive against `SHA256SUMS.txt` on the same release page.
3. **Extract the entire ZIP** to a normal folder (for example `D:\Tools\EQL_Tracker\`):
   - `EQL_Tracker.exe` — Self-contained single-file executable
   - `User_Guide.html` / `使用说明书.html` — Offline illustrated manuals (open in any browser)
   - `docs/` — Markdown docs and diagrams
   - `LICENSE` / `CHANGELOG.md` / `README.txt`
4. Double-click `EQL_Tracker.exe` and launch `eqgame.exe` (in either order).

> [!TIP]
> Avoid placing the folder inside `C:\Program Files\` so Windows UAC never blocks normal file access. All user settings are stored cleanly in `%LOCALAPPDATA%\EQL_Tracker\`.

### Option B: Build from Source (For Developers)

Requirements: **Windows 10 / 11 (x64)** and **.NET 8 SDK**.

```powershell
# 1. Clone the repository
git clone https://github.com/Morrowind-Free/EQL_Tracker.git
cd EQL_Tracker

# 2. Build Release and run the full unit test suite
dotnet build EQL_Tracker.sln -c Release
dotnet test EQL_Tracker.sln -c Release

# 3. Launch directly
dotnet run --project src/EQLTracker.App/EQLTracker.App.csproj -c Release

# 4. Package portable ZIP with offline HTML manuals & SHA-256 checksums into dist/
pwsh -File scripts/publish.ps1
```

### First Launch & Connection Status

Look at the **status dot** next to the title in the top-left corner:

| Dot Color | Meaning | What to Do |
| :--- | :--- | :--- |
| 🟡 **Amber** | Waiting for `eqgame.exe` / Locating memory / Waiting to enter world | Wait a moment; spawns appear automatically once your character finishes zoning |
| 🟢 **Green** | Connected and reading live world telemetry | Everything is ready |
| 🔴 **Red** | Access denied (`eqgame.exe` is elevated) or auto-locate failed | Click **Relaunch as Admin**, or log into the world and click **Retry Locate** |

---

## 3. Interface Panorama

![Main Overlay Anatomy](images/ui-annotated-en.png)

### Header Action Icons (Area ①)

| Icon | Feature | Action |
| :--- | :--- | :--- |
| 🗺️ | **Mini-Map** | Open or close the standalone real-time mini-map window |
| 🔔 | **Chime** | Enable or mute the sound alert when a tracked target spawns |
| 📌 | **Always on Top** | Keep the overlay pinned above the game window |
| ⚙️ | **Settings** | Open the Settings window (Theme, Accent Color, Language, Opacity, Refresh & Cache Sync) |
| ❤️ | **Donate** | Open the Support / Donate window with WeChat, Alipay & Afdian options (can be hidden in Settings) |
| ▲ / ▼ | **Collapse / Expand** | Fold into a compact single-line mini pill (or **double-click** the header) |
| ✕ | **Close** | Exit EQL Tracker and flush settings & zone presets |

### Main Areas (Areas ② – ⑦)

- **② Zone, Character & Vitals Card**: Displays a **Public**, **Instance**, or **Raid** badge, current zone name, character name & level, a click-to-copy `/way Y, X, Z` coordinate button (with a `Copied!` toast), and live **HP / MP** bars (hover for exact numbers).
- **③ Tracked Targets & Waiting Card**: Appears whenever you have active rules. Matched targets show live direction, distance, name, optional EPIC/Race/BiS notes underneath, Wiki link, quick **Copy `/way`**, and **Untrack** buttons. Unspawned rules wait neatly underneath as `Waiting: <name>` pills.
- **④ Guide Linkage, Search, `+ Track` & Name Mode**: Quick buttons for **`EPIC`**, **`Races`**, and **`BiS`** (showing zone counts and `★` tracked counts), instant substring search with a quick `+ Track "<query>"` button when the list is empty, `+ Track` drawer toggle, **Display / Internal** name switch, and **Advanced Filter** button.
- **⑤ Kind Chips & Sort Strip**: Toggle **NPC**, **Player**, **Pet**, and **Tracked**-only; sort by **Dist**, **Lv**, or **Name** (ascending/descending); and enable **Pin ★** to keep tracked targets at the top.
- **⑥ Live Spawn List**: Tracked rows get a highlighted accent bar, filled star, and optional guide note; colored dots indicate NPC (red), Player (blue), and Pet (green). **Click any row** to track or untrack it, or **right-click** for `Open EQL Wiki`, `Track / Untrack`, `Copy /way`, and `Copy Name`.
- **⑦ Footer, Re-locate & Resize**: Shows `Listed X / Total Y`, a manual **Re-locate** refresh icon, and a bottom-right drag grip for resizing.

---

## 4. Target Tracking & Per-Zone Auto-Memory

![Target Tracking and Advanced Filters](images/track-and-filter-en.png)

### Four Ways to Track a Target

1. **Click a List Row**: Left-click any row in the spawn list to toggle tracking.
2. **Click on the Mini-Map**: Click any spawn dot or tracked marker directly on the mini-map.
3. **Quick-Track from Search**: Type a name in the search box and click the `+` icon inside the box (or `+ Track "<query>"` when no spawns match).
4. **Use the `+ Track` Drawer (Best for Pre-Spawn Camping)**:
   - Click **`+ Track`** to expand the drawer (Area ① above).
   - Enter one or more **comma-separated** names (e.g. `Quillmane, Broon`) and press <kbd>Enter</kbd> or click **Add**.

### Exact vs. Contains Matching (Area ②)

| Match Mode | Example Rule | Matches | When to Use |
| :--- | :--- | :--- | :--- |
| **Exact (Default)** | `a lion` | `a lion`, `a_lion01`, `#a lion`, `A Lion 02` (normalizes `#`/`*` prefixes, backticks/apostrophes, underscores, and trailing digits) | Specific named or quest spawns—**will NOT false-match `a lioness`** |
| **Contains** | `cyclops` | `a cyclops`, `a_cyclops03`, `ancient cyclops` | Broad family camping or partial names (shown with a `~` prefix) |

### Per-Zone Auto-Memory & Chime

- **Per-Zone Presets**: Every rule you add in a zone (e.g., `southkarana`) is saved automatically and restored the next time you zone back in.
- **Pre-Zone Queue**: Rules added before entering the world automatically merge into the first zone you enter.
- **Presence Chime**: When a tracked rule transitions from absent (0 hits) to present (≥1 hit), a crisp chime plays once (toggleable via 🔔).

---

## 5. Filtering, Sorting & Custom Columns

- **Display vs. Internal Names**: Switch between clean game display names (`a centaur charger`) and raw internal identifiers (`a_centaur_charger01`).
- **Advanced Filter Drawer** (funnel icon; shows an accent dot when active, Area ③):
  - **Exclude**: Hide unwanted spawns by keyword (e.g., `rat`).
  - **Level Range**: Filter by minimum/maximum level (`0–255`).
  - **Distance Range**: Filter by minimum/maximum 3D distance.
  - Click **Reset** to clear search and all advanced filters at once.
- **Custom Columns, Hover Cards & Context Menu**:
  - Click **Lv**, **Dist**, or **Name** headers to sort, or click again to flip ascending/descending.
  - **Drag column headers** to reorder columns and **drag dividers** to resize widths—layout changes persist automatically.
  - Hover over any row (or tracked card entry) for a unified non-activating **Live Telemetry + EQL Wiki Hover Card** showing `InternalName`, type, `Spawn ID`, level, `HP%`, exact `Y, X, Z` coordinates, tracking annotations, and cached Wiki stats/respawn/PH/notable drops (with an on-demand **Fetch Wiki** button if not yet cached).
  - Right-click any spawn row for quick actions: **Open EQL Wiki**, **Track / Untrack**, **Copy `/way`**, and **Copy Name**.

---

## 6. Understanding Directions & 3D Elevation

All directions are calculated **relative to your character's current facing**, so you can turn directly toward a target without mental compass math:

![8-Sector Relative Heading and 3D Elevation](images/direction-compass-en.svg)

- **8 Horizontal Sectors**: Divided into `45°` wedges around your facing: **Ahead ↑**, **Ahead-R ↗**, **Right →**, **Back-R ↘**, **Behind ↓**, **Back-L ↙**, **Left ←**, **Ahead-L ↖**.
- **3D Vertical Elevation**: When the vertical angle exceeds `22.5°`, `↑` or `↓` is appended (e.g. `Ahead-R ↑`). If a target is directly overhead or underfoot (`planar < 1.0`), it shows **Directly Above ⬆** or **Directly Below ⬇**.

---

## 7. EPIC / Races / BiS Guide & EQL Wiki Hover Cards

Click **`EPIC`**, **`Races`**, or **`BiS`** above the search bar to open the non-activating **EQL Quest & BiS Guide** window. Each button dynamically displays the number of entries in your current zone (plus `★N` if any are tracked).

![EPIC / Races / BiS Guide & BiS Ranking](images/guide-annotated-en.png)

- **① Mode Tabs (`EPIC` / `Races` / `BiS`)**: Switch freely between class Epic chains, 16 race unlock routes, and ranked BiS item drops.
- **② Zone Context & Cache Controls**: Automatically detects your current zone. Toggle **`All Zones`** to search across the entire world, click **`Sync Zone`** to fetch live data for the current zone, or click **`Clear Tab`** to clear tracks created from that tab.
- **③ Route Planner & Independent 16-Class Filter**: On the **EPIC** tab, click **`Route Planner`** to open the external multi-class planner (`eql-epic-atlas`), and use the 16-class chips to filter Epic steps (persisted independently in `GuideEpicSelectedClasses`). On the **Races** tab, filter across all 16 race unlock quests.
- **④ Interactive Cards, Multi-NPC, `+ PH` & Command Chips**: Check any entry to add annotated tracking (e.g. `[EPIC·MAG]`, `[BiS]`), click secondary NPC chips on multi-NPC Epic steps or **`+ PH: <name>`** chips to track placeholders directly, click item chips or entity titles to inspect/open EQL Wiki pages, or click **`/way`** / **`/say`** chips to copy commands.
- **⑤ BiS Era, `BiS Only` & Grouping**: On the **BiS** tab, switch between **`Kunark Lv55`** (default, retains evergreen Classic gear) and **`Classic Lv50`** scoring eras, toggle **`BiS Only`**, and switch between **`By Mob`** and **`By Item`** layouts.
- **⑥ Independent BiS Class Filter & Multi-Slot Dropdown**: Filter **BiS** independently across 16 classes (`GuideBisSelectedClasses`) and narrow by equipment slot (including multi-slot items).
- **Local Wiki Cache & On-Demand Fetch**: When **Background cache sync** is enabled in Settings, EQL Tracker politely warms local GZip caches in the background (prioritizing your current zone and endgame zones) and enriches hover cards with **Fetch Wiki** on-demand fallback.

---

## 8. Standalone Real-Time Mini-Map

Click the 🗺️ icon in the header—or right-click the system tray icon and choose **Toggle Mini-Map**—to open the standalone mini-map window.

![Standalone Mini-Map Annotated](images/minimap-annotated-en.png)

### Automatic Map Pack Discovery (Area ①)

EQL Tracker resolves both standard zones and Raid/Group instances (`EQWorldData` + multi-candidate fallback) and reads `<GameDir>\maps\` automatically:
- Base zone files (`<zone>.txt`, `_1.txt`, `_2.txt`, `_3.txt`) appear as **`Default`**.
- Installed packs such as **`Brewall`** or **`Good`** in subfolders (`maps\Brewall\`) appear in the pack dropdown automatically, falling back to `Default` if a zone file is missing.

### Anti-Crowding Label Modes & Hover Peek

In **Settings**, you can choose how tracked target labels render on the mini-map (`Smart Cluster`, `Nearest Only`, or `Compact All`) and adjust label font size (`8.5 – 12`). In `Smart Cluster`, nearby identically named targets collapse into a single `×N` badge with 8-slot collision avoidance, while hovering any dot shows an instant **Hover Peek** card.

### 3D Dungeon Z-Filter & Temporary Waypoints

- **Height Band Filtering (`Z`)**: Click **`Z`** in the mini-map header to reveal the `±ΔZ` range slider (`±5 – ±200`, default `±30`). Map lines and labels on your current elevation stay crisp while other dungeon floors fade for context. Tracked targets remain visible across all floors with `▲` / `▼` elevation badges.
- **Right-Click Waypoints & `/way` Copy**: Right-click any point or spawn on the map to **Copy `/way Y, X, Z`** or **Set Waypoint Here**, placing a cyan diamond pin with a dashed leader line and live direction/distance/ΔZ readout (cleared automatically on disconnect or zone change).

### Map Legend & Controls

| Symbol | Meaning |
| :--- | :--- |
| 🟢 **Green Arrow** | Your position and live facing direction |
| 🟡 **Gold Halo + Dashed Line** | Nearest tracked target and leader line from your character |
| 💠 **Cyan Diamond + Dashed Line** | Temporary user-placed waypoint pin and navigation leader line |
| 🔴 **Red Marker + Pill** | Other matched tracked targets with name & distance |
| 🔴 / 🔵 / 🟢 **Small Dots** | All filtered spawns when **All** is enabled (NPC / Player / Pet) |

| Mouse Gesture | Action |
| :--- | :--- |
| **Mouse Wheel** | Smooth zoom centered on cursor (`0.2x – 20x`) |
| **Left-Drag** | Pan the map freely (automatically pauses **Center** follow) |
| **Left-Click Dot** | Track or untrack that spawn |
| **Right-Click Map / Dot** | Open context menu to set/clear waypoint, copy `/way`, or track/untrack |
| **Double-Click Map** | Re-enable **Center** and snap back to your character |
| **Bottom-Right Grip** | Resize the mini-map window |

---

## 9. Overlay Ergonomics, Settings, Multi-Client & System Tray

![Dark Theme, Light Theme and Collapsed Mini Pill](images/themes-and-minibar-en.png)

- **Non-Activating Focus**: Clicking buttons, rows, or dragging any overlay window never steals focus from `eqgame.exe`. Focus activates only when clicking inside a text box or dropdown, and pressing <kbd>Enter</kbd> or <kbd>Esc</kbd> returns focus to the game.
- **Collapsed Mini Pill & Adaptive Polling**: Double-click the header (or click ▲) to fold into a compact single-line pill showing your zone and nearest tracked target. When collapsed with no tracked targets (with **Pause when collapsed** enabled), polling automatically pauses to save CPU.

![Unified Settings Overview](images/settings-annotated-en.png)

- **Unified Settings Window (⚙️, Areas ① – ⑤)**:
  - **① Theme & Bilingual UI**: Switch **Dark** / **Light** themes and **English** / **简体中文** instantly.
  - **② Accents, Opacity & Donate**: Choose from **8 accent presets** (`Default`, `Gold`, `Sky`, `Emerald`, `Violet`, `Crimson`, `Amber`, `Teal`) or enter a custom `#RRGGBB` hex color, adjust background opacity (`35% – 98%`), and show/hide the top-bar Donate popover button.
  - **③ Telemetry, Re-locate & Polling**: View current PID / client build / offset source (`pe-sig`, `cache`, or `fallback`), run **Re-locate Memory**, and configure **Adaptive refresh** and **Pause when collapsed**.
  - **④ Mini-Map Label Controls**: Choose `Smart Cluster` (`×N` clustering), `Nearest Only`, or `Compact All`, and adjust label font size (`8.5 – 12`).
  - **⑤ Local Cache & Wiki Sync**: Toggle **Background cache sync**, inspect cache size & entry counts, or trigger **Full Sync**, **Current Zone**, **EPIC Only**, **Races Only**, **BiS Only**, **Wiki Details**, **Cancel**, or **Clear Cache**.
  - **⑥ Version & Auto-Update**: Toggle **Check for updates on startup**, choose the download source (**GitHub Direct**, **Mirror Boost** with automatic fallback, or **Custom HTTPS Mirror**), check GitHub Releases manually, skip a version, or click **Download & Update** to verify dual SHA-256 checksums and upgrade seamlessly (new versions also show a quick notification banner at the top of the main window).
- **Multi-Client Switcher**: When multiple `eqgame.exe` instances are running, a **PID dropdown** appears in the header so you can switch clients cleanly.
- **System Tray Menu**: Double-click the tray icon to show/hide the overlay, or right-click for **Show / Hide**, **Toggle Mini-Map**, **Toggle Light / Dark**, **Re-locate Memory**, **Reset Window Position**, and **Exit**.

---

## 10. Configuration Files & Backup

All user data is stored under:

```text
%LOCALAPPDATA%\EQL_Tracker\
├── settings.json       # Language, theme, accent, opacity, window geometry, column layout, guide filters, and ZoneTrackPresets
├── offsets-cache.json  # Auto-located memory offsets (Schema v2) keyed by eqgame.exe SHA-256
├── cache/              # Optional GZip local cache
│   ├── manifest.json         # Cache manifest (Schema v4) & sync timestamps
│   ├── epic.json.gz          # Class Epic steps
│   ├── races.json.gz         # 16 race unlock routes
│   ├── zones-index.json.gz   # Canonical zone metadata & era flags
│   ├── wiki-entities.json.gz # Cached NPC & Item Wiki summaries
│   └── zones/*.json.gz       # Per-zone BiS drop tables
└── error.log           # Unhandled exception log (created only if an error occurs)
```

> [!TIP]
> Back up `settings.json` before moving to a new PC to keep all your per-zone tracking presets and layout preferences.

---

## 11. Troubleshooting & FAQ

1. **"Administrator Permission Needed" appears?**
   - `eqgame.exe` is running elevated. Click **Relaunch as Admin** on the status card (still strictly read-only).
2. **"Automatic Memory Locate Failed" after a game patch?**
   - Make sure a character is **logged into the world** (not on character select), then click **Retry Locate** or the footer refresh icon to trigger the live-memory fallback locator.
3. **"No map file found for this zone" on the mini-map?**
   - Verify `<GameDir>\maps\<zone>.txt` exists, or switch the map pack dropdown between `Default` and `Brewall`.
4. **Window dragged off-screen?**
   - Right-click the system tray icon and choose **Reset Window Position**.
5. **Windows SmartScreen warning on first launch?**
   - Community-built binaries are not EV-signed. Verify the **SHA-256** checksum published on the GitHub Releases page (`Get-FileHash EQL_Tracker.exe -Algorithm SHA256`), or build directly from source with the .NET 8 SDK.
