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
/// Also prevents borderless overlay windows from being maximized (which breaks non-activating Show()).
/// </summary>
public static class OverlayFocusBehavior
{
    private const int WmMouseActivate = 0x0021;
    private const int WmNcLButtonDblClk = 0x00A3;
    private const int WmSysCommand = 0x0112;
    private const int ScMaximize = 0xF030;
    private const int GwlStyle = -16;
    private const int WsMaximizeBox = 0x00010000;
    private const uint SwpNomove = 0x0002;
    private const uint SwpNosize = 0x0001;
    private const uint SwpNozorder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFramechanged = 0x0020;

    private const int MaNoActivate = 3;

    public static void Attach(Window window)
    {
        window.ShowActivated = false;
        window.StateChanged += (_, _) =>
        {
            if (window.WindowState == WindowState.Maximized)
                window.WindowState = WindowState.Normal;
        };

        window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            nint style = GetWindowLongPtrCompat(hwnd, GwlStyle);
            nint updatedStyle = style & ~(nint)WsMaximizeBox;
            if (updatedStyle != style)
            {
                SetWindowLongPtrCompat(hwnd, GwlStyle, updatedStyle);
                SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SwpNomove | SwpNosize | SwpNozorder | SwpNoActivate | SwpFramechanged);
            }

            var source = HwndSource.FromHwnd(hwnd);
            if (source is null) return;

            HwndSourceHook hook = (IntPtr _, int msg, IntPtr wParam, IntPtr _, ref bool handled) =>
            {
                if (msg == WmNcLButtonDblClk)
                {
                    handled = true;
                    return IntPtr.Zero;
                }
                if (msg == WmSysCommand && (wParam.ToInt64() & 0xFFF0) == ScMaximize)
                {
                    handled = true;
                    return IntPtr.Zero;
                }

                if (msg != WmMouseActivate) return IntPtr.Zero;
                if (PresentationSource.FromVisual(window)?.CompositionTarget is null) return IntPtr.Zero;
                if (!TryGetCursorScreenPoint(out var screenPt)) return IntPtr.Zero;

                Point pt;
                try
                {
                    pt = window.PointFromScreen(screenPt);
                }
                catch (InvalidOperationException)
                {
                    return IntPtr.Zero;
                }
                var hit = VisualTreeHelper.HitTest(window, pt)?.VisualHit;
                if (IsTextEntryElement(hit))
                    return IntPtr.Zero;

                handled = true;
                return new IntPtr(MaNoActivate);
            };
            source.AddHook(hook);
            window.Closed += (_, _) => source.RemoveHook(hook);
        };
    }

    public static void SafeShow(Window window)
    {
        if (window.WindowState == WindowState.Maximized)
            window.WindowState = WindowState.Normal;
        window.Show();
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

    private static bool TryGetCursorScreenPoint(out Point point)
    {
        if (GetCursorPos(out var pt))
        {
            point = new Point(pt.X, pt.Y);
            return true;
        }
        point = default;
        return false;
    }

    private static nint GetWindowLongPtrCompat(IntPtr hWnd, int nIndex) =>
        Environment.Is64BitProcess ? GetWindowLongPtr64(hWnd, nIndex) : GetWindowLong32(hWnd, nIndex);

    private static nint SetWindowLongPtrCompat(IntPtr hWnd, int nIndex, nint dwNewLong) =>
        Environment.Is64BitProcess ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : SetWindowLong32(hWnd, nIndex, (int)dwNewLong);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr64(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr64(IntPtr hWnd, int nIndex, nint dwNewLong);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
}
