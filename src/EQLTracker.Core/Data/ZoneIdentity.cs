using System.Text.RegularExpressions;

namespace EQLTracker.Core.Data;

public enum ZoneInstanceMode
{
    Normal = 0,
    Raid = 1,
}

public sealed record ZoneIdentity(
    string RawZoneFile,
    string BaseZoneKey,
    string CanonicalName,
    string ToolsSlug,
    string WikiTitle,
    ZoneInstanceMode Mode,
    string PresetZoneKey);

internal sealed record ZoneAliasEntry(
    string BaseZoneKey,
    string CanonicalName,
    string ToolsSlug,
    string WikiTitle,
    bool InherentlyRaid = false,
    params string[] Aliases);

/// <summary>
/// Normalizes EverQuest Legends zone identifiers across memory (ZoneFile/MapZoneFile/ZoneName/HeldName),
/// eqlegendstools.com slugs, and eqlwiki.com page titles, while distinguishing Normal vs Raid instances.
/// </summary>
public static partial class ZoneAliasRegistry
{
    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex SlugNoiseRegex();

    private static readonly IReadOnlyList<ZoneAliasEntry> Entries =
    [
        // Classic Antonica
        new("qeynos", "South Qeynos", "south-qeynos", "South Qeynos", false, "south qeynos", "qeynos"),
        new("qeynos2", "North Qeynos", "north-qeynos", "North Qeynos", false, "north qeynos"),
        new("qrg", "Surefall Glade", "surefall-glade", "Surefall Glade", false, "surefall glade"),
        new("qcat", "Qeynos Aqueducts", "qeynos-aqueducts", "Qeynos Aqueducts", false, "qeynos catacombs", "aqueducts"),
        new("blackburrow", "Blackburrow", "blackburrow", "Blackburrow", false, "blackburrow"),
        new("everfrost", "Everfrost Peaks", "everfrost-peaks", "Everfrost Peaks", false, "everfrost", "everfrost peaks"),
        new("halas", "Halas", "halas", "Halas", false, "halas"),
        new("permafrost", "Permafrost Keep", "permafrost-keep", "Permafrost Keep", false, "permafrost", "permafrost keep", "permafrosteql"),
        new("qeytoqrg", "Qeynos Hills", "qeynos-hills", "Qeynos Hills", false, "qeynos hills"),
        new("westkarana", "Western Plains of Karana", "west-karana", "Western Plains of Karana", false, "west karana", "western plains of karana"),
        new("northkarana", "Northern Plains of Karana", "north-karana", "Northern Plains of Karana", false, "north karana", "northern plains of karana"),
        new("eastkarana", "Eastern Plains of Karana", "east-karana", "Eastern Plains of Karana", false, "east karana", "eastern plains of karana"),
        new("southkarana", "Southern Plains of Karana", "south-karana", "Southern Plains of Karana", false, "south karana", "southern plains of karana"),
        new("paw", "Infected Paw", "splitpaw-lair", "Infected Paw", false, "lair of the splitpaw", "splitpaw", "infected paw", "splitpaw lair", "splitpaw-lair"),
        new("highpass", "Highpass Hold", "highpass-hold", "Highpass Hold", false, "highpass", "highpass hold"),
        new("highkeep", "Highkeep", "highpass-keep", "Highkeep", false, "high keep", "highkeep", "highpass keep", "highpass-keep"),
        new("kithicor", "Kithicor Forest", "kithicor-forest", "Kithicor Forest", false, "kithicor", "kithicor forest"),
        new("commons", "West Commonlands", "west-commonlands", "West Commonlands", false, "west commonlands", "commonlands"),
        new("ecommons", "East Commonlands", "east-commonlands", "East Commonlands", false, "east commonlands"),
        new("befallen", "Befallen", "befallen", "Befallen", false, "befallen"),
        new("nektulos", "Nektulos Forest", "nektulos-forest", "Nektulos Forest", false, "nektulos", "nektulos forest"),
        new("neriaka", "Neriak Foreign Quarter", "neriak-foreign-quarter", "Neriak", false, "neriak - foreign quarter", "neriak foreign quarter"),
        new("neriakb", "Neriak Commons", "neriak-commons", "Neriak", false, "neriak - commons", "neriak commons"),
        new("neriakc", "Neriak Third Gate", "neriak-third-gate", "Neriak", false, "neriak - 3rd gate", "neriak third gate", "neriak 3rd gate"),
        new("lavastorm", "Lavastorm Mountains", "lavastorm-mountains", "Lavastorm Mountains", false, "lavastorm", "lavastorm mountains"),
        new("soltemple", "Temple of Solusek Ro", "temple-of-solusek-ro", "Temple of Solusek Ro", false, "temple of solusek ro", "solusek temple"),
        new("soldunga", "Solusek's Eye", "soluseks-eye", "Solusek's Eye", false, "solusek's eye", "sol a", "sola"),
        new("soldungb", "Nagafen's Lair", "nagafens-lair", "Nagafen's Lair", false, "nagafen's lair", "sol b", "solb"),
        new("najena", "Najena", "najena", "Najena", false, "najena"),
        new("freportn", "North Freeport", "north-freeport", "Freeport", false, "north freeport"),
        new("freportw", "West Freeport", "west-freeport", "Freeport", false, "west freeport"),
        new("freporte", "East Freeport", "east-freeport", "Freeport", false, "east freeport"),
        new("nro", "North Desert of Ro", "north-ro", "North Desert of Ro", false, "north ro", "northern desert of ro", "north desert of ro"),
        new("sro", "South Desert of Ro", "south-ro", "South Desert of Ro", false, "south ro", "southern desert of ro", "south desert of ro"),
        new("oasis", "Oasis of Marr", "oasis-of-marr", "Oasis of Marr", false, "oasis", "oasis of marr"),
        new("innothule", "Innothule Swamp", "innothule-swamp", "Innothule Swamp", false, "innothule", "innothule swamp"),
        new("grobb", "Grobb", "grobb", "Grobb", false, "grobb"),
        new("feerrott", "The Feerrott", "feerrott", "The Feerrott", false, "feerrott", "the feerrott", "the-feerrott"),
        new("oggok", "Oggok", "oggok", "Oggok", false, "oggok"),
        new("cazicthule", "Cazic Thule", "temple-of-cazic-thule", "Cazic Thule (Zone)", false, "cazic thule", "cazic-thule", "temple of cazic-thule", "temple-of-cazic-thule", "lost temple of cazic-thule"),
        new("guktop", "Upper Guk", "upper-guk", "Upper Guk", false, "upper guk", "guk"),
        new("gukbottom", "Lower Guk", "lower-guk", "Lower Guk", false, "lower guk", "ruins of old guk"),
        new("lakerathe", "Lake Rathetear", "lake-rathetear", "Lake Rathetear", false, "lake rathe", "lake rathetear"),
        new("rathemtn", "Rathe Mountains", "rathe-mountains", "Rathe Mountains", false, "rathe mountains"),
        new("arena", "The Arena", "the-arena", "The Arena", false, "the arena", "arena"),
        new("runnyeye", "Clan Runnyeye", "runnyeye", "Clan Runnyeye", false, "runnyeye", "clan runnyeye", "clan-runnyeye", "runnyeye citadel"),
        new("beholder", "Gorge of King Xorbb", "gorge-of-king-xorbb", "Gorge of King Xorbb", false, "gorge of king xorbb", "beholder's maze"),
        new("misty", "Misty Thicket", "misty-thicket", "Misty Thicket", false, "misty thicket"),
        new("rivervale", "Rivervale", "rivervale", "Rivervale", false, "rivervale"),
        new("nektropos", "Nektropos Castle", "nektropos-castle", "Nektropos Castle", false, "nektropos", "nektropos castle"),

        // Faydwer & Ocean of Tears
        new("gfaydark", "Greater Faydark", "greater-faydark", "Greater Faydark", false, "greater faydark"),
        new("lfaydark", "Lesser Faydark", "lesser-faydark", "Lesser Faydark", false, "lesser faydark"),
        new("felwithea", "Northern Felwithe", "northern-felwithe", "Felwithe", false, "north felwithe", "northern felwithe"),
        new("felwitheb", "Southern Felwithe", "southern-felwithe", "Felwithe", false, "south felwithe", "southern felwithe"),
        new("crushbone", "Crushbone", "crushbone", "Crushbone", false, "crushbone", "clan crushbone"),
        new("mistmoore", "Castle Mistmoore", "mistmoore-castle", "Castle Mistmoore", false, "mistmoore", "castle mistmoore", "mistmoore castle", "mistmoore-castle"),
        new("butcher", "Butcherblock Mountains", "butcherblock-mountains", "Butcherblock Mountains", false, "butcherblock", "butcherblock mountains"),
        new("kaladima", "South Kaladim", "south-kaladim", "Kaladim", false, "south kaladim"),
        new("kaladimb", "North Kaladim", "north-kaladim", "Kaladim", false, "north kaladim"),
        new("steamfont", "Steamfont Mountains", "steamfont-mountains", "Steamfont Mountains", false, "steamfont", "steamfont mountains"),
        new("akanon", "Ak'Anon", "akanon", "Ak'Anon", false, "akanon", "ak'anon"),
        new("cauldron", "Dagnor's Cauldron", "dagnors-cauldron", "Dagnor's Cauldron", false, "dagnor's cauldron", "cauldron"),
        new("unrest", "The Estate of Unrest", "estate-of-unrest", "Estate of Unrest", false, "unrest", "estate of unrest", "the estate of unrest"),
        new("kedge", "Kedge Keep", "kedge-keep", "Kedge Keep", false, "kedge", "kedge keep"),
        new("oot", "Ocean of Tears", "ocean-of-tears", "Ocean of Tears", false, "ocean of tears"),

        // Odus
        new("erudnext", "Erudin", "erudin", "Erudin", false, "erudin"),
        new("erudnint", "Erudin Palace", "erudin-palace", "Erudin", false, "erudin palace"),
        new("erudsxing", "Erud's Crossing", "eruds-crossing", "Erud's Crossing", false, "erud's crossing"),
        new("tox", "Toxxulia Forest", "toxxulia-forest", "Toxxulia Forest", false, "toxxulia", "toxxulia forest"),
        new("kerraridge", "Kerra Isle", "kerra-island", "Kerra Isle", false, "kerra", "kerra isle", "kerra ridge", "kerra island", "kerra-island"),
        new("paineel", "Paineel", "paineel", "Paineel", false, "paineel"),
        new("hole", "The Ruins of Old Paineel", "the-hole", "The Hole", false, "the hole", "old paineel", "ruins of old paineel"),
        new("warrens", "The Warrens", "the-warrens", "The Warrens", false, "warrens", "the warrens"),
        new("stonebrunt", "Stonebrunt Mountains", "stonebrunt-mountains", "Stonebrunt Mountains", false, "stonebrunt", "stonebrunt mountains"),

        // Planes (Classic)
        new("airplane", "Plane of Sky", "plane-of-sky", "Plane of Sky", true, "plane of sky", "posky"),
        new("fearplane", "Plane of Fear", "plane-of-fear", "Plane of Fear", true, "plane of fear", "pofear"),
        new("hateplane", "Plane of Hate", "plane-of-hate", "Plane of Hate", true, "plane of hate", "pohate"),

        // Kunark
        new("fieldofbone", "The Field of Bone", "the-field-of-bone", "Field of Bone", false, "field of bone", "the field of bone"),
        new("kurn", "Kurn's Tower", "kurns-tower", "Kurn's Tower", false, "kurn's tower"),
        new("kaesora", "Kaesora", "kaesora", "Kaesora", false, "kaesora"),
        new("swampofnohope", "Swamp of No Hope", "swamp-of-no-hope", "Swamp of No Hope", false, "swamp of no hope"),
        new("cabwest", "Cabilis West", "cabilis", "Cabilis", false, "west cabilis", "cabilis west", "cabilis"),
        new("cabeast", "Cabilis East", "cabilis", "Cabilis", false, "east cabilis", "cabilis east"),
        new("lakeofillomen", "Lake of Ill Omen", "lake-of-ill-omen", "Lake of Ill Omen", false, "lake of ill omen"),
        new("warslikswood", "Warsliks Woods", "warsliks-woods", "Warsliks Woods", false, "warsliks woods", "warsliks wood"),
        new("dalnir", "Crypt of Dalnir", "crypt-of-dalnir", "Dalnir", false, "dalnir", "crypt of dalnir"),
        new("dreadlands", "The Dreadlands", "dreadlands", "Dreadlands", false, "dreadlands", "the dreadlands", "the-dreadlands"),
        new("karnor", "Karnor's Castle", "karnors-castle", "Karnor's Castle", false, "karnor's castle", "karnor"),
        new("frontiermtns", "Frontier Mountains", "frontier-mountains", "Frontier Mountains", false, "frontier mountains"),
        new("droga", "Temple of Droga", "temple-of-droga", "Temple of Droga", false, "droga", "temple of droga"),
        new("nurga", "Mines of Nurga", "mines-of-nurga", "Mines of Nurga", false, "nurga", "mines of nurga"),
        new("burningwood", "The Burning Wood", "burning-woods", "Burning Wood", false, "burning woods", "burning wood", "the burning wood", "burning-wood"),
        new("chardok", "Chardok", "chardok", "Chardok", false, "chardok"),
        new("skyfire", "Skyfire Mountains", "skyfire-mountains", "Skyfire Mountains", false, "skyfire", "skyfire mountains"),
        new("veeshan", "Veeshan's Peak", "veeshans-peak", "Veeshan's Peak", true, "veeshan's peak", "veeshan"),
        new("emeraldjungle", "The Emerald Jungle", "the-emerald-jungle", "Emerald Jungle", false, "emerald jungle", "the emerald jungle"),
        new("citymist", "The City of Mist", "city-of-mist", "City of Mist", false, "city of mist", "the city of mist"),
        new("trakanon", "Trakanon's Teeth", "trakanons-teeth", "Trakanon's Teeth", false, "trakanon's teeth"),
        new("sebilis", "Old Sebilis", "sebilis", "Old Sebilis", false, "sebilis", "old sebilis", "ruins of sebilis"),
        new("overthere", "The Overthere", "the-overthere", "The Overthere", false, "overthere", "the overthere"),
        new("charasis", "Howling Stones", "charasis", "Charasis", false, "charasis", "howling stones"),
        new("firiona", "Tomar's Terrorfields", "tomars-terrorfields", "Tomar's Terrorfields", false, "tomar's terrorfields", "tomars terrorfields", "terrorfields", "firiona vie", "firiona-vie"),
        new("timorous", "Timorous Deep", "timorous-deep", "Timorous Deep", false, "timorous deep"),

        // EQL Custom / Velious
        new("newsebilisexpedition", "New Sebilis Expedition", "new-sebilis-expedition", "New Sebilis Expedition", false, "new sebilis expedition", "new-sebilis-expedition", "new_sebilis_expedition"),
        new("lakenerius", "Lake Nerius", "lake-nerius", "Lake Nerius", false, "lake nerius"),
        new("velketor", "Velketor's Labyrinth", "velketors-labyrinth", "Velketor's Labyrinth", false, "velketor's labyrinth"),
        new("kael", "Kael Drakkel", "kael-drakkel", "Kael Drakkel", false, "kael drakkel", "kael"),
        new("eastwastes", "Eastern Wastes", "eastern-wastes", "Eastern Wastes", false, "eastern wastes"),
        new("greatdivide", "Great Divide", "great-divide", "Great Divide", false, "great divide"),
        new("iceclad", "Iceclad Ocean", "iceclad-ocean", "Iceclad Ocean", false, "iceclad ocean"),
        new("cobaltscar", "Cobalt Scar", "cobalt-scar", "Cobalt Scar", false, "cobalt scar"),
        new("sirens", "Siren's Grotto", "sirens-grotto", "Siren's Grotto", false, "siren's grotto"),
        new("templeveeshan", "Temple of Veeshan", "temple-of-veeshan", "Temple of Veeshan", true, "temple of veeshan", "tov"),
        new("sleeper", "Sleeper's Tomb", "sleepers-tomb", "Sleeper's Tomb", true, "sleeper's tomb"),
    ];

