using EQLTracker.Core.Tracking;
using Xunit;

namespace EQLTracker.Tests;

public sealed class RefreshSchedulerTests
{
    [Fact]
    public void PausesWhenCollapsedOrHiddenWithoutTrackedTargets()
    {
        var collapsedNoMap = new UiPresenceState(true, false, false, false, PauseWhenCollapsed: true);
        var decision = RefreshScheduler.ComputeNext(collapsedNoMap, hasTrackedTargets: false, soundEnabled: true, isForeground: true, activeChange: true, consecutiveIdleTicks: 0);
        Assert.Equal(RefreshMode.Paused, decision.Mode);
        Assert.Equal(Timeout.Infinite, decision.DelayMs);

        var hiddenNoSound = new UiPresenceState(false, false, false, false, PauseWhenCollapsed: true);
        var decisionHidden = RefreshScheduler.ComputeNext(hiddenNoSound, hasTrackedTargets: true, soundEnabled: false, isForeground: true, activeChange: true, consecutiveIdleTicks: 0);
        Assert.Equal(RefreshMode.Paused, decisionHidden.Mode);
        Assert.Equal(Timeout.Infinite, decisionHidden.DelayMs);
    }

    [Fact]
    public void UsesTrackedOnlyAndSlowBackoffWhenCollapsedOrHiddenWithTargets()
    {
        var collapsed = new UiPresenceState(true, false, false, false, PauseWhenCollapsed: true);
        var d1 = RefreshScheduler.ComputeNext(collapsed, hasTrackedTargets: true, soundEnabled: true, isForeground: true, activeChange: true, consecutiveIdleTicks: 0);
        Assert.Equal(RefreshMode.TrackedOnly, d1.Mode);
        Assert.Equal(1200, d1.DelayMs);

        var hiddenWithSound = new UiPresenceState(false, false, false, false, PauseWhenCollapsed: true);
        var d2 = RefreshScheduler.ComputeNext(hiddenWithSound, hasTrackedTargets: true, soundEnabled: true, isForeground: true, activeChange: true, consecutiveIdleTicks: 0);
        Assert.Equal(RefreshMode.TrackedOnly, d2.Mode);
        Assert.Equal(1500, d2.DelayMs);

        var collapsedKeepAlive = new UiPresenceState(true, false, false, false, PauseWhenCollapsed: false);
        var d3 = RefreshScheduler.ComputeNext(collapsedKeepAlive, hasTrackedTargets: false, soundEnabled: false, isForeground: true, activeChange: true, consecutiveIdleTicks: 0);
        Assert.Equal(RefreshMode.TrackedOnly, d3.Mode);
    }

    [Fact]
    public void AdaptsIntervalsForMiniMapAndExpandedWindow()
    {
        var miniMapTracked = new UiPresenceState(true, false, true, false, PauseWhenCollapsed: true);
        Assert.Equal(new RefreshDecision(RefreshMode.TrackedOnly, 250),
            RefreshScheduler.ComputeNext(miniMapTracked, false, true, isForeground: true, activeChange: true, consecutiveIdleTicks: 0));
        Assert.Equal(new RefreshDecision(RefreshMode.TrackedOnly, 500),
            RefreshScheduler.ComputeNext(miniMapTracked, false, true, isForeground: true, activeChange: false, consecutiveIdleTicks: 2));
        Assert.Equal(new RefreshDecision(RefreshMode.TrackedOnly, 900),
            RefreshScheduler.ComputeNext(miniMapTracked, false, true, isForeground: true, activeChange: false, consecutiveIdleTicks: 5));

        var expanded = new UiPresenceState(true, true, false, false, PauseWhenCollapsed: true);
        Assert.Equal(new RefreshDecision(RefreshMode.Full, 300),
            RefreshScheduler.ComputeNext(expanded, false, true, isForeground: true, activeChange: true, consecutiveIdleTicks: 0));
        Assert.Equal(new RefreshDecision(RefreshMode.Full, 550),
            RefreshScheduler.ComputeNext(expanded, false, true, isForeground: true, activeChange: false, consecutiveIdleTicks: 1));
        Assert.Equal(new RefreshDecision(RefreshMode.Full, 900),
            RefreshScheduler.ComputeNext(expanded, false, true, isForeground: true, activeChange: false, consecutiveIdleTicks: 4));
        Assert.Equal(new RefreshDecision(RefreshMode.Full, 1200),
            RefreshScheduler.ComputeNext(expanded, false, true, isForeground: false, activeChange: true, consecutiveIdleTicks: 0));

        // Hidden window must not return Full even if MainWindowExpanded is true
        var hiddenExpanded = new UiPresenceState(false, true, false, false, PauseWhenCollapsed: true);
        Assert.Equal(RefreshMode.Paused, RefreshScheduler.ResolveMode(hiddenExpanded, false, false));
    }
}
