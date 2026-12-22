using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using EQLTracker.App.Platform;
using EQLTracker.Core.Config;
using EQLTracker.Core.Data;
using EQLTracker.Core.Localization;
using EQLTracker.Core.Tracking;
using EQLTracker.Core.UI;

namespace EQLTracker.App.UI.Windows;

public partial class SettingsWindow : Window
{
    private readonly GameDataCacheStore _cacheStore;
    private readonly GameDataSyncService _syncService;
    private readonly bool _smokeTestMode;
    private readonly List<(string Id, Button Btn, Border Ring)> _swatchControls = [];

    private AppSettings _settings;
    private TrackerUiSnapshot? _latestSnapshot;
    private bool _syncing;
    private bool _allowClose;

    public event Action<AppSettings>? SettingsChanged;
    public event Action? RelocateRequested;

    public SettingsWindow(
        AppSettings settings,
        GameDataCacheStore cacheStore,
        GameDataSyncService syncService,
        bool smokeTestMode = false)
    {
        InitializeComponent();
        _settings = settings.Clamp();
        _cacheStore = cacheStore;
        _syncService = syncService;
        _smokeTestMode = smokeTestMode;

        OverlayFocusBehavior.Attach(this);
        BuildAccentSwatches();

        _cacheStore.CacheUpdated += OnCacheUpdated;
        _syncService.ProgressChanged += OnSyncProgressChanged;

        ApplyGeometry();
        SyncControlsFromSettings();
        ApplyLocalization();
        RefreshCacheStatsText();
        RefreshMemoryInfoText();

        LocationChanged += (_, _) => SavePosition();
        Closing += OnWindowClosing;
    }

    public void ApplySettingsExternal(AppSettings settings)
    {
        _settings = settings.Clamp();
        Topmost = _settings.Topmost;
        SyncControlsFromSettings();
        ApplyLocalization();
    }

    public void UpdateSnapshot(TrackerUiSnapshot? snapshot)
    {
        _latestSnapshot = snapshot;
        if (IsVisible)
            RefreshMemoryInfoText();
    }

    public void ForceClose()
    {
        _allowClose = true;
        _cacheStore.CacheUpdated -= OnCacheUpdated;
        _syncService.ProgressChanged -= OnSyncProgressChanged;
        Close();
    }

