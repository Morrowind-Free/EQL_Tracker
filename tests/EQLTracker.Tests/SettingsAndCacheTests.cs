using EQLTracker.Core.Config;
using EQLTracker.Core.Memory;
using EQLTracker.Core.Tracking;
using Xunit;

namespace EQLTracker.Tests;

public sealed class SettingsAndCacheTests
{
    [Fact]
    public void SettingsStore_RoundTripsAndClamps()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"eql_tracker_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            var store = new SettingsStore(Path.Combine(tmp, "settings.json"));
            var original = new AppSettings
            {
                Theme = "Light",
                AccentColor = "Emerald",
                Language = "en-US",
                BackgroundOpacity = 0.75,
                ShowDonateButton = false,
                BackgroundCacheEnabled = false,
                MiniMapLabelMode = "nearest_per_name",
                MiniMapLabelFontSize = 11.5,
                MiniMapHeightFilterEnabled = true,
                MiniMapHeightRange = 45.0,
                UpdateDownloadMirror = "custom",
                UpdateCustomMirrorPrefix = "https://ghfast.top/",
                BisEra = "classic50",
                BisOnlyGlobalTop = false,
                GuideSelectedClasses = ["BRD", "ROG", "rog", " "],
                GuideEpicSelectedClasses = ["ROG", "WAR"],
                GuideBisSelectedClasses = ["ENC", "CLR", "clr"],
                GuideSelectedRaces = ["dark-elf", "iksar"],
                WindowWidth = 600,
                WindowHeight = 700,
                ShowPet = true,
                ShowPlayer = false,
                Contain = "darish",
                ColumnOrder = ["Star", "Name", "Distance", "Level", "Direction", "Coords"],
                ColumnWidths = new Dictionary<string, double> { ["Star"] = 30, ["Name"] = 200 },
            };
            store.Save(original);

            var loaded = store.Load();
            Assert.Equal("Light", loaded.Theme);
            Assert.Equal("Emerald", loaded.AccentColor);
            Assert.Equal("en-US", loaded.Language);
            Assert.Equal(0.75, loaded.BackgroundOpacity);
            Assert.False(loaded.ShowDonateButton);
            Assert.False(loaded.BackgroundCacheEnabled);
            Assert.Equal("nearest_per_name", loaded.MiniMapLabelMode);
            Assert.Equal(11.5, loaded.MiniMapLabelFontSize);
            Assert.True(loaded.MiniMapHeightFilterEnabled);
            Assert.Equal(45.0, loaded.MiniMapHeightRange);
            Assert.Equal("custom", loaded.UpdateDownloadMirror);
            Assert.Equal("https://ghfast.top/", loaded.UpdateCustomMirrorPrefix);
            Assert.Equal("classic50", loaded.BisEra);
            Assert.False(loaded.BisOnlyGlobalTop);
            Assert.Equal(["BRD", "ROG"], loaded.GuideSelectedClasses);
            Assert.Equal(["ROG", "WAR"], loaded.GuideEpicSelectedClasses);
            Assert.Equal(["ENC", "CLR"], loaded.GuideBisSelectedClasses);
            Assert.Equal(["dark-elf", "iksar"], loaded.GuideSelectedRaces);
            Assert.True(loaded.ShowPet);
            Assert.False(loaded.ShowPlayer);
            Assert.Equal("darish", loaded.Contain);
            Assert.Equal(["Star", "Name", "Distance", "Level", "Direction", "Coords"], loaded.ColumnOrder);
            Assert.Equal(200, loaded.ColumnWidths["Name"]);
            Assert.Equal(118, loaded.ColumnWidths["Coords"]);
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void OffsetCache_SavesLoadsAndInvalidatesBySha256()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"eql_tracker_cache_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            var cache = new OffsetCache(Path.Combine(tmp, "offsets-cache.json"));
            var build = new ClientBuildIdentity(16028280, 123456, "deadbeef1234567890");
            var offsets = new MemoryOffsets
            {
                SchemaVersion = MemoryOffsets.CurrentSchemaVersion,
                Build = build,
                OffPlayer = 0xFC2858,
                OffZone = 0xFCD380,
                SpawnLevel = 0x5D4,
                Source = "signature",
            };

            cache.Save(offsets);
            var hit = cache.TryGet(build);
            Assert.NotNull(hit);
            Assert.Equal("cache", hit.Source);
            Assert.Equal(0xFC2858, hit.OffPlayer);
            Assert.Equal(0x5D4, hit.SpawnLevel);

