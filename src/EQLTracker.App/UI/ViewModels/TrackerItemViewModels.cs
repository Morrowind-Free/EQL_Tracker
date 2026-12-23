using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using EQLTracker.App.UI.Controls;
using EQLTracker.Core.Localization;
using EQLTracker.Core.Memory;
using EQLTracker.Core.Tracking;

namespace EQLTracker.App.UI.ViewModels;

public abstract class ObservableItem : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
}

public sealed class SpawnItemVm : ObservableItem
{
    private bool _isTracked;
    private string _levelText = string.Empty;
    private string _directionText = string.Empty;
    private string _distanceText = string.Empty;
    private string _displayLabel = string.Empty;
    private string _noteText = string.Empty;
    private bool _hasNote;
    private string _wikiTitle = string.Empty;
    private string _coordsText = string.Empty;
    private Brush _rowBg = Brushes.Transparent;
    private Brush _accentRuleBrush = Brushes.Transparent;
    private Brush _starBrush = Brushes.Gray;
    private Brush _kindDotBrush = Brushes.Gray;
    private Brush _noteBrush = Brushes.Gray;
    private FontWeight _nameWeight = FontWeights.Normal;

    private bool _hasInitialized;
    private int _lastLevel = int.MinValue;
    private DirectionSlice _lastSlice;
    private VerticalPitch _lastPitch;
    private int _lastDistInt = int.MinValue;
    private int _lastYInt = int.MinValue;
    private int _lastXInt = int.MinValue;
    private int _lastZInt = int.MinValue;
    private string _lastLang = string.Empty;
    private string _lastNameMode = string.Empty;
    private int _lastThemeVersion = int.MinValue;
    private SpawnKind _lastKind;
    private bool _lastTracked;

    public uint SpawnId { get; }

    public SpawnItemVm(uint spawnId) => SpawnId = spawnId;

    public SpawnRow Row { get; private set; } = null!;
    public IReadOnlyList<TrackAnnotation>? ActiveAnnotations { get; private set; }
    public bool IsTracked { get => _isTracked; private set => SetField(ref _isTracked, value); }
    public string LevelText { get => _levelText; private set => SetField(ref _levelText, value); }
    public string DirectionText { get => _directionText; private set => SetField(ref _directionText, value); }
    public string DistanceText { get => _distanceText; private set => SetField(ref _distanceText, value); }
    public string DisplayLabel { get => _displayLabel; private set => SetField(ref _displayLabel, value); }
    public string NoteText { get => _noteText; private set => SetField(ref _noteText, value); }
    public bool HasNote { get => _hasNote; private set => SetField(ref _hasNote, value); }
    public string WikiTitle { get => _wikiTitle; private set => SetField(ref _wikiTitle, value); }
    public string CoordsText { get => _coordsText; private set => SetField(ref _coordsText, value); }
    public Brush RowBg { get => _rowBg; private set => SetField(ref _rowBg, value); }
    public Brush AccentRuleBrush { get => _accentRuleBrush; private set => SetField(ref _accentRuleBrush, value); }
    public Brush StarBrush { get => _starBrush; private set => SetField(ref _starBrush, value); }
    public Brush KindDotBrush { get => _kindDotBrush; private set => SetField(ref _kindDotBrush, value); }
    public Brush NoteBrush { get => _noteBrush; private set => SetField(ref _noteBrush, value); }
    public FontWeight NameWeight { get => _nameWeight; private set => SetField(ref _nameWeight, value); }

    internal static int SafeRoundInt(double value) =>
        double.IsFinite(value) ? (int)Math.Clamp(Math.Round(value), int.MinValue + 1, int.MaxValue - 1) : 0;