    private void BuildAccentSwatches()
    {
        AccentSwatchesPanel.Children.Clear();
        _swatchControls.Clear();

        foreach (var preset in ThemePalettes.AccentPresets)
        {
            var ring = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(13),
                BorderThickness = new Thickness(2),
                BorderBrush = Brushes.Transparent,
                Margin = new Thickness(0, 0, 5, 4),
                Padding = new Thickness(2),
            };
            var dot = new Ellipse
            {
                Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString($"#FF{preset.DarkHex}")!),
            };
            var btn = new Button
            {
                Width = 20,
                Height = 20,
                Padding = new Thickness(0),
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Tag = preset.Id,
                ToolTip = preset.Id,
                Content = new Grid { Children = { dot } },
            };
            btn.Click += (_, _) => ApplyAccent(preset.Id);
            ring.Child = btn;
            AccentSwatchesPanel.Children.Add(ring);
            _swatchControls.Add((preset.Id, btn, ring));
        }
    }

    private void ApplyGeometry()
    {
        Topmost = _settings.Topmost;
        if (_settings.SettingsWindowLeft is double l && _settings.SettingsWindowTop is double t && UiHelpers.IsOnAnyScreen(l, t))
        {
            Left = l;
            Top = t;
        }
        else
        {
            var area = SystemParameters.WorkArea;
            Left = Math.Max(area.Left + 24, (area.Width - Width) * 0.5);
            Top = Math.Max(area.Top + 40, (area.Height - Height) * 0.5);
        }
    }

    private void SavePosition()
    {
        if (!IsLoaded || _syncing) return;
        EmitSettings(_settings with { SettingsWindowLeft = Left, SettingsWindowTop = Top });
    }

    private void EmitSettings(AppSettings updated)
    {
        _settings = updated.Clamp();
        SettingsChanged?.Invoke(_settings);
    }

    private void SyncControlsFromSettings()
    {
        _syncing = true;
        try
        {
            bool isDark = _settings.Theme == "Dark";
            BtnThemeDark.IsChecked = isDark;
            BtnThemeLight.IsChecked = !isDark;

            bool isEn = Strings.IsEnglish(_settings.Language);
            BtnLangZh.IsChecked = !isEn;
            BtnLangEn.IsChecked = isEn;

            OpacitySlider.Value = _settings.BackgroundOpacity;
            OpacityPctText.Text = $"{Math.Round(_settings.BackgroundOpacity * 100):0}%";

            ChkShowDonate.IsChecked = _settings.ShowDonateButton;
            ChkPauseCollapsed.IsChecked = _settings.PauseWhenCollapsed;
            ChkAdaptiveRefresh.IsChecked = _settings.AdaptiveRefresh;
            ChkBackgroundCache.IsChecked = _settings.BackgroundCacheEnabled;

            BtnMapModeSmart.IsChecked = _settings.MiniMapLabelMode == "smart";
            BtnMapModeNearest.IsChecked = _settings.MiniMapLabelMode == "nearest_per_name";
            BtnMapModeCompact.IsChecked = _settings.MiniMapLabelMode == "compact_all";

            MapFontSlider.Value = _settings.MiniMapLabelFontSize;
            MapFontText.Text = _settings.MiniMapLabelFontSize.ToString("0.0", CultureInfo.InvariantCulture);

            bool isLight = _settings.Theme == "Light";
            var accentBrush = UiHelpers.TryBrush("AccentBrush", Colors.Gold);
            foreach (var (id, btn, ring) in _swatchControls)
            {
                var preset = ThemePalettes.AccentPresets.First(p => p.Id == id);
                string hex = isLight ? preset.LightHex : preset.DarkHex;
                if (btn.Content is Grid g && g.Children[0] is Ellipse el)
                    el.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString($"#FF{hex}")!);

                bool active = string.Equals(_settings.AccentColor, id, StringComparison.OrdinalIgnoreCase);
                ring.BorderBrush = active ? accentBrush : Brushes.Transparent;
            }

            CustomHexBox.Text = _settings.AccentColor.StartsWith('#') ? _settings.AccentColor : string.Empty;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void ApplyLocalization()
    {
        string lang = _settings.Language;
        TitleText.Text = Strings.Get("SettingsTitle", lang);
        BtnClose.ToolTip = Strings.Get("TipCloseWindow", lang);

        LblSecAppearance.Text = Strings.Get("SecAppearance", lang);
        LblTheme.Text = Strings.Get("LblTheme", lang);
        BtnThemeDark.Content = Strings.Get("ThemeDark", lang);
        BtnThemeLight.Content = Strings.Get("ThemeLight", lang);
        LblLang.Text = Strings.Get("LblLang", lang);
        LblAccent.Text = Strings.Get("LblAccent", lang);
        LblCustomHex.Text = Strings.Get("LblCustomHex", lang);
        BtnApplyHex.Content = Strings.Get("BtnApply", lang);
        LblOpacity.Text = Strings.Get("Opacity", lang);
        ChkShowDonate.Content = Strings.Get("ChkShowDonate", lang);

        LblSecMiniMap.Text = Strings.Get("SecMiniMap", lang);
        LblMapLabelMode.Text = Strings.Get("LblMapLabelMode", lang);
        BtnMapModeSmart.Content = Strings.Get("MapModeSmart", lang);
        BtnMapModeNearest.Content = Strings.Get("MapModeNearest", lang);
        BtnMapModeCompact.Content = Strings.Get("MapModeCompact", lang);
        LblMapFontSize.Text = Strings.Get("LblMapFontSize", lang);
        ChkPauseCollapsed.Content = Strings.Get("ChkPauseCollapsed", lang);
        ChkAdaptiveRefresh.Content = Strings.Get("ChkAdaptiveRefresh", lang);

        LblSecMemory.Text = Strings.Get("SecMemory", lang);
        BtnManualRelocate.Content = Strings.Get("TrayRelocate", lang);

        LblSecCache.Text = Strings.Get("SecCache", lang);
        ChkBackgroundCache.Content = Strings.Get("ChkBackgroundCache", lang);
        BtnSyncAll.Content = Strings.Get("BtnSyncAll", lang);
        BtnSyncZone.Content = Strings.Get("BtnSyncZone", lang);
        BtnSyncEpic.Content = Strings.Get("BtnSyncEpic", lang);
        BtnSyncRace.Content = Strings.Get("BtnSyncRace", lang);
        BtnSyncBis.Content = Strings.Get("BtnSyncBis", lang);
        BtnSyncWiki.Content = Strings.Get("BtnSyncWiki", lang);
        BtnSyncCancel.Content = Strings.Get("BtnCancel", lang);
        BtnClearCache.Content = Strings.Get("BtnClearCache", lang);

        RefreshMemoryInfoText();
        RefreshCacheStatsText();
    }

    private void RefreshMemoryInfoText()
    {
        string lang = _settings.Language;
        if (_latestSnapshot is null)
        {
            MemoryInfoText.Text = Strings.Get("WaitingForGameTitle", lang);
            return;
        }
        if (_latestSnapshot.State != TrackerConnectionState.Connected)
        {
            var (title, _) = Strings.StatusText(_latestSnapshot.State, lang);
            MemoryInfoText.Text = string.IsNullOrEmpty(_latestSnapshot.BuildId)
                ? title
                : $"{title} (Build {_latestSnapshot.BuildId})";
            return;
        }
        MemoryInfoText.Text = string.Format(
            Strings.Get("MemoryConnectedFmt", lang),
            _latestSnapshot.SelectedPid,
            _latestSnapshot.BuildId,
            string.IsNullOrEmpty(_latestSnapshot.OffsetSource) ? "ok" : _latestSnapshot.OffsetSource);
    }

    private void RefreshCacheStatsText()
    {
        var stats = _cacheStore.GetStats();
        string lang = _settings.Language;
        string sizeStr = stats.TotalBytes >= 1024 * 1024
            ? $"{stats.TotalBytes / (1024.0 * 1024.0):F2} MB"
            : $"{stats.TotalBytes / 1024.0:F0} KB";
        string timeStr = stats.LastUpdatedUtc?.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "—";
        CacheStatsText.Text = string.Format(
            Strings.Get("CacheStatsFmt", lang),
            stats.CachedZoneCount,
            Math.Max(stats.TotalKnownZoneCount, stats.CachedZoneCount),
            stats.EpicCount,
            stats.RaceCount,
            stats.NpcSummaryCount,
            stats.ItemSummaryCount,
            sizeStr,
            timeStr);
    }

    private void OnCacheUpdated()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(RefreshCacheStatsText);
            return;
        }
        RefreshCacheStatsText();
    }

    private void OnSyncProgressChanged(CacheSyncProgress p)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnSyncProgressChanged(p));
            return;
        }

        bool running = p.IsRunning;
        SyncProgressBar.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        BtnSyncCancel.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        BtnSyncAll.IsEnabled = !running;
        BtnSyncZone.IsEnabled = !running;
        BtnSyncEpic.IsEnabled = !running;
        BtnSyncRace.IsEnabled = !running;
        BtnSyncBis.IsEnabled = !running;
        BtnSyncWiki.IsEnabled = !running;
        BtnClearCache.IsEnabled = !running;

        if (running)
        {
            SyncProgressBar.IsIndeterminate = p.Total <= 1;
            SyncProgressBar.Value = p.Total > 0 ? Math.Clamp(100.0 * p.Completed / p.Total, 0, 100) : 0;
        }

        string statusLabel = Strings.Get(p.StatusKey, _settings.Language);
        SyncStatusText.Text = string.IsNullOrWhiteSpace(p.Detail) ? statusLabel : $"{statusLabel}: {p.Detail}";
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep && UiHelpers.HasAncestor<ButtonBase>(dep))
            return;
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            try { DragMove(); }
            catch (InvalidOperationException) { }
        }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Hide();

    private void BtnThemeMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string theme })
        {
            EmitSettings(_settings with { Theme = theme });
            SyncControlsFromSettings();
        }
    }

    private void BtnLangSelect_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string lang })
        {
            EmitSettings(_settings with { Language = lang });
            SyncControlsFromSettings();
            ApplyLocalization();
        }
    }

    private void ApplyAccent(string accent)
    {
        EmitSettings(_settings with { AccentColor = accent });
        SyncControlsFromSettings();
    }

    private void BtnApplyHex_Click(object sender, RoutedEventArgs e) => ApplyCustomHex();

    private void CustomHexBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyCustomHex();
            OverlayFocusBehavior.ReturnFocusToGame(_latestSnapshot?.GameWindowHandle ?? IntPtr.Zero);
            e.Handled = true;
        }
    }

    private void ApplyCustomHex()
    {
        string raw = CustomHexBox.Text.Trim();
        if (string.IsNullOrEmpty(raw)) return;
        string normalized = ThemePalettes.NormalizeAccentName(raw);
        if (normalized == "Default" && !raw.Equals("Default", StringComparison.OrdinalIgnoreCase))
            return;
        ApplyAccent(normalized);
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _syncing || OpacityPctText is null) return;
        double val = Math.Round(e.NewValue, 2);
        OpacityPctText.Text = $"{Math.Round(val * 100):0}%";
        EmitSettings(_settings with { BackgroundOpacity = val });
    }

    private void MapFontSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _syncing || MapFontText is null) return;
        double val = Math.Round(e.NewValue, 1);
        MapFontText.Text = val.ToString("0.0", CultureInfo.InvariantCulture);
        EmitSettings(_settings with { MiniMapLabelFontSize = val });
    }

    private void BtnMapLabelMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string mode })
        {
            EmitSettings(_settings with { MiniMapLabelMode = mode });
            SyncControlsFromSettings();
        }
    }

    private void ChkOption_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncing) return;
        EmitSettings(_settings with
        {
            ShowDonateButton = ChkShowDonate.IsChecked ?? true,
            PauseWhenCollapsed = ChkPauseCollapsed.IsChecked ?? true,
            AdaptiveRefresh = ChkAdaptiveRefresh.IsChecked ?? true,
            BackgroundCacheEnabled = ChkBackgroundCache.IsChecked ?? true,
        });
    }

    private void BtnManualRelocate_Click(object sender, RoutedEventArgs e) => RelocateRequested?.Invoke();

    private void BtnSync_Click(object sender, RoutedEventArgs e)
    {
        if (_smokeTestMode || sender is not Button { Tag: string scopeTag }) return;
        if (!Enum.TryParse<CacheSyncScope>(scopeTag, out var scope)) return;

        ZoneIdentity? currentZone = null;
        if (_latestSnapshot is { State: TrackerConnectionState.Connected } snap)
        {
            currentZone = ZoneAliasRegistry.Resolve(
                snap.ZoneFile, snap.MapZoneFile, snap.ZoneName, snap.HeldName, snap.InstanceId);
        }

        if (scope == CacheSyncScope.CurrentZone && currentZone is null)
        {
            SyncStatusText.Text = Strings.Get("SyncNeedZone", _settings.Language);
            return;
        }

        _ = Task.Run(() => _syncService.SyncManualAsync(scope, currentZone));
    }

    private void BtnSyncCancel_Click(object sender, RoutedEventArgs e) => _syncService.CancelManualSync();

    private void BtnClearCache_Click(object sender, RoutedEventArgs e)
    {
        _syncService.CancelManualSync();
        _cacheStore.ClearAll();
        SyncStatusText.Text = Strings.Get("SyncCacheCleared", _settings.Language);
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
        }
    }
}
