using EQLTracker.Core.Map;
using Xunit;

namespace EQLTracker.Tests;

public sealed class MiniMapLabelLayoutTests
{
    private static (string Text, double Width, double Height) DummyMeasure(string label, int count, double dist)
    {
        string text = count > 1 ? $"{label} ×{count} · {dist:F0}" : $"{label} · {dist:F0}";
        return (text, text.Length * 6.5, 13.0);
    }

    [Fact]
    public void SmartMode_ClustersNearbySameNameMobsAndAvoidsAllOverlaps()
    {
        var markers = new List<MiniMapHitMarker>();
        // 10 identically named mobs crowded near (150, 150)
        for (int i = 0; i < 10; i++)
        {
            markers.Add(new MiniMapHitMarker(
                (uint)(i + 1),
                150 + (i % 3) * 8,
                150 + (i / 3) * 8,
                "a goblin",
                "a goblin",
                20 + i * 2,
                i == 0,
                i == 0 ? 0 : 2,
                0,
                0));
        }
        // Plus another distinct mob nearby
        markers.Add(new MiniMapHitMarker(99, 155, 155, "Lord Nagafen", "lord nagafen", 35, false, 1, 0, 0));

        var result = MiniMapLabelLayout.Compute(markers, 360, 360, "smart", DummyMeasure);

        // The 10 nearby goblins collapse into a single cluster pill with count x10, plus 1 pill for Lord Nagafen
        Assert.Equal(2, result.PlacedLabels.Count);
        Assert.Contains(result.PlacedLabels, p => p.PillText.Contains("×10", StringComparison.Ordinal));
        Assert.False(result.PlacedLabels[0].PillRect.Intersects(result.PlacedLabels[1].PillRect, margin: 0.5));
    }

    [Fact]
    public void SmartMode_CapsFloodSameNameAcrossMap()
    {
        var markers = new List<MiniMapHitMarker>();
        // 6 widely separated clusters of the exact same mob name
        for (int i = 0; i < 6; i++)
        {
            markers.Add(new MiniMapHitMarker(
                (uint)(i + 1),
                30 + i * 130 % 320,
                30 + i * 50,
                "a fire giant",
                "a fire giant",
                30 + i * 40,
                i == 0,
                i == 0 ? 0 : 2,
                0,
                0));
        }

        var result = MiniMapLabelLayout.Compute(markers, 400, 400, "smart", DummyMeasure);
        Assert.InRange(result.PlacedLabels.Count, 1, 3);
    }

    [Fact]
    public void NearestPerNameMode_EmitsOnePillPerDistinctName()
    {
        var markers = new[]
        {
            new MiniMapHitMarker(1, 50, 50, "a bat", "a bat", 15, true, 0, 0, 0),
            new MiniMapHitMarker(2, 250, 250, "a bat", "a bat", 120, false, 2, 0, 0),
            new MiniMapHitMarker(3, 180, 180, "a rat", "a rat", 60, false, 2, 0, 0),
        };

        var result = MiniMapLabelLayout.Compute(markers, 360, 360, "nearest_per_name", DummyMeasure);
        Assert.Equal(2, result.PlacedLabels.Count);
        Assert.Contains(result.PlacedLabels, p => p.LeadSpawnId == 1);
        Assert.Contains(result.PlacedLabels, p => p.LeadSpawnId == 3);
    }

    [Fact]
    public void CompactAllMode_ProducesZeroOverlappingPills()
    {
        var markers = Enumerable.Range(0, 8).Select(i =>
            new MiniMapHitMarker((uint)(i + 1), 160, 160 + i * 2, $"Mob{i}", $"mob{i}", 10 + i * 5, i == 0, i == 0 ? 0 : 2, 0, 0)).ToList();

        var result = MiniMapLabelLayout.Compute(markers, 360, 360, "compact_all", DummyMeasure);
        Assert.True(result.PlacedLabels.Count >= 2);
        for (int i = 0; i < result.PlacedLabels.Count; i++)
        {
            for (int j = i + 1; j < result.PlacedLabels.Count; j++)
            {
                Assert.False(result.PlacedLabels[i].PillRect.Intersects(result.PlacedLabels[j].PillRect, margin: 0.5));
            }
        }
    }
}
