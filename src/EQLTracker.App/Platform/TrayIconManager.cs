using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows;
using EQLTracker.Core.Localization;
using WinForms = System.Windows.Forms;

namespace EQLTracker.App.Platform;

/// <summary>
/// System tray icon with context menu for showing/hiding, theme switching, re-locating, and exiting.
/// </summary>
public sealed class TrayIconManager : IDisposable
{
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ContextMenuStrip _menu;
    private readonly Icon _icon;
    private readonly WinForms.ToolStripMenuItem _showItem;
    private readonly WinForms.ToolStripMenuItem _miniMapItem;
    private readonly WinForms.ToolStripMenuItem _themeItem;
    private readonly WinForms.ToolStripMenuItem _relocateItem;
    private readonly WinForms.ToolStripMenuItem _resetPosItem;
    private readonly WinForms.ToolStripMenuItem _exitItem;
    private bool _disposed;

    public TrayIconManager(
        string initialLanguage,
        Action onToggleShow,
        Action onToggleMiniMap,
        Action onToggleTheme,
        Action onRelocate,
        Action onResetPosition,
        Action onExit)
    {
        try
        {
            _icon = LoadAppIcon() ?? CreateRadarIcon();
            _showItem = new WinForms.ToolStripMenuItem(string.Empty, null, (_, _) => onToggleShow());
            _miniMapItem = new WinForms.ToolStripMenuItem(string.Empty, null, (_, _) => onToggleMiniMap());
            _themeItem = new WinForms.ToolStripMenuItem(string.Empty, null, (_, _) => onToggleTheme());
            _relocateItem = new WinForms.ToolStripMenuItem(string.Empty, null, (_, _) => onRelocate());
            _resetPosItem = new WinForms.ToolStripMenuItem(string.Empty, null, (_, _) => onResetPosition());
            _exitItem = new WinForms.ToolStripMenuItem(string.Empty, null, (_, _) => onExit());
            UpdateLanguage(initialLanguage);

            _menu = new WinForms.ContextMenuStrip();
            _menu.Items.AddRange([_showItem, _miniMapItem, _themeItem, new WinForms.ToolStripSeparator(), _relocateItem, _resetPosItem, new WinForms.ToolStripSeparator(), _exitItem]);

            _notifyIcon = new WinForms.NotifyIcon
            {
                Icon = _icon,
                Text = "EQL Tracker",
                Visible = true,
                ContextMenuStrip = _menu,
            };
            _notifyIcon.DoubleClick += (_, _) => onToggleShow();
        }
        catch
        {
            _notifyIcon?.Dispose();
            _menu?.Dispose();
            _icon?.Dispose();
            throw;
        }
    }

    public void UpdateLanguage(string lang)
    {
        if (_disposed) return;
        _showItem.Text = Strings.Get("TrayShow", lang);
        _miniMapItem.Text = Strings.Get("TrayMiniMap", lang);
        _themeItem.Text = Strings.Get("TrayTheme", lang);
        _relocateItem.Text = Strings.Get("TrayRelocate", lang);
        _resetPosItem.Text = Strings.Get("TrayResetPos", lang);
        _exitItem.Text = Strings.Get("TrayExit", lang);
    }

    private static Icon? LoadAppIcon()
    {
        try
        {
            var info = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/EQLTracker.ico"));
            if (info?.Stream is not null)
            {
                using var stream = info.Stream;
                return new Icon(stream);
            }
        }
        catch
        {
            // Fallback to GDI icon below
        }
        return null;
    }

    private static Icon CreateRadarIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using var bgBrush = new SolidBrush(Color.FromArgb(240, 19, 23, 32));
        g.FillEllipse(bgBrush, 1, 1, 30, 30);

        using var ringPen = new Pen(Color.FromArgb(240, 240, 184, 73), 2f);
        using var innerPen = new Pen(Color.FromArgb(140, 240, 184, 73), 1.3f);
        using var sweepPen = new Pen(Color.FromArgb(240, 240, 184, 73), 2f);
        using var dotBrush = new SolidBrush(Color.FromArgb(255, 52, 211, 153));

        g.DrawEllipse(ringPen, 3, 3, 26, 26);
        g.DrawEllipse(innerPen, 9, 9, 14, 14);
        g.DrawLine(sweepPen, 16, 16, 24, 8);
        g.FillEllipse(dotBrush, 14, 14, 4, 4);

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _icon.Dispose();
    }
}
