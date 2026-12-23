using EQLTracker.Core.Config;
using EQLTracker.Core.Memory;
using EQLTracker.Core.Tracking;
using Xunit;

namespace EQLTracker.Tests;

public sealed class TrackModelTests
{
    private static WorldFrame MakeWorld(int manaMax = 100, params RawActor[] actors) => new(
        new PlayerInfo(1, 1, "me", "Me", 0, 0, 0, 0, 50, 100, 100, 1.0, 0, manaMax, manaMax > 0 ? 0.5 : null, 0),
        actors,
        "Befallen",
        "befallen",
        "",
        0,
        true,
        true);

    [Fact]
    public void MeleeCharacterWithZeroManaMax_IsStillReadable()
    {
        var warriorWorld = MakeWorld(manaMax: 0);
        Assert.True(warriorWorld.IsReadable);
    }

    [Fact]
    public void FilterAndSort_RespectsKindContainExcludeAndTrackedOnTop()
    {
        var mob1 = new RawActor(2, 2, SpawnKind.Mob, 5, "a bat", "a_bat01", 50, 0, 0, 0, 100, 0, 1);
        var mob2 = new RawActor(3, 3, SpawnKind.Mob, 20, "a temple guard", "a_guard01", 10, 0, 0, 0, 100, 0, 1);
        var pet = new RawActor(4, 4, SpawnKind.Pet, 12, "a wolf", "a_wolf01", 2, 0, 0, 0, 100, 99, 1);
        var player = new RawActor(5, 5, SpawnKind.Player, 40, "Bob", "Bob", 25, 0, 0, 0, 100, 0, 0);

        var world = MakeWorld(100, mob1, mob2, pet, player);
        var candidates = FilterSortEngine.Candidates(world);

        var tracked = new TrackSet();
        var defaultRows = FilterSortEngine.Apply(candidates, new AppSettings(), tracked);
        Assert.Equal([3u, 5u, 2u], defaultRows.Select(r => r.SpawnId)); // pet hidden by default

        var noPlayers = FilterSortEngine.Apply(candidates, new AppSettings { ShowPlayer = false }, tracked);
        Assert.Equal([3u, 2u], noPlayers.Select(r => r.SpawnId));

        tracked.ToggleRow(defaultRows.First(r => r.SpawnId == 2), "display");
        var pinnedRows = FilterSortEngine.Apply(candidates, new AppSettings { TrackedOnTop = true }, tracked);
        Assert.Equal(2u, pinnedRows[0].SpawnId); // tracked mob pinned to top

        var filtered = FilterSortEngine.Apply(
            candidates,
            new AppSettings { Contain = "a ", Exclude = "bat" },
            tracked);
        Assert.Equal([3u], filtered.Select(r => r.SpawnId));
    }

    [Fact]
    public void InternalNameMode_KeepsTrailingDigitsSeparate()
    {
        var a1 = new RawActor(2, 2, SpawnKind.Mob, 10, "a lion", "a_lion01", 5, 0, 0, 0, 100, 0, 1);
        var a2 = new RawActor(3, 3, SpawnKind.Mob, 10, "a lion", "a_lion02", 10, 0, 0, 0, 100, 0, 1);
        var world = MakeWorld(100, a1, a2);
        var rows = FilterSortEngine.Candidates(world).ToDictionary(r => r.SpawnId);

        var tracked = new TrackSet();
        tracked.ToggleRow(rows[2], "internal");
        Assert.True(rows[2].IsFollowed(tracked));
        Assert.False(rows[3].IsFollowed(tracked));

        tracked.ToggleRow(rows[2], "internal");
        tracked.ToggleRow(rows[2], "display");
        Assert.True(rows[2].IsFollowed(tracked));
        Assert.True(rows[3].IsFollowed(tracked));
    }

