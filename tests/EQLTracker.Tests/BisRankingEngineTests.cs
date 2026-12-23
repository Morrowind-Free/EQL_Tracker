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
}
