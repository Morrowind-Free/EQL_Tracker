using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Windows.Media;
using EQLTracker.App;
using EQLTracker.App.Platform;
using EQLTracker.App.UI.ViewModels;
using EQLTracker.Core.Config;
using EQLTracker.Core.Data;
using EQLTracker.Core.Map;
using EQLTracker.Core.Memory;
using EQLTracker.Core.Tracking;
using EQLTracker.Core.UI;
using Xunit;

namespace EQLTracker.Tests;

public sealed class AuditRegressionTests
{
    private static byte[] BuildSyntheticPe(byte[] textBytes, byte[] rdataBytes, byte[] dataBytes)
    {
        const int headerSize = 0x200;
        int textOff = headerSize;
        int rdataOff = textOff + textBytes.Length;
        int dataOff = rdataOff + rdataBytes.Length;
        byte[] blob = new byte[dataOff + dataBytes.Length];
        blob[0] = (byte)'M';
        blob[1] = (byte)'Z';
        const int eLfanew = 0x80;
        BinaryPrimitives.WriteInt32LittleEndian(blob.AsSpan(0x3C, 4), eLfanew);
        blob[eLfanew] = (byte)'P';
        blob[eLfanew + 1] = (byte)'E';
        BinaryPrimitives.WriteUInt16LittleEndian(blob.AsSpan(eLfanew + 6, 2), 3);
        BinaryPrimitives.WriteUInt16LittleEndian(blob.AsSpan(eLfanew + 20, 2), 0xF0);
        BinaryPrimitives.WriteUInt16LittleEndian(blob.AsSpan(eLfanew + 24, 2), 0x20B);
        BinaryPrimitives.WriteInt32LittleEndian(blob.AsSpan(eLfanew + 24 + 56, 4), 0x50000);

        int secOff = eLfanew + 24 + 0xF0;
        WriteSection(blob, secOff, ".text", 0x1000, textOff, textBytes.Length);
        WriteSection(blob, secOff + 40, ".rdata", 0x10000, rdataOff, rdataBytes.Length);
        WriteSection(blob, secOff + 80, ".data", 0x20000, dataOff, dataBytes.Length);

        textBytes.CopyTo(blob, textOff);
        rdataBytes.CopyTo(blob, rdataOff);
        dataBytes.CopyTo(blob, dataOff);
        return blob;
    }

    private static void WriteSection(byte[] blob, int off, string name, int va, int roff, int rsize)
    {
        Encoding.ASCII.GetBytes(name, blob.AsSpan(off, 8));
        BinaryPrimitives.WriteInt32LittleEndian(blob.AsSpan(off + 8, 4), Math.Max(0x1000, rsize));
        BinaryPrimitives.WriteInt32LittleEndian(blob.AsSpan(off + 12, 4), va);
        BinaryPrimitives.WriteInt32LittleEndian(blob.AsSpan(off + 16, 4), rsize);
        BinaryPrimitives.WriteInt32LittleEndian(blob.AsSpan(off + 20, 4), roff);
    }

    [Fact]
    public void PeSignatureLocator_TailBoundaryMatchesDoNotThrow_AndFindAsciiStringPrefersNulPreceded()
    {
        // Put Owner and Instance prefixes right at the tail of .text so a naive slice would OOB
        byte[] text = new byte[0x90];
        int call0 = 0x20;
        text[call0] = 0xFF; text[call0 + 1] = 0x90; text[call0 + 2] = 0x40; text[call0 + 3] = 0x01;
        text[call0 + 19] = 0xFF; text[call0 + 20] = 0x90; text[call0 + 21] = 0x48;
        text[call0 + 38] = 0xFF; text[call0 + 39] = 0x90; text[call0 + 40] = 0x50;
        text[call0 + 57] = 0xFF; text[call0 + 58] = 0x90; text[call0 + 59] = 0x58;
        int cmpOff = call0 + 65;
        text[cmpOff] = 0x48; text[cmpOff + 1] = 0x3B; text[cmpOff + 2] = 0x3D;
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(cmpOff + 3, 4), 0x20100 - (0x1000 + cmpOff + 7));