    public void UpdateFromRow(
        SpawnRow row,
        bool isTracked,
        string nameMode,
        string lang,
        int themeVersion,
        Brush rowBg,
        Brush accentRuleBrush,
        Brush starBrush,
        Brush kindDotBrush,
        string noteText = "",
        string? wikiTitle = null,
        IReadOnlyList<TrackAnnotation>? annotations = null,
        Brush? noteBrush = null)
    {
        Row = row;
        ActiveAnnotations = annotations;
        bool init = !_hasInitialized;

        if (init || row.Level != _lastLevel)
        {
            _lastLevel = row.Level;
            LevelText = row.Level > 0 ? $"Lv{row.Level}" : "—";
        }

        if (init || row.Direction.Slice != _lastSlice || row.Direction.Pitch != _lastPitch ||
            !string.Equals(lang, _lastLang, StringComparison.Ordinal))
        {
            _lastSlice = row.Direction.Slice;
            _lastPitch = row.Direction.Pitch;
            DirectionText = $"{row.Direction.ArrowGlyph} {Strings.DirectionPhrase(row.Direction, lang)}";
        }

        int distInt = SafeRoundInt(row.Distance);
        if (init || distInt != _lastDistInt)
        {
            _lastDistInt = distInt;
            DistanceText = $"{distInt}";
        }

        string label = row.Label(nameMode);
        if (init || !string.Equals(nameMode, _lastNameMode, StringComparison.Ordinal) ||
            !string.Equals(_displayLabel, label, StringComparison.Ordinal))
        {
            _lastNameMode = nameMode;
            DisplayLabel = label;
        }

        int yI = SafeRoundInt(row.Y);
        int xI = SafeRoundInt(row.X);
        int zI = SafeRoundInt(row.Z);
        if (init || yI != _lastYInt || xI != _lastXInt || zI != _lastZInt)
        {
            _lastYInt = yI;
            _lastXInt = xI;
            _lastZInt = zI;
            CoordsText = $"{yI}, {xI}, {zI}";
        }

        if (init || isTracked != _lastTracked || row.Kind != _lastKind || themeVersion != _lastThemeVersion)
        {
            _lastTracked = isTracked;
            _lastKind = row.Kind;
            _lastThemeVersion = themeVersion;
            IsTracked = isTracked;
            RowBg = rowBg;
            AccentRuleBrush = accentRuleBrush;
            StarBrush = starBrush;
            KindDotBrush = kindDotBrush;
            NameWeight = isTracked ? FontWeights.SemiBold : FontWeights.Normal;
        }

        string safeNote = noteText ?? string.Empty;
        if (!string.Equals(_noteText, safeNote, StringComparison.Ordinal))
        {
            NoteText = safeNote;
            HasNote = safeNote.Length > 0;
        }
        string safeWiki = !string.IsNullOrWhiteSpace(wikiTitle) ? wikiTitle! : row.DisplayName;
        if (!string.Equals(_wikiTitle, safeWiki, StringComparison.Ordinal))
            WikiTitle = safeWiki;
        if (noteBrush is not null && !ReferenceEquals(_noteBrush, noteBrush))
            NoteBrush = noteBrush;

        _lastLang = lang;
        _hasInitialized = true;
    }
}

public sealed class TrackedHitVm : ObservableItem
{
    private string _untrackKey = string.Empty;
    private string _directionText = string.Empty;
    private string _distanceText = string.Empty;
    private string _nameText = string.Empty;
    private string _noteText = string.Empty;
    private bool _hasNote;
    private string _wikiTitle = string.Empty;
    private string _rawName = string.Empty;
    private string _locText = string.Empty;
    private string _copyTooltip = string.Empty;
    private string _untrackTooltip = string.Empty;

    private bool _hasInitialized;
    private DirectionSlice _lastSlice;
    private VerticalPitch _lastPitch;
    private int _lastDistInt = int.MinValue;
    private int _lastYCentis = int.MinValue;
    private int _lastXCentis = int.MinValue;
    private int _lastZCentis = int.MinValue;
    private int _lastLevel = int.MinValue;
    private string _lastRawLabel = string.Empty;
    private string _lastLang = string.Empty;
    private string _lastUntrackTipBase = string.Empty;
    private string _lastRuleLabel = string.Empty;
    private TrackMatchMode _lastRuleMode = (TrackMatchMode)(-1);

