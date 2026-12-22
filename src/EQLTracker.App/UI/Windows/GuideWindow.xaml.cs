using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using EQLTracker.App.Platform;
using EQLTracker.App.UI.Controls;
using EQLTracker.App.UI.Themes;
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

public partial class GuideWindow : Window
{
    private static readonly string[] AllClassCodes =
    [
        "BRD", "BST", "BER", "CLR", "DRU", "ENC", "MAG", "MNK",
        "NEC", "PAL", "RNG", "ROG", "SHD", "SHM", "WAR", "WIZ",
    ];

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

    private readonly HashSet<string> _selectedClasses = new(AllClassCodes, StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _selectedRaces = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ToggleButton> _classButtons = [];
    private readonly List<ToggleButton> _raceButtons = [];

    private AppSettings _settings;
    private TrackerUiSnapshot? _latestSnapshot;
    private GuideTabKind _activeTab = GuideTabKind.Epic;
    private string _instanceFilter = "All"; // "All" | "Normal" | "Raid"
    private bool _bisGroupByMob = true;
    private string _lastAutoZoneKey = string.Empty;
    private bool _allowClose;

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

        OverlayFocusBehavior.Attach(this);
        BuildFilterChips();

        _cacheStore.CacheUpdated += OnCacheUpdated;

        ApplyGeometry();
        ApplyLocalization();
        SyncTabAndFilterChrome();

        LocationChanged += (_, _) => SaveGeometry();
        SizeChanged += (_, _) => SaveGeometry();
        Closing += OnWindowClosing;
    }

    public void OpenTab(GuideTabKind tab)
    {
        _activeTab = tab;
        SyncTabAndFilterChrome();
        Show();
        RebuildResults();
    }

    public void ApplySettingsExternal(AppSettings settings)
    {
        _settings = settings.Clamp();
        Topmost = _settings.Topmost;
        ApplyLocalization();
        if (IsVisible) RebuildResults();
    }

    public void UpdateSnapshot(TrackerUiSnapshot? snap)
    {
        string prevZoneKey = _lastAutoZoneKey;
        var prevTracked = _latestSnapshot?.ActiveTrackEntries;
        _latestSnapshot = snap;

        if (snap is { State: TrackerConnectionState.Connected })
        {
            string zoneKey = snap.ActivePresetZoneKey;
            if (!string.Equals(zoneKey, prevZoneKey, StringComparison.OrdinalIgnoreCase))
            {
                _lastAutoZoneKey = zoneKey;
                _instanceFilter = snap.IsRaidInstance ? "Raid" : "Normal";
                if (IsVisible)
                {
                    SyncTabAndFilterChrome();
                    RebuildResults();
                }
                return;
            }

            if (IsVisible && !EntriesEqual(prevTracked, snap.ActiveTrackEntries))
                RebuildResults();
            else if (IsVisible)
                UpdateZoneHeader();
        }
        else if (IsVisible && prevZoneKey.Length > 0)
        {
            _lastAutoZoneKey = string.Empty;
            RebuildResults();
        }
    }

