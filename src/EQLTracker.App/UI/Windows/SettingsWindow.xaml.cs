using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using EQLTracker.App.Platform;
using EQLTracker.Core.Config;
using EQLTracker.Core.Data;
using EQLTracker.Core.Localization;
using EQLTracker.Core.Tracking;
using EQLTracker.Core.UI;
using EQLTracker.Core.Updates;

namespace EQLTracker.App.UI.Windows;

public partial class SettingsWindow : Window
{
    private readonly GameDataCacheStore _cacheStore;
    private readonly GameDataSyncService _syncService;
    private readonly AppUpdateService _updateService;
    private readonly bool _ownsUpdateService;
    private readonly bool _smokeTestMode;
    private readonly List<(string Id, Button Btn, Border Ring)> _swatchControls = [];
    private readonly Dictionary<(bool IsLight, string Id), SolidColorBrush> _swatchBrushCache = [];
    private readonly SolidColorBrush _lightRingStroke;
    private readonly SolidColorBrush _darkRingStroke;
    private readonly DispatcherTimer _statsDebounceTimer;
    private readonly DispatcherTimer _geometryTimer;
    private readonly DispatcherTimer _opacityThrottleTimer;

    private AppSettings _settings;
    private TrackerUiSnapshot? _latestSnapshot;
    private bool _syncing;
    private bool _geometryDirty;
    private double? _pendingOpacity;
    private volatile bool _allowClose;
    private string _appliedLanguage = string.Empty;
    private bool _appliedIsLight;
    private string _appliedAccent = string.Empty;
    private CancellationTokenSource? _updateCts;
    private UpdateReleaseInfo? _discoveredRelease;
    private bool _updateBusy;
    private bool _isCheckingUpdates;

    public event Action<AppSettings>? SettingsChanged;
    public event Action? RelocateRequested;
    public event Action<PreparedUpdate>? ApplyUpdateRequested;
    public event Action<UpdateCheckResult>? UpdateCheckCompleted;

    public SettingsWindow(
        AppSettings settings,
        GameDataCacheStore cacheStore,
        GameDataSyncService syncService,
        bool smokeTestMode = false,
        AppUpdateService? updateService = null)
    {
        InitializeComponent();
        _settings = settings.Clamp();
        _cacheStore = cacheStore;
        _syncService = syncService;
        _smokeTestMode = smokeTestMode;
        _ownsUpdateService = updateService is null;
        _updateService = updateService ?? new AppUpdateService();

        _lightRingStroke = new SolidColorBrush(Color.FromArgb(64, 15, 23, 42));
        _lightRingStroke.Freeze();
        _darkRingStroke = new SolidColorBrush(Color.FromArgb(72, 255, 255, 255));
        _darkRingStroke.Freeze();

        OverlayFocusBehavior.Attach(this);
        BuildAccentSwatches();
        PopulateMapLabelModes();

        _statsDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _statsDebounceTimer.Tick += (_, _) =>
        {
            _statsDebounceTimer.Stop();
            if (IsVisible) RefreshCacheStatsText();
        };

        _geometryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _geometryTimer.Tick += (_, _) => FlushPendingGeometry();

        _opacityThrottleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _opacityThrottleTimer.Tick += (_, _) => FlushPendingOpacity();

        _cacheStore.CacheUpdatedDetailed += OnCacheUpdatedDetailed;
        _syncService.ProgressChanged += OnSyncProgressChanged;

        ApplyGeometry();
        SyncControlsFromSettings();
        ApplyLocalization();
        RefreshCacheStatsText();
        RefreshMemoryInfoText();

        LocationChanged += (_, _) => ScheduleGeometrySave();
        Closing += OnWindowClosing;
    }

