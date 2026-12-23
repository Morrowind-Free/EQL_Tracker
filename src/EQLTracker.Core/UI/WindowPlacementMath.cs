namespace EQLTracker.Core.UI;

public readonly record struct ScreenRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
    public double CenterX => Left + Width * 0.5;
    public double CenterY => Top + Height * 0.5;

    public double IntersectionArea(ScreenRect other)
    {
        double w = Math.Min(Right, other.Right) - Math.Max(Left, other.Left);
        double h = Math.Min(Bottom, other.Bottom) - Math.Max(Top, other.Top);
        return w > 0 && h > 0 ? w * h : 0.0;
    }

    public ScreenRect ClampTo(ScreenRect bounds)
    {
        double w = Math.Min(Width, bounds.Width);
        double h = Math.Min(Height, bounds.Height);
        double l = Math.Clamp(Left, bounds.Left, Math.Max(bounds.Left, bounds.Right - w));
        double t = Math.Clamp(Top, bounds.Top, Math.Max(bounds.Top, bounds.Bottom - h));
        return new ScreenRect(l, t, w, h);
    }
}

/// <summary>
/// Pure layout solver for placing secondary floating windows (Donate, Settings, Guide, Mini-Map)
/// so they do not overlap the MainWindow (or other visible popups) when space permits,
/// falling back to the visually cleanest minimum-overlap spot on tight screens.
/// </summary>
public static class WindowPlacementMath
{
    public static (double Left, double Top) FindBestPlacement(
        ScreenRect owner,
        double popupWidth,
        double popupHeight,
        IReadOnlyList<ScreenRect> workAreas,
        IReadOnlyList<ScreenRect> existingPopups,
        double gap = 12.0)
    {
        double safeGap = double.IsFinite(gap) && gap >= 0 ? gap : 12.0;
        double safeW = double.IsFinite(popupWidth) && popupWidth > 0 ? popupWidth : 320.0;
        double safeH = double.IsFinite(popupHeight) && popupHeight > 0 ? popupHeight : 240.0;
        var safeOwner = new ScreenRect(
            double.IsFinite(owner.Left) ? owner.Left : 0,
            double.IsFinite(owner.Top) ? owner.Top : 0,
            double.IsFinite(owner.Width) && owner.Width >= 0 ? owner.Width : 0,
            double.IsFinite(owner.Height) && owner.Height >= 0 ? owner.Height : 0);

        var validAreas = workAreas
            .Where(wa => double.IsFinite(wa.Left) && double.IsFinite(wa.Top) &&
                         double.IsFinite(wa.Width) && double.IsFinite(wa.Height) &&
                         wa.Width > 0 && wa.Height > 0)
            .ToArray();
        if (validAreas.Length == 0)
            return (Math.Round(safeOwner.Left - safeW - safeGap), Math.Round(safeOwner.Top));

        var validPopups = existingPopups
            .Where(ep => double.IsFinite(ep.Left) && double.IsFinite(ep.Top) &&
                         double.IsFinite(ep.Width) && double.IsFinite(ep.Height) &&
                         ep.Width > 0 && ep.Height > 0)
            .ToArray();

        owner = safeOwner;
        popupWidth = safeW;
        popupHeight = safeH;
        gap = safeGap;

        ScreenRect primary = FindContainingMonitor(owner, validAreas);

        var candidates = new List<(ScreenRect Rect, ScreenRect Area, int MonitorPenalty, double VisualDistance)>();

        void AddCandidatesForMonitor(ScreenRect area, int monitorPenalty)
        {
            // Preferred flanking positions relative to owner: Left, Right, Below, Above
            var raw = new[]
            {
                new ScreenRect(owner.Left - popupWidth - gap, owner.Top, popupWidth, popupHeight),
                new ScreenRect(owner.Right + gap, owner.Top, popupWidth, popupHeight),
                new ScreenRect(owner.Left, owner.Bottom + gap, popupWidth, popupHeight),
                new ScreenRect(owner.Left, owner.Top - popupHeight - gap, popupWidth, popupHeight),
                // Vertically centered variants
                new ScreenRect(owner.Left - popupWidth - gap, owner.CenterY - popupHeight * 0.5, popupWidth, popupHeight),
                new ScreenRect(owner.Right + gap, owner.CenterY - popupHeight * 0.5, popupWidth, popupHeight),
                // Work area edges / corners (best visual separation if cramped)
                new ScreenRect(area.Left + gap, area.Top + gap, popupWidth, popupHeight),
                new ScreenRect(area.Right - popupWidth - gap, area.Top + gap, popupWidth, popupHeight),
                new ScreenRect(area.Left + gap, area.Bottom - popupHeight - gap, popupWidth, popupHeight),
                new ScreenRect(area.Right - popupWidth - gap, area.Bottom - popupHeight - gap, popupWidth, popupHeight),
            };

            foreach (var r in raw)
            {
                var clamped = r.ClampTo(area);
                double dx = clamped.CenterX - owner.CenterX;
                double dy = clamped.CenterY - owner.CenterY;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                candidates.Add((clamped, area, monitorPenalty, dist));
            }
        }

        AddCandidatesForMonitor(primary, 0);
        for (int i = 0; i < validAreas.Length; i++)
        {
            if (validAreas[i] != primary)
                AddCandidatesForMonitor(validAreas[i], 1);
        }

        ScreenRect bestRect = candidates[0].Rect;
        ScreenRect bestArea = candidates[0].Area;
        double bestOwnerOverlap = double.MaxValue;
        double bestPopupOverlap = double.MaxValue;
        int bestMonitorPenalty = int.MaxValue;
        double bestScoreDist = double.MaxValue;

        foreach (var (rect, area, monPenalty, dist) in candidates)
        {
            double ownerOverlap = rect.IntersectionArea(owner);
            double popupOverlap = 0;
            foreach (var ep in validPopups)
                popupOverlap += rect.IntersectionArea(ep);

            // Hierarchy:
            // 1. Zero / minimum overlap with MainWindow (owner)
            // 2. Zero / minimum overlap with other open floating windows
            // 3. Same monitor as owner when zero-overlap exists
            // 4. Closest clean visual proximity (when zero overlap), or furthest separation (when forced to overlap)
            bool better = false;
            if (Math.Abs(ownerOverlap - bestOwnerOverlap) > 1.0)
            {
                better = ownerOverlap < bestOwnerOverlap;
            }
            else if (Math.Abs(popupOverlap - bestPopupOverlap) > 1.0)
            {
                better = popupOverlap < bestPopupOverlap;
            }
            else if (monPenalty != bestMonitorPenalty)
            {
                better = monPenalty < bestMonitorPenalty;
            }
            else if (ownerOverlap < 1.0)
            {
                better = dist < bestScoreDist;
            }
            else
            {
                // When forced to overlap on a tiny screen, prefer greater center separation so main content stays visible
                better = dist > bestScoreDist;
            }

            if (better)
            {
                bestRect = rect;
                bestArea = area;
                bestOwnerOverlap = ownerOverlap;
                bestPopupOverlap = popupOverlap;
                bestMonitorPenalty = monPenalty;
                bestScoreDist = dist;
            }
        }

        double roundedLeft = Math.Round(bestRect.Left);
        double roundedTop = Math.Round(bestRect.Top);
        if (roundedLeft < bestArea.Left) roundedLeft = Math.Ceiling(bestArea.Left);
        if (roundedTop < bestArea.Top) roundedTop = Math.Ceiling(bestArea.Top);
        if (bestRect.Width <= bestArea.Width && roundedLeft + bestRect.Width > bestArea.Right)
            roundedLeft = Math.Floor(bestArea.Right - bestRect.Width);
        if (bestRect.Height <= bestArea.Height && roundedTop + bestRect.Height > bestArea.Bottom)
            roundedTop = Math.Floor(bestArea.Bottom - bestRect.Height);

        double maxLeft = Math.Max(bestArea.Left, bestArea.Right - bestRect.Width);
        double maxTop = Math.Max(bestArea.Top, bestArea.Bottom - bestRect.Height);
        if (roundedLeft < bestArea.Left || roundedLeft > maxLeft)
            roundedLeft = Math.Clamp(bestRect.Left, bestArea.Left, maxLeft);
        if (roundedTop < bestArea.Top || roundedTop > maxTop)
            roundedTop = Math.Clamp(bestRect.Top, bestArea.Top, maxTop);
        return (roundedLeft, roundedTop);
    }

    private static ScreenRect FindContainingMonitor(ScreenRect owner, IReadOnlyList<ScreenRect> workAreas)
    {
        double cx = owner.CenterX;
        double cy = owner.CenterY;
        foreach (var wa in workAreas)
        {
            if (cx >= wa.Left && cx <= wa.Right && cy >= wa.Top && cy <= wa.Bottom)
                return wa;
        }

        ScreenRect best = workAreas[0];
        double maxArea = -1;
        foreach (var wa in workAreas)
        {
            double area = owner.IntersectionArea(wa);
            if (area > maxArea)
            {
                maxArea = area;
                best = wa;
            }
        }
        return best;
    }
}
