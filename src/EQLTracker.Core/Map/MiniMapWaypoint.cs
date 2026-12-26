using System.Globalization;

namespace EQLTracker.Core.Map;

/// <summary>
/// Temporary user-placed navigation waypoint on the mini-map, stored in EverQuest world (Y, X, Z) coordinates.
/// </summary>
public sealed record MiniMapWaypoint(float Y, float X, float Z, string? Label = null)
{
    public string ToWayCommand() => FormatWayCommand(Y, X, Z);

    public static string FormatWayCommand(float y, float x, float z)
    {
        float safeY = float.IsFinite(y) ? y : 0f;
        float safeX = float.IsFinite(x) ? x : 0f;
        float safeZ = float.IsFinite(z) ? z : 0f;
        return string.Format(
            CultureInfo.InvariantCulture,
            "/way {0:F2}, {1:F2}, {2:F2}",
            safeY,
            safeX,
            safeZ);
    }

    /// <summary>
    /// Converts EQ map file coordinates (mapX = -locX, mapY = -locY) back to EQ world (LocY, LocX, LocZ).
    /// </summary>
    public static (float LocY, float LocX, float LocZ) MapPointToEqLoc(double mapX, double mapY, float fallbackZ)
    {
        float locY = double.IsFinite(mapY) ? (float)(-mapY) : 0f;
        float locX = double.IsFinite(mapX) ? (float)(-mapX) : 0f;
        float locZ = float.IsFinite(fallbackZ) ? fallbackZ : 0f;
        return (locY, locX, locZ);
    }
}
