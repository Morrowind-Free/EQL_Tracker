using EQLTracker.Core.UI;
using Xunit;

namespace EQLTracker.Tests;

public sealed class WindowPlacementMathTests
{
    [Fact]
    public void FindBestPlacement_PlacesBesideOwnerWithoutOverlap()
    {
        var workArea = new ScreenRect(0, 0, 1920, 1040);
        var owner = new ScreenRect(1340, 60, 560, 640); // Right side of screen

        var (left, top) = WindowPlacementMath.FindBestPlacement(owner, 340, 410, [workArea], []);
        var placed = new ScreenRect(left, top, 340, 410);

        Assert.Equal(0.0, placed.IntersectionArea(owner));
        Assert.True(placed.Right <= owner.Left); // Placed cleanly to the left of MainWindow
    }

    [Fact]
    public void FindBestPlacement_AvoidsExistingOpenPopups()
    {
        var workArea = new ScreenRect(0, 0, 1920, 1040);
        var owner = new ScreenRect(1340, 60, 560, 640);
        var existing = new ScreenRect(988, 60, 340, 410); // Occupying left-top slot next to owner

        var (left, top) = WindowPlacementMath.FindBestPlacement(owner, 340, 410, [workArea], [existing]);
        var placed = new ScreenRect(left, top, 340, 410);

        Assert.Equal(0.0, placed.IntersectionArea(owner));
        Assert.Equal(0.0, placed.IntersectionArea(existing));
    }

    [Fact]
    public void FindBestPlacement_UsesSecondaryMonitorWhenPrimaryIsTight()
    {
        var mon1 = new ScreenRect(0, 0, 800, 600);
        var mon2 = new ScreenRect(800, 0, 1280, 1024);
        var owner = new ScreenRect(100, 50, 600, 520); // Leaves too little room for a 480x560 popup on mon1

        var (left, top) = WindowPlacementMath.FindBestPlacement(owner, 480, 560, [mon1, mon2], []);
        var placed = new ScreenRect(left, top, 480, 560);

        Assert.Equal(0.0, placed.IntersectionArea(owner));
        Assert.True(placed.Left >= mon2.Left);
    }

    [Fact]
    public void FindBestPlacement_PicksMinimumOverlapWhenScreenTooSmall()
    {
        var tinyWorkArea = new ScreenRect(0, 0, 700, 700);
        var owner = new ScreenRect(120, 60, 560, 620);

        var (left, top) = WindowPlacementMath.FindBestPlacement(owner, 340, 410, [tinyWorkArea], []);
        var placed = new ScreenRect(left, top, 340, 410);

        // Should hug left edge (x=12) to minimize overlap with owner (starting at x=120)
        Assert.Equal(12, left);
        Assert.True(placed.IntersectionArea(owner) < 340 * 410 * 0.65);
    }

    [Fact]
    public void FindBestPlacement_HandlesEmptyWorkAreasNonFiniteAndNegativeMonitors()
    {
        var owner = new ScreenRect(100, 100, 400, 400);
        var emptyRes = WindowPlacementMath.FindBestPlacement(owner, 300, 300, [], []);
        Assert.True(double.IsFinite(emptyRes.Left) && double.IsFinite(emptyRes.Top));

        var nanRes = WindowPlacementMath.FindBestPlacement(
            new ScreenRect(double.NaN, double.PositiveInfinity, -5, 400),
            double.NaN, 300, [new ScreenRect(0, 0, 1920, 1040)], [], double.NaN);
        Assert.True(double.IsFinite(nanRes.Left) && double.IsFinite(nanRes.Top));

        var negMonitor = new ScreenRect(-1920, 0, 1920, 1040);
        var negOwner = new ScreenRect(-600, 100, 500, 500);
        var (nl, nt) = WindowPlacementMath.FindBestPlacement(negOwner, 300, 400, [negMonitor], []);
        var negPlaced = new ScreenRect(nl, nt, 300, 400);
        Assert.Equal(0.0, negPlaced.IntersectionArea(negOwner));
        Assert.True(nl >= negMonitor.Left && negPlaced.Right <= negMonitor.Right);

        var tiny = new ScreenRect(0, 0, 200, 200);
        var (tl, tt) = WindowPlacementMath.FindBestPlacement(new ScreenRect(0, 0, 100, 100), 400, 400, [tiny], []);
        Assert.Equal(0.0, tl);
        Assert.Equal(0.0, tt);
    }
}
