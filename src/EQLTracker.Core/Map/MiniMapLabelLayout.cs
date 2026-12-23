namespace EQLTracker.Core.Map;

public readonly record struct MapRect(double X, double Y, double Width, double Height)
{
    public bool Intersects(MapRect other, double margin = 2.0) =>
        X - margin < other.X + other.Width &&
        X + Width + margin > other.X &&
        Y - margin < other.Y + other.Height &&
        Y + Height + margin > other.Y;
}

public sealed record MiniMapHitMarker(
    uint SpawnId,
    double ScreenX,
    double ScreenY,
    string DisplayLabel,
    string FoldedName,
    double Distance,
    bool IsLead,
    int Priority,
    double TextWidth,
    double TextHeight,
    string? Note = null);

public sealed record MiniMapPlacedLabel(
    uint LeadSpawnId,
    double AnchorX,
    double AnchorY,
    MapRect PillRect,
    string PillText,
    bool IsLead,
    int ClusterCount,
    IReadOnlyList<uint> MemberSpawnIds);

public sealed record MiniMapLabelLayoutResult(
    IReadOnlyList<MiniMapPlacedLabel> PlacedLabels,
    IReadOnlySet<uint> LabelledSpawnIds);

/// <summary>
/// Framework-free screen-space clustering and 8-slot collision avoidance for mini-map tracked hit labels.
/// Prevents overlapping pills when tracking large groups of identically named spawns.
/// </summary>
public static class MiniMapLabelLayout
{
    private const double ClusterRadiusPx = 52.0;
    private const double RemoteClusterMinSeparationPx = 120.0;
    private const int FloodNameThreshold = 4;

    private const double ViewportCullMarginPx = 12.0;

    private sealed class Cluster
    {
        public required MiniMapHitMarker Lead { get; init; }
        public List<uint> MemberIds { get; } = [];
        public double MinDistance => Lead.Distance;
    }

    public static MiniMapLabelLayoutResult Compute(
        IReadOnlyList<MiniMapHitMarker> markers,
        double canvasWidth,
        double canvasHeight,
        string mode,
        Func<string, int, double, (string Text, double Width, double Height)> measurePill)
    {
        if (markers.Count == 0 || canvasWidth <= 20 || canvasHeight <= 20)
            return new MiniMapLabelLayoutResult([], new HashSet<uint>());

        var visibleMarkers = new List<MiniMapHitMarker>(markers.Count);
        double maxX = canvasWidth + ViewportCullMarginPx;
        double maxY = canvasHeight + ViewportCullMarginPx;
        for (int i = 0; i < markers.Count; i++)
        {
            var m = markers[i];
            if (double.IsFinite(m.ScreenX) && double.IsFinite(m.ScreenY) &&
                m.ScreenX >= -ViewportCullMarginPx && m.ScreenX <= maxX &&
                m.ScreenY >= -ViewportCullMarginPx && m.ScreenY <= maxY)
            {
                visibleMarkers.Add(m);
            }
        }

        if (visibleMarkers.Count == 0)
            return new MiniMapLabelLayoutResult([], new HashSet<uint>());

        visibleMarkers.Sort(static (a, b) =>
        {
            int leadCmp = b.IsLead.CompareTo(a.IsLead);
            if (leadCmp != 0) return leadCmp;
            int prioCmp = a.Priority.CompareTo(b.Priority);
            if (prioCmp != 0) return prioCmp;
            int distCmp = a.Distance.CompareTo(b.Distance);
            if (distCmp != 0) return distCmp;
            return a.SpawnId.CompareTo(b.SpawnId);
        });

        string effectiveMode = mode is "nearest_per_name" or "compact_all" ? mode : "smart";

        List<Cluster> candidates;
        if (effectiveMode == "compact_all")
        {
            candidates = new List<Cluster>(visibleMarkers.Count);
            for (int i = 0; i < visibleMarkers.Count; i++)
            {
                var m = visibleMarkers[i];
                var c = new Cluster { Lead = m };
                c.MemberIds.Add(m.SpawnId);
                candidates.Add(c);
            }
        }
        else if (effectiveMode == "nearest_per_name")
        {
            candidates = BuildNearestPerNameClusters(visibleMarkers);
        }
        else
        {
            candidates = BuildSmartClusters(visibleMarkers);
        }

        // Order by lead target first, then priority (annotated > normal), then distance ascending
        candidates.Sort(static (a, b) =>
        {
            int leadCmp = b.Lead.IsLead.CompareTo(a.Lead.IsLead);
            if (leadCmp != 0) return leadCmp;
            int prioCmp = a.Lead.Priority.CompareTo(b.Lead.Priority);
            if (prioCmp != 0) return prioCmp;
            int distCmp = a.MinDistance.CompareTo(b.MinDistance);
            if (distCmp != 0) return distCmp;
            return a.Lead.SpawnId.CompareTo(b.Lead.SpawnId);
        });

        var placed = new List<MiniMapPlacedLabel>(candidates.Count);
        var placedRects = new List<MapRect>(candidates.Count);
        var labelledIds = new HashSet<uint>();

        foreach (var cluster in candidates)
        {
            var lead = cluster.Lead;
            int count = cluster.MemberIds.Count;
            var (text, textW, textH) = measurePill(lead.DisplayLabel, count, lead.Distance);
            double pillW = textW + 8.0;
            double pillH = textH + 2.0;

            MapRect? chosen = TryFindNonCollidingSlot(
                lead.ScreenX, lead.ScreenY,
                pillW, pillH,
                canvasWidth, canvasHeight,
                placedRects);

            if (chosen is null && lead.IsLead)
            {
                // Lead target always renders even in extreme crowding
                chosen = ClampRect(lead.ScreenX + 8, lead.ScreenY - 8, pillW, pillH, canvasWidth, canvasHeight);
            }

            if (chosen is MapRect rect)
            {
                placedRects.Add(rect);
                placed.Add(new MiniMapPlacedLabel(
                    lead.SpawnId,
                    lead.ScreenX,
                    lead.ScreenY,
                    rect,
                    text,
                    lead.IsLead,
                    count,
                    cluster.MemberIds));
                foreach (uint id in cluster.MemberIds)
                    labelledIds.Add(id);
            }
        }

        return new MiniMapLabelLayoutResult(placed, labelledIds);
    }

