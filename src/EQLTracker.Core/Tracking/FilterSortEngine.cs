using EQLTracker.Core.Config;
using EQLTracker.Core.Memory;

namespace EQLTracker.Core.Tracking;

public static class FilterSortEngine
{
    public static IReadOnlyList<SpawnRow> Candidates(WorldFrame world)
    {
        var me = world.Self;
        var seen = new HashSet<uint>(world.Actors.Count);
        var rows = new List<SpawnRow>(world.Actors.Count);

        foreach (var actor in world.Actors)
        {
            if (!seen.Add(actor.SpawnId))
                continue;

            var dir = DirectionMath.Compute(me.Y, me.X, me.Z, me.Heading, actor.Y, actor.X, actor.Z);
            rows.Add(new SpawnRow(
                actor.SpawnId,
                actor.Kind,
                actor.Level,
                actor.DisplayName,
                actor.InternalName,
                actor.Y,
                actor.X,
                actor.Z,
                actor.HpPercent,
                dir.Distance3D,
                dir));
        }

        return rows;
    }

    public static IReadOnlyList<SpawnRow> Apply(
        IReadOnlyList<SpawnRow> rows,
        AppSettings settings,
        TrackSet tracked,
        IReadOnlySet<uint>? precomputedTrackedIds = null)
    {
        if (precomputedTrackedIds is not null)
            return Apply(rows, settings, precomputedTrackedIds);

        string contain = settings.Contain.Trim();
        string exclude = settings.Exclude.Trim();
        bool trackAware = tracked.Count > 0 && (settings.OnlyTracked || settings.TrackedOnTop);
        HashSet<uint>? followedIds = trackAware ? new HashSet<uint>() : null;

        var filtered = new List<SpawnRow>(rows.Count);
        foreach (var row in rows)
        {
            bool followed = trackAware && row.IsFollowed(tracked);
            if (Passes(row, settings, contain, exclude, followed))
            {
                filtered.Add(row);
                if (followed && followedIds is not null)
                    followedIds.Add(row.SpawnId);
            }
        }

        filtered.Sort(CreateComparer(settings, followedIds));
        return filtered;
    }

    public static IReadOnlyList<SpawnRow> Apply(
        IReadOnlyList<SpawnRow> rows,
        AppSettings settings,
        IReadOnlySet<uint> trackedIds)
    {
        string contain = settings.Contain.Trim();
        string exclude = settings.Exclude.Trim();
        bool filterTracked = settings.OnlyTracked;

        var filtered = new List<SpawnRow>(rows.Count);
        foreach (var row in rows)
        {
            bool followed = trackedIds.Count > 0 && trackedIds.Contains(row.SpawnId);
            if (filterTracked && !followed)
                continue;
            if (Passes(row, settings, contain, exclude, followed))
                filtered.Add(row);
        }

        filtered.Sort(CreateComparer(settings, trackedIds));
        return filtered;
    }

    private static SpawnRowComparer CreateComparer(AppSettings settings, IReadOnlySet<uint>? trackedIds)
    {
        var sortField = settings.SortBy switch
        {
            "level" => SortField.Level,
            "name" => SortField.Name,
            _ => SortField.Distance,
        };
        bool useInternal = string.Equals(settings.NameMode, "internal", StringComparison.Ordinal);
        return new SpawnRowComparer(useInternal, sortField, settings.SortAscending, settings.TrackedOnTop, trackedIds);
    }

    private enum SortField
    {
        Distance = 0,
        Level = 1,
        Name = 2,
    }