            cache.Invalidate(build.Sha256);
            Assert.Null(cache.TryGet(build));
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void OffsetCache_RejectsMissingOrMismatchedSchemaVersion()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"eql_tracker_schema_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            string cachePath = Path.Combine(tmp, "offsets-cache.json");
            var buildA = new ClientBuildIdentity(16028280, 123456, "sha_missing_version");
            var buildB = new ClientBuildIdentity(16028280, 123456, "sha_wrong_version");
            string json = $$"""
                {
                  "sha_missing_version": {
                    "Build": { "FileSize": 16028280, "LastWriteUtcTicks": 123456, "Sha256": "sha_missing_version" },
                    "OffPlayer": 16525400,
                    "OffZone": 16569216,
                    "Source": "signature"
                  },
                  "sha_wrong_version": {
                    "SchemaVersion": {{MemoryOffsets.CurrentSchemaVersion + 1}},
                    "Build": { "FileSize": 16028280, "LastWriteUtcTicks": 123456, "Sha256": "sha_wrong_version" },
                    "OffPlayer": 16525400,
                    "OffZone": 16569216,
                    "Source": "signature"
                  }
                }
                """;
            File.WriteAllText(cachePath, json);

            var cache = new OffsetCache(cachePath);
            Assert.Null(cache.TryGet(buildA));
            Assert.Null(cache.TryGet(buildB));
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void AppSettingsClamp_SanitizesNaNInfinityAndNullColumns()
    {
        var dirty = new AppSettings
        {
            Theme = "Unknown",
            Language = "fr-FR",
            BackgroundOpacity = double.NaN,
            WindowLeft = double.PositiveInfinity,
            WindowTop = double.NegativeInfinity,
            WindowWidth = double.NaN,
            WindowHeight = 99999,
            DistMin = double.NaN,
            DistMax = -50,
            LevelMin = -10,
            LevelMax = 999,
            MiniMapZoom = double.PositiveInfinity,
            MiniMapHeightRange = 999,
            UpdateDownloadMirror = "bad-mode",
            ColumnOrder = [null!, "Coords", "Coords", "InvalidCol"],
        };

        var clean = dirty.Clamp();
        Assert.Equal("Dark", clean.Theme);
        Assert.Equal("zh-CN", clean.Language);
        Assert.Equal(0.88, clean.BackgroundOpacity);
        Assert.Null(clean.WindowLeft);
        Assert.Null(clean.WindowTop);
        Assert.Equal(560, clean.WindowWidth);
        Assert.Equal(1400, clean.WindowHeight);
        Assert.Null(clean.DistMin);
        Assert.Equal(0, clean.DistMax);
        Assert.Equal(0, clean.LevelMin);
        Assert.Equal(255, clean.LevelMax);
        Assert.Equal(1.0, clean.MiniMapZoom);
        Assert.Equal(200.0, clean.MiniMapHeightRange);
        Assert.Equal("direct", clean.UpdateDownloadMirror);
        Assert.Equal("Coords", clean.ColumnOrder[0]);
        Assert.Equal(AppSettings.DefaultColumnOrder.Length, clean.ColumnOrder.Count);
    }

    [Fact]
    public void OffsetCache_RejectsCorruptOrOutOfBoundsOffsets()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"eql_tracker_corrupt_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            string cachePath = Path.Combine(tmp, "offsets-cache.json");
            var build = new ClientBuildIdentity(16028280, 123456, "corruptsha256");
            string json = $$"""
                {
                  "corruptsha256": {
                    "SchemaVersion": {{MemoryOffsets.CurrentSchemaVersion}},
                    "Build": { "FileSize": 16028280, "LastWriteUtcTicks": 123456, "Sha256": "corruptsha256" },
                    "OffPlayer": 16525400,
                    "SpawnLevel": -5
                  }
                }
                """;
            File.WriteAllText(cachePath, json);

            var cache = new OffsetCache(cachePath);
            Assert.Null(cache.TryGet(build));
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void SettingsStore_RoundTripsAndSanitizesZoneTrackPresets()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"eql_tracker_presets_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            var store = new SettingsStore(Path.Combine(tmp, "settings.json"));
            var original = new AppSettings
            {
                ZoneTrackPresets = new Dictionary<string, IReadOnlyList<TrackRuleSetting>>
                {
                    ["  SouthKarana "] =
                    [
                        new TrackRuleSetting(" Quillmane ", "exact"),
                        new TrackRuleSetting("quillmane", "EXACT"),
                        new TrackRuleSetting("cyclops", "contains"),
                        new TrackRuleSetting("  ", "exact"),
                        new TrackRuleSetting("a_lion01", "invalid_mode"),
                    ],
                    ["emptyzone"] = [],
                    ["   "] = [new TrackRuleSetting("ignored", "exact")],
                },
            };

