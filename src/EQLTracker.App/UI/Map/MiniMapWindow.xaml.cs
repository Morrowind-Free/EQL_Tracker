using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EQLTracker.App.Platform;
using EQLTracker.Core.Config;
using EQLTracker.Core.Localization;
using EQLTracker.Core.Map;
using EQLTracker.Core.Tracking;

namespace EQLTracker.App.UI.Map;

public partial class MiniMapWindow : Window
{
    private readonly EqMapLoader _mapLoader = new();
    private readonly DispatcherTimer _geometryTimer;
    private readonly DispatcherTimer _toastTimer;
    private AppSettings _settings;
    private TrackerUiSnapshot? _latestSnapshot;
    private bool _syncing;
    private bool _emittingSettings;
    private bool _allowClose;
    private bool _geometryDirty;
    private string _appliedLanguage = string.Empty;
    private string _loadedGameDir = string.Empty;
    private string _loadedMapGameDir = string.Empty;
    private string _loadedZoneFile = string.Empty;
    private string _loadedMapZoneFile = string.Empty;
    private string _loadedPack = string.Empty;
    private int _packLoadGen;
    private int _mapLoadGen;
    private bool _isMapLoading;
    private EqMapData? _currentMap;
    private MiniMapWaypoint? _activeWaypoint;
    private string _waypointZoneKey = string.Empty;
    private MiniMapContextTarget? _pendingContextTarget;

    internal bool LoadMapsSynchronously { get; set; }

    public event Action<AppSettings>? SettingsChanged;
    public event Action<SpawnRow>? SpawnToggled;
    public event Action<string>? TrackedHitUntracked;
    public event Action? ClosedByUser;

    public MiniMapWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings.Clamp();

        OverlayFocusBehavior.Attach(this);

        MapCanvas.ZoomChanged += z => UpdateSettings(_settings with { MiniMapZoom = z });
        MapCanvas.AutoCenterDisabled += () =>
        {
            UpdateSettings(_settings with { MiniMapAutoCenter = false });
            SyncControls();
        };
        MapCanvas.SpawnClicked += row => SpawnToggled?.Invoke(row);
        MapCanvas.TrackedHitClicked += label => TrackedHitUntracked?.Invoke(label);

        ApplyGeometry();
        SyncControls();
        ApplyLocalization();

