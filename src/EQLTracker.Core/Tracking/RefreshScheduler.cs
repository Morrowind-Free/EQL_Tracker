using EQLTracker.Core.Memory;

namespace EQLTracker.Core.Tracking;

public enum RefreshMode
{
    Paused,
    TrackedOnly,
    Full,
}

public readonly record struct UiPresenceState(
    bool MainWindowVisible,
    bool MainWindowExpanded,
    bool MiniMapVisible,
    bool MiniMapShowAllSpawns,
    bool PauseWhenCollapsed = true,
    bool ChildToolVisible = false);

public readonly record struct RefreshDecision(RefreshMode Mode, int DelayMs);

/// <summary>
/// Decides whether the polling engine should pause, track only pinned targets, or compute the full list,
/// and dynamically scales the polling interval based on UI visibility, foreground state, and player motion.
/// </summary>
public static class RefreshScheduler
{
    public static RefreshMode ResolveMode(UiPresenceState presence, bool hasTrackedTargets, bool soundEnabled)
    {
        if (presence.MainWindowVisible && presence.MainWindowExpanded)
            return RefreshMode.Full;

        if (presence.MiniMapVisible)
            return presence.MiniMapShowAllSpawns ? RefreshMode.Full : RefreshMode.TrackedOnly;

        if (presence.ChildToolVisible)
            return RefreshMode.TrackedOnly;

        if (!presence.PauseWhenCollapsed && presence.MainWindowVisible)
            return RefreshMode.TrackedOnly;

        if (hasTrackedTargets && (presence.MainWindowVisible || soundEnabled))
            return RefreshMode.TrackedOnly;

        return RefreshMode.Paused;
    }

    public static RefreshDecision ComputeNext(
        UiPresenceState presence,
        bool hasTrackedTargets,
        bool soundEnabled,
        bool isForeground,
        bool activeChange,
        int consecutiveIdleTicks,
        bool adaptiveRefresh = true)
    {
        var mode = ResolveMode(presence, hasTrackedTargets, soundEnabled);
        if (mode == RefreshMode.Paused)
            return new RefreshDecision(RefreshMode.Paused, Timeout.Infinite);

        if (!adaptiveRefresh)
        {
            int fixedDelay = mode == RefreshMode.TrackedOnly && !presence.MiniMapVisible ? 1000 : 250;
            return new RefreshDecision(mode, fixedDelay);
        }

        if (mode == RefreshMode.TrackedOnly && !presence.MiniMapVisible)
        {
            int delay = (!presence.MainWindowVisible || !isForeground) ? 1500 : 1200;
            return new RefreshDecision(mode, delay);
        }

        if (presence.MiniMapVisible)
        {
            if (!isForeground)
                return new RefreshDecision(mode, 1000);
            if (activeChange || consecutiveIdleTicks == 0)
                return new RefreshDecision(mode, 250);
            if (consecutiveIdleTicks <= 3)
                return new RefreshDecision(mode, 500);
            return new RefreshDecision(mode, 900);
        }

        // Full mode (MainWindow expanded, MiniMap closed)
        if (!isForeground)
            return new RefreshDecision(mode, 1200);
        if (activeChange || consecutiveIdleTicks == 0)
            return new RefreshDecision(mode, 300);
        if (consecutiveIdleTicks <= 3)
            return new RefreshDecision(mode, 550);
        return new RefreshDecision(mode, 900);
    }

    public static bool HasSignificantMotion(PlayerInfo prev, PlayerInfo curr)
    {
        return Math.Abs(curr.Y - prev.Y) >= 0.5f ||
               Math.Abs(curr.X - prev.X) >= 0.5f ||
               Math.Abs(curr.Z - prev.Z) >= 0.5f ||
               Math.Abs(DirectionMath.HeadingDelta(prev.Heading, curr.Heading)) >= 1.5 ||
               curr.Hp != prev.Hp ||
               curr.Mana != prev.Mana ||
               curr.Level != prev.Level;
    }
}