        // 8-byte LocateSpawnOwner signature at text.Length - 10 (only 2 bytes left, < 4 disp bytes)
        byte[] ownSig = [0x89, 0xB1, 0x58, 0x01, 0x00, 0x00, 0x89, 0xB1];
        ownSig.CopyTo(text, text.Length - 10);

        byte[] rdata = new byte[0x100];
        Encoding.ASCII.GetBytes("FooPGW_ChooseBtn\0", rdata.AsSpan(0x10));
        Encoding.ASCII.GetBytes("PGW_ChooseBtn\0", rdata.AsSpan(0x40));

        var pe = PeImage.Parse(BuildSyntheticPe(text, rdata, new byte[0x200]));
        var offsets = PeSignatureLocator.TryLocate(pe, new ClientBuildIdentity(100, 0, "tailtest123456"));
        Assert.NotNull(offsets);
        Assert.Null(offsets.SpawnOwner);
        Assert.Equal(0x10000 + 0x40, pe.FindAsciiStringRva("PGW_ChooseBtn"));
    }

    [Fact]
    public void RuntimeFallbackLocator_TryFindZoneRva_MaintainsPageAlignmentAcrossChunks()
    {
        // Guarded page at 0x20000; zone struct sits at 0x1F580..0x1F6C0 (straddling old unaligned chunk boundary)
        var mem = new FakeMemorySource();
        const ulong baseAddr = 0x100000;
        const int dataRva = 0x1000;
        const int dataSize = 0x30000;

        byte[] pageBeforeGuard = new byte[0x1000];
        int zoneOffInPage = 0x580;
        Encoding.ASCII.GetBytes("befallen", pageBeforeGuard.AsSpan(zoneOffInPage - 0x80));
        Encoding.ASCII.GetBytes("Befallen", pageBeforeGuard.AsSpan(zoneOffInPage));

        // Map all pages from 0x1000..0x31000 EXCEPT the guarded page at 0x20000 (relative 0x1F000? Let's make 0x20000 unmapped!)
        for (int rva = dataRva; rva < dataRva + dataSize; rva += 0x1000)
        {
            if (rva == dataRva + 0x20000) continue; // uncommitted/guarded page
            byte[] page = rva == dataRva + 0x1F000 ? pageBeforeGuard : new byte[0x1000];
            mem.Map(baseAddr + (ulong)rva, page);
        }

        int? found = RuntimeFallbackLocator.TryFindZoneRva(mem, baseAddr, dataRva, dataSize);
        Assert.Equal(dataRva + 0x1F000 + zoneOffInPage, found);
    }

    [Fact]
    public void WorldFrameValidator_AutoRelocationMonitor_And_OffsetCache_HandleEdgeCases()
    {
        var offsets = new MemoryOffsets
        {
            Build = new ClientBuildIdentity(100, 0, "abc123456789"),
            OffPlayer = 0x100,
            OffZone = 0x200,
            OffZoneFull = 0x300,
            SpawnLevel = 0x400,
        };
        var self = new PlayerInfo(0x1000, 1, "Hero", "Hero", 0, 0, 0, 0, 50, 100, 100, 1.0, 100, 100, 1.0, 0);
        var wsZone = new WorldFrame(self, [], "   ", "", "   ", 0, true, false);
        Assert.Equal(FrameIntegrityKind.TransientIncomplete, WorldFrameValidator.Evaluate(wsZone, offsets).Kind);

        var negLevel = new WorldFrame(self with { Level = -1 }, [], "Befallen", "befallen", "", 0, true, false);
        Assert.Equal(FrameIntegrityKind.Corrupt, WorldFrameValidator.Evaluate(negLevel, offsets).Kind);

        // Alternating Corrupt / Incomplete frames must still reach relocation
        var mon = new AutoRelocationMonitor();
        Assert.False(mon.RecordCorruptFrame(100, "signature", out _));
        Assert.False(mon.RecordIncompleteFrame(200, "signature", out _));
        Assert.False(mon.RecordCorruptFrame(300, "signature", out _));
        Assert.True(mon.RecordCorruptFrame(400, "signature", out bool skipSig));
        Assert.True(skipSig);

        // OffsetCache rejects mismatched or null Build.Sha256
        string tmp = Path.Combine(Path.GetTempPath(), $"eql_oc_test_{Guid.NewGuid():N}.json");
        try
        {
            var cache = new OffsetCache(tmp);
            cache.Save(offsets);
            string json = File.ReadAllText(tmp).Replace("abc123456789", "wrongsha0000", StringComparison.Ordinal);
            // Keep top-level dictionary key matching build, corrupt only inner Build.Sha256
            int second = json.IndexOf("wrongsha0000", StringComparison.Ordinal);
            string fixedTopKey = "abc123456789" + json[(second == 0 ? 0 : json.IndexOf("wrongsha0000", StringComparison.Ordinal) + 0)..];
            // Cleaner: write explicit mismatched JSON
            string mismatchedJson = """
            {
              "abc123456789": {
                "SchemaVersion": 1,
                "Build": { "FileSize": 100, "LastWriteUtcTicks": 0, "Sha256": null },
                "OffPlayer": 256,
                "Source": "signature"
              }
            }
            """;
            File.WriteAllText(tmp, mismatchedJson);
            Assert.Null(cache.TryGet(offsets.Build));
            cache.Invalidate("");
            Assert.Equal("unknown", new ClientBuildIdentity(100, 0, "").ShortBuildId);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    [Fact]
    public void TrackSet_PriorityBaseArticle_ManualKind_And_NoteSummaryEdgeCases()
    {
        var ts = new TrackSet();
        var epicAnn = new TrackAnnotation("epic:1", TrackAnnotationKind.Epic, "EPIC", "Mask");
        ts.AddOrMergeAnnotation("the froglok king", TrackMatchMode.Exact, epicAnn);
        ts.AddEntry("a froglok king", TrackMatchMode.Exact);

        // Entry 0 ("the froglok king") must win over Entry 1 ("a froglok king") even when "a froglok king" hits _plainMatchSet
        var matched = ts.FindMatchedEntry("a froglok king", "a_froglok_king00");
        Assert.NotNull(matched);
        Assert.Equal("the froglok king", matched.Label);

        var collected = new HashSet<string>(StringComparer.Ordinal);
        var combined = ts.FindAndCollectMatches("a froglok king", "a_froglok_king00", collected);
        Assert.Equal(matched.NormalizedKey, combined?.NormalizedKey);
        Assert.Equal(2, collected.Count);

        // Manual entries with Annotations == null are returned and removed for TrackAnnotationKind.Manual
        var tsManual = new TrackSet();
        tsManual.AddEntries(["Quillmane", "Broon", "Gorenaire"]);
        Assert.Equal(3, tsManual.GetEntriesByKind(TrackAnnotationKind.Manual).Count);
        Assert.Equal(3, tsManual.RemoveByAnnotationKind(TrackAnnotationKind.Manual));
        Assert.Equal(0, tsManual.Count);

        // FormatNoteSummary guards
        var entry = new TrackEntry("X", TrackMatchMode.Exact, [
            new("m", TrackAnnotationKind.Manual, "", ""),
            new("b", TrackAnnotationKind.Epic, "", ""),
            new("e", TrackAnnotationKind.Epic, "EPIC", "Note"),
        ]);
        Assert.Equal(string.Empty, entry.FormatNoteSummary(-1));
        Assert.Equal(string.Empty, entry.FormatNoteSummary(0));
        Assert.Equal("[EPIC] Note", entry.FormatNoteSummary(1));
    }

    [Fact]
    public void MiniMapLabelLayout_CullsOffScreenMarkers_AndRetainsLeadCluster()
    {
        static (string Text, double Width, double Height) Measure(string l, int c, double d)
        {
            string t = c > 1 ? $"{l} ×{c} · {d:F0}" : $"{l} · {d:F0}";
            return (t, t.Length * 6.0, 12.0);
        }

        var markers = new List<MiniMapHitMarker>
        {
            new(1, 5000, 5000, "OffscreenMob", "offscreenmob", 200, false, 2, 0, 0),
            new(2, 180, 180, "a goblin", "a goblin", 40, false, 2, 0, 0),
            new(3, 185, 185, "a goblin", "a goblin", 40, true, 0, 0, 0), // IsLead with equal distance
        };

        var result = MiniMapLabelLayout.Compute(markers, 360, 360, "smart", Measure);
        var only = Assert.Single(result.PlacedLabels);
        Assert.True(only.IsLead);
        Assert.Equal(3u, only.LeadSpawnId);
        Assert.DoesNotContain(1u, result.LabelledSpawnIds);
    }

    [Fact]
    public void BisRankingEngine_DeduplicatesMultiDropSourcesInTop6()
    {
        var items = new List<BisItemInfo>();
        // 8 drop sources for the exact same #1 item
        for (int i = 0; i < 8; i++)
        {
            items.Add(new BisItemInfo(
                "Uber Blade", "uber-blade", BisCategory.Weapon, 1, "PRIMARY", ["WAR"], "MAGIC",
                ["Slot: PRIMARY", "DMG: 50", "Atk Delay: 25"], "", $"Boss{i}", "Veeshan's Peak", "veeshan",
                DropInstanceType.Raid, "Uber Blade", $"Boss{i}", ExpansionEra.Kunark));
        }
        // Distinct #2 item
        items.Add(new BisItemInfo(
            "Second Blade", "second-blade", BisCategory.Weapon, 2, "PRIMARY", ["WAR"], "MAGIC",
            ["Slot: PRIMARY", "DMG: 40", "Atk Delay: 25"], "", "OtherBoss", "Old Sebilis", "sebilis",
            DropInstanceType.Normal, "Second Blade", "OtherBoss", ExpansionEra.Kunark));

        var ranked = BisRankingEngine.RankForEra(items, BisEraMode.Kunark55);
        var uberRows = ranked.Where(x => x.ItemName == "Uber Blade").ToList();
        var second = Assert.Single(ranked, x => x.ItemName == "Second Blade");

        Assert.All(uberRows, r =>
        {
            Assert.Equal(1, r.GlobalSlotRank);
            Assert.True(r.IsEndgameBiS);
        });
        Assert.Equal(2, second.GlobalSlotRank);
        Assert.True(second.IsEndgameBiS);
    }

    [Fact]
    public void GameDataCacheStore_RankedCacheCoherence_AndNormalizedNpcLookup()
    {
        var store = new GameDataCacheStore(Path.Combine(Path.GetTempPath(), $"eql_c_{Guid.NewGuid():N}"));
        store.SaveZoneBis("sebilis", [
            new BisItemInfo("Sebilis Blade", "sebilis-blade", BisCategory.Weapon, 1, "PRIMARY", ["WAR"], "MAGIC",
                ["Slot: PRIMARY", "DMG: 30", "Atk Delay: 25"], "", "Trakanon", "Old Sebilis", "sebilis",
                DropInstanceType.Raid, "Sebilis Blade", "Trakanon", ExpansionEra.Kunark),
        ], [], flushManifestImmediately: false);

        Assert.Single(store.GetBisForZone("sebilis", BisEraMode.Kunark55));
        store.ClearAll();
        Assert.Empty(store.GetBisForZone("sebilis", BisEraMode.Kunark55));
        Assert.Empty(store.GetAllBisRanked(BisEraMode.Kunark55));

        // Wiki alias + '#' prefix + leading article matching
        string json = """
        {
          "query": {
            "normalized": [{ "from": "Trakanon", "to": "Trakanon" }],
            "redirects": [{ "from": "Undead Trakanon", "to": "Trakanon" }],
            "pages": [{
              "title": "Trakanon",
              "revisions": [{
                "timestamp": "2026-01-01T00:00:00Z",
                "slots": { "main": { "content": "{{Namedmobpage\n| name = Trakanon\n| level = 65 | respawn_time = 24h\n| special = See Invis }} {{OtherTemplate}}" } }
              }]
            }]
          }
        }
        """;
        var parsed = EqlWikiClient.ParseQueryRevisionsJson(json);
        var summary = Assert.Single(parsed);
        Assert.Equal("See Invis", summary.SpecialText);
        Assert.Equal("24h", summary.RespawnText);
        store.MergeWikiSummaries(parsed, flushImmediately: false);

        Assert.NotNull(store.FindNpc("#Trakanon00"));
        Assert.NotNull(store.FindNpc("Undead Trakanon"));

        // Nested template cleanup
        Assert.Equal("foo baz", EqlWikiClient.CleanWikiMarkup("foo {{outer|x {{inner|y}} z}} baz"));
    }

    [Fact]
    public async Task GameDataSyncService_ManualBisToleratesSingleZoneError_AndBackgroundDisposeIsSafe()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"eql_sync_reg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            var store = new GameDataCacheStore(tmp);
            store.SaveZoneIndex([
                new ZoneIndexEntry("Broken Zone", "broken", "broken", false, ExpansionEra.Classic, 40),
                new ZoneIndexEntry("Good Zone", "good", "good", false, ExpansionEra.Kunark, 55),
            ]);

            using var handler = new StubHttpHandler((req, _) =>
            {
                string url = req.RequestUri?.ToString() ?? string.Empty;
                if (url.Contains("/zones/broken/", StringComparison.Ordinal))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
                if (url.Contains("/zones/good/", StringComparison.Ordinal))
                {
                    const string html = """
                        <section class="panel"><h2>Top Weapons</h2>
                          <ol><li class="loot-row" data-loot-name="Good Blade"><div class="rank">1</div><div class="loot-source">Good Boss (Raid)</div></li></ol>
                        </section>
                        <script id="zoneTooltipData" type="application/json">
                        {"itemTips":{"Good Blade":{"flags":"MAGIC","lines":["Slot: PRIMARY","DMG: 30","Atk Delay: 25"]}}}
                        </script>
                        """;
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(html, Encoding.UTF8, "text/html") });
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"eqldrops":{"rows":[]}}""", Encoding.UTF8, "application/json") });
            });

            var svc = new GameDataSyncService(store, handler);
            await svc.SyncManualAsync(CacheSyncScope.Bis, null);
            var good = Assert.Single(store.GetBisForZone("good", BisEraMode.Kunark55));
            Assert.Equal(DropInstanceType.Raid, good.InstanceMode);

            // Enable and quickly disable + dispose background warmup without ObjectDisposedException
            svc.SetBackgroundWarmupEnabled(true);
            await Task.Delay(50);
            svc.SetBackgroundWarmupEnabled(false);
            svc.Dispose();
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void Parsers_And_WindowPlacementMath_Regressions()
    {
        // EpicQuestParser: South Kaladim stays kaladima even if text mentions "north", "beast" doesn't flip cabwest, +coords accepted
        ZoneAliasRegistry.TryGetByBaseKey("kaladima", out var southKaladim);
        Assert.Equal("kaladima", EpicQuestParser.DisambiguateMultiPartZone("South Kaladim", "go north of the bank", "", southKaladim).BaseZoneKey);

        ZoneAliasRegistry.TryGetByBaseKey("cabwest", out var cabWest);
        Assert.Equal("cabwest", EpicQuestParser.DisambiguateMultiPartZone("Cabilis West", "kill the beast at least once", "", cabWest).BaseZoneKey);

        // RaceQuestParser: South Kaladim has Tumpy Irontoe (not Trumpy) & multi-zone race doesn't leak /loc
        var races = RaceQuestParser.BuildFromLivePages(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["barbarian"] = """<li class="route-step">Halas step at /loc 10, 20</li>""",
        });
        var kaladimStep = Assert.Single(races, r => r.RaceSlug == "human-half-elf-freeport" && r.CanonicalZoneKey == "kaladima");
        Assert.Equal("Tumpy Irontoe", kaladimStep.TargetNpc);
        var everfrostStep = Assert.Single(races, r => r.RaceSlug == "barbarian" && r.CanonicalZoneKey == "everfrost");
        Assert.Equal(string.Empty, everfrostStep.CoordsText);

        // WindowPlacementMath fractional DPI clamp stays inside WorkArea
        var area = new ScreenRect(-1092.8, 0, 480.5, 600);
        var (left, top) = WindowPlacementMath.FindBestPlacement(
            new ScreenRect(0, 0, 500, 600),
            480,
            400,
            [area],
            []);
        Assert.True(left >= area.Left && left + 480 <= area.Right + 0.01);
        Assert.True(top >= area.Top && top + 400 <= area.Bottom + 0.01);
    }

    [Fact]
    public void Win32ProcessMemory_IsProcessAlive_ReturnsTrueForCurrentProcess()
    {
        using var cur = Process.GetCurrentProcess();
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return;
        using var mem = Win32ProcessMemory.Open(new GameProcessInfo(cur.Id, exe, cur.MainWindowHandle, cur.ProcessName));
        Assert.True(mem.IsProcessAlive());
    }

    [Fact]
    public void CollectionReconciler_And_ViewModelSafetyGuards()
    {
        var col = new ObservableCollection<SpawnItemVm>();
        var row = new SpawnRow(1, SpawnKind.Mob, 10, "a bat", "a_bat00", float.NaN, float.PositiveInfinity, 0f, 100, double.NaN,
            new RelativeDirection(DirectionSlice.Ahead, VerticalPitch.Level, 0, 0));

        CollectionReconciler.Sync(col, [row], v => v.SpawnId, r => r.SpawnId, id => new SpawnItemVm(id),
            (vm, r) => vm.UpdateFromRow(r, false, "display", "en-US", 1, Brushes.Black, Brushes.Transparent, Brushes.Gray, Brushes.Red));

        Assert.Single(col);
        Assert.Equal("0", col[0].DistanceText);
        Assert.Equal("0, 0, 0", col[0].CoordsText);

        // Empty clear uses single Reset
        int resets = 0;
        col.CollectionChanged += (_, e) => { if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) resets++; };
        CollectionReconciler.Sync(col, Array.Empty<SpawnRow>(), v => v.SpawnId, r => r.SpawnId, id => new SpawnItemVm(id), (_, _) => { });
        Assert.Empty(col);
        Assert.Equal(1, resets);
    }

    [Fact]
    public void TrackerEngine_RequestRecompute_PreservesZoneAndWorksWhileCollapsed()
    {
        using var engine = new TrackerEngine(new AppSettings { SoundEnabled = true, PauseWhenCollapsed = true });
        TrackerUiSnapshot? lastSnap = null;
        engine.SnapshotUpdated += s => lastSnap = s;

        // Collapsed with no tracked targets resolves to Paused
        engine.SetUiPresence(new UiPresenceState(true, false, false, false, PauseWhenCollapsed: true));
        Assert.Equal(1, engine.AddTrackedNames("Quillmane", TrackMatchMode.Exact));

        var offsets = new MemoryOffsets
        {
            SchemaVersion = MemoryOffsets.CurrentSchemaVersion,
            Build = new ClientBuildIdentity(100, 0, "1234567890abcdef"),
            OffPlayer = 0x100,
        };
        var self = new PlayerInfo(0x1000, 1, "Me", "Me", 0, 0, 0, 0, 50, 100, 100, 1.0, 50, 100, 0.5, 0);
        var worldSK = new WorldFrame(self, [], "South Karana", "southkarana", "", 0, true, true);
        var worldBefallen = new WorldFrame(self, [], "Befallen", "befallen", "", 0, true, true);

        engine.BuildConnectedSnapshot(worldSK, offsets, [], 1, IntPtr.Zero, "", RefreshMode.TrackedOnly, updateChime: false, out _, out _);
        engine.BuildConnectedSnapshot(worldBefallen, offsets, [], 1, IntPtr.Zero, "", RefreshMode.TrackedOnly, updateChime: false, out _, out _);

        // Clearing tracked while collapsed (which transitions mode to Paused) must still emit a snapshot and keep Befallen active
        engine.ClearTracked();
        Assert.NotNull(lastSnap);
        Assert.Equal("befallen", lastSnap.CanonicalZoneKey);
        Assert.Empty(lastSnap.MissingTrackedEntries);

        lastSnap = null;
        engine.RequestRecompute();
        Assert.NotNull(lastSnap);
        Assert.Equal("befallen", lastSnap.CanonicalZoneKey);
    }

    [Fact]
    public void PeImage_FindRipLeaXrefs_HandlesBoundaryOffsetsAndMultipleMatches()
    {
        const int textVa = 0x1000;
        const int targetRva = 0x10000 + 0x20;
        byte[] text = new byte[0x40];

        // Match at offset 0
        text[0] = 0x48; text[1] = 0x8D; text[2] = 0x05;
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(3, 4), targetRva - (textVa + 0 + 7));

        // Match at offset 10 with 0x4C prefix
        text[10] = 0x4C; text[11] = 0x8D; text[12] = 0x15;
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(13, 4), targetRva - (textVa + 10 + 7));

        // Match at exact tail text.Length - 7
        int tailIdx = text.Length - 7;
        text[tailIdx] = 0x48; text[tailIdx + 1] = 0x8D; text[tailIdx + 2] = 0x0D;
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(tailIdx + 3, 4), targetRva - (textVa + tailIdx + 7));

        var pe = PeImage.Parse(BuildSyntheticPe(text, new byte[0x100], new byte[0x100]));
        var xrefs = pe.FindRipLeaXrefs(targetRva);
        Assert.Equal([0, 10, tailIdx], xrefs);
    }

    [Fact]
    public void SnapshotReader_RepeatedReadsReuseCachedNames_AndInvalidateOnByteMutation()
    {
        const ulong modBase = 0x140000000;
        const ulong playerAddr = 0x20000000;
        const ulong mobAddr = 0x20001000;

        byte[] data = new byte[0x300];
        BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(0x100, 8), playerAddr);
        Encoding.ASCII.GetBytes("Befallen\0", data.AsSpan(0x280));

        byte[] MakeActorBuf(ulong prev, ulong next, string intName, string dispName, uint spawnId)
        {
            byte[] buf = new byte[0x700];
            BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(MemoryOffsets.SpawnPrev, 8), prev);
            BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(MemoryOffsets.SpawnNext, 8), next);
            Encoding.ASCII.GetBytes(intName, buf.AsSpan(MemoryOffsets.SpawnInternal));
            Encoding.ASCII.GetBytes(dispName, buf.AsSpan(MemoryOffsets.SpawnDisplay));
            buf[MemoryOffsets.SpawnMarker] = 1;
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(MemoryOffsets.SpawnId, 4), spawnId);
            return buf;
        }

        byte[] playerBuf = new byte[0x700];
        BinaryPrimitives.WriteUInt64LittleEndian(playerBuf.AsSpan(MemoryOffsets.SpawnNext, 8), mobAddr);
        Encoding.ASCII.GetBytes("Me", playerBuf.AsSpan(MemoryOffsets.SpawnInternal));
        Encoding.ASCII.GetBytes("Me", playerBuf.AsSpan(MemoryOffsets.SpawnDisplay));
        BinaryPrimitives.WriteUInt32LittleEndian(playerBuf.AsSpan(MemoryOffsets.SpawnId, 4), 1);

        var mem = new FakeMemorySource();
        mem.Map(modBase, data);
        mem.Map(playerAddr, playerBuf);
        mem.Map(mobAddr, MakeActorBuf(playerAddr, 0, "a_skeleton00", "a skeleton", 777));

        var offsets = new MemoryOffsets
        {
            SchemaVersion = MemoryOffsets.CurrentSchemaVersion,
            Build = new ClientBuildIdentity(100, 0, "snapcache"),
            OffPlayer = 0x100,
            OffZone = 0x280,
        };

        var w1 = SnapshotReader.TryReadWorld(mem, modBase, offsets);
        var w2 = SnapshotReader.TryReadWorld(mem, modBase, offsets);
        Assert.NotNull(w1);
        Assert.NotNull(w2);
        Assert.Same(w1.Actors[0].DisplayName, w2.Actors[0].DisplayName);
        Assert.Same(w1.Actors[0].InternalName, w2.Actors[0].InternalName);

        // Mutate name bytes on the exact same SpawnId -> cache must invalidate immediately
        mem.Map(mobAddr, MakeActorBuf(playerAddr, 0, "a_ghoul00", "a ghoul", 777));
        var w3 = SnapshotReader.TryReadWorld(mem, modBase, offsets);
        Assert.NotNull(w3);
        Assert.Equal("a ghoul", w3.Actors[0].DisplayName);
        Assert.Equal("a_ghoul00", w3.Actors[0].InternalName);
    }

    [Fact]
    public async Task EqlWikiClient_FetchSummariesBatchAsync_SplitsLongTitlesIntoBoundedUrls()
    {
        var requestedUrls = new List<string>();
        using var handler = new StubHttpHandler((req, _) =>
        {
            requestedUrls.Add(req.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"query":{"pages":[]}}""", Encoding.UTF8, "application/json"),
            });
        });
        using var http = new HttpClient(handler);

        var titles = Enumerable.Range(0, 15)
            .Select(i => $"Very_Long_EverQuest_Entity_Title_Number_{i:D2}_" + new string('X', 140))
            .ToArray();

        await EqlWikiClient.FetchSummariesBatchAsync(http, titles, CancellationToken.None);

        Assert.True(requestedUrls.Count >= 2);
        Assert.All(requestedUrls, url => Assert.True(url.Length < 2000, $"URL too long: {url.Length}"));
    }

    [Fact]
    public async Task GameDataCacheStore_ConcurrentLoadAndClear_IsSafe()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"eql_conc_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            var store = new GameDataCacheStore(tmp);
            store.SaveZoneBis("sebilis", [
                new BisItemInfo("Sebilis Blade", "sebilis-blade", BisCategory.Weapon, 1, "PRIMARY", ["WAR"], "MAGIC",
                    ["Slot: PRIMARY", "DMG: 30", "Atk Delay: 25"], "", "Trakanon", "Old Sebilis", "sebilis",
                    DropInstanceType.Raid, "Sebilis Blade", "Trakanon", ExpansionEra.Kunark),
            ], [], flushManifestImmediately: true);

            var t1 = Task.Run(() =>
            {
                for (int i = 0; i < 10; i++)
                    store.LoadFromDisk();
            });
            var t2 = Task.Run(() =>
            {
                for (int i = 0; i < 10; i++)
                    store.ClearAll();
            });
            await Task.WhenAll(t1, t2);
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public async Task GameDataSyncService_PrioritizeZone_WakesIdleBackgroundWarmupImmediately()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"eql_wake_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            var store = new GameDataCacheStore(tmp);
            store.SaveEpics([
                new EpicStepTarget("WAR-1", "WAR", "Warrior", "Befallen", "befallen", false, 1, "Mob", QuestTargetKind.Kill, [], "Kill", "", "", [], null, []),
            ]);
            store.SaveRaces([
                new RaceQuestTarget("RACE-1", "dwarf", "Dwarf", "North Kaladim", "kaladimb", false, "NPC", QuestTargetKind.Talk, "Talk", "", "", null, []),
            ]);
            store.SaveZoneIndex([
                new ZoneIndexEntry("Chardok", "chardok", "chardok", false, ExpansionEra.Kunark, 55),
            ]);

            bool returnSuccess = false;
            var firstAttemptDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondAttemptDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var handler = new StubHttpHandler((req, _) =>
            {
                string url = req.RequestUri?.ToString() ?? string.Empty;
                if (url.Contains("/zones/chardok/", StringComparison.Ordinal))
                {
                    if (!Volatile.Read(ref returnSuccess))
                    {
                        firstAttemptDone.TrySetResult();
                        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
                    }
                    secondAttemptDone.TrySetResult();
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("<html></html>", Encoding.UTF8, "text/html"),
                    });
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"eqldrops":{"rows":[]}}""", Encoding.UTF8, "application/json"),
                });
            });

            using var svc = new GameDataSyncService(store, handler);
            svc.SetBackgroundWarmupEnabled(true);
            await firstAttemptDone.Task.WaitAsync(TimeSpan.FromSeconds(5));
            // Allow loop to pass the 650ms post-step delay and enter the 30s backoff idle wait
            await Task.Delay(900);

            Volatile.Write(ref returnSuccess, true);
            svc.PrioritizeZone(new ZoneIdentity("chardok", "chardok", "Chardok", "chardok", "Chardok", ZoneInstanceMode.Normal, "chardok"));
            await secondAttemptDone.Task.WaitAsync(TimeSpan.FromSeconds(3));
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }
}