    [Fact]
    public void TrackSet_AddEntriesAndRemove_WorkByEntryKeyAndPreserveCaches()
    {
        var tracked = new TrackSet();
        Assert.Equal(2, tracked.AddEntries(["a_lion01", "  ", "a wolf"], TrackMatchMode.Exact));
        Assert.Equal(2, tracked.Count);
        Assert.Contains(TrackEntry.MakeKey("a_lion01", TrackMatchMode.Exact), tracked.EntryKeySet);

        var entriesFirst = tracked.Entries;
        var entriesSecond = tracked.Entries;
        Assert.Same(entriesFirst, entriesSecond);

        Assert.True(tracked.AddEntry("a lion", TrackMatchMode.Exact));
        Assert.True(tracked.Matches("a lion", "a_lion02"));
        Assert.Equal("a lion", tracked.FindMatchedEntry("a lion", "a_lion02")?.Label);
        Assert.False(tracked.Matches("a lioness", "a_lioness00"));
        Assert.Null(tracked.FindMatchedEntry("a lioness", "a_lioness00"));

        Assert.True(tracked.Remove(TrackEntry.MakeKey("a_lion01", TrackMatchMode.Exact)));
        Assert.NotSame(entriesFirst, tracked.Entries);
        Assert.True(tracked.Remove(TrackEntry.MakeKey("a lion", TrackMatchMode.Exact)));
        Assert.False(tracked.Matches("a lion", "a_lion02"));
        Assert.Single(tracked.Entries);

        tracked.Clear();
        Assert.Equal(0, tracked.Count);
        Assert.Empty(tracked.Entries);
        Assert.Empty(tracked.EntryKeySet);
    }

    [Fact]
    public void FilterSortEngine_SortsByLevelNameDistance_AppliesRangesAndCollectsHits()
    {
        var m1 = new RawActor(2, 2, SpawnKind.Mob, 30, "Zebra", "zebra01", 40, 0, 0, 0, 100, 0, 1);
        var m2 = new RawActor(3, 3, SpawnKind.Mob, 10, "Alpha", "alpha01", 10, 0, 0, 0, 100, 0, 1);
        var dup = new RawActor(9, 3, SpawnKind.Mob, 10, "AlphaDup", "alpha01", 10, 0, 0, 0, 100, 0, 1);
        var p1 = new RawActor(4, 4, SpawnKind.Player, 50, "", "PlayerOne", 20, 0, 0, 0, 100, 0, 0);
        var pet = new RawActor(5, 5, SpawnKind.Pet, 20, "Wolfie", "wolfie01", 5, 0, 0, 0, 100, 1, 1);

        var world = MakeWorld(100, m1, m2, dup, p1, pet);
        var candidates = FilterSortEngine.Candidates(world);
        Assert.Equal(4, candidates.Count); // dup SpawnId 3 deduplicated

        var tracked = new TrackSet();
        tracked.AddEntry("Alpha", TrackMatchMode.Exact);
        tracked.AddEntry("Wolfie", TrackMatchMode.Exact);

        // Sort by level descending, tracked not pinned
        var byLvDesc = FilterSortEngine.Apply(
            candidates,
            new AppSettings { SortBy = "level", SortAscending = false, TrackedOnTop = false, ShowPet = true },
            tracked);
        Assert.Equal([4u, 2u, 5u, 3u], byLvDesc.Select(r => r.SpawnId));

        // Sort by name ascending
        var byNameAsc = FilterSortEngine.Apply(
            candidates,
            new AppSettings { SortBy = "name", SortAscending = true, TrackedOnTop = false, ShowPet = true },
            tracked);
        Assert.Equal([3u, 4u, 5u, 2u], byNameAsc.Select(r => r.SpawnId));

        // LevelMin / LevelMax / DistMin / DistMax / OnlyTracked with precomputed tracked IDs
        var precomputed = new HashSet<uint>([3u, 5u]);
        var ranged = FilterSortEngine.Apply(
            candidates,
            new AppSettings { LevelMin = 10, LevelMax = 35, DistMin = 8, DistMax = 30, OnlyTracked = true },
            tracked,
            precomputed);
        Assert.Equal([3u], ranged.Select(r => r.SpawnId));

        // CollectHits ignores ShowPet=false so explicitly tracked targets are never hidden
        var hitsNoPet = FilterSortEngine.CollectHits(world, tracked);
        Assert.Equal([5u, 3u], hitsNoPet.Select(h => h.SpawnId));
        Assert.Equal("Wolfie", hitsNoPet[0].Label("display"));
        Assert.Equal("Alpha", hitsNoPet[1].Label("display"));
        Assert.Equal("alpha01", hitsNoPet[1].Label("internal"));
    }

