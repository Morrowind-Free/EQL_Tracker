using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EQLTracker.App.Platform;
using EQLTracker.App.UI.Controls;
using EQLTracker.App.UI.ViewModels;
using EQLTracker.Core.Config;
using EQLTracker.Core.Data;
using EQLTracker.Core.Localization;
using EQLTracker.Core.Tracking;

namespace EQLTracker.App.UI.Windows;

public enum GuideTabKind
{
    Epic = 0,
    Race = 1,
    BiS = 2,
}

public sealed record GuideBadgeVm(string Text, Brush Bg, Brush Fg);

public enum GuideChipAction
{
    WikiItem = 0,
    CopyLoc = 1,
    CopySay = 2,
    TrackPh = 3,
    TrackNpc = 4,
}

public sealed class GuideChipVm(
    string displayText,
    string? tooltipText,
    GuideChipAction action,
    string payload,
    string? wikiTitle,
    string zoneName,
    string? tagPrefix = null,
    string? stepId = null) : ObservableItem
{
    private string _displayText = displayText;

    public string DisplayText { get => _displayText; set => SetField(ref _displayText, value); }
    public string? TooltipText { get; } = tooltipText;
    public GuideChipAction Action { get; } = action;
    public string Payload { get; } = payload;
    public string? WikiTitle { get; } = wikiTitle;
    public string ZoneName { get; } = zoneName;
    public string? TagPrefix { get; } = tagPrefix;
    public string? StepId { get; } = stepId;
}

public sealed class GuideCardVm(
    string title,
    string? wikiTitle,
    bool titleIsItem,
    string zoneName,
    bool trackable,
    bool isChecked,
    string trackLabel,
    TrackMatchMode matchMode,
    TrackAnnotation? annotation,
    string sourceId,
    string summary,
    string note,
    string secondaryPrefix,
    string secondaryTitle,
    string? secondaryWikiTitle,
    IReadOnlyList<GuideBadgeVm> badges,
    IReadOnlyList<GuideChipVm> chips,
    Brush cardBg,
    Brush cardBorder,
    Thickness cardBorderThickness) : ObservableItem
{
    private bool _isChecked = isChecked;
    private Brush _cardBg = cardBg;
    private Brush _cardBorder = cardBorder;
    private Thickness _cardBorderThickness = cardBorderThickness;

    public string Title { get; } = title;
    public string? WikiTitle { get; } = wikiTitle;
    public bool TitleIsItem { get; } = titleIsItem;
    public string ZoneName { get; } = zoneName;
    public bool Trackable { get; } = trackable;
    public bool IsChecked { get => _isChecked; private set => SetField(ref _isChecked, value); }
    public string TrackLabel { get; } = trackLabel;
    public TrackMatchMode MatchMode { get; } = matchMode;
    public TrackAnnotation? Annotation { get; } = annotation;
    public string SourceId { get; } = sourceId;
    public string Summary { get; } = summary;
    public string Note { get; } = note;
    public string SecondaryPrefix { get; } = secondaryPrefix;
    public string SecondaryTitle { get; } = secondaryTitle;
    public string? SecondaryWikiTitle { get; } = secondaryWikiTitle;
    public IReadOnlyList<GuideBadgeVm> Badges { get; } = badges;
    public IReadOnlyList<GuideChipVm> Chips { get; } = chips;
    public Brush CardBg { get => _cardBg; private set => SetField(ref _cardBg, value); }
    public Brush CardBorder { get => _cardBorder; private set => SetField(ref _cardBorder, value); }
    public Thickness CardBorderThickness { get => _cardBorderThickness; private set => SetField(ref _cardBorderThickness, value); }

    public Visibility CheckBoxVisibility => Trackable ? Visibility.Visible : Visibility.Collapsed;
    public Visibility WikiBtnVisibility => !string.IsNullOrWhiteSpace(WikiTitle) ? Visibility.Visible : Visibility.Collapsed;
    public Cursor TitleCursor => !string.IsNullOrWhiteSpace(WikiTitle) ? Cursors.Hand : Cursors.Arrow;
    public Visibility SecondaryVisibility => string.IsNullOrEmpty(SecondaryTitle) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility SummaryVisibility => string.IsNullOrEmpty(Summary) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility NoteVisibility => string.IsNullOrEmpty(Note) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility ChipsVisibility => Chips.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Thickness BodyMargin => new(Trackable ? 22 : 0, 3, 0, 0);
    public Thickness SubBodyMargin => new(Trackable ? 22 : 0, 2, 0, 0);
    public Thickness ChipsMargin => new(Trackable ? 22 : 0, 4, 0, 0);

    public void SetCheckedState(bool checkedState, Brush bg, Brush border, Thickness borderThickness)
    {
        IsChecked = checkedState;
        CardBg = bg;
        CardBorder = border;
        CardBorderThickness = borderThickness;
    }
}

public partial class GuideWindow : Window
{
    private static readonly string[] AllClassCodes = BisRankingEngine.AllClassCodes;

    private static readonly string[] BisSlots =
    [
        "ALL", "PRIMARY", "SECONDARY", "RANGE", "HEAD", "FACE", "EAR", "NECK",
        "SHOULDERS", "ARMS", "BACK", "WRIST", "HANDS", "FINGER", "CHEST", "WAIST",
        "LEGS", "FEET", "CHARM",
    ];

    private readonly GameDataCacheStore _cacheStore;
    private readonly GameDataSyncService _syncService;
    private readonly WikiHoverCardService _hoverService;
    private readonly bool _smokeTestMode;

    private IReadOnlyList<GuideCardVm> _cards = [];
    private readonly HashSet<string> _epicSelectedClasses = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _bisSelectedClasses = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _selectedRaces = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ToggleButton> _classButtons = [];
    private readonly List<ToggleButton> _raceButtons = [];
    private readonly DispatcherTimer _cacheDebounceTimer;
    private readonly DispatcherTimer _filterDebounceTimer;
    private readonly DispatcherTimer _syncHideTimer;
    private readonly DispatcherTimer _geometryTimer;

    private AppSettings _settings;
    private TrackerUiSnapshot? _latestSnapshot;
    private GuideTabKind _activeTab = GuideTabKind.Epic;
    private bool _bisGroupByMob = true;
    private string _lastAutoZoneKey = string.Empty;
    private bool _geometryDirty;
    private bool _syncing;
    private volatile bool _allowClose;

    private HashSet<string> ActiveSelectedClasses => _activeTab == GuideTabKind.BiS ? _bisSelectedClasses : _epicSelectedClasses;

    public event Action<AppSettings>? SettingsChanged;
    public event Action<string, TrackAnnotation, TrackMatchMode>? TrackTargetRequested;
    public event Action<string, string>? UntrackSourceRequested;
    public event Action<TrackAnnotationKind>? ClearTabTracksRequested;
    public event Action<string>? CopiedToastRequested;

