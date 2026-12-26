using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EQLTracker.App.Platform;
using EQLTracker.Core.Config;
using EQLTracker.Core.Localization;

namespace EQLTracker.App.UI.Windows;

public partial class DonateWindow : Window
{
    public const string SponsorUrl = "https://afdian.com/a/morrowind-free";

    private enum DonateChannel
    {
        WeChat = 0,
        Alipay = 1,
        Afdian = 2,
    }

    private static readonly Lazy<BitmapImage?> s_wechatQr = new(() =>
        LoadFirstEmbeddedBitmap(
            "pack://application:,,,/Assets/donate-wechat.png",
            "pack://application:,,,/Assets/donate-wechat.jpg"));

    private static readonly Lazy<BitmapImage?> s_alipayQr = new(() =>
        LoadFirstEmbeddedBitmap(
            "pack://application:,,,/Assets/donate-alipay.png",
            "pack://application:,,,/Assets/donate-alipay.jpg"));

    private static readonly Lazy<BitmapImage?> s_afdianQr = new(() =>
        LoadFirstEmbeddedBitmap("pack://application:,,,/Assets/afdian-qr.png"));

    private readonly DispatcherTimer _geometryTimer;
    private readonly DispatcherTimer _copyToastTimer;
    private AppSettings _settings;
    private DonateChannel _channel;
    private bool _allowClose;
    private bool _syncing;
    private bool _geometryDirty;

    public event Action<AppSettings>? SettingsChanged;

    public DonateWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings.Clamp();
        _channel = s_wechatQr.Value is not null
            ? DonateChannel.WeChat
            : (s_alipayQr.Value is not null ? DonateChannel.Alipay : DonateChannel.Afdian);
        Topmost = _settings.Topmost;
        OverlayFocusBehavior.Attach(this);

        _geometryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _geometryTimer.Tick += (_, _) => FlushPendingGeometry();

        _copyToastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _copyToastTimer.Tick += (_, _) =>
        {
            _copyToastTimer.Stop();
            BtnCopySponsorUrl.Content = Strings.Get("BtnCopySponsorUrl", _settings.Language);
        };

        ApplyLocalization();

        LocationChanged += (_, _) => ScheduleGeometrySave();
        Closing += OnWindowClosing;
    }

    internal static bool IsAllowedSponsorUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        return uri.Scheme == Uri.UriSchemeHttps &&
               uri.IsDefaultPort &&
               string.IsNullOrEmpty(uri.UserInfo) &&
               uri.Host.Equals("afdian.com", StringComparison.OrdinalIgnoreCase) &&
               uri.AbsolutePath.Equals("/a/morrowind-free", StringComparison.OrdinalIgnoreCase);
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
        _copyToastTimer.Stop();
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
        BtnAfdian.Content = Strings.Get("DonateChannelAfdian", lang);
        LblOpenAfdian.Text = Strings.Get("BtnOpenAfdian", lang);
        BtnOpenAfdian.ToolTip = SponsorUrl;
        if (!_copyToastTimer.IsEnabled)
            BtnCopySponsorUrl.Content = Strings.Get("BtnCopySponsorUrl", lang);
        UpdateChannelDisplay();
        BtnCloseFooter.Content = Strings.Get("BtnCloseText", lang);
        BtnCloseIcon.ToolTip = Strings.Get("TipCloseWindow", lang);
    }

    private void UpdateChannelDisplay()
    {
        string lang = _settings.Language;
        BtnWeChat.IsChecked = _channel == DonateChannel.WeChat;
        BtnAlipay.IsChecked = _channel == DonateChannel.Alipay;
        BtnAfdian.IsChecked = _channel == DonateChannel.Afdian;

        BitmapImage? qr = _channel switch
        {
            DonateChannel.WeChat => s_wechatQr.Value,
            DonateChannel.Alipay => s_alipayQr.Value,
            _ => s_afdianQr.Value,
        };

        if (qr is null)
        {
            QrCardBorder.Width = 220;
            QrCardBorder.Height = 160;
            QrCardBorder.Padding = new Thickness(10);
        }
        else if (_channel == DonateChannel.Afdian)
        {
            QrCardBorder.Width = 196;
            QrCardBorder.Height = 196;
            QrCardBorder.Padding = new Thickness(8);
            RenderOptions.SetBitmapScalingMode(QrImage, BitmapScalingMode.NearestNeighbor);
        }
        else
        {
            QrCardBorder.Width = 236;
            QrCardBorder.Height = 286;
            QrCardBorder.Padding = new Thickness(6);
            RenderOptions.SetBitmapScalingMode(QrImage, BitmapScalingMode.HighQuality);
        }

        if (qr is not null)
        {
            QrImage.Source = qr;
            QrImage.Visibility = Visibility.Visible;
            QrFallbackPanel.Visibility = Visibility.Collapsed;
        }
        else
        {
            QrImage.Source = null;
            QrImage.Visibility = Visibility.Collapsed;
            QrFallbackPanel.Visibility = Visibility.Visible;
            QrPlaceholderText.Text = _channel == DonateChannel.Afdian
                ? SponsorUrl
                : Strings.Get("DonateLocalQrMissing", lang);
        }

        ScanHintText.Text = _channel switch
        {
            DonateChannel.WeChat => Strings.Get("DonateScanWeChat", lang),
            DonateChannel.Alipay => Strings.Get("DonateScanAlipay", lang),
            _ => Strings.Get("DonateScanAfdian", lang),
        };

        AfdianActionsPanel.Visibility = (_channel == DonateChannel.Afdian || qr is null)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private static BitmapImage? LoadFirstEmbeddedBitmap(params string[] packUris)
    {
        foreach (string uri in packUris)
        {
            var bmp = LoadEmbeddedBitmap(uri);
            if (bmp is not null)
                return bmp;
        }
        return null;
    }

    private static BitmapImage? LoadEmbeddedBitmap(string packUri)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(packUri, UriKind.Absolute);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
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
        if (sender is ToggleButton { Tag: string tag } && Enum.TryParse<DonateChannel>(tag, out var next))
        {
            _channel = next;
            UpdateChannelDisplay();
        }
    }

    private void BtnOpenAfdian_Click(object sender, RoutedEventArgs e)
    {
        if (!IsAllowedSponsorUrl(SponsorUrl)) return;
        try
        {
            Process.Start(new ProcessStartInfo(SponsorUrl) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell launch error
        }
    }

    private void BtnCopySponsorUrl_Click(object sender, RoutedEventArgs e)
    {
        if (ClipboardHelper.TrySetText(SponsorUrl))
        {
            BtnCopySponsorUrl.Content = Strings.Get("Copied", _settings.Language);
            _copyToastTimer.Stop();
            _copyToastTimer.Start();
        }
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
