using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EQLTracker.Core.Data;

/// <summary>
/// Parses https://eqlegendstools.com/zones/ index and individual /zones/&lt;slug&gt;/ pages
/// (including plaintext #zoneTooltipData item stats JSON and loot-row NPC drop sources).
/// </summary>
public static partial class BisZoneParser
{
    [GeneratedRegex(@"<a\s+class=""card""\s+href=""(/zones/([^""/]+)/)""[^>]*>([\s\S]*?)</a>", RegexOptions.IgnoreCase)]
    private static partial Regex ZoneCardRegex();

    [GeneratedRegex(@"<strong>([\s\S]*?)</strong>", RegexOptions.IgnoreCase)]
    private static partial Regex StrongRegex();

    [GeneratedRegex(@"<section\s+class=""panel""[^>]*>([\s\S]*?)</section>", RegexOptions.IgnoreCase)]
    private static partial Regex PanelRegex();

    [GeneratedRegex(@"<h2[^>]*>([\s\S]*?)</h2>", RegexOptions.IgnoreCase)]
    private static partial Regex H2Regex();

    [GeneratedRegex(@"<li\s+class=""loot-row""\s+data-loot-name=""([^""]+)""([\s\S]*?)</li>", RegexOptions.IgnoreCase)]
    private static partial Regex LootRowRegex();

    [GeneratedRegex(@"<div\s+class=""rank""[^>]*>(\d+)</div>", RegexOptions.IgnoreCase)]
    private static partial Regex RankRegex();

    [GeneratedRegex(@"<div\s+class=""loot-source""[^>]*>([\s\S]*?)</div>", RegexOptions.IgnoreCase)]
    private static partial Regex SourceRegex();

    [GeneratedRegex(@"<span\s+class=""effect-chip[^""]*""[^>]*>([\s\S]*?)</span>", RegexOptions.IgnoreCase)]
    private static partial Regex EffectChipRegex();

    [GeneratedRegex(@"<script[^>]*\bid=""zoneTooltipData""[^>]*>([\s\S]*?)</script>", RegexOptions.IgnoreCase)]
    private static partial Regex TooltipJsonRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"<h2[^>]*id=""continent-([^""]+)""[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ContinentHeadingRegex();

    [GeneratedRegex(@"Levels\s+(\d+)(?:[–\-](\d+)|(\+))?", RegexOptions.IgnoreCase)]
    private static partial Regex LevelRangeRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpaceRegex();

    public static IReadOnlyList<ZoneIndexEntry> ParseZoneIndex(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return [];

        var list = new List<ZoneIndexEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Track continent section offsets to classify Kunark vs Classic accurately
        var continentPositions = new List<(int Index, ExpansionEra Era)>();
        foreach (Match cm in ContinentHeadingRegex().Matches(html))
        {
            string cont = cm.Groups[1].Value.Trim();
            var era = cont.Equals("kunark", StringComparison.OrdinalIgnoreCase)
                ? ExpansionEra.Kunark
                : ExpansionEra.Classic;
            continentPositions.Add((cm.Index, era));
        }

        foreach (Match m in ZoneCardRegex().Matches(html))
        {
            string slug = m.Groups[2].Value.Trim();
            string inner = m.Groups[3].Value;
            if (!seen.Add(slug)) continue;

            var sm = StrongRegex().Match(inner);
            string zoneName = sm.Success ? CleanText(sm.Groups[1].Value) : slug;
            bool hasRaidFlag = inner.Contains("index-zone-flag-raid", StringComparison.OrdinalIgnoreCase);

            if (!ZoneAliasRegistry.TryResolveByText(zoneName, out var zid) &&
                ZoneAliasRegistry.TryResolveByText(slug, out var slugZid))
            {
                zid = slugZid;
            }

            ExpansionEra era = ExpansionEra.Classic;
            for (int i = continentPositions.Count - 1; i >= 0; i--)
            {
                if (m.Index >= continentPositions[i].Index)
                {
                    era = continentPositions[i].Era;
                    break;
                }
            }
            if (BisRankingEngine.IsKunarkZone(zid.BaseZoneKey))
                era = ExpansionEra.Kunark;

            int levelMax = era == ExpansionEra.Kunark ? 55 : 50;
            var lm = LevelRangeRegex().Match(inner);
            if (lm.Success)
            {
                if (lm.Groups[3].Success)
                    levelMax = era == ExpansionEra.Kunark ? 60 : 50;
                else if (lm.Groups[2].Success && int.TryParse(lm.Groups[2].Value, out int hi))
                    levelMax = hi;
                else if (int.TryParse(lm.Groups[1].Value, out int single))
                    levelMax = single;
            }

            list.Add(new ZoneIndexEntry(
                zoneName,
                slug,
                zid.BaseZoneKey,
                hasRaidFlag || zid.Mode == ZoneInstanceMode.Raid,
                era,
                levelMax));
        }

        return list;
    }