    [Fact]
    public void TrackSet_ContainsModeAndExactMode_CoexistAndRemoveIndependently()
    {
        var a1 = new RawActor(2, 2, SpawnKind.Mob, 25, "an ancient cyclops", "an_ancient_cyclops00", 15, 0, 0, 0, 100, 0, 1);
        var a2 = new RawActor(3, 3, SpawnKind.Mob, 10, "a lion", "a_lion01", 20, 0, 0, 0, 100, 0, 1);
        var a3 = new RawActor(4, 4, SpawnKind.Mob, 10, "a lion", "a_lion02", 30, 0, 0, 0, 100, 0, 1);
        var world = MakeWorld(100, a1, a2, a3);

        var tracked = new TrackSet();
        var parsed = NameMatcher.ParseTargetInputs("a_lion01, a_lion02");
        Assert.Equal(["a_lion01", "a_lion02"], parsed);

        Assert.Equal(2, tracked.AddEntries(parsed, TrackMatchMode.Exact));
        Assert.True(tracked.AddEntry("cyclops", TrackMatchMode.Contains));
        Assert.True(tracked.AddEntry("cyclops", TrackMatchMode.Exact));

        var hits = FilterSortEngine.CollectHits(world, tracked, out var matchedKeys);
        Assert.Equal([2u, 3u, 4u], hits.Select(h => h.SpawnId));
        Assert.Contains(TrackEntry.MakeKey("cyclops", TrackMatchMode.Contains), matchedKeys);
        Assert.DoesNotContain(TrackEntry.MakeKey("cyclops", TrackMatchMode.Exact), matchedKeys);
        Assert.Contains(TrackEntry.MakeKey("a_lion01", TrackMatchMode.Exact), matchedKeys);
        Assert.Contains(TrackEntry.MakeKey("a_lion02", TrackMatchMode.Exact), matchedKeys);

        // Removing Contains "cyclops" keeps Exact "cyclops"
        Assert.True(tracked.Remove(TrackEntry.MakeKey("cyclops", TrackMatchMode.Contains)));
        Assert.False(tracked.Matches("an ancient cyclops", "an_ancient_cyclops00"));
        Assert.Contains(tracked.Entries, e => e.NormalizedKey == TrackEntry.MakeKey("cyclops", TrackMatchMode.Exact));
    }

    [Fact]
    public void TrackSet_AddEntryAndCollectKeys_DoNotDuplicateAndRejectBlankUnderscores()
    {
        var tracked = new TrackSet();
        Assert.False(tracked.AddEntry("___", TrackMatchMode.Exact));
        Assert.Equal(0, tracked.Count);

        Assert.True(tracked.AddEntry("a_lion01", TrackMatchMode.Exact));
        Assert.False(tracked.AddEntry("a lion01", TrackMatchMode.Exact));
        Assert.Equal(1, tracked.Count);

        // Trailing digits must match exact digits only
        Assert.True(tracked.Matches("a lion", "a_lion01"));
        Assert.False(tracked.Matches("a lion", "a_lion02"));

        // Overlapping Exact + Contains rules both report matched keys
        Assert.True(tracked.AddEntry("lion", TrackMatchMode.Contains));
        var keys = new HashSet<string>(StringComparer.Ordinal);
        tracked.CollectMatchedEntryKeys("a lion01", "a_lion01", keys);
        Assert.Contains(TrackEntry.MakeKey("a_lion01", TrackMatchMode.Exact), keys);
        Assert.Contains(TrackEntry.MakeKey("lion", TrackMatchMode.Contains), keys);
    }