    public void ApplySettingsExternal(AppSettings settings)
    {
        var prev = _settings;
        _settings = settings.Clamp();
        Topmost = _settings.Topmost;

        bool langChanged = !string.Equals(prev.Language, _settings.Language, StringComparison.Ordinal);
        bool uiChanged = langChanged ||
                         !string.Equals(prev.Theme, _settings.Theme, StringComparison.Ordinal) ||
                         !string.Equals(prev.AccentColor, _settings.AccentColor, StringComparison.OrdinalIgnoreCase) ||
                         Math.Abs(prev.BackgroundOpacity - _settings.BackgroundOpacity) > 1e-4 ||
                         prev.ShowDonateButton != _settings.ShowDonateButton ||
                         prev.PauseWhenCollapsed != _settings.PauseWhenCollapsed ||
                         prev.AdaptiveRefresh != _settings.AdaptiveRefresh ||
                         prev.BackgroundCacheEnabled != _settings.BackgroundCacheEnabled ||
                         prev.AutoCheckUpdates != _settings.AutoCheckUpdates ||
                         !string.Equals(prev.SkippedUpdateVersion, _settings.SkippedUpdateVersion, StringComparison.OrdinalIgnoreCase) ||
                         !string.Equals(prev.UpdateDownloadMirror, _settings.UpdateDownloadMirror, StringComparison.Ordinal) ||
                         !string.Equals(prev.UpdateCustomMirrorPrefix, _settings.UpdateCustomMirrorPrefix, StringComparison.OrdinalIgnoreCase) ||
                         !string.Equals(prev.MiniMapLabelMode, _settings.MiniMapLabelMode, StringComparison.Ordinal) ||
                         Math.Abs(prev.MiniMapLabelFontSize - _settings.MiniMapLabelFontSize) > 0.05;

        if (langChanged)
            ApplyLocalization();
        if (uiChanged)
            SyncControlsFromSettings();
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
                Top = area.Top + 60;
            }
            finally
            {
                _syncing = false;
            }
            SavePosition();
        }
    }

    public void UpdateSnapshot(TrackerUiSnapshot? snapshot)
    {
        _latestSnapshot = snapshot;
        if (IsVisible)
            RefreshMemoryInfoText();
    }

    public void ShowNear(Window owner, IEnumerable<Window>? otherOpenWindows = null)
    {
        Topmost = _settings.Topmost;
        if (!IsVisible)
        {
            _syncing = true;
            try
            {
                if (_settings.SettingsWindowLeft is double l && _settings.SettingsWindowTop is double t && UiHelpers.IsOnAnyScreen(l, t))
                {
                    Left = l;
                    Top = t;
                }
                else if (!UiHelpers.IsOnAnyScreen(Left, Top) || double.IsNaN(Left) || double.IsNaN(Top))
                {
                    UiHelpers.PlaceWindowWithoutOverlap(this, owner, otherOpenWindows);
                }
            }
            finally
            {
                _syncing = false;
            }
        }
        RefreshMemoryInfoText();
        RefreshCacheStatsText();
        bool running = _syncService.IsManualSyncRunning;
        SetSyncButtonsEnabled(!running);
        BtnSyncCancel.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        SyncProgressBar.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        OverlayFocusBehavior.SafeShow(this);
    }

    public void ForceClose()
    {
        _allowClose = true;
        _statsDebounceTimer.Stop();
        _geometryTimer.Stop();
        _opacityThrottleTimer.Stop();
        try { _updateCts?.Cancel(); }
        catch (ObjectDisposedException) { }
        _cacheStore.CacheUpdatedDetailed -= OnCacheUpdatedDetailed;
        _syncService.ProgressChanged -= OnSyncProgressChanged;
        if (_ownsUpdateService)
            _updateService.Dispose();
        Close();
    }

    private void BuildAccentSwatches()
    {
        AccentSwatchesPanel.Children.Clear();
        _swatchControls.Clear();

        var swatchTemplate = CreateSwatchButtonTemplate();
        foreach (var preset in ThemePalettes.AccentPresets)
        {
            var ring = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(13),
                BorderThickness = new Thickness(2),
                BorderBrush = Brushes.Transparent,
                Margin = new Thickness(0, 0, 6, 4),
                Padding = new Thickness(1),
            };
            var dot = new Ellipse
            {
                Width = 18,
                Height = 18,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                StrokeThickness = 1,
                Stroke = new SolidColorBrush(Color.FromArgb(64, 255, 255, 255)),
                Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString($"#FF{preset.DarkHex}")!),
            };
            var btn = new Button
            {
                Width = 20,
                Height = 20,
                Padding = new Thickness(0),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                Template = swatchTemplate,
                Tag = preset.Id,
                ToolTip = Strings.Get($"Accent_{preset.Id}", _settings.Language),
                Content = dot,
            };
            btn.Click += (_, _) => ApplyAccent(preset.Id);
            ring.Child = btn;
            AccentSwatchesPanel.Children.Add(ring);
            _swatchControls.Add((preset.Id, btn, ring));
        }
    }

    private static ControlTemplate CreateSwatchButtonTemplate()
    {
        var template = new ControlTemplate(typeof(Button));
        var root = new FrameworkElementFactory(typeof(Grid));
        root.Name = "swatchHost";
        root.SetValue(BackgroundProperty, Brushes.Transparent);

        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        root.AppendChild(cp);
        template.VisualTree = root;

        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(OpacityProperty, 0.82, "swatchHost"));
        template.Triggers.Add(hover);

        return template;
    }

    private void ApplyGeometry()
    {
        Topmost = _settings.Topmost;
        if (_settings.SettingsWindowLeft is double l && _settings.SettingsWindowTop is double t && UiHelpers.IsOnAnyScreen(l, t))
        {
            Left = l;
            Top = t;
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
        EmitSettings(_settings with { SettingsWindowLeft = Left, SettingsWindowTop = Top });
    }

    private void EmitSettings(AppSettings updated)
    {
        _settings = updated.Clamp();
        SettingsChanged?.Invoke(_settings);
    }

    private void PopulateMapLabelModes()
    {
        string lang = _settings.Language;
        _syncing = true;
        try
        {
            MapLabelModeCombo.Items.Clear();
            MapLabelModeCombo.Items.Add(new ComboBoxItem { Tag = "smart", Content = Strings.Get("MapModeSmart", lang) });
            MapLabelModeCombo.Items.Add(new ComboBoxItem { Tag = "nearest_per_name", Content = Strings.Get("MapModeNearest", lang) });
            MapLabelModeCombo.Items.Add(new ComboBoxItem { Tag = "compact_all", Content = Strings.Get("MapModeCompact", lang) });
            SelectComboItemByTag(MapLabelModeCombo, _settings.MiniMapLabelMode);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void PopulateUpdateMirrors()
    {
        string lang = _settings.Language;
        _syncing = true;
        try
        {
            UpdateMirrorCombo.Items.Clear();
            UpdateMirrorCombo.Items.Add(new ComboBoxItem { Tag = "direct", Content = Strings.Get("UpdateMirrorDirect", lang) });
            UpdateMirrorCombo.Items.Add(new ComboBoxItem { Tag = "mirror", Content = Strings.Get("UpdateMirrorBuiltIn", lang) });
            UpdateMirrorCombo.Items.Add(new ComboBoxItem { Tag = "custom", Content = Strings.Get("UpdateMirrorCustom", lang) });
            SelectComboItemByTag(UpdateMirrorCombo, _settings.UpdateDownloadMirror);
        }
        finally
        {
            _syncing = false;
        }
    }

    private static void SelectComboItemByTag(ComboBox combo, string tag)
    {
        foreach (var obj in combo.Items)
        {
            if (obj is ComboBoxItem item && string.Equals(item.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        if (combo.Items.Count > 0)
            combo.SelectedIndex = 0;
    }

    private SolidColorBrush GetSwatchBrush(bool isLight, ThemePalettes.AccentPreset preset)
    {
        var key = (isLight, preset.Id);
        if (_swatchBrushCache.TryGetValue(key, out var cached))
            return cached;
        string hex = isLight ? preset.LightHex : preset.DarkHex;
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString($"#FF{hex}")!);
        brush.Freeze();
        _swatchBrushCache[key] = brush;
        return brush;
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
            ChkAutoCheckUpdates.IsChecked = _settings.AutoCheckUpdates;

            SelectComboItemByTag(MapLabelModeCombo, _settings.MiniMapLabelMode);
            MapFontSizeSlider.Value = _settings.MiniMapLabelFontSize;
            MapFontSizeText.Text = _settings.MiniMapLabelFontSize.ToString("0.#", CultureInfo.InvariantCulture);

            SelectComboItemByTag(UpdateMirrorCombo, _settings.UpdateDownloadMirror);
            CustomMirrorPanel.Visibility = string.Equals(_settings.UpdateDownloadMirror, "custom", StringComparison.OrdinalIgnoreCase)
                ? Visibility.Visible
                : Visibility.Collapsed;
            if (!CustomMirrorBox.IsKeyboardFocused)
            {
                CustomMirrorBox.ClearValue(Border.BorderBrushProperty);
                CustomMirrorBox.Text = _settings.UpdateCustomMirrorPrefix;
                CustomMirrorPlaceholderText.Visibility = string.IsNullOrEmpty(CustomMirrorBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            }

            bool isLight = _settings.Theme == "Light";
            bool themeOrAccentChanged = _appliedIsLight != isLight ||
                                        !string.Equals(_appliedAccent, _settings.AccentColor, StringComparison.OrdinalIgnoreCase) ||
                                        !string.Equals(_appliedLanguage, _settings.Language, StringComparison.Ordinal);
            if (themeOrAccentChanged)
            {
                _appliedIsLight = isLight;
                _appliedAccent = _settings.AccentColor;
                var accentBrush = UiHelpers.TryBrush("AccentBrush", Colors.Gold);
                var ringStroke = isLight ? _lightRingStroke : _darkRingStroke;
                foreach (var (id, btn, ring) in _swatchControls)
                {
                    var preset = ThemePalettes.AccentPresets.First(p => p.Id == id);
                    if (btn.Content is Ellipse el)
                    {
                        el.Fill = GetSwatchBrush(isLight, preset);
                        el.Stroke = ringStroke;
                    }
                    btn.ToolTip = Strings.Get($"Accent_{id}", _settings.Language);

                    bool active = string.Equals(_settings.AccentColor, id, StringComparison.OrdinalIgnoreCase);
                    ring.BorderBrush = active ? accentBrush : Brushes.Transparent;
                }
            }

            if (!CustomHexBox.IsKeyboardFocused)
            {
                CustomHexBox.ClearValue(Border.BorderBrushProperty);
                CustomHexBox.Text = _settings.AccentColor.StartsWith('#') ? _settings.AccentColor : string.Empty;
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private void ApplyLocalization()
    {
        string lang = _settings.Language;
        _appliedLanguage = lang;
        Title = Strings.Get("SettingsTitle", lang);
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

        foreach (var (id, btn, _) in _swatchControls)
            btn.ToolTip = Strings.Get($"Accent_{id}", lang);

        LblSecMemory.Text = Strings.Get("SecConnectionPerf", lang);
        ChkPauseCollapsed.Content = Strings.Get("ChkPauseCollapsed", lang);
        ChkAdaptiveRefresh.Content = Strings.Get("ChkAdaptiveRefresh", lang);
        LblMapLabelMode.Text = Strings.Get("LblMapLabelMode", lang);
        LblMapFontSize.Text = Strings.Get("LblMapFontSize", lang);
        PopulateMapLabelModes();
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

        LblSecUpdates.Text = Strings.Get("SecUpdates", lang);
        CurrentVersionText.Text = string.Format(Strings.Get("CurrentVersionFmt", lang), SelfUpdateLauncher.GetCurrentVersion().ToString(3));
        ChkAutoCheckUpdates.Content = Strings.Get("ChkAutoCheckUpdates", lang);
        LblUpdateMirror.Text = Strings.Get("LblUpdateMirror", lang);
        PopulateUpdateMirrors();
        LblCustomMirrorPrefix.Text = Strings.Get("LblCustomMirrorPrefix", lang);
        CustomMirrorPlaceholderText.Text = Strings.Get("CustomMirrorPlaceholder", lang);
        BtnApplyMirror.Content = Strings.Get("BtnApply", lang);
        BtnCheckUpdates.Content = Strings.Get(_isCheckingUpdates ? "BtnCheckingUpdates" : "BtnCheckUpdates", lang);
        BtnDownloadUpdate.Content = Strings.Get("BtnDownloadUpdate", lang);
        BtnOpenReleasePage.Content = Strings.Get("BtnOpenReleasePage", lang);
        BtnSkipUpdate.Content = Strings.Get("BtnSkipUpdate", lang);
        BtnCancelUpdate.Content = Strings.Get("BtnCancel", lang);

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

    private void OnCacheUpdatedDetailed(CacheUpdateEvent _)
    {
        if (_allowClose) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_allowClose || !IsVisible) return;
            _statsDebounceTimer.Stop();
            _statsDebounceTimer.Start();
        });
    }

    private void OnSyncProgressChanged(CacheSyncProgress p)
    {
        if (_allowClose) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (!_allowClose) OnSyncProgressChanged(p);
            });
            return;
        }

        bool running = p.IsRunning;
        SetSyncButtonsEnabled(!running);
        SyncProgressBar.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        BtnSyncCancel.Visibility = running ? Visibility.Visible : Visibility.Collapsed;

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

    private void SetSyncButtonsEnabled(bool enabled)
    {
        BtnSyncAll.IsEnabled = enabled;
        BtnSyncZone.IsEnabled = enabled;
        BtnSyncEpic.IsEnabled = enabled;
        BtnSyncRace.IsEnabled = enabled;
        BtnSyncBis.IsEnabled = enabled;
        BtnSyncWiki.IsEnabled = enabled;
        BtnClearCache.IsEnabled = enabled;
    }

    private void CustomHexBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyCustomHex();
            OverlayFocusBehavior.ReturnFocusToGame(_latestSnapshot?.GameWindowHandle ?? IntPtr.Zero);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CustomHexBox.ClearValue(Border.BorderBrushProperty);
            OverlayFocusBehavior.ReturnFocusToGame(_latestSnapshot?.GameWindowHandle ?? IntPtr.Zero);
            e.Handled = true;
        }
    }

    private void ApplyCustomHex()
    {
        string raw = CustomHexBox.Text.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            CustomHexBox.ClearValue(Border.BorderBrushProperty);
            return;
        }
        string normalized = ThemePalettes.NormalizeAccentName(raw);
        if (normalized == "Default" && !raw.Equals("Default", StringComparison.OrdinalIgnoreCase))
        {
            CustomHexBox.BorderBrush = UiHelpers.TryBrush("DangerBrush", Colors.IndianRed);
            return;
        }
        CustomHexBox.ClearValue(Border.BorderBrushProperty);
        ApplyAccent(normalized);
    }

    private void MapLabelModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncing) return;
        if (MapLabelModeCombo.SelectedItem is ComboBoxItem { Tag: string mode })
            EmitSettings(_settings with { MiniMapLabelMode = mode });
    }

    private void MapFontSizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _syncing || MapFontSizeText is null) return;
        double val = Math.Round(e.NewValue * 2.0) / 2.0;
        MapFontSizeText.Text = val.ToString("0.#", CultureInfo.InvariantCulture);
        if (Math.Abs(val - _settings.MiniMapLabelFontSize) < 0.05) return;
        EmitSettings(_settings with { MiniMapLabelFontSize = val });
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _syncing || OpacityPctText is null) return;
        double val = Math.Round(e.NewValue, 2);
        OpacityPctText.Text = $"{Math.Round(val * 100):0}%";
        if (Math.Abs(val - (_pendingOpacity ?? _settings.BackgroundOpacity)) < 1e-4) return;
        _pendingOpacity = val;
        if (!_opacityThrottleTimer.IsEnabled)
            _opacityThrottleTimer.Start();
    }

    private void FlushPendingOpacity()
    {
        _opacityThrottleTimer.Stop();
        if (_pendingOpacity is double val)
        {
            _pendingOpacity = null;
            if (Math.Abs(val - _settings.BackgroundOpacity) >= 1e-4)
                EmitSettings(_settings with { BackgroundOpacity = val });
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
            AutoCheckUpdates = ChkAutoCheckUpdates.IsChecked ?? true,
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

        SetSyncButtonsEnabled(false);
        BtnSyncCancel.Visibility = Visibility.Visible;
        SyncProgressBar.Visibility = Visibility.Visible;
        SyncProgressBar.IsIndeterminate = true;
        SyncStatusText.Text = Strings.Get("SyncStarting", _settings.Language);

        _ = Task.Run(async () =>
        {
            bool started = await _syncService.SyncManualAsync(scope, currentZone).ConfigureAwait(false);
            if (!started && !_allowClose)
            {
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (_allowClose) return;
                    if (!_syncService.IsManualSyncRunning)
                    {
                        SetSyncButtonsEnabled(true);
                        BtnSyncCancel.Visibility = Visibility.Collapsed;
                        SyncProgressBar.Visibility = Visibility.Collapsed;
                    }
                    SyncStatusText.Text = Strings.Get("SyncAlreadyRunning", _settings.Language);
                });
            }
        });
    }

    private void BtnSyncCancel_Click(object sender, RoutedEventArgs e) => _syncService.CancelManualSync();

    private void BtnClearCache_Click(object sender, RoutedEventArgs e)
    {
        if (_syncService.IsManualSyncRunning)
        {
            _syncService.CancelManualSync();
            SyncStatusText.Text = Strings.Get("SyncAlreadyRunning", _settings.Language);
            return;
        }
        _cacheStore.ClearAll();
        SyncStatusText.Text = Strings.Get("SyncCacheCleared", _settings.Language);
    }

    public void ScrollToUpdates()
    {
        SettingsScrollViewer.ScrollToEnd();
    }

    public void TriggerDownloadIfAvailable()
    {
        if (!_smokeTestMode && !_updateBusy && _discoveredRelease is not null)
            BtnDownloadUpdate_Click(BtnDownloadUpdate, new RoutedEventArgs());
    }

    public void SetDiscoveredUpdate(UpdateCheckResult result)
    {
        if (_allowClose) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => SetDiscoveredUpdate(result));
            return;
        }
        ApplyCheckResultToUi(result, manualCheck: false);
    }

    public void ShowUpdateApplyError(string message)
    {
        if (_allowClose) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => ShowUpdateApplyError(message));
            return;
        }
        _updateBusy = false;
        _isCheckingUpdates = false;
        UpdateProgressBar.Visibility = Visibility.Collapsed;
        BtnCancelUpdate.Visibility = Visibility.Collapsed;
        BtnCheckUpdates.IsEnabled = true;
        BtnCheckUpdates.Content = Strings.Get("BtnCheckUpdates", _settings.Language);
        BtnDownloadUpdate.IsEnabled = _discoveredRelease is not null;
        BtnSkipUpdate.IsEnabled = _discoveredRelease is not null;
        UpdateStatusText.Text = message;
    }

    private void ApplyCheckResultToUi(UpdateCheckResult result, bool manualCheck)
    {
        string lang = _settings.Language;
        if (!string.IsNullOrEmpty(result.ErrorMessage))
        {
            if (manualCheck)
                UpdateStatusText.Text = string.Format(Strings.Get("UpdateFailedFmt", lang), result.ErrorMessage);
            return;
        }

        if (result.IsUpdateAvailable && result.LatestRelease is { } rel)
        {
            bool skipped = !manualCheck && string.Equals(_settings.SkippedUpdateVersion, rel.Version.ToString(3), StringComparison.OrdinalIgnoreCase);
            if (skipped)
                return;

            _discoveredRelease = rel;
            UpdateStatusText.Text = string.Format(Strings.Get("UpdateAvailableFmt", lang), rel.Version.ToString(3));
            BtnDownloadUpdate.Visibility = Visibility.Visible;
            BtnDownloadUpdate.IsEnabled = !_updateBusy;
            BtnOpenReleasePage.Visibility = Visibility.Visible;
            BtnSkipUpdate.Visibility = Visibility.Visible;

            if (!string.IsNullOrWhiteSpace(rel.ReleaseNotes))
            {
                UpdateNotesText.Text = rel.ReleaseNotes;
                UpdateNotesBorder.Visibility = Visibility.Visible;
            }
            else
            {
                UpdateNotesBorder.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            _discoveredRelease = null;
            BtnDownloadUpdate.Visibility = Visibility.Collapsed;
            BtnOpenReleasePage.Visibility = Visibility.Collapsed;
            BtnSkipUpdate.Visibility = Visibility.Collapsed;
            UpdateNotesBorder.Visibility = Visibility.Collapsed;
            if (manualCheck)
                UpdateStatusText.Text = Strings.Get("UpdateUpToDate", lang);
        }
    }

    private void BtnCheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        if (_smokeTestMode || _updateBusy) return;
        string lang = _settings.Language;
        _updateBusy = true;
        _isCheckingUpdates = true;
        BtnCheckUpdates.IsEnabled = false;
        BtnCheckUpdates.Content = Strings.Get("BtnCheckingUpdates", lang);
        BtnDownloadUpdate.IsEnabled = false;
        UpdateStatusText.Text = Strings.Get("UpdateChecking", lang);

        _updateCts?.Dispose();
        _updateCts = new CancellationTokenSource();
        var ct = _updateCts.Token;

        _ = Task.Run(async () =>
        {
            UpdateCheckResult result;
            try
            {
                result = await _updateService.CheckForUpdatesAsync(SelfUpdateLauncher.GetCurrentVersion(), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                if (_allowClose) return;
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (_allowClose) return;
                    _updateBusy = false;
                    _isCheckingUpdates = false;
                    BtnCheckUpdates.IsEnabled = true;
                    BtnCheckUpdates.Content = Strings.Get("BtnCheckUpdates", _settings.Language);
                    BtnDownloadUpdate.IsEnabled = _discoveredRelease is not null;
                    UpdateStatusText.Text = Strings.Get("UpdateCancelled", _settings.Language);
                });
                return;
            }
            catch (Exception ex)
            {
                result = new UpdateCheckResult(false, SelfUpdateLauncher.GetCurrentVersion(), null, ex.Message);
            }

            if (_allowClose) return;
            _ = Dispatcher.BeginInvoke(() =>
            {
                if (_allowClose) return;
                _updateBusy = false;
                _isCheckingUpdates = false;
                BtnCheckUpdates.IsEnabled = true;
                BtnCheckUpdates.Content = Strings.Get("BtnCheckUpdates", _settings.Language);
                if (result.ErrorMessage is null)
                {
                    var nextSettings = _settings with { LastUpdateCheckUtc = DateTimeOffset.UtcNow };
                    if (result.IsUpdateAvailable && result.LatestRelease is { } rel &&
                        string.Equals(_settings.SkippedUpdateVersion, rel.Version.ToString(3), StringComparison.OrdinalIgnoreCase))
                    {
                        nextSettings = nextSettings with { SkippedUpdateVersion = string.Empty };
                    }
                    EmitSettings(nextSettings);
                }
                ApplyCheckResultToUi(result, manualCheck: true);
                UpdateCheckCompleted?.Invoke(result);
            });
        });
    }

    private void UpdateMirrorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncing) return;
        if (UpdateMirrorCombo.SelectedItem is ComboBoxItem { Tag: string mode })
        {
            string normalized = AppUpdateService.NormalizeMirrorMode(mode);
            CustomMirrorPanel.Visibility = normalized == "custom" ? Visibility.Visible : Visibility.Collapsed;
            EmitSettings(_settings with { UpdateDownloadMirror = normalized });
        }
    }

    private void CustomMirrorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        CustomMirrorPlaceholderText.Visibility = string.IsNullOrEmpty(CustomMirrorBox.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CustomMirrorBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyCustomMirror();
            OverlayFocusBehavior.ReturnFocusToGame(_latestSnapshot?.GameWindowHandle ?? IntPtr.Zero);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CustomMirrorBox.ClearValue(Border.BorderBrushProperty);
            OverlayFocusBehavior.ReturnFocusToGame(_latestSnapshot?.GameWindowHandle ?? IntPtr.Zero);
            e.Handled = true;
        }
    }

    private void BtnApplyMirror_Click(object sender, RoutedEventArgs e) => ApplyCustomMirror();

    private void ApplyCustomMirror()
    {
        string raw = CustomMirrorBox.Text.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            CustomMirrorBox.ClearValue(Border.BorderBrushProperty);
            EmitSettings(_settings with { UpdateCustomMirrorPrefix = string.Empty });
            return;
        }

        if (!AppUpdateService.TryNormalizeMirrorPrefix(raw, out string normalized))
        {
            CustomMirrorBox.BorderBrush = UiHelpers.TryBrush("DangerBrush", Colors.IndianRed);
            UpdateStatusText.Text = Strings.Get("UpdateInvalidMirrorPrefix", _settings.Language);
            return;
        }

        CustomMirrorBox.ClearValue(Border.BorderBrushProperty);
        CustomMirrorBox.Text = normalized;
        UpdateStatusText.Text = string.Empty;
        EmitSettings(_settings with { UpdateCustomMirrorPrefix = normalized });
    }

    private void BtnDownloadUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_smokeTestMode || _updateBusy || _discoveredRelease is null) return;
        if (string.Equals(_settings.UpdateDownloadMirror, "custom", StringComparison.OrdinalIgnoreCase))
        {
            string pendingPrefix = CustomMirrorBox.Text.Trim();
            if (!string.Equals(pendingPrefix, _settings.UpdateCustomMirrorPrefix, StringComparison.Ordinal))
            {
                ApplyCustomMirror();
                if (!string.IsNullOrEmpty(pendingPrefix) && !AppUpdateService.TryNormalizeMirrorPrefix(pendingPrefix, out _))
                    return;
            }
        }

        var release = _discoveredRelease;
        string lang = _settings.Language;

        _updateBusy = true;
        BtnCheckUpdates.IsEnabled = false;
        BtnDownloadUpdate.IsEnabled = false;
        BtnSkipUpdate.IsEnabled = false;
        BtnCancelUpdate.Visibility = Visibility.Visible;
        UpdateProgressBar.Visibility = Visibility.Visible;
        UpdateProgressBar.IsIndeterminate = false;
        UpdateProgressBar.Value = 0;
        UpdateStatusText.Text = string.Format(Strings.Get("UpdateDownloadingFmt", lang), release.Version.ToString(3), 0.0);

        _updateCts?.Dispose();
        _updateCts = new CancellationTokenSource();
        var ct = _updateCts.Token;
        var progress = new Progress<UpdateProgress>(p =>
        {
            if (_allowClose) return;
            string curLang = _settings.Language;
            if (p.StageKey == "UpdateDownloadingFmt")
            {
                UpdateProgressBar.IsIndeterminate = p.TotalBytes <= 0;
                UpdateProgressBar.Value = p.Percent;
                UpdateStatusText.Text = string.Format(Strings.Get("UpdateDownloadingFmt", curLang), release.Version.ToString(3), p.Percent);
            }
            else
            {
                UpdateProgressBar.IsIndeterminate = true;
                UpdateStatusText.Text = Strings.Get(p.StageKey, curLang);
            }
        });

        var options = new UpdateDownloadOptions(_settings.UpdateDownloadMirror, _settings.UpdateCustomMirrorPrefix);

        _ = Task.Run(async () =>
        {
            try
            {
                var prepared = await _updateService.DownloadAndPrepareUpdateAsync(release, progress, ct, options).ConfigureAwait(false);
                if (_allowClose) return;
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (_allowClose) return;
                    BtnCancelUpdate.Visibility = Visibility.Collapsed;
                    UpdateStatusText.Text = Strings.Get("UpdateRestarting", _settings.Language);
                    ApplyUpdateRequested?.Invoke(prepared);
                });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                if (_allowClose) return;
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (_allowClose) return;
                    _updateBusy = false;
                    UpdateProgressBar.Visibility = Visibility.Collapsed;
                    BtnCancelUpdate.Visibility = Visibility.Collapsed;
                    BtnCheckUpdates.IsEnabled = true;
                    BtnDownloadUpdate.IsEnabled = true;
                    BtnSkipUpdate.IsEnabled = true;
                    UpdateStatusText.Text = Strings.Get("UpdateCancelled", _settings.Language);
                });
            }
            catch (Exception ex)
            {
                if (_allowClose) return;
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (_allowClose) return;
                    _updateBusy = false;
                    UpdateProgressBar.Visibility = Visibility.Collapsed;
                    BtnCancelUpdate.Visibility = Visibility.Collapsed;
                    BtnCheckUpdates.IsEnabled = true;
                    BtnDownloadUpdate.IsEnabled = true;
                    BtnSkipUpdate.IsEnabled = true;
                    UpdateStatusText.Text = string.Format(Strings.Get("UpdateFailedFmt", _settings.Language), ex.Message);
                });
            }
        });
    }

    private void BtnOpenReleasePage_Click(object sender, RoutedEventArgs e)
    {
        SelfUpdateLauncher.OpenExternalReleaseUrl(_discoveredRelease?.ReleasePageUrl);
    }

    private void BtnSkipUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_discoveredRelease is null) return;
        string ver = _discoveredRelease.Version.ToString(3);
        _discoveredRelease = null;
        BtnDownloadUpdate.Visibility = Visibility.Collapsed;
        BtnOpenReleasePage.Visibility = Visibility.Collapsed;
        BtnSkipUpdate.Visibility = Visibility.Collapsed;
        UpdateNotesBorder.Visibility = Visibility.Collapsed;
        UpdateStatusText.Text = string.Empty;
        EmitSettings(_settings with { SkippedUpdateVersion = ver });
    }

    private void BtnCancelUpdate_Click(object sender, RoutedEventArgs e)
    {
        try { _updateCts?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        FlushPendingOpacity();
        FlushPendingGeometry();
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
        }
    }
}
