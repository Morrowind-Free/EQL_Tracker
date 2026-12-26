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
using EQLTracker.Core.Updates;

namespace EQLTracker.App;

public partial class MainWindow : Window
{
    private readonly SettingsStore _settingsStore;
    private readonly TrackerEngine _engine;
    private readonly GameDataCacheStore _cacheStore;
    private readonly GameDataSyncService _syncService;
    private readonly WikiHoverCardService _hoverService;
    private readonly AppUpdateService _updateService;
    private readonly CancellationTokenSource _updateCheckCts = new();
    private UpdateCheckResult? _latestUpdateResult;
    private string? _dismissedUpdateBannerVersion;
    private readonly TrayIconManager? _tray;
    private readonly MiniMapWindow? _miniMapWindow;
    private readonly SettingsWindow _settingsWindow;
    private readonly GuideWindow _guideWindow;
    private readonly DonateWindow _donateWindow;
    private readonly bool _smokeTestMode;
    private readonly DispatcherTimer _toastTimer;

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
    private volatile bool _isClosing;
    private bool _settingsDirty;
    private readonly object _settingsSaveLock = new();
    private AppSettings? _pendingSaveSnapshot;
    private Task? _activeSaveTask;
    private int _saveWorkerRunning;
    private readonly Dictionary<uint, (string Note, string? WikiTitle, IReadOnlyList<TrackAnnotation>? Anns)> _noteBySpawnId = new();
    private int _cacheVersion;
    private (bool Connected, string ZoneKey, int CacheVer, string BisEra, bool BisTop, bool BgCache, int EpicTracked, int RaceTracked, int BisTracked, string Lang, int ThemeVer)? _lastGuideButtonsMemo;
    private bool _trackContainsMode;
    private double _expandedHeight;
    private volatile bool _mainWindowActive;
    private volatile bool _miniMapActive;
    private volatile bool _settingsWindowActive;
    private volatile bool _guideWindowActive;
    private volatile bool _donateWindowActive;
    private volatile bool _latestBgCacheEnabled;
    private DependencyPropertyDescriptor? _columnWidthDesc;
    private EventHandler? _columnWidthChangedHandler;
    private NotifyCollectionChangedEventHandler? _columnsCollectionChangedHandler;

    private int _themeVersion;
    private Brush _primaryBrush = Brushes.White;
    private Brush _cardBgBrush = Brushes.Transparent;
    private Brush _borderBrush = Brushes.Gray;
    private Brush _dividerBrush = Brushes.Gray;
    private Brush _rowBgBrush = Brushes.Transparent;
    private Brush _trackedBgBrush = Brushes.Transparent;
    private Brush _accentBrush = Brushes.Gold;
    private Brush _secondaryBrush = Brushes.Gray;
    private Brush _mutedBrush = Brushes.Gray;
    private Brush _mobDotBrush = Brushes.IndianRed;
    private Brush _playerDotBrush = Brushes.CornflowerBlue;
    private Brush _petDotBrush = Brushes.MediumSeaGreen;
    private Brush _goodBrush = Brushes.LimeGreen;
    private Brush _goodSoftBrush = Brushes.Transparent;
    private Brush _infoBrush = Brushes.CornflowerBlue;
    private Brush _infoSoftBrush = Brushes.Transparent;
    private Brush _dangerBrush = Brushes.IndianRed;
    private Brush _warnBrush = Brushes.Orange;
    private Brush _warnSoftBrush = Brushes.Transparent;
    private Brush _accentSoftBrush = Brushes.Transparent;
    private readonly DispatcherTimer _guideRefreshTimer;
    private string _lastAppliedTheme = string.Empty;
    private string _lastAppliedAccent = string.Empty;
    private double _lastAppliedOpacity = double.NaN;
    private string _lastPrioritizedZoneKey = string.Empty;
    private string _lastCharName = string.Empty;
    private int _lastCharLevel = int.MinValue;
    private int _lastTrackedHeaderHits = int.MinValue;
    private int _lastTrackedHeaderMissing = int.MinValue;
    private string _lastTrackedHeaderLang = string.Empty;
    private int _lastFooterListed = int.MinValue;
    private int _lastFooterTotal = int.MinValue;
    private string _lastFooterLang = string.Empty;
    private (double? Ratio, int Cur, int Max, double Width) _hpBarMemo = (null, int.MinValue, int.MinValue, -1);
    private (double? Ratio, int Cur, int Max, double Width) _mpBarMemo = (null, int.MinValue, int.MinValue, -1);

