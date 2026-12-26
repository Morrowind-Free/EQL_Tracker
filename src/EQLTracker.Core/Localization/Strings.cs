using EQLTracker.Core.Memory;
using EQLTracker.Core.Tracking;

namespace EQLTracker.Core.Localization;

public static class Strings
{
    public static bool IsEnglish(string lang) =>
        string.Equals(lang, "en-US", StringComparison.OrdinalIgnoreCase);

    public static string KindLabel(SpawnKind kind, string lang)
    {
        bool en = IsEnglish(lang);
        return kind switch
        {
            SpawnKind.Mob => en ? "NPC" : "怪/NPC",
            SpawnKind.Player => en ? "Player" : "玩家",
            SpawnKind.Pet => en ? "Pet" : "宠",
            _ => "?",
        };
    }

    public static string DirectionPhrase(RelativeDirection dir, string lang)
    {
        bool en = IsEnglish(lang);
        if (dir.Pitch == VerticalPitch.DirectlyAbove) return en ? "Directly Above" : "正上方";
        if (dir.Pitch == VerticalPitch.DirectlyBelow) return en ? "Directly Below" : "正下方";

        string baseDir = (dir.Slice, en) switch
        {
            (DirectionSlice.Ahead, false) => "正前方",
            (DirectionSlice.AheadRight, false) => "右前方",
            (DirectionSlice.Right, false) => "右方",
            (DirectionSlice.BackRight, false) => "右后方",
            (DirectionSlice.Behind, false) => "正后方",
            (DirectionSlice.BackLeft, false) => "左后方",
            (DirectionSlice.Left, false) => "左方",
            (DirectionSlice.AheadLeft, false) => "左前方",
            (DirectionSlice.Ahead, true) => "Ahead",
            (DirectionSlice.AheadRight, true) => "Ahead-R",
            (DirectionSlice.Right, true) => "Right",
            (DirectionSlice.BackRight, true) => "Back-R",
            (DirectionSlice.Behind, true) => "Behind",
            (DirectionSlice.BackLeft, true) => "Back-L",
            (DirectionSlice.Left, true) => "Left",
            (DirectionSlice.AheadLeft, true) => "Ahead-L",
            _ => en ? "Ahead" : "正前方",
        };

        return dir.Pitch switch
        {
            VerticalPitch.Above => en ? $"{baseDir} ↑" : $"{baseDir}上方",
            VerticalPitch.Below => en ? $"{baseDir} ↓" : $"{baseDir}下方",
            _ => baseDir,
        };
    }

    public static (string Title, string Body) StatusText(TrackerConnectionState state, string lang)
    {
        var (titleKey, bodyKey) = state switch
        {
            TrackerConnectionState.WaitingForGame => ("WaitingForGameTitle", "WaitingForGameBody"),
            TrackerConnectionState.AccessDenied => ("AccessDeniedTitle", "AccessDeniedBody"),
            TrackerConnectionState.LocatingMemory => ("LocatingTitle", "LocatingBody"),
            TrackerConnectionState.LocateFailed => ("LocateFailedTitle", "LocateFailedBody"),
            _ => ("WaitingForWorldTitle", "WaitingForWorldBody"),
        };
        return (Get(titleKey, lang), Get(bodyKey, lang));
    }

