namespace EQLTracker.Core.Map;

public enum HeightBand
{
    InBand = 0,
    Above = 1,
    Below = 2,
}

/// <summary>
/// Pure Z-axis height-band classification for multi-floor dungeon mini-map filtering.
/// </summary>
public static class MiniMapHeightFilter
{
    public const double DefaultRange = 30.0;
    public const double MinRange = 5.0;
    public const double MaxRange = 200.0;

    public static double ClampRange(double range) =>
        double.IsFinite(range) ? Math.Clamp(range, MinRange, MaxRange) : DefaultRange;

    public static HeightBand ClassifyPoint(float itemZ, float playerZ, double range, bool enabled = true)
    {
        if (!enabled || !float.IsFinite(itemZ) || !float.IsFinite(playerZ))
            return HeightBand.InBand;

        double clamped = ClampRange(range);
        double dz = (double)itemZ - playerZ;
        if (Math.Abs(dz) <= clamped)
            return HeightBand.InBand;

        return dz > 0 ? HeightBand.Above : HeightBand.Below;
    }

    public static HeightBand ClassifySegment(float z1, float z2, float playerZ, double range, bool enabled = true)
    {
        if (!enabled || !float.IsFinite(z1) || !float.IsFinite(z2) || !float.IsFinite(playerZ))
            return HeightBand.InBand;

        double clamped = ClampRange(range);
        double bandMin = playerZ - clamped;
        double bandMax = playerZ + clamped;

        double segMin = Math.Min(z1, z2);
        double segMax = Math.Max(z1, z2);

        if (segMax >= bandMin && segMin <= bandMax)
            return HeightBand.InBand;

        return segMin > bandMax ? HeightBand.Above : HeightBand.Below;
    }

    public static string ElevationGlyph(HeightBand band) => band switch
    {
        HeightBand.Above => "▲",
        HeightBand.Below => "▼",
        _ => string.Empty,
    };
}