        _geometryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _geometryTimer.Tick += (_, _) => FlushPendingGeometry();

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            CopiedToast.Visibility = Visibility.Collapsed;
        };

        LocationChanged += (_, _) => ScheduleGeometrySave();
        SizeChanged += (_, _) => ScheduleGeometrySave();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && _latestSnapshot is not null)
                Update(_latestSnapshot);
        };
        Closing += OnClosing;
    }

    public void ApplySettingsExternal(AppSettings settings)
    {
        if (_emittingSettings) return;
        _settings = settings.Clamp();
        Topmost = _settings.Topmost;
        SyncControls();
        if (!string.Equals(_appliedLanguage, _settings.Language, StringComparison.Ordinal))
            ApplyLocalization();
        if (_latestSnapshot is not null)
            Update(_latestSnapshot);
    }

    public void Update(TrackerUiSnapshot snap)
    {
        _latestSnapshot = snap;
        if (!IsVisible) return;

        string lang = _settings.Language;

        if (snap.State != TrackerConnectionState.Connected)
        {
            if (_activeWaypoint is not null)
            {
                _activeWaypoint = null;
                _waypointZoneKey = string.Empty;
                MapCanvas.SetWaypoint(null);
            }
            UiHelpers.SetVisibilityIfChanged(WaypointBar, Visibility.Collapsed);
            UiHelpers.SetTextIfChanged(PlayerZText, "Z: —");
            UiHelpers.SetTextIfChanged(TitleZoneText, Strings.Get("MiniMapTitle", lang));
            UiHelpers.SetVisibilityIfChanged(NoMapText, Visibility.Collapsed);
            MapCanvas.SetMapData(null, _settings.Theme == "Light", _settings.AccentColor);
            MapCanvas.UpdateFrame(false, 0, 0, 0, [], [], _settings.NameMode, _settings.MiniMapShowLabels, _settings.MiniMapShowAllSpawns, _settings.MiniMapAutoCenter, _settings.MiniMapZoom, _settings.MiniMapLabelMode, _settings.MiniMapLabelFontSize, 0f, _settings.MiniMapHeightFilterEnabled, _settings.MiniMapHeightRange);
            return;
        }

        string zoneKey = $"{snap.ZoneFile}|{snap.MapZoneFile}|{snap.InstanceId}";
        if (_activeWaypoint is not null && !string.Equals(zoneKey, _waypointZoneKey, StringComparison.OrdinalIgnoreCase))
        {
            _activeWaypoint = null;
            _waypointZoneKey = string.Empty;
            MapCanvas.SetWaypoint(null);
        }

        if (_settings.MiniMapHeightFilterEnabled)
            UiHelpers.SetTextIfChanged(PlayerZText, string.Format(CultureInfo.InvariantCulture, "Z: {0:F0}", snap.PlayerZ));
        UpdateWaypointBar(snap);

        string zoneTitle = snap.EffectiveZoneName;
        UiHelpers.SetTextIfChanged(TitleZoneText, !string.IsNullOrEmpty(zoneTitle) ? zoneTitle : Strings.Get("MiniMapTitle", lang));

        if (!string.Equals(_loadedGameDir, snap.GameDir, StringComparison.OrdinalIgnoreCase))
        {
            _loadedGameDir = snap.GameDir;
            int packGen = ++_packLoadGen;
            string gameDir = _loadedGameDir;
            if (LoadMapsSynchronously)
            {
                _syncing = true;
                try
                {
                    var packs = EqMapLoader.DiscoverPacks(gameDir);
                    PackCombo.ItemsSource = packs;
                    if (packs.Count > 0)
                    {
                        PackCombo.SelectedItem = packs.FirstOrDefault(p => string.Equals(p, _settings.MiniMapPack, StringComparison.OrdinalIgnoreCase))
                                                 ?? packs[0];
                    }
                }
                finally
                {
                    _syncing = false;
                }
            }
            else
            {
                _ = Task.Run(() => EqMapLoader.DiscoverPacks(gameDir)).ContinueWith(t =>
                {
                    if (t.IsFaulted || _allowClose) return;
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (_allowClose || packGen != _packLoadGen) return;
                        _syncing = true;
                        try
                        {
                            var packs = t.Result;
                            PackCombo.ItemsSource = packs;
                            if (packs.Count > 0)
                            {
                                PackCombo.SelectedItem = packs.FirstOrDefault(p => string.Equals(p, _settings.MiniMapPack, StringComparison.OrdinalIgnoreCase))
                                                         ?? packs[0];
                            }
                        }
                        finally
                        {
                            _syncing = false;
                        }
                        if (IsVisible &&
                            _latestSnapshot is { State: TrackerConnectionState.Connected } cur &&
                            PackCombo.SelectedItem is string sel &&
                            !string.Equals(sel, _loadedPack, StringComparison.OrdinalIgnoreCase))
                        {
                            Update(cur);
                        }
                    });
                }, TaskScheduler.Default);
            }
        }

        string effectivePack = PackCombo.SelectedItem as string ?? _settings.MiniMapPack;
        if (!string.Equals(_loadedMapGameDir, snap.GameDir, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(_loadedZoneFile, snap.ZoneFile, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(_loadedMapZoneFile, snap.MapZoneFile, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(_loadedPack, effectivePack, StringComparison.OrdinalIgnoreCase))
        {
            _loadedMapGameDir = snap.GameDir;
            _loadedZoneFile = snap.ZoneFile;
            _loadedMapZoneFile = snap.MapZoneFile;
            _loadedPack = effectivePack;

            if (LoadMapsSynchronously)
            {
                _mapLoadGen++;
                _isMapLoading = false;
                _currentMap = _mapLoader.LoadZone(snap.GameDir, effectivePack, snap.ZoneFile, snap.MapZoneFile);
            }
            else if (_mapLoader.TryGetCachedZone(snap.GameDir, effectivePack, snap.ZoneFile, snap.MapZoneFile, out var cachedMap))
            {
                _mapLoadGen++;
                _isMapLoading = false;
                _currentMap = cachedMap;
            }
            else
            {
                int mapGen = ++_mapLoadGen;
                _isMapLoading = true;
                _currentMap = null;
                string gDir = snap.GameDir;
                string pack = effectivePack;
                string zf = snap.ZoneFile;
                string mzf = snap.MapZoneFile;
                _ = Task.Run(() => _mapLoader.LoadZone(gDir, pack, zf, mzf)).ContinueWith(t =>
                {
                    if (_allowClose) return;
                    EqMapData? loaded = t.IsFaulted ? null : t.Result;
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (_allowClose || mapGen != _mapLoadGen) return;
                        _isMapLoading = false;
                        _currentMap = loaded;
                        if (IsVisible && _latestSnapshot is { State: TrackerConnectionState.Connected } cur)
                        {
                            bool loadedHasMap = _currentMap is not null && !_currentMap.IsEmpty;
                            UiHelpers.SetVisibilityIfChanged(NoMapText, loadedHasMap ? Visibility.Collapsed : Visibility.Visible);
                            MapCanvas.SetMapData(_currentMap, _settings.Theme == "Light", _settings.AccentColor);
                            MapCanvas.UpdateFrame(
                                true,
                                cur.PlayerY,
                                cur.PlayerX,
                                cur.Heading,
                                cur.Rows,
                                cur.Hits,
                                _settings.NameMode,
                                _settings.MiniMapShowLabels,
                                _settings.MiniMapShowAllSpawns,
                                _settings.MiniMapAutoCenter,
                                _settings.MiniMapZoom,
                                _settings.MiniMapLabelMode,
                                _settings.MiniMapLabelFontSize,
                                cur.PlayerZ,
                                _settings.MiniMapHeightFilterEnabled,
                                _settings.MiniMapHeightRange);
                        }
                    });
                }, TaskScheduler.Default);
            }
        }

        bool hasMap = _currentMap is not null && !_currentMap.IsEmpty;
        UiHelpers.SetVisibilityIfChanged(NoMapText, (_isMapLoading || hasMap) ? Visibility.Collapsed : Visibility.Visible);
        MapCanvas.SetMapData(_currentMap, _settings.Theme == "Light", _settings.AccentColor);
        MapCanvas.UpdateFrame(
            true,
            snap.PlayerY,
            snap.PlayerX,
            snap.Heading,
            snap.Rows,
            snap.Hits,
            _settings.NameMode,
            _settings.MiniMapShowLabels,
            _settings.MiniMapShowAllSpawns,
            _settings.MiniMapAutoCenter,
            _settings.MiniMapZoom,
            _settings.MiniMapLabelMode,
            _settings.MiniMapLabelFontSize,
            snap.PlayerZ,
            _settings.MiniMapHeightFilterEnabled,
            _settings.MiniMapHeightRange);
    }

    public void ForceClose()
    {
        _allowClose = true;
        _geometryTimer.Stop();
        _toastTimer.Stop();
        Close();
    }

    public void ShowNear(Window owner, IEnumerable<Window>? otherOpenWindows = null)
    {
        Topmost = _settings.Topmost;
        _syncing = true;
        try
        {
            if (_settings.MiniMapLeft is double l && _settings.MiniMapTop is double t && UiHelpers.IsOnAnyScreen(l, t))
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

    private void ApplyGeometry()
    {
        Width = _settings.MiniMapWidth;
        Height = _settings.MiniMapHeight;
        Topmost = _settings.Topmost;
        if (_settings.MiniMapLeft is double l && _settings.MiniMapTop is double t && UiHelpers.IsOnAnyScreen(l, t))
        {
            Left = l;
            Top = t;
        }
    }

    public void ResetPositionIfOffScreen()
    {
        if (!UiHelpers.IsOnAnyScreen(Left, Top))
        {
            var area = SystemParameters.WorkArea;
            Left = area.Left + 24;
            Top = area.Top + 60;
            SaveGeometry();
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
        SaveGeometry();
    }

    private void SaveGeometry()
    {
        if (!IsLoaded || _syncing) return;
        UpdateSettings(_settings with { MiniMapLeft = Left, MiniMapTop = Top, MiniMapWidth = Width, MiniMapHeight = Height });
    }

    private void SyncControls()
    {
        _syncing = true;
        try
        {
            BtnAutoCenter.IsChecked = _settings.MiniMapAutoCenter;
            BtnLabels.IsChecked = _settings.MiniMapShowLabels;
            BtnAllSpawns.IsChecked = _settings.MiniMapShowAllSpawns;
            BtnHeightFilter.IsChecked = _settings.MiniMapHeightFilterEnabled;
            UiHelpers.SetVisibilityIfChanged(HeightFilterBar, _settings.MiniMapHeightFilterEnabled ? Visibility.Visible : Visibility.Collapsed);
            HeightRangeSlider.Value = _settings.MiniMapHeightRange;
            UiHelpers.SetTextIfChanged(HeightRangeValueText, string.Format(CultureInfo.InvariantCulture, "±{0:F0}", _settings.MiniMapHeightRange));
            if (PackCombo.ItemsSource is IEnumerable<string> packs)
            {
                string? matched = packs.FirstOrDefault(p => string.Equals(p, _settings.MiniMapPack, StringComparison.OrdinalIgnoreCase));
                if (matched is not null && !Equals(PackCombo.SelectedItem, matched))
                    PackCombo.SelectedItem = matched;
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
        BtnAutoCenter.Content = Strings.Get("MiniMapAutoCenter", lang);
        BtnAutoCenter.ToolTip = Strings.Get("TipMiniMapCenter", lang);
        BtnLabels.Content = Strings.Get("MiniMapLabels", lang);
        BtnLabels.ToolTip = Strings.Get("TipMiniMapLabels", lang);
        BtnAllSpawns.Content = Strings.Get("MiniMapAllSpawns", lang);
        BtnAllSpawns.ToolTip = Strings.Get("TipMiniMapAll", lang);
        BtnHeightFilter.Content = Strings.Get("MiniMapHeightFilter", lang);
        BtnHeightFilter.ToolTip = Strings.Get("TipMiniMapHeightFilter", lang);
        HeightFilterLabel.Text = Strings.Get("MiniMapHeightBarLabel", lang);
        HeightRangeSlider.ToolTip = Strings.Get("TipMiniMapHeightRange", lang);
        BtnCopyWaypoint.ToolTip = Strings.Get("TipCopyWaypoint", lang);
        BtnClearWaypoint.ToolTip = Strings.Get("TipClearWaypoint", lang);
        MenuMapTrackSpawn.Header = Strings.Get("MenuMapTrackSpawn", lang);
        MenuMapCopyWaypointWay.Header = Strings.Get("MenuMapCopyWaypointWay", lang);
        MenuMapClearWaypoint.Header = Strings.Get("MenuMapClearWaypoint", lang);
        CopiedToastText.Text = Strings.Get("Copied", lang);
        BtnClose.ToolTip = Strings.Get("TipCloseMiniMap", lang);
        ResizeThumb.ToolTip = Strings.Get("TipResize", lang);
        PackCombo.ToolTip = Strings.Get("TipMiniMapPack", lang);
        NoMapText.Text = Strings.Get("MiniMapNoMap", lang);
        FooterHintText.Text = Strings.Get("MiniMapHint", lang);
        MapCanvas.SetWaypoint(_activeWaypoint, Strings.Get("MiniMapWaypointDefault", lang));
        if (_latestSnapshot is { State: TrackerConnectionState.Connected } cur)
            UpdateWaypointBar(cur);
    }

    private void UpdateSettings(AppSettings updated)
    {
        _settings = updated.Clamp();
        _emittingSettings = true;
        try
        {
            SettingsChanged?.Invoke(_settings);
        }
        finally
        {
            _emittingSettings = false;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep &&
            (UiHelpers.HasAncestor<ButtonBase>(dep) || UiHelpers.HasAncestor<ComboBox>(dep)))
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

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        Width = Math.Clamp(Width + e.HorizontalChange, MinWidth, 1200);
        Height = Math.Clamp(Height + e.VerticalChange, MinHeight, 1200);
    }

    private void BtnAutoCenter_Click(object sender, RoutedEventArgs e)
    {
        bool next = !_settings.MiniMapAutoCenter;
        UpdateSettings(_settings with { MiniMapAutoCenter = next });
        SyncControls();
        if (next) MapCanvas.CenterOnPlayer();
        if (_latestSnapshot is not null) Update(_latestSnapshot);
    }

    private void BtnLabels_Click(object sender, RoutedEventArgs e)
    {
        UpdateSettings(_settings with { MiniMapShowLabels = !_settings.MiniMapShowLabels });
        SyncControls();
        if (_latestSnapshot is not null) Update(_latestSnapshot);
    }

    private void BtnAllSpawns_Click(object sender, RoutedEventArgs e)
    {
        UpdateSettings(_settings with { MiniMapShowAllSpawns = !_settings.MiniMapShowAllSpawns });
        SyncControls();
        if (_latestSnapshot is not null) Update(_latestSnapshot);
    }

    private void BtnHeightFilter_Click(object sender, RoutedEventArgs e)
    {
        UpdateSettings(_settings with { MiniMapHeightFilterEnabled = !_settings.MiniMapHeightFilterEnabled });
        SyncControls();
        if (_latestSnapshot is not null) Update(_latestSnapshot);
    }

    private void HeightRangeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _syncing || HeightRangeValueText is null) return;
        double val = MiniMapHeightFilter.ClampRange(Math.Round(e.NewValue / 5.0) * 5.0);
        UiHelpers.SetTextIfChanged(HeightRangeValueText, string.Format(CultureInfo.InvariantCulture, "±{0:F0}", val));
        if (Math.Abs(val - _settings.MiniMapHeightRange) < 0.05) return;
        UpdateSettings(_settings with { MiniMapHeightRange = val });
        if (_latestSnapshot is not null) Update(_latestSnapshot);
    }

    private void MapCanvas_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (_latestSnapshot is not { State: TrackerConnectionState.Connected })
        {
            e.Handled = true;
            return;
        }

        Point pt = Mouse.GetPosition(MapCanvas);
        var target = MapCanvas.ResolveContextPoint(pt);
        _pendingContextTarget = target;

        string lang = _settings.Language;
        MenuMapSetWaypoint.Visibility = target.IsOnWaypoint ? Visibility.Collapsed : Visibility.Visible;
        MenuMapSetWaypoint.Header = !string.IsNullOrWhiteSpace(target.Label)
            ? string.Format(Strings.Get("MenuMapSetWaypointFmt", lang), target.Label)
            : Strings.Get("MenuMapSetWaypoint", lang);

        MenuMapCopyWay.Header = !string.IsNullOrWhiteSpace(target.Label)
            ? string.Format(Strings.Get("MenuMapCopyWayFmt", lang), target.Label)
            : Strings.Get("MenuMapCopyWay", lang);

        MenuMapTrackSpawn.Visibility = (target.Spawn is not null || target.Hit is not null)
            ? Visibility.Visible
            : Visibility.Collapsed;

        bool hasWaypoint = _activeWaypoint is not null;
        MenuMapWaypointSep.Visibility = hasWaypoint ? Visibility.Visible : Visibility.Collapsed;
        MenuMapCopyWaypointWay.Visibility = hasWaypoint ? Visibility.Visible : Visibility.Collapsed;
        MenuMapClearWaypoint.Visibility = hasWaypoint ? Visibility.Visible : Visibility.Collapsed;
    }

    private void MenuMapSetWaypoint_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingContextTarget is not { } target ||
            _latestSnapshot is not { State: TrackerConnectionState.Connected } snap)
        {
            return;
        }

        string lang = _settings.Language;
        _activeWaypoint = new MiniMapWaypoint(target.LocY, target.LocX, target.LocZ, target.Label);
        _waypointZoneKey = $"{snap.ZoneFile}|{snap.MapZoneFile}|{snap.InstanceId}";
        MapCanvas.SetWaypoint(_activeWaypoint, Strings.Get("MiniMapWaypointDefault", lang));
        UpdateWaypointBar(snap);
        if (_latestSnapshot is not null) Update(_latestSnapshot);
    }

    private void MenuMapCopyWay_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingContextTarget is not { } target)
            return;
        if (ClipboardHelper.TrySetText(MiniMapWaypoint.FormatWayCommand(target.LocY, target.LocX, target.LocZ)))
            ShowCopiedToast();
    }

    private void MenuMapTrackSpawn_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingContextTarget is not { } target)
            return;
        if (target.Spawn is not null)
            SpawnToggled?.Invoke(target.Spawn);
        else if (target.Hit is not null)
            TrackedHitUntracked?.Invoke(target.Hit.MatchedEntryKey);
    }

    private void MenuMapCopyWaypointWay_Click(object sender, RoutedEventArgs e) => CopyActiveWaypoint();

    private void MenuMapClearWaypoint_Click(object sender, RoutedEventArgs e) => ClearActiveWaypoint();

    private void BtnCopyWaypoint_Click(object sender, RoutedEventArgs e) => CopyActiveWaypoint();

    private void BtnClearWaypoint_Click(object sender, RoutedEventArgs e) => ClearActiveWaypoint();

    private void CopyActiveWaypoint()
    {
        if (_activeWaypoint is { } wp && ClipboardHelper.TrySetText(wp.ToWayCommand()))
            ShowCopiedToast();
    }

    private void ClearActiveWaypoint()
    {
        if (_activeWaypoint is null) return;
        _activeWaypoint = null;
        _waypointZoneKey = string.Empty;
        MapCanvas.SetWaypoint(null);
        UiHelpers.SetVisibilityIfChanged(WaypointBar, Visibility.Collapsed);
        if (_latestSnapshot is not null) Update(_latestSnapshot);
    }

    private void UpdateWaypointBar(TrackerUiSnapshot snap)
    {
        if (_activeWaypoint is not { } wp)
        {
            UiHelpers.SetVisibilityIfChanged(WaypointBar, Visibility.Collapsed);
            return;
        }

        string lang = _settings.Language;
        var dir = DirectionMath.Compute(snap.PlayerY, snap.PlayerX, snap.PlayerZ, snap.Heading, wp.Y, wp.X, wp.Z);
        string wpName = string.IsNullOrWhiteSpace(wp.Label) ? Strings.Get("MiniMapWaypointDefault", lang) : wp.Label;
        string dzNote = Math.Abs(wp.Z - snap.PlayerZ) >= 5f
            ? string.Format(CultureInfo.InvariantCulture, " (ΔZ {0:+#;-#;0})", wp.Z - snap.PlayerZ)
            : string.Empty;
        string text = $"{wpName} · {dir.ArrowGlyph} {Strings.DirectionPhrase(dir, lang)} · {dir.Distance3D:F0}{dzNote}";
        UiHelpers.SetTextIfChanged(WaypointInfoText, text);
        UiHelpers.SetVisibilityIfChanged(WaypointBar, Visibility.Visible);
    }

    private void ShowCopiedToast()
    {
        CopiedToast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void PackCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        if (PackCombo.SelectedItem is string pack)
        {
            UpdateSettings(_settings with { MiniMapPack = pack });
            if (_latestSnapshot is not null) Update(_latestSnapshot);
        }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        ClosedByUser?.Invoke();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        FlushPendingGeometry();
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
            ClosedByUser?.Invoke();
        }
    }
}