    public static (IReadOnlyList<BisItemInfo> Items, IReadOnlyList<WikiEntitySummary> ItemSummaries) ParseZonePage(
        string html,
        string zoneName,
        string slug,
        bool zoneHasRaidFlag,
        IReadOnlyDictionary<(string NpcFolded, string ItemFolded), DropInstanceType>? wikiDropInstances = null,
        ExpansionEra? indexEra = null,
        string? canonicalZoneKeyOverride = null)
    {
        if (string.IsNullOrWhiteSpace(html))
            return ([], []);

        if (!ZoneAliasRegistry.TryResolveByText(zoneName, out var zid) &&
            ZoneAliasRegistry.TryResolveByText(slug, out var slugZid))
        {
            zid = slugZid;
        }
        string canonicalKey = !string.IsNullOrWhiteSpace(canonicalZoneKeyOverride)
            ? canonicalZoneKeyOverride.Trim().ToLowerInvariant()
            : zid.BaseZoneKey;

        var dropIndex = BuildDropIndex(wikiDropInstances);
        var tipMap = ParseTooltipData(html);
        var items = new List<BisItemInfo>();
        var itemSummaries = new List<WikiEntitySummary>();
        var seenItems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match panel in PanelRegex().Matches(html))
        {
            string panelHtml = panel.Groups[1].Value;
            var h2 = H2Regex().Match(panelHtml);
            string heading = h2.Success ? CleanText(h2.Groups[1].Value) : string.Empty;

            BisCategory? category = heading switch
            {
                _ when heading.Contains("Weapon", StringComparison.OrdinalIgnoreCase) => BisCategory.Weapon,
                _ when heading.Contains("Gear", StringComparison.OrdinalIgnoreCase) => BisCategory.Gear,
                _ when heading.Contains("Exaltation", StringComparison.OrdinalIgnoreCase) => BisCategory.Exaltation,
                _ => null,
            };
            if (category is null) continue;

            foreach (Match row in LootRowRegex().Matches(panelHtml))
            {
                string itemName = WebUtility.HtmlDecode(row.Groups[1].Value).Trim();
                if (string.IsNullOrEmpty(itemName)) continue;
                string body = row.Groups[2].Value;

                int rank = 0;
                var rm = RankRegex().Match(body);
                if (rm.Success && int.TryParse(rm.Groups[1].Value, out int parsedRank))
                    rank = parsedRank;

                string rawSourceHtml = string.Empty;
                var srcM = SourceRegex().Match(body);
                if (srcM.Success)
                    rawSourceHtml = srcM.Groups[1].Value;

                var effects = new List<string>();
                foreach (Match em in EffectChipRegex().Matches(body))
                {
                    string ef = CleanText(em.Groups[1].Value);
                    if (!string.IsNullOrEmpty(ef)) effects.Add(ef);
                }

                tipMap.TryGetValue(itemName, out var tip);
                string flags = tip?.Flags ?? string.Empty;
                var lines = tip?.Lines ?? [];

                string slot = ExtractSlot(lines);
                var classes = ExtractClasses(lines);
                var cleanSources = NpcNameSanitizer.SplitAndCleanBisSources(rawSourceHtml, zoneName);
                if (cleanSources.Count == 0)
                {
                    string fallbackSource = ExtractDropNpcFromLines(lines, zoneName);
                    cleanSources = NpcNameSanitizer.SplitAndCleanBisSources(fallbackSource, zoneName);
                }

                IReadOnlyList<NpcNameSanitizer.SanitizedNpcSource> sourcesToEmit = cleanSources.Count > 0
                    ? cleanSources
                    : [new NpcNameSanitizer.SanitizedNpcSource(string.Empty, null)];

                string itemSlug = ZoneAliasRegistry.ToSlug(itemName);
                ExpansionEra itemEra = indexEra == ExpansionEra.Kunark || BisRankingEngine.IsKunarkZone(canonicalKey)
                    ? ExpansionEra.Kunark
                    : ExpansionEra.Classic;

                foreach (var src in sourcesToEmit)
                {
                    string cleanNpc = src.CleanNpc;
                    DropInstanceType instance = ResolveInstanceType(
                        cleanNpc, src.WikiTitle, itemName, zoneHasRaidFlag, zid.Mode == ZoneInstanceMode.Raid, wikiDropInstances, dropIndex);

                    string dedupKey = $"{category}|{itemName}|{cleanNpc}";
                    if (!seenItems.Add(dedupKey))
                        continue;

                    var draft = new BisItemInfo(
                        ItemName: itemName,
                        Slug: itemSlug,
                        Category: category.Value,
                        Rank: rank,
                        Slot: slot,
                        Classes: classes,
                        Flags: flags,
                        StatLines: lines,
                        EffectTag: string.Join(", ", effects),
                        DropNpc: cleanNpc,
                        ZoneName: zoneName,
                        CanonicalZoneKey: canonicalKey,
                        InstanceMode: instance,
                        ItemWikiTitle: itemName,
                        NpcWikiTitle: string.IsNullOrEmpty(cleanNpc) ? null : (src.WikiTitle ?? cleanNpc),
                        Era: itemEra);
                    items.Add(draft with { PowerScore = BisRankingEngine.ScoreItem(draft) });
                }

                if (tip is not null)
                {
                    var summaryLines = new List<string>(lines.Count + 1);
                    if (!string.IsNullOrWhiteSpace(flags)) summaryLines.Add(flags);
                    summaryLines.AddRange(lines);
                    var notableDrops = sourcesToEmit
                        .Select(s => s.CleanNpc)
                        .Where(n => !string.IsNullOrEmpty(n))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                    itemSummaries.Add(new WikiEntitySummary(
                        Title: itemName,
                        Kind: WikiEntityKind.Item,
                        SummaryLines: summaryLines,
                        LevelText: string.Empty,
                        HpText: string.Empty,
                        ZoneText: zoneName,
                        LocationText: string.Empty,
                        SpecialText: string.Join(", ", effects),
                        NotableDrops: notableDrops,
                        WikiUrl: EqlWikiClient.BuildWikiUrl(itemName),
                        TouchedUtc: DateTimeOffset.UtcNow));
                }
            }
        }

