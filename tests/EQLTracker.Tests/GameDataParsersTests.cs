using EQLTracker.Core.Data;
using EQLTracker.Core.Tracking;
using Xunit;

namespace EQLTracker.Tests;

public sealed class GameDataParsersTests
{
    [Fact]
    public void EpicQuestParser_ParsesSharedTernaryRaidPlaceholderAndWikiOverrides()
    {
        const string sampleHtml = """
            <!DOCTYPE html><html><head><script>
            const CLASSES={DRU:["Druid","#3d7a2f",""],RNG:["Ranger","#4f8a5a",""],BRD:["Bard","#5b3fa0",""]};
            function shared(e){const a="RNG"===e;return[["Burning Woods",[[1,"[Telin Darkforest] (3234, 2871): hail, get {Worn Note}",{any:1,n:"Level 46+.",say:["req",[a?"What action should I take?":"I will take action"]]}]]]];}
            const DATA={};
            DATA.DRU=[...shared("DRU"),["Greater Faydark",[[2,"[Faelin Bloodbriar] (1500, 500): give Worn Note, get {Faelin's Ring}",{n:"Placeholder is an orc pawn."}]]]];
            DATA.RNG=[...shared("RNG"),["Plane of Hate",[[41,"Innoruuk or a mini boss: loot {Shattered Emerald of Corruption}",{r:1,any:1}]]]];
            DATA.BRD=[["Sebilis (Lute Strings)",[[29,"Raid: kill [Trakanon] (-2133, -679), loot {Undead Dragongut Strings}",{r:1}]]]];
            const WIKI_NAME={"Worn Note":"Worn note"};
            const NO_PAGE=new Set(["shattered emerald of corruption"]);
            </script></head><body></body></html>
            """;

        var epics = EpicQuestParser.ParseHtml(sampleHtml);
        Assert.NotEmpty(epics);

        var dru1 = Assert.Single(epics, e => e.ClassCode == "DRU" && e.StepNumber == 1);
        Assert.Equal("Telin Darkforest", dru1.TargetNpc);
        Assert.Equal("burningwood", dru1.CanonicalZoneKey);
        Assert.Equal(["I will take action"], dru1.SayPhrases);
        Assert.Contains("Worn note", dru1.ItemWikiTitles);
        Assert.Equal("3234, 2871", dru1.CoordsText);

        var rng1 = Assert.Single(epics, e => e.ClassCode == "RNG" && e.StepNumber == 1);
        Assert.Equal(["What action should I take?"], rng1.SayPhrases);

        var druPh = Assert.Single(epics, e => e.Id == "DRU-2-PH");
        Assert.Equal("orc pawn", druPh.TargetNpc);
        Assert.Equal(QuestTargetKind.Placeholder, druPh.TargetKind);

        var rngRaid = Assert.Single(epics, e => e.ClassCode == "RNG" && e.StepNumber == 41);
        Assert.True(rngRaid.IsRaid);
        Assert.Empty(rngRaid.ItemWikiTitles); // NO_PAGE excluded

        var brdRaid = Assert.Single(epics, e => e.ClassCode == "BRD" && e.StepNumber == 29);
        Assert.Equal("sebilis", brdRaid.CanonicalZoneKey);
        Assert.Equal("Trakanon", brdRaid.TargetNpc);
        Assert.True(brdRaid.IsRaid);
        Assert.Equal(QuestTargetKind.Kill, brdRaid.TargetKind);
    }

