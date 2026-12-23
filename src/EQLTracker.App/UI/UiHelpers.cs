using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using EQLTracker.Core.UI;
using WinForms = System.Windows.Forms;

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
        if (!double.IsFinite(left) || !double.IsFinite(top)) return false;
        try
        {
            var (sx, sy) = GetSystemDpiScale();
            var screens = WinForms.Screen.AllScreens;
            if (screens.Length > 0)
            {
                foreach (var screen in screens)
                {
                    double sl = screen.WorkingArea.Left / sx;
                    double st = screen.WorkingArea.Top / sy;
                    double sr = screen.WorkingArea.Right / sx;
                    double sb = screen.WorkingArea.Bottom / sy;
                    if (left >= sl - 100 && left <= sr - 60 && top >= st - 20 && top <= sb - 40)
                        return true;
                }
                return false;
            }
        }
        catch { }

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

    public static void PlaceWindowWithoutOverlap(
        Window popup,
        Window? owner,
        IEnumerable<Window>? otherOpenWindows = null,
        double gap = 12.0)
    {
        double pw = popup.Width > 0 ? popup.Width : (popup.ActualWidth > 0 ? popup.ActualWidth : 380);
        double ph = popup.Height > 0 ? popup.Height : (popup.ActualHeight > 0 ? popup.ActualHeight : 420);

        ScreenRect ownerRect;
        if (owner is not null)
        {
            double ow = owner.ActualWidth > 0 ? owner.ActualWidth : owner.Width;
            double oh = owner.ActualHeight > 0 ? owner.ActualHeight : owner.Height;
            ownerRect = new ScreenRect(owner.Left, owner.Top, ow, oh);
        }
        else
        {
            var wa = SystemParameters.WorkArea;
            ownerRect = new ScreenRect(wa.Right - 40, wa.Top + 60, 10, 10);
        }

        var workAreas = new List<ScreenRect>();
        try
        {
            var (sx, sy) = GetSystemDpiScale(owner);
            foreach (var screen in WinForms.Screen.AllScreens)
            {
                var r = screen.WorkingArea;
                workAreas.Add(new ScreenRect(
                    r.Left / sx,
                    r.Top / sy,
                    r.Width / sx,
                    r.Height / sy));
            }
        }
        catch { }

        if (workAreas.Count == 0)
        {
            var wa = SystemParameters.WorkArea;
            workAreas.Add(new ScreenRect(wa.Left, wa.Top, wa.Width, wa.Height));
        }

        var others = new List<ScreenRect>();
        if (otherOpenWindows is not null)
        {
            foreach (var w in otherOpenWindows)
            {
                if (w is null || ReferenceEquals(w, popup) || ReferenceEquals(w, owner) || !w.IsVisible)
                    continue;
                double ww = w.ActualWidth > 0 ? w.ActualWidth : w.Width;
                double wh = w.ActualHeight > 0 ? w.ActualHeight : w.Height;
                if (ww > 0 && wh > 0)
                    others.Add(new ScreenRect(w.Left, w.Top, ww, wh));
            }
        }

        var (left, top) = WindowPlacementMath.FindBestPlacement(ownerRect, pw, ph, workAreas, others, gap);
        popup.Left = left;
        popup.Top = top;
    }

    private const uint MonitorDefaultToPrimary = 1;
    private const int MdtEffectiveDpi = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X; public int Y; }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(NativePoint pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    private static (double ScaleX, double ScaleY) GetSystemDpiScale(Window? referenceWindow = null)
    {
        try
        {
            if (referenceWindow is not null &&
                PresentationSource.FromVisual(referenceWindow)?.CompositionTarget is { } target)
            {
                var m = target.TransformFromDevice;
                if (m.M11 > 0 && m.M22 > 0)
                    return (1.0 / m.M11, 1.0 / m.M22);
            }
            uint sysDpi = GetDpiForSystem();
            if (sysDpi > 0)
            {
                double s = sysDpi / 96.0;
                return (s, s);
            }
        }
        catch { }

        try
        {
            IntPtr hmon = MonitorFromPoint(new NativePoint { X = 0, Y = 0 }, MonitorDefaultToPrimary);
            if (hmon != IntPtr.Zero && GetDpiForMonitor(hmon, MdtEffectiveDpi, out uint dx, out uint dy) == 0 && dx > 0 && dy > 0)
                return (dx / 96.0, dy / 96.0);
        }
        catch { }
        return (1.0, 1.0);
    }
}