    public GuideWindow(
        AppSettings settings,
        GameDataCacheStore cacheStore,
        GameDataSyncService syncService,
        WikiHoverCardService hoverService,
        bool smokeTestMode = false)
    {
        InitializeComponent();
        _settings = settings.Clamp();
        _cacheStore = cacheStore;
        _syncService = syncService;
        _hoverService = hoverService;
        _smokeTestMode = smokeTestMode;

        ResultsList.ItemsSource = _cards;
        OverlayFocusBehavior.Attach(this);

        InitClassSet(_epicSelectedClasses, _settings.GuideEpicSelectedClasses ?? _settings.GuideSelectedClasses);
        InitClassSet(_bisSelectedClasses, _settings.GuideBisSelectedClasses ?? _settings.GuideSelectedClasses);

        BuildFilterChips();

        _cacheDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _cacheDebounceTimer.Tick += (_, _) =>
        {
            _cacheDebounceTimer.Stop();
            if (IsVisible) RebuildResults();
        };

        _filterDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        _filterDebounceTimer.Tick += (_, _) =>
        {
            _filterDebounceTimer.Stop();
            if (IsVisible) RebuildResults();
        };

        _syncHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
        _syncHideTimer.Tick += (_, _) =>
        {
            _syncHideTimer.Stop();
            if (!_syncService.IsManualSyncRunning)
                SyncFeedbackPanel.Visibility = Visibility.Collapsed;
        };

        _geometryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _geometryTimer.Tick += (_, _) => FlushPendingGeometry();

        _cacheStore.CacheUpdatedDetailed += OnCacheUpdatedDetailed;
        _syncService.ProgressChanged += OnSyncProgressChanged;

        ApplyGeometry();
        ApplyLocalization();
        SyncTabAndFilterChrome();

        LocationChanged += (_, _) => ScheduleGeometrySave();
        SizeChanged += (_, _) => ScheduleGeometrySave();
        Closing += OnWindowClosing;
    }

