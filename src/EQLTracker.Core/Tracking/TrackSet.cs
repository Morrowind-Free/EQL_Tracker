namespace EQLTracker.Core.Tracking;

public enum TrackMatchMode
{
    Exact = 0,
    Contains = 1,
}

public enum TrackAnnotationKind
{
    Manual = 0,
    Epic = 1,
    Race = 2,
    BiS = 3,
}

public sealed record TrackAnnotation(
    string SourceId,
    TrackAnnotationKind Kind,
    string Tag,
    string Summary,
    string? WikiTitle = null,
    IReadOnlyList<string>? ItemWikiTitles = null);

public sealed record TrackEntry(
    string Label,
    TrackMatchMode MatchMode = TrackMatchMode.Exact,
    IReadOnlyList<TrackAnnotation>? Annotations = null)
{
    public string NormalizedKey => MakeKey(Label, MatchMode);
    public string DisplayTag => MatchMode == TrackMatchMode.Contains ? $"~{Label}" : Label;
    public bool HasAnnotations => Annotations is { Count: > 0 };

    public TrackAnnotationKind PrimaryKind =>
        Annotations is { Count: > 0 } ? Annotations[0].Kind : TrackAnnotationKind.Manual;

    public string FormatNoteSummary(int maxItems = 2)
    {
        if (Annotations is not { Count: > 0 })
            return string.Empty;

        var parts = new List<string>(Math.Min(maxItems, Annotations.Count));
        int shown = 0;
        foreach (var ann in Annotations)
        {
            if (ann.Kind == TrackAnnotationKind.Manual)
                continue;
            if (shown < maxItems)
            {
                string piece = string.IsNullOrWhiteSpace(ann.Tag)
                    ? ann.Summary
                    : (string.IsNullOrWhiteSpace(ann.Summary) ? $"[{ann.Tag}]" : $"[{ann.Tag}] {ann.Summary}");
                if (!string.IsNullOrWhiteSpace(piece))
                    parts.Add(piece);
                shown++;
            }
            else
            {
                int remaining = Annotations.Count(a => a.Kind != TrackAnnotationKind.Manual) - shown;
                if (remaining > 0)
                    parts.Add($"+{remaining}");
                break;
            }
        }
        return string.Join(" · ", parts);
    }

    public string? PrimaryWikiTitle
    {
        get
        {
            if (Annotations is not { Count: > 0 }) return null;
            foreach (var ann in Annotations)
            {
                if (!string.IsNullOrWhiteSpace(ann.WikiTitle))
                    return ann.WikiTitle;
            }
            return null;
        }
    }

    public static string MakeKey(string label, TrackMatchMode mode)
    {
        string folded = NameMatcher.FoldName(label);
        if (folded.Length == 0) return string.Empty;
        return mode == TrackMatchMode.Contains ? $"contains:{folded}" : $"exact:{folded}";
    }
}

/// <summary>
/// Ordered set of tracked spawn rules (Exact or Contains).
/// </summary>
public sealed class TrackSet
{
    private readonly record struct InternalEntry(
        string EntryKey,
        string LabelFolded,
        string? LabelPlain,
        TrackMatchMode MatchMode,
        TrackEntry PublicEntry);

    private readonly List<InternalEntry> _entries = [];
    private readonly HashSet<string> _entryKeys = new(StringComparer.Ordinal);
    private readonly HashSet<string> _foldedMatchSet = new(StringComparer.Ordinal);
    private readonly HashSet<string> _plainMatchSet = new(StringComparer.Ordinal);
    private InternalEntry[] _containsEntries = [];
    private TrackEntry[] _entriesCache = [];

    public int Count => _entries.Count;

    public IReadOnlyList<TrackEntry> Entries => _entriesCache;

    public IReadOnlySet<string> EntryKeySet => _entryKeys;

    public void Clear()
    {
        _entries.Clear();
        _entryKeys.Clear();
        _foldedMatchSet.Clear();
        _plainMatchSet.Clear();
        _containsEntries = [];
        _entriesCache = [];
    }

