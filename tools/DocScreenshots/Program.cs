using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EQLTracker.App;
using EQLTracker.App.Platform;
using EQLTracker.App.UI.Map;
using EQLTracker.Core.Config;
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
                    GenerateLanguageSet(outDir, gameDir, settingsPath, "en-US");
                    GenerateLanguageSet(outDir, gameDir, settingsPath, "zh-CN");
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

    private static void GenerateLanguageSet(string outDir, string gameDir, string settingsPath, string lang)
    {
        bool en = string.Equals(lang, "en-US", StringComparison.OrdinalIgnoreCase);
        string suffix = en ? "en" : "zh";

        var baseSettings = new AppSettings
        {
            Theme = "Dark",
            Language = lang,
            BackgroundOpacity = 0.92,
            Topmost = false,
            SoundEnabled = true,
            Collapsed = false,
            WindowWidth = 560,
            WindowHeight = 640,
            NameMode = "display",
            SortBy = "distance",
            SortAscending = true,
            TrackedOnTop = true,
            ShowMob = true,
            ShowPlayer = true,
            ShowPet = true,
            MiniMapOpen = true,
            MiniMapWidth = 380,
            MiniMapHeight = 380,
            MiniMapZoom = 1.25,
            MiniMapAutoCenter = true,
            MiniMapShowLabels = true,
            MiniMapShowAllSpawns = true,
            MiniMapPack = "Brewall",
        };

        var snap = BuildDemoSnapshot(gameDir);

        // 1. Hero (MainWindow + MiniMapWindow side-by-side)
        using var mainHolder = CreateOffscreenMainWindow(settingsPath, baseSettings);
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
        main.ApplyPreviewState(
            baseSettings,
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

        // 5. Themes (Dark vs Light) + Collapsed Mini Pill Bar
        main.ApplyPreviewState(baseSettings, snap);
        PumpDispatcher();
        var darkShot = CaptureWindow(main);

        var lightSettings = baseSettings with { Theme = "Light", BackgroundOpacity = 0.94 };
        main.ApplyPreviewState(lightSettings, snap);
        PumpDispatcher();
        var lightShot = CaptureWindow(main);

        main.ApplyPreviewState(baseSettings with { Collapsed = true }, snap, collapsed: true);
        PumpDispatcher();
        var miniBarShot = CaptureWindow(main);

        SavePng(
            Path.Combine(outDir, $"themes-and-minibar-{suffix}.png"),
            ComposeThemesAndMiniBar(darkShot, lightShot, miniBarShot, en));
    }

    private static OffscreenHandle<MainWindow> CreateOffscreenMainWindow(string settingsPath, AppSettings settings)
    {
        var store = new SettingsStore(settingsPath);
        var win = new MainWindow(store, settings, smokeTestMode: true)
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
        var search = GetElementBounds(win, win.SearchBox);
        var kinds = GetElementBounds(win, win.BtnKindMob);
        var list = GetElementBounds(win, win.SpawnList);
        var footer = GetElementBounds(win, win.FooterBar);

        return
        [
            new(1, new Point(header.Right - 46, header.Top + 14), new Point(header.Right + 16, header.Top + 14),
                en ? "Header & Quick Controls" : "顶部状态与快捷控制栏",
                en ? "Live status dot, Mini-Map, Theme, EN/中, Sound, Opacity, Pin, Collapse."
                   : "连接状态点、小地图、主题、中/英、提示音、透明度、置顶与收起。"),
            new(2, new Point(telemetry.Right - 10, telemetry.Top + 26), new Point(telemetry.Right + 16, telemetry.Top + 26),
                en ? "Zone, Character & Vitals" : "区域、角色与实时状态",
                en ? "Public/Instance badge, zone name, click-to-copy /loc, HP & MP bars."
                   : "公共层/私人本标识、区域名、点击复制 /loc 坐标、HP/MP 条。"),
            new(3, new Point(tracked.Right - 10, tracked.Top + 26), new Point(tracked.Right + 16, tracked.Top + 26),
                en ? "Tracked Targets & Waiting" : "正在跟踪与蹲守队列",
                en ? "Real-time direction/distance, copy loc, untrack, and waiting-spawn tags."
                   : "命中目标实时方位距离、一键复制坐标、未刷出目标蹲守标签。"),
            new(4, new Point(search.Left + 4, search.Top + 13), new Point(-16, search.Top + 13),
                en ? "Search, + Track & Name Mode" : "搜索、+ 跟踪与名称模式",
                en ? "Live filter, + Track drawer, Display/Internal name switch, Adv. Filter."
                   : "即时名称过滤、+ 跟踪抽屉、界面名/内部名切换、高级筛选按钮。"),
            new(5, new Point(kinds.Left + 4, kinds.Top + 11), new Point(-16, kinds.Top + 11),
                en ? "Kind Chips & Sort Strip" : "目标类型与排序控制",
                en ? "Toggle NPC / Player / Pet / Tracked-only, sort by Dist / Lv / Name, Pin ★."
                   : "开关 怪/NPC、玩家、宠、仅跟踪；按距离/等级/名字排序及跟踪置顶。"),
            new(6, new Point(list.Right - 14, list.Top + 64), new Point(list.Right + 16, list.Top + 64),
                en ? "Live Spawn List" : "实时刷怪列表",
                en ? "Click any row to track/untrack. Drag column headers to reorder or resize."
                   : "点击任意行即可跟踪或取消；支持表头排序、拖拽调整列顺序与列宽。"),
            new(7, new Point(footer.Right - 30, footer.Top + 10), new Point(footer.Right + 16, footer.Top + 10),
                en ? "Footer, Re-locate & Resize" : "底栏计数、重定位与缩放",
                en ? "Listed / total spawn count, manual memory re-locate button, resize grip."
                   : "在列/总计目标数、手动重新定位内存按钮、右下角拖拽缩放手柄。"),
        ];
    }

    private static List<CalloutSpec> BuildDrawerCallouts(MainWindow win, bool en)
    {
        var trackDrawer = GetElementBounds(win, win.TrackAddDrawer);
        var matchMode = GetElementBounds(win, win.BtnTrackMatchMode);
        var advDrawer = GetElementBounds(win, win.AdvFilterDrawer);
        var advBtn = GetElementBounds(win, win.BtnAdvFilter);

        return
        [
            new(1, new Point(trackDrawer.Left + 12, trackDrawer.Top + 18), new Point(-16, trackDrawer.Top + 18),
                en ? "Pre-Spawn / Multi-Target Input" : "未刷出蹲守 / 多目标输入",
                en ? "Enter comma-separated names (e.g. Quillmane, Broon) and press Enter."
                   : "输入逗号分隔的目标名（如 Quillmane, Broon），回车加入本区记忆列表。"),
            new(2, new Point(matchMode.Left + matchMode.Width * 0.5, matchMode.Top + 12), new Point(trackDrawer.Right + 16, trackDrawer.Top + 18),
                en ? "Exact vs. Contains Mode" : "精准 vs. 包含匹配切换",
                en ? "Exact ignores case/underscores/trailing digits; Contains matches substrings."
                   : "精准模式自动忽略大小写/下划线/尾数字；包含模式只要包含关键词即命中。"),
            new(3, new Point(advBtn.Right - 4, advBtn.Top + 6), new Point(advBtn.Right + 22, advBtn.Top + 6),
                en ? "Active Filter Indicator" : "高级筛选激活指示点",
                en ? "A glowing dot appears whenever Exclude, Level, or Distance filters are set."
                   : "当设置了排除词、等级范围或距离范围时，图标右上角会亮起提示点。"),
            new(4, new Point(advDrawer.Right - 10, advDrawer.Top + 26), new Point(advDrawer.Right + 16, advDrawer.Top + 26),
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

        return
        [
            new(1, new Point(pack.Left + pack.Width * 0.5, pack.Top + 2), new Point(pack.Left + pack.Width * 0.5, -14),
                en ? "Zone Title & Map Pack" : "当前区域与地图包切换",
                en ? "Auto-discovers Default, Brewall, Good, etc. inside your EQ maps/ folder."
                   : "自动扫描游戏 maps/ 目录下的 Default、Brewall、Good 等地图包。"),
            new(2, new Point(center.Left + 36, center.Top + 2), new Point(center.Left + 36, -14),
                en ? "Center / Labels / All Spawns" : "居中 / 地标 / 全目标开关",
                en ? "Auto-follow player, toggle zone text labels, and show all filtered spawn dots."
                   : "自动跟随玩家居中、开关地图地标文字、显示全部已过滤目标圆点。"),
            new(3, new Point(canvas.Left + canvas.Width * 0.50, canvas.Top + canvas.Height * 0.50), new Point(canvas.Left - 18, canvas.Top + canvas.Height * 0.50),
                en ? "Player Arrow & Leader Line" : "玩家朝向箭头与引导线",
                en ? "Green arrow shows your facing; dashed gold line points to the nearest hit."
                   : "绿色箭头实时指示你的朝向，金色虚线自动连接距离最近的跟踪目标。"),
            new(4, new Point(canvas.Left + canvas.Width * 0.66, canvas.Top + canvas.Height * 0.34), new Point(canvas.Right + 18, canvas.Top + canvas.Height * 0.34),
                en ? "Tracked Target Marker" : "跟踪目标标记与距离胶囊",
                en ? "Highlighted pin with name & distance. Click any dot to track or untrack."
                   : "高亮圆环与名称距离标签；直接点击地图上的任意点即可跟踪/取消。"),
            new(5, new Point(hint.Left + 44, hint.Bottom - 2), new Point(hint.Left + 44, hint.Bottom + 16),
                en ? "Mouse Gestures & Resize" : "鼠标手势提示与缩放",
                en ? "Wheel to zoom, drag to pan, double-click to re-center, drag grip to resize."
                   : "滚轮缩放、左键拖拽平移、双击恢复跟随居中、右下角拖拽调整大小。"),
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
        const double pad = 34;
        const double gap = 30;
        const double legendW = 340;

        double totalW = pad * 2 + shotW + gap + legendW;
        double totalH = pad * 2 + Math.Max(shotH, 92 + callouts.Count * 74);

        return RenderVisual(totalW, totalH, dc =>
        {
            DrawCanvasBackdrop(dc, totalW, totalH);
            DrawWindowWithShadow(dc, shot, pad, pad);

            var leaderPen = FrozenPen("#D9F0B849", 1.5);
            var dotBrush = FrozenBrush("#F0B849");
            var dotBorder = FrozenPen("#131720", 1.0);

            // Numbered badges placed in clean margin/gutter with leader lines to anchors
            foreach (var c in callouts)
            {
                double ax = pad + c.Anchor.X;
                double ay = pad + c.Anchor.Y;
                double bx = Math.Clamp(pad + c.BadgeOffset.X, 16, pad + shotW + gap - 14);
                double by = Math.Clamp(pad + c.BadgeOffset.Y, 16, totalH - 16);
                dc.DrawLine(leaderPen, new Point(bx, by), new Point(ax, ay));
                dc.DrawEllipse(dotBrush, dotBorder, new Point(ax, ay), 3.2, 3.2);
                DrawBadge(dc, c.Number, bx, by);
            }

            // Right-hand legend card
            double lx = pad + shotW + gap;
            double ly = pad;
            double lh = totalH - pad * 2;
            var cardBrush = FrozenBrush("#161C28");
            var cardBorder = FrozenPen("#2B364B", 1.2);
            dc.DrawRoundedRectangle(cardBrush, cardBorder, new Rect(lx, ly, legendW, lh), 12, 12);

            DrawText(dc, legendTitle, lx + 18, ly + 16, 15, FontWeights.Bold, "#F3F6FA", legendW - 36);
            dc.DrawLine(FrozenPen("#263145", 1), new Point(lx + 18, ly + 44), new Point(lx + legendW - 18, ly + 44));

            double itemY = ly + 58;
            foreach (var c in callouts)
            {
                DrawBadge(dc, c.Number, lx + 30, itemY + 11);
                DrawText(dc, c.Title, lx + 50, itemY, 13, FontWeights.SemiBold, "#F0B849", legendW - 68);
                DrawText(dc, c.Description, lx + 50, itemY + 19, 11.5, FontWeights.Normal, "#A6B2C4", legendW - 68);
                itemY += 74;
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

            DrawText(dc, en ? "Dark Theme (Default)" : "深色主题（默认）", pad, pad, 14, FontWeights.SemiBold, "#F0B849", w);
            DrawWindowWithShadow(dc, darkShot, pad, pad + 26);

            DrawText(dc, en ? "Light Theme" : "浅色主题", pad + w + gap, pad, 14, FontWeights.SemiBold, "#60A5FA", w);
            DrawWindowWithShadow(dc, lightShot, pad + w + gap, pad + 26);

            double barLabelY = pad + 26 + h + 22;
            DrawText(
                dc,
                en ? "Collapsed Mini Pill Bar (Double-click header or click ▲ to toggle)" : "收起态迷你栏（双击标题栏或点击 ▲ 切换，自动进入低功耗跟踪）",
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
        dc.DrawText(ft, new Point(x, y));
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
            Row(107, SpawnKind.Player, 50, "Lyra", "Lyra", -10.0f, -510.0f, 11.0f, 92, py, px, pz, heading),
            Row(108, SpawnKind.Mob, 27, "a bull elephant", "a_bull_elephant00", -45.0f, -260.0f, 8.0f, 100, py, px, pz, heading),
            Row(109, SpawnKind.Mob, 19, "a gnoll reaver", "a_gnoll_reaver04", 320.0f, -590.0f, 22.0f, 100, py, px, pz, heading),
            Row(110, SpawnKind.Mob, 22, "a lioness", "a_lioness01", -120.0f, -390.0f, 12.0f, 100, py, px, pz, heading),
        };

        rows.Sort((a, b) => a.Distance.CompareTo(b.Distance));

        var hits = new List<TrackedHit>
        {
            new(101, SpawnKind.Mob, 35, "Quillmane", "Quillmane00", 245.0f, -492.0f, 14.0f,
                rows.First(r => r.SpawnId == 101).Distance,
                rows.First(r => r.SpawnId == 101).Direction,
                "Quillmane", TrackEntry.MakeKey("Quillmane", TrackMatchMode.Exact)),
            new(106, SpawnKind.Mob, 32, "a cyclops", "a_cyclops03", 385.0f, -220.0f, 148.0f,
                rows.First(r => r.SpawnId == 106).Distance,
                rows.First(r => r.SpawnId == 106).Direction,
                "cyclops", TrackEntry.MakeKey("cyclops", TrackMatchMode.Contains)),
        };

        var missing = new List<TrackEntry>
        {
            new("Broon", TrackMatchMode.Exact),
        };

        var trackedIds = new HashSet<uint> { 101, 106 };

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
            IsPartialSnapshot: false);
    }

    private static TrackerUiSnapshot BuildFilteredSnapshot(string gameDir)
    {
        var baseSnap = BuildDemoSnapshot(gameDir);
        var filteredRows = baseSnap.Rows.Where(r => r.SpawnId is 101 or 106 or 105).ToList();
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

    private sealed record CalloutSpec(int Number, Point Anchor, Point BadgeOffset, string Title, string Description);

    private sealed class OffscreenHandle<T>(T window, Action<T> closeAction) : IDisposable where T : Window
    {
        public T Window { get; } = window;
        public void Dispose() => closeAction(Window);
    }
}