    public void OpenTab(GuideTabKind tab, Window? owner = null, IEnumerable<Window>? otherOpenWindows = null)
    {
        _activeTab = tab;
        SyncTabAndFilterChrome();
        bool syncRunning = _syncService.IsManualSyncRunning;
        BtnSyncZone.IsEnabled = !syncRunning;
        BtnSyncZone.Content = Strings.Get(syncRunning ? "BtnSyncingShort" : "BtnSyncZoneShort", _settings.Language);
        if (!IsVisible)
        {
            _syncing = true;
            try
            {
                if (_settings.GuideWindowLeft is double l && _settings.GuideWindowTop is double t && UiHelpers.IsOnAnyScreen(l, t))
                {
                    Left = l;
                    Top = t;
                }
                else if (!UiHelpers.IsOnAnyScreen(Left, Top) && owner is not null)
                {
                    UiHelpers.PlaceWindowWithoutOverlap(this, owner, otherOpenWindows);
                }
                else if (double.IsNaN(Left) || double.IsNaN(Top))
                {
                    if (owner is not null)
                        UiHelpers.PlaceWindowWithoutOverlap(this, owner, otherOpenWindows);
                }
            }
            finally
            {
                _syncing = false;
            }
        }
        OverlayFocusBehavior.SafeShow(this);
        RebuildResults();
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
            SaveGeometry();
        }
    }

    public void ApplySettingsExternal(AppSettings settings)
    {
        var prev = _settings;
        _settings = settings.Clamp();
        Topmost = _settings.Topmost;

        bool langChanged = !string.Equals(prev.Language, _settings.Language, StringComparison.Ordinal);
        bool themeChanged = !string.Equals(prev.Theme, _settings.Theme, StringComparison.Ordinal) ||
                            !string.Equals(prev.AccentColor, _settings.AccentColor, StringComparison.OrdinalIgnoreCase);
        bool bisChanged = !string.Equals(prev.BisEra, _settings.BisEra, StringComparison.Ordinal) ||
                          prev.BisOnlyGlobalTop != _settings.BisOnlyGlobalTop;

        if (langChanged)
            ApplyLocalization();
        if (langChanged || bisChanged)
            SyncTabAndFilterChrome();
        if (IsVisible && (langChanged || themeChanged || bisChanged))
            RebuildResults();
    }

    public void UpdateSnapshot(TrackerUiSnapshot? snap)
    {
        string prevZoneKey = _lastAutoZoneKey;
        var prevEntries = GetActiveTrackEntries();
        _latestSnapshot = snap;
        var nextEntries = GetActiveTrackEntries();

        if (snap is { State: TrackerConnectionState.Connected })
        {
            string zoneKey = snap.ActivePresetZoneKey;
            if (!string.Equals(zoneKey, prevZoneKey, StringComparison.OrdinalIgnoreCase))
            {
                _lastAutoZoneKey = zoneKey;
                if (IsVisible)
                {
                    SyncTabAndFilterChrome();
                    RebuildResults();
                }
                return;
            }

            if (IsVisible)
            {
                if (!EntriesEqual(prevEntries, nextEntries))
                    RefreshTrackStateInPlace();
                else
                    UpdateZoneHeader();
            }
        }
        else
        {
            _lastAutoZoneKey = string.Empty;
            if (IsVisible && (prevZoneKey.Length > 0 || !EntriesEqual(prevEntries, nextEntries)))
                RefreshTrackStateInPlace();
            else if (IsVisible)
                UpdateZoneHeader();
        }
    }

    private IReadOnlyList<TrackEntry> GetActiveTrackEntries() =>
        _latestSnapshot is { State: TrackerConnectionState.Connected } conn
            ? (conn.ActiveTrackEntries ?? [])
            : (_latestSnapshot?.MissingTrackedEntries ?? []);

    public void ForceClose()
    {
        _allowClose = true;
        _cacheDebounceTimer.Stop();
        _filterDebounceTimer.Stop();
        _syncHideTimer.Stop();
        _geometryTimer.Stop();
        _cacheStore.CacheUpdatedDetailed -= OnCacheUpdatedDetailed;
        _syncService.ProgressChanged -= OnSyncProgressChanged;
        Close();
    }

    private static void InitClassSet(HashSet<string> target, IReadOnlyList<string>? savedClasses)
    {
        target.Clear();
        if (savedClasses is not null)
        {
            foreach (string c in savedClasses)
            {
                if (AllClassCodes.Contains(c, StringComparer.OrdinalIgnoreCase))
                    target.Add(c.ToUpperInvariant());
            }
        }
        else
        {
            foreach (string c in AllClassCodes)
                target.Add(c);
        }
    }

    private void PersistFilterSelections()
    {
        var savedEpicClasses = _epicSelectedClasses.Count == AllClassCodes.Length
            ? null
            : AllClassCodes.Where(c => _epicSelectedClasses.Contains(c)).ToArray();

        var savedBisClasses = _bisSelectedClasses.Count == AllClassCodes.Length
            ? null
            : AllClassCodes.Where(c => _bisSelectedClasses.Contains(c)).ToArray();

        var allRaces = RaceQuestParser.GetKnownRaceSlugs();
        var savedRaces = _selectedRaces.Count == allRaces.Count
            ? null
            : allRaces.Select(r => r.Slug).Where(s => _selectedRaces.Contains(s)).ToArray();

        _settings = _settings with
        {
            GuideSelectedClasses = null,
            GuideEpicSelectedClasses = savedEpicClasses,
            GuideBisSelectedClasses = savedBisClasses,
            GuideSelectedRaces = savedRaces,
        };
        SettingsChanged?.Invoke(_settings);
    }

    private void BuildFilterChips()
    {
        ClassChipsPanel.Children.Clear();
        _classButtons.Clear();
        foreach (string cls in AllClassCodes)
        {
            var btn = new ToggleButton
            {
                Style = (Style)FindResource("PillToggle"),
                Content = cls,
                Tag = cls,
                Width = 42,
                Height = 20,
                Padding = new Thickness(0),
                FontSize = 10,
                Margin = new Thickness(0, 0, 3, 3),
                IsChecked = ActiveSelectedClasses.Contains(cls),
            };
            btn.Click += (_, _) =>
            {
                var set = ActiveSelectedClasses;
                if (btn.IsChecked == true) set.Add(cls);
                else set.Remove(cls);
                PersistFilterSelections();
                RebuildResults();
            };
            ClassChipsPanel.Children.Add(btn);
            _classButtons.Add(btn);
        }

        RaceChipsPanel.Children.Clear();
        _raceButtons.Clear();
        var knownRaces = RaceQuestParser.GetKnownRaceSlugs();
        var knownRaceSet = new HashSet<string>(knownRaces.Select(r => r.Slug), StringComparer.OrdinalIgnoreCase);
        if (_settings.GuideSelectedRaces is { } savedRaces)
        {
            foreach (string slug in savedRaces)
            {
                if (knownRaceSet.Contains(slug))
                    _selectedRaces.Add(slug);
            }
        }
        else
        {
            foreach (var (slug, _) in knownRaces)
                _selectedRaces.Add(slug);
        }

        foreach (var (slug, name) in knownRaces)
        {
            var btn = new ToggleButton
            {
                Style = (Style)FindResource("PillToggle"),
                Content = ShortRaceLabel(name),
                ToolTip = name,
                Tag = slug,
                Height = 20,
                Padding = new Thickness(6, 0, 6, 0),
                FontSize = 10,
                Margin = new Thickness(0, 0, 3, 3),
                IsChecked = _selectedRaces.Contains(slug),
            };
            btn.Click += (_, _) =>
            {
                if (btn.IsChecked == true) _selectedRaces.Add(slug);
                else _selectedRaces.Remove(slug);
                PersistFilterSelections();
                RebuildResults();
            };
            RaceChipsPanel.Children.Add(btn);
            _raceButtons.Add(btn);
        }

        SlotCombo.ItemsSource = BisSlots;
        SlotCombo.SelectedIndex = 0;
    }

    private static string ShortRaceLabel(string name) => name switch
    {
        "Human / Half Elf (Freeport)" => "Human (FP)",
        "Human / Half Elf (Qeynos)" => "Human (Qey)",
        "Wood Elf / Half Elf" => "Wood Elf",
        _ => name,
    };

    private void ApplyGeometry()
    {
        Width = _settings.GuideWindowWidth;
        Height = _settings.GuideWindowHeight;
        Topmost = _settings.Topmost;
        if (_settings.GuideWindowLeft is double l && _settings.GuideWindowTop is double t && UiHelpers.IsOnAnyScreen(l, t))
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
        SaveGeometry();
    }

    private void SaveGeometry()
    {
        if (!IsLoaded || _syncing) return;
        _settings = _settings with
        {
            GuideWindowLeft = Left,
            GuideWindowTop = Top,
            GuideWindowWidth = Width,
            GuideWindowHeight = Height,
        };
        SettingsChanged?.Invoke(_settings);
    }

    private void ApplyLocalization()
    {
        string lang = _settings.Language;
        Title = Strings.Get("GuideTitle", lang);
        TabEpic.Content = Strings.Get("BtnEpic", lang);
        TabRace.Content = Strings.Get("BtnRace", lang);
        TabBis.Content = Strings.Get("BtnBis", lang);
        BtnSyncZone.Content = Strings.Get(_syncService.IsManualSyncRunning ? "BtnSyncingShort" : "BtnSyncZoneShort", lang);
        BtnClearTab.Content = Strings.Get("BtnClearTab", lang);
        ChkAllZones.Content = Strings.Get("ChkAllZones", lang);
        FilterPlaceholder.Text = Strings.Get("GuideFilterPlaceholder", lang);
        BtnBisGroupMode.Content = Strings.Get(_bisGroupByMob ? "BisGroupByMob" : "BisListByItem", lang);
        LblEpicAtlas.Text = Strings.Get("BtnEpicAtlas", lang);
        BtnEpicAtlas.ToolTip = Strings.Get("TipEpicAtlas", lang);
        BtnEraKunark.Content = Strings.Get("BisEraKunark55", lang);
        BtnEraClassic.Content = Strings.Get("BisEraClassic50", lang);
        ChkBisOnly.Content = Strings.Get("BisOnlyGlobalTop", lang);
        LblClassFilter.Text = Strings.Get("LblClassFilter", lang);
        BtnClassAll.Content = Strings.Get("BtnSelectAll", lang);
        BtnClassNone.Content = Strings.Get("BtnSelectNone", lang);
        LblRaceFilter.Text = Strings.Get("LblRaceFilter", lang);
        BtnRaceAll.Content = Strings.Get("BtnSelectAll", lang);
        BtnRaceNone.Content = Strings.Get("BtnSelectNone", lang);
        LblSlotFilter.Text = Strings.Get("LblSlotFilter", lang);
        BtnClose.ToolTip = Strings.Get("TipCloseWindow", lang);
        ResizeThumb.ToolTip = Strings.Get("TipResize", lang);
        UpdateZoneHeader();
    }

    private void SyncTabAndFilterChrome()
    {
        _syncing = true;
        try
        {
            TabEpic.IsChecked = _activeTab == GuideTabKind.Epic;
            TabRace.IsChecked = _activeTab == GuideTabKind.Race;
            TabBis.IsChecked = _activeTab == GuideTabKind.BiS;

            BtnEraKunark.IsChecked = _settings.BisEra != "classic50";
            BtnEraClassic.IsChecked = _settings.BisEra == "classic50";
            ChkBisOnly.IsChecked = _settings.BisOnlyGlobalTop;

            ClassFilterPanel.Visibility = _activeTab is GuideTabKind.Epic or GuideTabKind.BiS ? Visibility.Visible : Visibility.Collapsed;
            RaceFilterPanel.Visibility = _activeTab == GuideTabKind.Race ? Visibility.Visible : Visibility.Collapsed;
            SlotFilterPanel.Visibility = _activeTab == GuideTabKind.BiS ? Visibility.Visible : Visibility.Collapsed;
            BisEraPanel.Visibility = _activeTab == GuideTabKind.BiS ? Visibility.Visible : Visibility.Collapsed;
            BtnBisGroupMode.Visibility = _activeTab == GuideTabKind.BiS ? Visibility.Visible : Visibility.Collapsed;
            BtnEpicAtlas.Visibility = _activeTab == GuideTabKind.Epic ? Visibility.Visible : Visibility.Collapsed;

            SyncClassChipChecks();
            UpdateZoneHeader();
        }
        finally
        {
            _syncing = false;
        }
    }

    private void SyncClassChipChecks()
    {
        var active = ActiveSelectedClasses;
        foreach (var btn in _classButtons)
        {
            if (btn.Tag is string cls)
                btn.IsChecked = active.Contains(cls);
        }
    }

    private void UpdateZoneHeader()
    {
        string lang = _settings.Language;
        if (_latestSnapshot is { State: TrackerConnectionState.Connected } snap)
        {
            string zName = string.IsNullOrEmpty(snap.CanonicalZoneName) ? snap.EffectiveZoneName : snap.CanonicalZoneName;
            ZoneTitleText.Text = snap.IsRaidInstance
                ? $"{zName} ({Strings.Get("InstanceRaid", lang)})"
                : zName;
        }
        else
        {
            ZoneTitleText.Text = Strings.Get("GuideNoZone", lang);
        }
    }

    private void OnCacheUpdatedDetailed(CacheUpdateEvent ev)
    {
        if (_allowClose) return;
        if (ev.Kind == CacheDataKind.Wiki || ev.Kind == CacheDataKind.ZoneIndex) return;

        Dispatcher.BeginInvoke(() =>
        {
            if (_allowClose || !IsVisible) return;
            if (ev.Kind == CacheDataKind.Epic && _activeTab != GuideTabKind.Epic) return;
            if (ev.Kind == CacheDataKind.Races && _activeTab != GuideTabKind.Race) return;
            if (ev.Kind == CacheDataKind.Bis)
            {
                if (_activeTab != GuideTabKind.BiS) return;
                bool allZones = (ChkAllZones.IsChecked ?? false) || _latestSnapshot is not { State: TrackerConnectionState.Connected };
                string currentZone = _latestSnapshot?.CanonicalZoneKey ?? string.Empty;
                if (!allZones && !string.Equals(ev.ZoneKey, currentZone, StringComparison.OrdinalIgnoreCase))
                    return;
            }

            _cacheDebounceTimer.Stop();
            _cacheDebounceTimer.Start();
        });
    }

    private void RebuildResults()
    {
        if (_smokeTestMode) return;

        string lang = _settings.Language;
        string query = FilterBox.Text.Trim();
        bool showAllZones = (ChkAllZones.IsChecked ?? false) || _latestSnapshot is not { State: TrackerConnectionState.Connected };
        string zoneKey = _latestSnapshot?.CanonicalZoneKey ?? string.Empty;

        var activeEntries = GetActiveTrackEntries();
        var activeSourceIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in activeEntries)
        {
            if (e.Annotations is null) continue;
            foreach (var ann in e.Annotations)
                activeSourceIds.Add(ann.SourceId);
        }

        var rowBg = UiHelpers.TryBrush("RowBgBrush", Colors.Transparent);
        var trackedBg = UiHelpers.TryBrush("RowTrackedBrush", Colors.Transparent);
        var divider = UiHelpers.TryBrush("DividerBrush", Colors.Gray);
        var accent = UiHelpers.TryBrush("AccentBrush", Colors.Gold);
        var accentSoft = UiHelpers.TryBrush("AccentSoftBrush", Color.FromArgb(40, 240, 184, 73));
        var warn = UiHelpers.TryBrush("WarnBrush", Colors.Orange);
        var warnSoft = UiHelpers.TryBrush("WarnSoftBrush", Color.FromArgb(36, 251, 191, 36));
        var cardBg = UiHelpers.TryBrush("CardBgBrush", Colors.Transparent);
        var muted = UiHelpers.TryBrush("TextMutedBrush", Colors.Gray);

        var built = _activeTab switch
        {
            GuideTabKind.Epic => BuildEpicVms(zoneKey, showAllZones, query, activeSourceIds, lang, rowBg, trackedBg, divider, accent, accentSoft, warn, warnSoft, cardBg, muted),
            GuideTabKind.Race => BuildRaceVms(zoneKey, showAllZones, query, activeSourceIds, lang, rowBg, trackedBg, divider, accent, accentSoft, cardBg, muted),
            _ => BuildBisVms(zoneKey, showAllZones, query, activeSourceIds, lang, rowBg, trackedBg, divider, accent, accentSoft, warn, warnSoft, cardBg, muted),
        };

        _cards = built;
        ResultsList.ItemsSource = built;

        EmptyStateText.Visibility = _cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyStateText.Text = _cards.Count == 0 ? ResolveEmptyMessage(lang) : string.Empty;
        FooterSummaryText.Text = string.Format(Strings.Get("GuideFooterCountFmt", lang), _cards.Count);
    }

    private void RefreshTrackStateInPlace()
    {
        if (_smokeTestMode) return;
        if (_cards.Count == 0)
        {
            UpdateZoneHeader();
            return;
        }

        var activeEntries = GetActiveTrackEntries();
        var activeSourceIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in activeEntries)
        {
            if (e.Annotations is null) continue;
            foreach (var ann in e.Annotations)
                activeSourceIds.Add(ann.SourceId);
        }

        var rowBg = UiHelpers.TryBrush("RowBgBrush", Colors.Transparent);
        var trackedBg = UiHelpers.TryBrush("RowTrackedBrush", Colors.Transparent);
        var divider = UiHelpers.TryBrush("DividerBrush", Colors.Gray);
        var accent = UiHelpers.TryBrush("AccentBrush", Colors.Gold);

        foreach (var card in _cards)
        {
            bool isChecked = activeSourceIds.Contains(card.SourceId);
            card.SetCheckedState(
                isChecked,
                isChecked ? trackedBg : rowBg,
                isChecked ? accent : divider,
                new Thickness(1));

            foreach (var chip in card.Chips)
            {
                if (chip.Action == GuideChipAction.TrackPh)
                {
                    string phSourceId = MakePhSourceId(chip.Payload, chip.WikiTitle);
                    bool phTracked = activeSourceIds.Contains(phSourceId);
                    chip.DisplayText = phTracked ? $"✓ PH: {chip.Payload}" : $"+ PH: {chip.Payload}";
                }
                else if (chip.Action == GuideChipAction.TrackNpc && chip.StepId is not null)
                {
                    string npcSourceId = MakeExtraNpcSourceId(chip.StepId, chip.Payload);
                    bool npcTracked = activeSourceIds.Contains(npcSourceId);
                    chip.DisplayText = npcTracked ? $"✓ {chip.Payload}" : $"+ {chip.Payload}";
                }
            }
        }
        UpdateZoneHeader();
    }

    private string ResolveEmptyMessage(string lang)
    {
        var stats = _cacheStore.GetStats();
        if (_activeTab == GuideTabKind.Epic && stats.EpicCount == 0)
            return Strings.Get("GuideCacheEmptyEpic", lang);
        if (_activeTab == GuideTabKind.BiS && stats.CachedZoneCount == 0)
            return Strings.Get("GuideCacheEmptyBis", lang);
        return Strings.Get("GuideEmptyFiltered", lang);
    }

    private List<GuideCardVm> BuildEpicVms(
        string zoneKey, bool allZones, string query, HashSet<string> activeSourceIds, string lang,
        Brush rowBg, Brush trackedBg, Brush divider, Brush accent, Brush accentSoft, Brush warn, Brush warnSoft, Brush cardBg, Brush muted)
    {
        var steps = (allZones ? _cacheStore.GetAllEpics() : _cacheStore.GetEpicsForZone(zoneKey))
            .OrderBy(s => s.ClassCode, StringComparer.Ordinal)
            .ThenBy(s => s.StepNumber);
        var list = new List<GuideCardVm>();

        foreach (var step in steps)
        {
            if (!_epicSelectedClasses.Contains(step.ClassCode)) continue;
            if (!MatchesQuery(query, step.TargetNpc, step.Summary, step.ZoneName, step.ClassName) &&
                (string.IsNullOrEmpty(query) || !step.Items.Any(i => i.Contains(query, StringComparison.OrdinalIgnoreCase))))
                continue;

            string sourceId = $"epic:{step.Id}";
            bool isChecked = activeSourceIds.Contains(sourceId);
            bool hasNpc = !string.IsNullOrWhiteSpace(step.TargetNpc);
            bool trackable = hasNpc;

            TrackAnnotation? ann = null;
            if (trackable)
            {
                string noteText = step.Items.Count > 0 ? string.Join(", ", step.Items) : step.Summary;
                ann = new TrackAnnotation(
                    sourceId,
                    TrackAnnotationKind.Epic,
                    $"EPIC·{step.ClassCode}",
                    Truncate(noteText, 70),
                    step.NpcWikiTitle,
                    step.ItemWikiTitles);
            }

            var badges = new List<GuideBadgeVm>
            {
                new(step.ClassCode, accentSoft, accent),
                new($"#{step.StepNumber}", cardBg, muted),
            };
            if (step.IsRaid)
                badges.Add(new(Strings.Get("InstanceRaid", lang), warnSoft, warn));
            badges.Add(new(KindTagText(step.TargetKind, lang), cardBg, muted));
            if (!trackable)
                badges.Add(new(Strings.Get("EpicNoteOnlyBadge", lang), cardBg, muted));

            var chips = BuildChips(step.Items, step.ItemWikiTitles, step.ZoneName, step.CoordsText, step.SayPhrases, lang);
            if (step.AdditionalNpcs is { Count: > 0 } extraNpcs)
            {
                for (int ei = 0; ei < extraNpcs.Count; ei++)
                {
                    string extraNpc = extraNpcs[ei];
                    string? extraWiki = step.AdditionalNpcWikiTitles is { Count: > 0 } wikis && ei < wikis.Count
                        ? (string.IsNullOrEmpty(wikis[ei]) ? null : wikis[ei])
                        : extraNpc;
                    string extraSourceId = MakeExtraNpcSourceId(step.Id, extraNpc);
                    bool extraTracked = activeSourceIds.Contains(extraSourceId);
                    chips.Add(new GuideChipVm(
                        extraTracked ? $"✓ {extraNpc}" : $"+ {extraNpc}",
                        string.Format(Strings.Get("TipTrackNpcFmt", lang), extraNpc),
                        GuideChipAction.TrackNpc,
                        extraNpc,
                        extraWiki,
                        step.ZoneName,
                        step.ClassCode,
                        step.Id));
                }
            }
            var npcSummary = hasNpc
                ? (_cacheStore.FindNpc(step.TargetNpc) ?? _cacheStore.FindNpc(step.NpcWikiTitle))
                : null;
            string note = EnrichNoteWithWikiPh(step.Note, npcSummary, chips, step.TargetNpc, step.ZoneName, activeSourceIds, lang);

            string title = hasNpc
                ? step.TargetNpc
                : string.Format(Strings.Get("EpicStepTitleFmt", lang), step.StepNumber, KindTagText(step.TargetKind, lang));
            string? wikiTitle = hasNpc ? step.NpcWikiTitle : null;
            string summary = allZones ? $"[{step.ZoneName}] {step.Summary}" : step.Summary;

            list.Add(new GuideCardVm(
                title, wikiTitle, false, step.ZoneName, trackable, isChecked,
                step.TargetNpc, TrackMatchMode.Exact, ann, sourceId, summary, note,
                string.Empty, string.Empty, null, badges, chips,
                isChecked ? trackedBg : rowBg,
                isChecked ? accent : divider,
                new Thickness(1)));
        }

        return list;
    }

    private List<GuideCardVm> BuildRaceVms(
        string zoneKey, bool allZones, string query, HashSet<string> activeSourceIds, string lang,
        Brush rowBg, Brush trackedBg, Brush divider, Brush accent, Brush accentSoft, Brush cardBg, Brush muted)
    {
        var items = allZones ? _cacheStore.GetAllRaces() : _cacheStore.GetRacesForZone(zoneKey);
        var list = new List<GuideCardVm>();

        foreach (var item in items)
        {
            if (!_selectedRaces.Contains(item.RaceSlug)) continue;
            if (!MatchesQuery(query, item.TargetNpc, item.RaceName, item.Summary, item.ZoneName, item.RouteNotes))
                continue;

            string sourceId = $"race:{item.Id}";
            bool isChecked = activeSourceIds.Contains(sourceId);
            bool useContains = item.TargetNpc is "kobold" or "goblin" or "orc" or "Innkeeper";
            var matchMode = useContains ? TrackMatchMode.Contains : TrackMatchMode.Exact;

            var ann = new TrackAnnotation(
                sourceId,
                TrackAnnotationKind.Race,
                $"{Strings.Get("TagRace", lang)}·{ShortRaceLabel(item.RaceName)}",
                Truncate(item.Summary, 70),
                item.NpcWikiTitle,
                item.ItemWikiTitles);

            var badges = new List<GuideBadgeVm>
            {
                new(ShortRaceLabel(item.RaceName), accentSoft, accent),
                new(KindTagText(item.TargetKind, lang), cardBg, muted),
            };
            var chips = BuildChips(item.ItemWikiTitles, item.ItemWikiTitles, item.ZoneName, item.CoordsText, [], lang);
            string summary = allZones ? $"[{item.ZoneName}] {item.Summary}" : item.Summary;

            list.Add(new GuideCardVm(
                item.TargetNpc, item.NpcWikiTitle, false, item.ZoneName, true, isChecked,
                item.TargetNpc, matchMode, ann, sourceId, summary, item.RouteNotes,
                string.Empty, string.Empty, null, badges, chips,
                isChecked ? trackedBg : rowBg,
                isChecked ? accent : divider,
                new Thickness(1)));
        }

        return list;
    }

    private List<GuideCardVm> BuildBisVms(
        string zoneKey, bool allZones, string query, HashSet<string> activeSourceIds, string lang,
        Brush rowBg, Brush trackedBg, Brush divider, Brush accent, Brush accentSoft, Brush warn, Brush warnSoft, Brush cardBg, Brush muted)
    {
        var eraMode = _settings.BisEra == "classic50" ? BisEraMode.Classic50 : BisEraMode.Kunark55;
        var items = allZones
            ? _cacheStore.GetAllBisRanked(eraMode)
            : _cacheStore.GetBisForZone(zoneKey, eraMode);

        bool bisOnly = _settings.BisOnlyGlobalTop;
        string selectedSlot = SlotCombo.SelectedItem as string ?? "ALL";

        var filtered = new List<BisItemInfo>();
        foreach (var item in items)
        {
            if (bisOnly && !item.IsEndgameBiS) continue;
            if (!MatchesSlotFilter(item, selectedSlot)) continue;
            if (!MatchesClassFilter(item.Classes)) continue;
            if (bisOnly &&
                _bisSelectedClasses.Count < AllClassCodes.Length &&
                item.BisClasses is { Count: > 0 } bisCls &&
                !bisCls.Any(c => _bisSelectedClasses.Contains(c)))
            {
                continue;
            }
            if (!MatchesQuery(query, item.ItemName, item.DropNpc, item.Slot, item.ZoneName, item.EffectTag) &&
                (string.IsNullOrEmpty(query) || !item.StatLines.Any(l => l.Contains(query, StringComparison.OrdinalIgnoreCase))))
                continue;
            filtered.Add(item);
        }

        var list = new List<GuideCardVm>();
        if (_bisGroupByMob)
        {
            var groups = filtered
                .Where(b => !string.IsNullOrWhiteSpace(b.DropNpc))
                .GroupBy(b => NameMatcher.FoldName(b.DropNpc), StringComparer.Ordinal)
                .OrderByDescending(g => g.Max(x => x.PowerScore))
                .ThenByDescending(g => g.Count())
                .ToList();

            foreach (var grp in groups)
            {
                var first = grp.First();
                string npcName = first.DropNpc;
                string sourceId = $"bis:mob:{NameMatcher.FoldName(npcName)}";
                bool isChecked = activeSourceIds.Contains(sourceId);

                var orderedItems = grp.OrderByDescending(x => x.PowerScore).ToList();
                string itemNames = string.Join(", ", orderedItems.Select(x => x.ItemName).Distinct().Take(3));
                var ann = new TrackAnnotation(
                    sourceId,
                    TrackAnnotationKind.BiS,
                    "BiS",
                    Truncate(itemNames, 70),
                    first.NpcWikiTitle,
                    orderedItems.Select(x => x.ItemWikiTitle).Distinct().ToArray());

                var badges = new List<GuideBadgeVm>
                {
                    new($"{orderedItems.Count} BiS", accentSoft, accent),
                };

                var chips = new List<GuideChipVm>(Math.Min(10, orderedItems.Count + 2));
                foreach (var b in orderedItems.Take(8))
                {
                    string disp = string.IsNullOrEmpty(b.Slot) ? b.ItemName : $"{b.ItemName} [{b.Slot}]";
                    chips.Add(new GuideChipVm(disp, null, GuideChipAction.WikiItem, b.ItemName, b.ItemWikiTitle, b.ZoneName));
                }

                var npcSummary = _cacheStore.FindNpc(npcName) ?? _cacheStore.FindNpc(first.NpcWikiTitle);
                string note = EnrichNoteWithWikiPh(string.Empty, npcSummary, chips, npcName, first.ZoneName, activeSourceIds, lang);

                string summary = allZones ? first.ZoneName : string.Empty;
                list.Add(new GuideCardVm(
                    npcName, first.NpcWikiTitle, false, first.ZoneName, true, isChecked,
                    npcName, TrackMatchMode.Exact, ann, sourceId, summary, note,
                    string.Empty, string.Empty, null, badges, chips,
                    isChecked ? trackedBg : rowBg,
                    isChecked ? accent : divider,
                    new Thickness(1)));
            }
            return list;
        }

        foreach (var b in filtered.OrderByDescending(x => x.PowerScore).Take(160))
        {
            bool trackable = !string.IsNullOrWhiteSpace(b.DropNpc);
            string sourceId = $"bis:item:{b.Slug}";
            bool isChecked = activeSourceIds.Contains(sourceId);
            string statHint = string.IsNullOrEmpty(b.Slot) ? b.ItemName : $"{b.ItemName} ({b.Slot})";
            TrackAnnotation? ann = trackable
                ? new TrackAnnotation(sourceId, TrackAnnotationKind.BiS, "BiS", Truncate(statHint, 70), b.NpcWikiTitle, [b.ItemWikiTitle])
                : null;

            var badges = new List<GuideBadgeVm>();
            if (b.GlobalSlotRank > 0 && b.IsEndgameBiS)
                badges.Add(new($"#{b.GlobalSlotRank}", accentSoft, accent));
            if (!string.IsNullOrEmpty(b.Slot))
                badges.Add(new(b.Slot, accentSoft, accent));

            string statPreview = string.Join(" · ", b.StatLines.Where(l =>
                !l.StartsWith("Slot:", StringComparison.OrdinalIgnoreCase) &&
                !l.StartsWith("Drops From:", StringComparison.OrdinalIgnoreCase)).Take(3));
            string summary = allZones && !string.IsNullOrEmpty(b.ZoneName)
                ? (string.IsNullOrEmpty(statPreview) ? b.ZoneName : $"[{b.ZoneName}] {statPreview}")
                : statPreview;

            list.Add(new GuideCardVm(
                b.ItemName, b.ItemWikiTitle, true, b.ZoneName, trackable, isChecked,
                b.DropNpc, TrackMatchMode.Exact, ann, sourceId, summary, string.Empty,
                trackable ? Strings.Get("BisDropsFromPrefix", lang) : string.Empty,
                trackable ? b.DropNpc : string.Empty,
                b.NpcWikiTitle,
                badges, [],
                isChecked ? trackedBg : rowBg,
                isChecked ? accent : divider,
                new Thickness(1)));
        }
        return list;
    }

    private static List<GuideChipVm> BuildChips(
        IReadOnlyList<string> items, IReadOnlyList<string> itemWikis, string zoneName,
        string coords, IReadOnlyList<string> sayPhrases, string lang)
    {
        var chips = new List<GuideChipVm>();
        for (int i = 0; i < items.Count; i++)
        {
            string item = items[i];
            string? wiki = null;
            if (itemWikis.Count == items.Count)
            {
                wiki = itemWikis[i];
            }
            else if (itemWikis.Count > 0)
            {
                string foldedItem = NameMatcher.FoldName(item);
                for (int j = 0; j < itemWikis.Count; j++)
                {
                    if (string.Equals(NameMatcher.FoldName(itemWikis[j]), foldedItem, StringComparison.Ordinal))
                    {
                        wiki = itemWikis[j];
                        break;
                    }
                }
            }
            chips.Add(new GuideChipVm(item, null, GuideChipAction.WikiItem, item, wiki, zoneName));
        }
        if (!string.IsNullOrWhiteSpace(coords))
        {
            string way = $"/way {coords}";
            chips.Add(new GuideChipVm(way, Strings.Get("TipCopyHitLoc", lang), GuideChipAction.CopyLoc, way, null, zoneName));
        }
        if (sayPhrases.Count > 0)
        {
            string phrase = sayPhrases[0];
            chips.Add(new GuideChipVm($"/say {Truncate(phrase, 22)}", phrase, GuideChipAction.CopySay, phrase, null, zoneName));
        }
        return chips;
    }

    private static string EnrichNoteWithWikiPh(
        string baseNote,
        WikiEntitySummary? npcSummary,
        List<GuideChipVm> chips,
        string namedNpc,
        string zoneName,
        HashSet<string> activeSourceIds,
        string lang)
    {
        if (npcSummary is null) return baseNote;

        var parts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(baseNote))
            parts.Add(baseNote);

        if (!string.IsNullOrWhiteSpace(npcSummary.RespawnText) &&
            !baseNote.Contains("respawn", StringComparison.OrdinalIgnoreCase))
        {
            parts.Add(string.Format(Strings.Get("HoverRespawnFmt", lang), npcSummary.RespawnText));
        }

        if (!string.IsNullOrWhiteSpace(npcSummary.PlaceholderNote) &&
            !baseNote.Contains("placeholder", StringComparison.OrdinalIgnoreCase) &&
            !baseNote.Contains("PH", StringComparison.Ordinal))
        {
            parts.Add(npcSummary.PlaceholderNote);
        }

        if (npcSummary.PlaceholderNpcs is { Count: > 0 } phs)
        {
            foreach (string ph in phs.Take(3))
            {
                string sourceId = MakePhSourceId(ph, namedNpc);
                bool isTracked = activeSourceIds.Contains(sourceId);
                string chipLabel = isTracked ? $"✓ PH: {ph}" : $"+ PH: {ph}";
                chips.Add(new GuideChipVm(
                    chipLabel,
                    string.Format(Strings.Get("TipTrackPhFmt", lang), ph),
                    GuideChipAction.TrackPh,
                    ph,
                    namedNpc,
                    zoneName));
            }
        }

        return string.Join(" · ", parts);
    }

    private static string MakePhSourceId(string phNpc, string? namedNpc) =>
        $"ph:{NameMatcher.FoldName(phNpc)}:{NameMatcher.FoldName(namedNpc)}";

    private static string MakeExtraNpcSourceId(string stepId, string npcName) =>
        $"epic:{stepId}:npc:{NameMatcher.FoldName(npcName)}";

    private static bool MatchesSlotFilter(BisItemInfo item, string selectedSlot)
    {
        if (selectedSlot == "ALL") return true;
        if (string.Equals(item.Slot, selectedSlot, StringComparison.OrdinalIgnoreCase))
            return true;
        var slots = BisRankingEngine.ExtractEquippableSlots(item);
        for (int i = 0; i < slots.Count; i++)
        {
            if (string.Equals(slots[i], selectedSlot, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private bool MatchesClassFilter(IReadOnlyList<string> itemClasses)
    {
        if (_bisSelectedClasses.Count == AllClassCodes.Length) return true;
        if (_bisSelectedClasses.Count == 0) return false;
        var expanded = BisRankingEngine.ExpandClasses(itemClasses);
        foreach (string c in expanded)
        {
            if (_bisSelectedClasses.Contains(c))
                return true;
        }
        return false;
    }

    private static bool MatchesQuery(string query, params string?[] fields)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        foreach (string? f in fields)
        {
            if (!string.IsNullOrEmpty(f) && f.Contains(query, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static string KindTagText(QuestTargetKind kind, string lang) => kind switch
    {
        QuestTargetKind.Kill => Strings.Get("QuestKindKill", lang),
        QuestTargetKind.Talk => Strings.Get("QuestKindTalk", lang),
        QuestTargetKind.Placeholder => "PH",
        QuestTargetKind.ForageOrGround => Strings.Get("QuestKindGather", lang),
        _ => Strings.Get("QuestKindCombine", lang),
    };

    private static string Truncate(string s, int maxLen) =>
        s.Length <= maxLen ? s : s[..(maxLen - 1)] + "…";

    private static bool EntriesEqual(IReadOnlyList<TrackEntry>? a, IReadOnlyList<TrackEntry>? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null || a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i].NormalizedKey != b[i].NormalizedKey) return false;
            var aa = a[i].Annotations;
            var ba = b[i].Annotations;
            int ac = aa?.Count ?? 0;
            int bc = ba?.Count ?? 0;
            if (ac != bc) return false;
            for (int j = 0; j < ac; j++)
            {
                if (!string.Equals(aa![j].SourceId, ba![j].SourceId, StringComparison.Ordinal) ||
                    aa[j].Kind != ba[j].Kind ||
                    !string.Equals(aa[j].Tag, ba[j].Tag, StringComparison.Ordinal) ||
                    !string.Equals(aa[j].Summary, ba[j].Summary, StringComparison.Ordinal) ||
                    !string.Equals(aa[j].WikiTitle, ba[j].WikiTitle, StringComparison.Ordinal))
                {
                    return false;
                }
            }
        }
        return true;
    }

    // ---- Template Events ----

    private void ResultsList_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (Math.Abs(e.VerticalChange) > 0.1 || Math.Abs(e.HorizontalChange) > 0.1)
            _hoverService.HideImmediate();
    }

    private void GuideCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: GuideCardVm vm } cb || vm.Annotation is null) return;
        bool wantChecked = cb.IsChecked == true;
        BindingOperations.GetBindingExpression(cb, ToggleButton.IsCheckedProperty)?.UpdateTarget();
        if (wantChecked)
            TrackTargetRequested?.Invoke(vm.TrackLabel, vm.Annotation, vm.MatchMode);
        else
            UntrackSourceRequested?.Invoke(TrackEntry.MakeKey(vm.TrackLabel, vm.MatchMode), vm.SourceId);
    }

    private void EntityLink_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: GuideCardVm vm } el && !string.IsNullOrWhiteSpace(vm.WikiTitle))
        {
            if (vm.TitleIsItem) _hoverService.ScheduleItemHover(el, vm.Title, vm.WikiTitle, vm.ZoneName);
            else _hoverService.ScheduleNpcHover(el, vm.Title, vm.WikiTitle, null, vm.ZoneName);
        }
    }

    private void SecondaryLink_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: GuideCardVm vm } el && !string.IsNullOrEmpty(vm.SecondaryTitle))
            _hoverService.ScheduleNpcHover(el, vm.SecondaryTitle, vm.SecondaryWikiTitle, null, vm.ZoneName);
    }

    private void Chip_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: GuideChipVm chip } el)
        {
            if (chip.Action == GuideChipAction.WikiItem)
                _hoverService.ScheduleItemHover(el, chip.Payload, chip.WikiTitle, chip.ZoneName);
            else if (chip.Action == GuideChipAction.TrackPh)
                _hoverService.ScheduleNpcHover(el, chip.Payload, chip.Payload, null, chip.ZoneName);
            else if (chip.Action == GuideChipAction.TrackNpc)
                _hoverService.ScheduleNpcHover(el, chip.Payload, chip.WikiTitle, null, chip.ZoneName);
        }
    }

    private void EntityLink_MouseLeave(object sender, MouseEventArgs e) => _hoverService.CancelOrScheduleClose();

    private void EntityWikiBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { DataContext: GuideCardVm vm } && !string.IsNullOrWhiteSpace(vm.WikiTitle))
            WikiLauncher.OpenTitle(vm.WikiTitle);
    }

    private void SecondaryWikiBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { DataContext: GuideCardVm vm } && !string.IsNullOrEmpty(vm.SecondaryTitle))
            WikiLauncher.OpenTitle(vm.SecondaryWikiTitle ?? vm.SecondaryTitle);
    }

    private void Chip_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button { DataContext: GuideChipVm chip }) return;
        if (chip.Action == GuideChipAction.WikiItem)
        {
            WikiLauncher.OpenTitle(chip.WikiTitle ?? chip.Payload);
        }
        else if (chip.Action == GuideChipAction.TrackPh)
        {
            string sourceId = MakePhSourceId(chip.Payload, chip.WikiTitle);
            bool alreadyTracked = GetActiveTrackEntries()
                .Any(entry => entry.Annotations is { Count: > 0 } anns && anns.Any(a => string.Equals(a.SourceId, sourceId, StringComparison.Ordinal)));

            if (alreadyTracked)
            {
                UntrackSourceRequested?.Invoke(TrackEntry.MakeKey(chip.Payload, TrackMatchMode.Exact), sourceId);
            }
            else
            {
                var kind = _activeTab == GuideTabKind.BiS ? TrackAnnotationKind.BiS : TrackAnnotationKind.Epic;
                var ann = new TrackAnnotation(sourceId, kind, "PH", chip.WikiTitle ?? string.Empty, chip.Payload);
                TrackTargetRequested?.Invoke(chip.Payload, ann, TrackMatchMode.Exact);
            }
        }
        else if (chip.Action == GuideChipAction.TrackNpc && chip.StepId is not null)
        {
            string sourceId = MakeExtraNpcSourceId(chip.StepId, chip.Payload);
            bool alreadyTracked = GetActiveTrackEntries()
                .Any(entry => entry.Annotations is { Count: > 0 } anns && anns.Any(a => string.Equals(a.SourceId, sourceId, StringComparison.Ordinal)));

            if (alreadyTracked)
            {
                UntrackSourceRequested?.Invoke(TrackEntry.MakeKey(chip.Payload, TrackMatchMode.Exact), sourceId);
            }
            else
            {
                string tag = string.IsNullOrEmpty(chip.TagPrefix) ? "EPIC" : $"EPIC·{chip.TagPrefix}";
                var ann = new TrackAnnotation(sourceId, TrackAnnotationKind.Epic, tag, chip.ZoneName, chip.WikiTitle);
                TrackTargetRequested?.Invoke(chip.Payload, ann, TrackMatchMode.Exact);
            }
        }
        else if (ClipboardHelper.TrySetText(chip.Payload))
        {
            CopiedToastRequested?.Invoke(chip.Payload);
        }
    }

    // ---- Chrome & Filter Events ----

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
            _hoverService.HideImmediate();
            try { DragMove(); }
            catch (InvalidOperationException) { }
        }
    }

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        _hoverService.HideImmediate();
        Width = Math.Clamp(Width + e.HorizontalChange, MinWidth, 1200);
        Height = Math.Clamp(Height + e.VerticalChange, MinHeight, 1200);
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        _hoverService.HideImmediate();
        Hide();
    }

    private void Tab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string tag } && Enum.TryParse<GuideTabKind>(tag, out var next))
        {
            _hoverService.HideImmediate();
            _activeTab = next;
            SyncTabAndFilterChrome();
            RebuildResults();
        }
    }

    private void BisEra_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string era })
        {
            _settings = _settings with { BisEra = era };
            SettingsChanged?.Invoke(_settings);
            SyncTabAndFilterChrome();
            RebuildResults();
        }
    }

    private void ChkBisOnly_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncing) return;
        _settings = _settings with { BisOnlyGlobalTop = ChkBisOnly.IsChecked ?? true };
        SettingsChanged?.Invoke(_settings);
        RebuildResults();
    }

    private void FilterControl_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncing) return;
        RebuildResults();
    }

    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        FilterPlaceholder.Visibility = string.IsNullOrEmpty(FilterBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        _filterDebounceTimer.Stop();
        _filterDebounceTimer.Start();
    }

    private void FilterBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            if (_filterDebounceTimer.IsEnabled)
            {
                _filterDebounceTimer.Stop();
                if (IsVisible) RebuildResults();
            }
            OverlayFocusBehavior.ReturnFocusToGame(_latestSnapshot?.GameWindowHandle ?? IntPtr.Zero);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            OverlayFocusBehavior.ReturnFocusToGame(_latestSnapshot?.GameWindowHandle ?? IntPtr.Zero);
            e.Handled = true;
        }
    }

    private void SlotCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && !_syncing) RebuildResults();
    }

    private void BtnBisGroupMode_Click(object sender, RoutedEventArgs e)
    {
        _bisGroupByMob = !_bisGroupByMob;
        BtnBisGroupMode.Content = Strings.Get(_bisGroupByMob ? "BisGroupByMob" : "BisListByItem", _settings.Language);
        RebuildResults();
    }

    private void BtnEpicAtlas_Click(object sender, RoutedEventArgs e)
    {
        _hoverService.HideImmediate();
        WikiLauncher.OpenEpicAtlas();
    }

    private void BtnClassAll_Click(object sender, RoutedEventArgs e)
    {
        var set = ActiveSelectedClasses;
        foreach (var b in _classButtons)
        {
            b.IsChecked = true;
            if (b.Tag is string c) set.Add(c);
        }
        PersistFilterSelections();
        RebuildResults();
    }

    private void BtnClassNone_Click(object sender, RoutedEventArgs e)
    {
        ActiveSelectedClasses.Clear();
        foreach (var b in _classButtons) b.IsChecked = false;
        PersistFilterSelections();
        RebuildResults();
    }

    private void BtnRaceAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var b in _raceButtons)
        {
            b.IsChecked = true;
            if (b.Tag is string r) _selectedRaces.Add(r);
        }
        PersistFilterSelections();
        RebuildResults();
    }

    private void BtnRaceNone_Click(object sender, RoutedEventArgs e)
    {
        _selectedRaces.Clear();
        foreach (var b in _raceButtons) b.IsChecked = false;
        PersistFilterSelections();
        RebuildResults();
    }

    private void BtnSyncZone_Click(object sender, RoutedEventArgs e)
    {
        if (_smokeTestMode) return;
        string lang = _settings.Language;

        if (_syncService.IsManualSyncRunning)
        {
            SyncFeedbackPanel.Visibility = Visibility.Visible;
            SyncProgressBar.Visibility = Visibility.Collapsed;
            SyncStatusText.Text = Strings.Get("SyncAlreadyRunning", lang);
            _syncHideTimer.Stop();
            _syncHideTimer.Interval = TimeSpan.FromSeconds(3.0);
            _syncHideTimer.Start();
            return;
        }

        ZoneIdentity? zid = null;
        if (_latestSnapshot is { State: TrackerConnectionState.Connected } s)
            zid = ZoneAliasRegistry.Resolve(s.ZoneFile, s.MapZoneFile, s.ZoneName, s.HeldName, s.InstanceId);

        BtnSyncZone.IsEnabled = false;
        BtnSyncZone.Content = Strings.Get("BtnSyncingShort", lang);
        SyncFeedbackPanel.Visibility = Visibility.Visible;
        SyncProgressBar.Visibility = Visibility.Visible;
        SyncProgressBar.IsIndeterminate = true;
        SyncStatusText.Text = Strings.Get("SyncStarting", lang);
        _syncHideTimer.Stop();

        var scope = zid is not null ? CacheSyncScope.CurrentZone : CacheSyncScope.Epic;
        _ = Task.Run(async () =>
        {
            bool started = await _syncService.SyncManualAsync(scope, zid).ConfigureAwait(false);
            if (!started && !_allowClose)
            {
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (_allowClose) return;
                    if (!_syncService.IsManualSyncRunning)
                    {
                        BtnSyncZone.IsEnabled = true;
                        BtnSyncZone.Content = Strings.Get("BtnSyncZoneShort", _settings.Language);
                        SyncProgressBar.Visibility = Visibility.Collapsed;
                    }
                    SyncStatusText.Text = Strings.Get("SyncAlreadyRunning", _settings.Language);
                    _syncHideTimer.Stop();
                    _syncHideTimer.Interval = TimeSpan.FromSeconds(3.0);
                    _syncHideTimer.Start();
                });
            }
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

        string lang = _settings.Language;
        bool running = p.IsRunning;
        BtnSyncZone.IsEnabled = !running;
        BtnSyncZone.Content = Strings.Get(running ? "BtnSyncingShort" : "BtnSyncZoneShort", lang);

        SyncFeedbackPanel.Visibility = Visibility.Visible;
        SyncProgressBar.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        if (running)
        {
            _syncHideTimer.Stop();
            SyncProgressBar.IsIndeterminate = p.Total <= 1;
            SyncProgressBar.Value = p.Total > 0 ? Math.Clamp(100.0 * p.Completed / p.Total, 0, 100) : 0;
        }
        else
        {
            _syncHideTimer.Stop();
            _syncHideTimer.Interval = TimeSpan.FromSeconds(string.IsNullOrEmpty(p.LastError) ? 3.5 : 6.0);
            _syncHideTimer.Start();
            if (IsVisible) RebuildResults();
        }

        string label = Strings.Get(p.StatusKey, lang);
        SyncStatusText.Text = string.IsNullOrWhiteSpace(p.Detail) ? label : $"{label}: {p.Detail}";
    }

    private void BtnClearTab_Click(object sender, RoutedEventArgs e)
    {
        var kind = _activeTab switch
        {
            GuideTabKind.Epic => TrackAnnotationKind.Epic,
            GuideTabKind.Race => TrackAnnotationKind.Race,
            _ => TrackAnnotationKind.BiS,
        };
        ClearTabTracksRequested?.Invoke(kind);
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        FlushPendingGeometry();
        if (!_allowClose)
        {
            _hoverService.HideImmediate();
            e.Cancel = true;
            Hide();
        }
    }
}
