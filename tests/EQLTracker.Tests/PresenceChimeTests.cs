using EQLTracker.Core.Tracking;
using Xunit;

namespace EQLTracker.Tests;

public sealed class PresenceChimeTests
{
    [Fact]
    public void ObserveEntries_ChimesPerTarget_AndPreservesStateAcrossLoading()
    {
        var tracker = new PresenceChimeTracker();
        string keyA = TrackEntry.MakeKey("a_mob01", TrackMatchMode.Exact);
        string keyB = TrackEntry.MakeKey("Quillmane", TrackMatchMode.Exact);

        // Absent -> no chime
        Assert.False(tracker.ObserveEntries([keyA], new HashSet<string>()));
        Assert.False(tracker.WasPresent);

        // Target A spawns -> chimes
        Assert.True(tracker.ObserveEntries([keyA], new HashSet<string>([keyA])));
        Assert.True(tracker.WasPresent);
        // Target A stays present -> no chime
        Assert.False(tracker.ObserveEntries([keyA], new HashSet<string>([keyA])));

        // Target B added while A is present, B is not spawned yet -> no chime
        Assert.False(tracker.ObserveEntries([keyA, keyB], new HashSet<string>([keyA])));

        // Loading / zoning frame -> preserves state, no chime
        Assert.False(tracker.ObserveEntries(null, null));
        Assert.True(tracker.WasPresent);

        // Target B spawns while A is still present -> chimes!
        Assert.True(tracker.ObserveEntries([keyA, keyB], new HashSet<string>([keyA, keyB])));
        // Both stay present -> no chime
        Assert.False(tracker.ObserveEntries([keyA, keyB], new HashSet<string>([keyA, keyB])));

        // Target B despawns, A stays present -> no chime; B respawns -> chimes again
        Assert.False(tracker.ObserveEntries([keyA, keyB], new HashSet<string>([keyA])));
        Assert.True(tracker.ObserveEntries([keyA, keyB], new HashSet<string>([keyA, keyB])));

        // Empty active keys clears presence
        Assert.False(tracker.ObserveEntries([], new HashSet<string>([keyA])));
        Assert.False(tracker.WasPresent);

        // Reset clears all state
        tracker.Reset();
        Assert.False(tracker.WasPresent);
        Assert.True(tracker.ObserveEntries([keyA], new HashSet<string>([keyA])));
    }
}
