using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EQLTracker.App.Platform;
using EQLTracker.App.UI;
using EQLTracker.App.UI.Controls;
using EQLTracker.App.UI.Map;
using EQLTracker.App.UI.Themes;
using EQLTracker.App.UI.ViewModels;
using EQLTracker.App.UI.Windows;
using EQLTracker.Core.Config;
using EQLTracker.Core.Data;
using EQLTracker.Core.Localization;
using EQLTracker.Core.Memory;
using EQLTracker.Core.Tracking;

namespace EQLTracker.App;

public partial class MainWindow : Window
{
    private readonly SettingsStore _settingsStore;
    private readonly TrackerEngine _engine;
    private readonly GameDataCacheStore _cacheStore;
    private readonly GameDataSyncService _syncService;
    private readonly WikiHoverCardService _hoverService;
    private readonly TrayIconManager? _tray;
    private readonly MiniMapWindow? _miniMapWindow;
    private readonly SettingsWindow _settingsWindow;
    private readonly GuideWindow _guideWindow;
    private readonly bool _smokeTestMode;
    private readonly DispatcherTimer _toastTimer;
    private readonly DispatcherTimer _donateTimer;

    private readonly ObservableCollection<SpawnItemVm> _spawnItems = [];
    private readonly ObservableCollection<TrackedHitVm> _hitItems = [];
    private readonly ObservableCollection<MissingTrackedVm> _missingItems = [];

    private readonly Dictionary<string, GridViewColumn> _columnsByKey;
    private readonly Dictionary<GridViewColumn, string> _keysByColumn;
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _filterTimer;

    private AppSettings _settings;
    private TrackerUiSnapshot? _latestSnapshot;
    private TrackerUiSnapshot? _pendingSnapshot;
    private int _renderScheduled;
    private int[] _lastClientPids = [];
    private bool _syncingControls;
    private bool _applyingColumns;
    private bool _isClosing;
    private bool _settingsDirty;
    private bool _trackContainsMode;
    private double _expandedHeight;
    private volatile bool _mainWindowActive;
    private volatile bool _miniMapActive;
    private DependencyPropertyDescriptor? _columnWidthDesc;
    private EventHandler? _columnWidthChangedHandler;

    private int _themeVersion;
    private Brush _rowBgBrush = Brushes.Transparent;
    private Brush _trackedBgBrush = Brushes.Transparent;
    private Brush _accentBrush = Brushes.Gold;
    private Brush _secondaryBrush = Brushes.Gray;
    private Brush _mutedBrush = Brushes.Gray;
    private Brush _mobDotBrush = Brushes.IndianRed;
    private Brush _playerDotBrush = Brushes.CornflowerBlue;
    private Brush _petDotBrush = Brushes.MediumSeaGreen;
    private Brush _goodBrush = Brushes.LimeGreen;
    private Brush _dangerBrush = Brushes.IndianRed;
    private Brush _warnBrush = Brushes.Orange;
    private Brush _warnSoftBrush = Brushes.Transparent;
    private Brush _accentSoftBrush = Brushes.Transparent;
    private string _lastAppliedTheme = string.Empty;
    private string _lastAppliedAccent = string.Empty;
    private double _lastAppliedOpacity = double.NaN;
    private string _lastPrioritizedZoneKey = string.Empty;

    public MainWindow(SettingsStore settingsStore, AppSettings settings, bool smokeTestMode = false)
    {
        InitializeComponent();

        _settingsStore = settingsStore;
        _settings = settings.Clamp();
        _smokeTestMode = smokeTestMode;
        _expandedHeight = _settings.WindowHeight;
        _lastAppliedTheme = _settings.Theme;
        _lastAppliedAccent = _settings.AccentColor;
        _lastAppliedOpacity = _settings.BackgroundOpacity;

        _cacheStore = new GameDataCacheStore();
        _syncService = new GameDataSyncService(_cacheStore);
        _hoverService = new WikiHoverCardService(_cacheStore, _syncService);
        _hoverService.SetLanguage(_settings.Language);

        _columnsByKey = new Dictionary<string, GridViewColumn>(StringComparer.Ordinal)
        {
            ["Star"] = ColStar,
            ["Level"] = ColLevel,
            ["Direction"] = ColDirection,
            ["Distance"] = ColDistance,
            ["Name"] = ColName,
            ["Coords"] = ColCoords,
        };
        _keysByColumn = _columnsByKey.ToDictionary(kv => kv.Value, kv => kv.Key);

        SpawnList.ItemsSource = _spawnItems;
        TrackedHitsList.ItemsSource = _hitItems;
        MissingTrackedList.ItemsSource = _missingItems;

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            CopiedToast.Visibility = Visibility.Collapsed;
        };

