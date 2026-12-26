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
            const CLASSES={DRU:["Druid","#3d7a2f",""],RNG:["Ranger","#4f8a5a",""],BRD:["Bard","#5b3fa0",""],WIZ:["Wizard","#3a6a9c",""]};
            function shared(e){const a="RNG"===e;return[["Burning Woods",[[1,"[Telin Darkforest] (3234, 2871): hail, get {Worn Note}",{any:1,n:"Level 46+.",say:["req",[a?"What action should I take?":"I will take action"]]}]]]];}
            const DATA={};
            DATA.DRU=[...shared("DRU"),["Greater Faydark",[[2,"[Faelin Bloodbriar] (1500, 500): give Worn Note, get {Faelin's Ring}",{n:"Placeholder is an orc pawn."}]]]];
            DATA.RNG=[...shared("RNG"),["Plane of Hate",[[41,"Innoruuk or a mini boss: loot {Shattered Emerald of Corruption}",{r:1,any:1}]]]];
            DATA.BRD=[["Sebilis (Lute Strings)",[[29,"Raid: kill [Trakanon] (-2133, -679), loot {Undead Dragongut Strings}",{r:1}]]]];
            DATA.WIZ=[["Permafrost",[[10,"Kill [goblin wizard|a goblin wizard (Permafrost)] and [Maestro of Rancor|Maestro] and [Spiroc Lord|The Spiroc Lord]",{n:"Multiple mobs"}]]]];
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

        var wizStep = Assert.Single(epics, e => e.ClassCode == "WIZ" && e.StepNumber == 10);
        Assert.Equal("a goblin wizard", wizStep.TargetNpc);
        Assert.Equal("a goblin wizard (Permafrost)", wizStep.NpcWikiTitle);
        Assert.DoesNotContain("|", wizStep.Summary);
        Assert.Contains("Kill goblin wizard", wizStep.Summary);

        // Pick-up + turn-in to a bracketed NPC should be classified as Talk and remain trackable
        const string turnInHtml = """
            <!DOCTYPE html><html><script>
            const CLASSES={ENC:["Enchanter","",""]};
            const DATA={};
            DATA.ENC=[["Oggok",[[14,"Pick up Large Muddy Sandals by Brokk's hut (230, 380) and give them to [Bozlum Blossom] (540, 1150), get {Scribbled Parchment}"]]]];
            </script></html>
            """;
        var turnInEpics = EpicQuestParser.ParseHtml(turnInHtml);
        var enc14 = Assert.Single(turnInEpics);
        Assert.Equal("Bozlum Blossom", enc14.TargetNpc);
        Assert.Equal(QuestTargetKind.Talk, enc14.TargetKind);

        // Multi-part city disambiguation (Kaladim/Felwithe/Neriak/Erudin/Cabilis/Qeynos)
        const string cityHtml = """
            <!DOCTYPE html><html><head><script>
            const CLASSES={ROG:["Rogue","",""],ENC:["Enchanter","",""],SHM:["Shaman","",""],PAL:["Paladin","",""]};
            const DATA={};
            DATA.ROG=[["Kaladim",[[1,"Pickpocket [Founy Jestands] (520, 307, north side): {Stained Parchment Top}"]]],["Neriak",[[2,"Pickpocket [Tani N`Mar] (650, -1300, Third Gate): {Stained Parchment Bottom}"]]]];
            DATA.ENC=[["Felwithe",[[18,"[Farios Elianos] (380, -845, south side): give Crushed Pot"],[19,"[Merchant Nora] (145, -415, north side): give Grocery List"]]],["Neriak",[[10,"[Rysva To`Biath] (11, -848, Blind Fish): give book"]]]];
            DATA.SHM=[["Cabilis (piece 1)",[[10,"[Vessel Drozlin] (shaman guild, 591, -826): loot {Xolion Rod}"]]]];
            DATA.PAL=[["Erudin",[[44,"[Mairee Silentone] (761, 556, basement, Erudin Palace side): give Soulbound Hammer"]]],["Qeynos",[[1,"[Lashun Novashine] (North Qeynos, -158, -350): give Bone Chips"]]]];
            </script></head><body></body></html>
            """;
        var cityEpics = EpicQuestParser.ParseHtml(cityHtml);
        Assert.Equal("kaladimb", Assert.Single(cityEpics, e => e.TargetNpc == "Founy Jestands").CanonicalZoneKey);
        Assert.Equal("neriakc", Assert.Single(cityEpics, e => e.TargetNpc == "Tani N`Mar").CanonicalZoneKey);
        Assert.Equal("felwitheb", Assert.Single(cityEpics, e => e.TargetNpc == "Farios Elianos").CanonicalZoneKey);
        Assert.Equal("felwithea", Assert.Single(cityEpics, e => e.TargetNpc == "Merchant Nora").CanonicalZoneKey);
        Assert.Equal("neriakb", Assert.Single(cityEpics, e => e.TargetNpc == "Rysva To`Biath").CanonicalZoneKey);
        Assert.Equal("cabeast", Assert.Single(cityEpics, e => e.TargetNpc == "Vessel Drozlin").CanonicalZoneKey);
        Assert.Equal("erudnint", Assert.Single(cityEpics, e => e.TargetNpc == "Mairee Silentone").CanonicalZoneKey);
        Assert.Equal("qeynos2", Assert.Single(cityEpics, e => e.TargetNpc == "Lashun Novashine").CanonicalZoneKey);
    }

    [Fact]
    public void RaceQuestParser_BuildsAll16RacesAndEnrichesFromHtml()
    {
        var seedOnly = RaceQuestParser.BuildFromSeedOnly();
        Assert.Equal(16, RaceQuestParser.GetKnownRaceSlugs().Count);
        Assert.Contains(seedOnly, r => r.RaceSlug == "dark-elf" && r.CanonicalZoneKey == "neriakc" && r.TargetNpc == "Lokar To'Biath");
        Assert.Contains(seedOnly, r => r.RaceSlug == "iksar" && r.CanonicalZoneKey == "nro" && r.TargetNpc == "Crusader Iktra");
        Assert.Contains(seedOnly, r => r.RaceSlug == "erudite" && r.TargetNpc == "Tiam Khonsir" && r.CanonicalZoneKey == "erudnext");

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
                <li class="loot-row" data-loot-name="Spiked Pauldrons">
                  <div class="rank">2</div>
                  <div class="loot-source">Queen Velazul Di`zok</div>
                </li>
              </ol>
            </section>
            <script id="zoneTooltipData" type="application/json">
            {"itemTips":{
              "Shard of Night":{"name":"Shard of Night","flags":"Lore · Attunable","lines":["Slot: PRIMARY","DMG: 21","Class: SHD","Drops From: Chardok: Queen Velazul Di`zok"]},
              "Spiked Pauldrons":{"name":"Spiked Pauldrons","flags":"","lines":["Slot: SHOULDER","AC: 15","Class: ALL except NEC WIZ MAG ENC"]}
            }}
            </script>
            """;
        var wikiDrops = new Dictionary<(string, string), DropInstanceType>
        {
            [(NameMatcher.FoldName("Queen Velazul Di`zok"), NameMatcher.FoldName("Shard of Night"))] = DropInstanceType.Raid,
        };

        var (items, summaries) = BisZoneParser.ParseZonePage(zoneHtml, "Chardok", "chardok", true, wikiDrops);
        Assert.Equal(2, items.Count);
        var item = Assert.Single(items, i => i.ItemName == "Shard of Night");
        Assert.Equal("PRIMARY", item.Slot);
        Assert.Equal(["SHD"], item.Classes);
        Assert.Equal(DropInstanceType.Raid, item.InstanceMode);
        Assert.Equal("Queen Velazul Di`zok", item.DropNpc);

        var pauldrons = Assert.Single(items, i => i.ItemName == "Spiked Pauldrons");
        Assert.Equal("SHOULDERS", pauldrons.Slot);
        Assert.Contains("WAR", pauldrons.Classes);
        Assert.DoesNotContain("WIZ", pauldrons.Classes);
        Assert.DoesNotContain("except", pauldrons.Classes);

        var sum = Assert.Single(summaries, s => s.Title == "Shard of Night");
        Assert.Equal(WikiEntityKind.Item, sum.Kind);
        Assert.Contains("Lore · Attunable", sum.SummaryLines);

        // Real Befallen HTML with <span class="mob-level">, <br> multi-mob drops, and (Dark Elf Female) deduplication
        const string befallenHtml = """
            <section class="panel">
              <div class="panel-head"><h2>Top Weapons in Befallen</h2></div>
              <ol class="loot-list">
                <li class="loot-row" data-loot-name="Enchanted Fine Steel Great Staff">
                  <div class="rank">1</div>
                  <div class="loot-source">Kahaptra Z`Taj <span class="mob-level">(level 22)</span></div>
                </li>
                <li class="loot-row" data-loot-name="Thaumaturgist Robe">
                  <div class="rank">2</div>
                  <div class="loot-source">the thaumaturgist <span class="mob-level">(level 18–19)</span><br>a necro acolyte <span class="mob-level">(level 15–17)</span></div>
                </li>
                <li class="loot-row" data-loot-name="Shadow Mail">
                  <div class="rank">3</div>
                  <div class="loot-source">a shadowknight (Dark Elf Female) <span class="mob-level">(level 10–14)</span><br>a shadowknight (Ogre) <span class="mob-level">(level 12–13)</span></div>
                </li>
              </ol>
            </section>
            """;
        var (befItems, _) = BisZoneParser.ParseZonePage(befallenHtml, "Befallen", "befallen", false);
        Assert.Equal("Kahaptra Z`Taj", Assert.Single(befItems, x => x.ItemName == "Enchanted Fine Steel Great Staff").DropNpc);
        var robeNpcs = befItems.Where(x => x.ItemName == "Thaumaturgist Robe").Select(x => x.DropNpc).ToList();
        Assert.Equal(["the thaumaturgist", "a necro acolyte"], robeNpcs);
        Assert.Equal("a shadowknight", Assert.Single(befItems, x => x.ItemName == "Shadow Mail").DropNpc);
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
                    "title": "Brother Qwinn",
                    "revisions": [
                      {
                        "timestamp": "2026-12-21T23:01:03Z",
                        "slots": {
                          "main": {
                            "content": "{{Namedmobpage\n| name = Brother Qwinn\n| race = [[Human]]\n| class = [[Monk]]\n| level = 55\n| zone = [[South Karana]]\n| location = {{Loc|South Karana|-4833, 3176|(-4833, 3176)}}\n| respawn_time = 20 min\n| HP = 12000\n| special = Summon\n| known_loot = \n<ul><li>{{:Fishbone Earring}}</li></ul>\n| description = Placeholders include:\n* [[Narra Tanith]]\n* [[an escaped Splitpaw gnoll]]\n| drops =\n* [[Cloak of Flames]]\n}}"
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
        Assert.Equal("HP 12000", npc.HpText);
        Assert.Equal("20 min", npc.RespawnText);
        Assert.Contains("Fishbone Earring", npc.NotableDrops);
        Assert.Contains("Cloak of Flames", npc.NotableDrops);
        Assert.Contains("Human · Monk", npc.SummaryLines);
        Assert.Contains("Respawn: 20 min", npc.SummaryLines);
        Assert.NotNull(npc.PlaceholderNpcs);
        Assert.Contains("Narra Tanith", npc.PlaceholderNpcs);
        Assert.Contains("an escaped Splitpaw gnoll", npc.PlaceholderNpcs);
        Assert.DoesNotContain(npc.SummaryLines, l => l.Contains("[[", StringComparison.Ordinal) || l.Contains("{{", StringComparison.Ordinal));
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

        // Tomar's Terrorfields (replaces Firiona Vie in EQL), comma-qualified Epic zones, and BiS aliases
        Assert.True(ZoneAliasRegistry.TryResolveByText("Tomar's Terrorfields (piece 3)", out var tomar));
        Assert.Equal("firiona", tomar.BaseZoneKey);
        Assert.Equal("tomars-terrorfields", tomar.ToolsSlug);

        Assert.True(ZoneAliasRegistry.TryResolveByText("Timorous Deep, Ogres side", out var timorous));
        Assert.Equal("timorous", timorous.BaseZoneKey);

        Assert.True(ZoneAliasRegistry.TryResolveByText("Temple of Cazic-Thule", out var cazic));
        Assert.Equal("cazicthule", cazic.BaseZoneKey);
        Assert.Equal("temple-of-cazic-thule", cazic.ToolsSlug);

        Assert.True(ZoneAliasRegistry.TryResolveByText("Highpass Keep", out var highkeep));
        Assert.Equal("highkeep", highkeep.BaseZoneKey);
        Assert.Equal("highpass-keep", highkeep.ToolsSlug);

        Assert.True(ZoneAliasRegistry.TryResolveByText("Splitpaw Lair", out var paw));
        Assert.Equal("paw", paw.BaseZoneKey);
        Assert.Equal("splitpaw-lair", paw.ToolsSlug);

        Assert.True(ZoneAliasRegistry.TryResolveByText("Mistmoore Castle", out var mist));
        Assert.Equal("mistmoore", mist.BaseZoneKey);
        Assert.Equal("mistmoore-castle", mist.ToolsSlug);

        Assert.True(ZoneAliasRegistry.TryResolveByText("Kerra Island", out var kerra));
        Assert.Equal("kerraridge", kerra.BaseZoneKey);
        Assert.Equal("kerra-island", kerra.ToolsSlug);

        Assert.True(ZoneAliasRegistry.TryResolveByText("New Sebilis Expedition", out var nse));
        Assert.Equal("newsebilisexpedition", nse.BaseZoneKey);
        Assert.Equal("new-sebilis-expedition", nse.ToolsSlug);
    }

    [Fact]
    public void EpicQuestParser_CapturesAdditionalNpcs_AndExcludesThemFromSyntheticPh()
    {
        const string html = """
            <script>
            const CLASSES={ENC:["Enchanter"],SHM:["Shaman"]};
            const WIKI_NAME={"a fire sprite":"a fire sprite"};
            const NO_PAGE=new Set(["secret npc"]);
            DATA.ENC=[["Tomar's Terrorfields (piece 3)",[[24,"[Nadia Starfeast] (old spot: -3872, 2525): show Jeb's Seal",{n:"Still here."}]]]];
            DATA.SHM=[["Timorous Deep, Ogres side",[[9,"Target [a fire sprite] (901, 332) or [Secret NPC]; [Eejag] appears",{n:"Placeholder is a normal sprite."}]]]];
            </script>
            """;

        var epics = EpicQuestParser.ParseHtml(html);

        var nadia = Assert.Single(epics, e => e.ClassCode == "ENC" && e.StepNumber == 24);
        Assert.Equal("firiona", nadia.CanonicalZoneKey);
        Assert.Equal("Tomar's Terrorfields", nadia.ZoneName);
        Assert.Equal("Nadia Starfeast", nadia.TargetNpc);
        Assert.Null(nadia.AdditionalNpcs);

        var shmStep = Assert.Single(epics, e => e.ClassCode == "SHM" && e.StepNumber == 9 && e.TargetKind != QuestTargetKind.Placeholder);
        Assert.Equal("timorous", shmStep.CanonicalZoneKey);
        Assert.Equal("a fire sprite", shmStep.TargetNpc);
        Assert.NotNull(shmStep.AdditionalNpcs);
        Assert.Equal(["Secret NPC", "Eejag"], shmStep.AdditionalNpcs);
        Assert.NotNull(shmStep.AdditionalNpcWikiTitles);
        Assert.Equal(["", "Eejag"], shmStep.AdditionalNpcWikiTitles);

        var shmPh = Assert.Single(epics, e => e.ClassCode == "SHM" && e.TargetKind == QuestTargetKind.Placeholder);
        Assert.Null(shmPh.AdditionalNpcs);
    }

    [Fact]
    public void GameDataCacheStore_SchemaV4Migration_RemapsWrongZoneKeysAndDeletesStaleFiles()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"eql_cache_v4_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            var store = new GameDataCacheStore(tmp);
            store.SaveEpics([
                new EpicStepTarget("ENC-24", "ENC", "Enchanter", "Tomar's Terrorfields", "tomars_terrorfields", false, 24, "Nadia Starfeast", QuestTargetKind.Talk, [], "Show seal", "", "-3872, 2525", [], "Nadia Starfeast", []),
                new EpicStepTarget("NEC-14", "NEC", "Necromancer", "Timorous Deep, Ogres side", "timorous_deep_ogres_side", false, 14, "Drendico Metalbones", QuestTargetKind.Talk, [], "Give symbol", "", "6476, 3838", [], "Drendico Metalbones", []),
            ]);
            store.SaveZoneBis("tomars_terrorfields",
                [new BisItemInfo("Terror Blade", "terror-blade", BisCategory.Weapon, 1, "PRIMARY", ["WAR"], "MAGIC", ["Slot: PRIMARY"], "", "Boss", "Tomar's Terrorfields", "tomars_terrorfields", DropInstanceType.Normal, "Terror Blade", "Boss")],
                []);
            Assert.True(File.Exists(Path.Combine(tmp, "zones", "tomars_terrorfields.json.gz")));

            File.WriteAllText(Path.Combine(tmp, "manifest.json"), """
                {"SchemaVersion":3,"CachedZoneBisUtc":{"tomars_terrorfields":"2026-01-01T00:00:00Z"}}
                """);

            var migrated = new GameDataCacheStore(tmp);
            migrated.LoadFromDisk();

            Assert.Equal(4, migrated.GetManifest().SchemaVersion);
            Assert.Null(migrated.GetManifest().EpicUpdatedUtc);
            Assert.Single(migrated.GetEpicsForZone("firiona"));
            Assert.Single(migrated.GetEpicsForZone("timorous"));
            Assert.Empty(migrated.GetEpicsForZone("tomars_terrorfields"));
            Assert.Single(migrated.GetBisForZone("firiona", BisEraMode.Kunark55));
            Assert.False(File.Exists(Path.Combine(tmp, "zones", "tomars_terrorfields.json.gz")));
            Assert.True(File.Exists(Path.Combine(tmp, "zones", "firiona.json.gz")));
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void GameDataCacheStore_SavesLoadsAndClearsAtomically()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"eql_cache_test_{Guid.NewGuid():N}");
        try
        {
            var store = new GameDataCacheStore(tmp);
            var events = new List<CacheUpdateEvent>();
            store.CacheUpdatedDetailed += ev => events.Add(ev);

            store.SaveEpics([
                new EpicStepTarget("BRD-29", "BRD", "Bard", "Old Sebilis", "sebilis", true, 29, "Trakanon", QuestTargetKind.Kill, ["Undead Dragongut Strings"], "Kill Trakanon", "", "-2133, -679", [], "Trakanon", ["Undead Dragongut Strings"]),
                new EpicStepTarget("ROG-1", "ROG", "Rogue", "South Kaladim", "kaladima", false, 1, "Founy Jestands", QuestTargetKind.Talk, ["Stained Parchment Top"], "Pickpocket Founy Jestands (520, 307, north side)", "", "520, 307", [], "Founy Jestands", ["Stained Parchment Top"])
            ]);
            // Simulate legacy manifest SchemaVersion=2 on disk to verify v3 multi-part city migration
            File.WriteAllText(Path.Combine(tmp, "manifest.json"), """{"SchemaVersion":2}""");

            store.SaveZoneBis("chardok",
                [new BisItemInfo("Shard of Night", "shard-of-night", BisCategory.Weapon, 1, "PRIMARY", ["SHD"], "Lore", ["DMG: 21"], "", "Queen Velazul Di`zok", "Chardok", "chardok", DropInstanceType.Raid, "Shard of Night", "Queen Velazul Di`zok", ExpansionEra.Kunark, 150)],
                [new WikiEntitySummary("Shard of Night", WikiEntityKind.Item, ["Slot: PRIMARY"], "", "", "Chardok", "", "", ["Queen Velazul Di`zok"], "https://eqlwiki.com/Shard_of_Night", DateTimeOffset.UtcNow)]);

            Assert.True(File.Exists(Path.Combine(tmp, "zones", "chardok.json.gz")));
            Assert.Contains(events, e => e.Kind == CacheDataKind.Bis && e.ZoneKey == "chardok");

            var reloaded = new GameDataCacheStore(tmp);
            File.WriteAllText(Path.Combine(tmp, "manifest.json"), """{"SchemaVersion":2}""");
            reloaded.LoadFromDisk();
            Assert.Single(reloaded.GetEpicsForZone("sebilis"));
            Assert.Single(reloaded.GetEpicsForZone("kaladimb"));
            Assert.Empty(reloaded.GetEpicsForZone("kaladima"));
            Assert.Single(reloaded.GetBisForZone("chardok", BisEraMode.Kunark55));
            Assert.Empty(reloaded.GetBisForZone("chardok", BisEraMode.Classic50));
            Assert.NotNull(reloaded.FindItem("Shard of Night"));

            var avail = reloaded.GetZoneAvailability("chardok", BisEraMode.Kunark55, bisOnlyGlobalTop: false);
            Assert.Equal(0, avail.EpicCount);
            Assert.Equal(0, avail.RaceCount);
            Assert.Equal(1, avail.BisCount);
            Assert.True(avail.HasZoneBisCache);

            reloaded.ClearAll();
            Assert.Empty(reloaded.GetEpicsForZone("sebilis"));
            Assert.Null(reloaded.FindItem("Shard of Night"));
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void RaceQuestParser_NullsWikiTitleForGenericSingleAndMultiWordMobs()
    {
        var seed = RaceQuestParser.BuildFromSeedOnly();
        foreach (string generic in (string[])["kobold", "goblin", "orc", "Innkeeper", "a ghost gill", "a fire drake", "a ghoul"])
        {
            var matches = seed.Where(r => r.TargetNpc == generic).ToList();
            Assert.NotEmpty(matches);
            Assert.All(matches, m => Assert.Null(m.NpcWikiTitle));
        }
    }

    [Fact]
    public void EpicQuestParser_HandlesMalformedJsDollarSharedCommentsAndFreeport()
    {
        const string html = """
            <!DOCTYPE html><html><script>
            const CLASSES={DRU:["Druid","",""],RNG:["Ranger","",""],WAR:["Warrior","",""]};
            // Don't break on apostrophe in comment
            function shared(e){const a="RNG"===e;return[["North Freeport",[[1,"Pay $100 $$ a?x [Telin] 'a?foo:bar'",{n:"Placeholder is Foo or Bar (cave)."}]]]];}
            const DATA={};
            DATA.DRU=[...shared("DRU"),["East Freeport",[[1,"Talk to [NPC Two]"]]]];
            DATA.WAR=[[a:1],["Freeport",[[2,"Broken step"]]]];
            </script></html>
            """;
        var epics = EpicQuestParser.ParseHtml(html);
        var dru1 = Assert.Single(epics, e => e.ClassCode == "DRU" && e.Id == "DRU-1");
        Assert.Contains("$100 $$", dru1.Summary);
        Assert.Contains("a?foo:bar", dru1.Summary);
        Assert.Equal("freportn", dru1.CanonicalZoneKey);

        var dup = Assert.Single(epics, e => e.ClassCode == "DRU" && e.Id == "DRU-1-2");
        Assert.Equal("freporte", dup.CanonicalZoneKey);

        var ph = Assert.Single(epics, e => e.Id == "DRU-1-PH");
        Assert.Equal("Foo", ph.TargetNpc);
    }

    [Fact]
    public void EqlWikiClient_RespectsTemplateDepthUrlValidationAndRaidPrecedence()
    {
        Assert.False(EqlWikiClient.IsAllowedWikiUrl("https://eqlwiki.com:8443/Foo"));
        Assert.False(EqlWikiClient.IsAllowedWikiUrl("https://user:pass@eqlwiki.com/Foo"));

        var drops = new Dictionary<(string, string), DropInstanceType>();
        EqlWikiClient.ParseEqlDropsJson("""{"eqldrops":{"rows":[{"npc":"Boss","item":"Sword","instance":"normal"}]}}""", DropInstanceType.Normal, drops);
        EqlWikiClient.ParseEqlDropsJson("""{"eqldrops":{"rows":[{"npc":"Boss","item":"Sword","instance":"raid"}]}}""", DropInstanceType.Raid, drops);
        Assert.Equal(DropInstanceType.Raid, drops[(NameMatcher.FoldName("Boss"), NameMatcher.FoldName("Sword"))]);

        const string wikitext = """
            {{Namedmobpage
            | name = Test Boss
            | level = 55
            | description = Line1 {{Inner
            | name = WrongNestedName
            }}
            Line2 after nested template
            }}
            {{OtherTemplate
            | name = WrongLaterTemplate
            | level = 1
            }}
            """;
        var parsed = EqlWikiClient.ParseWikitextEntity("Test Boss", wikitext, DateTimeOffset.UtcNow);
        Assert.NotNull(parsed);
        Assert.Equal("Test Boss", parsed.Title);
        Assert.Equal("Lv55", parsed.LevelText);
    }

    [Fact]
    public void BisZoneParser_DoesNotLeakCrossZoneDropsFromTooltipLines()
    {
        const string html = """
            <section class="panel"><h2>Top Gear</h2>
              <ol><li class="loot-row" data-loot-name="Multi Zone Helm"><div class="rank">1</div><div class="loot-source"></div></li></ol>
            </section>
            <script id="zoneTooltipData" type="application/json">
            {"itemTips":{"Multi Zone Helm":{"flags":"","lines":["Slot: HEAD","Drops From: Befallen: MobA; Chardok: MobB"]}}}
            </script>
            """;
        var (items, _) = BisZoneParser.ParseZonePage(html, "Chardok", "chardok", false);
        var only = Assert.Single(items);
        Assert.Equal("MobB", only.DropNpc);
    }

    [Fact]
    public void ZoneAliasRegistry_FallbackBaseKeyIsConsistent()
    {
        var resolved = ZoneAliasRegistry.Resolve("", "", "Mystery Dungeon", "", 0);
        ZoneAliasRegistry.TryResolveByText("Mystery Dungeon", out var byText);
        Assert.Equal(resolved.BaseZoneKey, byText.BaseZoneKey);
    }

    [Fact]
    public void EpicQuestParser_SupportsItemPipeWikiOverrideAndMixedNoPage()
    {
        const string html = """
            <!DOCTYPE html><html><script>
            const CLASSES={DRU:["Druid","",""]};
            const DATA={};
            DATA.DRU=[["Burning Woods",[[5,"Loot {No Page Dust} and give {Seal|Seal of Thorns} to [Telin Darkforest]"]]]];
            const NO_PAGE=new Set(["no page dust"]);
            </script></html>
            """;

        var epics = EpicQuestParser.ParseHtml(html);
        var step = Assert.Single(epics);
        Assert.Equal(["No Page Dust", "Seal"], step.Items);
        Assert.Equal(["Seal of Thorns"], step.ItemWikiTitles);
    }
}
