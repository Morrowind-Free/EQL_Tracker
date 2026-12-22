using EQLTracker.Core.Config;
using EQLTracker.Core.Memory;

namespace EQLTracker.Core.Tracking;

public static class FilterSortEngine
{
    public static IReadOnlyList<SpawnRow> Candidates(WorldFrame world)
    {
        var me = world.Self;
        var seen = new HashSet<uint>();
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
        string contain = settings.Contain.Trim();
        string exclude = settings.Exclude.Trim();
        bool trackAware = tracked.Count > 0 && (settings.OnlyTracked || settings.TrackedOnTop);
        bool usePrecomputed = precomputedTrackedIds is not null;
        HashSet<uint>? followedIds = trackAware && !usePrecomputed ? new HashSet<uint>() : null;

        var filtered = new List<SpawnRow>(rows.Count);
        foreach (var row in rows)
        {
            bool followed = trackAware && (usePrecomputed ? precomputedTrackedIds!.Contains(row.SpawnId) : row.IsFollowed(tracked));
            if (Passes(row, settings, contain, exclude, followed))
            {
                filtered.Add(row);
                if (followed && followedIds is not null)
                    followedIds.Add(row.SpawnId);
            }
        }

        string mode = settings.NameMode;
        bool asc = settings.SortAscending;
        IReadOnlySet<uint>? sortTrackedIds = usePrecomputed ? precomputedTrackedIds : followedIds;

        filtered.Sort((a, b) =>
        {
            if (settings.TrackedOnTop && sortTrackedIds is not null && sortTrackedIds.Count > 0)
            {
                int ra = sortTrackedIds.Contains(a.SpawnId) ? 0 : 1;
                int rb = sortTrackedIds.Contains(b.SpawnId) ? 0 : 1;
                if (ra != rb) return ra.CompareTo(rb);
            }

            int cmp = settings.SortBy switch
            {
                "level" => a.Level.CompareTo(b.Level),
                "name" => string.Compare(a.Label(mode), b.Label(mode), StringComparison.OrdinalIgnoreCase),
                _ => a.Distance.CompareTo(b.Distance),
            };
            if (!asc) cmp = -cmp;
            if (cmp != 0) return cmp;

            int distCmp = a.Distance.CompareTo(b.Distance);
            if (!asc) distCmp = -distCmp;
            if (distCmp != 0) return distCmp;

            return a.SpawnId.CompareTo(b.SpawnId);
        });

        return filtered;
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
        var seen = new HashSet<uint>();
        var hits = new List<TrackedHit>();

        foreach (var actor in world.Actors)
        {
            if (!seen.Add(actor.SpawnId))
                continue;

            var matchedEntry = tracked.FindMatchedEntry(actor.DisplayName, actor.InternalName);
            if (matchedEntry is null)
                continue;

            matchedEntryKeys.Add(matchedEntry.NormalizedKey);
            if (tracked.Count > 1)
                tracked.CollectMatchedEntryKeys(actor.DisplayName, actor.InternalName, matchedEntryKeys);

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
