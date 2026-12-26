using System.Collections.ObjectModel;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using EQLTracker.App;
using EQLTracker.App.UI.Map;
using EQLTracker.App.UI.Themes;
using EQLTracker.App.UI.ViewModels;
using EQLTracker.Core.Config;
using EQLTracker.Core.Memory;
using EQLTracker.Core.Tracking;
using EQLTracker.Core.UI;
using Xunit;

namespace EQLTracker.Tests;

public sealed class AppUiLogicTests
{
    private static TrackedHit MakeHit(uint id, string name) => new(
        id, SpawnKind.Mob, 20, name, name, 1, 2, 3, 10,
        new RelativeDirection(DirectionSlice.Ahead, VerticalPitch.Level, 10, 10),
        name, TrackEntry.MakeKey(name, TrackMatchMode.Exact));

    [Fact]
    public void CollectionReconciler_PreservesInstancesReordersAndHandlesDuplicateKeys()
    {
        var col = new ObservableCollection<TrackedHitVm>();
        var first = new[] { MakeHit(1u, "A"), MakeHit(2u, "B"), MakeHit(3u, "C") };
        CollectionReconciler.Sync(
            col,
            first,
            vm => vm.SpawnId,
            h => h.SpawnId,
            id => new TrackedHitVm(id),
            (vm, h) => vm.UpdateFromHit(h, "display", "en-US", "copy", "untrack"));

        var vm2 = col[1];
        Assert.Equal(3, col.Count);

        // Reorder + remove 1 + add 4 + duplicate key 2
        var second = new[] { MakeHit(3u, "C2"), MakeHit(2u, "B2"), MakeHit(2u, "DupIgnored"), MakeHit(4u, "D") };
        CollectionReconciler.Sync(
            col,
            second,
            vm => vm.SpawnId,
            h => h.SpawnId,
            id => new TrackedHitVm(id),
            (vm, h) => vm.UpdateFromHit(h, "display", "en-US", "copy", "untrack"));

        Assert.Equal([3u, 2u, 4u], col.Select(v => v.SpawnId));
        Assert.Same(vm2, col[1]); // Existing VM instance reused
        Assert.Equal("Lv20 B2", col[1].NameText);
    }

    [Fact]
    public void CollectionReconciler_SameOrderProducesZeroCollectionChangedEvents()
    {
        var col = new ObservableCollection<TrackedHitVm>();
        var items = new[] { MakeHit(1u, "A"), MakeHit(2u, "B"), MakeHit(3u, "C") };
        CollectionReconciler.Sync(col, items, v => v.SpawnId, h => h.SpawnId, id => new TrackedHitVm(id),
            (vm, h) => vm.UpdateFromHit(h, "display", "en-US", "copy", "untrack"));

        int collectionEvents = 0;
        col.CollectionChanged += (_, _) => collectionEvents++;

        CollectionReconciler.Sync(col, items, v => v.SpawnId, h => h.SpawnId, id => new TrackedHitVm(id),
            (vm, h) => vm.UpdateFromHit(h, "display", "en-US", "copy", "untrack"));

        Assert.Equal(0, collectionEvents);
    }

    [Fact]
    public void SpawnItemVm_QuantizedPartialRefresh_SuppressesSubUnitJitter()
    {
        var vm = new SpawnItemVm(42);
        var changedProps = new List<string?>();
        vm.PropertyChanged += (_, e) => changedProps.Add(e.PropertyName);

        var row1 = new SpawnRow(42, SpawnKind.Mob, 50, "a orc", "a_orc00", 100.1f, 200.1f, 10.1f, 100, 10.1,
            new RelativeDirection(DirectionSlice.Ahead, VerticalPitch.Level, 10.1, 10.1));
        vm.UpdateFromRow(row1, false, "display", "en-US", 1, Brushes.Black, Brushes.Transparent, Brushes.Gray, Brushes.Red);
        Assert.NotEmpty(changedProps);

        changedProps.Clear();
        // Sub-unit jitter should produce 0 PropertyChanged events
        var rowJitter = new SpawnRow(42, SpawnKind.Mob, 50, "a orc", "a_orc00", 100.2f, 200.2f, 10.2f, 100, 10.2,
            new RelativeDirection(DirectionSlice.Ahead, VerticalPitch.Level, 10.2, 10.2));
        vm.UpdateFromRow(rowJitter, false, "display", "en-US", 1, Brushes.Black, Brushes.Transparent, Brushes.Gray, Brushes.Red);
        Assert.Empty(changedProps);

        // Moving >= 1 unit updates only DistanceText and CoordsText
        var rowMoved = new SpawnRow(42, SpawnKind.Mob, 50, "a orc", "a_orc00", 102.0f, 200.2f, 10.2f, 100, 12.0,
            new RelativeDirection(DirectionSlice.Ahead, VerticalPitch.Level, 12.0, 12.0));
        vm.UpdateFromRow(rowMoved, false, "display", "en-US", 1, Brushes.Black, Brushes.Transparent, Brushes.Gray, Brushes.Red);
        Assert.Equal(["DistanceText", "CoordsText"], changedProps);
    }

