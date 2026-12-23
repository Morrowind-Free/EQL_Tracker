using System.Net;
using System.Text.RegularExpressions;

namespace EQLTracker.Core.Data;

/// <summary>
/// Combines verified structured NPC/Zone seed mappings for all 16 EQL race unlock quests
/// with live route details scraped from https://eqlegendstools.com/races/&lt;slug&gt;/.
/// </summary>
public static partial class RaceQuestParser
{
    [GeneratedRegex(@"<a\s+href=""(/races/([^""/]+)/)"">([\s\S]*?)</a>", RegexOptions.IgnoreCase)]
    private static partial Regex RaceCardLinkRegex();

    [GeneratedRegex(@"<li[^>]*class=""route-step""[^>]*>([\s\S]*?)</li>", RegexOptions.IgnoreCase)]
    private static partial Regex RouteStepRegex();

    [GeneratedRegex(@"<div\s+class=""scholar""[^>]*>([\s\S]*?)</div>", RegexOptions.IgnoreCase)]
    private static partial Regex AppraisalRegex();

    [GeneratedRegex(@"/loc\s*([+-]?\d+(?:\.\d+)?)\s*,\s*([+-]?\d+(?:\.\d+)?)", RegexOptions.IgnoreCase)]
    private static partial Regex LocRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpaceRegex();

    private sealed record RaceSeedEntry(
        string IdSuffix,
        string RaceSlug,
        string RaceName,
        string ZoneName,
        string TargetNpc,
        QuestTargetKind Kind,
        string DefaultSummary,
        string CoordsText = "",
        params string[] Items);

