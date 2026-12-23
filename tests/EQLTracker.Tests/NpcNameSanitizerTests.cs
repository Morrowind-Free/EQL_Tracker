using EQLTracker.Core.Data;
using Xunit;

namespace EQLTracker.Tests;

public sealed class NpcNameSanitizerTests
{
    [Fact]
    public void SplitAndCleanBisSources_DoesNotSplitMidNameLevelAnnotation()
    {
        var sources = NpcNameSanitizer.SplitAndCleanBisSources("a goblin (level 10) shaman", "Befallen");
        var only = Assert.Single(sources);
        Assert.Equal("a goblin shaman", only.CleanNpc);
    }

    [Fact]
    public void SplitAndCleanBisSources_FiltersCrossZoneDropsAndResolvesAliases()
    {
        var chardok = NpcNameSanitizer.SplitAndCleanBisSources("Befallen: MobA; Chardok: MobB", "Chardok");
        var onlyChardok = Assert.Single(chardok);
        Assert.Equal("MobB", onlyChardok.CleanNpc);

        // Alias match: "West Karana" vs "Western Plains of Karana"
        var wk = NpcNameSanitizer.SplitAndCleanBisSources("Befallen: MobA; Western Plains of Karana: Quillmane", "West Karana");
        var onlyWk = Assert.Single(wk);
        Assert.Equal("Quillmane", onlyWk.CleanNpc);

        // Un-zoned stray segment dropped when another segment matches current zone
        var leaked = NpcNameSanitizer.SplitAndCleanBisSources("MobA; Chardok: MobB", "Chardok");
        Assert.Equal("MobB", Assert.Single(leaked).CleanNpc);
    }

    [Fact]
    public void SplitAndCleanBisSources_StripsZonePrefixEvenWhenNpcContainsQuest()
    {
        var sources = NpcNameSanitizer.SplitAndCleanBisSources("Chardok: Master Questor", "Chardok");
        Assert.Equal("Master Questor", Assert.Single(sources).CleanNpc);
    }

    [Fact]
    public void SplitAndCleanBisSources_PreservesDisambiguatorInWikiTitle()
    {
        var sources = NpcNameSanitizer.SplitAndCleanBisSources("a goblin wizard (Permafrost)", "Permafrost Keep");
        var only = Assert.Single(sources);
        Assert.Equal("a goblin wizard", only.CleanNpc);
        Assert.Equal("a goblin wizard (Permafrost)", only.WikiTitle);
    }

    [Fact]
    public void ResolveEpicBracketName_PicksCleanRightVariantWhenEquivalent()
    {
        var (display, track, wiki) = NpcNameSanitizer.ResolveEpicBracketName("goblin wizard", "a goblin wizard (Permafrost)");
        Assert.Equal("goblin wizard", display);
        Assert.Equal("a goblin wizard", track);
        Assert.Equal("a goblin wizard (Permafrost)", wiki);
    }
}
