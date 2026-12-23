using System.ComponentModel;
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
            UiHelpers.SetTextIfChanged(TitleZoneText, Strings.Get("MiniMapTitle", lang));
            UiHelpers.SetVisibilityIfChanged(NoMapText, Visibility.Collapsed);
            MapCanvas.SetMapData(null, _settings.Theme == "Light", _settings.AccentColor);
            MapCanvas.UpdateFrame(false, 0, 0, 0, [], [], _settings.NameMode, _settings.MiniMapShowLabels, _settings.MiniMapShowAllSpawns, _settings.MiniMapAutoCenter, _settings.MiniMapZoom, _settings.MiniMapLabelMode, _settings.MiniMapLabelFontSize);
            return;
        }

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
                                _settings.MiniMapLabelFontSize);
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
            _settings.MiniMapLabelFontSize);
    }

    public void ForceClose()
    {
        _allowClose = true;
        _geometryTimer.Stop();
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
        BtnClose.ToolTip = Strings.Get("TipCloseMiniMap", lang);
        ResizeThumb.ToolTip = Strings.Get("TipResize", lang);
        PackCombo.ToolTip = Strings.Get("TipMiniMapPack", lang);
        NoMapText.Text = Strings.Get("MiniMapNoMap", lang);
        FooterHintText.Text = Strings.Get("MiniMapHint", lang);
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
