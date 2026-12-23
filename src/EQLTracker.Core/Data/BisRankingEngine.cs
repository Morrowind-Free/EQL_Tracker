using System.Globalization;
using System.Text.RegularExpressions;

namespace EQLTracker.Core.Data;

/// <summary>
/// Cross-zone Best-in-Slot scoring and era filtering engine.
/// Evaluates parsed item stats across cached zones for Kunark Lv55 (default) vs Classic Lv50.
/// </summary>
public static partial class BisRankingEngine
{
    private const int TopPerBucket = 6;

    private static readonly HashSet<string> KunarkZoneKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "fieldofbone", "kurn", "kaesora", "swampofnohope", "cabwest", "cabeast",
        "lakeofillomen", "warslikswood", "dalnir", "dreadlands", "karnor",
        "frontiermtns", "droga", "nurga", "burningwood", "chardok", "skyfire",
        "veeshan", "emeraldjungle", "citymist", "trakanon", "sebilis",
        "overthere", "charasis", "firiona", "timorous",
    };

    [GeneratedRegex(@"DMG:\s*(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex DmgRegex();

    [GeneratedRegex(@"Atk Delay:\s*(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex DelayRegex();

    [GeneratedRegex(@"Dmg Bon:\s*(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex DmgBonRegex();

    [GeneratedRegex(@"AC:\s*(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex AcRegex();

    [GeneratedRegex(@"Haste:\s*\+?(\d+)%", RegexOptions.IgnoreCase)]
    private static partial Regex HasteRegex();

    [GeneratedRegex(@"\b(HP|MANA|STR|STA|AGI|DEX|WIS|INT|CHA|SV FIRE|SV COLD|SV MAGIC|SV POISON|SV DISEASE):\s*([+-]?\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex StatTokenRegex();

    public static bool IsKunarkZone(string? canonicalZoneKey) =>
        !string.IsNullOrWhiteSpace(canonicalZoneKey) && KunarkZoneKeys.Contains(canonicalZoneKey.Trim());

    public static double ScoreItem(BisItemInfo item)
    {
        double score = 0;
        int dmg = 0;
        int delay = 0;
        int dmgBon = 0;
        int haste = 0;
        bool hasCombatProc = false;
        bool hasFocusOrWorn = false;
        bool hasClicky = false;

        foreach (string line in item.StatLines)
        {
            if (DmgRegex().Match(line) is { Success: true } dm && int.TryParse(dm.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int dv))
                dmg = Math.Max(dmg, dv);

            if (DelayRegex().Match(line) is { Success: true } dly && int.TryParse(dly.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int dlv))
                delay = dlv;

            if (DmgBonRegex().Match(line) is { Success: true } db && int.TryParse(db.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int dbv))
                dmgBon = Math.Max(dmgBon, dbv);

            if (AcRegex().Match(line) is { Success: true } acm && int.TryParse(acm.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int acv))
                score += acv * 1.4;

            if (HasteRegex().Match(line) is { Success: true } hm && int.TryParse(hm.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hv))
                haste = Math.Max(haste, hv);

            foreach (Match sm in StatTokenRegex().Matches(line))
            {
                if (!int.TryParse(sm.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int val))
                    continue;

                string stat = sm.Groups[1].Value.ToUpperInvariant();
                score += stat switch
                {
                    "HP" => val * 1.0,
                    "MANA" => val * 0.9,
                    "STR" or "STA" or "AGI" or "DEX" or "WIS" or "INT" => val * 3.2,
                    "CHA" => val * 1.4,
                    _ => val * 2.0, // resists
                };
            }

            if (line.Contains("Combat Effect:", StringComparison.OrdinalIgnoreCase))
                hasCombatProc = true;
            else if (line.Contains("Focus Effect:", StringComparison.OrdinalIgnoreCase) ||
                     line.Contains("Worn Effect:", StringComparison.OrdinalIgnoreCase))
                hasFocusOrWorn = true;
            else if (line.Contains("Click Effect:", StringComparison.OrdinalIgnoreCase) ||
                     line.Contains("Click", StringComparison.OrdinalIgnoreCase) ||
                     line.Contains("Effect:", StringComparison.OrdinalIgnoreCase))
                hasClicky = true;
        }

        if (dmg > 0 && delay > 0)
        {
            double ratio = (double)dmg / delay;
            score += ratio * 160.0 + dmg * 1.8 + dmgBon * 2.5;
        }
        else if (dmg > 0)
        {
            score += dmg * 2.0;
        }

        if (haste > 0)
            score += haste * 5.0;

        if (hasCombatProc || !string.IsNullOrEmpty(item.EffectTag))
            score += 24.0;
        if (hasFocusOrWorn)
            score += 36.0;
        if (hasClicky)
            score += 22.0;

        if (item.Category == BisCategory.Exaltation)
            score += 55.0;

        if (item.Era == ExpansionEra.Kunark)
            score += 18.0; // Lv55 era baseline uplift for Kunark tier gear

        if (item.InstanceMode == DropInstanceType.Raid)
            score += 12.0;

        return Math.Round(score, 1);
    }

    public static IReadOnlyList<BisItemInfo> RankForEra(IReadOnlyList<BisItemInfo> allItems, BisEraMode era)
    {
        if (allItems.Count == 0) return [];

        // Classic Lv50 filters strictly to Classic era items; Kunark Lv55 evaluates Classic + Kunark together
        var pool = new List<BisItemInfo>(allItems.Count);
        foreach (var raw in allItems)
        {
            var effectiveEra = raw.Era == ExpansionEra.Kunark || IsKunarkZone(raw.CanonicalZoneKey)
                ? ExpansionEra.Kunark
                : ExpansionEra.Classic;

            if (era == BisEraMode.Classic50 && effectiveEra == ExpansionEra.Kunark)
                continue;

            double score = raw.PowerScore > 0 && raw.Era == effectiveEra
                ? raw.PowerScore
                : ScoreItem(raw with { Era = effectiveEra });
            pool.Add(raw with { Era = effectiveEra, PowerScore = score });
        }

        if (pool.Count == 0) return [];

        // Group into (Category, Slot, ClassBucket) and rank descending by PowerScore
        var buckets = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < pool.Count; i++)
        {
            var item = pool[i];
            string slotKey = string.IsNullOrWhiteSpace(item.Slot) ? "MISC" : item.Slot.ToUpperInvariant();
            string classBucket = ResolveClassBucket(item.Classes);
            string key = $"{item.Category}|{slotKey}|{classBucket}";
            if (!buckets.TryGetValue(key, out var list))
            {
                list = [];
                buckets[key] = list;
            }
            list.Add(i);
        }

        var globalRanks = new int[pool.Count];
        var endgameFlags = new bool[pool.Count];

        foreach (var indices in buckets.Values)
        {
            indices.Sort((a, b) =>
            {
                int cmp = pool[b].PowerScore.CompareTo(pool[a].PowerScore);
                if (cmp != 0) return cmp;
                return pool[a].Rank.CompareTo(pool[b].Rank);
            });

            for (int r = 0; r < indices.Count; r++)
            {
                int idx = indices[r];
                int rank = r + 1;
                globalRanks[idx] = rank;
                var it = pool[idx];

                bool isHighHaste = it.StatLines.Any(l =>
                    HasteRegex().Match(l) is { Success: true } hm &&
                    int.TryParse(hm.Groups[1].Value, out int hv) && hv >= 30);

                bool isFocusOrExalt = it.Category == BisCategory.Exaltation ||
                                      it.StatLines.Any(l => l.Contains("Focus Effect:", StringComparison.OrdinalIgnoreCase));

                bool isEvergreen = isHighHaste || isFocusOrExalt;
                // Mark as endgame BiS if top-N globally for its slot/bucket and meets era score bar (or evergreen haste/focus/exaltation)
                // In Kunark55 mode, non-raid/low-score Classic filler is pruned unless globally competitive
                bool minScoreOk = era == BisEraMode.Kunark55
                    ? (it.Era == ExpansionEra.Kunark ? it.PowerScore >= 40 : it.PowerScore >= 75)
                    : it.PowerScore >= 35;

                endgameFlags[idx] = rank <= TopPerBucket && (minScoreOk || isEvergreen);
            }
        }

        var ranked = new List<BisItemInfo>(pool.Count);
        for (int i = 0; i < pool.Count; i++)
        {
            ranked.Add(pool[i] with
            {
                GlobalSlotRank = globalRanks[i],
                IsEndgameBiS = endgameFlags[i],
            });
        }

        return ranked;
    }

    private static string ResolveClassBucket(IReadOnlyList<string> classes)
    {
        if (classes.Count == 0 || classes.Any(c => c.Equals("ALL", StringComparison.OrdinalIgnoreCase)))
            return "ALL";
        if (classes.Count <= 2)
            return string.Join(",", classes.OrderBy(c => c, StringComparer.OrdinalIgnoreCase));

        bool hasTank = classes.Any(c => c.Equals("WAR", StringComparison.OrdinalIgnoreCase) || c.Equals("PAL", StringComparison.OrdinalIgnoreCase) || c.Equals("SHD", StringComparison.OrdinalIgnoreCase));
        bool hasCaster = classes.Any(c => c.Equals("WIZ", StringComparison.OrdinalIgnoreCase) || c.Equals("MAG", StringComparison.OrdinalIgnoreCase) || c.Equals("NEC", StringComparison.OrdinalIgnoreCase) || c.Equals("ENC", StringComparison.OrdinalIgnoreCase));
        bool hasPriest = classes.Any(c => c.Equals("CLR", StringComparison.OrdinalIgnoreCase) || c.Equals("DRU", StringComparison.OrdinalIgnoreCase) || c.Equals("SHM", StringComparison.OrdinalIgnoreCase));
        if (hasTank && !hasCaster) return "PLATE_MELEE";
        if (hasCaster && !hasTank) return "CASTER";
        if (hasPriest && !hasTank) return "PRIEST";
        return "HYBRID_MELEE";
    }
}
