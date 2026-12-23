using EQLTracker.Core.Data;
using Xunit;

namespace EQLTracker.Tests;

public sealed class BisRankingEngineTests
{
    private static BisItemInfo MakeItem(
        string name,
        string slot,
        string zoneKey,
        ExpansionEra era,
        DropInstanceType inst,
        params string[] statLines) =>
        new(
            name,
            ZoneAliasRegistry.ToSlug(name),
            slot is "PRIMARY" or "SECONDARY" ? BisCategory.Weapon : BisCategory.Gear,
            1,
            slot,
            ["WAR"],
            "MAGIC",
            statLines,
            "",
            "Boss",
            zoneKey,
            zoneKey,
            inst,
            name,
            "Boss",
            era);

    [Fact]
    public void Kunark55_IncludesKunarkAndEvergreenClassic_PrunesLowClassicFiller()
    {
        var items = new List<BisItemInfo>
        {
            MakeItem("Kunark Blade", "PRIMARY", "veeshan", ExpansionEra.Kunark, DropInstanceType.Raid, "Slot: PRIMARY", "DMG: 42", "Atk Delay: 35", "STR: +10"),
            MakeItem("Befallen Rusty Stick", "PRIMARY", "befallen", ExpansionEra.Classic, DropInstanceType.Normal, "Slot: PRIMARY", "DMG: 4", "Atk Delay: 30"),
            MakeItem("Cloak of Flames", "BACK", "soldungb", ExpansionEra.Classic, DropInstanceType.Raid, "Slot: BACK", "AC: 10", "Haste: +36%", "HP: +50"),
            MakeItem("Leather Cape", "BACK", "befallen", ExpansionEra.Classic, DropInstanceType.Normal, "Slot: BACK", "AC: 2"),
        };

        var ranked55 = BisRankingEngine.RankForEra(items, BisEraMode.Kunark55);
        Assert.Equal(4, ranked55.Count);

        var kunarkBlade = Assert.Single(ranked55, i => i.ItemName == "Kunark Blade");
        var rustyStick = Assert.Single(ranked55, i => i.ItemName == "Befallen Rusty Stick");
        var cloak = Assert.Single(ranked55, i => i.ItemName == "Cloak of Flames");
        var leatherCape = Assert.Single(ranked55, i => i.ItemName == "Leather Cape");

        Assert.True(kunarkBlade.IsEndgameBiS);
        Assert.Equal(1, kunarkBlade.GlobalSlotRank);
        Assert.False(rustyStick.IsEndgameBiS);
        Assert.True(cloak.IsEndgameBiS); // Evergreen 36% haste cloak
        Assert.False(leatherCape.IsEndgameBiS);
    }

    [Fact]
    public void Classic50_ExcludesKunarkItems_AndRanksClassicGear()
    {
        var items = new List<BisItemInfo>
        {
            MakeItem("Kunark Blade", "PRIMARY", "veeshan", ExpansionEra.Kunark, DropInstanceType.Raid, "Slot: PRIMARY", "DMG: 42", "Atk Delay: 35"),
            MakeItem("Ykesha Club", "PRIMARY", "gukbottom", ExpansionEra.Classic, DropInstanceType.Normal, "Slot: PRIMARY", "DMG: 10", "Atk Delay: 24", "STR: +5"),
        };

        var ranked50 = BisRankingEngine.RankForEra(items, BisEraMode.Classic50);
        var only = Assert.Single(ranked50);
        Assert.Equal("Ykesha Club", only.ItemName);
        Assert.True(only.IsEndgameBiS);
    }

    [Fact]
    public void ScoreItem_DoesNotDoubleCountProcFocusOrWornAsClicky()
    {
        var baseItem = MakeItem("Base Ring", "FINGER", "befallen", ExpansionEra.Classic, DropInstanceType.Normal, "Slot: FINGER", "AC: 5");
        var procItem = MakeItem("Proc Ring", "FINGER", "befallen", ExpansionEra.Classic, DropInstanceType.Normal, "Slot: FINGER", "AC: 5", "Combat Effect: Burn");
        var focusItem = MakeItem("Focus Ring", "FINGER", "befallen", ExpansionEra.Classic, DropInstanceType.Normal, "Slot: FINGER", "AC: 5", "Focus Effect: Fire");
        var clickItem = MakeItem("Click Ring", "FINGER", "befallen", ExpansionEra.Classic, DropInstanceType.Normal, "Slot: FINGER", "AC: 5", "Click Effect: Gate");

        double baseScore = BisRankingEngine.ScoreItem(baseItem);
        Assert.Equal(24.0, Math.Round(BisRankingEngine.ScoreItem(procItem) - baseScore, 1));
        Assert.Equal(36.0, Math.Round(BisRankingEngine.ScoreItem(focusItem) - baseScore, 1));
        Assert.Equal(22.0, Math.Round(BisRankingEngine.ScoreItem(clickItem) - baseScore, 1));
    }

