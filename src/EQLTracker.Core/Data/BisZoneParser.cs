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

    private static readonly string[] KnownSlots =
    [
        "PRIMARY", "SECONDARY", "RANGE", "AMMO", "HEAD", "FACE", "EAR", "NECK",
        "SHOULDERS", "ARMS", "BACK", "WRIST", "HANDS", "FINGER", "CHEST", "WAIST",
        "LEGS", "FEET", "CHARM",
    ];

    public static IReadOnlyList<ZoneIndexEntry> ParseZoneIndex(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return [];

        var list = new List<ZoneIndexEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match m in ZoneCardRegex().Matches(html))
        {
            string slug = m.Groups[2].Value.Trim();
            string inner = m.Groups[3].Value;
            if (!seen.Add(slug)) continue;

            var sm = StrongRegex().Match(inner);
            string zoneName = sm.Success ? CleanText(sm.Groups[1].Value) : slug;
            bool hasRaidFlag = inner.Contains("index-zone-flag-raid", StringComparison.OrdinalIgnoreCase);

            ZoneAliasRegistry.TryResolveByText(zoneName, out var zid);
            if (string.IsNullOrEmpty(zid.BaseZoneKey))
                ZoneAliasRegistry.TryResolveByText(slug, out zid);

            list.Add(new ZoneIndexEntry(
                zoneName,
                slug,
                zid.BaseZoneKey,
                hasRaidFlag || zid.Mode == ZoneInstanceMode.Raid));
        }

        return list;
    }

    public static (IReadOnlyList<BisItemInfo> Items, IReadOnlyList<WikiEntitySummary> ItemSummaries) ParseZonePage(
        string html,
        string zoneName,
        string slug,
        bool zoneHasRaidFlag,
        IReadOnlyDictionary<(string NpcFolded, string ItemFolded), DropInstanceType>? wikiDropInstances = null)
    {
        if (string.IsNullOrWhiteSpace(html))
            return ([], []);

        ZoneAliasRegistry.TryResolveByText(zoneName, out var zid);
        if (string.IsNullOrEmpty(zid.BaseZoneKey))
            ZoneAliasRegistry.TryResolveByText(slug, out zid);
        string canonicalKey = zid.BaseZoneKey;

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
                if (rm.Success) int.TryParse(rm.Groups[1].Value, out rank);

                string dropNpc = string.Empty;
                var srcM = SourceRegex().Match(body);
                if (srcM.Success)
                    dropNpc = CleanText(srcM.Groups[1].Value);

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
                string resolvedDropNpc = !string.IsNullOrWhiteSpace(dropNpc) ? dropNpc : ExtractDropNpcFromLines(lines, zoneName);
                string cleanNpc = NormalizeNpcName(resolvedDropNpc);

                DropInstanceType instance = ResolveInstanceType(
                    cleanNpc, itemName, zoneHasRaidFlag, zid.Mode == ZoneInstanceMode.Raid, wikiDropInstances);

                string dedupKey = $"{category}|{itemName}|{cleanNpc}";
                if (!seenItems.Add(dedupKey))
                    continue;

                string itemSlug = ZoneAliasRegistry.ToSlug(itemName);
                items.Add(new BisItemInfo(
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
                    NpcWikiTitle: string.IsNullOrEmpty(cleanNpc) ? null : cleanNpc));

                if (tip is not null)
                {
                    var summaryLines = new List<string>(lines.Count + 1);
                    if (!string.IsNullOrWhiteSpace(flags)) summaryLines.Add(flags);
                    summaryLines.AddRange(lines);
                    itemSummaries.Add(new WikiEntitySummary(
                        Title: itemName,
                        Kind: WikiEntityKind.Item,
                        SummaryLines: summaryLines,
                        LevelText: string.Empty,
                        HpText: string.Empty,
                        ZoneText: zoneName,
                        LocationText: string.Empty,
                        SpecialText: string.Join(", ", effects),
                        NotableDrops: string.IsNullOrEmpty(cleanNpc) ? [] : [cleanNpc],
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

    private static DropInstanceType ResolveInstanceType(
        string npc,
        string item,
        bool zoneHasRaidFlag,
        bool inherentlyRaidZone,
        IReadOnlyDictionary<(string NpcFolded, string ItemFolded), DropInstanceType>? wikiDrops)
    {
        if (inherentlyRaidZone)
            return DropInstanceType.Raid;

        if (wikiDrops is not null && wikiDrops.Count > 0)
        {
            string nf = Tracking.NameMatcher.FoldName(npc);
            string itf = Tracking.NameMatcher.FoldName(item);
            if (wikiDrops.TryGetValue((nf, itf), out var exact))
                return exact;
            // Fallback match by item only within this zone
            foreach (var kv in wikiDrops)
            {
                if (string.Equals(kv.Key.ItemFolded, itf, StringComparison.Ordinal))
                    return kv.Value;
            }
        }

        if (npc.Contains("(Raid)", StringComparison.OrdinalIgnoreCase) ||
            npc.Contains("Raid ", StringComparison.OrdinalIgnoreCase))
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
                foreach (string slot in KnownSlots)
                {
                    if (rest.Contains(slot, StringComparison.OrdinalIgnoreCase))
                        return slot;
                }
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
                return rest.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            }
        }
        return [];
    }

    private static string ExtractDropNpcFromLines(IReadOnlyList<string> lines, string zoneName)
    {
        foreach (string line in lines)
        {
            if (line.StartsWith("Drops From:", StringComparison.OrdinalIgnoreCase))
            {
                string rest = line[11..].Trim();
                int colon = rest.IndexOf(':');
                if (colon >= 0 && colon + 1 < rest.Length)
                    return rest[(colon + 1)..].Trim();
                return rest;
            }
        }
        return string.Empty;
    }

    private static string NormalizeNpcName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string s = raw.Trim();
        // Strip leading zone prefix if formatted as "Zone: NPC"
        int colon = s.IndexOf(':');
        if (colon > 0 && colon + 1 < s.Length && !s.Contains("Quest", StringComparison.OrdinalIgnoreCase))
        {
            // Keep NPC after colon if left looks like zone
            string left = s[..colon].Trim();
            if (ZoneAliasRegistry.TryResolveByText(left, out _))
                s = s[(colon + 1)..].Trim();
        }
        if (s.StartsWith('*'))
            s = s[1..].Trim();
        // If multiple NPCs listed separated by comma, keep the first clean one as primary display
        return s;
    }

    private static string CleanText(string raw)
    {
        string noTags = HtmlTagRegex().Replace(raw, " ");
        return Regex.Replace(WebUtility.HtmlDecode(noTags), @"\s+", " ").Trim();
    }
}
