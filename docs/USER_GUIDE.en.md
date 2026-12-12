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
- [7. Standalone Real-Time Mini-Map](#7-standalone-real-time-mini-map)
- [8. Overlay Ergonomics, Themes, Multi-Client & System Tray](#8-overlay-ergonomics-themes-multi-client--system-tray)
- [9. Configuration Files & Backup](#9-configuration-files--backup)
- [10. Troubleshooting & FAQ](#10-troubleshooting--faq)

---

## 1. Overview & Safety Guarantee

**EQL Tracker** is a lightweight desktop companion built for **EverQuest Legends** ([everquestlegends.com](https://www.everquestlegends.com)). It combines a **live spawn overlay** and a **standalone real-time mini-map**, with instant **English / 简体中文** and **Dark / Light** theme switching.

![EQL Tracker Main Overlay and Mini-Map Preview](images/hero-en.png)

> [!IMPORTANT]
> **Strictly Read-Only Guarantee**:
> - EQL Tracker opens `eqgame.exe` exclusively with `PROCESS_VM_READ | PROCESS_QUERY_INFORMATION` (`0x0410`).
> - It **never** writes to game memory, **never** injects DLLs, **never** sends simulated keystrokes or mouse macros, and **never** makes external network connections.

### Highlights

- **Zero-Config Auto-Discovery**: Scans `eqgame.exe` PE sections and caches resolved offsets by client SHA-256 hash—no manual offset hunting required.
- **Pre-Spawn Camping**: Queue target names (Exact or Contains) even before a named mob spawns; an optional chime alerts you the moment it appears.
- **Per-Zone Auto-Memory**: Tracking rules are automatically saved per zone and restored whenever you return.
- **Map Pack Support**: Automatically discovers `Default`, `Brewall`, `Good`, and other map packs in your EQ `maps/` folder.
- **Non-Activating Overlay**: Clicking rows, toggles, or dragging the overlay keeps `eqgame.exe` focused so movement and combat are never interrupted.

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
| ☀️ / 🌙 | **Theme** | Switch between Dark (default) and Light themes |
| **中 / EN** | **Language** | Toggle English and Simplified Chinese UI instantly |
| 🔔 | **Chime** | Enable or mute the sound alert when a tracked target spawns |
| 🎚️ | **Opacity** | Open the background opacity slider (`35% – 98%`) |
| 📌 | **Always on Top** | Keep the overlay pinned above the game window |
| ▲ / ▼ | **Collapse / Expand** | Fold into a compact single-line mini pill (or **double-click** the header) |
| ✕ | **Close** | Exit EQL Tracker and flush settings & zone presets |

### Main Areas (Areas ② – ⑦)

- **② Zone, Character & Vitals Card**: Displays a **Public** or **Instance** badge, current zone name, character name & level, a click-to-copy `/loc` coordinate button (with a `Copied!` toast), and live **HP / MP** bars (hover for exact numbers).
- **③ Tracked Targets & Waiting Card**: Appears whenever you have active rules. Matched targets show live direction, distance, name, quick **Copy Loc**, and **Untrack** buttons. Unspawned rules wait neatly underneath as `Waiting: <name>` pills.
- **④ Search, `+ Track` & Name Mode**: Instant substring filter with a quick `+ Track "<query>"` button when the list is empty, `+ Track` drawer toggle, **Display / Internal** name switch, and **Advanced Filter** button.
- **⑤ Kind Chips & Sort Strip**: Toggle **NPC**, **Player**, **Pet**, and **Tracked**-only; sort by **Dist**, **Lv**, or **Name** (ascending/descending); and enable **Pin ★** to keep tracked targets at the top.
- **⑥ Live Spawn List**: Tracked rows get a highlighted accent bar and filled star; colored dots indicate NPC (red), Player (blue), and Pet (green). **Click any row** to track or untrack it.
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
| **Exact (Default)** | `a lion` | `a lion`, `a_lion01`, `A Lion 02` (case, underscore, and trailing-digit insensitive) | Specific named or quest spawns—**will NOT false-match `a lioness`** |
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
- **Custom Columns & Tooltips**:
  - Click **Lv**, **Dir**, **Dist**, or **Name** headers to sort, or click again to flip ascending/descending.
  - **Drag column headers** to reorder columns and **drag dividers** to resize widths—layout changes persist automatically.
  - Hover over any row for a detailed tooltip showing `DisplayName (InternalName)`, type, `Spawn ID`, level, `HP%`, and exact `Y, X, Z` coordinates.

---

## 6. Understanding Directions & 3D Elevation

All directions are calculated **relative to your character's current facing**, so you can turn directly toward a target without mental compass math:

![8-Sector Relative Heading and 3D Elevation](images/direction-compass-en.svg)

- **8 Horizontal Sectors**: Divided into `45°` wedges around your facing: **Ahead ↑**, **Ahead-R ↗**, **Right →**, **Back-R ↘**, **Behind ↓**, **Back-L ↙**, **Left ←**, **Ahead-L ↖**.
- **3D Vertical Elevation**: When the vertical angle exceeds `22.5°`, `↑` or `↓` is appended (e.g. `Ahead-R ↑`). If a target is directly overhead or underfoot (`planar < 1.0`), it shows **Directly Above ⬆** or **Directly Below ⬇**.

---

## 7. Standalone Real-Time Mini-Map

Click the 🗺️ icon in the header—or right-click the system tray icon and choose **Toggle Mini-Map**—to open the standalone mini-map window.

![Standalone Mini-Map Annotated](images/minimap-annotated-en.png)

### Automatic Map Pack Discovery (Area ①)

EQL Tracker reads `<GameDir>\maps\` automatically:
- Base zone files (`<zone>.txt`, `_1.txt`, `_2.txt`, `_3.txt`) appear as **`Default`**.
- Installed packs such as **`Brewall`** or **`Good`** in subfolders (`maps\Brewall\`) appear in the pack dropdown automatically, falling back to `Default` if a zone file is missing.

### Map Legend & Controls

| Symbol | Meaning |
| :--- | :--- |
| 🟢 **Green Arrow** | Your position and live facing direction |
| 🟡 **Gold Halo + Dashed Line** | Nearest tracked target and leader line from your character |
| 🔴 **Red Marker + Pill** | Other matched tracked targets with name & distance |
| 🔴 / 🔵 / 🟢 **Small Dots** | All filtered spawns when **All** is enabled (NPC / Player / Pet) |

| Mouse Gesture | Action |
| :--- | :--- |
| **Mouse Wheel** | Smooth zoom centered on cursor (`0.2x – 20x`) |
| **Left-Drag** | Pan the map freely (automatically pauses **Center** follow) |
| **Left-Click Dot** | Track or untrack that spawn |
| **Double-Click Map** | Re-enable **Center** and snap back to your character |
| **Bottom-Right Grip** | Resize the mini-map window |

---

## 8. Overlay Ergonomics, Themes, Multi-Client & System Tray

![Dark Theme, Light Theme and Collapsed Mini Pill](images/themes-and-minibar-en.png)

- **Non-Activating Focus**: Clicking buttons, rows, or dragging the overlay never steals focus from `eqgame.exe`. Focus activates only when clicking inside a text box or dropdown, and pressing <kbd>Enter</kbd> or <kbd>Esc</kbd> returns focus to the game.
- **Collapsed Mini Pill & Adaptive Polling**: Double-click the header (or click ▲) to fold into a compact single-line pill showing your zone and nearest tracked target. When collapsed with no tracked targets, polling automatically pauses to save CPU.
- **Themes & Opacity**: Switch between **Dark** and **Light** palettes and adjust opacity from `35%` to `98%`.
- **Multi-Client Switcher**: When multiple `eqgame.exe` instances are running, a **PID dropdown** appears in the header so you can switch clients cleanly.
- **System Tray Menu**: Double-click the tray icon to show/hide the overlay, or right-click for **Show / Hide**, **Toggle Mini-Map**, **Toggle Light / Dark**, **Re-locate Memory**, **Reset Window Position**, and **Exit**.

---

## 9. Configuration Files & Backup

All user data is stored under:

```text
%LOCALAPPDATA%\EQL_Tracker\
├── settings.json       # Language, theme, opacity, window geometry, column layout, and ZoneTrackPresets
├── offsets-cache.json  # Auto-located memory offsets keyed by eqgame.exe SHA-256
└── error.log           # Unhandled exception log (created only if an error occurs)
```

> [!TIP]
> Back up `settings.json` before moving to a new PC to keep all your per-zone tracking presets and layout preferences.

---

## 10. Troubleshooting & FAQ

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
