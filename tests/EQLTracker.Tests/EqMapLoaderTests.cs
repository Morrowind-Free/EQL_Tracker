using EQLTracker.Core.Map;
using Xunit;

namespace EQLTracker.Tests;

public sealed class EqMapLoaderTests
{
    [Fact]
    public void ParseLine_ParsesLinesAndLabelsCorrectly()
    {
        var lines = new List<EqMapLine>();
        var labels = new List<EqMapLabel>();

        EqMapLoader.ParseLine("L -10.5, 20.0, 0.0, 30.5, -40.0, 5.0, 128, 64, 255", lines, labels);
        EqMapLoader.ParseLine("P -533.0000, -1612.0000, -695.0000,  150, 0, 200,  3,  Portal_to_Quest_Room", lines, labels);

        Assert.Single(lines);
        Assert.Equal(-10.5f, lines[0].X1);
        Assert.Equal(30.5f, lines[0].X2);
        Assert.Equal(128, lines[0].R);

        Assert.Single(labels);
        Assert.Equal("Portal to Quest Room", labels[0].Text);
        Assert.Equal(3, labels[0].Size);
    }

    [Fact]
    public void LoadRealLocalMap_ParsesAirplaneAndLayers()
    {
        const string gameDir = @"E:\EverQuest Legends";
        if (!Directory.Exists(Path.Combine(gameDir, "maps")))
            return;

        var packs = EqMapLoader.DiscoverPacks(gameDir);
        Assert.Contains("Default", packs);

        var loader = new EqMapLoader();
        var data = loader.LoadZone(gameDir, "Default", "airplane");
        Assert.False(data.IsEmpty);
        Assert.True(data.Lines.Count > 100);
        Assert.True(data.Labels.Count > 10);

        var raidData = loader.LoadZone(gameDir, "Default", "veeshan_eqlraidgroup");
        Assert.False(raidData.IsEmpty);
        Assert.Equal("veeshan", raidData.ZoneFile);
        Assert.True(raidData.Lines.Count > 100);
    }

