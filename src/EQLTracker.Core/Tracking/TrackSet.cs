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
    private string? _cachedKey;
    private string? _cachedLabel;
    private TrackMatchMode _cachedMode;

    public string NormalizedKey
    {
        get
        {
            string? cached = Volatile.Read(ref _cachedKey);
            if (cached is not null && ReferenceEquals(_cachedLabel, Label) && _cachedMode == MatchMode)
                return cached;
            string key = MakeKey(Label, MatchMode);
            _cachedLabel = Label;
            _cachedMode = MatchMode;
            Volatile.Write(ref _cachedKey, key);
            return key;
        }
    }

    public string DisplayTag => MatchMode == TrackMatchMode.Contains ? $"~{Label}" : Label;
    public bool HasAnnotations => Annotations is { Count: > 0 };

    public TrackAnnotationKind PrimaryKind
    {
        get
        {
            if (Annotations is not { Count: > 0 })
                return TrackAnnotationKind.Manual;
            foreach (var ann in Annotations)
            {
                if (ann.Kind != TrackAnnotationKind.Manual)
                    return ann.Kind;
            }
            return Annotations[0].Kind;
        }
    }

    public string FormatNoteSummary(int maxItems = 2) =>
        FormatNoteSummary(Annotations, maxItems);

    public static string FormatNoteSummary(IReadOnlyList<TrackAnnotation>? annotations, int maxItems = 2)
    {
        if (maxItems <= 0 || annotations is not { Count: > 0 })
            return string.Empty;

        var parts = new List<string>(Math.Min(maxItems, annotations.Count));
        int shown = 0;
        int totalValid = 0;
        foreach (var ann in annotations)
        {
            if (ann.Kind == TrackAnnotationKind.Manual)
                continue;
            string piece = string.IsNullOrWhiteSpace(ann.Tag)
                ? ann.Summary
                : (string.IsNullOrWhiteSpace(ann.Summary) ? $"[{ann.Tag}]" : $"[{ann.Tag}] {ann.Summary}");
            if (string.IsNullOrWhiteSpace(piece))
                continue;
            totalValid++;
            if (shown < maxItems)
            {
                parts.Add(piece);
                shown++;
            }
        }
        int remaining = totalValid - shown;
        if (remaining > 0 && shown > 0)
            parts.Add($"+{remaining}");
        return string.Join(" · ", parts);
    }

    public string? PrimaryWikiTitle => GetPrimaryWikiTitle(Annotations);

    public static string? GetPrimaryWikiTitle(IReadOnlyList<TrackAnnotation>? annotations)
    {
        if (annotations is not { Count: > 0 }) return null;
        foreach (var ann in annotations)
        {
            if (!string.IsNullOrWhiteSpace(ann.WikiTitle))
                return ann.WikiTitle;
        }
        return null;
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
        string? LabelNoHash,
        string? LabelBase,
        TrackMatchMode MatchMode,
        TrackEntry PublicEntry);

    private readonly List<InternalEntry> _entries = [];
    private readonly HashSet<string> _entryKeys = new(StringComparer.Ordinal);
    private readonly HashSet<string> _foldedMatchSet = new(StringComparer.Ordinal);
    private readonly HashSet<string> _plainMatchSet = new(StringComparer.Ordinal);
    private readonly HashSet<string> _baseMatchSet = new(StringComparer.Ordinal);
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
        _baseMatchSet.Clear();
        _containsEntries = [];
        _entriesCache = [];
    }

    public bool AddEntry(string label, TrackMatchMode matchMode = TrackMatchMode.Exact)
    {
        if (!AddEntryCore(label, matchMode))
            return false;
        RebuildCaches();
        return true;
    }

    private bool AddEntryCore(string label, TrackMatchMode matchMode)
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
                return true;
            }
            return false;
        }

        _entries.Add(CreateInternalEntry(entryKey, cleanLabel, labelFolded, matchMode, null));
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
                if (AnnotationsEqual(list[annIdx], annotation))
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
            {
                if (kind == TrackAnnotationKind.Manual)
                {
                    _entries.RemoveAt(i);
                    changed++;
                }
                continue;
            }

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
            if (e.PublicEntry.Annotations is not { Count: > 0 } anns)
            {
                if (kind == TrackAnnotationKind.Manual)
                    list.Add(e.PublicEntry);
            }
            else if (anns.Any(a => a.Kind == kind))
            {
                list.Add(e.PublicEntry);
            }
        }
        return list;
    }

    public int AddEntries(IEnumerable<string> rawNames, TrackMatchMode matchMode = TrackMatchMode.Exact)
    {
        int added = 0;
        foreach (string name in rawNames)
        {
            if (AddEntryCore(name, matchMode))
                added++;
        }
        if (added > 0)
            RebuildCaches();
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
        bool sameFolded = string.Equals(fi, fd, StringComparison.Ordinal);
        if ((fd.Length > 0 && _foldedMatchSet.Contains(fd)) ||
            (!sameFolded && fi.Length > 0 && _foldedMatchSet.Contains(fi)))
        {
            return true;
        }

        if (_plainMatchSet.Count > 0 || _baseMatchSet.Count > 0)
        {
            string pd = NameMatcher.StripLeadingHash(NameMatcher.PlainFromFolded(fd));
            string pi = sameFolded ? pd : NameMatcher.StripLeadingHash(NameMatcher.PlainFromFolded(fi));
            bool samePlain = string.Equals(pi, pd, StringComparison.Ordinal);
            if ((pd.Length > 0 && _plainMatchSet.Contains(pd)) ||
                (!samePlain && pi.Length > 0 && _plainMatchSet.Contains(pi)))
            {
                return true;
            }

            if (_baseMatchSet.Count > 0)
            {
                string bd = NameMatcher.StripLeadingArticle(pd);
                string bi = samePlain ? bd : NameMatcher.StripLeadingArticle(pi);
                if ((bd.Length >= 3 && _baseMatchSet.Contains(bd)) ||
                    (!samePlain && bi.Length >= 3 && _baseMatchSet.Contains(bi)))
                {
                    return true;
                }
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
        bool sameFolded = string.Equals(fi, fd, StringComparison.Ordinal);
        bool foldedHit = (fd.Length > 0 && _foldedMatchSet.Contains(fd)) ||
                         (!sameFolded && fi.Length > 0 && _foldedMatchSet.Contains(fi));

        string pd = string.Empty;
        string pi = string.Empty;
        string bd = string.Empty;
        string bi = string.Empty;
        bool plainHit = false;
        if (_plainMatchSet.Count > 0 || _baseMatchSet.Count > 0)
        {
            pd = NameMatcher.StripLeadingHash(NameMatcher.PlainFromFolded(fd));
            pi = sameFolded ? pd : NameMatcher.StripLeadingHash(NameMatcher.PlainFromFolded(fi));
            bool samePlain = string.Equals(pi, pd, StringComparison.Ordinal);
            plainHit = (pd.Length > 0 && _plainMatchSet.Contains(pd)) ||
                       (!samePlain && pi.Length > 0 && _plainMatchSet.Contains(pi));
            if (_baseMatchSet.Count > 0)
            {
                bd = NameMatcher.StripLeadingArticle(pd);
                bi = samePlain ? bd : NameMatcher.StripLeadingArticle(pi);
                if (!plainHit)
                {
                    plainHit = (bd.Length >= 3 && _baseMatchSet.Contains(bd)) ||
                               (!samePlain && bi.Length >= 3 && _baseMatchSet.Contains(bi));
                }
            }
        }

        if (foldedHit || plainHit)
        {
            foreach (var entry in _entries)
            {
                if (entry.MatchMode != TrackMatchMode.Exact) continue;
                if (EntryMatchesFolded(entry, fd, fi, pd, pi, bd, bi))
                    return entry.PublicEntry;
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

    public TrackEntry? FindAndCollectMatches(string? displayName, string? internalName, HashSet<string> matchedKeys)
    {
        if (_entries.Count == 0) return null;

        string fd = NameMatcher.FoldName(displayName);
        string fi = NameMatcher.FoldName(internalName);
        bool sameFolded = string.Equals(fi, fd, StringComparison.Ordinal);
        bool foldedHit = (fd.Length > 0 && _foldedMatchSet.Contains(fd)) ||
                         (!sameFolded && fi.Length > 0 && _foldedMatchSet.Contains(fi));

        string pd = string.Empty;
        string pi = string.Empty;
        string bd = string.Empty;
        string bi = string.Empty;
        bool plainHit = false;
        if (_plainMatchSet.Count > 0 || _baseMatchSet.Count > 0)
        {
            pd = NameMatcher.StripLeadingHash(NameMatcher.PlainFromFolded(fd));
            pi = sameFolded ? pd : NameMatcher.StripLeadingHash(NameMatcher.PlainFromFolded(fi));
            bool samePlain = string.Equals(pi, pd, StringComparison.Ordinal);
            plainHit = (pd.Length > 0 && _plainMatchSet.Contains(pd)) ||
                       (!samePlain && pi.Length > 0 && _plainMatchSet.Contains(pi));
            if (_baseMatchSet.Count > 0)
            {
                bd = NameMatcher.StripLeadingArticle(pd);
                bi = samePlain ? bd : NameMatcher.StripLeadingArticle(pi);
                if (!plainHit)
                {
                    plainHit = (bd.Length >= 3 && _baseMatchSet.Contains(bd)) ||
                               (!samePlain && bi.Length >= 3 && _baseMatchSet.Contains(bi));
                }
            }
        }

        TrackEntry? firstExact = null;
        if (foldedHit || plainHit)
        {
            foreach (var entry in _entries)
            {
                if (entry.MatchMode != TrackMatchMode.Exact) continue;
                if (EntryMatchesFolded(entry, fd, fi, pd, pi, bd, bi))
                {
                    firstExact ??= entry.PublicEntry;
                    matchedKeys.Add(entry.EntryKey);
                }
            }
        }

        TrackEntry? firstContains = null;
        foreach (var c in _containsEntries)
        {
            if ((fd.Length > 0 && fd.Contains(c.LabelFolded, StringComparison.Ordinal)) ||
                (fi.Length > 0 && fi.Contains(c.LabelFolded, StringComparison.Ordinal)))
            {
                firstContains ??= c.PublicEntry;
                matchedKeys.Add(c.EntryKey);
            }
        }

        return firstExact ?? firstContains;
    }

    public void CollectMatchedEntryKeys(string? displayName, string? internalName, HashSet<string> matchedKeys)
    {
        if (_entries.Count == 0) return;

        string fd = NameMatcher.FoldName(displayName);
        string fi = NameMatcher.FoldName(internalName);
        bool sameFolded = string.Equals(fi, fd, StringComparison.Ordinal);
        bool needPlain = _plainMatchSet.Count > 0 || _baseMatchSet.Count > 0;
        string pd = needPlain ? NameMatcher.StripLeadingHash(NameMatcher.PlainFromFolded(fd)) : string.Empty;
        string pi = needPlain ? (sameFolded ? pd : NameMatcher.StripLeadingHash(NameMatcher.PlainFromFolded(fi))) : string.Empty;
        bool samePlain = needPlain && string.Equals(pi, pd, StringComparison.Ordinal);
        string bd = _baseMatchSet.Count > 0 ? NameMatcher.StripLeadingArticle(pd) : string.Empty;
        string bi = _baseMatchSet.Count > 0 ? (samePlain ? bd : NameMatcher.StripLeadingArticle(pi)) : string.Empty;

        foreach (var entry in _entries)
        {
            if (EntryMatchesFolded(entry, fd, fi, pd, pi, bd, bi))
                matchedKeys.Add(entry.EntryKey);
        }
    }

    public bool ToggleRow(SpawnRow row, string nameMode)
    {
        if (_entries.Count > 0)
        {
            string fd = NameMatcher.FoldName(row.DisplayName);
            string fi = NameMatcher.FoldName(row.InternalName);
            bool sameFolded = string.Equals(fi, fd, StringComparison.Ordinal);
            string pd = NameMatcher.StripLeadingHash(NameMatcher.PlainFromFolded(fd));
            string pi = sameFolded ? pd : NameMatcher.StripLeadingHash(NameMatcher.PlainFromFolded(fi));
            bool samePlain = string.Equals(pi, pd, StringComparison.Ordinal);
            string bd = NameMatcher.StripLeadingArticle(pd);
            string bi = samePlain ? bd : NameMatcher.StripLeadingArticle(pi);

            bool removed = false;
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                if (EntryMatchesFolded(_entries[i], fd, fi, pd, pi, bd, bi))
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
        string? labelNoHash = null;
        string? labelBase = null;
        if (matchMode == TrackMatchMode.Exact)
        {
            string plainCandidate = NameMatcher.PlainFromFolded(labelFolded);
            if (plainCandidate.Length > 0 && plainCandidate == labelFolded)
            {
                labelPlain = plainCandidate;
                labelNoHash = NameMatcher.StripLeadingHash(plainCandidate);
                string baseCandidate = NameMatcher.StripLeadingArticle(labelNoHash);
                if (baseCandidate.Length >= 3)
                    labelBase = baseCandidate;
            }
        }
        return new InternalEntry(entryKey, labelFolded, labelPlain, labelNoHash, labelBase, matchMode, new TrackEntry(cleanLabel, matchMode, annotations));
    }

    private static bool EntryMatchesFolded(
        in InternalEntry entry,
        string fd,
        string fi,
        string pd,
        string pi,
        string bd,
        string bi)
    {
        if (entry.MatchMode == TrackMatchMode.Exact)
        {
            if (entry.LabelFolded.Length > 0 && (entry.LabelFolded == fd || entry.LabelFolded == fi))
                return true;
            if (entry.LabelNoHash is not null && (entry.LabelNoHash == pd || entry.LabelNoHash == pi))
                return true;
            if (entry.LabelBase is not null && (entry.LabelBase == bd || entry.LabelBase == bi))
                return true;
            return false;
        }

        return (fd.Length > 0 && fd.Contains(entry.LabelFolded, StringComparison.Ordinal)) ||
               (fi.Length > 0 && fi.Contains(entry.LabelFolded, StringComparison.Ordinal));
    }

    private static bool AnnotationsEqual(TrackAnnotation a, TrackAnnotation b)
    {
        if (!string.Equals(a.SourceId, b.SourceId, StringComparison.Ordinal) ||
            a.Kind != b.Kind ||
            !string.Equals(a.Tag, b.Tag, StringComparison.Ordinal) ||
            !string.Equals(a.Summary, b.Summary, StringComparison.Ordinal) ||
            !string.Equals(a.WikiTitle, b.WikiTitle, StringComparison.Ordinal))
        {
            return false;
        }
        if (ReferenceEquals(a.ItemWikiTitles, b.ItemWikiTitles))
            return true;
        if (a.ItemWikiTitles is null || b.ItemWikiTitles is null)
            return false;
        return a.ItemWikiTitles.SequenceEqual(b.ItemWikiTitles, StringComparer.Ordinal);
    }

    private void RebuildCaches()
    {
        _entryKeys.Clear();
        _foldedMatchSet.Clear();
        _plainMatchSet.Clear();
        _baseMatchSet.Clear();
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
                if (entry.LabelNoHash is not null)
                    _plainMatchSet.Add(entry.LabelNoHash);
                if (entry.LabelBase is not null)
                    _baseMatchSet.Add(entry.LabelBase);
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