    public MainWindow(SettingsStore settingsStore, AppSettings settings, bool smokeTestMode = false, GameDataCacheStore? cacheStore = null)
    {
        InitializeComponent();

        _settingsStore = settingsStore;
        _settings = settings.Clamp();
        _smokeTestMode = smokeTestMode;
        _expandedHeight = _settings.WindowHeight;
        _lastAppliedTheme = _settings.Theme;
        _lastAppliedAccent = _settings.AccentColor;
        _lastAppliedOpacity = _settings.BackgroundOpacity;
        _latestBgCacheEnabled = _settings.BackgroundCacheEnabled;

        _cacheStore = cacheStore ?? new GameDataCacheStore();
        _syncService = new GameDataSyncService(_cacheStore);
        _hoverService = new WikiHoverCardService(_cacheStore, _syncService);
        _hoverService.SetLanguage(_settings.Language);
        _updateService = new AppUpdateService();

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

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _saveTimer.Tick += (_, _) => FlushPendingSettingsSaveAsync();

        _filterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _filterTimer.Tick += (_, _) =>
        {
            _filterTimer.Stop();
            ApplyFilterInputsNow();
        };

        _guideRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        _guideRefreshTimer.Tick += (_, _) =>
        {
            _guideRefreshTimer.Stop();
            if (!_isClosing)
                UpdateGuideButtonsText();
        };
        _cacheStore.CacheUpdatedDetailed += OnCacheUpdatedForMain;

        RefreshCachedBrushes();
        OverlayFocusBehavior.Attach(this);

        _engine = new TrackerEngine(_settings);
        _engine.SetAppForegroundProvider(() =>
            _mainWindowActive || _miniMapActive ||
            _settingsWindowActive || _guideWindowActive || _donateWindowActive);
        _engine.SnapshotUpdated += OnSnapshotUpdated;
        _engine.ZonePresetsChanged += OnZonePresetsChanged;
        Activated += (_, _) => _mainWindowActive = true;
        Deactivated += (_, _) => _mainWindowActive = false;

        _settingsWindow = new SettingsWindow(_settings, _cacheStore, _syncService, smokeTestMode, _updateService);
        _settingsWindow.SettingsChanged += OnChildSettingsChanged;
        _settingsWindow.RelocateRequested += () => _engine.RequestRelocate();
        _settingsWindow.ApplyUpdateRequested += OnApplyUpdateRequested;
        _settingsWindow.UpdateCheckCompleted += OnSettingsUpdateCheckCompleted;
        _settingsWindow.Activated += (_, _) => _settingsWindowActive = true;
        _settingsWindow.Deactivated += (_, _) => _settingsWindowActive = false;
        _settingsWindow.IsVisibleChanged += (_, _) =>
        {
            if (!_settingsWindow.IsVisible) _settingsWindowActive = false;
            UpdateEnginePresence();
        };

        _guideWindow = new GuideWindow(_settings, _cacheStore, _syncService, _hoverService, smokeTestMode);
        _guideWindow.SettingsChanged += updated =>
        {
            if (IsGuideGeometryOnlyChange(_settings, updated))
            {
                UpdateGeometrySettingsOnly(_settings with
                {
                    GuideWindowLeft = updated.GuideWindowLeft,
                    GuideWindowTop = updated.GuideWindowTop,
                    GuideWindowWidth = updated.GuideWindowWidth,
                    GuideWindowHeight = updated.GuideWindowHeight,
                });
                return;
            }
            SaveSettings(_settings with
            {
                BisEra = updated.BisEra,
                BisOnlyGlobalTop = updated.BisOnlyGlobalTop,
                GuideSelectedClasses = updated.GuideSelectedClasses,
                GuideEpicSelectedClasses = updated.GuideEpicSelectedClasses,
                GuideBisSelectedClasses = updated.GuideBisSelectedClasses,
                GuideSelectedRaces = updated.GuideSelectedRaces,
                GuideWindowLeft = updated.GuideWindowLeft,
                GuideWindowTop = updated.GuideWindowTop,
                GuideWindowWidth = updated.GuideWindowWidth,
                GuideWindowHeight = updated.GuideWindowHeight,
            });
        };
        _guideWindow.TrackTargetRequested += (label, ann, mode) => _engine.SetAnnotatedTarget(label, ann, mode);
        _guideWindow.UntrackSourceRequested += (entryKey, sourceId) => _engine.RemoveAnnotationSource(entryKey, sourceId);
        _guideWindow.ClearTabTracksRequested += kind => _engine.ClearTrackedByKind(kind);
        _guideWindow.CopiedToastRequested += _ => ShowCopiedToast();
        _guideWindow.Activated += (_, _) => _guideWindowActive = true;
        _guideWindow.Deactivated += (_, _) => _guideWindowActive = false;
        _guideWindow.IsVisibleChanged += (_, _) =>
        {
            if (!_guideWindow.IsVisible) _guideWindowActive = false;
            UpdateEnginePresence();
        };

        _donateWindow = new DonateWindow(_settings);
        _donateWindow.SettingsChanged += updated => UpdateGeometrySettingsOnly(_settings with
        {
            DonateWindowLeft = updated.DonateWindowLeft,
            DonateWindowTop = updated.DonateWindowTop,
        });
        _donateWindow.Activated += (_, _) => _donateWindowActive = true;
        _donateWindow.Deactivated += (_, _) => _donateWindowActive = false;
        _donateWindow.IsVisibleChanged += (_, _) => { if (!_donateWindow.IsVisible) _donateWindowActive = false; };

        if (!_smokeTestMode)
        {
            _miniMapWindow = new MiniMapWindow(_settings);
            _miniMapWindow.SettingsChanged += updated =>
            {
                var merged = MergeMiniMapSettings(_settings, updated);
                if (IsMiniMapGeometryOnlyChange(_settings, merged))
                {
                    UpdateGeometrySettingsOnly(merged);
                    return;
                }
                SaveSettings(merged);
            };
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
                onToggleShow: () => Dispatcher.BeginInvoke(ToggleVisibility),
                onToggleMiniMap: () => Dispatcher.BeginInvoke(ToggleMiniMap),
                onToggleTheme: () => Dispatcher.BeginInvoke(ToggleTheme),
                onRelocate: () => _engine.RequestRelocate(),
                onResetPosition: () => Dispatcher.BeginInvoke(ResetWindowPosition),
                onExit: () => Dispatcher.BeginInvoke(ExitApplication));
        }

        ApplyWindowGeometryFromSettings();
        ApplyColumnLayoutFromSettings();
        HookColumnChanges();
        SyncControlsFromSettings();
        ApplyLocalizedText();

        Closing += OnWindowClosing;
        Loaded += (_, _) =>
        {
            UpdateEnginePresence();
            if (!_smokeTestMode && _miniMapWindow is not null && _settings.MiniMapOpen)
                _miniMapWindow.ShowNear(this, ChildPopups());
        };
        IsVisibleChanged += (_, _) => UpdateEnginePresence();
        StateChanged += (_, _) => UpdateEnginePresence();
        LocationChanged += (_, _) => SaveGeometryIfReady();
        SizeChanged += (_, _) => SaveGeometryIfReady();
        TelemetryCard.SizeChanged += (_, _) =>
        {
            if (_latestSnapshot is { State: TrackerConnectionState.Connected } s)
            {
                UpdateVitalBar(HpPctText, HpBarFill, s.HpRatio, s.Hp, s.HpMax, ref _hpBarMemo);
                UpdateVitalBar(MpPctText, MpBarFill, s.ManaRatio, s.Mana, s.ManaMax, ref _mpBarMemo);
            }
        };