    private sealed class SpawnRowComparer(
        bool useInternalName,
        SortField sortField,
        bool ascending,
        bool trackedOnTop,
        IReadOnlySet<uint>? trackedIds) : IComparer<SpawnRow>
    {
        public int Compare(SpawnRow? a, SpawnRow? b)
        {
            if (ReferenceEquals(a, b)) return 0;
            if (a is null) return -1;
            if (b is null) return 1;

            if (trackedOnTop && trackedIds is not null && trackedIds.Count > 0)
            {
                int ra = trackedIds.Contains(a.SpawnId) ? 0 : 1;
                int rb = trackedIds.Contains(b.SpawnId) ? 0 : 1;
                if (ra != rb) return ra.CompareTo(rb);
            }

            int cmp = sortField switch
            {
                SortField.Level => a.Level.CompareTo(b.Level),
                SortField.Name => string.Compare(
                    useInternalName
                        ? (string.IsNullOrEmpty(a.InternalName) ? a.DisplayName : a.InternalName)
                        : (string.IsNullOrEmpty(a.DisplayName) ? a.InternalName : a.DisplayName),
                    useInternalName
                        ? (string.IsNullOrEmpty(b.InternalName) ? b.DisplayName : b.InternalName)
                        : (string.IsNullOrEmpty(b.DisplayName) ? b.InternalName : b.DisplayName),
                    StringComparison.OrdinalIgnoreCase),
                _ => a.Distance.CompareTo(b.Distance),
            };
            if (!ascending) cmp = -cmp;
            if (cmp != 0) return cmp;

            int distCmp = a.Distance.CompareTo(b.Distance);
            if (!ascending) distCmp = -distCmp;
            if (distCmp != 0) return distCmp;

            return a.SpawnId.CompareTo(b.SpawnId);
        }
    }

    public static IReadOnlyList<TrackedHit> CollectHits(
        WorldFrame world, TrackSet tracked) =>
        CollectHits(world, tracked, out _);

    public static IReadOnlyList<TrackedHit> CollectHits(
        WorldFrame world, TrackSet tracked, out HashSet<string> matchedEntryKeys)
    {
        matchedEntryKeys = new HashSet<string>(StringComparer.Ordinal);
        if (tracked.Count == 0) return [];

        var me = world.Self;
        var seen = new HashSet<uint>(world.Actors.Count);
        var hits = new List<TrackedHit>();

        foreach (var actor in world.Actors)
        {
            if (!seen.Add(actor.SpawnId))
                continue;

            var matchedEntry = tracked.FindAndCollectMatches(actor.DisplayName, actor.InternalName, matchedEntryKeys);
            if (matchedEntry is null)
                continue;

            var dir = DirectionMath.Compute(me.Y, me.X, me.Z, me.Heading, actor.Y, actor.X, actor.Z);
            hits.Add(new TrackedHit(
                actor.SpawnId,
                actor.Kind,
                actor.Level,
                actor.DisplayName,
                actor.InternalName,
                actor.Y,
                actor.X,
                actor.Z,
                dir.Distance3D,
                dir,
                matchedEntry.Label,
                matchedEntry.NormalizedKey,
                matchedEntry.MatchMode,
                matchedEntry.Annotations));
        }

        hits.Sort((a, b) =>
        {
            int cmp = a.Distance.CompareTo(b.Distance);
            return cmp != 0 ? cmp : a.SpawnId.CompareTo(b.SpawnId);
        });

        return hits;
    }

    private static bool Passes(SpawnRow row, AppSettings settings, string contain, string exclude, bool isFollowed)
    {
        if (!KindVisible(row.Kind, settings))
            return false;
        if (settings.LevelMin is int lMin && row.Level < lMin)
            return false;
        if (settings.LevelMax is int lMax && row.Level > lMax)
            return false;
        if (settings.DistMin is double dMin && row.Distance < dMin)
            return false;
        if (settings.DistMax is double dMax && row.Distance > dMax)
            return false;
        if (settings.OnlyTracked && !isFollowed)
            return false;

        if (contain.Length > 0 &&
            !row.DisplayName.Contains(contain, StringComparison.OrdinalIgnoreCase) &&
            !row.InternalName.Contains(contain, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (exclude.Length > 0 &&
            (row.DisplayName.Contains(exclude, StringComparison.OrdinalIgnoreCase) ||
             row.InternalName.Contains(exclude, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        return true;
    }

    private static bool KindVisible(SpawnKind kind, AppSettings settings) => kind switch
    {
        SpawnKind.Mob => settings.ShowMob,
        SpawnKind.Player => settings.ShowPlayer,
        SpawnKind.Pet => settings.ShowPet,
        _ => true,
    };
}