        return (items, itemSummaries);
    }

    private sealed record TipEntry(string Flags, IReadOnlyList<string> Lines);

    private static Dictionary<string, TipEntry> ParseTooltipData(string html)
    {
        var map = new Dictionary<string, TipEntry>(StringComparer.OrdinalIgnoreCase);
        var m = TooltipJsonRegex().Match(html);
        if (!m.Success) return map;

        try
        {
            using var doc = JsonDocument.Parse(m.Groups[1].Value);
            if (!doc.RootElement.TryGetProperty("itemTips", out var tipsEl) ||
                tipsEl.ValueKind != JsonValueKind.Object)
            {
                return map;
            }

            foreach (var prop in tipsEl.EnumerateObject())
            {
                string flags = prop.Value.TryGetProperty("flags", out var fEl) ? (fEl.GetString() ?? string.Empty) : string.Empty;
                var lines = new List<string>();
                if (prop.Value.TryGetProperty("lines", out var lEl) && lEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var line in lEl.EnumerateArray())
                    {
                        string? ls = line.GetString();
                        if (!string.IsNullOrWhiteSpace(ls))
                            lines.Add(ls.Trim());
                    }
                }
                map[prop.Name] = new TipEntry(flags, lines);
            }
        }
        catch
        {
            // Ignore malformed tooltip json
        }
        return map;
    }

    private sealed record WikiDropIndex(
        Dictionary<(string NormNpc, string ItemFolded), DropInstanceType> ByNormNpcAndItem,
        Dictionary<string, DropInstanceType> ByItemOnly);

    private static WikiDropIndex? BuildDropIndex(
        IReadOnlyDictionary<(string NpcFolded, string ItemFolded), DropInstanceType>? wikiDrops)
    {
        if (wikiDrops is null || wikiDrops.Count == 0) return null;

        var byNormNpc = new Dictionary<(string NormNpc, string ItemFolded), DropInstanceType>(wikiDrops.Count);
        var byItem = new Dictionary<string, DropInstanceType>(StringComparer.Ordinal);
        var mixedItems = new HashSet<string>(StringComparer.Ordinal);

        foreach (var kv in wikiDrops)
        {
            string normNpc = NormalizeNpcDropKey(kv.Key.NpcFolded);
            var normKey = (normNpc, kv.Key.ItemFolded);
            if (!byNormNpc.TryGetValue(normKey, out var existing) ||
                existing == DropInstanceType.Unknown ||
                (existing == DropInstanceType.Normal && kv.Value == DropInstanceType.Raid))
            {
                byNormNpc[normKey] = kv.Value;
            }

            if (kv.Value != DropInstanceType.Unknown && !mixedItems.Contains(kv.Key.ItemFolded))
            {
                if (!byItem.TryGetValue(kv.Key.ItemFolded, out var prevItemType))
                    byItem[kv.Key.ItemFolded] = kv.Value;
                else if (prevItemType != kv.Value)
                {
                    mixedItems.Add(kv.Key.ItemFolded);
                    byItem[kv.Key.ItemFolded] = DropInstanceType.Unknown;
                }
            }
        }

        return new WikiDropIndex(byNormNpc, byItem);
    }

    private static DropInstanceType ResolveInstanceType(
        string npc,
        string? rawWikiTitle,
        string item,
        bool zoneHasRaidFlag,
        bool inherentlyRaidZone,
        IReadOnlyDictionary<(string NpcFolded, string ItemFolded), DropInstanceType>? wikiDrops,
        WikiDropIndex? dropIndex)
    {
        if (inherentlyRaidZone)
            return DropInstanceType.Raid;

        if (wikiDrops is not null && dropIndex is not null)
        {
            string nf = Tracking.NameMatcher.FoldName(npc);
            string nfNorm = NormalizeNpcDropKey(nf);
            string itf = Tracking.NameMatcher.FoldName(item);
            if (wikiDrops.TryGetValue((nf, itf), out var exact))
                return exact;
            if (nfNorm != nf && wikiDrops.TryGetValue((nfNorm, itf), out exact))
                return exact;
            if (dropIndex.ByNormNpcAndItem.TryGetValue((nfNorm, itf), out exact))
                return exact;
            if (dropIndex.ByItemOnly.TryGetValue(itf, out var itemOnly) && itemOnly != DropInstanceType.Unknown)
                return itemOnly;
        }

        if (npc.Contains("(Raid)", StringComparison.OrdinalIgnoreCase) ||
            npc.Contains("Raid ", StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrEmpty(rawWikiTitle) &&
             (rawWikiTitle.Contains("(Raid)", StringComparison.OrdinalIgnoreCase) ||
              rawWikiTitle.Contains("Raid ", StringComparison.OrdinalIgnoreCase))))
        {
            return DropInstanceType.Raid;
        }

        return zoneHasRaidFlag ? DropInstanceType.Unknown : DropInstanceType.Normal;
    }

    private static string ExtractSlot(IReadOnlyList<string> lines)
    {
        foreach (string line in lines)
        {
            if (line.StartsWith("Slot:", StringComparison.OrdinalIgnoreCase))
            {
                string rest = line[5..].Trim();
                foreach (string slot in BisRankingEngine.KnownSlotNames)
                {
                    if (rest.Contains(slot, StringComparison.OrdinalIgnoreCase))
                        return slot;
                }
                if (rest.Contains("SHOULDER", StringComparison.OrdinalIgnoreCase))
                    return "SHOULDERS";
                return rest;
            }
        }
        return string.Empty;
    }

    private static IReadOnlyList<string> ExtractClasses(IReadOnlyList<string> lines)
    {
        foreach (string line in lines)
        {
            if (line.StartsWith("Class:", StringComparison.OrdinalIgnoreCase))
            {
                string rest = line[6..].Trim();
                if (rest.Equals("ALL", StringComparison.OrdinalIgnoreCase))
                    return ["ALL"];
                var tokens = rest.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                int exceptIdx = Array.FindIndex(tokens, t => t.Equals("except", StringComparison.OrdinalIgnoreCase));
                if (exceptIdx >= 0)
                {
                    var excluded = new HashSet<string>(tokens.Skip(exceptIdx + 1), StringComparer.OrdinalIgnoreCase);
                    return BisRankingEngine.AllClassCodes.Where(c => !excluded.Contains(c)).ToArray();
                }
                return tokens;
            }
        }
        return [];
    }

    private static string NormalizeNpcDropKey(string folded)
    {
        if (string.IsNullOrEmpty(folded)) return string.Empty;
        string s = folded.TrimStart('#').Trim();
        return Tracking.NameMatcher.StripLeadingArticle(s);
    }

    private static string ExtractDropNpcFromLines(IReadOnlyList<string> lines, string zoneName)
    {
        foreach (string line in lines)
        {
            if (line.StartsWith("Drops From:", StringComparison.OrdinalIgnoreCase))
                return line[11..].Trim();
        }
        return string.Empty;
    }

    private static string CleanText(string raw)
    {
        string noTags = HtmlTagRegex().Replace(raw, " ");
        return MultiSpaceRegex().Replace(WebUtility.HtmlDecode(noTags), " ").Trim();
    }
}