            store.Save(original);
            var loaded = store.Load();

            Assert.Single(loaded.ZoneTrackPresets);
            Assert.True(loaded.ZoneTrackPresets.TryGetValue("southkarana", out var rules));
            Assert.NotNull(rules);
            Assert.Equal(3, rules.Count);
            Assert.Equal(new TrackRuleSetting("Quillmane", "exact"), rules[0]);
            Assert.Equal(new TrackRuleSetting("cyclops", "contains"), rules[1]);
            Assert.Equal(new TrackRuleSetting("a_lion01", "exact"), rules[2]);
            Assert.Equal(TrackMatchMode.Contains, rules[1].ToMatchMode());
            Assert.Equal(TrackMatchMode.Exact, rules[2].ToMatchMode());
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void AppSettingsClamp_SanitizesMiniMapPackAndMergesCaseVariantZonePresets()
    {
        var dirty = new AppSettings
        {
            MiniMapPack = @"..\secret\pack",
            ZoneTrackPresets = new Dictionary<string, IReadOnlyList<TrackRuleSetting>>(StringComparer.Ordinal)
            {
                ["SouthKarana"] = [new TrackRuleSetting("Quillmane", "exact")],
                [" southkarana "] = [new TrackRuleSetting("quillmane", "exact"), new TrackRuleSetting("cyclops", "contains")],
            },
        };

        var clean = dirty.Clamp();
        Assert.Equal("Default", clean.MiniMapPack);
        Assert.Equal("Default", (new AppSettings { MiniMapPack = @"C:\Windows" }).Clamp().MiniMapPack);
        Assert.Single(clean.ZoneTrackPresets);
        var rules = clean.ZoneTrackPresets["southkarana"];
        Assert.Equal(2, rules.Count);
        Assert.Equal("Quillmane", rules[0].Label);
        Assert.Equal("cyclops", rules[1].Label);
    }

    [Fact]
    public void AppSettingsClamp_SanitizesLegacyGuideTrackLabelsWithLevelMetadata()
    {
        var legacyAnn = new TrackAnnotation("bis:mob:kahaptra", TrackAnnotationKind.BiS, "BiS", "Enchanted Fine Steel Great Staff");
        var dirty = new AppSettings
        {
            ZoneTrackPresets = new Dictionary<string, IReadOnlyList<TrackRuleSetting>>(StringComparer.OrdinalIgnoreCase)
            {
                ["befallen"] =
                [
                    new TrackRuleSetting("Kahaptra Z`Taj (level 22)", "exact", [legacyAnn]),
                    new TrackRuleSetting("Manual Boss (note)", "exact", null), // manual rule is untouched
                ],
            },
        };

        var clean = dirty.Clamp();
        var befRules = clean.ZoneTrackPresets["befallen"];
        Assert.Equal(2, befRules.Count);
        Assert.Equal("Kahaptra Z`Taj", befRules[0].Label);
        Assert.Equal("Manual Boss (note)", befRules[1].Label);
    }

    [Fact]
    public async Task OffsetCache_ConcurrentSavesAndReadsDoNotThrow_AndRejectsCorruptSave()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"eql_tracker_cache_conc_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            var cache = new OffsetCache(Path.Combine(tmp, "offsets-cache.json"));
            var badBuild = new ClientBuildIdentity(0, 0, "bad");
            cache.Save(new MemoryOffsets
            {
                SchemaVersion = MemoryOffsets.CurrentSchemaVersion,
                Build = badBuild,
                OffPlayer = -1,
            });
            Assert.Null(cache.TryGet(badBuild));

            var build = new ClientBuildIdentity(16028280, 123456, "concurrentsha256");
            var tasks = Enumerable.Range(0, 12).Select(i => Task.Run(() =>
            {
                cache.Save(new MemoryOffsets
                {
                    SchemaVersion = MemoryOffsets.CurrentSchemaVersion,
                    Build = build,
                    OffPlayer = 0xFC2858 + i * 4,
                    Source = "signature",
                });
                _ = cache.TryGet(build);
            })).ToArray();
            await Task.WhenAll(tasks);