    private TrackedHit? _hit;
    private LiveSpawnContext? _liveContextCache;
    private uint _liveContextSpawnId;
    private double _liveContextDist;
    private string _liveContextDir = string.Empty;
    private int _liveContextLevel = int.MinValue;
    private float _liveContextY;
    private float _liveContextX;
    private float _liveContextZ;

    public uint SpawnId { get; }

    public TrackedHitVm(uint spawnId) => SpawnId = spawnId;

    public IReadOnlyList<TrackAnnotation>? ActiveAnnotations { get; private set; }
    public LiveSpawnContext? LiveContext
    {
        get
        {
            var h = _hit;
            if (h is null) return null;
            if (_liveContextCache is null ||
                _liveContextSpawnId != h.SpawnId ||
                _liveContextLevel != h.Level ||
                _liveContextY != h.Y ||
                _liveContextX != h.X ||
                _liveContextZ != h.Z ||
                !string.Equals(_liveContextDir, _directionText, StringComparison.Ordinal) ||
                Math.Abs(_liveContextDist - h.Distance) >= 0.5)
            {
                _liveContextSpawnId = h.SpawnId;
                _liveContextLevel = h.Level;
                _liveContextY = h.Y;
                _liveContextX = h.X;
                _liveContextZ = h.Z;
                _liveContextDist = h.Distance;
                _liveContextDir = _directionText;
                _liveContextCache = new LiveSpawnContext(
                    h.DisplayName,
                    h.InternalName,
                    h.Kind,
                    h.SpawnId,
                    h.Level,
                    null,
                    h.Y,
                    h.X,
                    h.Z,
                    h.Distance,
                    _directionText);
            }
            return _liveContextCache;
        }
    }
    public string UntrackKey { get => _untrackKey; private set => SetField(ref _untrackKey, value); }
    public string DirectionText { get => _directionText; private set => SetField(ref _directionText, value); }
    public string DistanceText { get => _distanceText; private set => SetField(ref _distanceText, value); }
    public string NameText { get => _nameText; private set => SetField(ref _nameText, value); }
    public string NoteText { get => _noteText; private set => SetField(ref _noteText, value); }
    public bool HasNote { get => _hasNote; private set => SetField(ref _hasNote, value); }
    public string WikiTitle { get => _wikiTitle; private set => SetField(ref _wikiTitle, value); }
    public string RawName { get => _rawName; private set => SetField(ref _rawName, value); }
    public string LocText { get => _locText; private set => SetField(ref _locText, value); }
    public string CopyTooltip { get => _copyTooltip; private set => SetField(ref _copyTooltip, value); }
    public string UntrackTooltip { get => _untrackTooltip; private set => SetField(ref _untrackTooltip, value); }

    public void UpdateFromHitWithRule(
        TrackedHit hit,
        string nameMode,
        string lang,
        string copyTooltip,
        string untrackPrefix,
        string noteText = "",
        string? wikiTitle = null)
    {
        if (!_hasInitialized ||
            !string.Equals(_lastUntrackTipBase, untrackPrefix, StringComparison.Ordinal) ||
            _lastRuleMode != hit.MatchedMode ||
            !string.Equals(_lastRuleLabel, hit.MatchedLabel, StringComparison.Ordinal))
        {
            _lastUntrackTipBase = untrackPrefix;
            _lastRuleMode = hit.MatchedMode;
            _lastRuleLabel = hit.MatchedLabel;
            string ruleTag = hit.MatchedMode == TrackMatchMode.Contains ? $"~{hit.MatchedLabel}" : hit.MatchedLabel;
            UntrackTooltip = $"{untrackPrefix} ({ruleTag})";
        }
        UpdateFromHit(hit, nameMode, lang, copyTooltip, UntrackTooltip, noteText, wikiTitle);
    }

