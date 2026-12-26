using EQLTracker.Core.Map;
using Xunit;

namespace EQLTracker.Tests;

public sealed class MiniMapHeightAndWaypointTests
{
    [Theory]
    [InlineData(double.NaN, MiniMapHeightFilter.DefaultRange)]
    [InlineData(double.PositiveInfinity, MiniMapHeightFilter.DefaultRange)]
    [InlineData(-10, MiniMapHeightFilter.MinRange)]
    [InlineData(0, MiniMapHeightFilter.MinRange)]
    [InlineData(30, 30)]
    [InlineData(500, MiniMapHeightFilter.MaxRange)]
    public void ClampRange_ClampsAndHandlesNonFinite(double input, double expected)
    {
        Assert.Equal(expected, MiniMapHeightFilter.ClampRange(input));
    }

    [Fact]
    public void ClassifyPoint_RespectsEnabledAndBoundary()
    {
        Assert.Equal(HeightBand.InBand, MiniMapHeightFilter.ClassifyPoint(100f, 0f, 30, enabled: false));
        Assert.Equal(HeightBand.InBand, MiniMapHeightFilter.ClassifyPoint(30f, 0f, 30, enabled: true));
        Assert.Equal(HeightBand.InBand, MiniMapHeightFilter.ClassifyPoint(-30f, 0f, 30, enabled: true));
        Assert.Equal(HeightBand.Above, MiniMapHeightFilter.ClassifyPoint(30.1f, 0f, 30, enabled: true));
        Assert.Equal(HeightBand.Below, MiniMapHeightFilter.ClassifyPoint(-30.1f, 0f, 30, enabled: true));
        Assert.Equal(HeightBand.InBand, MiniMapHeightFilter.ClassifyPoint(float.NaN, 0f, 30, enabled: true));
    }

    [Fact]
    public void ClassifySegment_HandlesRampsAndOutOfBandSegments()
    {
        // Disabled
        Assert.Equal(HeightBand.InBand, MiniMapHeightFilter.ClassifySegment(80f, 120f, 0f, 25, enabled: false));

        // Fully inside band
        Assert.Equal(HeightBand.InBand, MiniMapHeightFilter.ClassifySegment(-10f, 15f, 0f, 25, enabled: true));

        // Ramp crossing from below to above band must remain visible (InBand)
        Assert.Equal(HeightBand.InBand, MiniMapHeightFilter.ClassifySegment(-60f, 60f, 0f, 25, enabled: true));

        // Endpoint touching band boundary
        Assert.Equal(HeightBand.InBand, MiniMapHeightFilter.ClassifySegment(25f, 70f, 0f, 25, enabled: true));

        // Entirely above or below
        Assert.Equal(HeightBand.Above, MiniMapHeightFilter.ClassifySegment(26f, 80f, 0f, 25, enabled: true));
        Assert.Equal(HeightBand.Below, MiniMapHeightFilter.ClassifySegment(-80f, -26f, 0f, 25, enabled: true));

        // Non-finite fallback
        Assert.Equal(HeightBand.InBand, MiniMapHeightFilter.ClassifySegment(float.NaN, 50f, 0f, 25, enabled: true));
    }

    [Fact]
    public void ElevationGlyph_MatchesBand()
    {
        Assert.Equal(string.Empty, MiniMapHeightFilter.ElevationGlyph(HeightBand.InBand));
        Assert.Equal("▲", MiniMapHeightFilter.ElevationGlyph(HeightBand.Above));
        Assert.Equal("▼", MiniMapHeightFilter.ElevationGlyph(HeightBand.Below));
    }

    [Fact]
    public void MiniMapWaypoint_MapPointToEqLoc_InvertsXYAndPreservesZ()
    {
        var (locY, locX, locZ) = MiniMapWaypoint.MapPointToEqLoc(125.5, -430.25, -42.5f);
        Assert.Equal(430.25f, locY, 3);
        Assert.Equal(-125.5f, locX, 3);
        Assert.Equal(-42.5f, locZ, 3);

        var (fbY, fbX, fbZ) = MiniMapWaypoint.MapPointToEqLoc(double.NaN, 10.0, float.NaN);
        Assert.Equal(-10.0f, fbY, 3);
        Assert.Equal(0f, fbX, 3);
        Assert.Equal(0f, fbZ, 3);
    }

    [Fact]
    public void MiniMapWaypoint_FormatWayCommand_UsesInvariantDecimals()
    {
        Assert.Equal("/way 123.45, -67.89, 10.00", MiniMapWaypoint.FormatWayCommand(123.45f, -67.89f, 10f));

        var wp = new MiniMapWaypoint(1.5f, -2.25f, 3.75f, "Camp");
        Assert.Equal("/way 1.50, -2.25, 3.75", wp.ToWayCommand());
        Assert.Equal("/way 0.00, 0.00, 0.00", MiniMapWaypoint.FormatWayCommand(float.NaN, float.PositiveInfinity, float.NegativeInfinity));
    }
}