    public bool AddEntry(string label, TrackMatchMode matchMode = TrackMatchMode.Exact)
    {
        string cleanLabel = label?.Trim() ?? string.Empty;
        string labelFolded = NameMatcher.FoldName(cleanLabel);
        if (labelFolded.Length == 0) return false;

        string entryKey = TrackEntry.MakeKey(cleanLabel, matchMode);
        int existingIdx = FindEntryIndex(entryKey);
        if (existingIdx >= 0)
        {
            var existing = _entries[existingIdx];
            if (existing.PublicEntry.Annotations is { Count: > 0 } existingAnns &&
                !existingAnns.Any(a => a.Kind == TrackAnnotationKind.Manual))
            {
                var merged = new List<TrackAnnotation>(existingAnns.Count + 1)
                {
                    new("manual", TrackAnnotationKind.Manual, string.Empty, string.Empty)
                };
                merged.AddRange(existingAnns);
                _entries[existingIdx] = CreateInternalEntry(entryKey, existing.PublicEntry.Label, labelFolded, matchMode, merged);
                RebuildCaches();
                return true;
            }
            return false;
        }

        _entries.Add(CreateInternalEntry(entryKey, cleanLabel, labelFolded, matchMode, null));
        RebuildCaches();
        return true;
    }

    public bool AddOrMergeAnnotation(string label, TrackMatchMode matchMode, TrackAnnotation annotation)
    {
        string cleanLabel = label?.Trim() ?? string.Empty;
        string labelFolded = NameMatcher.FoldName(cleanLabel);
        if (labelFolded.Length == 0 || string.IsNullOrWhiteSpace(annotation.SourceId))
            return false;

        string entryKey = TrackEntry.MakeKey(cleanLabel, matchMode);
        int existingIdx = FindEntryIndex(entryKey);
        if (existingIdx >= 0)
        {
            var existing = _entries[existingIdx];
            var list = existing.PublicEntry.Annotations is { Count: > 0 } prev
                ? new List<TrackAnnotation>(prev)
                : [new TrackAnnotation("manual", TrackAnnotationKind.Manual, string.Empty, string.Empty)];

            int annIdx = list.FindIndex(a => string.Equals(a.SourceId, annotation.SourceId, StringComparison.Ordinal));
            if (annIdx >= 0)
            {
                if (list[annIdx] == annotation)
                    return false;
                list[annIdx] = annotation;
            }
            else
            {
                list.Add(annotation);
            }

            _entries[existingIdx] = CreateInternalEntry(entryKey, existing.PublicEntry.Label, labelFolded, matchMode, list);
            RebuildCaches();
            return true;
        }

        _entries.Add(CreateInternalEntry(entryKey, cleanLabel, labelFolded, matchMode, [annotation]));
        RebuildCaches();
        return true;
    }

    public bool RemoveAnnotationSource(string entryKey, string sourceId)
    {
        if (string.IsNullOrWhiteSpace(entryKey) || string.IsNullOrWhiteSpace(sourceId))
            return false;

        int idx = FindEntryIndex(entryKey);
        if (idx < 0) return false;

        var current = _entries[idx].PublicEntry;
        if (current.Annotations is not { Count: > 0 })
            return false;

        var remaining = current.Annotations
            .Where(a => !string.Equals(a.SourceId, sourceId, StringComparison.Ordinal))
            .ToList();
        if (remaining.Count == current.Annotations.Count)
            return false;

        if (remaining.Count == 0)
        {
            _entries.RemoveAt(idx);
        }
        else if (remaining.Count == 1 && remaining[0].Kind == TrackAnnotationKind.Manual)
        {
            _entries[idx] = CreateInternalEntry(entryKey, current.Label, _entries[idx].LabelFolded, current.MatchMode, null);
        }
        else
        {
            _entries[idx] = CreateInternalEntry(entryKey, current.Label, _entries[idx].LabelFolded, current.MatchMode, remaining);
        }

        RebuildCaches();
        return true;
    }

    public int RemoveByAnnotationKind(TrackAnnotationKind kind)
    {
        int changed = 0;
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            var current = _entries[i].PublicEntry;
            if (current.Annotations is not { Count: > 0 })
                continue;

            var remaining = current.Annotations.Where(a => a.Kind != kind).ToList();
            if (remaining.Count == current.Annotations.Count)
                continue;

            changed++;
            if (remaining.Count == 0)
            {
                _entries.RemoveAt(i);
            }
            else if (remaining.Count == 1 && remaining[0].Kind == TrackAnnotationKind.Manual)
            {
                _entries[i] = CreateInternalEntry(_entries[i].EntryKey, current.Label, _entries[i].LabelFolded, current.MatchMode, null);
            }
            else
            {
                _entries[i] = CreateInternalEntry(_entries[i].EntryKey, current.Label, _entries[i].LabelFolded, current.MatchMode, remaining);
            }
        }