    public void ForceClose()
    {
        _allowClose = true;
        _cacheStore.CacheUpdated -= OnCacheUpdated;
        Close();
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
                Height = 20,
                Padding = new Thickness(6, 0, 6, 0),
                FontSize = 10,
                Margin = new Thickness(0, 0, 3, 3),
                IsChecked = true,
            };
            btn.Click += (_, _) =>
            {
                if (btn.IsChecked == true) _selectedClasses.Add(cls);
                else _selectedClasses.Remove(cls);
                RebuildResults();
            };
            ClassChipsPanel.Children.Add(btn);
            _classButtons.Add(btn);
        }

        RaceChipsPanel.Children.Clear();
        _raceButtons.Clear();
        foreach (var (slug, name) in RaceQuestParser.GetKnownRaceSlugs())
        {
            _selectedRaces.Add(slug);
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
                IsChecked = true,
            };
            btn.Click += (_, _) =>
            {
                if (btn.IsChecked == true) _selectedRaces.Add(slug);
                else _selectedRaces.Remove(slug);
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
        else
        {
            var area = SystemParameters.WorkArea;
            Left = Math.Max(area.Left + 24, area.Right - Width - 600);
            Top = area.Top + 60;
        }
    }

    private void SaveGeometry()
    {
        if (!IsLoaded) return;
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
        BtnSyncZone.Content = Strings.Get("BtnSyncZoneShort", lang);
        BtnClearTab.Content = Strings.Get("BtnClearTab", lang);
        BtnModeAll.Content = Strings.Get("InstanceAll", lang);
        BtnModeNormal.Content = Strings.Get("InstanceNormal", lang);
        BtnModeRaid.Content = Strings.Get("InstanceRaid", lang);
        ChkAllZones.Content = Strings.Get("ChkAllZones", lang);
        FilterPlaceholder.Text = Strings.Get("GuideFilterPlaceholder", lang);
        BtnBisGroupMode.Content = Strings.Get(_bisGroupByMob ? "BisGroupByMob" : "BisListByItem", lang);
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
        TabEpic.IsChecked = _activeTab == GuideTabKind.Epic;
        TabRace.IsChecked = _activeTab == GuideTabKind.Race;
        TabBis.IsChecked = _activeTab == GuideTabKind.BiS;

        BtnModeAll.IsChecked = _instanceFilter == "All";
        BtnModeNormal.IsChecked = _instanceFilter == "Normal";
        BtnModeRaid.IsChecked = _instanceFilter == "Raid";

        ClassFilterPanel.Visibility = _activeTab is GuideTabKind.Epic or GuideTabKind.BiS ? Visibility.Visible : Visibility.Collapsed;
        RaceFilterPanel.Visibility = _activeTab == GuideTabKind.Race ? Visibility.Visible : Visibility.Collapsed;
        SlotFilterPanel.Visibility = _activeTab == GuideTabKind.BiS ? Visibility.Visible : Visibility.Collapsed;
        BtnBisGroupMode.Visibility = _activeTab == GuideTabKind.BiS ? Visibility.Visible : Visibility.Collapsed;

        UpdateZoneHeader();
    }

    private void UpdateZoneHeader()
    {
        string lang = _settings.Language;
        if (_latestSnapshot is { State: TrackerConnectionState.Connected } snap)
        {
            string modeTag = snap.IsRaidInstance
                ? Strings.Get("InstanceRaid", lang)
                : Strings.Get("InstanceNormal", lang);
            string zName = string.IsNullOrEmpty(snap.CanonicalZoneName) ? snap.EffectiveZoneName : snap.CanonicalZoneName;
            ZoneTitleText.Text = $"{zName} ({modeTag})";
        }
        else
        {
            ZoneTitleText.Text = Strings.Get("GuideNoZone", lang);
        }
    }

    private void OnCacheUpdated()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(RebuildResults);
            return;
        }
        if (IsVisible) RebuildResults();
    }

    private void RebuildResults()
    {
        if (_smokeTestMode) return;
        ResultsPanel.Children.Clear();
        string lang = _settings.Language;
        string query = FilterBox.Text.Trim();
        bool showAllZones = (ChkAllZones.IsChecked ?? false) || _latestSnapshot is not { State: TrackerConnectionState.Connected };
        string zoneKey = _latestSnapshot?.CanonicalZoneKey ?? string.Empty;

        var activeEntries = _latestSnapshot?.ActiveTrackEntries ?? [];
        var activeSourceIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in activeEntries)
        {
            if (e.Annotations is null) continue;
            foreach (var ann in e.Annotations)
                activeSourceIds.Add(ann.SourceId);
        }

        int count = _activeTab switch
        {
            GuideTabKind.Epic => BuildEpicCards(zoneKey, showAllZones, query, activeSourceIds, lang),
            GuideTabKind.Race => BuildRaceCards(zoneKey, showAllZones, query, activeSourceIds, lang),
            _ => BuildBisCards(zoneKey, showAllZones, query, activeSourceIds, lang),
        };

        EmptyStateText.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyStateText.Text = count == 0 ? ResolveEmptyMessage(lang) : string.Empty;
        FooterSummaryText.Text = string.Format(Strings.Get("GuideFooterCountFmt", lang), count);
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

    private int BuildEpicCards(
        string zoneKey,
        bool allZones,
        string query,
        HashSet<string> activeSourceIds,
        string lang)
    {
        var steps = allZones ? _cacheStore.GetAllEpics() : _cacheStore.GetEpicsForZone(zoneKey);
        int count = 0;
        foreach (var step in steps)
        {
            if (!_selectedClasses.Contains(step.ClassCode)) continue;
            if (!MatchesInstanceFilter(step.IsRaid)) continue;
            if (!MatchesQuery(query, step.TargetNpc, step.Summary, step.ZoneName, step.ClassName, string.Join(" ", step.Items)))
                continue;

            count++;
            string sourceId = $"epic:{step.Id}";
            bool isChecked = activeSourceIds.Contains(sourceId);
            bool trackable = !string.IsNullOrWhiteSpace(step.TargetNpc) &&
                             step.TargetKind is not QuestTargetKind.ForageOrGround and not QuestTargetKind.Combine;

            var card = CreateItemCardContainer(isChecked);
            var root = new StackPanel();

            // Row 1: CheckBox/Badge + Target NPC (Wiki+hover) + Badges
            var top = new DockPanel { LastChildFill = true };
            var rightBadges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            rightBadges.Children.Add(CreateBadge(step.ClassCode, isAccent: true));
            rightBadges.Children.Add(CreateBadge(step.IsRaid ? Strings.Get("InstanceRaid", lang) : Strings.Get("InstanceNormal", lang), isWarn: step.IsRaid));
            rightBadges.Children.Add(CreateBadge(KindTagText(step.TargetKind, lang)));
            DockPanel.SetDock(rightBadges, Dock.Right);
            top.Children.Add(rightBadges);

            if (trackable)
            {
                var cb = new CheckBox
                {
                    IsChecked = isChecked,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0),
                };
                string noteText = step.Items.Count > 0 ? string.Join(", ", step.Items) : step.Summary;
                var ann = new TrackAnnotation(
                    sourceId,
                    TrackAnnotationKind.Epic,
                    $"EPIC·{step.ClassCode}",
                    Truncate(noteText, 70),
                    step.NpcWikiTitle,
                    step.ItemWikiTitles);
                cb.Click += (_, _) =>
                {
                    if (cb.IsChecked == true)
                        TrackTargetRequested?.Invoke(step.TargetNpc, ann, TrackMatchMode.Exact);
                    else
                        UntrackSourceRequested?.Invoke(TrackEntry.MakeKey(step.TargetNpc, TrackMatchMode.Exact), sourceId);
                };
                DockPanel.SetDock(cb, Dock.Left);
                top.Children.Add(cb);
            }

            string titleLabel = !string.IsNullOrWhiteSpace(step.TargetNpc) ? step.TargetNpc : $"[{step.ZoneName} #{step.StepNumber}]";
            top.Children.Add(CreateEntityLinkControl(titleLabel, step.NpcWikiTitle, isItem: false, step.ZoneName, isBold: true));
            root.Children.Add(top);

            // Step Summary
            root.Children.Add(new TextBlock
            {
                Text = allZones ? $"[{step.ZoneName}] {step.Summary}" : step.Summary,
                FontSize = 11,
                Foreground = UiHelpers.TryBrush("TextSecondaryBrush", Colors.LightGray),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(trackable ? 22 : 0, 3, 0, 0),
            });

            if (!string.IsNullOrWhiteSpace(step.Note))
            {
                root.Children.Add(new TextBlock
                {
                    Text = step.Note,
                    FontSize = 10.5,
                    Foreground = UiHelpers.TryBrush("TextMutedBrush", Colors.Gray),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(trackable ? 22 : 0, 2, 0, 0),
                });
            }

            // Item chips + Coords + Say
            var actions = BuildStepActionStrip(step.Items, step.ItemWikiTitles, step.ZoneName, step.CoordsText, step.SayPhrases, lang);
            if (actions.Children.Count > 0)
            {
                actions.Margin = new Thickness(trackable ? 22 : 0, 4, 0, 0);
                root.Children.Add(actions);
            }

            card.Child = root;
            ResultsPanel.Children.Add(card);
        }
        return count;
    }

    private int BuildRaceCards(
        string zoneKey,
        bool allZones,
        string query,
        HashSet<string> activeSourceIds,
        string lang)
    {
        var items = allZones ? _cacheStore.GetAllRaces() : _cacheStore.GetRacesForZone(zoneKey);
        int count = 0;
        foreach (var item in items)
        {
            if (!_selectedRaces.Contains(item.RaceSlug)) continue;
            if (!MatchesInstanceFilter(item.IsRaid)) continue;
            if (!MatchesQuery(query, item.TargetNpc, item.RaceName, item.Summary, item.ZoneName, item.RouteNotes))
                continue;

            count++;
            string sourceId = $"race:{item.Id}";
            bool isChecked = activeSourceIds.Contains(sourceId);
            bool useContains = item.TargetNpc is "kobold" or "goblin" or "orc" or "Innkeeper";
            var matchMode = useContains ? TrackMatchMode.Contains : TrackMatchMode.Exact;

            var card = CreateItemCardContainer(isChecked);
            var root = new StackPanel();

            var top = new DockPanel { LastChildFill = true };
            var rightBadges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            rightBadges.Children.Add(CreateBadge(ShortRaceLabel(item.RaceName), isAccent: true));
            rightBadges.Children.Add(CreateBadge(KindTagText(item.TargetKind, lang)));
            DockPanel.SetDock(rightBadges, Dock.Right);
            top.Children.Add(rightBadges);

            var cb = new CheckBox
            {
                IsChecked = isChecked,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
            };
            var ann = new TrackAnnotation(
                sourceId,
                TrackAnnotationKind.Race,
                $"{Strings.Get("TagRace", lang)}·{ShortRaceLabel(item.RaceName)}",
                Truncate(item.Summary, 70),
                item.NpcWikiTitle,
                item.ItemWikiTitles);
            cb.Click += (_, _) =>
            {
                if (cb.IsChecked == true)
                    TrackTargetRequested?.Invoke(item.TargetNpc, ann, matchMode);
                else
                    UntrackSourceRequested?.Invoke(TrackEntry.MakeKey(item.TargetNpc, matchMode), sourceId);
            };
            DockPanel.SetDock(cb, Dock.Left);
            top.Children.Add(cb);

            top.Children.Add(CreateEntityLinkControl(item.TargetNpc, item.NpcWikiTitle, isItem: false, item.ZoneName, isBold: true));
            root.Children.Add(top);

            root.Children.Add(new TextBlock
            {
                Text = allZones ? $"[{item.ZoneName}] {item.Summary}" : item.Summary,
                FontSize = 11,
                Foreground = UiHelpers.TryBrush("TextSecondaryBrush", Colors.LightGray),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(22, 3, 0, 0),
            });

            if (!string.IsNullOrWhiteSpace(item.RouteNotes))
            {
                root.Children.Add(new TextBlock
                {
                    Text = item.RouteNotes,
                    FontSize = 10.5,
                    Foreground = UiHelpers.TryBrush("TextMutedBrush", Colors.Gray),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(22, 2, 0, 0),
                });
            }

            var actions = BuildStepActionStrip(item.ItemWikiTitles, item.ItemWikiTitles, item.ZoneName, item.CoordsText, [], lang);
            if (actions.Children.Count > 0)
            {
                actions.Margin = new Thickness(22, 4, 0, 0);
                root.Children.Add(actions);
            }

            card.Child = root;
            ResultsPanel.Children.Add(card);
        }
        return count;
    }

    private int BuildBisCards(
        string zoneKey,
        bool allZones,
        string query,
        HashSet<string> activeSourceIds,
        string lang)
    {
        var items = allZones ? [] : _cacheStore.GetBisForZone(zoneKey);
        if (allZones)
        {
            var all = new List<BisItemInfo>();
            foreach (var z in _cacheStore.GetZoneIndex())
                all.AddRange(_cacheStore.GetBisForZone(z.CanonicalZoneKey));
            items = all;
        }

        string selectedSlot = SlotCombo.SelectedItem as string ?? "ALL";
        var filtered = new List<BisItemInfo>();
        foreach (var item in items)
        {
            if (_instanceFilter == "Normal" && item.InstanceMode == DropInstanceType.Raid) continue;
            if (_instanceFilter == "Raid" && item.InstanceMode == DropInstanceType.Normal) continue;
            if (selectedSlot != "ALL" && !string.Equals(item.Slot, selectedSlot, StringComparison.OrdinalIgnoreCase)) continue;
            if (!MatchesClassFilter(item.Classes)) continue;
            if (!MatchesQuery(query, item.ItemName, item.DropNpc, item.Slot, item.EffectTag, string.Join(" ", item.StatLines)))
                continue;
            filtered.Add(item);
        }

        if (_bisGroupByMob)
        {
            var groups = filtered
                .Where(b => !string.IsNullOrWhiteSpace(b.DropNpc))
                .GroupBy(b => NameMatcher.FoldName(b.DropNpc), StringComparer.Ordinal)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.First().DropNpc, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var grp in groups)
            {
                var first = grp.First();
                string npcName = first.DropNpc;
                string sourceId = $"bis:mob:{NameMatcher.FoldName(npcName)}";
                bool isChecked = activeSourceIds.Contains(sourceId);
                bool hasRaid = grp.Any(x => x.InstanceMode == DropInstanceType.Raid);
                bool hasNormal = grp.Any(x => x.InstanceMode == DropInstanceType.Normal);

                var card = CreateItemCardContainer(isChecked);
                var root = new StackPanel();

                var top = new DockPanel { LastChildFill = true };
                var badges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                if (hasRaid) badges.Children.Add(CreateBadge(Strings.Get("InstanceRaid", lang), isWarn: true));
                if (hasNormal) badges.Children.Add(CreateBadge(Strings.Get("InstanceNormal", lang)));
                badges.Children.Add(CreateBadge($"{grp.Count()} BiS", isAccent: true));
                DockPanel.SetDock(badges, Dock.Right);
                top.Children.Add(badges);

                var cb = new CheckBox
                {
                    IsChecked = isChecked,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0),
                };
                string itemNames = string.Join(", ", grp.Select(x => x.ItemName).Distinct().Take(3));
                var ann = new TrackAnnotation(
                    sourceId,
                    TrackAnnotationKind.BiS,
                    "BiS",
                    Truncate(itemNames, 70),
                    first.NpcWikiTitle,
                    grp.Select(x => x.ItemWikiTitle).Distinct().ToArray());
                cb.Click += (_, _) =>
                {
                    if (cb.IsChecked == true)
                        TrackTargetRequested?.Invoke(npcName, ann, TrackMatchMode.Exact);
                    else
                        UntrackSourceRequested?.Invoke(TrackEntry.MakeKey(npcName, TrackMatchMode.Exact), sourceId);
                };
                DockPanel.SetDock(cb, Dock.Left);
                top.Children.Add(cb);
                top.Children.Add(CreateEntityLinkControl(npcName, first.NpcWikiTitle, isItem: false, first.ZoneName, isBold: true));
                root.Children.Add(top);

                var itemsWrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(22, 4, 0, 0) };
                foreach (var b in grp.Take(8))
                {
                    var chip = CreateEntityChip(b.ItemName, b.ItemWikiTitle, isItem: true, b.ZoneName, b.Slot);
                    itemsWrap.Children.Add(chip);
                }
                root.Children.Add(itemsWrap);
                card.Child = root;
                ResultsPanel.Children.Add(card);
            }
            return groups.Count;
        }

        // List by Item mode
        foreach (var b in filtered.Take(120))
        {
            bool trackable = !string.IsNullOrWhiteSpace(b.DropNpc);
            string sourceId = $"bis:item:{b.Slug}";
            bool isChecked = activeSourceIds.Contains(sourceId);

            var card = CreateItemCardContainer(isChecked);
            var root = new StackPanel();

            var top = new DockPanel { LastChildFill = true };
            var badges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (!string.IsNullOrEmpty(b.Slot)) badges.Children.Add(CreateBadge(b.Slot, isAccent: true));
            badges.Children.Add(CreateBadge(
                b.InstanceMode == DropInstanceType.Raid ? Strings.Get("InstanceRaid", lang) :
                (b.InstanceMode == DropInstanceType.Normal ? Strings.Get("InstanceNormal", lang) : "?"),
                isWarn: b.InstanceMode == DropInstanceType.Raid));
            DockPanel.SetDock(badges, Dock.Right);
            top.Children.Add(badges);

            if (trackable)
            {
                var cb = new CheckBox
                {
                    IsChecked = isChecked,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0),
                };
                string statHint = string.IsNullOrEmpty(b.Slot) ? b.ItemName : $"{b.ItemName} ({b.Slot})";
                var ann = new TrackAnnotation(
                    sourceId,
                    TrackAnnotationKind.BiS,
                    "BiS",
                    Truncate(statHint, 70),
                    b.NpcWikiTitle,
                    [b.ItemWikiTitle]);
                cb.Click += (_, _) =>
                {
                    if (cb.IsChecked == true)
                        TrackTargetRequested?.Invoke(b.DropNpc, ann, TrackMatchMode.Exact);
                    else
                        UntrackSourceRequested?.Invoke(TrackEntry.MakeKey(b.DropNpc, TrackMatchMode.Exact), sourceId);
                };
                DockPanel.SetDock(cb, Dock.Left);
                top.Children.Add(cb);
            }

            top.Children.Add(CreateEntityLinkControl(b.ItemName, b.ItemWikiTitle, isItem: true, b.ZoneName, isBold: true));
            root.Children.Add(top);

            if (trackable)
            {
                var npcRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(22, 3, 0, 0) };
                npcRow.Children.Add(new TextBlock
                {
                    Text = Strings.Get("BisDropsFromPrefix", lang),
                    FontSize = 11,
                    Foreground = UiHelpers.TryBrush("TextMutedBrush", Colors.Gray),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 4, 0),
                });
                npcRow.Children.Add(CreateEntityLinkControl(b.DropNpc, b.NpcWikiTitle, isItem: false, b.ZoneName, isBold: false));
                root.Children.Add(npcRow);
            }

            string statPreview = string.Join(" · ", b.StatLines.Where(l => !l.StartsWith("Slot:", StringComparison.OrdinalIgnoreCase) && !l.StartsWith("Drops From:", StringComparison.OrdinalIgnoreCase)).Take(3));
            if (!string.IsNullOrEmpty(statPreview))
            {
                root.Children.Add(new TextBlock
                {
                    Text = statPreview,
                    FontSize = 10.5,
                    Foreground = UiHelpers.TryBrush("TextSecondaryBrush", Colors.LightGray),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(trackable ? 22 : 0, 2, 0, 0),
                });
            }

            card.Child = root;
            ResultsPanel.Children.Add(card);
        }
        return filtered.Count;
    }

    private bool MatchesInstanceFilter(bool isRaid) => _instanceFilter switch
    {
        "Normal" => !isRaid,
        "Raid" => isRaid,
        _ => true,
    };

    private bool MatchesClassFilter(IReadOnlyList<string> itemClasses)
    {
        if (_selectedClasses.Count == AllClassCodes.Length) return true;
        if (_selectedClasses.Count == 0) return false;
        if (itemClasses.Count == 0) return true;
        foreach (string c in itemClasses)
        {
            if (c.Equals("ALL", StringComparison.OrdinalIgnoreCase) || _selectedClasses.Contains(c))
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

    private Border CreateItemCardContainer(bool isTracked) => new()
    {
        Background = UiHelpers.TryBrush(isTracked ? "RowTrackedBrush" : "RowBgBrush", Colors.Transparent),
        BorderBrush = UiHelpers.TryBrush(isTracked ? "AccentBrush" : "DividerBrush", Colors.Gray),
        BorderThickness = new Thickness(isTracked ? 1 : 0, isTracked ? 1 : 0, isTracked ? 1 : 0, 1),
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(8, 6, 8, 6),
        Margin = new Thickness(0, 0, 0, 5),
    };

    private Border CreateBadge(string text, bool isAccent = false, bool isWarn = false)
    {
        var bg = isWarn ? UiHelpers.TryBrush("WarnSoftBrush") : (isAccent ? UiHelpers.TryBrush("AccentSoftBrush") : UiHelpers.TryBrush("CardBgBrush"));
        var fg = isWarn ? UiHelpers.TryBrush("WarnBrush") : (isAccent ? UiHelpers.TryBrush("AccentBrush") : UiHelpers.TryBrush("TextMutedBrush"));
        return new Border
        {
            Background = bg,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 1, 5, 1),
            Margin = new Thickness(4, 0, 0, 0),
            Child = new TextBlock { Text = text, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = fg },
        };
    }

    private FrameworkElement CreateEntityLinkControl(string label, string? wikiTitle, bool isItem, string zoneName, bool isBold)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var txt = new TextBlock
        {
            Text = label,
            FontSize = isBold ? 12 : 11,
            FontWeight = isBold ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = UiHelpers.TryBrush("TextPrimaryBrush", Colors.White),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
        };

        txt.MouseEnter += (_, _) =>
        {
            if (isItem) _hoverService.ScheduleItemHover(txt, label, wikiTitle, zoneName);
            else _hoverService.ScheduleNpcHover(txt, label, wikiTitle, null, zoneName);
        };
        txt.MouseLeave += (_, _) => _hoverService.CancelOrScheduleClose();
        sp.Children.Add(txt);

        if (!string.IsNullOrWhiteSpace(wikiTitle) || !isItem)
        {
            var linkBtn = new Button
            {
                Style = (Style)FindResource("IconBtn"),
                Width = 18,
                Height = 18,
                Padding = new Thickness(2),
                Margin = new Thickness(3, 0, 0, 0),
                ToolTip = Strings.Get("TipOpenWiki", _settings.Language),
                Content = new System.Windows.Shapes.Path
                {
                    Data = IconPaths.ExternalLink,
                    Stroke = UiHelpers.TryBrush("InfoBrush", Colors.SkyBlue),
                    StrokeThickness = 1.6,
                    Width = 10,
                    Height = 10,
                    Stretch = Stretch.Uniform,
                },
            };
            linkBtn.Click += (_, e) =>
            {
                e.Handled = true;
                WikiLauncher.OpenTitle(wikiTitle ?? label);
            };
            sp.Children.Add(linkBtn);
        }

        return sp;
    }

    private FrameworkElement CreateEntityChip(string itemName, string? wikiTitle, bool isItem, string zoneName, string? slot)
    {
        string display = string.IsNullOrEmpty(slot) ? itemName : $"{itemName} [{slot}]";
        var btn = new Button
        {
            Style = (Style)FindResource("ActionBtn"),
            Height = 20,
            Padding = new Thickness(6, 0, 6, 0),
            Margin = new Thickness(0, 0, 4, 3),
            FontSize = 10.5,
            FontWeight = FontWeights.Normal,
            Content = display,
        };
        btn.MouseEnter += (_, _) => _hoverService.ScheduleItemHover(btn, itemName, wikiTitle, zoneName);
        btn.MouseLeave += (_, _) => _hoverService.CancelOrScheduleClose();
        btn.Click += (_, e) =>
        {
            e.Handled = true;
            WikiLauncher.OpenTitle(wikiTitle ?? itemName);
        };
        return btn;
    }

    private WrapPanel BuildStepActionStrip(
        IReadOnlyList<string> items,
        IReadOnlyList<string> itemWikis,
        string zoneName,
        string coords,
        IReadOnlyList<string> sayPhrases,
        string lang)
    {
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < items.Count; i++)
        {
            string item = items[i];
            string? wiki = i < itemWikis.Count ? itemWikis[i] : item;
            wrap.Children.Add(CreateEntityChip(item, wiki, isItem: true, zoneName, null));
        }

        if (!string.IsNullOrWhiteSpace(coords))
        {
            var locBtn = new Button
            {
                Style = (Style)FindResource("ActionBtn"),
                Height = 20,
                Padding = new Thickness(6, 0, 6, 0),
                Margin = new Thickness(0, 0, 4, 3),
                FontSize = 10,
                Content = $"/loc {coords}",
                ToolTip = Strings.Get("TipCopyHitLoc", lang),
            };
            locBtn.Click += (_, _) =>
            {
                if (ClipboardHelper.TrySetText($"/loc {coords}"))
                    CopiedToastRequested?.Invoke($"/loc {coords}");
            };
            wrap.Children.Add(locBtn);
        }

        if (sayPhrases.Count > 0)
        {
            string phrase = sayPhrases[0];
            var sayBtn = new Button
            {
                Style = (Style)FindResource("ActionBtn"),
                Height = 20,
                Padding = new Thickness(6, 0, 6, 0),
                Margin = new Thickness(0, 0, 4, 3),
                FontSize = 10,
                Content = $"/say {Truncate(phrase, 24)}",
                ToolTip = phrase,
            };
            sayBtn.Click += (_, _) =>
            {
                if (ClipboardHelper.TrySetText(phrase))
                    CopiedToastRequested?.Invoke(phrase);
            };
            wrap.Children.Add(sayBtn);
        }

        return wrap;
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
            if ((aa?.Count ?? 0) != (ba?.Count ?? 0)) return false;
        }
        return true;
    }

    // ---- Events ----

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

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        Width = Math.Clamp(Width + e.HorizontalChange, MinWidth, 1200);
        Height = Math.Clamp(Height + e.VerticalChange, MinHeight, 1200);
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Hide();

    private void Tab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string tag } && Enum.TryParse<GuideTabKind>(tag, out var next))
        {
            _activeTab = next;
            SyncTabAndFilterChrome();
            RebuildResults();
        }
    }

    private void InstanceFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string mode })
        {
            _instanceFilter = mode;
            SyncTabAndFilterChrome();
            RebuildResults();
        }
    }

    private void FilterControl_Changed(object sender, RoutedEventArgs e) => RebuildResults();

    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        FilterPlaceholder.Visibility = string.IsNullOrEmpty(FilterBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        RebuildResults();
    }

    private void FilterBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Escape)
        {
            OverlayFocusBehavior.ReturnFocusToGame(_latestSnapshot?.GameWindowHandle ?? IntPtr.Zero);
            e.Handled = true;
        }
    }

    private void SlotCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) RebuildResults();
    }

    private void BtnBisGroupMode_Click(object sender, RoutedEventArgs e)
    {
        _bisGroupByMob = !_bisGroupByMob;
        BtnBisGroupMode.Content = Strings.Get(_bisGroupByMob ? "BisGroupByMob" : "BisListByItem", _settings.Language);
        RebuildResults();
    }

    private void BtnClassAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var b in _classButtons)
        {
            b.IsChecked = true;
            if (b.Tag is string c) _selectedClasses.Add(c);
        }
        RebuildResults();
    }

    private void BtnClassNone_Click(object sender, RoutedEventArgs e)
    {
        _selectedClasses.Clear();
        foreach (var b in _classButtons) b.IsChecked = false;
        RebuildResults();
    }

    private void BtnRaceAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var b in _raceButtons)
        {
            b.IsChecked = true;
            if (b.Tag is string r) _selectedRaces.Add(r);
        }
        RebuildResults();
    }

    private void BtnRaceNone_Click(object sender, RoutedEventArgs e)
    {
        _selectedRaces.Clear();
        foreach (var b in _raceButtons) b.IsChecked = false;
        RebuildResults();
    }

    private void BtnSyncZone_Click(object sender, RoutedEventArgs e)
    {
        if (_smokeTestMode) return;
        ZoneIdentity? zid = null;
        if (_latestSnapshot is { State: TrackerConnectionState.Connected } s)
            zid = ZoneAliasRegistry.Resolve(s.ZoneFile, s.MapZoneFile, s.ZoneName, s.HeldName, s.InstanceId);

        var scope = zid is not null ? CacheSyncScope.CurrentZone : CacheSyncScope.Epic;
        _ = Task.Run(() => _syncService.SyncManualAsync(scope, zid));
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
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
        }
    }
}
