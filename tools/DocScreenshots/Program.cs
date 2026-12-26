using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EQLTracker.App;
using EQLTracker.App.Platform;
using EQLTracker.App.UI.Controls;
using EQLTracker.App.UI.Map;
using EQLTracker.App.UI.Themes;
using EQLTracker.App.UI.Windows;
using EQLTracker.Core.Config;
using EQLTracker.Core.Data;
using EQLTracker.Core.Memory;
using EQLTracker.Core.Tracking;

namespace EQLTracker.DocScreenshots;

internal static class Program
{
    private const double Dpi = 192.0; // 2x crispness

    [STAThread]
    public static int Main(string[] args)
    {
        string outDir = args.Length > 0
            ? Path.GetFullPath(args[0])
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "images"));

        Directory.CreateDirectory(outDir);

        string tempRoot = Path.Combine(Path.GetTempPath(), $"eql_doc_shots_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            string gameDir = CreateSyntheticMapDir(tempRoot);
            string settingsPath = Path.Combine(tempRoot, "settings.json");
            var cacheStore = BuildSyntheticCacheStore(tempRoot);

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources.MergedDictionaries.Add(new ResourceDictionary());
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/EQL_Tracker;component/UI/Themes/Styles.xaml", UriKind.Absolute),
            });

            int exitCode = 0;
            app.Startup += (_, _) =>
            {
                try
                {
                    GenerateLanguageSet(outDir, gameDir, settingsPath, cacheStore, "en-US");
                    GenerateLanguageSet(outDir, gameDir, settingsPath, cacheStore, "zh-CN");
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex);
                    exitCode = 1;
                }
                finally
                {
                    app.Shutdown(exitCode);
                }
            };
            return app.Run();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
            catch
            {
                // Best effort cleanup
            }
        }
    }

    private static void GenerateLanguageSet(
        string outDir,
        string gameDir,
        string settingsPath,
        GameDataCacheStore cacheStore,
        string lang)
    {
        bool en = string.Equals(lang, "en-US", StringComparison.OrdinalIgnoreCase);
        string suffix = en ? "en" : "zh";

        var baseSettings = new AppSettings
        {
            Theme = "Dark",
            AccentColor = "Default",
            Language = lang,
            BackgroundOpacity = 0.92,
            Topmost = false,
            SoundEnabled = true,
            Collapsed = false,
            ShowDonateButton = true,
            BackgroundCacheEnabled = true,
            WindowWidth = 600,
            WindowHeight = 665,
            NameMode = "display",
            SortBy = "distance",
            SortAscending = true,
            TrackedOnTop = true,
            ShowMob = true,
            ShowPlayer = true,
            ShowPet = true,
            ColumnWidths = new Dictionary<string, double>(AppSettings.DefaultColumnWidths, StringComparer.Ordinal)
            {
                ["Name"] = 215,
            },
            MiniMapOpen = true,
            MiniMapWidth = 380,
            MiniMapHeight = 380,
            MiniMapZoom = 1.25,
            MiniMapAutoCenter = true,
            MiniMapShowLabels = true,
            MiniMapShowAllSpawns = true,
            MiniMapPack = "Brewall",
            MiniMapLabelMode = "smart",
            MiniMapLabelFontSize = 10.0,
            BisEra = "kunark55",
            BisOnlyGlobalTop = true,
            GuideWindowWidth = 460,
            GuideWindowHeight = 530,
        };

        var snap = BuildDemoSnapshot(gameDir);

        // 1. Hero (MainWindow + MiniMapWindow side-by-side)
        using var mainHolder = CreateOffscreenMainWindow(settingsPath, baseSettings, cacheStore);
        var main = mainHolder.Window;
        main.ApplyPreviewState(baseSettings, snap);
        PumpDispatcher();
        var mainShot = CaptureWindow(main);

        using var mapHolder = CreateOffscreenMiniMap(baseSettings);
        var miniMap = mapHolder.Window;
        miniMap.Update(snap);
        PumpDispatcher();
        var mapShot = CaptureWindow(miniMap);

        SavePng(Path.Combine(outDir, $"hero-{suffix}.png"), ComposeHero(mainShot, mapShot));

        // 2. Main UI Annotated (7 callouts + right-hand legend)
        var uiCallouts = BuildUiCallouts(main, en);
        SavePng(
            Path.Combine(outDir, $"ui-annotated-{suffix}.png"),
            ComposeAnnotated(mainShot, main.ActualWidth, main.ActualHeight, uiCallouts, en ? "Main Overlay Anatomy" : "主界面功能分区总览"));

        // 3. Track & Advanced Filter Drawers Expanded
        var filteredSnap = BuildFilteredSnapshot(gameDir);
        var drawerSettings = baseSettings with { WindowHeight = 695 };
        main.ApplyPreviewState(
            drawerSettings,
            filteredSnap,
            openTrackDrawer: true,
            trackInput: "Quillmane, Broon",
            trackContains: false,
            openAdvFilter: true,
            searchInput: "cyclops",
            excludeInput: "rat",
            lvMin: "20",
            lvMax: "50",
            distMin: "0",
            distMax: "600");
        PumpDispatcher();
        var drawerShot = CaptureWindow(main);
        var drawerCallouts = BuildDrawerCallouts(main, en);
        SavePng(
            Path.Combine(outDir, $"track-and-filter-{suffix}.png"),
            ComposeAnnotated(drawerShot, main.ActualWidth, main.ActualHeight, drawerCallouts, en ? "Target Tracking & Filters" : "目标蹲守与高级筛选"));

        // 4. Mini-Map Annotated (5 callouts + right-hand legend)
        var mapCallouts = BuildMiniMapCallouts(miniMap, en);
        SavePng(
            Path.Combine(outDir, $"minimap-annotated-{suffix}.png"),
            ComposeAnnotated(mapShot, miniMap.ActualWidth, miniMap.ActualHeight, mapCallouts, en ? "Standalone Mini-Map" : "独立实时小地图"));

        // 5. Themes (Dark Default vs Light Sky Accent) + Collapsed Mini Pill Bar
        main.ApplyPreviewState(baseSettings, snap);
        PumpDispatcher();
        var darkShot = CaptureWindow(main);

        var lightSettings = baseSettings with
        {
            Theme = "Light",
            AccentColor = "Sky",
            BackgroundOpacity = 0.94,
        };
        main.ApplyPreviewState(lightSettings, snap);
        PumpDispatcher();
        var lightShot = CaptureWindow(main);

        main.ApplyPreviewState(baseSettings with { Collapsed = true }, snap, collapsed: true);
        PumpDispatcher();
        var miniBarShot = CaptureWindow(main);

        SavePng(
            Path.Combine(outDir, $"themes-and-minibar-{suffix}.png"),
            ComposeThemesAndMiniBar(darkShot, lightShot, miniBarShot, en));

        // Ensure Dark default theme + base language are active for Guide and Settings captures
        ThemeManager.Apply(baseSettings.Theme, baseSettings.BackgroundOpacity, baseSettings.AccentColor);

        // 6. EPIC / Races / BiS Guide Annotated (EPIC tab + BiS tab side-by-side)
        using var syncService = new GameDataSyncService(cacheStore);
        var hoverService = new WikiHoverCardService(cacheStore, syncService);
        hoverService.SetLanguage(lang);

        using var guideHolder = CreateOffscreenGuideWindow(baseSettings, cacheStore, syncService, hoverService);
        var guide = guideHolder.Window;
        guide.UpdateSnapshot(snap);

        guide.OpenTab(GuideTabKind.Epic);
        PumpDispatcher();
        var epicShot = CaptureWindow(guide);
        var epicCallouts = BuildGuideEpicCallouts(guide, en);

        guide.OpenTab(GuideTabKind.BiS);
        PumpDispatcher();
        var bisShot = CaptureWindow(guide);
        var bisCallouts = BuildGuideBisCallouts(guide, en);

        SavePng(
            Path.Combine(outDir, $"guide-annotated-{suffix}.png"),
            ComposeGuideAnnotated(epicShot, bisShot, epicCallouts, bisCallouts, en));

        // 7. Unified Settings Annotated (Appearance + Connection/Mini-Map + Cache/Wiki Sync)
        using var settingsHolder = CreateOffscreenSettingsWindow(baseSettings, cacheStore, syncService);
        var settingsWin = settingsHolder.Window;
        settingsWin.UpdateSnapshot(snap);
        settingsWin.ShowNear(main);
        settingsWin.Left = -10000;
        settingsWin.Top = -10000;
        PumpDispatcher();
        var settingsShot = CaptureWindow(settingsWin);
        var settingsCallouts = BuildSettingsCallouts(settingsWin, en);

        SavePng(
            Path.Combine(outDir, $"settings-annotated-{suffix}.png"),
            ComposeAnnotated(
                settingsShot,
                settingsWin.ActualWidth,
                settingsWin.ActualHeight,
                settingsCallouts,
                en ? "Unified Settings Overview" : "统一设置与缓存同步总览"));
    }

    private static OffscreenHandle<MainWindow> CreateOffscreenMainWindow(
        string settingsPath,
        AppSettings settings,
        GameDataCacheStore cacheStore)
    {
        var store = new SettingsStore(settingsPath);
        var win = new MainWindow(store, settings, smokeTestMode: true, cacheStore: cacheStore)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -10000,
            Top = -10000,
            ShowInTaskbar = false,
            ShowActivated = false,
        };
        win.Show();
        PumpDispatcher();
        return new OffscreenHandle<MainWindow>(win, w => w.Close());
    }

    private static OffscreenHandle<MiniMapWindow> CreateOffscreenMiniMap(AppSettings settings)
    {
        var win = new MiniMapWindow(settings)
        {
            LoadMapsSynchronously = true,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -10000,
            Top = -10000,
            ShowInTaskbar = false,
            ShowActivated = false,
        };
        win.Show();
        PumpDispatcher();
        return new OffscreenHandle<MiniMapWindow>(win, w => w.ForceClose());
    }

    private static OffscreenHandle<GuideWindow> CreateOffscreenGuideWindow(
        AppSettings settings,
        GameDataCacheStore cacheStore,
        GameDataSyncService syncService,
        WikiHoverCardService hoverService)
    {
        var win = new GuideWindow(settings, cacheStore, syncService, hoverService, smokeTestMode: false)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -10000,
            Top = -10000,
            Width = 460,
            Height = 530,
            ShowInTaskbar = false,
            ShowActivated = false,
        };
        win.Show();
        PumpDispatcher();
        return new OffscreenHandle<GuideWindow>(win, w => w.ForceClose());
    }

    private static OffscreenHandle<SettingsWindow> CreateOffscreenSettingsWindow(
        AppSettings settings,
        GameDataCacheStore cacheStore,
        GameDataSyncService syncService)
    {
        var win = new SettingsWindow(settings, cacheStore, syncService, smokeTestMode: true)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -10000,
            Top = -10000,
            Width = 472,
            Height = 620,
            ShowInTaskbar = false,
            ShowActivated = false,
        };
        win.Show();
        PumpDispatcher();
        return new OffscreenHandle<SettingsWindow>(win, w => w.ForceClose());
    }

    private static void PumpDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.ContextIdle,
            new DispatcherOperationCallback(_ =>
            {
                frame.Continue = false;
                return null;
            }),
            null);
        Dispatcher.PushFrame(frame);
    }

    private static BitmapSource CaptureWindow(Window win)
    {
        win.UpdateLayout();
        PumpDispatcher();
        int pxW = Math.Max(1, (int)Math.Ceiling(win.ActualWidth * (Dpi / 96.0)));
        int pxH = Math.Max(1, (int)Math.Ceiling(win.ActualHeight * (Dpi / 96.0)));
        var rtb = new RenderTargetBitmap(pxW, pxH, Dpi, Dpi, PixelFormats.Pbgra32);
        rtb.Render(win);
        rtb.Freeze();
        return rtb;
    }

    private static Rect GetElementBounds(Window win, FrameworkElement? el)
    {
        if (el is null || !el.IsVisible || el.ActualWidth <= 0 || el.ActualHeight <= 0)
            return Rect.Empty;
        var pt = el.TransformToAncestor(win).Transform(new Point(0, 0));
        return new Rect(pt.X, pt.Y, el.ActualWidth, el.ActualHeight);
    }

    private static List<CalloutSpec> BuildUiCallouts(MainWindow win, bool en)
    {
        var header = GetElementBounds(win, win.HeaderBar);
        var telemetry = GetElementBounds(win, win.TelemetryCard);
        var tracked = GetElementBounds(win, win.TrackedCard);
        var guideBtn = GetElementBounds(win, win.BtnGuideEpic);
        var kinds = GetElementBounds(win, win.BtnKindMob);
        var list = GetElementBounds(win, win.SpawnList);
        var footer = GetElementBounds(win, win.FooterBar);

        return
        [
            new(1, new Point(header.Right - 6, header.Top + 14), new Point(header.Right + 16, header.Top + 14),
                en ? "Header & Quick Controls" : "顶部状态与快捷控制栏",
                en ? "Live status dot, Mini-Map, Chime, Pin, Settings, Donate, Collapse & Close."
                   : "连接状态点、小地图、提示音、置顶、设置、捐赠、收起与关闭按钮。"),
            new(2, new Point(telemetry.Right - 1, telemetry.Top + 26), new Point(telemetry.Right + 16, telemetry.Top + 26),
                en ? "Zone, Character & Vitals" : "区域、角色与实时状态",
                en ? "Public/Instance/Raid badge, zone name, click-to-copy /way, HP & MP bars."
                   : "公共层/副本/Raid标识、区域名、点击复制 /way 坐标、HP/MP 条。"),
            new(3, new Point(tracked.Right - 1, tracked.Top + 34), new Point(tracked.Right + 16, tracked.Top + 34),
                en ? "Tracked Targets & Notes" : "正在跟踪、注释与蹲守队列",
                en ? "Live direction/distance, EPIC/Race/BiS notes, Wiki link, /way & waiting pills."
                   : "命中方位距离、来源注释、Wiki 链接、复制 /way 与未刷出蹲守标签。"),
            new(4, new Point(guideBtn.Left + 2, guideBtn.Top + 12), new Point(-18, guideBtn.Top + 26),
                en ? "Guide, Search, + Track & Name" : "联动入口、搜索、+ 跟踪与名称",
                en ? "EPIC/Races/BiS zone counts, live search, + Track, Display/Internal & Filter."
                   : "EPIC/种族/BiS 联动计数、即时搜索、+ 跟踪、界面名/内部名与高级筛选。"),
            new(5, new Point(kinds.Left + 2, kinds.Top + 11), new Point(-18, kinds.Top + 11),
                en ? "Kind Chips & Sort Strip" : "目标类型与排序控制",
                en ? "Toggle NPC / Player / Pet / Tracked-only, sort by Dist / Lv / Name, Pin ★."
                   : "开关 怪/NPC、玩家、宠、仅跟踪；按距离/等级/名字排序及跟踪置顶。"),
            new(6, new Point(list.Right - 1, list.Top + 68), new Point(list.Right + 16, list.Top + 68),
                en ? "Live Spawn List & Hover Wiki" : "实时刷怪列表与悬停/右键菜单",
                en ? "Click to track, hover for Telemetry + Wiki card, right-click for actions."
                   : "单击跟踪、悬停看遥测+Wiki卡、右键快捷菜单，支持拖拽调整列顺序与宽。"),
            new(7, new Point(footer.Right - 30, footer.Top + 10), new Point(footer.Right + 16, footer.Top + 10),
                en ? "Footer, Re-locate & Resize" : "底栏计数、重定位与缩放",
                en ? "Listed / total living count, manual memory re-locate button, resize grip."
                   : "在列/总计目标数、手动重新定位内存按钮、右下角拖拽缩放手柄。"),
        ];
    }

    private static List<CalloutSpec> BuildDrawerCallouts(MainWindow win, bool en)
    {
        var trackDrawer = GetElementBounds(win, win.TrackAddDrawer);
        var matchMode = GetElementBounds(win, win.BtnTrackMatchMode);
        var advDrawer = GetElementBounds(win, win.AdvFilterDrawer);
        var advBtn = GetElementBounds(win, win.BtnAdvFilter);
        double w = win.ActualWidth;

        return
        [
            new(1, new Point(trackDrawer.Left + 2, trackDrawer.Top + 16), new Point(-18, trackDrawer.Top + 16),
                en ? "Pre-Spawn / Multi-Target Input" : "未刷出蹲守 / 多目标输入",
                en ? "Enter comma-separated names (e.g. Quillmane, Broon) and press Enter."
                   : "输入逗号分隔的目标名（如 Quillmane, Broon），回车加入本区记忆列表。"),
            new(2, new Point(matchMode.Left + matchMode.Width * 0.5, matchMode.Bottom + 1), new Point(w + 18, trackDrawer.Bottom + 3),
                en ? "Exact vs. Contains Mode" : "精准 vs. 包含匹配切换",
                en ? "Exact ignores case/underscores/digits/#; Contains matches substrings."
                   : "精准模式自动忽略大小写/下划线/尾数字/#；包含模式按子串匹配。",
                ElbowPoint: new Point(matchMode.Left + matchMode.Width * 0.5, trackDrawer.Bottom + 3)),
            new(3, new Point(advBtn.Right - 2, advBtn.Top + 4), new Point(w + 18, advBtn.Top - 6),
                en ? "Active Filter Indicator" : "高级筛选激活指示点",
                en ? "A glowing dot appears whenever Exclude, Level, or Distance filters are set."
                   : "当设置了排除词、等级范围或距离范围时，图标右上角会亮起提示点。"),
            new(4, new Point(advDrawer.Right - 2, advDrawer.Top + 26), new Point(w + 18, advDrawer.Top + 26),
                en ? "Exclude, Level & Distance" : "排除关键词、等级与距离区间",
                en ? "Filter out trash mobs and narrow spawns by Lv min–max and Dist min–max."
                   : "输入排除词过滤杂怪，并按等级上下限与距离上下限精确收窄列表。"),
        ];
    }

    private static List<CalloutSpec> BuildMiniMapCallouts(MiniMapWindow win, bool en)
    {
        var pack = GetElementBounds(win, win.PackCombo);
        var center = GetElementBounds(win, win.BtnAutoCenter);
        var canvas = GetElementBounds(win, win.MapCanvas);
        var hint = GetElementBounds(win, win.FooterHintText);

        // Compute exact canvas screen position of the clustered cyclops markers (mapX=220, mapY=-385)
        double spanX = 640.0;
        double spanY = 680.0;
        double baseScale = Math.Min((canvas.Width - 24) / spanX, (canvas.Height - 24) / spanY);
        double scale = baseScale * 1.25;
        double cx = canvas.Left + canvas.Width * 0.5;
        double cy = canvas.Top + canvas.Height * 0.5;
        double cyclopsX = cx + (220.0 - 385.2) * scale;
        double cyclopsY = cy + (-385.0 - (-142.5)) * scale;

        return
        [
            new(1, new Point(pack.Left + pack.Width * 0.5, pack.Top + 2), new Point(pack.Left + pack.Width * 0.5, -14),
                en ? "Zone Title & Map Pack" : "当前区域与地图包切换",
                en ? "Auto-resolves instances (EQWorldData) & Default/Brewall/Good packs."
                   : "自动识别副本权威地图名，并切换 Default / Brewall / Good 地图包。"),
            new(2, new Point(center.Left + 36, center.Top + 2), new Point(center.Left + 36, -14),
                en ? "Center / Labels / All Spawns" : "居中 / 地标 / 全目标开关",
                en ? "Auto-follow player, toggle zone text labels, and show all filtered spawn dots."
                   : "自动跟随玩家居中、开关地图地标文字、显示全部已过滤目标圆点。"),
            new(3, new Point(cx, cy), new Point(canvas.Left - 18, cy),
                en ? "Player Arrow & Leader Line" : "玩家朝向箭头与引导线",
                en ? "Green arrow shows your facing; dashed gold line points to the nearest hit."
                   : "绿色箭头实时指示你的朝向，金色虚线自动连接距离最近的跟踪目标。"),
            new(4, new Point(cyclopsX, cyclopsY), new Point(canvas.Left - 18, cyclopsY),
                en ? "Smart Cluster ×N & Click-Track" : "智能防重叠 ×N 与点击跟踪",
                en ? "Clusters crowded same-name mobs (×N); hover to peek or click dots to track."
                   : "同名密集怪自动聚合为 ×N，悬停点位即时显名，点击任意点即可跟踪。"),
            new(5, new Point(hint.Left + 44, hint.Bottom - 2), new Point(hint.Left + 44, hint.Bottom + 16),
                en ? "Mouse Gestures & Resize" : "鼠标手势提示与缩放",
                en ? "Wheel to zoom, drag to pan, double-click to re-center, drag grip to resize."
                   : "滚轮缩放、左键拖拽平移、双击恢复跟随居中、右下角拖拽调整大小。"),
        ];
    }

    private static List<CalloutSpec> BuildGuideEpicCallouts(GuideWindow win, bool en)
    {
        var tabEpic = GetElementBounds(win, win.TabEpic);
        var allZones = GetElementBounds(win, win.ChkAllZones);
        var atlas = GetElementBounds(win, win.BtnEpicAtlas);
        var list = GetElementBounds(win, win.ResultsList);
        double w = win.ActualWidth;

        return
        [
            new(1, new Point(tabEpic.Left + 2, tabEpic.Top + tabEpic.Height * 0.5), new Point(-20, tabEpic.Top + tabEpic.Height * 0.5),
                en ? "EPIC / Races / BiS Tabs" : "EPIC / 种族 / BiS 三模式切换",
                en ? "Switch freely across EPIC quests, 16 Race unlock routes, and BiS drops."
                   : "自由切换全职业 EPIC 史诗任务、16 种族解锁路线与全服 BiS 毕业掉落。"),
            new(2, new Point(allZones.Left + 2, allZones.Top + allZones.Height * 0.5), new Point(-20, allZones.Top + allZones.Height * 0.5),
                en ? "Current Zone, All Zones & Sync" : "当前区联动、全地图与同步",
                en ? "Auto-matches the active zone; toggle All Zones, Sync Zone, or Clear Tab tracks."
                   : "自动匹配当前所在地图，支持切换全地图检索、拉取本区与清空本类跟踪。"),
            new(3, new Point(atlas.Right - 2, atlas.Top + atlas.Height * 0.5), new Point(w + 22, atlas.Top + atlas.Height * 0.5),
                en ? "Route Planner & 16 Classes" : "路线规划与 16 职业独立筛选",
                en ? "Opens external EPIC Route Planner (eql-epic-atlas) + persistent class chips."
                   : "一键打开外部 EPIC 多职业路线规划器（eql-epic-atlas），EPIC 职业筛选独立保存。"),
            new(4, new Point(list.Left + 8, list.Top + 34), new Point(-20, list.Top + 34),
                en ? "Track, Wiki, +PH & /way Chips" : "一键蹲守、Wiki、+PH 与快捷命令",
                en ? "Check to track with notes, click + PH chips, hover for Wiki, or copy /way & /say."
                   : "勾选立即加注蹲守，点击 + PH 跟踪占位怪，悬停看 Wiki 或复制 /way、/say。"),
        ];
    }

    private static List<CalloutSpec> BuildGuideBisCallouts(GuideWindow win, bool en)
    {
        var bisOnly = GetElementBounds(win, win.ChkBisOnly);
        var slot = GetElementBounds(win, win.SlotCombo);
        double w = win.ActualWidth;

        return
        [
            new(5, new Point(w - 11, bisOnly.Top + bisOnly.Height * 0.5), new Point(w + 20, bisOnly.Top + bisOnly.Height * 0.5),
                en ? "Era, BiS Only & Grouping" : "时代评分、仅毕业与分组视图",
                en ? "Toggle Kunark Lv55 / Classic Lv50 scoring, BiS Only, and By Mob / By Item."
                   : "切换 Kunark 55 / 旧大陆 50 评分基准、仅毕业装开关及按怪/按装备视图。"),
            new(6, new Point(w - 11, slot.Top + slot.Height * 0.5), new Point(w + 20, slot.Top + slot.Height * 0.5),
                en ? "BiS Classes & Multi-Slot Filter" : "BiS 独立职业与多槽位过滤",
                en ? "BiS remembers its own 16-class filter and matches single or multi-slot gear."
                   : "BiS 拥有独立的 16 职业过滤记忆，支持单一与多槽位装备精准筛选。"),
        ];
    }

    private static List<CalloutSpec> BuildSettingsCallouts(SettingsWindow win, bool en)
    {
        var langEn = GetElementBounds(win, win.BtnLangEn);
        var opacityPct = GetElementBounds(win, win.OpacityPctText);
        var reloc = GetElementBounds(win, win.BtnManualRelocate);
        var mapFont = GetElementBounds(win, win.MapFontSizeText);
        var syncAll = GetElementBounds(win, win.BtnSyncAll);
        double w = win.ActualWidth;

        return
        [
            new(1, new Point(langEn.Right + 2, langEn.Top + langEn.Height * 0.5), new Point(w + 18, langEn.Top + langEn.Height * 0.5),
                en ? "Theme & Bilingual UI" : "深/浅主题与中英切换",
                en ? "Switch Dark/Light mode and English / 简体中文 instantly without restart."
                   : "无需重启，即时切换深色/浅色主题与简体中文 / English 界面。"),
            new(2, new Point(opacityPct.Right + 6, opacityPct.Top + opacityPct.Height * 0.5), new Point(w + 18, opacityPct.Top + opacityPct.Height * 0.5),
                en ? "Accents, Opacity & Donate" : "8 套强调色、透明度与捐赠开关",
                en ? "8 accent presets + custom #RRGGBB HEX, 35%–98% opacity, and Donate toggle."
                   : "内置 8 套主题强调色与自定义 #RRGGBB HEX、35%–98% 透明度及捐赠按钮开关。"),
            new(3, new Point(reloc.Left - 2, reloc.Top + reloc.Height * 0.5), new Point(-18, reloc.Top + reloc.Height * 0.5),
                en ? "Telemetry, Relocate & Polling" : "连接状态、重定位与自适应刷新",
                en ? "Inspect PID/Build/OffsetSource, Re-locate, Adaptive refresh & Pause collapsed."
                   : "查看 PID/Build/偏移来源，手动重定位内存、自适应刷新率与收起暂停。"),
            new(4, new Point(mapFont.Right + 6, mapFont.Top + mapFont.Height * 0.5), new Point(w + 18, mapFont.Top + mapFont.Height * 0.5),
                en ? "Mini-Map Label Controls" : "小地图防重叠与字号设置",
                en ? "Choose Smart Cluster, Nearest Only, or Compact All, plus 8.5–12 label font size."
                   : "切换智能防重叠、同名仅标最近或精简全显模式，并调节 8.5–12 字号。"),
            new(5, new Point(syncAll.Left - 2, syncAll.Top + syncAll.Height * 0.5), new Point(-18, syncAll.Top + syncAll.Height * 0.5),
                en ? "Local Cache & Wiki Sync" : "本地 GZip 缓存与分类同步",
                en ? "Background warmup toggle, disk stats & Full / Zone / EPIC / Race / BiS / Wiki sync."
                   : "控制后台静默缓存、查看占用统计，支持全量/本区/分类拉取与清空缓存。"),
        ];
    }

    private static BitmapSource ComposeHero(BitmapSource mainShot, BitmapSource mapShot)
    {
        const double pad = 28;
        const double gap = 22;
        double mainW = mainShot.Width;
        double mainH = mainShot.Height;
        double mapW = mapShot.Width;
        double mapH = mapShot.Height;

        double totalW = pad * 2 + mainW + gap + mapW;
        double totalH = pad * 2 + Math.Max(mainH, mapH);

        return RenderVisual(totalW, totalH, dc =>
        {
            DrawCanvasBackdrop(dc, totalW, totalH);
            DrawWindowWithShadow(dc, mainShot, pad, pad);
            DrawWindowWithShadow(dc, mapShot, pad + mainW + gap, pad + (mainH - mapH) * 0.35);
        });
    }

    private static BitmapSource ComposeAnnotated(
        BitmapSource shot,
        double shotW,
        double shotH,
        IReadOnlyList<CalloutSpec> callouts,
        string legendTitle)
    {
        const double pad = 36;
        const double gap = 36;
        const double legendW = 352;

        double totalW = pad * 2 + shotW + gap + legendW;
        double totalH = pad * 2 + Math.Max(shotH, 92 + callouts.Count * 76);

        return RenderVisual(totalW, totalH, dc =>
        {
            DrawCanvasBackdrop(dc, totalW, totalH);
            DrawWindowWithShadow(dc, shot, pad, pad);

            var leaderPen = FrozenPen("#D9F0B849", 1.5);
            var dotBrush = FrozenBrush("#F0B849");
            var dotBorder = FrozenPen("#131720", 1.0);

            foreach (var c in callouts)
            {
                double ax = pad + c.Anchor.X;
                double ay = pad + c.Anchor.Y;
                double bx = Math.Clamp(pad + c.BadgeOffset.X, 16, pad + shotW + gap * 0.5);
                double by = Math.Clamp(pad + c.BadgeOffset.Y, 16, totalH - 16);
                if (c.ElbowPoint is Point ep)
                {
                    var elbow = new Point(pad + ep.X, pad + ep.Y);
                    dc.DrawLine(leaderPen, new Point(bx, by), elbow);
                    dc.DrawLine(leaderPen, elbow, new Point(ax, ay));
                }
                else
                {
                    dc.DrawLine(leaderPen, new Point(bx, by), new Point(ax, ay));
                }
                dc.DrawEllipse(dotBrush, dotBorder, new Point(ax, ay), 3.2, 3.2);
                DrawBadge(dc, c.Number, bx, by);
            }

            double lx = pad + shotW + gap;
            double ly = pad;
            double lh = totalH - pad * 2;
            var cardBrush = FrozenBrush("#161C28");
            var cardBorder = FrozenPen("#2B364B", 1.2);
            dc.DrawRoundedRectangle(cardBrush, cardBorder, new Rect(lx, ly, legendW, lh), 12, 12);

            DrawText(dc, legendTitle, lx + 18, ly + 16, 15.5, FontWeights.SemiBold, "#F3F6FA", legendW - 36);
            dc.DrawLine(FrozenPen("#263145", 1), new Point(lx + 18, ly + 44), new Point(lx + legendW - 18, ly + 44));

            double itemY = ly + 58;
            foreach (var c in callouts)
            {
                DrawBadge(dc, c.Number, lx + 30, itemY + 11);
                DrawText(dc, c.Title, lx + 50, itemY, 13, FontWeights.SemiBold, "#F0B849", legendW - 68);
                DrawText(dc, c.Description, lx + 50, itemY + 19, 11.5, FontWeights.Normal, "#A6B2C4", legendW - 68);
                itemY += 76;
            }
        });
    }

    private static BitmapSource ComposeGuideAnnotated(
        BitmapSource epicShot,
        BitmapSource bisShot,
        IReadOnlyList<CalloutSpec> epicCallouts,
        IReadOnlyList<CalloutSpec> bisCallouts,
        bool en)
    {
        const double sideGutter = 38;
        const double topPad = 24;
        const double bottomPad = 28;
        const double centerGap = 58;
        const double topHeaderH = 34;
        const double legendGap = 22;

        double shotW = epicShot.Width;
        double shotH = Math.Max(epicShot.Height, bisShot.Height);
        double leftX = sideGutter;
        double rightX = sideGutter + shotW + centerGap;
        double totalW = rightX + shotW + sideGutter;

        var allCallouts = new List<CalloutSpec>(epicCallouts.Count + bisCallouts.Count);
        allCallouts.AddRange(epicCallouts);
        allCallouts.AddRange(bisCallouts);

        int rows = (allCallouts.Count + 1) / 2;
        double legendH = 54 + rows * 68;
        double shotsY = topPad + topHeaderH;
        double legendY = shotsY + shotH + legendGap;
        double totalH = legendY + legendH + bottomPad;

        return RenderVisual(totalW, totalH, dc =>
        {
            DrawCanvasBackdrop(dc, totalW, totalH);

            DrawText(
                dc,
                en ? "EPIC / Races / BiS Guide — EPIC Tab" : "EPIC / 种族 / BiS 联动窗 —— EPIC 任务页",
                leftX,
                topPad,
                14,
                FontWeights.SemiBold,
                "#F0B849",
                shotW);
            DrawText(
                dc,
                en ? "BiS Ranking & Filters — Kunark Lv55 / Classic Lv50" : "BiS 毕业装评分与筛选 —— Kunark 55级 / 旧大陆 50级",
                rightX,
                topPad,
                14,
                FontWeights.SemiBold,
                "#60A5FA",
                shotW);

            DrawWindowWithShadow(dc, epicShot, leftX, shotsY);
            DrawWindowWithShadow(dc, bisShot, rightX, shotsY);

            var leaderPen = FrozenPen("#D9F0B849", 1.5);
            var dotBrush = FrozenBrush("#F0B849");
            var dotBorder = FrozenPen("#131720", 1.0);

            foreach (var c in epicCallouts)
            {
                double ax = leftX + c.Anchor.X;
                double ay = shotsY + c.Anchor.Y;
                double bx = leftX + c.BadgeOffset.X;
                double by = shotsY + c.BadgeOffset.Y;
                dc.DrawLine(leaderPen, new Point(bx, by), new Point(ax, ay));
                dc.DrawEllipse(dotBrush, dotBorder, new Point(ax, ay), 3.2, 3.2);
                DrawBadge(dc, c.Number, bx, by);
            }

            foreach (var c in bisCallouts)
            {
                double ax = rightX + c.Anchor.X;
                double ay = shotsY + c.Anchor.Y;
                double bx = rightX + c.BadgeOffset.X;
                double by = shotsY + c.BadgeOffset.Y;
                dc.DrawLine(leaderPen, new Point(bx, by), new Point(ax, ay));
                dc.DrawEllipse(dotBrush, dotBorder, new Point(ax, ay), 3.2, 3.2);
                DrawBadge(dc, c.Number, bx, by);
            }

            double cardW = totalW - sideGutter * 2;
            dc.DrawRoundedRectangle(FrozenBrush("#161C28"), FrozenPen("#2B364B", 1.2), new Rect(sideGutter, legendY, cardW, legendH), 12, 12);
            DrawText(
                dc,
                en ? "EPIC / Races / BiS Guide Anatomy" : "EPIC / 种族 / BiS 联动窗功能总览",
                sideGutter + 18,
                legendY + 14,
                15,
                FontWeights.SemiBold,
                "#F3F6FA",
                cardW - 36);
            dc.DrawLine(FrozenPen("#263145", 1), new Point(sideGutter + 18, legendY + 40), new Point(sideGutter + cardW - 18, legendY + 40));

            double colW = (cardW - 48) * 0.5;
            for (int idx = 0; idx < allCallouts.Count; idx++)
            {
                var c = allCallouts[idx];
                int col = idx % 2;
                int row = idx / 2;
                double ix = sideGutter + 18 + col * (colW + 12);
                double iy = legendY + 52 + row * 68;
                DrawBadge(dc, c.Number, ix + 14, iy + 11);
                DrawText(dc, c.Title, ix + 34, iy, 12.5, FontWeights.SemiBold, "#F0B849", colW - 40);
                DrawText(dc, c.Description, ix + 34, iy + 18, 11, FontWeights.Normal, "#A6B2C4", colW - 40);
            }
        });
    }

    private static BitmapSource ComposeThemesAndMiniBar(
        BitmapSource darkShot,
        BitmapSource lightShot,
        BitmapSource miniBarShot,
        bool en)
    {
        const double pad = 28;
        const double gap = 24;
        double w = darkShot.Width;
        double h = darkShot.Height;
        double barH = miniBarShot.Height;

        double totalW = pad * 2 + w * 2 + gap;
        double totalH = pad * 2 + 28 + h + 26 + 26 + barH;

        return RenderVisual(totalW, totalH, dc =>
        {
            DrawCanvasBackdrop(dc, totalW, totalH);

            DrawText(dc, en ? "Dark Theme (Default Gold Accent)" : "深色主题（默认鎏金强调色）", pad, pad, 14, FontWeights.SemiBold, "#F0B849", w);
            DrawWindowWithShadow(dc, darkShot, pad, pad + 26);

            DrawText(dc, en ? "Light Theme (Sky Accent Preset)" : "浅色主题（天蓝强调色预设）", pad + w + gap, pad, 14, FontWeights.SemiBold, "#38BDF8", w);
            DrawWindowWithShadow(dc, lightShot, pad + w + gap, pad + 26);

            double barLabelY = pad + 26 + h + 22;
            DrawText(
                dc,
                en ? "Collapsed Mini Pill Bar (Double-click header or click ▲; optional Pause when collapsed)"
                   : "收起态迷你栏（双击标题栏或点击 ▲ 切换；支持收起时暂停刷新以节省性能）",
                pad,
                barLabelY,
                13.5,
                FontWeights.SemiBold,
                "#34D399",
                totalW - pad * 2);

            DrawWindowWithShadow(dc, miniBarShot, pad, barLabelY + 26);
        });
    }

    private static BitmapSource RenderVisual(double width, double height, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        TextOptions.SetTextRenderingMode(visual, TextRenderingMode.Grayscale);
        TextOptions.SetTextFormattingMode(visual, TextFormattingMode.Ideal);
        using (var dc = visual.RenderOpen())
            draw(dc);

        int pxW = (int)Math.Ceiling(width * (Dpi / 96.0));
        int pxH = (int)Math.Ceiling(height * (Dpi / 96.0));
        var rtb = new RenderTargetBitmap(pxW, pxH, Dpi, Dpi, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    private static void DrawCanvasBackdrop(DrawingContext dc, double width, double height)
    {
        var grad = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString("#0B0F17"),
            (Color)ColorConverter.ConvertFromString("#121826"),
            45);
        grad.Freeze();
        dc.DrawRectangle(grad, null, new Rect(0, 0, width, height));
    }

    private static void DrawWindowWithShadow(DrawingContext dc, BitmapSource shot, double x, double y)
    {
        var shadowBrush = FrozenBrush("#40000000");
        dc.DrawRoundedRectangle(shadowBrush, null, new Rect(x + 4, y + 6, shot.Width, shot.Height), 12, 12);
        dc.DrawImage(shot, new Rect(x, y, shot.Width, shot.Height));
    }

    private static void DrawBadge(DrawingContext dc, int num, double cx, double cy)
    {
        var fill = FrozenBrush("#F0B849");
        var border = FrozenPen("#131720", 2.0);
        dc.DrawEllipse(fill, border, new Point(cx, cy), 11.5, 11.5);

        var ft = new FormattedText(
            num.ToString(CultureInfo.InvariantCulture),
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            12,
            FrozenBrush("#131720"),
            Dpi / 96.0);

        dc.DrawText(ft, new Point(cx - ft.Width * 0.5, cy - ft.Height * 0.5));
    }

    private static void DrawText(
        DrawingContext dc,
        string text,
        double x,
        double y,
        double size,
        FontWeight weight,
        string hexColor,
        double maxWidth)
    {
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Microsoft YaHei UI, Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal),
            size,
            FrozenBrush(hexColor),
            Dpi / 96.0)
        {
            MaxTextWidth = maxWidth,
            Trimming = TextTrimming.None,
        };
        dc.DrawText(ft, new Point(Math.Round(x), Math.Round(y)));
    }

    private static Brush FrozenBrush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    private static Pen FrozenPen(string hex, double thickness)
    {
        var p = new Pen(FrozenBrush(hex), thickness);
        p.Freeze();
        return p;
    }

    private static void SavePng(string path, BitmapSource bmp)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        encoder.Save(fs);
    }

    private static GameDataCacheStore BuildSyntheticCacheStore(string tempRoot)
    {
        var cacheDir = Path.Combine(tempRoot, "cache");
        var store = new GameDataCacheStore(cacheDir);

        store.SaveZoneIndex(
        [
            new("South Karana", "southkarana", "southkarana", false, ExpansionEra.Classic, 50),
            new("Old Sebilis", "sebilis", "sebilis", true, ExpansionEra.Kunark, 55),
            new("Veeshan's Peak", "veeshan", "veeshan", true, ExpansionEra.Kunark, 55),
            new("Plane of Hate", "hateplane", "hateplane", true, ExpansionEra.Classic, 50),
        ]);

        store.SaveEpics(
        [
            new(
                "mag-sk-1",
                "MAG",
                "Magician",
                "South Karana",
                "southkarana",
                false,
                4,
                "Quillmane",
                QuestTargetKind.Kill,
                ["Pegasus Feather Cloak"],
                "Hunt Quillmane across the plains for the Pegasus Feather Cloak (Staff of Elemental Mastery: Air component).",
                "Roams widely between Centaur Camp and Aviak Village",
                "245, -492, 14",
                ["I am a mage"],
                "Quillmane",
                ["Pegasus Feather Cloak"]),
            new(
                "dru-sk-1",
                "DRU",
                "Druid",
                "South Karana",
                "southkarana",
                false,
                2,
                "a corrupt centaur",
                QuestTargetKind.Kill,
                ["Cleanse Token"],
                "Defeat a corrupt centaur near the centaur camp for Druid Epic cleansing step.",
                "Spawns near centaur hills",
                "295, -310, 10",
                [],
                "a corrupt centaur",
                ["Cleanse Token"]),
            new(
                "war-seb-1",
                "WAR",
                "Warrior",
                "Old Sebilis",
                "sebilis",
                true,
                9,
                "Trakanon",
                QuestTargetKind.Kill,
                ["Severely Damaged Dragon Scale"],
                "Defeat Trakanon in Old Sebilis Raid instance.",
                "Raid encounter",
                string.Empty,
                [],
                "Trakanon",
                ["Severely Damaged Dragon Scale"]),
        ]);

        var races = new List<RaceQuestTarget>(store.GetAllRaces())
        {
            new(
                "race-sk-demo",
                "wood-elf-half-elf",
                "Wood Elf / Half Elf",
                "South Karana",
                "southkarana",
                false,
                "a centaur charger",
                QuestTargetKind.Talk,
                "Optional South Karana centaur checkpoint along Plains faction route.",
                "Located near Centaur Camp",
                "295, -310, 10",
                "a centaur charger",
                []),
        };
        store.SaveRaces(races);

        var skBis = new List<BisItemInfo>
        {
            new(
                "Pegasus Feather Cloak",
                "pegasus-feather-cloak",
                BisCategory.Gear,
                1,
                "BACK",
                ["ALL"],
                "MAGIC LORE",
                ["Slot: BACK", "AC: 12", "HP: +55", "MANA: +65", "Worn Effect: Levitate"],
                "Levitate",
                "Quillmane",
                "South Karana",
                "southkarana",
                DropInstanceType.Normal,
                "Pegasus Feather Cloak",
                "Quillmane",
                ExpansionEra.Classic),
            new(
                "Journeyman's Boots",
                "journeymans-boots",
                BisCategory.Gear,
                2,
                "FEET",
                ["ALL"],
                "MAGIC LORE NO TRADE",
                ["Slot: FEET", "AC: 10", "HP: +45", "AGI: +15", "Effect: Journeyman Boots"],
                "Journeyman Boots",
                "a cyclops",
                "South Karana",
                "southkarana",
                DropInstanceType.Normal,
                "Journeyman's Boots",
                "a cyclops",
                ExpansionEra.Classic),
            new(
                "Cyclops Warblade",
                "cyclops-warblade",
                BisCategory.Weapon,
                1,
                "PRIMARY",
                ["WAR", "PAL", "SHD", "RNG", "BRD"],
                "MAGIC LORE",
                ["Slot: PRIMARY", "Skill: 1H Slashing", "DMG: 14", "Atk Delay: 20", "STR: +12", "HP: +60", "Haste: +21%"],
                "Haste +21%",
                "a cyclops",
                "South Karana",
                "southkarana",
                DropInstanceType.Normal,
                "Cyclops Warblade",
                "a cyclops",
                ExpansionEra.Classic),
            new(
                "Giant's Ring of Might",
                "giants-ring-of-might",
                BisCategory.Gear,
                3,
                "FINGER",
                ["WAR", "MNK", "ROG", "BER", "PAL", "SHD", "RNG", "BST"],
                "MAGIC LORE",
                ["Slot: FINGER", "AC: 8", "STR: +10", "STA: +10", "HP: +65"],
                string.Empty,
                "Broon",
                "South Karana",
                "southkarana",
                DropInstanceType.Normal,
                "Giant's Ring of Might",
                "Broon",
                ExpansionEra.Classic),
        };
        store.SaveZoneBis("southkarana", skBis, [], flushManifestImmediately: false);

        var now = DateTimeOffset.UtcNow;
        store.MergeWikiSummaries(
        [
            new(
                "Quillmane",
                WikiEntityKind.Npc,
                ["Rare wandering winged horse in South Karana.", "Drops Pegasus Feather Cloak for Magician Epic."],
                "35",
                "1,450",
                "South Karana",
                "245, -492, 14",
                "Levitation",
                ["Pegasus Feather Cloak"],
                "https://eqlwiki.com/wiki/Quillmane",
                now,
                "6m 40s",
                ["a lioness", "a splitpaw gnoll"],
                "Clear roaming plains mobs to trigger PH cycles"),
            new(
                "a cyclops",
                WikiEntityKind.Npc,
                ["Wandering cyclops in South Karana.", "Drops Journeyman's Boots and Cyclops Warblade."],
                "32",
                "1,850",
                "South Karana",
                "385, -220, 148",
                string.Empty,
                ["Journeyman's Boots", "Cyclops Warblade"],
                "https://eqlwiki.com/wiki/A_cyclops",
                now,
                "6m 40s"),
            new(
                "Broon",
                WikiEntityKind.Npc,
                ["Named hill giant in South Karana near the western hills."],
                "36",
                "2,600",
                "South Karana",
                "-420, -180, 18",
                string.Empty,
                ["Giant's Ring of Might"],
                "https://eqlwiki.com/wiki/Broon",
                now,
                "24m"),
            new(
                "Pegasus Feather Cloak",
                WikiEntityKind.Item,
                ["Slot: BACK · AC: 12 · HP: +55 · MANA: +65", "Worn Effect: Levitate"],
                string.Empty,
                string.Empty,
                "South Karana",
                string.Empty,
                "Levitate",
                [],
                "https://eqlwiki.com/wiki/Pegasus_Feather_Cloak",
                now),
            new(
                "Journeyman's Boots",
                WikiEntityKind.Item,
                ["Slot: FEET · AC: 10 · HP: +45 · AGI: +15", "Effect: Journeyman Boots"],
                string.Empty,
                string.Empty,
                "South Karana",
                string.Empty,
                "Runs speed boost",
                [],
                "https://eqlwiki.com/wiki/Journeyman%27s_Boots",
                now),
            new(
                "Cyclops Warblade",
                WikiEntityKind.Item,
                ["Slot: PRIMARY · DMG: 14 · Delay: 20 · Haste: +21%", "STR: +12 · HP: +60"],
                string.Empty,
                string.Empty,
                "South Karana",
                string.Empty,
                "Haste +21%",
                [],
                "https://eqlwiki.com/wiki/Cyclops_Warblade",
                now),
            new(
                "Giant's Ring of Might",
                WikiEntityKind.Item,
                ["Slot: FINGER · AC: 8 · STR: +10 · STA: +10 · HP: +65"],
                string.Empty,
                string.Empty,
                "South Karana",
                string.Empty,
                string.Empty,
                [],
                "https://eqlwiki.com/wiki/Giant%27s_Ring_of_Might",
                now),
        ],
        flushImmediately: true);

        return store;
    }

    private static TrackerUiSnapshot BuildDemoSnapshot(string gameDir)
    {
        const float py = 142.5f;
        const float px = -385.2f;
        const float pz = 12.4f;
        const double heading = 64.0;

        static SpawnRow Row(uint id, SpawnKind kind, int lv, string disp, string intern, float y, float x, float z, int hp, float py0, float px0, float pz0, double h0)
        {
            var dir = DirectionMath.Compute(py0, px0, pz0, h0, y, x, z);
            return new SpawnRow(id, kind, lv, disp, intern, y, x, z, hp, dir.Distance3D, dir);
        }

        var rows = new List<SpawnRow>
        {
            Row(101, SpawnKind.Mob, 35, "Quillmane", "Quillmane00", 245.0f, -492.0f, 14.0f, 100, py, px, pz, heading),
            Row(102, SpawnKind.Player, 48, "Vaelor", "Vaelor", 162.0f, -355.0f, 12.4f, 100, py, px, pz, heading),
            Row(103, SpawnKind.Pet, 39, "Aelindra's Pet", "Aelindra`s_pet00", 138.0f, -378.0f, 12.4f, 100, py, px, pz, heading),
            Row(104, SpawnKind.Mob, 24, "an aviak harrier", "an_aviak_harrier02", 80.0f, -445.0f, 16.0f, 100, py, px, pz, heading),
            Row(105, SpawnKind.Mob, 29, "a centaur charger", "a_centaur_charger01", 295.0f, -310.0f, 10.0f, 84, py, px, pz, heading),
            Row(106, SpawnKind.Mob, 32, "a cyclops", "a_cyclops03", 385.0f, -220.0f, 148.0f, 100, py, px, pz, heading),
            Row(111, SpawnKind.Mob, 31, "a cyclops", "a_cyclops04", 365.0f, -242.0f, 144.0f, 100, py, px, pz, heading),
            Row(107, SpawnKind.Player, 50, "Lyra", "Lyra", -10.0f, -510.0f, 11.0f, 92, py, px, pz, heading),
            Row(108, SpawnKind.Mob, 27, "a bull elephant", "a_bull_elephant00", -45.0f, -260.0f, 8.0f, 100, py, px, pz, heading),
            Row(109, SpawnKind.Mob, 19, "a gnoll reaver", "a_gnoll_reaver04", 320.0f, -590.0f, 22.0f, 100, py, px, pz, heading),
            Row(110, SpawnKind.Mob, 22, "a lioness", "a_lioness01", -120.0f, -390.0f, 12.0f, 100, py, px, pz, heading),
        };

        rows.Sort((a, b) => a.Distance.CompareTo(b.Distance));

        TrackAnnotation[] quillAnns =
        [
            new("epic:mag-sk-1", TrackAnnotationKind.Epic, "EPIC·MAG", "Pegasus Feather Cloak", "Quillmane", ["Pegasus Feather Cloak"]),
        ];
        TrackAnnotation[] cyclopsAnns =
        [
            new("bis:southkarana:journeymans-boots", TrackAnnotationKind.BiS, "BiS", "Journeyman's Boots (FEET)", "a cyclops", ["Journeyman's Boots"]),
        ];
        TrackAnnotation[] broonAnns =
        [
            new("bis:southkarana:giants-ring-of-might", TrackAnnotationKind.BiS, "BiS", "Giant's Ring of Might (FINGER)", "Broon", ["Giant's Ring of Might"]),
        ];

        var r101 = rows.First(r => r.SpawnId == 101);
        var r106 = rows.First(r => r.SpawnId == 106);
        var r111 = rows.First(r => r.SpawnId == 111);

        var hits = new List<TrackedHit>
        {
            new(101, SpawnKind.Mob, 35, "Quillmane", "Quillmane00", r101.Y, r101.X, r101.Z,
                r101.Distance, r101.Direction, "Quillmane", TrackEntry.MakeKey("Quillmane", TrackMatchMode.Exact), TrackMatchMode.Exact, quillAnns),
            new(106, SpawnKind.Mob, 32, "a cyclops", "a_cyclops03", r106.Y, r106.X, r106.Z,
                r106.Distance, r106.Direction, "cyclops", TrackEntry.MakeKey("cyclops", TrackMatchMode.Contains), TrackMatchMode.Contains, cyclopsAnns),
            new(111, SpawnKind.Mob, 31, "a cyclops", "a_cyclops04", r111.Y, r111.X, r111.Z,
                r111.Distance, r111.Direction, "cyclops", TrackEntry.MakeKey("cyclops", TrackMatchMode.Contains), TrackMatchMode.Contains, cyclopsAnns),
        };

        var missing = new List<TrackEntry>
        {
            new("Broon", TrackMatchMode.Exact, broonAnns),
        };

        var activeEntries = new List<TrackEntry>
        {
            new("Quillmane", TrackMatchMode.Exact, quillAnns),
            new("cyclops", TrackMatchMode.Contains, cyclopsAnns),
            new("Broon", TrackMatchMode.Exact, broonAnns),
        };

        var trackedIds = new HashSet<uint> { 101, 106, 111 };

        return new TrackerUiSnapshot(
            State: TrackerConnectionState.Connected,
            BuildId: "eql-demo-x64",
            Clients: [new GameProcessInfo(14820, Path.Combine(gameDir, "eqgame.exe"), IntPtr.Zero, "EverQuest")],
            SelectedPid: 14820,
            GameWindowHandle: IntPtr.Zero,
            GameDir: gameDir,
            ZoneName: "South Karana",
            ZoneFile: "southkarana",
            HeldName: string.Empty,
            InstanceId: 0,
            CharacterName: "Aelindra",
            Level: 50,
            PlayerY: py,
            PlayerX: px,
            PlayerZ: pz,
            LocText: $"{py:F2}, {px:F2}, {pz:F2}",
            Heading: heading,
            Hp: 2840,
            HpMax: 3200,
            HpRatio: 2840.0 / 3200.0,
            Mana: 1980,
            ManaMax: 2600,
            ManaRatio: 1980.0 / 2600.0,
            Hits: hits,
            MissingTrackedEntries: missing,
            Rows: rows,
            TotalLivingCount: 42,
            TrackedSpawnIds: trackedIds,
            IsPartialSnapshot: false,
            MapZoneFile: "southkarana",
            CanonicalZoneKey: "southkarana",
            CanonicalZoneName: "South Karana",
            IsRaidInstance: false,
            ActivePresetZoneKey: "southkarana",
            ActiveTrackEntries: activeEntries,
            OffsetSource: "pe-sig");
    }

    private static TrackerUiSnapshot BuildFilteredSnapshot(string gameDir)
    {
        var baseSnap = BuildDemoSnapshot(gameDir);
        var filteredRows = baseSnap.Rows.Where(r => r.SpawnId is 101 or 106 or 111 or 105).ToList();
        return baseSnap with
        {
            Rows = filteredRows,
        };
    }

    private static string CreateSyntheticMapDir(string root)
    {
        string gameDir = Path.Combine(root, "EQ");
        string mapsDir = Path.Combine(gameDir, "maps");
        string brewallDir = Path.Combine(mapsDir, "Brewall");
        Directory.CreateDirectory(brewallDir);

        // EQ map coords: mapX = -gameX, mapY = -gameY. Player is around (385, -142).
        const string mapText = """
L 100,-500,0, 700,-500,0, 120,145,180
L 700,-500,0, 720,150,0, 120,145,180
L 720,150,0, 80,180,0, 120,145,180
L 80,180,0, 100,-500,0, 120,145,180
L 140,-420,0, 390,-150,0, 180,150,100
L 390,-150,0, 620,-220,0, 180,150,100
L 390,-150,0, 330,110,0, 180,150,100
L 560,-460,0, 650,-380,0, 90,170,235
L 650,-380,0, 630,-110,0, 90,170,235
L 630,-110,0, 540,90,0, 90,170,235
L 430,-275,0, 470,-275,0, 210,175,95
L 470,-275,0, 470,-235,0, 210,175,95
L 470,-235,0, 430,-235,0, 210,175,95
L 430,-235,0, 430,-275,0, 210,175,95
L 210,-120,0, 265,-120,0, 185,120,210
L 265,-120,0, 265,-65,0, 185,120,210
L 265,-65,0, 210,-65,0, 185,120,210
L 210,-65,0, 210,-120,0, 185,120,210
P 448,-292,0, 235,210,130, 2, Aviak_Village
P 235,-135,0, 210,170,245, 2, Splitpaw_Spire
P 315,-340,0, 150,220,175, 2, Centaur_Camp
P 610,-160,0, 140,195,245, 2, Hermit_Hut
P 380,-470,0, 180,200,220, 2, North_Karana_Bridge
P 340,130,0, 180,200,220, 2, Lake_Rathe_Zone
""";

        File.WriteAllText(Path.Combine(mapsDir, "southkarana.txt"), mapText);
        File.WriteAllText(Path.Combine(brewallDir, "southkarana.txt"), mapText);
        return gameDir;
    }

    private sealed record CalloutSpec(int Number, Point Anchor, Point BadgeOffset, string Title, string Description, Point? ElbowPoint = null);

    private sealed class OffscreenHandle<T>(T window, Action<T> closeAction) : IDisposable where T : Window
    {
        public T Window { get; } = window;
        public void Dispose() => closeAction(Window);
    }
}