    private static readonly Dictionary<string, ZoneAliasEntry> ByBaseKey;
    private static readonly Dictionary<string, ZoneAliasEntry> ByAlias;

    static ZoneAliasRegistry()
    {
        ByBaseKey = new Dictionary<string, ZoneAliasEntry>(StringComparer.OrdinalIgnoreCase);
        ByAlias = new Dictionary<string, ZoneAliasEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in Entries)
        {
            ByBaseKey[entry.BaseZoneKey] = entry;
            RegisterAlias(entry.BaseZoneKey, entry);
            RegisterAlias(entry.CanonicalName, entry);
            RegisterAlias(entry.ToolsSlug, entry);
            RegisterAlias(entry.WikiTitle, entry);
            foreach (string alias in entry.Aliases)
                RegisterAlias(alias, entry);
        }
    }

    private static void RegisterAlias(string? text, ZoneAliasEntry entry)
    {
        string folded = NormalizeLookup(text);
        if (folded.Length > 0)
            ByAlias.TryAdd(folded, entry);
    }

    public static string NormalizeLookup(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        string s = text.Trim().ToLowerInvariant().Replace('`', '\'').Replace('\u2019', '\'');
        // Strip trailing parenthetical qualifiers e.g. "Sebilis (Lute Strings)" or "Cazic Thule (Zone)"
        int paren = s.IndexOf('(');
        if (paren > 0)
            s = s[..paren].Trim();
        return SlugNoiseRegex().Replace(s, " ").Trim();
    }

    private static readonly string[] ZoneSuffixes = ["_eqlraidgroup", "_eqlraid", "_raidgroup", "_raid"];

    public static string StripZoneSuffixes(string? rawZoneFile)
    {
        if (string.IsNullOrWhiteSpace(rawZoneFile)) return string.Empty;
        string clean = rawZoneFile.Trim().ToLowerInvariant();
        foreach (string suffix in ZoneSuffixes)
        {
            if (clean.EndsWith(suffix, StringComparison.Ordinal))
            {
                clean = clean[..^suffix.Length];
                break;
            }
        }
        int underscore = clean.LastIndexOf("_eql", StringComparison.Ordinal);
        if (underscore > 0)
            clean = clean[..underscore];
        if (clean.Length > 3 && clean.EndsWith("eql", StringComparison.Ordinal) && ByBaseKey.ContainsKey(clean[..^3]))
            clean = clean[..^3];
        return clean;
    }

    public static ZoneIdentity Resolve(
        string? zoneFile,
        string? mapZoneFile,
        string? zoneName,
        string? heldName,
        int instanceId)
    {
        string rawFile = !string.IsNullOrWhiteSpace(zoneFile)
            ? zoneFile.Trim().ToLowerInvariant()
            : (!string.IsNullOrWhiteSpace(mapZoneFile) ? mapZoneFile.Trim().ToLowerInvariant() : string.Empty);

        string strippedPrimary = StripZoneSuffixes(rawFile);
        string strippedMap = StripZoneSuffixes(mapZoneFile);

        ZoneAliasEntry? entry = null;
        if (strippedPrimary.Length > 0) ByBaseKey.TryGetValue(strippedPrimary, out entry);
        if (entry is null && strippedMap.Length > 0) ByBaseKey.TryGetValue(strippedMap, out entry);
        if (entry is null && !string.IsNullOrWhiteSpace(heldName)) ByAlias.TryGetValue(NormalizeLookup(heldName), out entry);
        if (entry is null && !string.IsNullOrWhiteSpace(zoneName)) ByAlias.TryGetValue(NormalizeLookup(zoneName), out entry);

        string baseKey = entry?.BaseZoneKey
            ?? (strippedPrimary.Length > 0 ? strippedPrimary : (strippedMap.Length > 0 ? strippedMap : NormalizeLookup(zoneName).Replace(' ', '_')));

        bool raidByFile = rawFile.Contains("raid", StringComparison.OrdinalIgnoreCase);
        bool raidByText = (!string.IsNullOrWhiteSpace(heldName) && heldName.Contains("raid", StringComparison.OrdinalIgnoreCase)) ||
                          (!string.IsNullOrWhiteSpace(zoneName) && zoneName.Contains("raid", StringComparison.OrdinalIgnoreCase));
        bool isRaid = raidByFile || raidByText || (entry?.InherentlyRaid ?? false);
        var mode = isRaid ? ZoneInstanceMode.Raid : ZoneInstanceMode.Normal;

        string presetKey;
        if (mode == ZoneInstanceMode.Raid)
        {
            presetKey = raidByFile && rawFile.Length > 0
                ? rawFile
                : (baseKey.Length > 0 ? $"{baseKey}::raid" : "unknown::raid");
        }
        else
        {
            presetKey = rawFile.Length > 0 ? rawFile : baseKey;
        }

        string canonicalName = entry?.CanonicalName
            ?? (!string.IsNullOrWhiteSpace(zoneName) ? zoneName.Trim() : baseKey);
        string toolsSlug = entry?.ToolsSlug ?? ToSlug(canonicalName);
        string wikiTitle = entry?.WikiTitle ?? canonicalName;

        return new ZoneIdentity(
            rawFile,
            baseKey,
            canonicalName,
            toolsSlug,
            wikiTitle,
            mode,
            presetKey);
    }

    public static bool TryGetByBaseKey(string? baseKey, out ZoneIdentity identity)
    {
        if (!string.IsNullOrWhiteSpace(baseKey) && ByBaseKey.TryGetValue(baseKey.Trim(), out var entry))
        {
            identity = new ZoneIdentity(
                entry.BaseZoneKey,
                entry.BaseZoneKey,
                entry.CanonicalName,
                entry.ToolsSlug,
                entry.WikiTitle,
                entry.InherentlyRaid ? ZoneInstanceMode.Raid : ZoneInstanceMode.Normal,
                entry.InherentlyRaid ? $"{entry.BaseZoneKey}::raid" : entry.BaseZoneKey);
            return true;
        }
        identity = new ZoneIdentity(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, ZoneInstanceMode.Normal, string.Empty);
        return false;
    }

    public static bool TryResolveByText(string? zoneText, out ZoneIdentity identity)
    {
        string norm = NormalizeLookup(zoneText);
        if (norm.Length > 0 && ByAlias.TryGetValue(norm, out var entry))
        {
            identity = FromAliasEntry(entry);
            return true;
        }

        // Fall back to the prefix before a comma qualifier (e.g. "Timorous Deep, Ogres side")
        if (!string.IsNullOrWhiteSpace(zoneText))
        {
            int comma = zoneText.IndexOf(',');
            if (comma > 0)
            {
                string beforeCommaNorm = NormalizeLookup(zoneText[..comma]);
                if (beforeCommaNorm.Length > 0 && ByAlias.TryGetValue(beforeCommaNorm, out var commaEntry))
                {
                    identity = FromAliasEntry(commaEntry);
                    return true;
                }
            }
        }

        string clean = zoneText?.Trim() ?? string.Empty;
        int paren = clean.IndexOf('(');
        if (paren > 0)
            clean = clean[..paren].Trim();

        string slug = ToSlug(clean);
        string baseKey = slug.Replace('-', '_');
        identity = new ZoneIdentity(baseKey, baseKey, clean, slug, clean, ZoneInstanceMode.Normal, baseKey);
        return false;
    }

    private static ZoneIdentity FromAliasEntry(ZoneAliasEntry entry) =>
        new(
            entry.BaseZoneKey,
            entry.BaseZoneKey,
            entry.CanonicalName,
            entry.ToolsSlug,
            entry.WikiTitle,
            entry.InherentlyRaid ? ZoneInstanceMode.Raid : ZoneInstanceMode.Normal,
            entry.InherentlyRaid ? $"{entry.BaseZoneKey}::raid" : entry.BaseZoneKey);

    public static string ToSlug(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        string s = name.Trim().ToLowerInvariant()
            .Replace("'", string.Empty, StringComparison.Ordinal)
            .Replace("`", string.Empty, StringComparison.Ordinal)
            .Replace("\u2019", string.Empty, StringComparison.Ordinal);
        return SlugNoiseRegex().Replace(s, "-").Trim('-');
    }
}