        _donateTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2600) };
        _donateTimer.Tick += (_, _) =>
        {
            _donateTimer.Stop();
            DonatePopup.IsOpen = false;
        };

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _saveTimer.Tick += (_, _) => FlushPendingSettingsSaveAsync();

        _filterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _filterTimer.Tick += (_, _) =>
        {
            _filterTimer.Stop();
            ApplyFilterInputsNow();
        };

        RefreshCachedBrushes();
        OverlayFocusBehavior.Attach(this);

        _engine = new TrackerEngine(_settings);
        _engine.SetAppForegroundProvider(() => _mainWindowActive || _miniMapActive || _settingsWindow?.IsActive == true || _guideWindow?.IsActive == true);
        _engine.SnapshotUpdated += OnSnapshotUpdated;
        _engine.ZonePresetsChanged += OnZonePresetsChanged;
        Activated += (_, _) => _mainWindowActive = true;
        Deactivated += (_, _) => _mainWindowActive = false;

        _settingsWindow = new SettingsWindow(_settings, _cacheStore, _syncService, smokeTestMode);
        _settingsWindow.SettingsChanged += OnChildSettingsChanged;
        _settingsWindow.RelocateRequested += () => _engine.RequestRelocate();

        _guideWindow = new GuideWindow(_settings, _cacheStore, _syncService, _hoverService, smokeTestMode);
        _guideWindow.SettingsChanged += updated => SaveSettings(_settings with
        {
            GuideWindowLeft = updated.GuideWindowLeft,
            GuideWindowTop = updated.GuideWindowTop,
            GuideWindowWidth = updated.GuideWindowWidth,
            GuideWindowHeight = updated.GuideWindowHeight,
        });
        _guideWindow.TrackTargetRequested += (label, ann, mode) => _engine.SetAnnotatedTarget(label, ann, mode);
        _guideWindow.UntrackSourceRequested += (entryKey, sourceId) => _engine.RemoveAnnotationSource(entryKey, sourceId);
        _guideWindow.ClearTabTracksRequested += kind => _engine.ClearTrackedByKind(kind);
        _guideWindow.CopiedToastRequested += _ => ShowCopiedToast();

        if (!_smokeTestMode)
        {
            _miniMapWindow = new MiniMapWindow(_settings);
            _miniMapWindow.SettingsChanged += updated => SaveSettings(MergeMiniMapSettings(_settings, updated));
            _miniMapWindow.SpawnToggled += row =>
            {
                _engine.ToggleTrackRow(row);
            };
            _miniMapWindow.TrackedHitUntracked += key => _engine.UntrackEntry(key);
            _miniMapWindow.ClosedByUser += () =>
            {
                _miniMapActive = false;
                SaveSettings(_settings with { MiniMapOpen = false });
                SyncControlsFromSettings();
                UpdateEnginePresence();
            };
            _miniMapWindow.Activated += (_, _) => _miniMapActive = true;
            _miniMapWindow.Deactivated += (_, _) => _miniMapActive = false;
            _miniMapWindow.IsVisibleChanged += (_, _) =>
            {
                if (!_miniMapWindow.IsVisible)
                    _miniMapActive = false;
                UpdateEnginePresence();
            };

            _tray = new TrayIconManager(
                initialLanguage: _settings.Language,
                onToggleShow: () => Dispatcher.Invoke(ToggleVisibility),
                onToggleMiniMap: () => Dispatcher.Invoke(ToggleMiniMap),
                onToggleTheme: () => Dispatcher.Invoke(ToggleTheme),
                onRelocate: () => _engine.RequestRelocate(),
                onResetPosition: () => Dispatcher.Invoke(ResetWindowPosition),
                onExit: () => Dispatcher.Invoke(ExitApplication));

            if (_settings.MiniMapOpen)
                _miniMapWindow.Show();
        }

        ApplyWindowGeometryFromSettings();
        ApplyColumnLayoutFromSettings();
        HookColumnChanges();
        SyncControlsFromSettings();
        ApplyLocalizedText();

        Closing += OnWindowClosing;
        Loaded += (_, _) => UpdateEnginePresence();
        IsVisibleChanged += (_, _) => UpdateEnginePresence();
        StateChanged += (_, _) => UpdateEnginePresence();
        LocationChanged += (_, _) => SaveGeometryIfReady();
        SizeChanged += (_, _) => SaveGeometryIfReady();
        TelemetryCard.SizeChanged += (_, _) =>
        {
            if (_latestSnapshot is { State: TrackerConnectionState.Connected } s)
            {
                UpdateVitalBar(HpPctText, HpBarFill, s.HpRatio, s.Hp, s.HpMax);
                UpdateVitalBar(MpPctText, MpBarFill, s.ManaRatio, s.Mana, s.ManaMax);
            }
        };

        UpdateEnginePresence();
        if (!_smokeTestMode)
        {
            _engine.Start();
            _ = Task.Run(() =>
            {
                _cacheStore.LoadFromDisk();
                _syncService.SetBackgroundWarmupEnabled(_settings.BackgroundCacheEnabled);
            });
        }
    }

    internal void RunSmokeTestChildWindows()
    {
        _settingsWindow.Show();
        _settingsWindow.UpdateLayout();
        _settingsWindow.Hide();

        _guideWindow.OpenTab(GuideTabKind.Epic);
        _guideWindow.UpdateLayout();
        _guideWindow.OpenTab(GuideTabKind.Race);
        _guideWindow.UpdateLayout();
        _guideWindow.OpenTab(GuideTabKind.BiS);
        _guideWindow.UpdateLayout();
        _guideWindow.Hide();
    }

    private void ApplyWindowGeometryFromSettings()
    {
        Width = _settings.WindowWidth;
        Height = _settings.WindowHeight;
        Topmost = _settings.Topmost;

        if (_settings.WindowLeft is double left && _settings.WindowTop is double top && UiHelpers.IsOnAnyScreen(left, top))
        {
            Left = left;
            Top = top;
        }
        else
        {
            var area = SystemParameters.WorkArea;
            Left = Math.Max(area.Left + 16, area.Right - Width - 20);
            Top = area.Top + 60;
        }

        ApplyCollapsedState(_settings.Collapsed, saveGeometry: false);
    }

    private void ApplyColumnLayoutFromSettings()
    {
        _applyingColumns = true;
        try
        {
            SpawnGridView.Columns.Clear();
            foreach (string key in _settings.ColumnOrder)
            {
                if (_columnsByKey.TryGetValue(key, out var col))
                {
                    if (_settings.ColumnWidths.TryGetValue(key, out double width))
                        col.Width = width;
                    SpawnGridView.Columns.Add(col);
                }
            }
        }
        finally
        {
            _applyingColumns = false;
        }
    }

    private void HookColumnChanges()
    {
        ((INotifyCollectionChanged)SpawnGridView.Columns).CollectionChanged += (_, _) => PersistColumnLayout();
        _columnWidthDesc = DependencyPropertyDescriptor.FromProperty(GridViewColumn.WidthProperty, typeof(GridViewColumn));
        _columnWidthChangedHandler = (_, _) => PersistColumnLayout();
        foreach (var col in _columnsByKey.Values)
            _columnWidthDesc?.AddValueChanged(col, _columnWidthChangedHandler);
    }

    internal static AppSettings MergeMiniMapSettings(AppSettings current, AppSettings miniMapUpdate) => current with
    {
        MiniMapLeft = miniMapUpdate.MiniMapLeft,
        MiniMapTop = miniMapUpdate.MiniMapTop,
        MiniMapWidth = miniMapUpdate.MiniMapWidth,
        MiniMapHeight = miniMapUpdate.MiniMapHeight,
        MiniMapZoom = miniMapUpdate.MiniMapZoom,
        MiniMapAutoCenter = miniMapUpdate.MiniMapAutoCenter,
        MiniMapShowLabels = miniMapUpdate.MiniMapShowLabels,
        MiniMapShowAllSpawns = miniMapUpdate.MiniMapShowAllSpawns,
        MiniMapPack = miniMapUpdate.MiniMapPack,
    };

    private void PersistColumnLayout()
    {
        if (!IsLoaded || _applyingColumns || _isClosing) return;

        var order = new List<string>(SpawnGridView.Columns.Count);
        var widths = new Dictionary<string, double>(_settings.ColumnWidths, StringComparer.Ordinal);
        foreach (var col in SpawnGridView.Columns)
        {
            if (_keysByColumn.TryGetValue(col, out string? key))
            {
                order.Add(key);
                if (double.IsFinite(col.Width) && col.Width > 0)
                    widths[key] = Math.Round(col.Width, 1);
            }
        }

        if (order.Count == _columnsByKey.Count)
            SaveSettings(_settings with { ColumnOrder = order, ColumnWidths = widths });
    }

    private void ResetWindowPosition()
    {
        var area = SystemParameters.WorkArea;
        Left = Math.Max(area.Left + 16, area.Right - Width - 20);
        Top = area.Top + 60;
        Show();
        ActivateOverlay();
        SaveSettings(_settings with { WindowLeft = Left, WindowTop = Top });
        _miniMapWindow?.ResetPositionIfOffScreen();
    }

    private void ToggleVisibility()
    {
        if (IsVisible)
        {
            Hide();
            UpdateEnginePresence();
        }
        else
        {
            Show();
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            ActivateOverlay();
            UpdateEnginePresence();
            if (_latestSnapshot is not null && (!_latestSnapshot.IsPartialSnapshot || _settings.Collapsed))
                RenderSnapshot(_latestSnapshot);
        }
    }

    private void ActivateOverlay()
    {
        Topmost = false;
        Topmost = _settings.Topmost;
    }

    private void SaveGeometryIfReady()
    {
        if (!IsLoaded || _syncingControls || _isClosing) return;
        if (_settings.Collapsed)
        {
            SaveSettings(_settings with { WindowLeft = Left, WindowTop = Top, WindowWidth = Width });
        }
        else
        {
            _expandedHeight = Height;
            SaveSettings(_settings with { WindowLeft = Left, WindowTop = Top, WindowWidth = Width, WindowHeight = Height });
        }
    }

    private void SaveSettings(AppSettings updated)
    {
        var clamped = updated.Clamp();
        bool presenceAffecting = clamped.MiniMapShowAllSpawns != _settings.MiniMapShowAllSpawns ||
                                 clamped.PauseWhenCollapsed != _settings.PauseWhenCollapsed;
        bool themeChanged = !string.Equals(clamped.Theme, _lastAppliedTheme, StringComparison.Ordinal) ||
                            !string.Equals(clamped.AccentColor, _lastAppliedAccent, StringComparison.OrdinalIgnoreCase) ||
                            Math.Abs(clamped.BackgroundOpacity - _lastAppliedOpacity) > 1e-4;
        bool langChanged = !string.Equals(clamped.Language, _settings.Language, StringComparison.Ordinal);
        bool bgCacheChanged = clamped.BackgroundCacheEnabled != _settings.BackgroundCacheEnabled;

        _settings = clamped;
        if (_isClosing)
        {
            if (!_smokeTestMode)
                _settingsDirty = true;
            return;
        }

        if (themeChanged)
        {
            _lastAppliedTheme = clamped.Theme;
            _lastAppliedAccent = clamped.AccentColor;
            _lastAppliedOpacity = clamped.BackgroundOpacity;
            ThemeManager.Apply(clamped.Theme, clamped.BackgroundOpacity, clamped.AccentColor);
            RefreshCachedBrushes();
        }

        _hoverService.SetLanguage(clamped.Language);
        _engine.UpdateSettings(_settings);
        _miniMapWindow?.ApplySettingsExternal(_settings);
        _settingsWindow.ApplySettingsExternal(_settings);
        _guideWindow.ApplySettingsExternal(_settings);
        _tray?.UpdateLanguage(_settings.Language);

        if (bgCacheChanged && !_smokeTestMode)
            _syncService.SetBackgroundWarmupEnabled(_settings.BackgroundCacheEnabled);
        if (langChanged)
            ApplyLocalizedText();
        SyncControlsFromSettings();

        if (themeChanged && _latestSnapshot is not null)
            RenderSnapshot(_latestSnapshot);
        if (presenceAffecting)
            UpdateEnginePresence();

        if (!_smokeTestMode)
            ScheduleSettingsSave();
    }

    private void OnChildSettingsChanged(AppSettings updated)
    {
        SaveSettings(_settings with
        {
            Theme = updated.Theme,
            AccentColor = updated.AccentColor,
            Language = updated.Language,
            BackgroundOpacity = updated.BackgroundOpacity,
            ShowDonateButton = updated.ShowDonateButton,
            MiniMapLabelMode = updated.MiniMapLabelMode,
            MiniMapLabelFontSize = updated.MiniMapLabelFontSize,
            PauseWhenCollapsed = updated.PauseWhenCollapsed,
            AdaptiveRefresh = updated.AdaptiveRefresh,
            BackgroundCacheEnabled = updated.BackgroundCacheEnabled,
            SettingsWindowLeft = updated.SettingsWindowLeft,
            SettingsWindowTop = updated.SettingsWindowTop,
        });
    }

    private void ScheduleSettingsSave()
    {
        _settingsDirty = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void FlushPendingSettingsSaveAsync()
    {
        _saveTimer.Stop();
        if (!_settingsDirty || _smokeTestMode) return;
        _settingsDirty = false;
        var toSave = _settings;
        Task.Run(() =>
        {
            try { _settingsStore.Save(toSave); }
            catch { }
        });
    }

    private void UpdateEnginePresence()
    {
        if (_isClosing) return;
        bool mainVisible = IsVisible && WindowState != WindowState.Minimized;
        bool mainExpanded = mainVisible && !_settings.Collapsed;
        bool miniMapVisible = _settings.MiniMapOpen && _miniMapWindow is not null && _miniMapWindow.IsVisible;
        _engine.SetUiPresence(new UiPresenceState(
            mainVisible,
            mainExpanded,
            miniMapVisible,
            _settings.MiniMapShowAllSpawns,
            _settings.PauseWhenCollapsed));
    }

    private void RefreshCachedBrushes()
    {
        _rowBgBrush = UiHelpers.TryBrush("RowBgBrush");
        _trackedBgBrush = UiHelpers.TryBrush("RowTrackedBrush");
        _accentBrush = UiHelpers.TryBrush("AccentBrush");
        _secondaryBrush = UiHelpers.TryBrush("TextSecondaryBrush");
        _mutedBrush = UiHelpers.TryBrush("TextMutedBrush");
        _mobDotBrush = UiHelpers.TryBrush("MobDotBrush");
        _playerDotBrush = UiHelpers.TryBrush("PlayerDotBrush");
        _petDotBrush = UiHelpers.TryBrush("PetDotBrush");
        _goodBrush = UiHelpers.TryBrush("GoodBrush");
        _dangerBrush = UiHelpers.TryBrush("DangerBrush");
        _warnBrush = UiHelpers.TryBrush("WarnBrush");
        _warnSoftBrush = UiHelpers.TryBrush("WarnSoftBrush");
        _accentSoftBrush = UiHelpers.TryBrush("AccentSoftBrush");
        _themeVersion++;
    }

    private void SyncControlsFromSettings()
    {
        _syncingControls = true;
        try
        {
            IconSound.Data = _settings.SoundEnabled ? IconPaths.Bell : IconPaths.BellOff;
            IconPin.Opacity = _settings.Topmost ? 1.0 : 0.45;
            IconMiniMap.Opacity = _settings.MiniMapOpen ? 1.0 : 0.45;
            IconMiniMap.Stroke = _settings.MiniMapOpen ? _accentBrush : _secondaryBrush;
            BtnDonate.Visibility = _settings.ShowDonateButton ? Visibility.Visible : Visibility.Collapsed;

            BtnNameDisplay.IsChecked = _settings.NameMode == "display";
            BtnNameInternal.IsChecked = _settings.NameMode == "internal";
            BtnKindMob.IsChecked = _settings.ShowMob;
            BtnKindPlayer.IsChecked = _settings.ShowPlayer;
            BtnKindPet.IsChecked = _settings.ShowPet;
            BtnOnlyTracked.IsChecked = _settings.OnlyTracked;

            BtnSortDist.IsChecked = _settings.SortBy == "distance";
            BtnSortLevel.IsChecked = _settings.SortBy == "level";
            BtnSortName.IsChecked = _settings.SortBy == "name";
            IconSortDir.Data = _settings.SortAscending ? IconPaths.ArrowUp : IconPaths.ArrowDown;
            BtnPinnedTop.IsChecked = _settings.TrackedOnTop;

            SearchBox.Text = _settings.Contain;
            bool hasSearch = !string.IsNullOrEmpty(_settings.Contain);
            SearchPlaceholder.Visibility = hasSearch ? Visibility.Collapsed : Visibility.Visible;
            BtnClearSearch.Visibility = hasSearch ? Visibility.Visible : Visibility.Collapsed;
            BtnSearchQuickTrack.Visibility = hasSearch ? Visibility.Visible : Visibility.Collapsed;

            ExcludeBox.Text = _settings.Exclude;
            LvMinBox.Text = _settings.LevelMin?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            LvMaxBox.Text = _settings.LevelMax?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            DistMinBox.Text = _settings.DistMin is double dMin ? dMin.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;
            DistMaxBox.Text = _settings.DistMax is double dMax ? dMax.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;

            UpdateAdvFilterDot();
            UpdateQuickTrackSearchButton();
        }
        finally
        {
            _syncingControls = false;
        }
    }

    private void UpdateAdvFilterDot()
    {
        bool active = !string.IsNullOrWhiteSpace(_settings.Exclude) ||
                      _settings.LevelMin is not null ||
                      _settings.LevelMax is not null ||
                      _settings.DistMin is not null ||
                      _settings.DistMax is not null;
        AdvFilterDot.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyLocalizedText()
    {
        string lang = _settings.Language;
        _tray?.UpdateLanguage(lang);

        BtnClearTracked.Content = Strings.Get("ClearTracked", lang);
        DonatePopupText.Text = Strings.Get("DonateComingSoon", lang);
        UpdateGuideButtonsText();
        SearchPlaceholder.Text = Strings.Get("SearchPlaceholder", lang);
        BtnNameDisplay.Content = Strings.Get("DisplayName", lang);
        BtnNameInternal.Content = Strings.Get("InternalName", lang);
        BtnKindMob.Content = Strings.Get("KindMob", lang);
        BtnKindPlayer.Content = Strings.Get("KindPlayer", lang);
        BtnKindPet.Content = Strings.Get("KindPet", lang);
        BtnOnlyTracked.Content = Strings.Get("OnlyTracked", lang);
        BtnSortDist.Content = Strings.Get("SortDist", lang);
        BtnSortLevel.Content = Strings.Get("SortLevel", lang);
        BtnSortName.Content = Strings.Get("SortName", lang);
        BtnPinnedTop.Content = Strings.Get("PinnedTop", lang);

        LblExclude.Text = Strings.Get("ExcludeLabel", lang);
        BtnResetFilters.Content = Strings.Get("ResetFilters", lang);
        LblLevelRange.Text = Strings.Get("LevelRange", lang);
        LblDistRange.Text = Strings.Get("DistRange", lang);

        ColLevel.Header = Strings.Get("ColLevel", lang);
        ColDirection.Header = Strings.Get("ColDir", lang);
        ColDistance.Header = Strings.Get("ColDist", lang);
        ColName.Header = Strings.Get("ColName", lang);
        ColCoords.Header = Strings.Get("ColCoords", lang);

        EmptyListText.Text = Strings.Get("EmptyList", lang);
        CopiedToastText.Text = Strings.Get("Copied", lang);
        DegradedText.Text = Strings.Get("DegradedNotice", lang);

        // Tooltips (fully localized)
        BtnMiniMap.ToolTip = Strings.Get("TipMiniMap", lang);
        BtnSound.ToolTip = Strings.Get("TipSound", lang);
        BtnPin.ToolTip = Strings.Get("TipPin", lang);
        BtnSettings.ToolTip = Strings.Get("TipSettings", lang);
        BtnDonate.ToolTip = Strings.Get("TipDonate", lang);
        BtnCollapse.ToolTip = Strings.Get("TipCollapse", lang);
        BtnClose.ToolTip = Strings.Get("TipClose", lang);
        BtnGuideEpic.ToolTip = Strings.Get("TipGuideEpic", lang);
        BtnGuideRace.ToolTip = Strings.Get("TipGuideRace", lang);
        BtnGuideBis.ToolTip = Strings.Get("TipGuideBis", lang);
        BtnCopyLoc.ToolTip = Strings.Get("TipCopyLoc", lang);
        BtnAdvFilter.ToolTip = Strings.Get("TipAdvFilter", lang);
        BtnSortDir.ToolTip = Strings.Get("TipSortDir", lang);
        BtnPinnedTop.ToolTip = Strings.Get("TipPinnedTop", lang);
        BtnRelocate.ToolTip = Strings.Get("TipRelocate", lang);
        ResizeThumb.ToolTip = Strings.Get("TipResize", lang);
        BtnClearSearch.ToolTip = Strings.Get("TipClearSearch", lang);
        BtnTrackAdd.Content = Strings.Get("TrackAddBtn", lang);
        BtnTrackAdd.ToolTip = Strings.Get("TipTrackAddBtn", lang);
        TrackAddPlaceholder.Text = Strings.Get("TrackAddPlaceholder", lang);
        BtnTrackAddConfirm.Content = Strings.Get("TrackAddConfirm", lang);
        BtnSearchQuickTrack.ToolTip = Strings.Get("TipSearchQuickTrack", lang);
        UpdateTrackMatchModeUi();
        UpdateQuickTrackSearchButton();

        if (_latestSnapshot is null)
        {
            StatusCardTitle.Text = Strings.Get("WaitingForGameTitle", lang);
            StatusCardBody.Text = Strings.Get("WaitingForGameBody", lang);
            FooterCountText.Text = string.Format(Strings.Get("FooterCountFmt", lang), 0, 0);
        }
    }

    private void ApplyCollapsedState(bool collapsed, bool saveGeometry = true)
    {
        _syncingControls = true;
        try
        {
            if (collapsed)
            {
                if (IsLoaded && Height > 100) _expandedHeight = Height;
                BodyGrid.Visibility = Visibility.Collapsed;
                FooterBar.Visibility = Visibility.Collapsed;
                MiniSummaryText.Visibility = Visibility.Visible;
                MinHeight = 44;
                Height = 44;
                IconCollapse.Data = IconPaths.ChevronDown;
            }
            else
            {
                BodyGrid.Visibility = Visibility.Visible;
                FooterBar.Visibility = Visibility.Visible;
                MiniSummaryText.Visibility = Visibility.Collapsed;
                MinHeight = 320;
                Height = Math.Max(320, _expandedHeight);
                IconCollapse.Data = IconPaths.ChevronUp;
            }
        }
        finally
        {
            _syncingControls = false;
        }

        if (saveGeometry)
            SaveSettings(_settings with { Collapsed = collapsed });

        UpdateEnginePresence();
        if (collapsed)
        {
            UpdateCollapsedSummaryText(_latestSnapshot);
        }
        else if (_latestSnapshot is not null && !_latestSnapshot.IsPartialSnapshot)
        {
            RenderSnapshot(_latestSnapshot);
        }
    }

    private void UpdateCollapsedSummaryText(TrackerUiSnapshot? snap)
    {
        string lang = _settings.Language;
        if (snap is null || snap.State != TrackerConnectionState.Connected)
        {
            UiHelpers.SetTextIfChanged(MiniSummaryText, StatusCardTitle.Text);
            return;
        }

        string zoneName = snap.EffectiveZoneName;

        if (snap.Hits.Count > 0)
        {
            var top = snap.Hits[0];
            UiHelpers.SetTextIfChanged(MiniSummaryText, $"{zoneName} · {top.Direction.ArrowGlyph} {top.Distance:F0} {top.Label(_settings.NameMode)}");
        }
        else if (snap.MissingTrackedEntries.Count > 0)
        {
            string waitingText = string.Format(Strings.Get("WaitingCollapsedFmt", lang), snap.MissingTrackedEntries.Count);
            string summary = string.IsNullOrEmpty(zoneName) ? waitingText : $"{zoneName} · {waitingText}";
            UiHelpers.SetTextIfChanged(MiniSummaryText, summary);
        }
        else if (_settings.PauseWhenCollapsed)
        {
            string pausedText = string.IsNullOrEmpty(zoneName)
                ? Strings.Get("CollapsedPaused", lang)
                : $"{zoneName} · {Strings.Get("PausedBadge", lang)}";
            UiHelpers.SetTextIfChanged(MiniSummaryText, pausedText);
        }
        else
        {
            UiHelpers.SetTextIfChanged(MiniSummaryText, $"{zoneName} · {snap.LocText} · {snap.TotalLivingCount}");
        }
    }

    private void OnSnapshotUpdated(TrackerUiSnapshot snap)
    {
        if (_isClosing) return;
        Volatile.Write(ref _pendingSnapshot, snap);
        if (Interlocked.Exchange(ref _renderScheduled, 1) == 0)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, ProcessPendingSnapshot);
    }

    private void ProcessPendingSnapshot()
    {
        Interlocked.Exchange(ref _renderScheduled, 0);
        var snap = Interlocked.Exchange(ref _pendingSnapshot, null);
        if (snap is null || _isClosing) return;
        RenderSnapshot(snap);
    }

    private void RenderSnapshot(TrackerUiSnapshot snap)
    {
        if (_isClosing) return;
        _latestSnapshot = snap;
        string lang = _settings.Language;

        bool miniMapActive = _settings.MiniMapOpen && _miniMapWindow is not null && _miniMapWindow.IsVisible;
        if (!IsVisible || WindowState == WindowState.Minimized)
        {
            if (miniMapActive) _miniMapWindow!.Update(snap);
            return;
        }

        var dotBrush = snap.State switch
        {
            TrackerConnectionState.Connected => _goodBrush,
            TrackerConnectionState.AccessDenied or TrackerConnectionState.LocateFailed => _dangerBrush,
            _ => _warnBrush,
        };
        if (!ReferenceEquals(StatusDot.Fill, dotBrush))
            StatusDot.Fill = dotBrush;

        RenderMultiClientSelector(snap);

        if (_settings.Collapsed)
        {
            if (snap.State != TrackerConnectionState.Connected)
            {
                var (title, _) = Strings.StatusText(snap.State, lang);
                UiHelpers.SetTextIfChanged(MiniSummaryText, title);
            }
            else
            {
                UpdateCollapsedSummaryText(snap);
            }

            if (miniMapActive) _miniMapWindow!.Update(snap);
            return;
        }

        if (snap.State != TrackerConnectionState.Connected)
            RenderNonConnectedState(snap, lang);
        else
            RenderConnectedState(snap, lang);

        _settingsWindow.UpdateSnapshot(snap);
        _guideWindow.UpdateSnapshot(snap);

        if (miniMapActive) _miniMapWindow!.Update(snap);
    }

    private void UpdateGuideButtonsText()
    {
        string lang = _settings.Language;
        var entries = _latestSnapshot?.ActiveTrackEntries ?? _engine.GetCurrentTrackEntries();
        int epicCount = CountAnnotatedEntries(entries, TrackAnnotationKind.Epic);
        int raceCount = CountAnnotatedEntries(entries, TrackAnnotationKind.Race);
        int bisCount = CountAnnotatedEntries(entries, TrackAnnotationKind.BiS);

        string epicBase = Strings.Get("BtnEpic", lang);
        string raceBase = Strings.Get("BtnRace", lang);
        string bisBase = Strings.Get("BtnBis", lang);
        UiHelpers.SetTextIfChanged(LblBtnEpic, epicCount > 0 ? $"{epicBase} ({epicCount})" : epicBase);
        UiHelpers.SetTextIfChanged(LblBtnRace, raceCount > 0 ? $"{raceBase} ({raceCount})" : raceBase);
        UiHelpers.SetTextIfChanged(LblBtnBis, bisCount > 0 ? $"{bisBase} ({bisCount})" : bisBase);
    }

    private static int CountAnnotatedEntries(IReadOnlyList<TrackEntry> entries, TrackAnnotationKind kind)
    {
        int n = 0;
        foreach (var e in entries)
        {
            if (e.Annotations is { Count: > 0 } anns && anns.Any(a => a.Kind == kind))
                n++;
        }
        return n;
    }

    private void RenderMultiClientSelector(TrackerUiSnapshot snap)
    {
        if (snap.Clients.Count > 1)
        {
            UiHelpers.SetVisibilityIfChanged(ClientCombo, Visibility.Visible);
            int[] pids = snap.Clients.Select(c => c.Pid).ToArray();
            bool listChanged = !pids.SequenceEqual(_lastClientPids);
            int? selectedPid = (ClientCombo.SelectedItem as GameProcessInfo)?.Pid;
            if (listChanged || selectedPid != snap.SelectedPid)
            {
                _syncingControls = true;
                try
                {
                    if (listChanged)
                    {
                        ClientCombo.ItemsSource = snap.Clients;
                        _lastClientPids = pids;
                    }
                    ClientCombo.SelectedItem = snap.Clients.FirstOrDefault(c => c.Pid == snap.SelectedPid);
                }
                finally
                {
                    _syncingControls = false;
                }
            }
        }
        else
        {
            _lastClientPids = [];
            UiHelpers.SetVisibilityIfChanged(ClientCombo, Visibility.Collapsed);
        }
    }

    private void RenderNonConnectedState(TrackerUiSnapshot snap, string lang)
    {
        UiHelpers.SetVisibilityIfChanged(StatusCard, Visibility.Visible);
        UiHelpers.SetVisibilityIfChanged(TelemetryCard, Visibility.Collapsed);

        var (title, body) = Strings.StatusText(snap.State, lang);
        UiHelpers.SetTextIfChanged(StatusCardTitle, title);
        UiHelpers.SetTextIfChanged(StatusCardBody, body);
        UiHelpers.SetVisibilityIfChanged(BuildBadge, string.IsNullOrEmpty(snap.BuildId) ? Visibility.Collapsed : Visibility.Visible);
        UiHelpers.SetTextIfChanged(BuildBadgeText, snap.BuildId);

        if (snap.State == TrackerConnectionState.AccessDenied)
        {
            UiHelpers.SetVisibilityIfChanged(StatusActionsPanel, Visibility.Visible);
            BtnStatusAction.Content = Strings.Get("RelaunchAdmin", lang);
            StatusCardIcon.Data = IconPaths.Shield;
        }
        else if (snap.State == TrackerConnectionState.LocateFailed)
        {
            UiHelpers.SetVisibilityIfChanged(StatusActionsPanel, Visibility.Visible);
            BtnStatusAction.Content = Strings.Get("RetryLocate", lang);
            StatusCardIcon.Data = IconPaths.Refresh;
        }
        else
        {
            UiHelpers.SetVisibilityIfChanged(StatusActionsPanel, Visibility.Collapsed);
            StatusCardIcon.Data = IconPaths.Radar;
        }

        if (_hitItems.Count > 0) _hitItems.Clear();
        string waitingPrefix = Strings.Get("WaitingSpawn", lang);
        string tipUntrack = Strings.Get("TipUntrack", lang);
        CollectionReconciler.Sync(
            _missingItems,
            snap.MissingTrackedEntries,
            vm => vm.EntryKey,
            entry => entry.NormalizedKey,
            key => new MissingTrackedVm(key),
            (vm, entry) => vm.UpdateFrom(
                $"{waitingPrefix} {entry.DisplayTag}",
                tipUntrack,
                entry.FormatNoteSummary(1),
                entry.PrimaryWikiTitle ?? entry.Label));
        UpdateGuideButtonsText();

        bool hasPending = _missingItems.Count > 0;
        UiHelpers.SetVisibilityIfChanged(TrackedCard, hasPending ? Visibility.Visible : Visibility.Collapsed);
        UiHelpers.SetTextIfChanged(TrackedHeaderText, $"{Strings.Get("TrackedHeader", lang)} (0/{_missingItems.Count})");

        if (_spawnItems.Count > 0) _spawnItems.Clear();
        UiHelpers.SetVisibilityIfChanged(EmptyListPanel, Visibility.Collapsed);
        UiHelpers.SetTextIfChanged(FooterCountText, string.Format(Strings.Get("FooterCountFmt", lang), 0, 0));
        UiHelpers.SetTextIfChanged(MiniSummaryText, StatusCardTitle.Text);
    }

    private void RenderConnectedState(TrackerUiSnapshot snap, string lang)
    {
        UiHelpers.SetVisibilityIfChanged(StatusCard, Visibility.Collapsed);
        UiHelpers.SetVisibilityIfChanged(TelemetryCard, Visibility.Visible);

        if (!_smokeTestMode && !string.IsNullOrEmpty(snap.CanonicalZoneKey) &&
            !string.Equals(snap.CanonicalZoneKey, _lastPrioritizedZoneKey, StringComparison.OrdinalIgnoreCase))
        {
            _lastPrioritizedZoneKey = snap.CanonicalZoneKey;
            _syncService.PrioritizeZone(ZoneAliasRegistry.Resolve(
                snap.ZoneFile, snap.MapZoneFile, snap.ZoneName, snap.HeldName, snap.InstanceId));
        }

        bool isInstance = snap.InstanceId != 0;
        if (snap.IsRaidInstance)
        {
            UiHelpers.SetTextIfChanged(InstanceBadgeText, Strings.Get("RaidZone", lang));
            InstanceBadge.Background = _warnSoftBrush;
            InstanceBadgeText.Foreground = _warnBrush;
        }
        else if (isInstance)
        {
            UiHelpers.SetTextIfChanged(InstanceBadgeText, Strings.Get("InstanceZone", lang));
            InstanceBadge.Background = _accentSoftBrush;
            InstanceBadgeText.Foreground = _accentBrush;
        }
        else
        {
            UiHelpers.SetTextIfChanged(InstanceBadgeText, Strings.Get("PublicZone", lang));
            InstanceBadge.Background = _accentSoftBrush;
            InstanceBadgeText.Foreground = _accentBrush;
        }
        UiHelpers.SetTextIfChanged(ZoneNameText, snap.EffectiveZoneName);
        string charInfo = snap.Level > 0
            ? (string.IsNullOrEmpty(snap.CharacterName) ? $"Lv{snap.Level}" : $"{snap.CharacterName}  Lv{snap.Level}")
            : (string.IsNullOrEmpty(snap.CharacterName) ? "—" : snap.CharacterName);
        UiHelpers.SetTextIfChanged(CharInfoText, charInfo);
        UiHelpers.SetTextIfChanged(LocText, snap.LocText);
        UiHelpers.SetVisibilityIfChanged(DegradedText, Visibility.Collapsed);

        UpdateVitalBar(HpPctText, HpBarFill, snap.HpRatio, snap.Hp, snap.HpMax);
        UpdateVitalBar(MpPctText, MpBarFill, snap.ManaRatio, snap.Mana, snap.ManaMax);

        string tipCopyHit = Strings.Get("TipCopyHitLoc", lang);
        string tipUntrack = Strings.Get("TipUntrack", lang);
        var noteBySpawnId = new Dictionary<uint, (string Note, string? WikiTitle, IReadOnlyList<TrackAnnotation>? Anns)>();
        CollectionReconciler.Sync(
            _hitItems,
            snap.Hits,
            vm => vm.SpawnId,
            h => h.SpawnId,
            id => new TrackedHitVm(id),
            (vm, hit) =>
            {
                string ruleTag = hit.MatchedMode == TrackMatchMode.Contains ? $"~{hit.MatchedLabel}" : hit.MatchedLabel;
                var dummyEntry = new TrackEntry(hit.MatchedLabel, hit.MatchedMode, hit.Annotations);
                string note = dummyEntry.FormatNoteSummary(2);
                string? wikiTitle = dummyEntry.PrimaryWikiTitle ?? hit.DisplayName;
                if (note.Length > 0 || hit.Annotations is { Count: > 0 })
                    noteBySpawnId[hit.SpawnId] = (note, wikiTitle, hit.Annotations);
                vm.UpdateFromHit(hit, _settings.NameMode, lang, tipCopyHit, $"{tipUntrack} ({ruleTag})", note, wikiTitle);
            });

        string waitingPrefix = Strings.Get("WaitingSpawn", lang);
        CollectionReconciler.Sync(
            _missingItems,
            snap.MissingTrackedEntries,
            vm => vm.EntryKey,
            entry => entry.NormalizedKey,
            key => new MissingTrackedVm(key),
            (vm, entry) => vm.UpdateFrom(
                $"{waitingPrefix} {entry.DisplayTag}",
                tipUntrack,
                entry.FormatNoteSummary(1),
                entry.PrimaryWikiTitle ?? entry.Label));

        UpdateGuideButtonsText();
        bool hasTracked = _hitItems.Count > 0 || _missingItems.Count > 0;
        UiHelpers.SetVisibilityIfChanged(TrackedCard, hasTracked ? Visibility.Visible : Visibility.Collapsed);
        UiHelpers.SetTextIfChanged(TrackedHeaderText, $"{Strings.Get("TrackedHeader", lang)} ({_hitItems.Count}/{_hitItems.Count + _missingItems.Count})");

        if (!snap.IsPartialSnapshot)
        {
            var transparentBrush = Brushes.Transparent;
            CollectionReconciler.Sync(
                _spawnItems,
                snap.Rows,
                vm => vm.SpawnId,
                r => r.SpawnId,
                id => new SpawnItemVm(id),
                (vm, row) =>
                {
                    bool followed = snap.TrackedSpawnIds.Contains(row.SpawnId);
                    var dot = row.Kind switch
                    {
                        SpawnKind.Mob => _mobDotBrush,
                        SpawnKind.Player => _playerDotBrush,
                        _ => _petDotBrush,
                    };
                    string rowNote = string.Empty;
                    string? rowWiki = null;
                    IReadOnlyList<TrackAnnotation>? rowAnns = null;
                    if (followed && noteBySpawnId.TryGetValue(row.SpawnId, out var info))
                    {
                        rowNote = info.Note;
                        rowWiki = info.WikiTitle;
                        rowAnns = info.Anns;
                    }
                    vm.UpdateFromRow(
                        row,
                        followed,
                        _settings.NameMode,
                        lang,
                        _themeVersion,
                        followed ? _trackedBgBrush : _rowBgBrush,
                        followed ? _accentBrush : transparentBrush,
                        followed ? _accentBrush : _mutedBrush,
                        dot,
                        rowNote,
                        rowWiki,
                        rowAnns,
                        _accentBrush);
                });

            UiHelpers.SetVisibilityIfChanged(EmptyListPanel, _spawnItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed);
            UpdateQuickTrackSearchButton();
            UiHelpers.SetTextIfChanged(FooterCountText, string.Format(Strings.Get("FooterCountFmt", lang), snap.Rows.Count, snap.TotalLivingCount));
        }
    }

    private static void UpdateVitalBar(TextBlock text, Border fill, double? ratio, int cur, int max)
    {
        if (ratio is null || max <= 0)
        {
            UiHelpers.SetTextIfChanged(text, "—");
            if (text.ToolTip is not null) text.ToolTip = null;
            if (fill.Width != 0) fill.Width = 0;
            return;
        }
        double clamped = Math.Clamp(ratio.Value, 0.0, 1.0);
        UiHelpers.SetTextIfChanged(text, $"{Math.Round(clamped * 100):0}%");
        string tip = $"{cur} / {max}";
        if (!Equals(text.ToolTip, tip))
            text.ToolTip = tip;
        double parentWidth = fill.Parent is Border b && b.ActualWidth > 0 ? b.ActualWidth : 90;
        double targetWidth = Math.Round(parentWidth * clamped, 1);
        if (double.IsNaN(fill.Width) || Math.Abs(fill.Width - targetWidth) >= 0.5)
            fill.Width = targetWidth;
    }

    private void ShowCopiedToast()
    {
        CopiedToast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    // ---- Event Handlers ----

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep &&
            (UiHelpers.HasAncestor<ButtonBase>(dep) || UiHelpers.HasAncestor<ComboBox>(dep)))
            return;

        if (e.ClickCount == 2)
        {
            ApplyCollapsedState(!_settings.Collapsed);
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
        if (_settings.Collapsed) return;
        Width = Math.Clamp(Width + e.HorizontalChange, MinWidth, 1400);
        Height = Math.Clamp(Height + e.VerticalChange, MinHeight, 1400);
    }

    private void ToggleTheme()
    {
        string next = _settings.Theme == "Dark" ? "Light" : "Dark";
        SaveSettings(_settings with { Theme = next });
    }

    private void ToggleMiniMap()
    {
        if (_miniMapWindow is null) return;
        bool open = !_settings.MiniMapOpen;
        SaveSettings(_settings with { MiniMapOpen = open });
        if (open)
        {
            _miniMapWindow.Show();
            UpdateEnginePresence();
            if (_latestSnapshot is not null) _miniMapWindow.Update(_latestSnapshot);
        }
        else
        {
            _miniMapWindow.Hide();
            UpdateEnginePresence();
        }
    }

    private void BtnMiniMap_Click(object sender, RoutedEventArgs e) => ToggleMiniMap();

    private void BtnSound_Click(object sender, RoutedEventArgs e)
    {
        SaveSettings(_settings with { SoundEnabled = !_settings.SoundEnabled });
    }

    private void BtnSettings_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsWindow.IsVisible)
        {
            _settingsWindow.Hide();
        }
        else
        {
            _settingsWindow.UpdateSnapshot(_latestSnapshot);
            _settingsWindow.Show();
        }
    }

    private void BtnDonate_Click(object sender, RoutedEventArgs e)
    {
        bool open = !DonatePopup.IsOpen;
        DonatePopup.IsOpen = open;
        _donateTimer.Stop();
        if (open)
            _donateTimer.Start();
    }

    private void BtnGuideEpic_Click(object sender, RoutedEventArgs e)
    {
        _guideWindow.UpdateSnapshot(_latestSnapshot);
        _guideWindow.OpenTab(GuideTabKind.Epic);
    }

    private void BtnGuideRace_Click(object sender, RoutedEventArgs e)
    {
        _guideWindow.UpdateSnapshot(_latestSnapshot);
        _guideWindow.OpenTab(GuideTabKind.Race);
    }

    private void BtnGuideBis_Click(object sender, RoutedEventArgs e)
    {
        _guideWindow.UpdateSnapshot(_latestSnapshot);
        _guideWindow.OpenTab(GuideTabKind.BiS);
    }

    private void BtnOpenWiki_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: string title } && !string.IsNullOrWhiteSpace(title))
            WikiLauncher.OpenTitle(title);
    }

    private void SpawnRowName_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SpawnItemVm vm } el && vm.Row is not null)
        {
            if (vm.Row.Kind == SpawnKind.Mob)
                _hoverService.ScheduleNpcHover(el, vm.Row.DisplayName, vm.WikiTitle, vm.ActiveAnnotations, _latestSnapshot?.EffectiveZoneName);
        }
    }

    private void TrackedHitName_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TrackedHitVm vm } el)
            _hoverService.ScheduleNpcHover(el, vm.RawName, vm.WikiTitle, vm.ActiveAnnotations, _latestSnapshot?.EffectiveZoneName);
    }

    private void MissingTracked_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MissingTrackedVm vm } el && !string.IsNullOrWhiteSpace(vm.WikiTitle))
            _hoverService.ScheduleNpcHover(el, vm.WikiTitle, vm.WikiTitle, null, _latestSnapshot?.EffectiveZoneName);
    }

    private void EntityName_MouseLeave(object sender, MouseEventArgs e) => _hoverService.CancelOrScheduleClose();

    private void MenuRowOpenWiki_Click(object sender, RoutedEventArgs e)
    {
        if (SpawnList.SelectedItem is SpawnItemVm vm)
            WikiLauncher.OpenTitle(vm.WikiTitle);
    }

    private void MenuRowToggleTrack_Click(object sender, RoutedEventArgs e)
    {
        if (SpawnList.SelectedItem is SpawnItemVm vm && vm.Row is not null)
            _engine.ToggleTrackRow(vm.Row);
    }

    private void MenuRowCopyLoc_Click(object sender, RoutedEventArgs e)
    {
        if (SpawnList.SelectedItem is SpawnItemVm vm && vm.Row is not null &&
            ClipboardHelper.TrySetText($"{vm.Row.Y:F2}, {vm.Row.X:F2}, {vm.Row.Z:F2}"))
        {
            ShowCopiedToast();
        }
    }

    private void MenuRowCopyName_Click(object sender, RoutedEventArgs e)
    {
        if (SpawnList.SelectedItem is SpawnItemVm vm && vm.Row is not null &&
            ClipboardHelper.TrySetText(vm.Row.Label(_settings.NameMode)))
        {
            ShowCopiedToast();
        }
    }

    private void BtnPin_Click(object sender, RoutedEventArgs e)
    {
        bool next = !_settings.Topmost;
        Topmost = next;
        SaveSettings(_settings with { Topmost = next });
    }

    private void BtnCollapse_Click(object sender, RoutedEventArgs e) =>
        ApplyCollapsedState(!_settings.Collapsed);

    private void BtnClose_Click(object sender, RoutedEventArgs e) => ExitApplication();

    private void BtnStatusAction_Click(object sender, RoutedEventArgs e)
    {
        if (_latestSnapshot?.State == TrackerConnectionState.AccessDenied)
        {
            if (ElevationHelper.TryRelaunchAsAdmin())
                ExitApplication();
        }
        else
        {
            _engine.RequestRelocate();
        }
    }

    private void BtnRelocate_Click(object sender, RoutedEventArgs e) => _engine.RequestRelocate();

    private void ClientCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingControls) return;
        if (ClientCombo.SelectedItem is GameProcessInfo info)
            _engine.SelectPid(info.Pid);
    }

    private void BtnCopyLoc_Click(object sender, RoutedEventArgs e)
    {
        if (_latestSnapshot is { State: TrackerConnectionState.Connected } s &&
            ClipboardHelper.TrySetText(s.LocText))
        {
            ShowCopiedToast();
        }
    }

    private void BtnCopyHitLoc_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string loc } && ClipboardHelper.TrySetText(loc))
            ShowCopiedToast();
    }

    private void BtnUntrackHit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string entryKey }) return;
        _engine.UntrackEntry(entryKey);

        for (int i = _hitItems.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_hitItems[i].UntrackKey, entryKey, StringComparison.Ordinal))
                _hitItems.RemoveAt(i);
        }
        for (int i = _missingItems.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_missingItems[i].EntryKey, entryKey, StringComparison.Ordinal))
                _missingItems.RemoveAt(i);
        }

        if (_hitItems.Count == 0 && _missingItems.Count == 0)
            TrackedCard.Visibility = Visibility.Collapsed;
    }

    private void OnZonePresetsChanged(IReadOnlyDictionary<string, IReadOnlyList<TrackRuleSetting>> presets)
    {
        if (_isClosing) return;
        if (Dispatcher.CheckAccess())
            ApplyZonePresets(presets);
        else
            Dispatcher.BeginInvoke(() => ApplyZonePresets(presets));
    }

    private void ApplyZonePresets(IReadOnlyDictionary<string, IReadOnlyList<TrackRuleSetting>> presets)
    {
        if (_isClosing) return;
        _settings = _settings with { ZoneTrackPresets = presets };
        if (!_smokeTestMode)
            ScheduleSettingsSave();
    }

    private void BtnTrackAdd_Click(object sender, RoutedEventArgs e)
    {
        TrackAddDrawer.Visibility = BtnTrackAdd.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TrackAddBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        TrackAddPlaceholder.Visibility = string.IsNullOrEmpty(TrackAddBox.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TrackAddBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitTrackAddInput();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            BtnTrackAdd.IsChecked = false;
            TrackAddDrawer.Visibility = Visibility.Collapsed;
            ReturnFocusIfNeeded();
            e.Handled = true;
        }
    }

    private void BtnTrackMatchMode_Click(object sender, RoutedEventArgs e)
    {
        _trackContainsMode = BtnTrackMatchMode.IsChecked == true;
        UpdateTrackMatchModeUi();
    }

    private void BtnTrackAddConfirm_Click(object sender, RoutedEventArgs e)
    {
        CommitTrackAddInput();
    }

    private void CommitTrackAddInput()
    {
        string text = TrackAddBox.Text ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(text))
        {
            var mode = _trackContainsMode ? TrackMatchMode.Contains : TrackMatchMode.Exact;
            _engine.AddTrackedNames(text, mode);
            TrackAddBox.Text = string.Empty;
        }
        ReturnFocusIfNeeded();
    }

    private void BtnQuickTrackSearch_Click(object sender, RoutedEventArgs e)
    {
        string text = SearchBox.Text ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(text))
        {
            var mode = _trackContainsMode ? TrackMatchMode.Contains : TrackMatchMode.Exact;
            _engine.AddTrackedNames(text, mode);
            SearchBox.Text = string.Empty;
            _filterTimer.Stop();
            ApplyFilterInputsNow();
        }
        ReturnFocusIfNeeded();
    }

    private void UpdateTrackMatchModeUi()
    {
        string lang = _settings.Language;
        BtnTrackMatchMode.Content = Strings.Get(_trackContainsMode ? "TrackMatchContains" : "TrackMatchExact", lang);
        BtnTrackMatchMode.ToolTip = Strings.Get(_trackContainsMode ? "TipTrackMatchContains" : "TipTrackMatchExact", lang);
    }

    private void UpdateQuickTrackSearchButton()
    {
        string query = (SearchBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(query))
        {
            UiHelpers.SetVisibilityIfChanged(BtnQuickTrackSearch, Visibility.Collapsed);
            return;
        }
        string fmt = Strings.Get("QuickTrackFmt", _settings.Language);
        BtnQuickTrackSearch.Content = string.Format(fmt, query);
        UiHelpers.SetVisibilityIfChanged(BtnQuickTrackSearch, Visibility.Visible);
    }

    private void BtnClearTracked_Click(object sender, RoutedEventArgs e)
    {
        _engine.ClearTracked();
        _hitItems.Clear();
        _missingItems.Clear();
        TrackedCard.Visibility = Visibility.Collapsed;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _syncingControls) return;
        string text = SearchBox.Text ?? string.Empty;
        bool hasText = !string.IsNullOrEmpty(text);
        SearchPlaceholder.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
        BtnClearSearch.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
        BtnSearchQuickTrack.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
        UpdateQuickTrackSearchButton();
        ScheduleFilterApply();
    }

    private void BtnClearSearch_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        _filterTimer.Stop();
        ApplyFilterInputsNow();
        ReturnFocusIfNeeded();
    }

    private void ExcludeBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _syncingControls) return;
        ScheduleFilterApply();
    }

    private void RangeBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _syncingControls) return;
        ScheduleFilterApply();
    }

    private void ScheduleFilterApply()
    {
        _filterTimer.Stop();
        _filterTimer.Start();
    }

    private void ApplyFilterInputsNow()
    {
        int? lvMin = int.TryParse(LvMinBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int l1) ? l1 : null;
        int? lvMax = int.TryParse(LvMaxBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int l2) ? l2 : null;
        double? dMin = double.TryParse(DistMinBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d1) && double.IsFinite(d1)
            ? Math.Max(0, d1)
            : null;
        double? dMax = double.TryParse(DistMaxBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d2) && double.IsFinite(d2)
            ? Math.Max(0, d2)
            : null;
        SaveSettings(_settings with
        {
            Contain = SearchBox.Text ?? string.Empty,
            Exclude = ExcludeBox.Text ?? string.Empty,
            LevelMin = lvMin,
            LevelMax = lvMax,
            DistMin = dMin,
            DistMax = dMax,
        });
        UpdateAdvFilterDot();
    }

    private void BtnResetFilters_Click(object sender, RoutedEventArgs e)
    {
        _filterTimer.Stop();
        SaveSettings(_settings with
        {
            Contain = string.Empty,
            Exclude = string.Empty,
            LevelMin = null,
            LevelMax = null,
            DistMin = null,
            DistMax = null,
            OnlyTracked = false,
            ShowMob = true,
            ShowPlayer = true,
            ShowPet = false,
        });
        SyncControlsFromSettings();
    }

    private void InputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            if (_filterTimer.IsEnabled)
            {
                _filterTimer.Stop();
                ApplyFilterInputsNow();
            }
            ReturnFocusIfNeeded();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            ReturnFocusIfNeeded();
            e.Handled = true;
        }
    }

    private void ReturnFocusIfNeeded()
    {
        IntPtr gameHwnd = _latestSnapshot?.GameWindowHandle ?? IntPtr.Zero;
        OverlayFocusBehavior.ReturnFocusToGame(gameHwnd);
    }

    private void BtnNameMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string mode })
        {
            SaveSettings(_settings with { NameMode = mode });
            SyncControlsFromSettings();
        }
    }

    private void BtnAdvFilter_Click(object sender, RoutedEventArgs e)
    {
        AdvFilterDrawer.Visibility = BtnAdvFilter.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BtnKind_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string kind }) return;
        var updated = kind switch
        {
            "mob" => _settings with { ShowMob = !_settings.ShowMob },
            "player" => _settings with { ShowPlayer = !_settings.ShowPlayer },
            "pet" => _settings with { ShowPet = !_settings.ShowPet },
            _ => _settings,
        };
        SaveSettings(updated);
        SyncControlsFromSettings();
    }

    private void BtnOnlyTracked_Click(object sender, RoutedEventArgs e)
    {
        SaveSettings(_settings with { OnlyTracked = !_settings.OnlyTracked });
        SyncControlsFromSettings();
    }

    private void BtnSort_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string sort })
        {
            SaveSettings(_settings with { SortBy = sort });
            SyncControlsFromSettings();
        }
    }

    private void GridViewColumnHeader_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader { Column: { } col }) return;
        if (!_keysByColumn.TryGetValue(col, out string? key)) return;

        string? sort = key switch
        {
            "Level" => "level",
            "Distance" => "distance",
            "Name" => "name",
            _ => null,
        };
        if (sort is null) return;

        bool asc = _settings.SortBy == sort ? !_settings.SortAscending : _settings.SortAscending;
        SaveSettings(_settings with { SortBy = sort, SortAscending = asc });
        SyncControlsFromSettings();
    }

    private void BtnSortDir_Click(object sender, RoutedEventArgs e)
    {
        SaveSettings(_settings with { SortAscending = !_settings.SortAscending });
        SyncControlsFromSettings();
    }

    private void BtnPinnedTop_Click(object sender, RoutedEventArgs e)
    {
        SaveSettings(_settings with { TrackedOnTop = !_settings.TrackedOnTop });
        SyncControlsFromSettings();
    }

    private void SpawnListItem_ToolTipOpening(object sender, ToolTipEventArgs e)
    {
        if (sender is ListViewItem { Content: SpawnItemVm vm } item && vm.Row is not null)
        {
            item.ToolTip = Strings.RowTooltip(vm.Row, _settings.Language);
        }
        else
        {
            e.Handled = true;
        }
    }

    private void SpawnList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject dep) return;
        if (UiHelpers.HasAncestor<ButtonBase>(dep) ||
            UiHelpers.HasAncestor<GridViewColumnHeader>(dep) ||
            UiHelpers.HasAncestor<Thumb>(dep) ||
            UiHelpers.HasAncestor<ScrollBar>(dep))
            return;

        var item = ItemsControl.ContainerFromElement(SpawnList, dep) as ListViewItem;
        if (item?.Content is SpawnItemVm vm)
        {
            _engine.ToggleTrackRow(vm.Row);
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        _isClosing = true;
        _mainWindowActive = false;
        _miniMapActive = false;
        _toastTimer.Stop();
        _donateTimer.Stop();
        if (_filterTimer.IsEnabled)
        {
            _filterTimer.Stop();
            ApplyFilterInputsNow();
        }
        _saveTimer.Stop();

        var latestPresets = _engine.CurrentSettings.ZoneTrackPresets;
        if (!ReferenceEquals(_settings.ZoneTrackPresets, latestPresets))
        {
            _settings = _settings with { ZoneTrackPresets = latestPresets };
            _settingsDirty = true;
        }

        if (_settingsDirty && !_smokeTestMode)
        {
            _settingsDirty = false;
            try { _settingsStore.Save(_settings); }
            catch { }
        }
        if (_columnWidthDesc is not null && _columnWidthChangedHandler is not null)
        {
            foreach (var col in _columnsByKey.Values)
                _columnWidthDesc.RemoveValueChanged(col, _columnWidthChangedHandler);
        }
        _hoverService.Dispose();
        _settingsWindow.ForceClose();
        _guideWindow.ForceClose();
        _miniMapWindow?.ForceClose();
        _tray?.Dispose();
        _syncService.Dispose();
        _engine.SnapshotUpdated -= OnSnapshotUpdated;
        _engine.ZonePresetsChanged -= OnZonePresetsChanged;
        _engine.Dispose();
    }

    private void ExitApplication()
    {
        Close();
        Application.Current?.Shutdown();
    }

    internal void ApplyPreviewState(
        AppSettings settings,
        TrackerUiSnapshot snapshot,
        bool openTrackDrawer = false,
        string? trackInput = null,
        bool trackContains = false,
        bool openAdvFilter = false,
        string? searchInput = null,
        string? excludeInput = null,
        string? lvMin = null,
        string? lvMax = null,
        string? distMin = null,
        string? distMax = null,
        bool collapsed = false)
    {
        _settings = settings.Clamp();
        _lastAppliedTheme = _settings.Theme;
        _lastAppliedAccent = _settings.AccentColor;
        _lastAppliedOpacity = _settings.BackgroundOpacity;
        ThemeManager.Apply(_settings.Theme, _settings.BackgroundOpacity, _settings.AccentColor);
        RefreshCachedBrushes();
        SyncControlsFromSettings();
        ApplyLocalizedText();

        _syncingControls = true;
        try
        {
            SearchBox.Text = searchInput ?? string.Empty;
            bool hasSearch = !string.IsNullOrEmpty(SearchBox.Text);
            SearchPlaceholder.Visibility = hasSearch ? Visibility.Collapsed : Visibility.Visible;
            BtnClearSearch.Visibility = hasSearch ? Visibility.Visible : Visibility.Collapsed;
            BtnSearchQuickTrack.Visibility = hasSearch ? Visibility.Visible : Visibility.Collapsed;

            TrackAddBox.Text = trackInput ?? string.Empty;
            TrackAddPlaceholder.Visibility = string.IsNullOrEmpty(TrackAddBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            BtnTrackAdd.IsChecked = openTrackDrawer;
            TrackAddDrawer.Visibility = openTrackDrawer ? Visibility.Visible : Visibility.Collapsed;
            _trackContainsMode = trackContains;
            BtnTrackMatchMode.IsChecked = trackContains;
            UpdateTrackMatchModeUi();

            ExcludeBox.Text = excludeInput ?? string.Empty;
            LvMinBox.Text = lvMin ?? string.Empty;
            LvMaxBox.Text = lvMax ?? string.Empty;
            DistMinBox.Text = distMin ?? string.Empty;
            DistMaxBox.Text = distMax ?? string.Empty;
            BtnAdvFilter.IsChecked = openAdvFilter;
            AdvFilterDrawer.Visibility = openAdvFilter ? Visibility.Visible : Visibility.Collapsed;
            _settings = _settings with
            {
                Exclude = ExcludeBox.Text,
                LevelMin = int.TryParse(LvMinBox.Text, out int lmn) ? lmn : null,
                LevelMax = int.TryParse(LvMaxBox.Text, out int lmx) ? lmx : null,
                DistMin = double.TryParse(DistMinBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double dmn) ? dmn : null,
                DistMax = double.TryParse(DistMaxBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double dmx) ? dmx : null,
            };
            UpdateAdvFilterDot();
        }
        finally
        {
            _syncingControls = false;
        }

        ApplyCollapsedState(collapsed, saveGeometry: false);
        RenderSnapshot(snapshot);
        UpdateLayout();
        if (!collapsed && snapshot.State == TrackerConnectionState.Connected)
        {
            UpdateVitalBar(HpPctText, HpBarFill, snapshot.HpRatio, snapshot.Hp, snapshot.HpMax);
            UpdateVitalBar(MpPctText, MpBarFill, snapshot.ManaRatio, snapshot.Mana, snapshot.ManaMax);
            UpdateLayout();
        }
    }
}