    private static readonly IReadOnlyList<RaceSeedEntry> Seeds =
    [
        // Barbarian
        new("1", "barbarian", "Barbarian", "Halas", "Teria O'Danos", QuestTargetKind.Talk, "Bind & trade 4x Lion Meat Shipments -> Lion Delights", "", "Lion Meat Shipment", "Lion Delight"),
        new("2", "barbarian", "Barbarian", "Western Plains of Karana", "Einhorst McMannus", QuestTargetKind.Talk, "Say 'delivery' for Lion Meat Shipments", "", "Lion Meat Shipment"),
        new("3", "barbarian", "Barbarian", "Everfrost Peaks", "Iceberg", QuestTargetKind.Talk, "Trade full Lion Delights batch at +1000 Rogues faction (depops after trade)", "", "Lion Delight"),

        // Dark Elf
        new("1", "dark-elf", "Dark Elf", "Neriak Third Gate", "Lokar To'Biath", QuestTargetKind.Talk, "Buy 400 Red Wine & trade while indifferent (Sneak behind)", "+900, -1260", "Red Wine"),

        // Half Dark Elf (5-part Lake Nerius chain)
        new("1", "half-dark-elf", "Half Dark Elf", "Lake Nerius", "Nikko Canti", QuestTargetKind.Talk, "Quest 1: Fish 3 Fresh Fish, kill 2 piranhas, loot Defiled Fish Scales from ghost gill", "", "Defiled Fish Scales"),
        new("2", "half-dark-elf", "Half Dark Elf", "Lake Nerius", "a ghost gill", QuestTargetKind.Kill, "Loot Defiled Fish Scales for Nikko Canti", "", "Defiled Fish Scales"),
        new("3", "half-dark-elf", "Half Dark Elf", "Lake Nerius", "Dorian G'Wyn", QuestTargetKind.Talk, "Quest 2 (Alchemical Solution): Give Defiled Fish Scales, gather Putrid Bile & Imp Blood", "", "Putrid Bile", "Imp Blood"),
        new("4", "half-dark-elf", "Half Dark Elf", "Lavastorm Mountains", "a fire drake", QuestTargetKind.Kill, "Loot Putrid Bile (also Imp Blood from imps in Lavastorm/Solusek)", "", "Putrid Bile", "Imp Blood"),

        // Dwarf
        new("1", "dwarf", "Dwarf", "Ocean of Tears", "Cleonae Kalen", QuestTargetKind.Talk, "Buy ~800 Kiola Nuts to brew Tumpy Tonics (1 Water + 1 Kiola Nut)", "", "Kiola Nut"),
        new("2", "dwarf", "Dwarf", "North Kaladim", "Trantor Everhot", QuestTargetKind.Talk, "Trade ~800 Tumpy Tonics for Dwarven Wire & Kaladim faction", "500, -200", "Tumpy Tonic"),

        // Erudite
        new("1", "erudite", "Erudite", "The Warrens", "kobold", QuestTargetKind.Kill, "Kill kobolds until Heretics capped; save Kobold Molars", "", "Kobold Molar"),
        new("2", "erudite", "Erudite", "Erudin", "Tiam Khonsir", QuestTargetKind.Talk, "Turn in Kobold Molars for Deepwater Knights faction", "", "Kobold Molar"),
        new("3", "erudite", "Erudite", "East Freeport", "Palatos Kynarn", QuestTargetKind.Talk, "Buy ~1000 Capt. Orlin's Spiced Ale from Nesin Tapper beside him & turn in", "", "Capt. Orlin's Spiced Ale"),

        // Froglok
        new("1", "froglok", "Froglok", "Lower Guk", "a ghoul", QuestTargetKind.Kill, "Farm 800 Phosphorous Powder from high-level ghouls in Old Guk", "", "Phosphorous Powder"),
        new("2", "froglok", "Froglok", "Rathe Mountains", "Zok Zribb", QuestTargetKind.Talk, "Trade Phosphorous Powder 2 at a time for Guktan factions", "", "Phosphorous Powder"),

        // Gnome
        new("1", "gnome", "Gnome", "Steamfont Mountains", "Meldrath the Malignant", QuestTargetKind.Kill, "Clear Minotaur Caves & Meldrath for Gem Choppers; save Minotaur Horns", "", "Minotaur Horn"),
        new("2", "gnome", "Gnome", "Ak'Anon", "Manik Compolten", QuestTargetKind.Talk, "Reach amiable with Gem Choppers before starting", ""),
        new("3", "gnome", "Gnome", "Ak'Anon", "Larkon Theardor", QuestTargetKind.Talk, "Hand in Minotaur Horns 2 at a time for Eldritch Collective", "", "Minotaur Horn"),

        // Halfling
        new("1", "halfling", "Halfling", "Misty Thicket", "Joogl Honeybugger", QuestTargetKind.Talk, "Buy 400 Bandages & trade for merchants/guardians faction", "", "Bandages"),
        new("2", "halfling", "Halfling", "Clan Runnyeye", "goblin", QuestTargetKind.Kill, "Kill ~400 goblins in Runnyeye for Priests of Mischief faction", ""),

        // High Elf
        new("1", "high-elf", "High Elf", "West Freeport", "Pandos Flintside", QuestTargetKind.Talk, "Give 400 Muffins", "", "Muffin"),
        new("2", "high-elf", "High Elf", "West Freeport", "Lady Shae", QuestTargetKind.Talk, "Give 400 White Wine at Hogcaller's Inn", "", "White Wine"),
        new("3", "high-elf", "High Elf", "Southern Felwithe", "Niola Impholder", QuestTargetKind.Talk, "Give 1,600 Bat Wings 4 at a time", "", "Bat Wing"),

        // Human / Half Elf (Freeport)
        new("1", "human-half-elf-freeport", "Human / Half Elf (Freeport)", "Ocean of Tears", "Cleonae Kalen", QuestTargetKind.Talk, "Buy 110 Kiola Nuts for Tumpy Tonics", "", "Kiola Nut"),
        new("2", "human-half-elf-freeport", "Human / Half Elf (Freeport)", "South Kaladim", "Tumpy Irontoe", QuestTargetKind.Talk, "Trade 1 Kiola Nut + 2 Water Flasks for Tumpy Tonic (110x)", "", "Tumpy Tonic"),
        new("3", "human-half-elf-freeport", "Human / Half Elf (Freeport)", "West Freeport", "Pandos Flintside", QuestTargetKind.Talk, "Deliver Muffins / tonics along Freeport route", "", "Muffin"),

        // Human / Half Elf (Qeynos)
        new("1", "human-half-elf-qeynos", "Human / Half Elf (Qeynos)", "South Qeynos", "Captain Rohand", QuestTargetKind.Talk, "Give 400 Brandy for merchant & guard faction", "", "Brandy"),
        new("2", "human-half-elf-qeynos", "Human / Half Elf (Qeynos)", "South Qeynos", "Trumpy Irontoe", QuestTargetKind.Talk, "Give 1,600 Honey Mead 4 at a time for Corrupt Qeynos Guards", "", "Honey Mead"),

        // Iksar
        new("1", "iksar", "Iksar", "North Desert of Ro", "Crusader Iktra", QuestTargetKind.Talk, "Give Metal Bits (4 at a time until amiable), then Small Pieces of High Quality Ore", "", "Metal Bits", "Small Piece of High Quality Ore"),

        // Ogre
        new("1", "ogre", "Ogre", "South Kaladim", "Gretta Mottle", QuestTargetKind.Talk, "Get Muffin Crate; combine 10 baked Muffins per crate (4,000 Muffins total)", "", "Muffin Crate"),
        new("2", "ogre", "Ogre", "The Feerrott", "Innkeeper", QuestTargetKind.Talk, "Turn in Muffin Crates to an innkeeper in Feerrott or Oggok", "", "Muffin Crate"),
        new("3", "ogre", "Ogre", "Oggok", "Innkeeper", QuestTargetKind.Talk, "Turn in Muffin Crates to an innkeeper in Feerrott or Oggok", "", "Muffin Crate"),

        // Troll
        new("1", "troll", "Troll", "East Commonlands", "orc", QuestTargetKind.Kill, "Farm 400 Deathfist Slashed Belts from Deathfist orcs", "", "Deathfist Slashed Belt"),
        new("2", "troll", "Troll", "Grobb", "Bregna", QuestTargetKind.Talk, "Trade 400 Deathfist Slashed Belts", "", "Deathfist Slashed Belt"),
        new("3", "troll", "Troll", "Neriak Foreign Quarter", "The Gobbler", QuestTargetKind.Talk, "Ask for Grub Lockers until full", "", "Grub Locker"),
        new("4", "troll", "Troll", "Ocean of Tears", "Nerbilik", QuestTargetKind.Talk, "Trade Grub Lockers for Da Bashers & Grobb Merchants", "730, 8800", "Grub Locker"),

        // Kerran
        new("1", "kerran", "Kerran", "Kerra Isle", "Feskr", QuestTargetKind.Talk, "Hail Kerra Isle class GM & complete island tasks (Feskr's Supplies, Kejaar, etc.)", ""),
        new("2", "kerran", "Kerran", "The Warrens", "Razortooth", QuestTargetKind.Kill, "Part of Kerran unlock tasks if hunting Warrens targets", ""),

        // Wood Elf / Half Elf
        new("1", "wood-elf-half-elf", "Wood Elf / Half Elf", "West Freeport", "Pandos Flintside", QuestTargetKind.Talk, "Give 400 Muffins for Tunare / Emerald Warriors / Kelethin", "", "Muffin"),
        new("2", "wood-elf-half-elf", "Wood Elf / Half Elf", "West Freeport", "Lady Shae", QuestTargetKind.Talk, "Give 400 White Wine in the same building", "", "White Wine"),
    ];

