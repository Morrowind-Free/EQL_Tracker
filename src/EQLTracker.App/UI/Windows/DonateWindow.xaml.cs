using System.ComponentModel;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using EQLTracker.App.Platform;
using EQLTracker.Core.Config;
using EQLTracker.Core.Localization;

namespace EQLTracker.App.UI.Windows;

public partial class DonateWindow : Window
{
    private readonly DispatcherTimer _geometryTimer;
    private AppSettings _settings;
    private bool _allowClose;
    private bool _syncing;
    private bool _geometryDirty;
    private bool _isWeChat = true;

    public event Action<AppSettings>? SettingsChanged;

    public DonateWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings.Clamp();
        Topmost = _settings.Topmost;
        OverlayFocusBehavior.Attach(this);
        ApplyLocalization();

        _geometryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _geometryTimer.Tick += (_, _) => FlushPendingGeometry();

        LocationChanged += (_, _) => ScheduleGeometrySave();
        Closing += OnWindowClosing;
    }

    public void ApplySettingsExternal(AppSettings settings)
    {
        _settings = settings.Clamp();
        Topmost = _settings.Topmost;
        ApplyLocalization();
    }

    public void ShowNear(Window owner, IEnumerable<Window>? otherOpenWindows = null)
    {
        Topmost = _settings.Topmost;
        _syncing = true;
        try
        {
            if (_settings.DonateWindowLeft is double l && _settings.DonateWindowTop is double t && UiHelpers.IsOnAnyScreen(l, t))
            {
                Left = l;
                Top = t;
            }
            else
            {
                UiHelpers.PlaceWindowWithoutOverlap(this, owner, otherOpenWindows);
            }
        }
        finally
        {
            _syncing = false;
        }
        OverlayFocusBehavior.SafeShow(this);
    }

    public void ResetPositionIfOffScreen()
    {
        if (!UiHelpers.IsOnAnyScreen(Left, Top))
        {
            var area = SystemParameters.WorkArea;
            _syncing = true;
            try
            {
                Left = Math.Max(area.Left + 24, area.Right - Width - 40);
                Top = area.Top + 80;
            }
            finally
            {
                _syncing = false;
            }
            SavePosition();
        }
    }

    public void ForceClose()
    {
        _allowClose = true;
        _geometryTimer.Stop();
        Close();
    }

    private void ApplyLocalization()
    {
        string lang = _settings.Language;
        Title = Strings.Get("DonateTitle", lang);
        TitleText.Text = Strings.Get("DonateTitle", lang);
        DescText.Text = Strings.Get("DonateDesc", lang);
        BtnWeChat.Content = Strings.Get("DonateChannelWeChat", lang);
        BtnAlipay.Content = Strings.Get("DonateChannelAlipay", lang);
        UpdatePlaceholderText();
        BtnCloseFooter.Content = Strings.Get("BtnCloseText", lang);
        BtnCloseIcon.ToolTip = Strings.Get("TipCloseWindow", lang);
    }

    private void UpdatePlaceholderText()
    {
        string lang = _settings.Language;
        string channel = Strings.Get(_isWeChat ? "DonateChannelWeChat" : "DonateChannelAlipay", lang);
        QrPlaceholderText.Text = $"{channel}\n{Strings.Get("DonateQrPlaceholder", lang)}";
    }

    private void ScheduleGeometrySave()
    {
        if (!IsLoaded || _syncing) return;
        _geometryDirty = true;
        _geometryTimer.Stop();
        _geometryTimer.Start();
    }

    private void FlushPendingGeometry()
    {
        _geometryTimer.Stop();
        if (!_geometryDirty) return;
        _geometryDirty = false;
        SavePosition();
    }

    private void SavePosition()
    {
        if (!IsLoaded || _syncing) return;
        _settings = _settings with { DonateWindowLeft = Left, DonateWindowTop = Top };
        SettingsChanged?.Invoke(_settings);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep && UiHelpers.HasAncestor<ButtonBase>(dep))
            return;
        if (e.ClickCount >= 2)
        {
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            return;
        }
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            try { DragMove(); }
            catch (InvalidOperationException) { }
        }
    }

    private void Channel_Click(object sender, RoutedEventArgs e)
    {
        _isWeChat = ReferenceEquals(sender, BtnWeChat);
        BtnWeChat.IsChecked = _isWeChat;
        BtnAlipay.IsChecked = !_isWeChat;
        UpdatePlaceholderText();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Hide();

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        FlushPendingGeometry();
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
        }
    }
}