    public void UpdateFromHit(
        TrackedHit hit,
        string nameMode,
        string lang,
        string copyTooltip,
        string untrackTooltip,
        string noteText = "",
        string? wikiTitle = null)
    {
        bool init = !_hasInitialized;
        _hit = hit;
        ActiveAnnotations = hit.Annotations;
        UntrackKey = string.IsNullOrEmpty(hit.MatchedEntryKey) ? hit.MatchedLabel : hit.MatchedEntryKey;

        if (init || hit.Direction.Slice != _lastSlice || hit.Direction.Pitch != _lastPitch ||
            !string.Equals(lang, _lastLang, StringComparison.Ordinal))
        {
            _lastSlice = hit.Direction.Slice;
            _lastPitch = hit.Direction.Pitch;
            DirectionText = $"{hit.Direction.ArrowGlyph} {Strings.DirectionPhrase(hit.Direction, lang)}";
        }

        int distInt = SpawnItemVm.SafeRoundInt(hit.Distance);
        if (init || distInt != _lastDistInt)
        {
            _lastDistInt = distInt;
            DistanceText = $"{distInt}";
        }

        string rawName = hit.Label(nameMode);
        int yc = SpawnItemVm.SafeRoundInt(hit.Y * 100.0);
        int xc = SpawnItemVm.SafeRoundInt(hit.X * 100.0);
        int zc = SpawnItemVm.SafeRoundInt(hit.Z * 100.0);
        bool locChanged = init || yc != _lastYCentis || xc != _lastXCentis || zc != _lastZCentis;
        if (init || hit.Level != _lastLevel || !string.Equals(rawName, _lastRawLabel, StringComparison.Ordinal))
        {
            _lastLevel = hit.Level;
            _lastRawLabel = rawName;
            NameText = hit.Level > 0 ? $"Lv{hit.Level} {rawName}" : rawName;
        }

        if (locChanged)
        {
            _lastYCentis = yc;
            _lastXCentis = xc;
            _lastZCentis = zc;
            LocText = $"{hit.Y:F2}, {hit.X:F2}, {hit.Z:F2}";
        }

        CopyTooltip = copyTooltip;
        UntrackTooltip = untrackTooltip;
        string safeNote = noteText ?? string.Empty;
        if (!string.Equals(_noteText, safeNote, StringComparison.Ordinal))
        {
            NoteText = safeNote;
            HasNote = safeNote.Length > 0;
        }
        string safeRaw = string.IsNullOrEmpty(hit.DisplayName) ? rawName : hit.DisplayName;
        if (!string.Equals(_rawName, safeRaw, StringComparison.Ordinal))
            RawName = safeRaw;
        string safeWiki = !string.IsNullOrWhiteSpace(wikiTitle) ? wikiTitle! : safeRaw;
        if (!string.Equals(_wikiTitle, safeWiki, StringComparison.Ordinal))
            WikiTitle = safeWiki;
        _lastLang = lang;
        _hasInitialized = true;
    }
}

public sealed class MissingTrackedVm : ObservableItem
{
    private string _display = string.Empty;
    private string _untrackTooltip = string.Empty;
    private string _noteText = string.Empty;
    private bool _hasNote;
    private string _wikiTitle = string.Empty;

    private string _lastDisplayPrefix = string.Empty;
    private string _lastDisplayTag = string.Empty;

    public string EntryKey { get; }

    public MissingTrackedVm(string entryKey) => EntryKey = entryKey;

    public IReadOnlyList<TrackAnnotation>? ActiveAnnotations { get; private set; }
    public string Display { get => _display; private set => SetField(ref _display, value); }
    public string UntrackTooltip { get => _untrackTooltip; private set => SetField(ref _untrackTooltip, value); }
    public string NoteText { get => _noteText; private set => SetField(ref _noteText, value); }
    public bool HasNote { get => _hasNote; private set => SetField(ref _hasNote, value); }
    public string WikiTitle { get => _wikiTitle; private set => SetField(ref _wikiTitle, value); }

    public void UpdateFromPrefix(
        string waitingPrefix,
        string displayTag,
        string untrackTooltip,
        string noteText = "",
        string wikiTitle = "",
        IReadOnlyList<TrackAnnotation>? activeAnnotations = null)
    {
        if (string.IsNullOrEmpty(_display) ||
            !string.Equals(_lastDisplayPrefix, waitingPrefix, StringComparison.Ordinal) ||
            !string.Equals(_lastDisplayTag, displayTag, StringComparison.Ordinal))
        {
            _lastDisplayPrefix = waitingPrefix;
            _lastDisplayTag = displayTag;
            Display = $"{waitingPrefix} {displayTag}";
        }
        UpdateFrom(Display, untrackTooltip, noteText, wikiTitle, activeAnnotations);
    }

