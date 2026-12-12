using System.Windows.Media;

namespace EQLTracker.App.UI.Themes;

/// <summary>
/// Clean 24x24 vector path geometries so no emoji or system glyph font is required.
/// Frozen Geometry instances allow direct use with {x:Static} in XAML.
/// </summary>
public static class IconPaths
{
    public static readonly Geometry Radar = Parse("M12,2 A10,10 0 1,0 22,12 A10,10 0 0,0 12,2 Z M12,4 A8,8 0 1,1 4,12 A8,8 0 0,1 12,4 Z M12,7 A5,5 0 1,0 17,12 A5,5 0 0,0 12,7 Z M12,9 A3,3 0 1,1 9,12 A3,3 0 0,1 12,9 Z M12,12 L18.5,5.5");
    public static readonly Geometry Sun = Parse("M12,7 A5,5 0 1,0 12,17 A5,5 0 1,0 12,7 Z M12,1 L12,4 M12,20 L12,23 M4.22,4.22 L6.34,6.34 M17.66,17.66 L19.78,19.78 M1,12 L4,12 M20,12 L23,12 M4.22,19.78 L6.34,17.66 M17.66,6.34 L19.78,4.22");
    public static readonly Geometry Moon = Parse("M21,12.79 A9,9 0 1,1 11.21,3 A7,7 0 0,0 21,12.79 Z");
    public static readonly Geometry Bell = Parse("M18,8 A6,6 0 0,0 6,8 C6,15 3,17 3,17 L21,17 C21,17 18,15 18,8 Z M13.73,21 A2,2 0 0,1 10.27,21");
    public static readonly Geometry BellOff = Parse("M13.73,21 A2,2 0 0,1 10.27,21 M18.63,13 A17.89,17.89 0 0,1 18,8 A6,6 0 0,0 9.33,2.67 M6.26,6.26 A5.86,5.86 0 0,0 6,8 C6,15 3,17 3,17 L17,17 M1,1 L23,23");
    public static readonly Geometry Sliders = Parse("M4,21 L4,14 M4,10 L4,3 M12,21 L12,12 M12,8 L12,3 M20,21 L20,16 M20,12 L20,3 M1,14 L7,14 M9,8 L15,8 M17,16 L23,16");
    public static readonly Geometry Pin = Parse("M12,17 L12,22 M5,17 L19,17 L17,11 L17,5 L19,3 L5,3 L7,5 L7,11 Z");
    public static readonly Geometry ChevronUp = Parse("M6,15 L12,9 L18,15");
    public static readonly Geometry ChevronDown = Parse("M6,9 L12,15 L18,9");
    public static readonly Geometry Close = Parse("M18,6 L6,18 M6,6 L18,18");
    public static readonly Geometry Search = Parse("M11,3 A8,8 0 1,0 11,19 A8,8 0 1,0 11,3 Z M21,21 L16.65,16.65");
    public static readonly Geometry Filter = Parse("M22,3 L2,3 L10,12.46 L10,19 L14,21 L14,12.46 Z");
    public static readonly Geometry StarFilled = Parse("M12,2 L15.09,8.26 L22,9.27 L17,14.14 L18.18,21.02 L12,17.77 L5.82,21.02 L7,14.14 L2,9.27 L8.91,8.26 Z");
    public static readonly Geometry Refresh = Parse("M23,4 L23,10 L17,10 M1,20 L1,14 L7,14 M3.51,9 A9,9 0 0,1 18.36,5.64 L23,10 M1,14 L5.64,18.36 A9,9 0 0,0 20.49,15");
    public static readonly Geometry Shield = Parse("M12,2 L20,6 L20,12 C20,17 16.5,20.5 12,22 C7.5,20.5 4,17 4,12 L4,6 Z");
    public static readonly Geometry Copy = Parse("M9,9 H20 V20 H9 Z M5,15 H4 A2,2 0 0,1 2,13 V4 A2,2 0 0,1 4,2 H13 A2,2 0 0,1 15,4 V5");
    public static readonly Geometry ArrowUp = Parse("M12,19 L12,5 M5,12 L12,5 L19,12");
    public static readonly Geometry ArrowDown = Parse("M12,5 L12,19 M19,12 L12,19 L5,12");
    public static readonly Geometry MapFold = Parse("M1,6 L1,22 L8,18 L16,22 L23,18 L23,2 L16,6 L8,2 Z M8,2 L8,18 M16,6 L16,22");
    public static readonly Geometry Plus = Parse("M12,5 L12,19 M5,12 L19,12");

    private static Geometry Parse(string pathData)
    {
        var g = Geometry.Parse(pathData);
        g.Freeze();
        return g;
    }
}