    private static List<Cluster> BuildNearestPerNameClusters(List<MiniMapHitMarker> sortedMarkers)
    {
        var byName = new Dictionary<string, Cluster>(StringComparer.Ordinal);
        for (int i = 0; i < sortedMarkers.Count; i++)
        {
            var m = sortedMarkers[i];
            string key = m.FoldedName;
            if (!byName.TryGetValue(key, out var cluster))
            {
                cluster = new Cluster { Lead = m };
                byName[key] = cluster;
            }
            cluster.MemberIds.Add(m.SpawnId);
        }
        return [.. byName.Values];
    }

    private static List<Cluster> BuildSmartClusters(List<MiniMapHitMarker> sortedMarkers)
    {
        // Group nearby identically-named markers within ClusterRadiusPx
        var clustersByName = new Dictionary<string, List<Cluster>>(StringComparer.Ordinal);
        const double radiusSq = ClusterRadiusPx * ClusterRadiusPx;

        for (int i = 0; i < sortedMarkers.Count; i++)
        {
            var m = sortedMarkers[i];
            string key = m.FoldedName;
            if (!clustersByName.TryGetValue(key, out var list))
            {
                list = [];
                clustersByName[key] = list;
            }

            Cluster? target = null;
            foreach (var existing in list)
            {
                double dx = existing.Lead.ScreenX - m.ScreenX;
                double dy = existing.Lead.ScreenY - m.ScreenY;
                if (dx * dx + dy * dy <= radiusSq)
                {
                    target = existing;
                    break;
                }
            }

            if (target is null)
            {
                target = new Cluster { Lead = m };
                list.Add(target);
            }
            target.MemberIds.Add(m.SpawnId);
        }

        var result = new List<Cluster>();
        const double remoteSepSq = RemoteClusterMinSeparationPx * RemoteClusterMinSeparationPx;

        foreach (var list in clustersByName.Values)
        {
            if (list.Count < FloodNameThreshold)
            {
                result.AddRange(list);
                continue;
            }

            // When >= FloodNameThreshold clusters share the exact same name, keep nearest + up to 2 remote representatives
            var kept = new List<Cluster>(3) { list[0] };
            for (int i = 1; i < list.Count && kept.Count < 3; i++)
            {
                var cand = list[i];
                bool farFromKept = true;
                foreach (var k in kept)
                {
                    double dx = k.Lead.ScreenX - cand.Lead.ScreenX;
                    double dy = k.Lead.ScreenY - cand.Lead.ScreenY;
                    if (dx * dx + dy * dy < remoteSepSq)
                    {
                        farFromKept = false;
                        break;
                    }
                }
                if (farFromKept)
                    kept.Add(cand);
            }
            result.AddRange(kept);
        }

        return result;
    }

    private static MapRect? TryFindNonCollidingSlot(
        double ax, double ay,
        double w, double h,
        double canvasW, double canvasH,
        IReadOnlyList<MapRect> occupied)
    {
        Span<(double dx, double dy)> offsets =
        [
            (8, -h * 0.5),         // Right-Mid
            (8, -h - 4),           // Right-Top
            (8, 6),                // Right-Bottom
            (-w - 8, -h * 0.5),    // Left-Mid
            (-w - 8, -h - 4),      // Left-Top
            (-w - 8, 6),           // Left-Bottom
            (-w * 0.5, -h - 9),    // Top-Center
            (-w * 0.5, 9),         // Bottom-Center
        ];

        for (int i = 0; i < offsets.Length; i++)
        {
            var candidate = ClampRect(ax + offsets[i].dx, ay + offsets[i].dy, w, h, canvasW, canvasH);
            bool collides = false;
            for (int j = 0; j < occupied.Count; j++)
            {
                if (candidate.Intersects(occupied[j], margin: 2.0))
                {
                    collides = true;
                    break;
                }
            }
            if (!collides)
                return candidate;
        }

        return null;
    }

    private static MapRect ClampRect(double x, double y, double w, double h, double canvasW, double canvasH)
    {
        double safeW = double.IsFinite(w) && w >= 0 ? w : 0.0;
        double safeH = double.IsFinite(h) && h >= 0 ? h : 0.0;
        double safeX = double.IsFinite(x) ? x : 2.0;
        double safeY = double.IsFinite(y) ? y : 2.0;
        double cx = Math.Clamp(safeX, 2.0, Math.Max(2.0, canvasW - safeW - 2.0));
        double cy = Math.Clamp(safeY, 2.0, Math.Max(2.0, canvasH - safeH - 2.0));
        return new MapRect(cx, cy, safeW, safeH);
    }
}