    [Fact]
    public void RankForEra_RecomputesStalePowerScoreForKunarkZone_AndHandlesLowercaseClasses()
    {
        var stale = MakeItem("Kunark Dagger", "PRIMARY", "sebilis", ExpansionEra.Classic, DropInstanceType.Normal, "Slot: PRIMARY", "DMG: 15", "Atk Delay: 20")
            with { PowerScore = 50.0, Classes = ["war", "pal", "shd"] };
        var ranked = BisRankingEngine.RankForEra([stale], BisEraMode.Kunark55);
        var item = Assert.Single(ranked);
        Assert.Equal(ExpansionEra.Kunark, item.Era);
        Assert.Equal(BisRankingEngine.ScoreItem(stale with { Era = ExpansionEra.Kunark }), item.PowerScore);

        // Lowercase multi-class tank item should share bucket with uppercase tank item
        var upper = MakeItem("Tank Sword", "PRIMARY", "sebilis", ExpansionEra.Kunark, DropInstanceType.Normal, "Slot: PRIMARY", "DMG: 20", "Atk Delay: 25")
            with { Classes = ["WAR", "PAL", "SHD"] };
        var both = BisRankingEngine.RankForEra([stale, upper], BisEraMode.Kunark55);
        Assert.Equal([1, 2], both.Select(b => b.GlobalSlotRank).OrderBy(x => x).ToArray());
    }

    [Fact]
    public void ScoreItem_ParsesPlusPrefixedAc_AndDownweightsLowFocusAndVisionWorn()
    {
        var kunarkPlate = MakeItem("Cobalt Breastplate", "CHEST", "sebilis", ExpansionEra.Kunark, DropInstanceType.Raid,
            "Slot: CHEST", "AC: +45", "HP: +55", "STR: +12", "STA: +12");
        var plainNoAc = MakeItem("No AC", "CHEST", "sebilis", ExpansionEra.Kunark, DropInstanceType.Raid,
            "Slot: CHEST", "HP: +55", "STR: +12", "STA: +12");
        Assert.Equal(Math.Round(45 * 1.4, 1), Math.Round(BisRankingEngine.ScoreItem(kunarkPlate) - BisRankingEngine.ScoreItem(plainNoAc), 1));

        var baseArmor = MakeItem("Base Helm", "HEAD", "befallen", ExpansionEra.Classic, DropInstanceType.Normal, "Slot: HEAD", "AC: 5");
        var lowFocus = MakeItem("Low Focus Helm", "HEAD", "befallen", ExpansionEra.Classic, DropInstanceType.Normal, "Slot: HEAD", "AC: 5", "Focus Effect: Mana Preservation I");
        var visionWorn = MakeItem("Vision Mask", "HEAD", "befallen", ExpansionEra.Classic, DropInstanceType.Normal, "Slot: HEAD", "AC: 5", "Worn Effect: See Invisible");

        Assert.Equal(3.0, Math.Round(BisRankingEngine.ScoreItem(lowFocus) - BisRankingEngine.ScoreItem(baseArmor), 1));
        Assert.Equal(4.0, Math.Round(BisRankingEngine.ScoreItem(visionWorn) - BisRankingEngine.ScoreItem(baseArmor), 1));
    }