    [Fact]
    public void RaceQuestParser_BuildsAll16RacesAndEnrichesFromHtml()
    {
        var seedOnly = RaceQuestParser.BuildFromSeedOnly();
        Assert.Equal(16, RaceQuestParser.GetKnownRaceSlugs().Count);
        Assert.Contains(seedOnly, r => r.RaceSlug == "dark-elf" && r.CanonicalZoneKey == "neriakc" && r.TargetNpc == "Lokar To'Biath");
        Assert.Contains(seedOnly, r => r.RaceSlug == "iksar" && r.CanonicalZoneKey == "nro" && r.TargetNpc == "Crusader Iktra");

        var htmlMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["dwarf"] = """<div class="scholar"><strong>Tip</strong><p>Brew 800 Tonics.</p></div><ol class="steps"><li class="route-step">Trade in /loc +500, -200</li></ol>"""
        };
        var enriched = RaceQuestParser.BuildFromLivePages(htmlMap);
        var dwarf = Assert.Single(enriched, r => r.RaceSlug == "dwarf" && r.TargetNpc == "Trantor Everhot");
        Assert.Contains("Brew 800 Tonics", dwarf.RouteNotes);
    }

    [Fact]
    public void BisZoneParser_ParsesIndexLootRowsTooltipJsonAndWikiDrops()
    {
        const string idxHtml = """
            <a class="card" href="/zones/chardok/"><div class="card-heading"><strong>Chardok</strong></div><div class="card-flags"><span class="index-zone-flag index-zone-flag-raid">Raid</span></div></a>
            <a class="card" href="/zones/befallen/"><div class="card-heading"><strong>Befallen</strong></div></a>
            """;
        var index = BisZoneParser.ParseZoneIndex(idxHtml);
        Assert.Equal(2, index.Count);
        Assert.True(index[0].HasRaidFlag);
        Assert.Equal("chardok", index[0].CanonicalZoneKey);
        Assert.False(index[1].HasRaidFlag);

        const string zoneHtml = """
            <section class="panel">
              <div class="panel-head"><h2>Top Weapons in Chardok</h2></div>
              <ol class="loot-list">
                <li class="loot-row" data-loot-name="Shard of Night">
                  <div class="rank">1</div>
                  <span class="effect-chip">Proc: Tap</span>
                  <div class="loot-source">Queen Velazul Di`zok</div>
                </li>
              </ol>
            </section>
            <script id="zoneTooltipData" type="application/json">
            {"itemTips":{"Shard of Night":{"name":"Shard of Night","flags":"Lore · Attunable","lines":["Slot: PRIMARY","DMG: 21","Class: SHD","Drops From: Chardok: Queen Velazul Di`zok"]}}}
            </script>
            """;
        var wikiDrops = new Dictionary<(string, string), DropInstanceType>
        {
            [(NameMatcher.FoldName("Queen Velazul Di`zok"), NameMatcher.FoldName("Shard of Night"))] = DropInstanceType.Raid,
        };

        var (items, summaries) = BisZoneParser.ParseZonePage(zoneHtml, "Chardok", "chardok", true, wikiDrops);
        var item = Assert.Single(items);
        Assert.Equal("Shard of Night", item.ItemName);
        Assert.Equal("PRIMARY", item.Slot);
        Assert.Equal(["SHD"], item.Classes);
        Assert.Equal(DropInstanceType.Raid, item.InstanceMode);
        Assert.Equal("Queen Velazul Di`zok", item.DropNpc);

        var sum = Assert.Single(summaries);
        Assert.Equal(WikiEntityKind.Item, sum.Kind);
        Assert.Contains("Lore · Attunable", sum.SummaryLines);
    }

    [Fact]
    public void EqlWikiClient_ParsesDropsAndWikitextAndValidatesUrls()
    {
        Assert.True(EqlWikiClient.IsAllowedWikiUrl("https://eqlwiki.com/Lord_Nagafen"));
        Assert.False(EqlWikiClient.IsAllowedWikiUrl("https://evil.example.com/Lord_Nagafen"));
        Assert.False(EqlWikiClient.IsAllowedWikiUrl("javascript:alert(1)"));

        const string dropsJson = """
            {"eqldrops":{"rows":[{"npc":"Lord Nagafen","item":"Cloak of Flames","instance":"raid"}]}}
            """;
        var dropsMap = new Dictionary<(string, string), DropInstanceType>();
        EqlWikiClient.ParseEqlDropsJson(dropsJson, DropInstanceType.Unknown, dropsMap);
        Assert.Equal(DropInstanceType.Raid, dropsMap[(NameMatcher.FoldName("Lord Nagafen"), NameMatcher.FoldName("Cloak of Flames"))]);

        const string revJson = """
            {
              "query": {
                "pages": [
                  {
                    "title": "Lord Nagafen",
                    "revisions": [
                      {
                        "timestamp": "2026-12-21T23:01:03Z",
                        "slots": {
                          "main": {
                            "content": "{{Namedmobpage\n| name = Lord Nagafen\n| race = Lava Dragon\n| class = [[Warrior]]\n| level = 55\n| zone = [[Nagafen's Lair]]\n| location = (-1395, -871)\n| HP = 32000\n| special = Summon, Unmezzable\n| drops =\n* [[Cloak of Flames]]\n}}"
                          }
                        }
                      }
                    ]
                  }
                ]
              }
            }
            """;
        var entities = EqlWikiClient.ParseQueryRevisionsJson(revJson);
        var npc = Assert.Single(entities);
        Assert.Equal(WikiEntityKind.Npc, npc.Kind);
        Assert.Equal("Lv55", npc.LevelText);
        Assert.Equal("HP 32000", npc.HpText);
        Assert.Contains("Cloak of Flames", npc.NotableDrops);
    }

    [Fact]
    public void ZoneAliasRegistry_DistinguishesNormalAndRaidPresets()
    {
        var normal = ZoneAliasRegistry.Resolve("southkarana", "", "South Karana", "", 0);
        Assert.Equal(ZoneInstanceMode.Normal, normal.Mode);
        Assert.Equal("southkarana", normal.PresetZoneKey);

        var raid = ZoneAliasRegistry.Resolve("veeshan_eqlraidgroup", "veeshan", "Veeshan's Peak", "Veeshan's Peak (Raid)", 42);
        Assert.Equal(ZoneInstanceMode.Raid, raid.Mode);
        Assert.Equal("veeshan", raid.BaseZoneKey);
        Assert.Equal("veeshan_eqlraidgroup", raid.PresetZoneKey);

        var chardokRaid = ZoneAliasRegistry.Resolve("chardok", "chardok", "Chardok", "Chardok (Raid)", 77);
        Assert.Equal(ZoneInstanceMode.Raid, chardokRaid.Mode);
        Assert.Equal("chardok::raid", chardokRaid.PresetZoneKey);
    }

    [Fact]
    public void GameDataCacheStore_SavesLoadsAndClearsAtomically()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"eql_cache_test_{Guid.NewGuid():N}");
        try
        {
            var store = new GameDataCacheStore(tmp);
            store.SaveEpics([
                new EpicStepTarget("BRD-29", "BRD", "Bard", "Old Sebilis", "sebilis", true, 29, "Trakanon", QuestTargetKind.Kill, ["Undead Dragongut Strings"], "Kill Trakanon", "", "-2133, -679", [], "Trakanon", ["Undead Dragongut Strings"])
            ]);
            store.SaveZoneBis("chardok",
                [new BisItemInfo("Shard of Night", "shard-of-night", BisCategory.Weapon, 1, "PRIMARY", ["SHD"], "Lore", ["DMG: 21"], "", "Queen Velazul Di`zok", "Chardok", "chardok", DropInstanceType.Raid, "Shard of Night", "Queen Velazul Di`zok")],
                [new WikiEntitySummary("Shard of Night", WikiEntityKind.Item, ["Slot: PRIMARY"], "", "", "Chardok", "", "", ["Queen Velazul Di`zok"], "https://eqlwiki.com/Shard_of_Night", DateTimeOffset.UtcNow)]);

            var reloaded = new GameDataCacheStore(tmp);
            reloaded.LoadFromDisk();
            Assert.Single(reloaded.GetEpicsForZone("sebilis"));
            Assert.Single(reloaded.GetBisForZone("chardok"));
            Assert.NotNull(reloaded.FindItem("Shard of Night"));

            reloaded.ClearAll();
            Assert.Empty(reloaded.GetEpicsForZone("sebilis"));
            Assert.Null(reloaded.FindItem("Shard of Night"));
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }
}
