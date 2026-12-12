using EQLTracker.Core.Tracking;
using Xunit;

namespace EQLTracker.Tests;

public sealed class DirectionMathTests
{
    [Theory]
    [InlineData(10, 0, DirectionSlice.Ahead)]
    [InlineData(10, 10, DirectionSlice.AheadLeft)]
    [InlineData(0, 10, DirectionSlice.Left)]
    [InlineData(-10, 10, DirectionSlice.BackLeft)]
    [InlineData(-10, 0, DirectionSlice.Behind)]
    [InlineData(-10, -10, DirectionSlice.BackRight)]
    [InlineData(0, -10, DirectionSlice.Right)]
    [InlineData(10, -10, DirectionSlice.AheadRight)]
    public void EightSlicesAroundHeadingZero(double y, double x, DirectionSlice expected)
    {
        var dir = DirectionMath.Compute(0, 0, 0, 0, y, x, 0);
        Assert.Equal(expected, dir.Slice);
        Assert.Equal(VerticalPitch.Level, dir.Pitch);
    }

    [Fact]
    public void VerticalPitch_DetectsAboveBelowAndOverhead()
    {
        Assert.Equal(VerticalPitch.Above, DirectionMath.Compute(0, 0, 0, 0, 10, 0, 10).Pitch);
        Assert.Equal(VerticalPitch.Below, DirectionMath.Compute(0, 0, 0, 0, 10, 0, -10).Pitch);
        Assert.Equal(VerticalPitch.Level, DirectionMath.Compute(0, 0, 0, 0, 10, 0, 2).Pitch);
        Assert.Equal(VerticalPitch.DirectlyAbove, DirectionMath.Compute(0, 0, 0, 0, 0, 0, 20).Pitch);
        Assert.Equal(VerticalPitch.DirectlyBelow, DirectionMath.Compute(0, 0, 0, 0, 0, 0, -20).Pitch);
    }

    [Theory]
    [InlineData(128, 0, 10, DirectionSlice.Ahead)]    // Facing West (+X)
    [InlineData(128, -10, 0, DirectionSlice.Left)]    // South (-Y) is Left when facing West
    [InlineData(128, 10, 0, DirectionSlice.Right)]    // North (+Y) is Right when facing West
    [InlineData(256, -10, 0, DirectionSlice.Ahead)]   // Facing South (-Y)
    [InlineData(384, 0, -10, DirectionSlice.Ahead)]   // Facing East (-X)
    [InlineData(-64, 10, -10, DirectionSlice.Ahead)]  // Negative wraparound heading
    [InlineData(576, 10, 10, DirectionSlice.Ahead)]   // >512 wraparound heading
    public void NonZeroAndWrappedHeadings_ComputeExpectedSlice(double heading, double y, double x, DirectionSlice expected)
    {
        var dir = DirectionMath.Compute(0, 0, 0, heading, y, x, 0);
        Assert.Equal(expected, dir.Slice);
    }

    [Fact]
    public void NonFiniteInputs_DoNotThrowAndReturnSafeFallback()
    {
        var d1 = DirectionMath.Compute(0, 0, 0, double.NaN, 10, 0, 0);
        Assert.Equal(DirectionSlice.Ahead, d1.Slice);

        var d2 = DirectionMath.Compute(0, 0, 0, 0, double.NaN, 10, 0);
        Assert.Equal(0, d2.Distance3D);
        Assert.Equal(DirectionSlice.Ahead, d2.Slice);
    }
}
