using System.Text.Json;
using System.Text.Json.Serialization;
using EQLTracker.Core.Data;
using EQLTracker.Core.Map;
using EQLTracker.Core.Tracking;
using EQLTracker.Core.UI;
using EQLTracker.Core.Updates;

namespace EQLTracker.Core.Config;

public sealed record TrackRuleSetting(
    string Label,
    string MatchMode = "exact",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<TrackAnnotation>? Annotations = null)
{
    public TrackMatchMode ToMatchMode() =>
        string.Equals(MatchMode, "contains", StringComparison.OrdinalIgnoreCase)
            ? TrackMatchMode.Contains
            : TrackMatchMode.Exact;

    public static TrackRuleSetting FromEntry(TrackEntry entry) =>
        new(
            entry.Label,
            entry.MatchMode == TrackMatchMode.Contains ? "contains" : "exact",
            entry.Annotations is { Count: > 0 } ? entry.Annotations.ToArray() : null);
}

public sealed record AppSettings
{
    public string Theme { get; init; } = "Dark";
    public string AccentColor { get; init; } = "Default";
    public string Language { get; init; } = "zh-CN";
    public double BackgroundOpacity { get; init; } = 0.88;
    public bool Topmost { get; init; } = true;
    public bool SoundEnabled { get; init; } = true;
    public bool Collapsed { get; init; } = false;
    public bool PauseWhenCollapsed { get; init; } = true;
    public bool AdaptiveRefresh { get; init; } = true;
    public bool ShowDonateButton { get; init; } = true;
    public bool BackgroundCacheEnabled { get; init; } = true;
    public bool AutoCheckUpdates { get; init; } = true;
    public string SkippedUpdateVersion { get; init; } = string.Empty;
    public DateTimeOffset? LastUpdateCheckUtc { get; init; }
    public string UpdateDownloadMirror { get; init; } = "direct";
    public string UpdateCustomMirrorPrefix { get; init; } = string.Empty;

    public double? WindowLeft { get; init; }
    public double? WindowTop { get; init; }
    public double WindowWidth { get; init; } = 560;
    public double WindowHeight { get; init; } = 640;

    public string NameMode { get; init; } = "display";
    public string SortBy { get; init; } = "distance";
    public bool SortAscending { get; init; } = true;
    public bool TrackedOnTop { get; init; } = true;

    public bool ShowMob { get; init; } = true;
    public bool ShowPlayer { get; init; } = true;
    public bool ShowPet { get; init; } = false;
    public bool OnlyTracked { get; init; } = false;

    public int? LevelMin { get; init; }
    public int? LevelMax { get; init; }
    public double? DistMin { get; init; }
    public double? DistMax { get; init; }
    public string Contain { get; init; } = string.Empty;
    public string Exclude { get; init; } = string.Empty;

    public bool MiniMapOpen { get; init; } = false;
    public double? MiniMapLeft { get; init; }
    public double? MiniMapTop { get; init; }
    public double MiniMapWidth { get; init; } = 360;
    public double MiniMapHeight { get; init; } = 360;
    public double MiniMapZoom { get; init; } = 1.0;
    public bool MiniMapAutoCenter { get; init; } = true;
    public bool MiniMapShowLabels { get; init; } = true;
    public bool MiniMapShowAllSpawns { get; init; } = false;
    public string MiniMapPack { get; init; } = "Default";
    public string MiniMapLabelMode { get; init; } = "smart";
    public double MiniMapLabelFontSize { get; init; } = 10.0;
    public bool MiniMapHeightFilterEnabled { get; init; } = false;
    public double MiniMapHeightRange { get; init; } = MiniMapHeightFilter.DefaultRange;
    public string BisEra { get; init; } = "kunark55";
    public bool BisOnlyGlobalTop { get; init; } = true;

    public double? GuideWindowLeft { get; init; }
    public double? GuideWindowTop { get; init; }
    public double GuideWindowWidth { get; init; } = 480;
    public double GuideWindowHeight { get; init; } = 560;
    public double? SettingsWindowLeft { get; init; }
    public double? SettingsWindowTop { get; init; }
    public double? DonateWindowLeft { get; init; }
    public double? DonateWindowTop { get; init; }