        UpdateEnginePresence();
        if (!_smokeTestMode)
        {
            _engine.Start();
            _ = Task.Run(SelfUpdateLauncher.CleanupPreviousUpdateArtifacts);
            _ = Task.Run(() =>
            {
                try
                {
                    _cacheStore.LoadFromDisk();
                    if (!_isClosing)
                        _syncService.SetBackgroundWarmupEnabled(_latestBgCacheEnabled);
                    if (!_isClosing)
                        Dispatcher.BeginInvoke(() =>
                        {
                            if (_isClosing) return;
                            _cacheVersion++;
                            UpdateGuideButtonsText();
                        });
                }
                catch (Exception ex)
                {
                    Program.WriteErrorLog(ex);
                }
            });

            if (_settings.AutoCheckUpdates &&
                (_settings.LastUpdateCheckUtc is null ||
                 DateTimeOffset.UtcNow - _settings.LastUpdateCheckUtc.Value >= TimeSpan.FromHours(6)))
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(5000, _updateCheckCts.Token).ConfigureAwait(false);
                        if (_isClosing) return;
                        var result = await _updateService.CheckForUpdatesAsync(
                            SelfUpdateLauncher.GetCurrentVersion(), _updateCheckCts.Token).ConfigureAwait(false);
                        if (_isClosing) return;
                        _ = Dispatcher.BeginInvoke(() =>
                        {
                            if (_isClosing) return;
                            if (result.ErrorMessage is null)
                            {
                                SaveSettings(_settings with { LastUpdateCheckUtc = DateTimeOffset.UtcNow });
                            }
                            _latestUpdateResult = result;
                            _settingsWindow.SetDiscoveredUpdate(result);
                            RefreshUpdateBadge();
                        });
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception ex) { Program.WriteErrorLog(ex); }
                });
            }
        }
    }

    private IEnumerable<Window> ChildPopups()
    {
        if (_miniMapWindow is not null) yield return _miniMapWindow;
        yield return _settingsWindow;
        yield return _guideWindow;
        yield return _donateWindow;
    }

    internal void RunSmokeTestChildWindows()
    {
        _settingsWindow.ShowNear(this, ChildPopups());
        _settingsWindow.UpdateLayout();
        _settingsWindow.Hide();

        _donateWindow.ShowNear(this, ChildPopups());
        _donateWindow.UpdateLayout();
        _donateWindow.Hide();

        _guideWindow.OpenTab(GuideTabKind.Epic, this, ChildPopups());
        _guideWindow.UpdateLayout();
        _guideWindow.OpenTab(GuideTabKind.Race, this, ChildPopups());
        _guideWindow.UpdateLayout();
        _guideWindow.OpenTab(GuideTabKind.BiS, this, ChildPopups());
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
        _columnsCollectionChangedHandler = (_, _) => PersistColumnLayout();
        ((INotifyCollectionChanged)SpawnGridView.Columns).CollectionChanged += _columnsCollectionChangedHandler;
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
        MiniMapHeightFilterEnabled = miniMapUpdate.MiniMapHeightFilterEnabled,
        MiniMapHeightRange = miniMapUpdate.MiniMapHeightRange,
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
        if (WindowState is WindowState.Minimized or WindowState.Maximized)
            WindowState = WindowState.Normal;
        OverlayFocusBehavior.SafeShow(this);
        ActivateOverlay();
        SaveSettings(_settings with { WindowLeft = Left, WindowTop = Top });
        _miniMapWindow?.ResetPositionIfOffScreen();
        _settingsWindow.ResetPositionIfOffScreen();
        _guideWindow.ResetPositionIfOffScreen();
        _donateWindow.ResetPositionIfOffScreen();
    }

    private void ToggleVisibility()
    {
        if (IsVisible)
        {
            _hoverService.HideImmediate();
            Hide();
            UpdateEnginePresence();
        }
        else
        {
            if (WindowState is WindowState.Minimized or WindowState.Maximized)
                WindowState = WindowState.Normal;
            OverlayFocusBehavior.SafeShow(this);
            ActivateOverlay();
            UpdateEnginePresence();
            if (_latestSnapshot is not null)
            {
                if (_latestSnapshot.IsPartialSnapshot)
                {
                    _engine.RequestRecompute();
                }
                else
                {
                    RenderSnapshot(_latestSnapshot);
                    _engine.RequestRecompute();
                }
            }
        }
    }

    private void ActivateOverlay()
    {
        if (WindowState == WindowState.Maximized)
            WindowState = WindowState.Normal;
        Topmost = false;
        Topmost = _settings.Topmost;
        if (_settings.Topmost)
        {
            foreach (var child in ChildPopups())
            {
                if (child.IsVisible)
                {
                    child.Topmost = false;
                    child.Topmost = true;
                }
            }
        }
    }

    private void SaveGeometryIfReady()
    {
        if (!IsLoaded || _syncingControls || _isClosing) return;
        if (_settings.Collapsed)
        {
            UpdateGeometrySettingsOnly(_settings with { WindowLeft = Left, WindowTop = Top, WindowWidth = Width });
        }
        else
        {
            _expandedHeight = Height;
            UpdateGeometrySettingsOnly(_settings with { WindowLeft = Left, WindowTop = Top, WindowWidth = Width, WindowHeight = Height });
        }
    }

    private void UpdateGeometrySettingsOnly(AppSettings updated)
    {
        _settings = updated;
        if (_isClosing)
        {
            if (!_smokeTestMode)
                _settingsDirty = true;
            return;
        }
        if (!_smokeTestMode)
            ScheduleSettingsSave();
    }

    private static bool IsGuideGeometryOnlyChange(AppSettings prev, AppSettings updated) =>
        string.Equals(prev.BisEra, updated.BisEra, StringComparison.Ordinal) &&
        prev.BisOnlyGlobalTop == updated.BisOnlyGlobalTop &&
        FilterListsEqual(prev.GuideSelectedClasses, updated.GuideSelectedClasses) &&
        FilterListsEqual(prev.GuideEpicSelectedClasses, updated.GuideEpicSelectedClasses) &&
        FilterListsEqual(prev.GuideBisSelectedClasses, updated.GuideBisSelectedClasses) &&
        FilterListsEqual(prev.GuideSelectedRaces, updated.GuideSelectedRaces);

    private static bool FilterListsEqual(IReadOnlyList<string>? a, IReadOnlyList<string>? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        return a.SequenceEqual(b, StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsSettingsGeometryOnlyChange(AppSettings prev, AppSettings updated) =>
        string.Equals(prev.Theme, updated.Theme, StringComparison.Ordinal) &&
        string.Equals(prev.AccentColor, updated.AccentColor, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(prev.Language, updated.Language, StringComparison.Ordinal) &&
        Math.Abs(prev.BackgroundOpacity - updated.BackgroundOpacity) <= 1e-4 &&
        prev.ShowDonateButton == updated.ShowDonateButton &&
        string.Equals(prev.MiniMapLabelMode, updated.MiniMapLabelMode, StringComparison.Ordinal) &&
        Math.Abs(prev.MiniMapLabelFontSize - updated.MiniMapLabelFontSize) <= 0.05 &&
        prev.PauseWhenCollapsed == updated.PauseWhenCollapsed &&
        prev.AdaptiveRefresh == updated.AdaptiveRefresh &&
        prev.BackgroundCacheEnabled == updated.BackgroundCacheEnabled &&
        prev.AutoCheckUpdates == updated.AutoCheckUpdates &&
        string.Equals(prev.SkippedUpdateVersion, updated.SkippedUpdateVersion, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(prev.UpdateDownloadMirror, updated.UpdateDownloadMirror, StringComparison.Ordinal) &&
        string.Equals(prev.UpdateCustomMirrorPrefix, updated.UpdateCustomMirrorPrefix, StringComparison.OrdinalIgnoreCase) &&
        prev.LastUpdateCheckUtc == updated.LastUpdateCheckUtc;

    private static bool IsMiniMapGeometryOnlyChange(AppSettings prev, AppSettings updated) =>
        Math.Abs(prev.MiniMapZoom - updated.MiniMapZoom) <= 1e-4 &&
        prev.MiniMapAutoCenter == updated.MiniMapAutoCenter &&
        prev.MiniMapShowLabels == updated.MiniMapShowLabels &&
        prev.MiniMapShowAllSpawns == updated.MiniMapShowAllSpawns &&
        string.Equals(prev.MiniMapPack, updated.MiniMapPack, StringComparison.OrdinalIgnoreCase) &&
        prev.MiniMapHeightFilterEnabled == updated.MiniMapHeightFilterEnabled &&
        Math.Abs(prev.MiniMapHeightRange - updated.MiniMapHeightRange) <= 0.05;

    private void SaveSettings(AppSettings updated)
    {
        var clamped = updated.Clamp();
        var prev = _settings;
        bool presenceAffecting = clamped.MiniMapShowAllSpawns != prev.MiniMapShowAllSpawns ||
                                 clamped.PauseWhenCollapsed != prev.PauseWhenCollapsed;
        bool guideAffecting = clamped.BisEra != prev.BisEra ||
                              clamped.BisOnlyGlobalTop != prev.BisOnlyGlobalTop ||
                              clamped.BackgroundCacheEnabled != prev.BackgroundCacheEnabled;
        bool themeChanged = !string.Equals(clamped.Theme, _lastAppliedTheme, StringComparison.Ordinal) ||
                            !string.Equals(clamped.AccentColor, _lastAppliedAccent, StringComparison.OrdinalIgnoreCase) ||
                            Math.Abs(clamped.BackgroundOpacity - _lastAppliedOpacity) > 1e-4;
        bool langChanged = !string.Equals(clamped.Language, prev.Language, StringComparison.Ordinal);
        bool bgCacheChanged = clamped.BackgroundCacheEnabled != prev.BackgroundCacheEnabled;
        bool topmostChanged = clamped.Topmost != prev.Topmost;
        bool filterChanged = !string.Equals(clamped.Contain, prev.Contain, StringComparison.Ordinal) ||
                             !string.Equals(clamped.Exclude, prev.Exclude, StringComparison.Ordinal) ||
                             clamped.LevelMin != prev.LevelMin || clamped.LevelMax != prev.LevelMax ||
                             clamped.DistMin != prev.DistMin || clamped.DistMax != prev.DistMax;
        bool miniMapAffecting = themeChanged || langChanged || topmostChanged ||
                                !string.Equals(clamped.NameMode, prev.NameMode, StringComparison.Ordinal) ||
                                clamped.MiniMapShowLabels != prev.MiniMapShowLabels ||
                                clamped.MiniMapShowAllSpawns != prev.MiniMapShowAllSpawns ||
                                clamped.MiniMapAutoCenter != prev.MiniMapAutoCenter ||
                                Math.Abs(clamped.MiniMapZoom - prev.MiniMapZoom) > 1e-4 ||
                                !string.Equals(clamped.MiniMapPack, prev.MiniMapPack, StringComparison.OrdinalIgnoreCase) ||
                                !string.Equals(clamped.MiniMapLabelMode, prev.MiniMapLabelMode, StringComparison.Ordinal) ||
                                Math.Abs(clamped.MiniMapLabelFontSize - prev.MiniMapLabelFontSize) > 0.05 ||
                                clamped.MiniMapHeightFilterEnabled != prev.MiniMapHeightFilterEnabled ||
                                Math.Abs(clamped.MiniMapHeightRange - prev.MiniMapHeightRange) > 0.05;
        bool settingsWinAffecting = themeChanged || langChanged || topmostChanged ||
                                    clamped.ShowDonateButton != prev.ShowDonateButton ||
                                    clamped.PauseWhenCollapsed != prev.PauseWhenCollapsed ||
                                    clamped.AdaptiveRefresh != prev.AdaptiveRefresh ||
                                    clamped.BackgroundCacheEnabled != prev.BackgroundCacheEnabled ||
                                    clamped.AutoCheckUpdates != prev.AutoCheckUpdates ||
                                    !string.Equals(clamped.SkippedUpdateVersion, prev.SkippedUpdateVersion, StringComparison.OrdinalIgnoreCase) ||
                                    !string.Equals(clamped.UpdateDownloadMirror, prev.UpdateDownloadMirror, StringComparison.Ordinal) ||
                                    !string.Equals(clamped.UpdateCustomMirrorPrefix, prev.UpdateCustomMirrorPrefix, StringComparison.OrdinalIgnoreCase) ||
                                    !string.Equals(clamped.MiniMapLabelMode, prev.MiniMapLabelMode, StringComparison.Ordinal) ||
                                    Math.Abs(clamped.MiniMapLabelFontSize - prev.MiniMapLabelFontSize) > 0.05;
        bool guideWinAffecting = themeChanged || langChanged || topmostChanged ||
                                 !string.Equals(clamped.BisEra, prev.BisEra, StringComparison.Ordinal) ||
                                 clamped.BisOnlyGlobalTop != prev.BisOnlyGlobalTop;

        _settings = clamped;
        _latestBgCacheEnabled = clamped.BackgroundCacheEnabled;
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

        if (langChanged)
            _hoverService.SetLanguage(clamped.Language);
        _engine.UpdateSettings(_settings);
        if (miniMapAffecting)
            _miniMapWindow?.ApplySettingsExternal(_settings);
        if (settingsWinAffecting)
            _settingsWindow.ApplySettingsExternal(_settings);
        if (guideWinAffecting)
            _guideWindow.ApplySettingsExternal(_settings);
        if (langChanged || topmostChanged)
            _donateWindow.ApplySettingsExternal(_settings);
        if (langChanged)
            _tray?.UpdateLanguage(_settings.Language);

        if (bgCacheChanged && !_smokeTestMode)
            _syncService.SetBackgroundWarmupEnabled(_settings.BackgroundCacheEnabled);
        if (langChanged)
            ApplyLocalizedText();
        else if (themeChanged || guideAffecting)
            UpdateGuideButtonsText();
        SyncControlsFromSettings(forceInputs: false, syncFilterInputs: filterChanged);

        if ((themeChanged || langChanged) && _latestSnapshot is not null)
            RenderSnapshot(_latestSnapshot);
        else if (_settings.Collapsed && presenceAffecting)
            UpdateCollapsedSummaryText(_latestSnapshot);
        if (presenceAffecting)
            UpdateEnginePresence();

        if (!_smokeTestMode)
            ScheduleSettingsSave();
    }

    private void OnChildSettingsChanged(AppSettings updated)
    {
        var merged = _settings with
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
            AutoCheckUpdates = updated.AutoCheckUpdates,
            SkippedUpdateVersion = updated.SkippedUpdateVersion,
            UpdateDownloadMirror = updated.UpdateDownloadMirror,
            UpdateCustomMirrorPrefix = updated.UpdateCustomMirrorPrefix,
            LastUpdateCheckUtc = updated.LastUpdateCheckUtc,
            SettingsWindowLeft = updated.SettingsWindowLeft,
            SettingsWindowTop = updated.SettingsWindowTop,
        };
        if (IsSettingsGeometryOnlyChange(_settings, merged))
        {
            UpdateGeometrySettingsOnly(merged);
            return;
        }
        SaveSettings(merged);
        RefreshUpdateBadge();
    }

    private void OnSettingsUpdateCheckCompleted(UpdateCheckResult result)
    {
        if (_isClosing) return;
        _latestUpdateResult = result;
        if (result.IsUpdateAvailable)
            _dismissedUpdateBannerVersion = null;
        RefreshUpdateBadge();
    }

    private void RefreshUpdateBadge()
    {
        string lang = _settings.Language;
        if (_latestUpdateResult is { IsUpdateAvailable: true, LatestRelease: { } rel })
        {
            string ver = rel.Version.ToString(3);
            bool skipped = string.Equals(_settings.SkippedUpdateVersion, ver, StringComparison.OrdinalIgnoreCase);
            if (!skipped)
            {
                UpdateBadgeDot.Visibility = Visibility.Visible;
                BtnSettings.ToolTip = string.Format(Strings.Get("TipSettingsUpdateFmt", lang), ver);

                bool dismissed = string.Equals(_dismissedUpdateBannerVersion, ver, StringComparison.OrdinalIgnoreCase);
                if (!dismissed)
                {
                    UpdateBannerText.Text = string.Format(Strings.Get("UpdateBannerFmt", lang), ver);
                    UpdateBanner.Visibility = Visibility.Visible;
                }
                else
                {
                    UpdateBanner.Visibility = Visibility.Collapsed;
                }
                return;
            }
        }

        UpdateBadgeDot.Visibility = Visibility.Collapsed;
        BtnSettings.ToolTip = Strings.Get("TipSettings", lang);
        UpdateBanner.Visibility = Visibility.Collapsed;
    }

    private void BtnBannerUpdate_Click(object sender, RoutedEventArgs e)
    {
        _settingsWindow.UpdateSnapshot(_latestSnapshot);
        _settingsWindow.ShowNear(this, ChildPopups());
        _settingsWindow.ScrollToUpdates();
        _settingsWindow.TriggerDownloadIfAvailable();
    }

    private void BtnBannerSkip_Click(object sender, RoutedEventArgs e)
    {
        if (_latestUpdateResult is { IsUpdateAvailable: true, LatestRelease: { } rel })
        {
            SaveSettings(_settings with { SkippedUpdateVersion = rel.Version.ToString(3) });
            RefreshUpdateBadge();
        }
    }

    private void BtnBannerDismiss_Click(object sender, RoutedEventArgs e)
    {
        if (_latestUpdateResult is { IsUpdateAvailable: true, LatestRelease: { } rel })
        {
            _dismissedUpdateBannerVersion = rel.Version.ToString(3);
            RefreshUpdateBadge();
        }
    }

    private void OnApplyUpdateRequested(PreparedUpdate prepared)
    {
        if (!SelfUpdateLauncher.LaunchSelfUpdate(prepared, _settings.Language, out string? error))
        {
            _settingsWindow.ShowUpdateApplyError(error ?? string.Format(Strings.Get("UpdateFailedFmt", _settings.Language), "unknown"));
            return;
        }

        try { _cacheStore.FlushPendingWrites(); }
        catch { }
        ExitApplication();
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
        lock (_settingsSaveLock)
        {
            _pendingSaveSnapshot = _settings;
            if (Interlocked.Exchange(ref _saveWorkerRunning, 1) != 0)
                return;

            _activeSaveTask = Task.Run(() =>
            {
                try
                {
                    while (true)
                    {
                        AppSettings? toSave;
                        lock (_settingsSaveLock)
                        {
                            toSave = _pendingSaveSnapshot;
                            _pendingSaveSnapshot = null;
                            if (toSave is null)
                            {
                                Interlocked.Exchange(ref _saveWorkerRunning, 0);
                                return;
                            }
                        }

                        try { _settingsStore.Save(toSave); }
                        catch (Exception ex) { Program.WriteErrorLog(ex); }
                    }
                }
                catch
                {
                    Interlocked.Exchange(ref _saveWorkerRunning, 0);
                }
            });
        }
    }

    private void UpdateEnginePresence()
    {
        if (_isClosing) return;
        bool mainVisible = IsVisible && WindowState != WindowState.Minimized;
        bool mainExpanded = mainVisible && !_settings.Collapsed;
        bool miniMapVisible = _settings.MiniMapOpen && _miniMapWindow is not null && _miniMapWindow.IsVisible;
        bool childToolVisible = _guideWindow.IsVisible || _settingsWindow.IsVisible;
        _engine.SetUiPresence(new UiPresenceState(
            mainVisible,
            mainExpanded,
            miniMapVisible,
            _settings.MiniMapShowAllSpawns,
            _settings.PauseWhenCollapsed,
            childToolVisible));
    }

    private void RefreshCachedBrushes()
    {
        _primaryBrush = UiHelpers.TryBrush("TextPrimaryBrush");
        _cardBgBrush = UiHelpers.TryBrush("CardBgBrush");
        _borderBrush = UiHelpers.TryBrush("BorderBrush");
        _dividerBrush = UiHelpers.TryBrush("DividerBrush");
        _rowBgBrush = UiHelpers.TryBrush("RowBgBrush");
        _trackedBgBrush = UiHelpers.TryBrush("RowTrackedBrush");
        _accentBrush = UiHelpers.TryBrush("AccentBrush");
        _secondaryBrush = UiHelpers.TryBrush("TextSecondaryBrush");
        _mutedBrush = UiHelpers.TryBrush("TextMutedBrush");
        _mobDotBrush = UiHelpers.TryBrush("MobDotBrush");
        _playerDotBrush = UiHelpers.TryBrush("PlayerDotBrush");
        _petDotBrush = UiHelpers.TryBrush("PetDotBrush");
        _goodBrush = UiHelpers.TryBrush("GoodBrush");
        _goodSoftBrush = UiHelpers.TryBrush("GoodSoftBrush");
        _infoBrush = UiHelpers.TryBrush("InfoBrush");
        _infoSoftBrush = UiHelpers.TryBrush("InfoSoftBrush");
        _dangerBrush = UiHelpers.TryBrush("DangerBrush");
        _warnBrush = UiHelpers.TryBrush("WarnBrush");
        _warnSoftBrush = UiHelpers.TryBrush("WarnSoftBrush");
        _accentSoftBrush = UiHelpers.TryBrush("AccentSoftBrush");
        _themeVersion++;
    }

    private void SyncControlsFromSettings(bool forceInputs = true, bool syncFilterInputs = true)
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

            if (forceInputs || (syncFilterInputs && !SearchBox.IsKeyboardFocused))
            {
                SearchBox.Text = _settings.Contain;
                bool hasSearch = !string.IsNullOrEmpty(_settings.Contain);
                SearchPlaceholder.Visibility = hasSearch ? Visibility.Collapsed : Visibility.Visible;
                BtnClearSearch.Visibility = hasSearch ? Visibility.Visible : Visibility.Collapsed;
                BtnSearchQuickTrack.Visibility = hasSearch ? Visibility.Visible : Visibility.Collapsed;
            }

            if (forceInputs || (syncFilterInputs && !ExcludeBox.IsKeyboardFocused))
                ExcludeBox.Text = _settings.Exclude;
            if (forceInputs || (syncFilterInputs && !LvMinBox.IsKeyboardFocused))
                LvMinBox.Text = _settings.LevelMin?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            if (forceInputs || (syncFilterInputs && !LvMaxBox.IsKeyboardFocused))
                LvMaxBox.Text = _settings.LevelMax?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            if (forceInputs || (syncFilterInputs && !DistMinBox.IsKeyboardFocused))
                DistMinBox.Text = _settings.DistMin is double dMin ? dMin.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;
            if (forceInputs || (syncFilterInputs && !DistMaxBox.IsKeyboardFocused))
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

        MenuRowWiki.Header = Strings.Get("MenuRowWiki", lang);
        MenuRowTrack.Header = Strings.Get("MenuRowTrack", lang);
        MenuRowCopyWay.Header = Strings.Get("MenuRowCopyWay", lang);
        MenuRowCopyName.Header = Strings.Get("MenuRowCopyName", lang);

        EmptyListText.Text = Strings.Get("EmptyList", lang);
        CopiedToastText.Text = Strings.Get("Copied", lang);
        DegradedText.Text = Strings.Get("DegradedNotice", lang);

        // Tooltips (fully localized)
        BtnMiniMap.ToolTip = Strings.Get("TipMiniMap", lang);
        BtnSound.ToolTip = Strings.Get("TipSound", lang);
        BtnPin.ToolTip = Strings.Get("TipPin", lang);
        BtnSettings.ToolTip = Strings.Get("TipSettings", lang);
        BtnBannerUpdate.Content = Strings.Get("BtnBannerUpdate", lang);
        BtnBannerSkip.Content = Strings.Get("BtnBannerSkip", lang);
        BtnBannerDismiss.ToolTip = Strings.Get("TipDismissBanner", lang);
        RefreshUpdateBadge();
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
        _lastTrackedHeaderLang = string.Empty;
        _lastFooterLang = string.Empty;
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
            _hoverService.HideImmediate();
            UpdateCollapsedSummaryText(_latestSnapshot);
        }
        else if (_latestSnapshot is not null)
        {
            if (_latestSnapshot.IsPartialSnapshot)
                _engine.RequestRecompute();
            else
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
            if (_settingsWindow.IsVisible) _settingsWindow.UpdateSnapshot(snap);
            if (_guideWindow.IsVisible) _guideWindow.UpdateSnapshot(snap);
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

            if (_settingsWindow.IsVisible) _settingsWindow.UpdateSnapshot(snap);
            if (_guideWindow.IsVisible) _guideWindow.UpdateSnapshot(snap);
            if (miniMapActive) _miniMapWindow!.Update(snap);
            return;
        }

        if (snap.State != TrackerConnectionState.Connected)
            RenderNonConnectedState(snap, lang);
        else
            RenderConnectedState(snap, lang);

        if (_settingsWindow.IsVisible) _settingsWindow.UpdateSnapshot(snap);
        if (_guideWindow.IsVisible) _guideWindow.UpdateSnapshot(snap);

        if (miniMapActive) _miniMapWindow!.Update(snap);
    }

    private void OnCacheUpdatedForMain(CacheUpdateEvent ev)
    {
        if (_isClosing) return;
        if (ev.Kind == CacheDataKind.Wiki) return;
        if (ev.Kind == CacheDataKind.Bis &&
            Volatile.Read(ref _latestSnapshot) is { State: TrackerConnectionState.Connected } s &&
            !string.IsNullOrEmpty(ev.ZoneKey) &&
            !string.Equals(ev.ZoneKey, s.CanonicalZoneKey, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (_isClosing) return;
            _cacheVersion++;
            _guideRefreshTimer.Stop();
            _guideRefreshTimer.Start();
        });
    }

    private void UpdateGuideButtonsText()
    {
        string lang = _settings.Language;
        var entries = _latestSnapshot?.ActiveTrackEntries ?? _engine.GetCurrentTrackEntries();
        int epicTracked = CountAnnotatedEntries(entries, TrackAnnotationKind.Epic);
        int raceTracked = CountAnnotatedEntries(entries, TrackAnnotationKind.Race);
        int bisTracked = CountAnnotatedEntries(entries, TrackAnnotationKind.BiS);

        bool connected = _latestSnapshot is { State: TrackerConnectionState.Connected } &&
                         !string.IsNullOrWhiteSpace(_latestSnapshot.CanonicalZoneKey);
        string zoneKey = connected ? _latestSnapshot!.CanonicalZoneKey : string.Empty;
        var memoKey = (
            connected,
            zoneKey,
            _cacheVersion,
            _settings.BisEra,
            _settings.BisOnlyGlobalTop,
            _settings.BackgroundCacheEnabled,
            epicTracked,
            raceTracked,
            bisTracked,
            lang,
            _themeVersion);
        if (_lastGuideButtonsMemo is { } prev && prev == memoKey)
            return;
        _lastGuideButtonsMemo = memoKey;

        string epicBase = Strings.Get("BtnEpic", lang);
        string raceBase = Strings.Get("BtnRace", lang);
        string bisBase = Strings.Get("BtnBis", lang);

        if (!connected)
        {
            ApplyGuideButtonAppearance(BtnGuideEpic, IconBtnEpic, LblBtnEpic, epicBase, _accentBrush, _accentSoftBrush, Strings.Get("TipGuideEpic", lang), hasData: true, isConnectedZone: false);
            ApplyGuideButtonAppearance(BtnGuideRace, IconBtnRace, LblBtnRace, raceBase, _goodBrush, _goodSoftBrush, Strings.Get("TipGuideRace", lang), hasData: true, isConnectedZone: false);
            ApplyGuideButtonAppearance(BtnGuideBis, IconBtnBis, LblBtnBis, bisBase, _infoBrush, _infoSoftBrush, Strings.Get("TipGuideBis", lang), hasData: true, isConnectedZone: false);
            return;
        }

        var era = _settings.BisEra == "classic50" ? BisEraMode.Classic50 : BisEraMode.Kunark55;
        var avail = _cacheStore.GetZoneAvailability(zoneKey, era, _settings.BisOnlyGlobalTop);

        UpdateSingleGuideButton(
            BtnGuideEpic, IconBtnEpic, LblBtnEpic, epicBase, avail.EpicCount, epicTracked,
            isSyncingZone: false, _accentBrush, _accentSoftBrush, lang);
        UpdateSingleGuideButton(
            BtnGuideRace, IconBtnRace, LblBtnRace, raceBase, avail.RaceCount, raceTracked,
            isSyncingZone: false, _goodBrush, _goodSoftBrush, lang);
        UpdateSingleGuideButton(
            BtnGuideBis, IconBtnBis, LblBtnBis, bisBase, avail.BisCount, bisTracked,
            isSyncingZone: !avail.HasZoneBisCache && avail.BisCount == 0 && _settings.BackgroundCacheEnabled,
            _infoBrush, _infoSoftBrush, lang);
    }

    private void UpdateSingleGuideButton(
        Button btn,
        System.Windows.Shapes.Path icon,
        TextBlock label,
        string baseName,
        int available,
        int tracked,
        bool isSyncingZone,
        Brush categoryBrush,
        Brush categorySoftBrush,
        string lang)
    {
        string text;
        if (available > 0 && tracked > 0)
            text = $"{baseName} ({available} · ★{tracked})";
        else if (available > 0)
            text = $"{baseName} ({available})";
        else if (tracked > 0)
            text = $"{baseName} (★{tracked})";
        else
            text = baseName;

        string tooltip;
        if (tracked > 0)
            tooltip = string.Format(Strings.Get("TipGuideHasDataTrackedFmt", lang), baseName, available, tracked);
        else if (available > 0)
            tooltip = string.Format(Strings.Get("TipGuideHasDataFmt", lang), baseName, available);
        else if (isSyncingZone)
            tooltip = string.Format(Strings.Get("TipGuideSyncingFmt", lang), baseName);
        else
            tooltip = string.Format(Strings.Get("TipGuideNoDataFmt", lang), baseName);

        bool active = available > 0 || tracked > 0;
        ApplyGuideButtonAppearance(btn, icon, label, text, categoryBrush, categorySoftBrush, tooltip, active, isConnectedZone: true);
    }

    private void ApplyGuideButtonAppearance(
        Button btn,
        System.Windows.Shapes.Path icon,
        TextBlock label,
        string text,
        Brush categoryBrush,
        Brush categorySoftBrush,
        string tooltip,
        bool hasData,
        bool isConnectedZone)
    {
        UiHelpers.SetTextIfChanged(label, text);
        if (!Equals(btn.ToolTip, tooltip))
            btn.ToolTip = tooltip;

        if (!isConnectedZone)
        {
            btn.Background = _cardBgBrush;
            btn.BorderBrush = _borderBrush;
            icon.Stroke = categoryBrush;
            label.Foreground = _primaryBrush;
            btn.Opacity = 1.0;
            return;
        }

        if (hasData)
        {
            btn.Background = categorySoftBrush;
            btn.BorderBrush = categoryBrush;
            icon.Stroke = categoryBrush;
            label.Foreground = _primaryBrush;
            btn.Opacity = 1.0;
        }
        else
        {
            btn.Background = Brushes.Transparent;
            btn.BorderBrush = _dividerBrush;
            icon.Stroke = _mutedBrush;
            label.Foreground = _mutedBrush;
            btn.Opacity = 0.50;
        }
    }

    private static int CountAnnotatedEntries(IReadOnlyList<TrackEntry> entries, TrackAnnotationKind kind)
    {
        int n = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            var anns = entries[i].Annotations;
            if (anns is not { Count: > 0 }) continue;
            for (int j = 0; j < anns.Count; j++)
            {
                if (anns[j].Kind == kind)
                {
                    n++;
                    break;
                }
            }
        }
        return n;
    }

    private void RenderMultiClientSelector(TrackerUiSnapshot snap)
    {
        if (snap.Clients.Count > 1)
        {
            UiHelpers.SetVisibilityIfChanged(ClientCombo, Visibility.Visible);
            bool listChanged = snap.Clients.Count != _lastClientPids.Length;
            if (!listChanged)
            {
                for (int i = 0; i < snap.Clients.Count; i++)
                {
                    if (snap.Clients[i].Pid != _lastClientPids[i])
                    {
                        listChanged = true;
                        break;
                    }
                }
            }
            int? selectedPid = (ClientCombo.SelectedItem as GameProcessInfo)?.Pid;
            if (listChanged || selectedPid != snap.SelectedPid)
            {
                _syncingControls = true;
                try
                {
                    if (listChanged)
                    {
                        var pids = new int[snap.Clients.Count];
                        for (int i = 0; i < snap.Clients.Count; i++)
                            pids[i] = snap.Clients[i].Pid;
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
            (vm, entry) => vm.UpdateFromPrefix(
                waitingPrefix,
                entry.DisplayTag,
                tipUntrack,
                entry.FormatNoteSummary(1),
                entry.PrimaryWikiTitle ?? entry.Label,
                entry.Annotations));
        UpdateGuideButtonsText();

        bool hasPending = _missingItems.Count > 0;
        UiHelpers.SetVisibilityIfChanged(TrackedCard, hasPending ? Visibility.Visible : Visibility.Collapsed);
        UpdateTrackedHeaderText(0, _missingItems.Count, lang);

        if (_spawnItems.Count > 0) _spawnItems.Clear();
        UiHelpers.SetVisibilityIfChanged(EmptyListPanel, Visibility.Collapsed);
        UpdateFooterCountText(0, 0, lang);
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
        if (snap.Level != _lastCharLevel || !string.Equals(snap.CharacterName, _lastCharName, StringComparison.Ordinal))
        {
            _lastCharLevel = snap.Level;
            _lastCharName = snap.CharacterName;
            string charInfo = snap.Level > 0
                ? (string.IsNullOrEmpty(snap.CharacterName) ? $"Lv{snap.Level}" : $"{snap.CharacterName}  Lv{snap.Level}")
                : (string.IsNullOrEmpty(snap.CharacterName) ? "—" : snap.CharacterName);
            UiHelpers.SetTextIfChanged(CharInfoText, charInfo);
        }
        UiHelpers.SetTextIfChanged(LocText, snap.LocText);
        bool isFallback = string.Equals(snap.OffsetSource, "runtime-fallback", StringComparison.OrdinalIgnoreCase);
        UiHelpers.SetVisibilityIfChanged(DegradedText, isFallback ? Visibility.Visible : Visibility.Collapsed);

        UpdateVitalBar(HpPctText, HpBarFill, snap.HpRatio, snap.Hp, snap.HpMax, ref _hpBarMemo);
        UpdateVitalBar(MpPctText, MpBarFill, snap.ManaRatio, snap.Mana, snap.ManaMax, ref _mpBarMemo);

        string tipCopyHit = Strings.Get("TipCopyHitLoc", lang);
        string tipUntrack = Strings.Get("TipUntrack", lang);
        _noteBySpawnId.Clear();
        CollectionReconciler.Sync(
            _hitItems,
            snap.Hits,
            vm => vm.SpawnId,
            h => h.SpawnId,
            id => new TrackedHitVm(id),
            (vm, hit) =>
            {
                string note = TrackEntry.FormatNoteSummary(hit.Annotations, 2);
                string? wikiTitle = TrackEntry.GetPrimaryWikiTitle(hit.Annotations) ?? hit.DisplayName;
                if (note.Length > 0 || hit.Annotations is { Count: > 0 })
                    _noteBySpawnId[hit.SpawnId] = (note, wikiTitle, hit.Annotations);
                vm.UpdateFromHitWithRule(hit, _settings.NameMode, lang, tipCopyHit, tipUntrack, note, wikiTitle);
            });

        string waitingPrefix = Strings.Get("WaitingSpawn", lang);
        CollectionReconciler.Sync(
            _missingItems,
            snap.MissingTrackedEntries,
            vm => vm.EntryKey,
            entry => entry.NormalizedKey,
            key => new MissingTrackedVm(key),
            (vm, entry) => vm.UpdateFromPrefix(
                waitingPrefix,
                entry.DisplayTag,
                tipUntrack,
                entry.FormatNoteSummary(1),
                entry.PrimaryWikiTitle ?? entry.Label,
                entry.Annotations));

        UpdateGuideButtonsText();
        bool hasTracked = _hitItems.Count > 0 || _missingItems.Count > 0;
        UiHelpers.SetVisibilityIfChanged(TrackedCard, hasTracked ? Visibility.Visible : Visibility.Collapsed);
        UpdateTrackedHeaderText(_hitItems.Count, _hitItems.Count + _missingItems.Count, lang);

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
                    if (followed && _noteBySpawnId.Count > 0 && _noteBySpawnId.TryGetValue(row.SpawnId, out var info))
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
            UpdateFooterCountText(snap.Rows.Count, snap.TotalLivingCount, lang);
        }
    }

    private void UpdateTrackedHeaderText(int hitCount, int totalCount, string lang)
    {
        if (hitCount == _lastTrackedHeaderHits && totalCount == _lastTrackedHeaderMissing &&
            string.Equals(lang, _lastTrackedHeaderLang, StringComparison.Ordinal))
            return;
        _lastTrackedHeaderHits = hitCount;
        _lastTrackedHeaderMissing = totalCount;
        _lastTrackedHeaderLang = lang;
        UiHelpers.SetTextIfChanged(TrackedHeaderText, $"{Strings.Get("TrackedHeader", lang)} ({hitCount}/{totalCount})");
    }

    private void UpdateFooterCountText(int listed, int total, string lang)
    {
        if (listed == _lastFooterListed && total == _lastFooterTotal &&
            string.Equals(lang, _lastFooterLang, StringComparison.Ordinal))
            return;
        _lastFooterListed = listed;
        _lastFooterTotal = total;
        _lastFooterLang = lang;
        UiHelpers.SetTextIfChanged(FooterCountText, string.Format(Strings.Get("FooterCountFmt", lang), listed, total));
    }

    private static void UpdateVitalBar(
        TextBlock text,
        Border fill,
        double? ratio,
        int cur,
        int max,
        ref (double? Ratio, int Cur, int Max, double Width) memo)
    {
        if (ratio is null || max <= 0)
        {
            if (memo.Ratio is not null || memo.Max != 0 || memo.Width != 0)
            {
                memo = (null, 0, 0, 0);
                UiHelpers.SetTextIfChanged(text, "—");
                if (text.ToolTip is not null) text.ToolTip = null;
                if (fill.Width != 0) fill.Width = 0;
            }
            return;
        }
        double clamped = Math.Clamp(ratio.Value, 0.0, 1.0);
        double parentWidth = fill.Parent is Border b && b.ActualWidth > 0 ? b.ActualWidth : 90;
        double targetWidth = Math.Round(parentWidth * clamped, 1);
        if (memo.Cur == cur && memo.Max == max &&
            memo.Ratio is double prevRatio && Math.Abs(prevRatio - clamped) < 1e-4 &&
            Math.Abs(memo.Width - targetWidth) < 0.5)
        {
            return;
        }
        memo = (clamped, cur, max, targetWidth);
        UiHelpers.SetTextIfChanged(text, $"{Math.Round(clamped * 100):0}%");
        string tip = $"{cur} / {max}";
        if (!Equals(text.ToolTip, tip))
            text.ToolTip = tip;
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
            _miniMapWindow.ShowNear(this, ChildPopups());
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
            _settingsWindow.ShowNear(this, ChildPopups());
        }
    }

    private void BtnDonate_Click(object sender, RoutedEventArgs e)
    {
        if (_donateWindow.IsVisible)
            _donateWindow.Hide();
        else
            _donateWindow.ShowNear(this, ChildPopups());
    }

    private void BtnGuideEpic_Click(object sender, RoutedEventArgs e)
    {
        _guideWindow.UpdateSnapshot(_latestSnapshot);
        _guideWindow.OpenTab(GuideTabKind.Epic, this, ChildPopups());
    }

    private void BtnGuideRace_Click(object sender, RoutedEventArgs e)
    {
        _guideWindow.UpdateSnapshot(_latestSnapshot);
        _guideWindow.OpenTab(GuideTabKind.Race, this, ChildPopups());
    }

    private void BtnGuideBis_Click(object sender, RoutedEventArgs e)
    {
        _guideWindow.UpdateSnapshot(_latestSnapshot);
        _guideWindow.OpenTab(GuideTabKind.BiS, this, ChildPopups());
    }

    private void BtnOpenWiki_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: string title } && !string.IsNullOrWhiteSpace(title))
            WikiLauncher.OpenTitle(title);
    }

    private void SpawnListItem_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is ListViewItem { Content: SpawnItemVm vm } item && vm.Row is not null)
        {
            var r = vm.Row;
            var live = new LiveSpawnContext(
                r.DisplayName, r.InternalName, r.Kind, r.SpawnId, r.Level, r.HpPercent,
                r.Y, r.X, r.Z, r.Distance, vm.DirectionText);
            _hoverService.ScheduleSpawnHover(item, live, vm.WikiTitle, vm.ActiveAnnotations, _latestSnapshot?.EffectiveZoneName);
        }
    }

    private void SpawnList_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (Math.Abs(e.VerticalChange) > 0.1 || Math.Abs(e.HorizontalChange) > 0.1)
            _hoverService.HideImmediate();
    }

    private void TrackedHitName_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TrackedHitVm vm } el)
        {
            _hoverService.ScheduleNpcHover(
                el,
                vm.RawName,
                vm.WikiTitle,
                vm.ActiveAnnotations,
                _latestSnapshot?.EffectiveZoneName,
                vm.LiveContext);
        }
    }

    private void MissingTracked_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MissingTrackedVm vm } el && !string.IsNullOrWhiteSpace(vm.WikiTitle))
            _hoverService.ScheduleNpcHover(el, vm.WikiTitle, vm.WikiTitle, vm.ActiveAnnotations, _latestSnapshot?.EffectiveZoneName);
    }

    private void EntityName_MouseLeave(object sender, MouseEventArgs e) => _hoverService.CancelOrScheduleClose();

    private void SpawnList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject dep ||
            ItemsControl.ContainerFromElement(SpawnList, dep) is not ListViewItem { Content: SpawnItemVm vm } item ||
            vm.Row is null)
        {
            e.Handled = true;
            return;
        }
        item.IsSelected = true;
        MenuRowWiki.Visibility = vm.Row.Kind == SpawnKind.Mob ? Visibility.Visible : Visibility.Collapsed;
    }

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
            ClipboardHelper.TrySetText($"/way {vm.Row.Y:F2}, {vm.Row.X:F2}, {vm.Row.Z:F2}"))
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
            ClipboardHelper.TrySetText($"/way {s.LocText}"))
        {
            ShowCopiedToast();
        }
    }

    private void BtnCopyHitLoc_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string loc } && !string.IsNullOrWhiteSpace(loc))
        {
            string cmd = loc.StartsWith("/way", StringComparison.OrdinalIgnoreCase) ? loc : $"/way {loc}";
            if (ClipboardHelper.TrySetText(cmd))
                ShowCopiedToast();
        }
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
            ApplyZonePresets();
        else
            Dispatcher.BeginInvoke(ApplyZonePresets);
    }

    private void ApplyZonePresets()
    {
        if (_isClosing) return;
        _settings = _settings with { ZoneTrackPresets = _engine.CurrentSettings.ZoneTrackPresets };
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
            _engine.AddTrackedNames(text, TrackMatchMode.Contains);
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
        SyncControlsFromSettings(forceInputs: true);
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

    private void SpawnList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject dep) return;
        if (UiHelpers.HasAncestor<ButtonBase>(dep) ||
            UiHelpers.HasAncestor<GridViewColumnHeader>(dep) ||
            UiHelpers.HasAncestor<Thumb>(dep) ||
            UiHelpers.HasAncestor<ScrollBar>(dep))
            return;

        var item = ItemsControl.ContainerFromElement(SpawnList, dep) as ListViewItem;
        if (item?.Content is SpawnItemVm vm && vm.Row is not null)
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

        if (!_smokeTestMode)
        {
            Task? inFlightSave;
            lock (_settingsSaveLock)
            {
                _pendingSaveSnapshot = null;
                inFlightSave = _activeSaveTask;
            }
            if (inFlightSave is not null)
            {
                try { inFlightSave.Wait(1000); }
                catch { }
            }
            if (_settingsDirty)
            {
                _settingsDirty = false;
                try { _settingsStore.Save(_settings); }
                catch (Exception ex) { Program.WriteErrorLog(ex); }
            }
        }
        if (_columnsCollectionChangedHandler is not null)
            ((INotifyCollectionChanged)SpawnGridView.Columns).CollectionChanged -= _columnsCollectionChangedHandler;
        if (_columnWidthDesc is not null && _columnWidthChangedHandler is not null)
        {
            foreach (var col in _columnsByKey.Values)
                _columnWidthDesc.RemoveValueChanged(col, _columnWidthChangedHandler);
        }
        _guideRefreshTimer.Stop();
        _cacheStore.CacheUpdatedDetailed -= OnCacheUpdatedForMain;
        _hoverService.Dispose();
        _settingsWindow.ForceClose();
        _guideWindow.ForceClose();
        _donateWindow.ForceClose();
        _miniMapWindow?.ForceClose();
        _tray?.Dispose();
        try { _updateCheckCts.Cancel(); }
        catch (ObjectDisposedException) { }
        _updateCheckCts.Dispose();
        _updateService.Dispose();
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
            UpdateQuickTrackSearchButton();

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
        _cacheVersion++;
        RenderSnapshot(snapshot);
        UpdateLayout();
        if (!collapsed && snapshot.State == TrackerConnectionState.Connected)
        {
            UpdateVitalBar(HpPctText, HpBarFill, snapshot.HpRatio, snapshot.Hp, snapshot.HpMax, ref _hpBarMemo);
            UpdateVitalBar(MpPctText, MpBarFill, snapshot.ManaRatio, snapshot.Mana, snapshot.ManaMax, ref _mpBarMemo);
            UpdateLayout();
        }
    }
}