        if (changed > 0)
            RebuildCaches();
        return changed;
    }

    public IReadOnlyList<TrackEntry> GetEntriesByKind(TrackAnnotationKind kind)
    {
        if (_entries.Count == 0) return [];
        var list = new List<TrackEntry>();
        foreach (var e in _entries)
        {
            if (e.PublicEntry.Annotations is { Count: > 0 } anns && anns.Any(a => a.Kind == kind))
                list.Add(e.PublicEntry);
        }
        return list;
    }

    public int AddEntries(IEnumerable<string> rawNames, TrackMatchMode matchMode = TrackMatchMode.Exact)
    {
        int added = 0;
        foreach (string name in rawNames)
        {
            if (AddEntry(name, matchMode))
                added++;
        }
        return added;
    }

    public bool Remove(string entryKey)
    {
        if (string.IsNullOrWhiteSpace(entryKey)) return false;

        bool removed = false;
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_entries[i].EntryKey, entryKey, StringComparison.Ordinal))
            {
                _entries.RemoveAt(i);
                removed = true;
            }
        }

        if (removed)
            RebuildCaches();
        return removed;
    }

    public void ReplaceAll(IEnumerable<TrackEntry> entries)
    {
        _entries.Clear();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            string cleanLabel = entry.Label?.Trim() ?? string.Empty;
            string labelFolded = NameMatcher.FoldName(cleanLabel);
            if (labelFolded.Length == 0) continue;

            string entryKey = TrackEntry.MakeKey(cleanLabel, entry.MatchMode);
            if (!seen.Add(entryKey)) continue;

            var cleanAnns = entry.Annotations is { Count: > 0 } ? entry.Annotations.ToArray() : null;
            _entries.Add(CreateInternalEntry(entryKey, cleanLabel, labelFolded, entry.MatchMode, cleanAnns));
        }
        RebuildCaches();
    }

    public bool Matches(string? displayName, string? internalName)
    {
        if (_entries.Count == 0) return false;

        string fd = NameMatcher.FoldName(displayName);
        string fi = NameMatcher.FoldName(internalName);
        if ((fd.Length > 0 && _foldedMatchSet.Contains(fd)) ||
            (fi.Length > 0 && _foldedMatchSet.Contains(fi)))
        {
            return true;
        }

        if (_plainMatchSet.Count > 0)
        {
            string pd = NameMatcher.PlainFromFolded(fd);
            string pi = NameMatcher.PlainFromFolded(fi);
            if ((pd.Length > 0 && _plainMatchSet.Contains(pd)) ||
                (pi.Length > 0 && _plainMatchSet.Contains(pi)))
            {
                return true;
            }
        }

        foreach (var c in _containsEntries)
        {
            if ((fd.Length > 0 && fd.Contains(c.LabelFolded, StringComparison.Ordinal)) ||
                (fi.Length > 0 && fi.Contains(c.LabelFolded, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    public TrackEntry? FindMatchedEntry(string? displayName, string? internalName)
    {
        if (_entries.Count == 0) return null;

        string fd = NameMatcher.FoldName(displayName);
        string fi = NameMatcher.FoldName(internalName);
        bool foldedHit = (fd.Length > 0 && _foldedMatchSet.Contains(fd)) ||
                         (fi.Length > 0 && _foldedMatchSet.Contains(fi));

        string pd = string.Empty;
        string pi = string.Empty;
        bool plainHit = false;
        if (_plainMatchSet.Count > 0)
        {
            pd = NameMatcher.PlainFromFolded(fd);
            pi = NameMatcher.PlainFromFolded(fi);
            plainHit = (pd.Length > 0 && _plainMatchSet.Contains(pd)) ||
                       (pi.Length > 0 && _plainMatchSet.Contains(pi));
        }

        if (foldedHit || plainHit)
        {
            foreach (var entry in _entries)
            {
                if (entry.MatchMode != TrackMatchMode.Exact) continue;
                if ((entry.LabelFolded.Length > 0 && (entry.LabelFolded == fd || entry.LabelFolded == fi)) ||
                    (entry.LabelPlain is not null && (entry.LabelPlain == pd || entry.LabelPlain == pi)))
                {
                    return entry.PublicEntry;
                }
            }
        }

        foreach (var c in _containsEntries)
        {
            if ((fd.Length > 0 && fd.Contains(c.LabelFolded, StringComparison.Ordinal)) ||
                (fi.Length > 0 && fi.Contains(c.LabelFolded, StringComparison.Ordinal)))
            {
                return c.PublicEntry;
            }
        }

        return null;
    }

    public void CollectMatchedEntryKeys(string? displayName, string? internalName, HashSet<string> matchedKeys)
    {
        if (_entries.Count == 0) return;

        string fd = NameMatcher.FoldName(displayName);
        string fi = NameMatcher.FoldName(internalName);
        string pd = _plainMatchSet.Count > 0 ? NameMatcher.PlainFromFolded(fd) : string.Empty;
        string pi = _plainMatchSet.Count > 0 ? NameMatcher.PlainFromFolded(fi) : string.Empty;

        foreach (var entry in _entries)
        {
            if (EntryMatchesFolded(entry, fd, fi, pd, pi))
                matchedKeys.Add(entry.EntryKey);
        }
    }

    public bool ToggleRow(SpawnRow row, string nameMode)
    {
        if (_entries.Count > 0)
        {
            string fd = NameMatcher.FoldName(row.DisplayName);
            string fi = NameMatcher.FoldName(row.InternalName);
            string pd = NameMatcher.PlainFromFolded(fd);
            string pi = NameMatcher.PlainFromFolded(fi);

            bool removed = false;
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                if (EntryMatchesFolded(_entries[i], fd, fi, pd, pi))
                {
                    _entries.RemoveAt(i);
                    removed = true;
                }
            }

            if (removed)
            {
                RebuildCaches();
                return false;
            }
        }

        return AddEntry(row.Label(nameMode), TrackMatchMode.Exact);
    }

    private int FindEntryIndex(string entryKey)
    {
        for (int i = 0; i < _entries.Count; i++)
        {
            if (string.Equals(_entries[i].EntryKey, entryKey, StringComparison.Ordinal))
                return i;
        }
        return -1;
    }

    private static InternalEntry CreateInternalEntry(
        string entryKey,
        string cleanLabel,
        string labelFolded,
        TrackMatchMode matchMode,
        IReadOnlyList<TrackAnnotation>? annotations)
    {
        string? labelPlain = null;
        if (matchMode == TrackMatchMode.Exact)
        {
            string plainCandidate = NameMatcher.PlainFromFolded(labelFolded);
            if (plainCandidate.Length > 0 && plainCandidate == labelFolded)
                labelPlain = plainCandidate;
        }
        return new InternalEntry(entryKey, labelFolded, labelPlain, matchMode, new TrackEntry(cleanLabel, matchMode, annotations));
    }

    private static bool EntryMatchesFolded(in InternalEntry entry, string fd, string fi, string pd, string pi)
    {
        if (entry.MatchMode == TrackMatchMode.Exact)
        {
            return (entry.LabelFolded.Length > 0 && (entry.LabelFolded == fd || entry.LabelFolded == fi)) ||
                   (entry.LabelPlain is not null && (entry.LabelPlain == pd || entry.LabelPlain == pi));
        }

        return (fd.Length > 0 && fd.Contains(entry.LabelFolded, StringComparison.Ordinal)) ||
               (fi.Length > 0 && fi.Contains(entry.LabelFolded, StringComparison.Ordinal));
    }

    private void RebuildCaches()
    {
        _entryKeys.Clear();
        _foldedMatchSet.Clear();
        _plainMatchSet.Clear();
        var entries = new TrackEntry[_entries.Count];
        List<InternalEntry>? contains = null;

        for (int i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            _entryKeys.Add(entry.EntryKey);
            if (entry.MatchMode == TrackMatchMode.Exact)
            {
                if (entry.LabelFolded.Length > 0)
                    _foldedMatchSet.Add(entry.LabelFolded);
                if (entry.LabelPlain is not null)
                    _plainMatchSet.Add(entry.LabelPlain);
            }
            else
            {
                contains ??= [];
                contains.Add(entry);
            }
            entries[i] = entry.PublicEntry;
        }

        _entriesCache = entries;
        _containsEntries = contains is null ? [] : [.. contains];
    }
}