    public static string Get(string key, string lang)
    {
        bool en = IsEnglish(lang);
        return key switch
        {
            "WaitingForGameTitle" => en ? "Waiting for EverQuest Legends..." : "等待游戏启动...",
            "WaitingForGameBody" => en
                ? "Launch EverQuest Legends (eqgame.exe). The tracker will attach and locate memory automatically."
                : "请启动 EverQuest Legends (eqgame.exe)，程序会自动识别进程并完成内存定位。",
            "AccessDeniedTitle" => en ? "Administrator Permission Needed" : "需要管理员权限读取游戏进程",
            "AccessDeniedBody" => en
                ? "eqgame.exe is running elevated. Relaunch EQL Tracker as Administrator to read its memory (strictly read-only)."
                : "检测到游戏以管理员权限运行。请以管理员身份重启本程序以进行只读内存读取。",
            "RelaunchAdmin" => en ? "Relaunch as Admin" : "以管理员身份重启",
            "LocatingTitle" => en ? "Locating Memory Layout..." : "正在自动定位内存偏移...",
            "LocatingBody" => en
                ? "Scanning eqgame.exe signatures. Results are cached per client build."
                : "正在扫描 eqgame.exe 代码特征，完成后将按版本哈希自动缓存。",
            "WaitingForWorldTitle" => en ? "Waiting for Character & Zone..." : "等待进入游戏世界...",
            "WaitingForWorldBody" => en
                ? "Game detected and offsets ready. Log into a character or finish zoning to display live spawns."
                : "已连接客户端并完成定位。请登录角色或等待读区完成，数据将自动刷新。",
            "LocateFailedTitle" => en ? "Automatic Memory Locate Failed" : "自动内存定位失败",
            "LocateFailedBody" => en
                ? "Could not match client offsets automatically. Log into the world and click Retry."
                : "未能自动匹配当前客户端偏移。请确保角色已进入世界后点击重试。",
            "RetryLocate" => en ? "Retry Locate" : "重试定位",
            "PublicZone" => en ? "Public" : "公共层",
            "InstanceZone" => en ? "Instance" : "私人本",
            "RaidZone" => en ? "Raid" : "Raid本",
            "TrackedHeader" => en ? "Tracking" : "正在跟踪",
            "ClearTracked" => en ? "Clear" : "清空",
            "WaitingSpawn" => en ? "Waiting:" : "等待刷新:",
            "SearchPlaceholder" => en ? "Filter name (contain)..." : "搜索包含名称...",
            "DisplayName" => en ? "Display" : "界面名",
            "InternalName" => en ? "Internal" : "内部名",
            "KindMob" => en ? "NPC" : "怪/NPC",
            "KindPlayer" => en ? "Player" : "玩家",
            "KindPet" => en ? "Pet" : "宠",
            "OnlyTracked" => en ? "Tracked" : "仅跟踪",
            "SortDist" => en ? "Dist" : "距离",
            "SortLevel" => en ? "Lv" : "等级",
            "SortName" => en ? "Name" : "名字",
            "PinnedTop" => en ? "Pin ★" : "置顶",
            "ColLevel" => "Lv",
            "ColDir" => en ? "Dir" : "方向",
            "ColDist" => en ? "Dist" : "距离",
            "ColName" => en ? "Name" : "名称",
            "ColCoords" => en ? "Coords (Y, X, Z)" : "坐标 (Y, X, Z)",
            "ResetFilters" => en ? "Reset" : "重置筛选",
            "LevelRange" => en ? "Level" : "等级",
            "DistRange" => en ? "Distance" : "距离",
            "ExcludeLabel" => en ? "Exclude" : "排除",
            "EmptyList" => en ? "No spawns match the current filters" : "当前筛选条件下没有目标",
            "Copied" => en ? "Copied!" : "已复制!",
            "DegradedNotice" => en ? "Partial offsets (fallback mode)" : "部分偏移使用回退模式",
            "Opacity" => en ? "Opacity" : "透明度",
            "TrayShow" => en ? "Show / Hide" : "显示 / 隐藏",
            "TrayTheme" => en ? "Toggle Light / Dark" : "切换浅色 / 深色主题",
            "TrayRelocate" => en ? "Re-locate Memory" : "重新定位内存",
            "TrayResetPos" => en ? "Reset Window Position" : "重置窗口位置",
            "TrayExit" => en ? "Exit" : "退出",
            // Tooltips
            "TipSound" => en ? "Toggle presence chime" : "提示音开关",
            "TipPin" => en ? "Toggle always on top" : "窗口置顶开关",
            "TipCollapse" => en ? "Collapse / Expand mini bar" : "收起 / 展开迷你栏",
            "TipClose" => en ? "Close EQL Tracker" : "退出程序",
            "TipCopyLoc" => en ? "Click to copy /way command" : "点击复制 /way 导航坐标",
            "TipCopyHitLoc" => en ? "Copy /way command" : "复制 /way 导航",
            "MenuRowWiki" => en ? "Open EQL Wiki" : "在 EQL Wiki 中打开",
            "MenuRowTrack" => en ? "Track / Untrack" : "跟踪 / 取消跟踪",
            "MenuRowCopyWay" => en ? "Copy /way" : "复制 /way 导航",
            "MenuRowCopyName" => en ? "Copy Name" : "复制名称",
            "TipUntrack" => en ? "Stop tracking" : "取消跟踪",
            "TipAdvFilter" => en ? "Advanced filters" : "高级筛选",
            "TipSortDir" => en ? "Toggle ascending / descending" : "切换升序 / 降序",
            "TipPinnedTop" => en ? "Keep tracked targets on top" : "跟踪目标置顶",
            "TipRelocate" => en ? "Re-locate memory offsets" : "重新定位内存偏移",
            "TipResize" => en ? "Drag to resize window" : "拖拽调整窗口大小",
            "TipClearSearch" => en ? "Clear search" : "清空搜索",
            // Mini-Map
            "TipMiniMap" => en ? "Open / close standalone mini-map" : "打开 / 关闭独立实时小地图",
            "MiniMapTitle" => en ? "Mini-Map" : "实时小地图",
            "MiniMapAutoCenter" => en ? "Center" : "居中",
            "MiniMapLabels" => en ? "Labels" : "地标",
            "MiniMapAllSpawns" => en ? "All" : "全目标",
            "MiniMapNoMap" => en ? "No map file found for this zone" : "未找到当前区域的地图文件",
            "MiniMapHint" => en ? "Wheel: Zoom · Drag: Pan · Click: Track · Right-click: Waypoint /way · Dbl-click: Center" : "滚轮缩放 · 拖拽平移 · 左键跟踪 · 右键路径点/way · 双击居中",
            "MiniMapHeightFilter" => en ? "Z" : "层",
            "TipMiniMapHeightFilter" => en ? "Filter multi-floor dungeon map by height (±ΔZ)" : "按玩家高度过滤立体地下城楼层（±ΔZ）",
            "MiniMapHeightBarLabel" => en ? "Z-Filter" : "高度层",
            "TipMiniMapHeightRange" => en ? "Vertical height band around player (±ΔZ)" : "相对玩家当前高度的显示范围（±ΔZ）",
            "MiniMapWaypointDefault" => en ? "Waypoint" : "路径点",
            "MenuMapSetWaypoint" => en ? "Set Waypoint Here" : "在此放置临时路径点",
            "MenuMapSetWaypointFmt" => en ? "Set Waypoint: {0}" : "放置路径点：{0}",
            "MenuMapCopyWay" => en ? "Copy /way" : "复制 /way 坐标",
            "MenuMapCopyWayFmt" => en ? "Copy /way ({0})" : "复制 /way（{0}）",
            "MenuMapTrackSpawn" => en ? "Track / Untrack" : "跟踪 / 取消跟踪",
            "MenuMapCopyWaypointWay" => en ? "Copy Active Waypoint /way" : "复制当前路径点 /way",
            "MenuMapClearWaypoint" => en ? "Clear Waypoint" : "清除临时路径点",
            "TipCopyWaypoint" => en ? "Copy waypoint /way command" : "复制路径点 /way 导航命令",
            "TipClearWaypoint" => en ? "Clear temporary waypoint" : "清除临时路径点",
            "TipMiniMapCenter" => en ? "Auto-center on player" : "自动跟随玩家居中",
            "TipMiniMapLabels" => en ? "Show zone map labels" : "显示地图地标文字",
            "TipMiniMapAll" => en ? "Show all filtered spawns on mini-map" : "在小地图显示所有已过滤目标",
            "TipMiniMapPack" => en ? "Select map pack folder" : "选择地图包目录",
            "TrayMiniMap" => en ? "Toggle Mini-Map" : "显示 / 隐藏小地图",
            "TipCloseMiniMap" => en ? "Close mini-map" : "关闭小地图",
            "PausedBadge" => en ? "Paused" : "已暂停",
            "CollapsedPaused" => en ? "Collapsed · Paused" : "已收起 · 暂停刷新",
            "TrackAddBtn" => en ? "+ Track" : "+ 跟踪",
            "TipTrackAddBtn" => en
                ? "Track target by name (works before spawn, saved per zone)"
                : "按指定名称添加跟踪（未刷出也可蹲守，按区域自动记忆）",
            "TrackAddPlaceholder" => en
                ? "Target name (comma-separated, Enter to add)..."
                : "输入目标名（逗号分隔多个，回车添加）...",
            "TrackMatchExact" => en ? "Exact" : "精准",
            "TrackMatchContains" => en ? "Contains" : "包含",
            "TipTrackMatchExact" => en
                ? "Exact match (case/underscore/trailing-digit insensitive). Click for Contains"
                : "当前：精准匹配（忽略大小写/下划线/尾数字）。点击切换为包含模糊匹配",
            "TipTrackMatchContains" => en
                ? "Contains match (substring). Click for Exact"
                : "当前：包含模糊匹配（名称包含输入即命中）。点击切换为精准匹配",
            "TrackAddConfirm" => en ? "Add" : "添加",
            "QuickTrackFmt" => en ? "+ Track \"{0}\"" : "+ 跟踪 \"{0}\"",
            "TipSearchQuickTrack" => en
                ? "Add search text to tracked targets"
                : "将当前搜索词加入等待跟踪（包含匹配）",
            "WaitingCollapsedFmt" => en ? "Waiting ({0})" : "等待刷新 ({0})",
            "FooterCountFmt" => en ? "Listed {0} / {1}" : "在列 {0} / 总计 {1}",
            // Guide, Settings, Wiki, Donate
            "BtnEpic" => "EPIC",
            "BtnRace" => en ? "Races" : "种族",
            "BtnBis" => "BiS",
            "TipGuideEpic" => en ? "Open EPIC Quest targets for current zone" : "查看当前区域 EPIC 任务目标",
            "TipGuideRace" => en ? "Open Race Unlock targets for current zone" : "查看当前区域种族解锁目标",
            "TipGuideBis" => en ? "Open BiS loot targets for current zone" : "查看当前区域毕业装 (BiS) 掉落目标",
            "TipGuideHasDataFmt" => en ? "{0}: {1} entries in this zone" : "{0}：当前区域有 {1} 条目标",
            "TipGuideHasDataTrackedFmt" => en ? "{0}: {1} entries in zone ({2} tracked)" : "{0}：当前区域有 {1} 条目标（已跟踪 {2} 条）",
            "TipGuideNoDataFmt" => en ? "{0}: no entries in current zone (click to view all zones)" : "{0}：当前区域暂无目标（点击可查看全部地图）",
            "TipGuideSyncingFmt" => en ? "{0}: syncing zone data in background..." : "{0}：正在同步当前区域数据...",
            "Accent_Default" => en ? "Default" : "默认",
            "Accent_Gold" => en ? "Gold" : "鎏金",
            "Accent_Sky" => en ? "Sky Blue" : "天蓝",
            "Accent_Emerald" => en ? "Emerald" : "翡翠",
            "Accent_Violet" => en ? "Violet" : "紫罗兰",
            "Accent_Crimson" => en ? "Crimson" : "绯红",
            "Accent_Amber" => en ? "Amber" : "琥珀",
            "Accent_Teal" => en ? "Teal" : "青碧",
            "SecConnectionPerf" => en ? "Connection, Memory & Refresh" : "游戏连接与性能",
            "TipSettings" => en ? "Settings, themes, memory & cache" : "设置、主题色、内存定位与缓存管理",
            "TipDonate" => en ? "Support & Donate" : "支持与捐赠",
            "TipCloseWindow" => en ? "Close window" : "关闭窗口",
            "SettingsTitle" => en ? "Settings" : "设置",
            "SecAppearance" => en ? "Appearance" : "外观与显示",
            "LblTheme" => en ? "Theme" : "主题",
            "ThemeDark" => en ? "Dark" : "深色",
            "ThemeLight" => en ? "Light" : "浅色",
            "LblLang" => en ? "Language" : "语言",
            "LblAccent" => en ? "Accent Color" : "主题强调色",
            "LblCustomHex" => en ? "Custom HEX" : "自定义 HEX",
            "BtnApply" => en ? "Apply" : "应用",
            "ChkShowDonate" => en ? "Show Donate button in header" : "在顶栏显示捐赠按钮",
            "LblMapLabelMode" => en ? "Label mode" : "标签模式",
            "MapModeSmart" => en ? "Smart Cluster" : "智能防重叠",
            "MapModeNearest" => en ? "Nearest Only" : "同名仅标最近",
            "MapModeCompact" => en ? "Compact All" : "精简小字全显",
            "LblMapFontSize" => en ? "Map label font size" : "小地图标签字号",
            "ChkPauseCollapsed" => en ? "Pause when collapsed" : "收起时暂停刷新",
            "ChkAdaptiveRefresh" => en ? "Adaptive refresh" : "自适应刷新率",
            "MemoryConnectedFmt" => en ? "Connected · PID {0} · Build {1} ({2})" : "已连接 · PID {0} · Build {1} ({2})",
            "SecCache" => en ? "Local Cache & Wiki Sync" : "本地缓存与 Wiki 同步",
            "ChkBackgroundCache" => en ? "Background cache sync" : "后台静默缓存",
            "CacheStatsFmt" => en
                ? "Zones: {0}/{1} · EPIC: {2} · Races: {3} · Wiki NPC/Item: {4}/{5} · Size: {6} · Updated: {7}"
                : "已缓存区域: {0}/{1} · EPIC: {2} · 种族: {3} · Wiki NPC/物品: {4}/{5} · 占用: {6} · 更新: {7}",
            "BtnSyncAll" => en ? "Full Sync" : "全量拉取",
            "BtnSyncZone" => en ? "Current Zone" : "拉取当前地图",
            "BtnSyncEpic" => en ? "EPIC Only" : "仅 EPIC",
            "BtnSyncRace" => en ? "Races Only" : "仅种族",
            "BtnSyncBis" => en ? "BiS Only" : "仅 BiS",
            "BtnSyncWiki" => en ? "Wiki Details" : "补充 Wiki 详情",
            "BtnCancel" => en ? "Cancel" : "取消",
            "BtnClearCache" => en ? "Clear Cache" : "清空缓存",
            "SyncStarting" => en ? "Starting sync" : "正在准备同步",
            "SyncFetchingEpic" => en ? "Fetching EPIC data" : "正在拉取 EPIC 任务数据",
            "SyncFetchingRaces" => en ? "Fetching Race quests" : "正在拉取种族任务数据",
            "SyncFetchingZone" => en ? "Fetching zone data" : "正在拉取当前地图数据",
            "SyncFetchingBis" => en ? "Fetching BiS & drops" : "正在拉取 BiS 与掉落",
            "SyncFetchingWiki" => en ? "Fetching Wiki summaries" : "正在拉取 Wiki 摘要",
            "SyncDone" => en ? "Sync complete" : "同步完成",
            "SyncCancelled" => en ? "Sync cancelled" : "已取消同步",
            "SyncError" => en ? "Sync error" : "同步失败",
            "SyncNeedZone" => en ? "Enter a zone in-game first." : "请先进入游戏地图后再拉取当前地图。",
            "SyncCacheCleared" => en ? "Local cache cleared." : "本地缓存已清空。",
            "GuideTitle" => en ? "EQL Quest & BiS Guide" : "EQL 任务与毕业装联动",
            "BtnSyncZoneShort" => en ? "Sync Zone" : "拉取本区",
            "BtnSyncingShort" => en ? "Syncing..." : "拉取中...",
            "SyncAlreadyRunning" => en ? "A sync task is already running." : "已有同步任务正在进行中...",
            "BtnClearTab" => en ? "Clear Tab" : "清空本类",
            "InstanceAll" => en ? "All" : "全部",
            "InstanceNormal" => en ? "Normal" : "普通本",
            "InstanceRaid" => en ? "Raid" : "Raid本",
            "ChkAllZones" => en ? "All Zones" : "显示全部地图",
            "GuideFilterPlaceholder" => en ? "Filter by target, item, or NPC..." : "搜索目标、装备或 NPC...",
            "BisGroupByMob" => en ? "By Mob" : "按怪分组",
            "BisListByItem" => en ? "By Item" : "按装备列出",
            "BisEraKunark55" => en ? "Kunark Lv55" : "Kunark 55级",
            "BisEraClassic50" => en ? "Classic Lv50" : "旧大陆 50级",
            "BisOnlyGlobalTop" => en ? "BiS Only" : "仅毕业装",
            "LblClassFilter" => en ? "Classes" : "职业",
            "LblRaceFilter" => en ? "Races" : "种族",
            "LblSlotFilter" => en ? "Slot" : "部位",
            "BtnSelectAll" => en ? "All" : "全选",
            "BtnSelectNone" => en ? "None" : "清空",
            "GuideNoZone" => en ? "Not in a zone" : "未进入游戏地图",
            "GuideFooterCountFmt" => en ? "{0} entries" : "共 {0} 条",
            "GuideCacheEmptyEpic" => en ? "EPIC cache not ready. Click Sync Zone." : "尚未拉取 EPIC 缓存，可点击「拉取本区」。",
            "GuideCacheEmptyBis" => en ? "Zone BiS not cached. Click Sync Zone." : "当前区域 BiS 尚未缓存，可点击「拉取本区」。",
            "GuideEmptyFiltered" => en ? "No matching entries." : "没有匹配的条目。",
            "TagRace" => en ? "Race" : "种族",
            "BisDropsFromPrefix" => en ? "Drops from:" : "掉落:",
            "QuestKindKill" => en ? "Kill" : "击杀",
            "QuestKindTalk" => en ? "Talk" : "对话",
            "QuestKindGather" => en ? "Gather" : "采集",
            "QuestKindCombine" => en ? "Combine" : "合成",
            "EpicStepTitleFmt" => en ? "Step #{0} · {1}" : "步骤 #{0} · {1}",
            "EpicNoteOnlyBadge" => en ? "Guide" : "仅提示",
            "BtnEpicAtlas" => en ? "Route Planner" : "路线规划",
            "TipEpicAtlas" => en
                ? "Multi-class EPIC optimal route online planner\nhttps://morrowind-free.github.io/eql-epic-atlas/"
                : "多职业联跑 EPIC 自动最优路线在线规划器\nhttps://morrowind-free.github.io/eql-epic-atlas/",
            "WikiOpenBtn" => "Wiki ↗",
            "HoverDropsFrom" => en ? "Drops From" : "掉落来源",
            "HoverNotableDrops" => en ? "Notable Drops" : "主要掉落",
            "HoverNotCached" => en ? "No local Wiki summary yet." : "暂无本地 Wiki 缓存。",
            "HoverFetchNow" => en ? "Fetch Wiki" : "拉取 Wiki",
            "HoverTypeIdFmt" => en ? "{0} · ID {1}" : "{0} · ID {1}",
            "HoverHpFmt" => en ? "HP {0}%" : "血量 {0}%",
            "HoverCoordsFmt" => en ? "Loc {0}" : "坐标 {0}",
            "HoverRespawnFmt" => en ? "Respawn: {0}" : "刷新: {0}",
            "HoverPhLabel" => en ? "Placeholders (PH)" : "占位怪 (PH)",
            "TipTrackPhFmt" => en ? "Click to track/untrack PH: {0}" : "点击跟踪 / 取消跟踪 PH: {0}",
            "TipTrackNpcFmt" => en ? "Click to track/untrack: {0}" : "点击跟踪 / 取消跟踪: {0}",
            "SecUpdates" => en ? "Version & Auto-Update" : "版本与自动更新",
            "CurrentVersionFmt" => en ? "Current version: v{0}" : "当前版本: v{0}",
            "ChkAutoCheckUpdates" => en ? "Check for updates on startup" : "启动时自动检查更新",
            "BtnCheckUpdates" => en ? "Check Updates" : "检查更新",
            "BtnCheckingUpdates" => en ? "Checking..." : "检查中...",
            "BtnDownloadUpdate" => en ? "Download & Update" : "下载并更新",
            "BtnOpenReleasePage" => en ? "Release Notes" : "查看发布页",
            "BtnSkipUpdate" => en ? "Skip This Version" : "跳过此版本",
            "UpdateUpToDate" => en ? "You are on the latest version." : "当前已是最新版本。",
            "UpdateChecking" => en ? "Checking GitHub Releases..." : "正在检查 GitHub 最新版本...",
            "UpdateAvailableFmt" => en ? "New version available: v{0}" : "发现新版本: v{0}",
            "UpdateDownloadingFmt" => en ? "Downloading v{0} ({1:0}%)..." : "正在下载 v{0} ({1:0}%)...",
            "UpdateVerifying" => en ? "Verifying SHA-256 checksum..." : "正在校验 SHA-256...",
            "UpdateExtracting" => en ? "Extracting update package..." : "正在解压更新包...",
            "UpdateRestarting" => en ? "Applying update and restarting..." : "正在应用更新并重启...",
            "UpdateFailedFmt" => en ? "Update failed: {0}" : "更新失败: {0}",
            "UpdateCancelled" => en ? "Update cancelled." : "已取消更新。",
            "UpdateDevRunNotice" => en ? "In-app replacement is only supported for packaged EQL_Tracker.exe." : "仅打包发布的 EQL_Tracker.exe 支持软件内自动替换更新。",
            "TipSettingsUpdateFmt" => en ? "Settings · New version v{0} available" : "设置 · 发现新版本 v{0}",
            "UpdateBannerFmt" => en ? "New version v{0} available" : "发现新版本 v{0}",
            "BtnBannerUpdate" => en ? "Update" : "立即更新",
            "BtnBannerSkip" => en ? "Skip" : "跳过",
            "TipDismissBanner" => en ? "Dismiss for now" : "本次暂不提示",
            "LblUpdateMirror" => en ? "Download Source" : "下载源",
            "UpdateMirrorDirect" => en ? "GitHub Direct" : "官方直连",
            "UpdateMirrorBuiltIn" => en ? "Mirror Boost (Auto Fallback)" : "国内镜像加速（自动回退直连）",
            "UpdateMirrorCustom" => en ? "Custom HTTPS Mirror" : "自定义 HTTPS 加速前缀",
            "LblCustomMirrorPrefix" => en ? "Mirror Prefix" : "加速前缀",
            "CustomMirrorPlaceholder" => en ? "e.g. https://ghfast.top/" : "如 https://ghfast.top/",
            "UpdateInvalidMirrorPrefix" => en ? "Invalid HTTPS mirror prefix (must start with https://)." : "加速前缀无效（必须为合法的 https:// 地址）。",
            "DonateTitle" => en ? "Support EQL Tracker" : "支持作者",
            "DonateDesc" => en
                ? "Thank you for using EQL Tracker! Your support helps keep the project maintained and improving."
                : "感谢使用 EQL Tracker！如果这款工具对你有帮助，欢迎通过微信、支付宝或爱发电支持项目持续维护。",
            "DonateChannelWeChat" => en ? "WeChat" : "微信",
            "DonateChannelAlipay" => en ? "Alipay" : "支付宝",
            "DonateChannelAfdian" => en ? "Afdian" : "爱发电",
            "DonateScanWeChat" => en ? "Scan with WeChat to support" : "使用微信扫一扫支持作者",
            "DonateScanAlipay" => en ? "Scan with Alipay to support" : "使用支付宝扫一扫支持作者",
            "DonateScanAfdian" => en ? "Scan with your phone or open Afdian below" : "手机扫码或点击下方按钮打开爱发电主页",
            "DonateLocalQrMissing" => en
                ? "Personal QR is excluded from public source.\nSupport via Afdian below."
                : "公开源码未内置个人收款码\n可通过下方爱发电支持",
            "BtnOpenAfdian" => en ? "Open Afdian" : "前往爱发电",
            "BtnCopySponsorUrl" => en ? "Copy Link" : "复制链接",
            "BtnCloseText" => en ? "Close" : "关闭",
            _ => key,
        };
    }
}