    [Fact]
    public void ObservableItem_FiresPropertyChangedOnlyOnActualChange()
    {
        var vm = new MissingTrackedVm("exact:a lion");
        int events = 0;
        vm.PropertyChanged += (_, _) => events++;

        vm.UpdateFrom("Waiting: a_lion01", "Untrack");
        Assert.Equal(2, events);

        // Same values should not fire again
        vm.UpdateFrom("Waiting: a_lion01", "Untrack");
        Assert.Equal(2, events);
    }

    [Theory]
    [InlineData(0, 0, -1)]     // North (+Y) -> screen Up (-screenY)
    [InlineData(128, -1, 0)]   // West (+X) -> screen Left (-screenX)
    [InlineData(256, 0, 1)]    // South (-Y) -> screen Down (+screenY)
    [InlineData(384, 1, 0)]    // East (-X) -> screen Right (+screenX)
    public void MiniMapCanvas_HeadingToScreenVector_MatchesEqCoordinates(double heading, double expectedDx, double expectedDy)
    {
        var (dx, dy) = MiniMapCanvas.HeadingToScreenVector(heading);
        Assert.InRange(dx, expectedDx - 1e-6, expectedDx + 1e-6);
        Assert.InRange(dy, expectedDy - 1e-6, expectedDy + 1e-6);
    }

    [Fact]
    public void IconPaths_AllGeometriesAreValidAndFrozen()
    {
        var fields = typeof(IconPaths).GetFields(BindingFlags.Public | BindingFlags.Static);
        Assert.NotEmpty(fields);
        foreach (var f in fields)
        {
            var geo = Assert.IsAssignableFrom<Geometry>(f.GetValue(null));
            Assert.True(geo.IsFrozen, $"IconPaths.{f.Name} should be frozen.");
        }
    }

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void ThemePalettes_AllHexColorsParseInWpf(string theme)
    {
        var palette = ThemePalettes.GetPalette(theme, 0.88);
        foreach (var (key, hex) in palette)
        {
            var converted = ColorConverter.ConvertFromString(hex);
            Assert.IsType<Color>(converted);
        }
    }

    [Fact]
    public void TrackerEngine_DisposeIsIdempotentAndPostDisposeCallsDoNotThrow()
    {
        var engine = new TrackerEngine(new AppSettings { SoundEnabled = true });
        var row = new SpawnRow(
            100,
            SpawnKind.Mob,
            10,
            "a bat",
            "a_bat01",
            10f,
            20f,
            0f,
            100,
            10.0,
            new RelativeDirection(DirectionSlice.Ahead, VerticalPitch.Level, 0, 10.0));

        engine.ToggleTrackRow(row);
        engine.Dispose();
        engine.Dispose();

        engine.SetUiPresence(new UiPresenceState(false, false, false, false, true));
        engine.UpdateSettings(new AppSettings { SoundEnabled = false });
        engine.ToggleTrackRow(row);
        engine.UntrackEntry(TrackEntry.MakeKey("a bat", TrackMatchMode.Exact));
        engine.ClearTracked();
        engine.SelectPid(1234);
        engine.RequestRelocate();
    }

    [Fact]
    public void TrackerEngine_StartedEngineDisposesCleanlyAndIgnoresLatePresenceUpdates()
    {
        var engine = new TrackerEngine(new AppSettings { SoundEnabled = true });
        var row = new SpawnRow(
            101,
            SpawnKind.Mob,
            15,
            "a lion",
            "a_lion01",
            15f,
            25f,
            0f,
            100,
            15.0,
            new RelativeDirection(DirectionSlice.Ahead, VerticalPitch.Level, 0, 15.0));

        engine.ToggleTrackRow(row);
        engine.Start();
        engine.Dispose();
        engine.SetUiPresence(new UiPresenceState(false, false, false, false, true));
    }