    [Fact]
    public void TrackSet_AnnotationsMergeAndRemoveBySourceWithoutDroppingManualOrOtherSources()
    {
        var tracked = new TrackSet();
        var epicAnn = new TrackAnnotation("epic:BRD-25", TrackAnnotationKind.Epic, "EPIC·BRD", "White Dragon Scale", "Lord Nagafen", ["White Dragon Scale"]);
        var bisAnn = new TrackAnnotation("bis:mob:lord nagafen", TrackAnnotationKind.BiS, "BiS", "Cloak of Flames", "Lord Nagafen", ["Cloak of Flames"]);

        Assert.True(tracked.AddOrMergeAnnotation("Lord Nagafen", TrackMatchMode.Exact, epicAnn));
        Assert.True(tracked.AddOrMergeAnnotation("Lord Nagafen", TrackMatchMode.Exact, bisAnn));
        Assert.Equal(1, tracked.Count);

        var entry = tracked.FindMatchedEntry("Lord Nagafen", "Lord_Nagafen00");
        Assert.NotNull(entry);
        Assert.Equal(2, entry.Annotations!.Count);
        Assert.Contains("[EPIC·BRD] White Dragon Scale", entry.FormatNoteSummary());
        Assert.Contains("[BiS] Cloak of Flames", entry.FormatNoteSummary());

        string key = TrackEntry.MakeKey("Lord Nagafen", TrackMatchMode.Exact);
        Assert.True(tracked.RemoveAnnotationSource(key, "bis:mob:lord nagafen"));
        Assert.Equal(1, tracked.Count); // EPIC remains

        // Adding manual track preserves EPIC annotation; clearing EPIC leaves Manual rule
        Assert.True(tracked.AddEntry("Lord Nagafen", TrackMatchMode.Exact));
        Assert.Equal(1, tracked.RemoveByAnnotationKind(TrackAnnotationKind.Epic));
        Assert.Equal(1, tracked.Count);
        Assert.Null(tracked.Entries[0].Annotations);
    }

    [Fact]
    public void TrackSet_MatchesLeadingHashAndEnglishArticlesWithoutPartialMatches()
    {
        var tracked = new TrackSet();
        Assert.True(tracked.AddEntry("Kahaptra Z`Taj", TrackMatchMode.Exact));
        Assert.True(tracked.AddEntry("Spiroc Lord", TrackMatchMode.Exact));
        Assert.True(tracked.AddEntry("a lion", TrackMatchMode.Exact));

        Assert.True(tracked.Matches("Kahaptra Z`Taj", "#Kahaptra_Z`Taj00"));
        Assert.True(tracked.Matches("The Spiroc Lord", "The_Spiroc_Lord00"));
        Assert.True(tracked.Matches("a lion", "a_lion03"));
        Assert.False(tracked.Matches("a lioness", "a_lioness00"));
    }

    [Fact]
    public void TrackEntry_PrimaryKindPrefersNonManual_AndAnnotationEqualityComparesItems()
    {
        var tracked = new TrackSet();
        Assert.True(tracked.AddEntry("Trakanon", TrackMatchMode.Exact));
        var epicAnn = new TrackAnnotation("epic:BRD-29", TrackAnnotationKind.Epic, "BRD", "Epic", "Trakanon", ["Strings"]);
        Assert.True(tracked.AddOrMergeAnnotation("Trakanon", TrackMatchMode.Exact, epicAnn));
        Assert.Equal(TrackAnnotationKind.Epic, tracked.Entries[0].PrimaryKind);

        // Value-equal annotation with new list instance returns false
        var sameAnn = new TrackAnnotation("epic:BRD-29", TrackAnnotationKind.Epic, "BRD", "Epic", "Trakanon", new List<string> { "Strings" });
        Assert.False(tracked.AddOrMergeAnnotation("Trakanon", TrackMatchMode.Exact, sameAnn));

        // Changed ItemWikiTitles content returns true
        var updatedAnn = new TrackAnnotation("epic:BRD-29", TrackAnnotationKind.Epic, "BRD", "Epic", "Trakanon", ["Strings", "Tooth"]);
        Assert.True(tracked.AddOrMergeAnnotation("Trakanon", TrackMatchMode.Exact, updatedAnn));
    }
}
