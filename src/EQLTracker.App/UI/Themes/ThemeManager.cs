using System.Windows;
using System.Windows.Media;
using EQLTracker.Core.UI;

namespace EQLTracker.App.UI.Themes;

public static class ThemeManager
{
    private const int PaletteDictionaryIndex = 0;

    public static void Apply(string themeName, double backgroundOpacity, string? accentColor = null)
    {
        var palette = ThemePalettes.GetPalette(themeName, backgroundOpacity, accentColor);
        var dict = new ResourceDictionary();

        foreach (var (key, hex) in palette)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex)!;
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            dict[key] = brush;
        }

        if (Application.Current is not null &&
            Application.Current.Resources.MergedDictionaries.Count > PaletteDictionaryIndex)
        {
            Application.Current.Resources.MergedDictionaries[PaletteDictionaryIndex] = dict;
        }
    }
}
