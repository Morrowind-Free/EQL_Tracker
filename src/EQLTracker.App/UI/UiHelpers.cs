using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace EQLTracker.App.UI;

internal static class UiHelpers
{
    public static bool HasAncestor<T>(DependencyObject? obj) where T : DependencyObject
    {
        DependencyObject? cur = obj;
        while (cur is not null)
        {
            if (cur is T) return true;
            cur = cur is Visual or Visual3D
                ? VisualTreeHelper.GetParent(cur)
                : LogicalTreeHelper.GetParent(cur);
        }
        return false;
    }

    public static bool IsOnAnyScreen(double left, double top)
    {
        double vw = SystemParameters.VirtualScreenWidth;
        double vh = SystemParameters.VirtualScreenHeight;
        double vl = SystemParameters.VirtualScreenLeft;
        double vt = SystemParameters.VirtualScreenTop;
        return left >= vl - 100 && left <= vl + vw - 60 && top >= vt - 20 && top <= vt + vh - 40;
    }

    public static Brush TryBrush(string key, Brush? fallback = null) =>
        Application.Current?.TryFindResource(key) as Brush ?? fallback ?? Brushes.Gray;

    public static Brush TryBrush(string key, Color fallbackColor)
    {
        if (Application.Current?.TryFindResource(key) is Brush b)
            return b;
        var fb = new SolidColorBrush(fallbackColor);
        fb.Freeze();
        return fb;
    }

    public static void SetTextIfChanged(TextBlock tb, string text)
    {
        if (!string.Equals(tb.Text, text, StringComparison.Ordinal))
            tb.Text = text;
    }

    public static void SetVisibilityIfChanged(UIElement el, Visibility visibility)
    {
        if (el.Visibility != visibility)
            el.Visibility = visibility;
    }
}