    [Fact]
    public void RankForEra_PerClassUnifiedCompetition_PrunesLowLevelClassGearAndTracksBisClasses()
    {
        var endgamePlateHelm = MakeItem("Crown of Rile", "HEAD", "veeshan", ExpansionEra.Kunark, DropInstanceType.Raid,
            "Slot: HEAD", "AC: +16", "HP: +75", "MANA: +75", "STR: +20", "INT: +20", "WIS: +20")
            with { Classes = ["ALL"] };
        var cobaltHelm = MakeItem("Cobalt Helm", "HEAD", "sebilis", ExpansionEra.Kunark, DropInstanceType.Raid,
            "Slot: HEAD", "AC: +35", "HP: +40", "STR: +10", "STA: +10")
            with { Classes = ["WAR", "PAL", "SHD"] };
        var lowShdHelm = MakeItem("Wicked Sallet", "HEAD", "blackburrow", ExpansionEra.Classic, DropInstanceType.Normal,
            "Slot: HEAD", "AC: 10", "STR: 3", "STA: 3", "INT: 2", "Focus Effect: Mana Preservation I")
            with { Classes = ["SHD"] };
        var casterAllHelm = MakeItem("Caster Tiara", "HEAD", "chardok", ExpansionEra.Kunark, DropInstanceType.Normal,
            "Slot: HEAD", "AC: +6", "MANA: +125", "INT: +15", "Focus Effect: Improved Damage III")
            with { Classes = ["ALL"] };
        var allExceptCasters = MakeItem("Melee Bracer", "WRIST", "karnor", ExpansionEra.Kunark, DropInstanceType.Normal,
            "Slot: WRIST", "AC: +18", "HP: +60", "STR: +12")
            with { Classes = ["ALL", "except", "NEC", "WIZ", "MAG", "ENC"] };

        var ranked = BisRankingEngine.RankForEra(
            [endgamePlateHelm, cobaltHelm, lowShdHelm, casterAllHelm, allExceptCasters],
            BisEraMode.Kunark55);

        var lowShd = Assert.Single(ranked, i => i.ItemName == "Wicked Sallet");
        Assert.False(lowShd.IsEndgameBiS);

        var casterTiara = Assert.Single(ranked, i => i.ItemName == "Caster Tiara");
        Assert.True(casterTiara.IsEndgameBiS);
        Assert.NotNull(casterTiara.BisClasses);
        Assert.Contains("WIZ", casterTiara.BisClasses);
        Assert.DoesNotContain("WAR", casterTiara.BisClasses);

        var meleeBracer = Assert.Single(ranked, i => i.ItemName == "Melee Bracer");
        Assert.True(meleeBracer.IsEndgameBiS);
        Assert.NotNull(meleeBracer.BisClasses);
        Assert.DoesNotContain("WIZ", meleeBracer.BisClasses);
        Assert.DoesNotContain("NEC", meleeBracer.BisClasses);
    }

    [Fact]
    public void ScoreItemForClass_IsCaseInsensitive_AndHandlesBardResonance()
    {
        var item = MakeItem("Lute of Mist", "SECONDARY", "karnor", ExpansionEra.Kunark, DropInstanceType.Normal,
            "Slot: SECONDARY", "WIS: +10", "INT: +10", "CHA: +12", "Worn Effect: Resonance: 15")
            with { Classes = ["PAL", "SHD", "ENC", "BRD"] };

        Assert.Equal(BisRankingEngine.ScoreItemForClass(item, "PAL"), BisRankingEngine.ScoreItemForClass(item, "pal"));
        Assert.Equal(BisRankingEngine.ScoreItemForClass(item, "SHD"), BisRankingEngine.ScoreItemForClass(item, "shd"));
        Assert.Equal(BisRankingEngine.ScoreItemForClass(item, "ENC"), BisRankingEngine.ScoreItemForClass(item, "enc"));
        Assert.Equal(BisRankingEngine.ScoreItemForClass(item, "BRD"), BisRankingEngine.ScoreItemForClass(item, "brd"));

        double brdScore = BisRankingEngine.ScoreItemForClass(item, "brd");
        double encScore = BisRankingEngine.ScoreItemForClass(item, "enc");
        // Bard gets Resonance 15 * 4 = 60 worn bonus while Enchanter gets 0 for Resonance
        Assert.True(brdScore > encScore);
    }

    [Fact]
    public void RankForEra_MultiSlotItem_ExtractsAllSlotsAndCompetesInEachBucket()
    {
        var dualSword = MakeItem("Dual Wield Blade", "PRIMARY", "sebilis", ExpansionEra.Kunark, DropInstanceType.Normal,
            "Slot: PRIMARY SECONDARY", "DMG: 30", "Atk Delay: 25", "STR: +10");
        var strongerPrimary = MakeItem("Two-Hander King", "PRIMARY", "veeshan", ExpansionEra.Kunark, DropInstanceType.Raid,
            "Slot: PRIMARY", "DMG: 45", "Atk Delay: 30", "STR: +20");

        var slots = BisRankingEngine.ExtractEquippableSlots(dualSword);
        Assert.Equal(["PRIMARY", "SECONDARY"], slots);

        var ranked = BisRankingEngine.RankForEra([dualSword, strongerPrimary], BisEraMode.Kunark55);
        var dualRanked = Assert.Single(ranked, x => x.ItemName == "Dual Wield Blade");
        // Rank 2 in PRIMARY, Rank 1 in SECONDARY -> best rank is 1
        Assert.Equal(1, dualRanked.GlobalSlotRank);
        Assert.True(dualRanked.IsEndgameBiS);
    }
}