            var finalHit = cache.TryGet(build);
            Assert.NotNull(finalHit);
            Assert.InRange(finalHit.OffPlayer, 0xFC2858, 0xFC2858 + 11 * 4);
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public async Task SettingsStore_ConcurrentSavesDoNotThrow()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"eql_tracker_concurrent_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            var store = new SettingsStore(Path.Combine(tmp, "settings.json"));
            var tasks = Enumerable.Range(0, 12)
                .Select(i => Task.Run(() => store.Save(new AppSettings { WindowWidth = 400 + i })))
                .ToArray();
            await Task.WhenAll(tasks);

            var loaded = store.Load();
            Assert.InRange(loaded.WindowWidth, 400, 411);
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void FileStorage_WriteTextAtomic_CreatesDirCleansTempsAndOverwrites()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"eql_tracker_atomic_{Guid.NewGuid():N}");
        string target = Path.Combine(tmp, "nested", "data.txt");
        try
        {
            FileStorage.WriteTextAtomic(target, "first");
            Assert.Equal("first", File.ReadAllText(target));

            FileStorage.WriteTextAtomic(target, "second");
            Assert.Equal("second", File.ReadAllText(target));

            string[] leftover = Directory.GetFiles(Path.GetDirectoryName(target)!, "*.tmp");
            Assert.Empty(leftover);
        }
        finally
        {
            if (Directory.Exists(tmp))
                Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void SettingsStore_BacksUpCorruptJson_AndNormalizePreservesManualFlag()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"eql_corrupt_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            string settingsPath = Path.Combine(tmp, "settings.json");
            File.WriteAllText(settingsPath, "{ invalid json");
            var store = new SettingsStore(settingsPath);
            var loaded = store.Load();
            Assert.Equal("Dark", loaded.Theme);
            Assert.Single(Directory.GetFiles(tmp, "settings.json.corrupt.*.bak"));

            var clamped = new AppSettings
            {
                ZoneTrackPresets = new Dictionary<string, IReadOnlyList<TrackRuleSetting>>
                {
                    ["sebilis"] =
                    [
                        new TrackRuleSetting("Trakanon", "exact", [new TrackAnnotation("epic:BRD-29", EQLTracker.Core.Tracking.TrackAnnotationKind.Epic, "BRD", "Epic")]),
                        new TrackRuleSetting("Trakanon", "exact", null),
                    ],
                },
            }.Clamp();
            var anns = clamped.ZoneTrackPresets["sebilis"][0].Annotations;
            Assert.NotNull(anns);
            Assert.Contains(anns, a => a.Kind == TrackAnnotationKind.Manual);
            Assert.Contains(anns, a => a.Kind == TrackAnnotationKind.Epic);
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public async Task GameDataCacheStore_PersistsMigrationHandlesNullsAndConcurrentClear()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"eql_cache_mig_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            File.WriteAllText(Path.Combine(tmp, "manifest.json"), """{"SchemaVersion":1,"CachedZoneBisUtc":null}""");
            using (var fs = File.Create(Path.Combine(tmp, "wiki-entities.json.gz")))
            using (var gz = new System.IO.Compression.GZipStream(fs, System.IO.Compression.CompressionLevel.Fastest))
                System.Text.Json.JsonSerializer.Serialize(gz, new { Npcs = (object?)null, Items = (object?)null });

            var store = new EQLTracker.Core.Data.GameDataCacheStore(tmp);
            store.LoadFromDisk();
            Assert.Equal(4, store.GetManifest().SchemaVersion);

            // Migration persisted to disk as SchemaVersion 4
            string persistedJson = File.ReadAllText(Path.Combine(tmp, "manifest.json"));
            Assert.Contains("\"SchemaVersion\": 4", persistedJson, StringComparison.Ordinal);

            // Case-insensitive lookup works after reload
            store.SaveZoneBis("Sebilis", [], [], flushManifestImmediately: true);
            var reloaded = new EQLTracker.Core.Data.GameDataCacheStore(tmp);
            reloaded.LoadFromDisk();
            Assert.True(reloaded.HasBisForZone("sebilis", TimeSpan.FromDays(1)));
            Assert.True(reloaded.HasBisForZone("SEBILIS", TimeSpan.FromDays(1)));

            // Concurrent SaveZoneBis and ClearAll do not throw or deadlock
            var tasks = new List<Task>();
            for (int i = 0; i < 6; i++)
            {
                int idx = i;
                tasks.Add(Task.Run(() => reloaded.SaveZoneBis($"zone{idx}", [], [], flushManifestImmediately: true)));
                if (i % 2 == 0) tasks.Add(Task.Run(reloaded.ClearAll));
            }
            await Task.WhenAll(tasks);
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }
}