    [Fact]
    public void TrackerEngine_AddTrackedNames_PreZoneAndClearDoNotThrow()
    {
        using var engine = new TrackerEngine(new AppSettings());
        Assert.Equal(2, engine.AddTrackedNames("Quillmane, a_lion01", TrackMatchMode.Exact));
        Assert.Equal(1, engine.AddTrackedNames("cyclops", TrackMatchMode.Contains));
        Assert.Equal(0, engine.AddTrackedNames("   ", TrackMatchMode.Exact));

        engine.UntrackEntry(TrackEntry.MakeKey("cyclops", TrackMatchMode.Contains));
        engine.ClearTracked();
    }

    [Fact]
    public void TrackerEngine_ZoneTransitionsPresetsAndBuildConnectedSnapshot()
    {
        using var engine = new TrackerEngine(new AppSettings { SoundEnabled = true });
        var presetsUpdates = new List<IReadOnlyDictionary<string, IReadOnlyList<TrackRuleSetting>>>();
        engine.ZonePresetsChanged += p => presetsUpdates.Add(p);

        // Pre-zone add should merge into first zone entered
        Assert.Equal(1, engine.AddTrackedNames("Quillmane", TrackMatchMode.Exact));

        var offsets = new MemoryOffsets
        {
            SchemaVersion = MemoryOffsets.CurrentSchemaVersion,
            Build = new ClientBuildIdentity(100, 0, "1234567890abcdef"),
            OffPlayer = 0x100,
        };
        var self = new PlayerInfo(0x1000, 1, "Me", "Me", 0, 0, 0, 0, 50, 100, 100, 1.0, 50, 100, 0.5, 0);
        var quillmane = new RawActor(0x2000, 2, SpawnKind.Mob, 35, "Quillmane", "Quillmane00", 10, 0, 0, 0, 100, 0, 1);
        var worldSK = new WorldFrame(self, [quillmane], "South Karana", "southkarana", "", 0, true, true);

        // First zone (Full mode): pre-zone rule matches, chime fires once, preset saved
        var snap1 = engine.BuildConnectedSnapshot(worldSK, offsets, [], 1, IntPtr.Zero, "", RefreshMode.Full, updateChime: true, out bool chime1, out _);
        Assert.True(chime1);
        Assert.Single(snap1.Hits);
        Assert.Contains(2u, snap1.TrackedSpawnIds);
        Assert.Empty(snap1.MissingTrackedEntries);
        Assert.True(engine.CurrentSettings.ZoneTrackPresets.ContainsKey("southkarana"));

        // UI UpdateSettings with stale ZoneTrackPresets must not overwrite engine presets
        engine.UpdateSettings(new AppSettings { Language = "en-US" });
        Assert.True(engine.CurrentSettings.ZoneTrackPresets.ContainsKey("southkarana"));

        // Second frame same zone -> no duplicate chime; TrackedOnly mode omits Rows but keeps Hits & TrackedSpawnIds
        var snap2 = engine.BuildConnectedSnapshot(worldSK, offsets, [], 1, IntPtr.Zero, "", RefreshMode.TrackedOnly, updateChime: true, out bool chime2, out _);
        Assert.False(chime2);
        Assert.True(snap2.IsPartialSnapshot);
        Assert.Empty(snap2.Rows);
        Assert.Single(snap2.Hits);
        Assert.Contains(2u, snap2.TrackedSpawnIds);

        // Transition to another zone without presets clears active track set, preserves southkarana preset
        var worldBefallen = new WorldFrame(self, [], "Befallen", "befallen", "", 0, true, true);
        var snap3 = engine.BuildConnectedSnapshot(worldBefallen, offsets, [], 1, IntPtr.Zero, "", RefreshMode.Full, updateChime: true, out bool chime3, out _);
        Assert.False(chime3);
        Assert.Empty(snap3.Hits);
        Assert.Empty(snap3.MissingTrackedEntries);
        Assert.True(engine.CurrentSettings.ZoneTrackPresets.ContainsKey("southkarana"));
    }