    public static IReadOnlyList<(string Slug, string Name)> ParseRaceIndex(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return GetKnownRaceSlugs();

        var list = new List<(string, string)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in RaceCardLinkRegex().Matches(html))
        {
            string slug = m.Groups[2].Value.Trim();
            string name = CleanText(m.Groups[3].Value);
            if (!string.IsNullOrEmpty(slug) && seen.Add(slug))
                list.Add((slug, string.IsNullOrEmpty(name) ? slug : name));
        }

        return list.Count > 0 ? list : GetKnownRaceSlugs();
    }

    public static IReadOnlyList<(string Slug, string Name)> GetKnownRaceSlugs() =>
        Seeds.Select(s => (s.RaceSlug, s.RaceName))
             .DistinctBy(x => x.RaceSlug, StringComparer.OrdinalIgnoreCase)
             .ToList();

    public static IReadOnlyList<RaceQuestTarget> BuildFromSeedOnly() =>
        BuildFromLivePages(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

    public static IReadOnlyList<RaceQuestTarget> BuildFromLivePages(IReadOnlyDictionary<string, string> htmlBySlug)
    {
        var results = new List<RaceQuestTarget>(Seeds.Count);
        var snippetCache = new Dictionary<string, (string StepsText, string AppraisalText, string SingleZoneLoc, IReadOnlyList<(string Context, string Loc)> StepLocs)>(StringComparer.OrdinalIgnoreCase);
        var zoneCountsBySlug = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var seed in Seeds)
            zoneCountsBySlug[seed.RaceSlug] = zoneCountsBySlug.GetValueOrDefault(seed.RaceSlug) + 1;

        foreach (var seed in Seeds)
        {
            ZoneAliasRegistry.TryResolveByText(seed.ZoneName, out var zid);
            string summary = seed.DefaultSummary;
            string routeNotes = string.Empty;
            string coords = seed.CoordsText;

            if (htmlBySlug.TryGetValue(seed.RaceSlug, out string? html) && !string.IsNullOrWhiteSpace(html))
            {
                if (!snippetCache.TryGetValue(seed.RaceSlug, out var snippets))
                {
                    snippets = ExtractPageSnippets(html);
                    snippetCache[seed.RaceSlug] = snippets;
                }

                if (!string.IsNullOrEmpty(snippets.AppraisalText))
                    routeNotes = snippets.AppraisalText;
                if (!string.IsNullOrEmpty(snippets.StepsText) && string.IsNullOrEmpty(routeNotes))
                    routeNotes = snippets.StepsText.Length > 220 ? snippets.StepsText[..220] + "…" : snippets.StepsText;

                if (string.IsNullOrEmpty(coords))
                {
                    // Match /loc from the route step mentioning this NPC/zone; only fall back to page-level /loc on single-step races
                    foreach (var (ctx, stepLoc) in snippets.StepLocs)
                    {
                        if (ctx.Contains(seed.TargetNpc, StringComparison.OrdinalIgnoreCase) ||
                            ctx.Contains(seed.ZoneName, StringComparison.OrdinalIgnoreCase))
                        {
                            coords = stepLoc;
                            break;
                        }
                    }
                    if (string.IsNullOrEmpty(coords) && zoneCountsBySlug.GetValueOrDefault(seed.RaceSlug) == 1)
                        coords = snippets.SingleZoneLoc;
                }
            }

            results.Add(new RaceQuestTarget(
                Id: $"RACE-{seed.RaceSlug}-{seed.IdSuffix}",
                RaceSlug: seed.RaceSlug,
                RaceName: seed.RaceName,
                ZoneName: string.IsNullOrEmpty(zid.CanonicalName) ? seed.ZoneName : zid.CanonicalName,
                CanonicalZoneKey: zid.BaseZoneKey,
                IsRaid: zid.Mode == ZoneInstanceMode.Raid,
                TargetNpc: seed.TargetNpc,
                TargetKind: seed.Kind,
                Summary: summary,
                RouteNotes: routeNotes,
                CoordsText: coords,
                NpcWikiTitle: seed.TargetNpc is "a ghost gill" or "a fire drake" or "a ghoul" or "kobold" or "goblin" or "orc" or "Innkeeper"
                    ? null
                    : seed.TargetNpc,
                ItemWikiTitles: seed.Items));
        }

        return results;
    }

    private static (string StepsText, string AppraisalText, string SingleZoneLoc, IReadOnlyList<(string Context, string Loc)> StepLocs) ExtractPageSnippets(string html)
    {
        var stepTexts = new List<string>();
        var stepLocs = new List<(string Context, string Loc)>();
        foreach (Match m in RouteStepRegex().Matches(html))
        {
            string t = CleanText(m.Groups[1].Value);
            if (!string.IsNullOrEmpty(t))
            {
                stepTexts.Add(t);
                var stepLm = LocRegex().Match(t);
                if (stepLm.Success)
                    stepLocs.Add((t, $"{stepLm.Groups[1].Value}, {stepLm.Groups[2].Value}"));
            }
        }

        string appraisal = string.Empty;
        var am = AppraisalRegex().Match(html);
        if (am.Success)
            appraisal = CleanText(am.Groups[1].Value);

        string loc = string.Empty;
        var lm = LocRegex().Match(html);
        if (lm.Success)
            loc = $"{lm.Groups[1].Value}, {lm.Groups[2].Value}";

        return (string.Join(" ", stepTexts), appraisal, loc, stepLocs);
    }

    private static string CleanText(string raw)
    {
        string noTags = HtmlTagRegex().Replace(raw, " ");
        return MultiSpaceRegex().Replace(WebUtility.HtmlDecode(noTags), " ").Trim();
    }
}
