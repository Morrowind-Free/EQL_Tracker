using EQLTracker.Core.Tracking;
using Xunit;

namespace EQLTracker.Tests;

public sealed class NameMatcherTests
{
    [Fact]
    public void FoldAndPlain_HandleUnderscoresAndTrailingDigits()
    {
        Assert.Equal("a lion01", NameMatcher.FoldName("a_lion01"));
        Assert.Equal("a lion", NameMatcher.PlainName("a_lion01"));
        Assert.Equal("a lion", NameMatcher.PlainFromFolded("a lion01"));
        Assert.Equal("a lioness", NameMatcher.PlainName("a_lioness02"));
        Assert.Equal("a lion", NameMatcher.SelectLabel("a lion", "a_lion01", "display"));
        Assert.Equal("a_lion01", NameMatcher.SelectLabel("a lion", "a_lion01", "internal"));
    }

    [Fact]
    public void NameMeets_MatchesDisplayOrInternalWithDigitRules()
    {
        Assert.True(NameMatcher.NameMeets("a lion", "a_lion01", "a lion"));
        Assert.True(NameMatcher.NameMeets("a lion", "a_lion01", "a_lion01"));
        Assert.False(NameMatcher.NameMeets("a lion", "a_lion02", "a lion01"));
        Assert.False(NameMatcher.NameMeets("a lioness", "a_lioness01", "a lion"));
        Assert.True(NameMatcher.NameMeets("Lord Nagafen", "Lord_Nagafen", "lord nagafen"));
        Assert.True(NameMatcher.NameMeets("Queen Velazul Di'zok", "Queen_Velazul_Di'zok00", "Queen Velazul Di`zok"));
        Assert.True(NameMatcher.NameMeets("Faelin's Ring", "Faelin's_Ring", "Faelin’s Ring"));
        // Leading '#' or '*' on named mobs and leading English articles ("a "/"an "/"the ")
        Assert.True(NameMatcher.NameMeets("Kahaptra Z`Taj", "#Kahaptra_Z`Taj00", "Kahaptra Z`Taj"));
        Assert.True(NameMatcher.NameMeets("Kahaptra Z`Taj", "#Kahaptra_Z`Taj00", "#Kahaptra Z`Taj"));
        Assert.True(NameMatcher.NameMeets("*Stanos Herkanor", "*Stanos_Herkanor00", "Stanos Herkanor"));
        Assert.True(NameMatcher.NameMeets("Stanos Herkanor", "Stanos_Herkanor00", "*Stanos Herkanor"));
        Assert.True(NameMatcher.NameMeets("*Renux Herkanor", "*Renux_Herkanor00", "Renux Herkanor"));
        Assert.True(NameMatcher.NameMeets("#*Boss Mob", "#*Boss_Mob00", "Boss Mob"));
        Assert.True(NameMatcher.NameMeets("The Spiroc Lord", "The_Spiroc_Lord00", "Spiroc Lord"));
        Assert.True(NameMatcher.NameMeets("an orc pawn", "an_orc_pawn01", "orc pawn"));
        Assert.False(NameMatcher.NameMeets("an ancient cyclops", "an_ancient_cyclops00", "cyclops"));
        Assert.False(NameMatcher.NameMeets("a lioness", "a_lioness01", "lion"));
    }

    [Fact]
    public void ParseTargetInputs_SupportsFullWidthSeparatorsAndRejectsBlankUnderscores()
    {
        var parsedTargets = NameMatcher.ParseTargetInputs("a_lion01，a_lion02；Quillmane\n___");
        Assert.Equal(["a_lion01", "a_lion02", "Quillmane"], parsedTargets);

        Assert.True(NameMatcher.NameContains("an ancient cyclops", "an_ancient_cyclops00", "CYCLOPS"));
        Assert.False(NameMatcher.NameContains("a bat", "a_bat01", "___"));
    }

    [Fact]
    public void TrackSet_And_WikiLookup_HandleLeadingAsteriskAndHash()
    {
        var trackSet = new TrackSet();
        Assert.True(trackSet.AddEntry("Stanos Herkanor", TrackMatchMode.Exact));
        Assert.True(trackSet.AddEntry("Renux Herkanor", TrackMatchMode.Exact));

        Assert.True(trackSet.Matches("*Stanos Herkanor", "*Stanos_Herkanor00"));
        Assert.NotNull(trackSet.FindMatchedEntry("*Renux Herkanor", "*Renux_Herkanor00"));

        Assert.Equal("Stanos Herkanor", EQLTracker.Core.Data.NpcNameSanitizer.CleanSingleTrackLabel("*Stanos Herkanor"));
        Assert.Contains("Stanos_Herkanor", EQLTracker.Core.Data.EqlWikiClient.BuildWikiUrl("*Stanos Herkanor"));
        Assert.DoesNotContain("*", EQLTracker.Core.Data.EqlWikiClient.BuildWikiUrl("*Stanos Herkanor"));
        Assert.Equal("https://eqlwiki.com/", EQLTracker.Core.Data.EqlWikiClient.BuildWikiUrl("*"));
    }
}