    public IReadOnlyList<string>? GuideSelectedClasses { get; init; }
    public IReadOnlyList<string>? GuideEpicSelectedClasses { get; init; }
    public IReadOnlyList<string>? GuideBisSelectedClasses { get; init; }
    public IReadOnlyList<string>? GuideSelectedRaces { get; init; }

    public IReadOnlyList<string> ColumnOrder { get; init; } = DefaultColumnOrder;
    public IReadOnlyDictionary<string, double> ColumnWidths { get; init; } = DefaultColumnWidths;
    public IReadOnlyDictionary<string, IReadOnlyList<TrackRuleSetting>> ZoneTrackPresets { get; init; } = DefaultZoneTrackPresets;

    public static readonly string[] DefaultColumnOrder = ["Star", "Level", "Direction", "Distance", "Name", "Coords"];

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<TrackRuleSetting>> DefaultZoneTrackPresets =
        new Dictionary<string, IReadOnlyList<TrackRuleSetting>>(StringComparer.OrdinalIgnoreCase);

    public static readonly IReadOnlyDictionary<string, double> DefaultColumnWidths =
        new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["Star"] = 28,
            ["Level"] = 38,
            ["Direction"] = 84,
            ["Distance"] = 48,
            ["Name"] = 175,
            ["Coords"] = 118,
        };

    public AppSettings Clamp() => this with
    {
        Theme = Theme is "Light" or "Dark" ? Theme : "Dark",
        AccentColor = ThemePalettes.NormalizeAccentName(AccentColor),
        Language = Language is "en-US" or "zh-CN" ? Language : "zh-CN",
        SkippedUpdateVersion = (SkippedUpdateVersion ?? string.Empty).Trim(),
        UpdateDownloadMirror = AppUpdateService.NormalizeMirrorMode(UpdateDownloadMirror),
        UpdateCustomMirrorPrefix = (UpdateCustomMirrorPrefix ?? string.Empty).Trim(),
        BackgroundOpacity = Math.Clamp(double.IsFinite(BackgroundOpacity) ? BackgroundOpacity : 0.88, 0.35, 0.98),
        WindowLeft = WindowLeft is double wl && double.IsFinite(wl) ? wl : null,
        WindowTop = WindowTop is double wt && double.IsFinite(wt) ? wt : null,
        WindowWidth = Math.Clamp(double.IsFinite(WindowWidth) ? WindowWidth : 560, 380, 1400),
        WindowHeight = Math.Clamp(double.IsFinite(WindowHeight) ? WindowHeight : 640, 320, 1400),
        NameMode = NameMode is "internal" or "display" ? NameMode : "display",
        SortBy = SortBy is "distance" or "level" or "name" ? SortBy : "distance",
        LevelMin = LevelMin is int lMin ? Math.Clamp(lMin, 0, 255) : null,
        LevelMax = LevelMax is int lMax ? Math.Clamp(lMax, 0, 255) : null,
        DistMin = DistMin is double dMin && double.IsFinite(dMin) ? Math.Max(0, dMin) : null,
        DistMax = DistMax is double dMax && double.IsFinite(dMax) ? Math.Max(0, dMax) : null,
        Contain = Contain ?? string.Empty,
        Exclude = Exclude ?? string.Empty,
        MiniMapLeft = MiniMapLeft is double ml && double.IsFinite(ml) ? ml : null,
        MiniMapTop = MiniMapTop is double mt && double.IsFinite(mt) ? mt : null,
        MiniMapWidth = Math.Clamp(double.IsFinite(MiniMapWidth) ? MiniMapWidth : 360, 300, 1200),
        MiniMapHeight = Math.Clamp(double.IsFinite(MiniMapHeight) ? MiniMapHeight : 360, 240, 1200),
        MiniMapZoom = Math.Clamp(double.IsFinite(MiniMapZoom) ? MiniMapZoom : 1.0, 0.2, 20.0),
        MiniMapPack = EqMapLoader.NormalizePackName(MiniMapPack),
        MiniMapLabelMode = MiniMapLabelMode is "smart" or "nearest_per_name" or "compact_all" ? MiniMapLabelMode : "smart",
        MiniMapLabelFontSize = Math.Clamp(double.IsFinite(MiniMapLabelFontSize) ? MiniMapLabelFontSize : 10.0, 8.5, 12.0),
        MiniMapHeightRange = MiniMapHeightFilter.ClampRange(MiniMapHeightRange),
        BisEra = BisEra is "kunark55" or "classic50" ? BisEra : "kunark55",
        GuideWindowLeft = GuideWindowLeft is double gl && double.IsFinite(gl) ? gl : null,
        GuideWindowTop = GuideWindowTop is double gt && double.IsFinite(gt) ? gt : null,
        GuideWindowWidth = Math.Clamp(double.IsFinite(GuideWindowWidth) ? GuideWindowWidth : 480, 360, 1200),
        GuideWindowHeight = Math.Clamp(double.IsFinite(GuideWindowHeight) ? GuideWindowHeight : 560, 340, 1200),
        SettingsWindowLeft = SettingsWindowLeft is double sl && double.IsFinite(sl) ? sl : null,
        SettingsWindowTop = SettingsWindowTop is double st && double.IsFinite(st) ? st : null,
        DonateWindowLeft = DonateWindowLeft is double dl && double.IsFinite(dl) ? dl : null,
        DonateWindowTop = DonateWindowTop is double dt && double.IsFinite(dt) ? dt : null,
        GuideSelectedClasses = NormalizeFilterList(GuideSelectedClasses),
        GuideEpicSelectedClasses = NormalizeFilterList(GuideEpicSelectedClasses),
        GuideBisSelectedClasses = NormalizeFilterList(GuideBisSelectedClasses),
        GuideSelectedRaces = NormalizeFilterList(GuideSelectedRaces),
        ColumnOrder = NormalizeColumnOrder(ColumnOrder),
        ColumnWidths = NormalizeColumnWidths(ColumnWidths),
        ZoneTrackPresets = NormalizeZoneTrackPresets(ZoneTrackPresets),
    };

    private static IReadOnlyList<string>? NormalizeFilterList(IReadOnlyList<string>? items)
    {
        if (items is null) return null;
        var result = new List<string>(items.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string item in items)
        {
            if (string.IsNullOrWhiteSpace(item)) continue;
            string clean = item.Trim();
            if (seen.Add(clean))
                result.Add(clean);
        }
        return result;
    }

    private static IReadOnlyList<string> NormalizeColumnOrder(IReadOnlyList<string>? order)
    {
        var result = new List<string>(DefaultColumnOrder.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (order is not null)
        {
            foreach (string col in order)
            {
                if (col is not null && DefaultColumnWidths.ContainsKey(col) && seen.Add(col))
                    result.Add(col);
            }
        }
        foreach (string col in DefaultColumnOrder)
        {
            if (seen.Add(col))
                result.Add(col);
        }
        return result;
    }

    private static IReadOnlyDictionary<string, double> NormalizeColumnWidths(IReadOnlyDictionary<string, double>? widths)
    {
        var result = new Dictionary<string, double>(DefaultColumnWidths, StringComparer.Ordinal);
        if (widths is not null)
        {
            foreach (var (key, val) in widths)
            {
                if (result.ContainsKey(key) && double.IsFinite(val))
                    result[key] = Math.Clamp(val, 22, 600);
            }
        }
        return result;
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<TrackRuleSetting>> NormalizeZoneTrackPresets(
        IReadOnlyDictionary<string, IReadOnlyList<TrackRuleSetting>>? presets)
    {
        var result = new Dictionary<string, IReadOnlyList<TrackRuleSetting>>(StringComparer.OrdinalIgnoreCase);
        if (presets is null) return result;

        foreach (var (rawZone, rawRules) in presets)
        {
            if (string.IsNullOrWhiteSpace(rawZone) || rawRules is null || rawRules.Count == 0)
                continue;

            string zoneKey = rawZone.Trim().ToLowerInvariant();
            var rulesByKey = new Dictionary<string, TrackRuleSetting>(StringComparer.Ordinal);
            var orderedKeys = new List<string>();
            if (result.TryGetValue(zoneKey, out var existing))
            {
                foreach (var ex in existing)
                {
                    string ek = TrackEntry.MakeKey(ex.Label, ex.ToMatchMode());
                    rulesByKey[ek] = ex;
                    orderedKeys.Add(ek);
                }
            }

            foreach (var rule in rawRules)
            {
                if (rule is null || string.IsNullOrWhiteSpace(rule.Label))
                    continue;

                var mode = rule.ToMatchMode();
                var cleanAnns = rule.Annotations is { Count: > 0 }
                    ? rule.Annotations.Where(a => a is not null && !string.IsNullOrWhiteSpace(a.SourceId)).ToArray()
                    : null;
                if (cleanAnns is { Length: 0 }) cleanAnns = null;

                bool hasGuideAnnotation = cleanAnns is not null &&
                    cleanAnns.Any(a => a.Kind != TrackAnnotationKind.Manual);

                string label = rule.Label.Trim();
                if (hasGuideAnnotation)
                {
                    string sanitized = NpcNameSanitizer.CleanSingleTrackLabel(label);
                    if (!string.IsNullOrEmpty(sanitized))
                        label = sanitized;
                }

                string key = TrackEntry.MakeKey(label, mode);
                if (key.Length == 0)
                    continue;

                if (rulesByKey.TryGetValue(key, out var prevRule))
                {
                    var merged = prevRule.Annotations is { Count: > 0 }
                        ? new List<TrackAnnotation>(prevRule.Annotations)
                        : [new TrackAnnotation("manual", TrackAnnotationKind.Manual, string.Empty, string.Empty)];
                    if (cleanAnns is not null)
                    {
                        foreach (var ann in cleanAnns)
                        {
                            if (!merged.Any(a => string.Equals(a.SourceId, ann.SourceId, StringComparison.Ordinal)))
                                merged.Add(ann);
                        }
                        rulesByKey[key] = prevRule with { Annotations = merged };
                    }
                    else if (!merged.Any(a => a.Kind == TrackAnnotationKind.Manual))
                    {
                        merged.Insert(0, new TrackAnnotation("manual", TrackAnnotationKind.Manual, string.Empty, string.Empty));
                        rulesByKey[key] = prevRule with { Annotations = merged };
                    }
                    continue;
                }

                orderedKeys.Add(key);
                rulesByKey[key] = new TrackRuleSetting(label, mode == TrackMatchMode.Contains ? "contains" : "exact", cleanAnns);
            }

            if (orderedKeys.Count > 0)
            {
                var list = new List<TrackRuleSetting>(orderedKeys.Count);
                foreach (string k in orderedKeys)
                    list.Add(rulesByKey[k]);
                result[zoneKey] = list;
            }
        }

        return result;
    }
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _filePath;
    private readonly object _ioLock = new();

    public SettingsStore(string? filePath = null)
    {
        _filePath = filePath ?? FileStorage.GetDefaultPath("settings.json");
    }

    public AppSettings Load()
    {
        lock (_ioLock)
        {
            try
            {
                if (!File.Exists(_filePath))
                    return new AppSettings().Clamp();

                string json = File.ReadAllText(_filePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                return (loaded ?? new AppSettings()).Clamp();
            }
            catch
            {
                try
                {
                    if (File.Exists(_filePath))
                    {
                        string bakPath = $"{_filePath}.corrupt.{DateTimeOffset.UtcNow:yyyyMMddHHmmss}.bak";
                        File.Copy(_filePath, bakPath, overwrite: true);
                    }
                }
                catch { }
                return new AppSettings().Clamp();
            }
        }
    }

    public void Save(AppSettings settings)
    {
        var clean = settings.Clamp();
        string json = JsonSerializer.Serialize(clean, JsonOptions);
        lock (_ioLock)
        {
            FileStorage.WriteTextAtomic(_filePath, json);
        }
    }
}