    public void UpdateFrom(
        string display,
        string untrackTooltip,
        string noteText = "",
        string wikiTitle = "",
        IReadOnlyList<TrackAnnotation>? activeAnnotations = null)
    {
        Display = display;
        UntrackTooltip = untrackTooltip;
        ActiveAnnotations = activeAnnotations;
        string safeNote = noteText ?? string.Empty;
        if (!string.Equals(_noteText, safeNote, StringComparison.Ordinal))
        {
            NoteText = safeNote;
            HasNote = safeNote.Length > 0;
        }
        if (!string.Equals(_wikiTitle, wikiTitle, StringComparison.Ordinal))
            WikiTitle = wikiTitle;
    }
}

public static class CollectionReconciler
{
    /// <summary>
    /// Reconciles an ObservableCollection in place by key, reusing existing VM instances
    /// so WPF never tears down live visual containers or buttons during 250ms ticks.
    /// </summary>
    public static void Sync<TVm, TSpec, TKey>(
        ObservableCollection<TVm> target,
        IReadOnlyList<TSpec> incoming,
        Func<TVm, TKey> vmKey,
        Func<TSpec, TKey> specKey,
        Func<TKey, TVm> createVm,
        Action<TVm, TSpec> updateVm) where TKey : notnull
    {
        if (incoming.Count == 0)
        {
            if (target.Count > 0)
                target.Clear();
            return;
        }

        var cmp = EqualityComparer<TKey>.Default;

        // Zero-allocation fast path when item count and order are completely unchanged
        if (target.Count == incoming.Count)
        {
            bool sameOrder = true;
            for (int i = 0; i < incoming.Count; i++)
            {
                if (!cmp.Equals(vmKey(target[i]), specKey(incoming[i])))
                {
                    sameOrder = false;
                    break;
                }
            }
            if (sameOrder)
            {
                for (int i = 0; i < incoming.Count; i++)
                    updateVm(target[i], incoming[i]);
                return;
            }
        }

        var incomingKeys = new HashSet<TKey>(incoming.Count);
        for (int i = 0; i < incoming.Count; i++)
            incomingKeys.Add(specKey(incoming[i]));

        int retained = 0;
        for (int i = 0; i < target.Count; i++)
        {
            if (incomingKeys.Contains(vmKey(target[i])))
                retained++;
        }

        if (retained == 0 && target.Count > 0)
        {
            target.Clear();
        }
        else if (retained < target.Count)
        {
            for (int i = target.Count - 1; i >= 0; i--)
            {
                if (!incomingKeys.Contains(vmKey(target[i])))
                    target.RemoveAt(i);
            }
        }

        var existingByKey = new Dictionary<TKey, TVm>(target.Count);
        for (int i = 0; i < target.Count; i++)
        {
            var vm = target[i];
            existingByKey[vmKey(vm)] = vm;
        }

        var processed = new HashSet<TKey>(incoming.Count);
        int dst = 0;
        for (int i = 0; i < incoming.Count; i++)
        {
            var spec = incoming[i];
            var key = specKey(spec);
            if (!processed.Add(key))
                continue;

            if (existingByKey.TryGetValue(key, out var vm))
            {
                updateVm(vm, spec);
                if (dst >= target.Count || !cmp.Equals(vmKey(target[dst]), key))
                {
                    int currentIdx = -1;
                    for (int j = dst + 1; j < target.Count; j++)
                    {
                        if (cmp.Equals(vmKey(target[j]), key))
                        {
                            currentIdx = j;
                            break;
                        }
                    }
                    if (currentIdx > dst)
                        target.Move(currentIdx, dst);
                }
            }
            else
            {
                var created = createVm(key);
                updateVm(created, spec);
                target.Insert(dst, created);
                existingByKey[key] = created;
            }
            dst++;
        }
    }
}
