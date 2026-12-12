namespace EQLTracker.Core.Tracking;

public enum DirectionSlice
{
    Ahead = 0,
    AheadRight = 1,
    Right = 2,
    BackRight = 3,
    Behind = 4,
    BackLeft = 5,
    Left = 6,
    AheadLeft = 7,
}

public enum VerticalPitch
{
    Level = 0,
    Above = 1,
    Below = 2,
    DirectlyAbove = 3,
    DirectlyBelow = 4,
}

public readonly record struct RelativeDirection(
    DirectionSlice Slice,
    VerticalPitch Pitch,
    double Distance3D,
    double DistancePlanar)
{
    public string ArrowGlyph => Pitch switch
    {
        VerticalPitch.DirectlyAbove => "⬆",
        VerticalPitch.DirectlyBelow => "⬇",
        _ => Slice switch
        {
            DirectionSlice.Ahead => "↑",
            DirectionSlice.AheadRight => "↗",
            DirectionSlice.Right => "→",
            DirectionSlice.BackRight => "↘",
            DirectionSlice.Behind => "↓",
            DirectionSlice.BackLeft => "↙",
            DirectionSlice.Left => "←",
            DirectionSlice.AheadLeft => "↖",
            _ => "↑",
        }
    };
}

/// <summary>
/// EverQuest 0..512 heading math and 8-slice + elevation direction calculation.
/// </summary>
public static class DirectionMath
{
    private const double SliceWidth = 64.0;
    private const double HalfSlice = 32.0;
    private const double OverheadThreshold = 1.0;
    private static readonly double RiseSlope = Math.Tan(Math.PI / 8.0); // 22.5 degrees

    public static double HeadingDelta(double before, double after)
    {
        double diff = (after - before + 256.0) % 512.0;
        if (diff < 0) diff += 512.0;
        return diff - 256.0;
    }

    public static double AimHeading(double y0, double x0, double y1, double x1)
    {
        double raw = Math.Atan2(x1 - x0, y1 - y0) * (256.0 / Math.PI);
        double mod = raw % 512.0;
        return mod < 0 ? mod + 512.0 : mod;
    }

    public static RelativeDirection Compute(
        double y0, double x0, double z0, double heading,
        double y1, double x1, double z1)
    {
        double dy = y1 - y0;
        double dx = x1 - x0;
        double dz = z1 - z0;
        if (!double.IsFinite(dy) || !double.IsFinite(dx) || !double.IsFinite(dz))
            return new RelativeDirection(DirectionSlice.Ahead, VerticalPitch.Level, 0, 0);

        double safeHeading = double.IsFinite(heading) ? heading : 0.0;
        double planar = Math.Sqrt(dy * dy + dx * dx);
        double dist3d = Math.Sqrt(dy * dy + dx * dx + dz * dz);

        if (planar < OverheadThreshold)
        {
            if (dz >= OverheadThreshold)
                return new RelativeDirection(DirectionSlice.Ahead, VerticalPitch.DirectlyAbove, dist3d, planar);
            if (dz <= -OverheadThreshold)
                return new RelativeDirection(DirectionSlice.Ahead, VerticalPitch.DirectlyBelow, dist3d, planar);
            return new RelativeDirection(DirectionSlice.Ahead, VerticalPitch.Level, dist3d, planar);
        }

        double gap = HeadingDelta(safeHeading, AimHeading(y0, x0, y1, x1));
        if (!double.IsFinite(gap))
            return new RelativeDirection(DirectionSlice.Ahead, VerticalPitch.Level, dist3d, planar);

        int sliceIndex = ((int)Math.Floor((-gap + HalfSlice) / SliceWidth) % 8 + 8) % 8;
        var slice = (DirectionSlice)sliceIndex;

        VerticalPitch pitch = VerticalPitch.Level;
        if (Math.Abs(dz) > planar * RiseSlope)
            pitch = dz > 0 ? VerticalPitch.Above : VerticalPitch.Below;

        return new RelativeDirection(slice, pitch, dist3d, planar);
    }
}