    [Fact]
    public void MainWindow_MergeMiniMapSettings_PreservesNonMiniMapAndPresets()
    {
        var presets = new Dictionary<string, IReadOnlyList<TrackRuleSetting>>(StringComparer.OrdinalIgnoreCase)
        {
            ["befallen"] = [new TrackRuleSetting("Gynok", "exact")],
        };
        var current = new AppSettings
        {
            Theme = "Light",
            Language = "en-US",
            ZoneTrackPresets = presets,
            MiniMapZoom = 1.0,
            MiniMapPack = "Default",
        };
        var miniMap = new AppSettings
        {
            Theme = "Dark",
            Language = "zh-CN",
            MiniMapZoom = 2.5,
            MiniMapAutoCenter = false,
            MiniMapPack = "Brewall",
            MiniMapHeightFilterEnabled = true,
            MiniMapHeightRange = 50.0,
        };

        var merged = MainWindow.MergeMiniMapSettings(current, miniMap);
        Assert.Equal("Light", merged.Theme);
        Assert.Equal("en-US", merged.Language);
        Assert.True(merged.ZoneTrackPresets.ContainsKey("befallen"));
        Assert.Equal(2.5, merged.MiniMapZoom);
        Assert.False(merged.MiniMapAutoCenter);
        Assert.Equal("Brewall", merged.MiniMapPack);
        Assert.True(merged.MiniMapHeightFilterEnabled);
        Assert.Equal(50.0, merged.MiniMapHeightRange);
    }

    [Fact]
    public void TrackedHitVm_And_MiniMapHeading_HandleDegradedLevelAndNaN()
    {
        var vm = new TrackedHitVm(7);
        var hit = new TrackedHit(
            7, SpawnKind.Mob, 0, "a bat", "a_bat01", 1, 2, 3, 10,
            new RelativeDirection(DirectionSlice.Ahead, VerticalPitch.Level, 10, 10),
            "a bat");
        vm.UpdateFromHit(hit, "display", "en-US", "copy", "untrack");
        Assert.Equal("a bat", vm.NameText);

        var (dx, dy) = MiniMapCanvas.HeadingToScreenVector(double.NaN);
        Assert.Equal(0, dx, 6);
        Assert.Equal(-1, dy, 6);
    }

    [Fact]
    public void WikiLauncher_IsAllowedExternalToolUrl_EnforcesStrictAllowlist()
    {
        Assert.True(EQLTracker.App.UI.Controls.WikiLauncher.IsAllowedExternalToolUrl(EQLTracker.App.UI.Controls.WikiLauncher.EpicAtlasUrl));
        Assert.True(EQLTracker.App.UI.Controls.WikiLauncher.IsAllowedExternalToolUrl("https://morrowind-free.github.io/eql-epic-atlas/index.html"));
        Assert.False(EQLTracker.App.UI.Controls.WikiLauncher.IsAllowedExternalToolUrl("http://morrowind-free.github.io/eql-epic-atlas/"));
        Assert.False(EQLTracker.App.UI.Controls.WikiLauncher.IsAllowedExternalToolUrl("https://morrowind-free.github.io/other-repo/"));
        Assert.False(EQLTracker.App.UI.Controls.WikiLauncher.IsAllowedExternalToolUrl("https://evil.example.com/eql-epic-atlas/"));
        Assert.False(EQLTracker.App.UI.Controls.WikiLauncher.IsAllowedExternalToolUrl("https://morrowind-free.github.io:8443/eql-epic-atlas/"));
        Assert.False(EQLTracker.App.UI.Controls.WikiLauncher.IsAllowedExternalToolUrl("https://user@morrowind-free.github.io/eql-epic-atlas/"));
    }

    [Fact]
    public void DonateWindow_IsAllowedSponsorUrl_EnforcesExactHttpsAfdianPage()
    {
        Assert.True(EQLTracker.App.UI.Windows.DonateWindow.IsAllowedSponsorUrl("https://afdian.com/a/morrowind-free"));
        Assert.False(EQLTracker.App.UI.Windows.DonateWindow.IsAllowedSponsorUrl("http://afdian.com/a/morrowind-free"));
        Assert.False(EQLTracker.App.UI.Windows.DonateWindow.IsAllowedSponsorUrl("https://afdian.com/a/someone-else"));
        Assert.False(EQLTracker.App.UI.Windows.DonateWindow.IsAllowedSponsorUrl("https://evil.example.com/a/morrowind-free"));
        Assert.False(EQLTracker.App.UI.Windows.DonateWindow.IsAllowedSponsorUrl("https://user@afdian.com/a/morrowind-free"));
        Assert.False(EQLTracker.App.UI.Windows.DonateWindow.IsAllowedSponsorUrl("https://afdian.com:8443/a/morrowind-free"));
    }
}