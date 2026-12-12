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
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }
}
