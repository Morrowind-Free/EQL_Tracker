using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace EQLTracker.App.Platform;

/// <summary>
/// Keeps EverQuest as the foreground active window when clicking rows, buttons, or dragging the overlay.
/// Only allows activation when clicking directly inside a TextBox or ComboBox so search/filter typing works.
/// Leaves the window visible in the Windows Taskbar.
/// </summary>
public static class OverlayFocusBehavior
{
    private const int WmMouseActivate = 0x0021;
    private const int MaActivate = 1;
    private const int MaNoActivate = 3;

    public static void Attach(Window window)
    {
        window.ShowActivated = false;
        window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            var source = HwndSource.FromHwnd(hwnd);
            source?.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
            {
                if (msg != WmMouseActivate) return IntPtr.Zero;
                if (PresentationSource.FromVisual(window)?.CompositionTarget is null) return IntPtr.Zero;

                Point pt = window.PointFromScreen(GetCursorScreenPoint());
                var hit = VisualTreeHelper.HitTest(window, pt)?.VisualHit;
                if (IsTextEntryElement(hit))
                    return new IntPtr(MaActivate);

                handled = true;
                return new IntPtr(MaNoActivate);
            });
        };
    }

    public static void ReturnFocusToGame(IntPtr gameHwnd)
    {
        Keyboard.ClearFocus();
        if (gameHwnd != IntPtr.Zero && IsWindow(gameHwnd))
            SetForegroundWindow(gameHwnd);
    }

    private static bool IsTextEntryElement(DependencyObject? obj)
    {
        while (obj is not null)
        {
            if (obj is TextBoxBase or ComboBox)
                return true;
            obj = obj is Visual or Visual3D
                ? VisualTreeHelper.GetParent(obj)
                : LogicalTreeHelper.GetParent(obj);
        }
        return false;
    }

    private static Point GetCursorScreenPoint()
    {
        GetCursorPos(out var pt);
        return new Point(pt.X, pt.Y);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
}