    [Fact]
    public void BuildZoneCandidates_And_LoadZone_ResolveRaidAndFallbackMaps()
    {
        var cands = EqMapLoader.BuildZoneCandidates("veeshan_eqlraidgroup", "veeshan");
        Assert.Equal(["veeshan_eqlraidgroup", "veeshan"], cands);

        var eqlCands = EqMapLoader.BuildZoneCandidates("permafrosteql_eqlraidgroup", null);
        Assert.Equal(["permafrosteql_eqlraidgroup", "permafrosteql", "permafrost"], eqlCands);

        string tmp = Path.Combine(Path.GetTempPath(), $"eql_raidmap_test_{Guid.NewGuid():N}");
        string maps = Path.Combine(tmp, "maps");
        string brewall = Path.Combine(maps, "Brewall");
        Directory.CreateDirectory(brewall);
        try
        {
            File.WriteAllText(Path.Combine(maps, "veeshan.txt"), "L 0,0,0, 50,50,0, 0,0,0\n");
            File.WriteAllText(Path.Combine(brewall, "veeshan.txt"), "L 0,0,0, 100,100,0, 0,0,0\n");
            File.WriteAllText(Path.Combine(brewall, "sebilis.txt"), "L 0,0,0, 150,150,0, 0,0,0\n");
            File.WriteAllText(Path.Combine(brewall, "sebilis_eqlraidgroup.txt"), "L 0,0,0, 200,200,0, 0,0,0\n");
            File.WriteAllText(Path.Combine(maps, "permafrost.txt"), "L 0,0,0, 300,300,0, 0,0,0\n");

            var loader = new EqMapLoader();

            // Suffixed raid zone resolves in chosen pack (Brewall) before Default
            var veeshanRaid = loader.LoadZone(tmp, "Brewall", "veeshan_eqlraidgroup");
            Assert.Equal("veeshan", veeshanRaid.ZoneFile);
            Assert.Equal(100f, veeshanRaid.MaxX);

            // Exact raid-specific map file takes precedence over base map
            var sebilisRaid = loader.LoadZone(tmp, "Brewall", "sebilis_eqlraidgroup");
            Assert.Equal("sebilis_eqlraidgroup", sebilisRaid.ZoneFile);
            Assert.Equal(200f, sebilisRaid.MaxX);

            // WorldData fallbackZoneFile resolves even when primary zoneFile has unrelated name
            var unrelated = loader.LoadZone(tmp, "Brewall", "customraid", "veeshan");
            Assert.Equal("veeshan", unrelated.ZoneFile);
            Assert.Equal(100f, unrelated.MaxX);

            // permafrosteql falls back to permafrost in Default when not in Brewall
            var perma = loader.LoadZone(tmp, "Brewall", "permafrosteql");
            Assert.Equal("permafrost", perma.ZoneFile);
            Assert.Equal(300f, perma.MaxX);
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void ParseLine_RejectsNaNAndEmptyLabel_ClampsColors()
    {
        var lines = new List<EqMapLine>();
        var labels = new List<EqMapLabel>();

        EqMapLoader.ParseLine("L NaN, 0, 0, 10, 10, 0, 0, 0, 0", lines, labels);
        EqMapLoader.ParseLine("L 0, 0, 0, 10, 10, 0, -5, 300, 128", lines, labels);
        EqMapLoader.ParseLine("P 10, 20, 0, 10, 20, 30, 2,   ", lines, labels);

        Assert.Single(lines);
        Assert.Equal(0, lines[0].R);
        Assert.Equal(255, lines[0].G);
        Assert.Equal(128, lines[0].B);
        Assert.Empty(labels);
    }

    [Fact]
    public async Task DiscoverPacks_AndLoadZone_HandleSortingFallbackAndPathTraversal()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"eql_map_test_{Guid.NewGuid():N}");
        string maps = Path.Combine(tmp, "maps");
        Directory.CreateDirectory(Path.Combine(maps, "Default"));
        Directory.CreateDirectory(Path.Combine(maps, "ZPack"));
        Directory.CreateDirectory(Path.Combine(maps, "APack"));
        try
        {
            File.WriteAllText(Path.Combine(maps, "crushbone_2.txt"), "L 0,0,0, 100,200,0, 255,0,0\n");

            var packs = EqMapLoader.DiscoverPacks(tmp);
            Assert.Equal(["Default", "APack", "ZPack"], packs);

            var loader = new EqMapLoader();
            // Fallback from APack to Default even when only _2.txt exists
            var data = loader.LoadZone(tmp, "APack", "crushbone");
            Assert.Single(data.Lines);
            Assert.Equal(100f, data.MaxX);

            // Path traversal rejected
            var bad = loader.LoadZone(tmp, "Default", "../secret");
            Assert.True(bad.IsEmpty);

            // Path traversal in packName falls back to Default
            var fallbackFromBadPack = loader.LoadZone(tmp, "../evil", "crushbone");
            Assert.Equal("Default", fallbackFromBadPack.PackName);
            Assert.Single(fallbackFromBadPack.Lines);

            // Concurrent LoadZone calls on shared loader
            var results = await Task.WhenAll(Enumerable.Range(0, 8)
                .Select(_ => Task.Run(() => loader.LoadZone(tmp, "Default", "crushbone"))));
            Assert.All(results, r => Assert.Single(r.Lines));

            // "." and invalid chars rejected; empty results are not permanently cached
            Assert.Equal("Default", EqMapLoader.NormalizePackName("."));
            Assert.Equal("Default", EqMapLoader.NormalizePackName("bad*pack"));
            Assert.True(loader.LoadZone(tmp, "Default", "latezone").IsEmpty);
            File.WriteAllText(Path.Combine(maps, "latezone.txt"), "L 0,0,0, 10,10,0, 0,255,0\n");
            Assert.Single(loader.LoadZone(tmp, "Default", "latezone").Lines);
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }
}
