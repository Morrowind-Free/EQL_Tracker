using System.Globalization;
using System.Text.RegularExpressions;

namespace EQLTracker.Core.Data;

/// <summary>
/// Cross-zone Best-in-Slot scoring and era filtering engine.
/// Evaluates parsed item stats per (Class, Slot) across cached zones for Kunark Lv55 (default) vs Classic Lv50.
/// </summary>
public static partial class BisRankingEngine
{
    public static readonly string[] AllClassCodes =
    [
        "BRD", "BST", "BER", "CLR", "DRU", "ENC", "MAG", "MNK",
        "NEC", "PAL", "RNG", "ROG", "SHD", "SHM", "WAR", "WIZ",
    ];

    private static readonly HashSet<string> AllClassCodeSet = new(AllClassCodes, StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> PureMeleeClasses = new(["WAR", "ROG", "MNK", "BER"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> HybridClasses = new(["PAL", "SHD", "RNG", "BST", "BRD"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> PriestClasses = new(["CLR", "DRU", "SHM"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> CasterClasses = new(["WIZ", "MAG", "NEC", "ENC"], StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> DualSlots = new(
        ["EAR", "FINGER", "WRIST", "PRIMARY", "SECONDARY"],
        StringComparer.OrdinalIgnoreCase);

    public static readonly string[] KnownSlotNames =
    [
        "PRIMARY", "SECONDARY", "RANGE", "AMMO", "HEAD", "FACE", "EAR", "NECK",
        "SHOULDERS", "ARMS", "BACK", "WRIST", "HANDS", "FINGER", "CHEST", "WAIST",
        "LEGS", "FEET", "CHARM",
    ];

    private static readonly HashSet<string> KnownSlots = new(KnownSlotNames, StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> KunarkZoneKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "fieldofbone", "kurn", "kaesora", "swampofnohope", "cabwest", "cabeast",
        "lakeofillomen", "warslikswood", "dalnir", "dreadlands", "karnor",
        "frontiermtns", "droga", "nurga", "burningwood", "chardok", "skyfire",
        "veeshan", "emeraldjungle", "citymist", "trakanon", "sebilis",
        "overthere", "charasis", "firiona", "timorous", "newsebilisexpedition",
    };

    private enum FocusTier
    {
        None = 0,
        Low = 1,
        Mid = 2,
        Endgame = 3,
    }

    [GeneratedRegex(@"DMG:\s*\+?(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex DmgRegex();

    [GeneratedRegex(@"(?:Atk|Attack)\s*Delay:\s*\+?(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex DelayRegex();

    [GeneratedRegex(@"Dmg Bon:\s*\+?(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex DmgBonRegex();

    [GeneratedRegex(@"AC:\s*\+?(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex AcRegex();

    [GeneratedRegex(@"Haste:\s*\+?(\d+)%", RegexOptions.IgnoreCase)]
    private static partial Regex HasteRegex();

    [GeneratedRegex(@"Skill Mod:\s*\w+\s*\+?(\d+)%", RegexOptions.IgnoreCase)]
    private static partial Regex SkillModRegex();

    [GeneratedRegex(@"\b(HP|MANA|END|STR|STA|AGI|DEX|WIS|INT|CHA|SV FIRE|SV COLD|SV MAGIC|SV POISON|SV DISEASE|SV VOID):\s*([+-]?\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex StatTokenRegex();

    [GeneratedRegex(@"Focus(?:\s+Effect)?:\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex FocusLineRegex();

    [GeneratedRegex(@"Worn(?:\s+Effect)?:\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex WornLineRegex();

    [GeneratedRegex(@"Resonance:\s*(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex ResonanceRegex();

    public static bool IsKunarkZone(string? canonicalZoneKey) =>
        !string.IsNullOrWhiteSpace(canonicalZoneKey) && KunarkZoneKeys.Contains(canonicalZoneKey.Trim());

    /// <summary>
    /// Normalizes class restrictions (including legacy "ALL except ..." tokens) into canonical uppercase class codes.
    /// </summary>
    public static IReadOnlyList<string> ExpandClasses(IReadOnlyList<string> classes)
    {
        if (classes.Count == 0)
            return AllClassCodes;

        int exceptIdx = -1;
        bool hasAll = false;
        for (int i = 0; i < classes.Count; i++)
        {
            string c = classes[i];
            if (c.Equals("except", StringComparison.OrdinalIgnoreCase))
            {
                exceptIdx = i;
                break;
            }
            if (c.Equals("ALL", StringComparison.OrdinalIgnoreCase))
                hasAll = true;
        }

        if (exceptIdx >= 0)
        {
            var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = exceptIdx + 1; i < classes.Count; i++)
                excluded.Add(classes[i]);
            return AllClassCodes.Where(c => !excluded.Contains(c)).ToArray();
        }

        if (hasAll)
            return AllClassCodes;

        var result = new List<string>(classes.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in classes)
        {
            string clean = raw.Trim().ToUpperInvariant();
            if (AllClassCodeSet.Contains(clean) && seen.Add(clean))
                result.Add(clean);
        }
        return result.Count > 0 ? result : AllClassCodes;
    }

    public static IReadOnlyList<string> ExtractEquippableSlots(BisItemInfo item)
    {
        var slots = new List<string>(2);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string line in item.StatLines)
        {
            if (!line.StartsWith("Slot:", StringComparison.OrdinalIgnoreCase))
                continue;

            string rest = line[5..].Trim();
            foreach (string rawToken in rest.Split([' ', ',', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string norm = rawToken.Equals("SHOULDER", StringComparison.OrdinalIgnoreCase)
                    ? "SHOULDERS"
                    : rawToken.ToUpperInvariant();
                if (KnownSlots.Contains(norm) && seen.Add(norm))
                    slots.Add(norm);
            }
            break;
        }

        if (slots.Contains("RANGE", StringComparer.OrdinalIgnoreCase) &&
            slots.Contains("AMMO", StringComparer.OrdinalIgnoreCase))
        {
            slots.RemoveAll(s => s.Equals("AMMO", StringComparison.OrdinalIgnoreCase));
        }

        if (slots.Count == 0 && !string.IsNullOrWhiteSpace(item.Slot))
        {
            string fallback = item.Slot.Trim().ToUpperInvariant();
            if (fallback == "SHOULDER") fallback = "SHOULDERS";
            slots.Add(fallback);
        }

        return slots.Count > 0 ? slots : ["MISC"];
    }

    private readonly record struct ParsedItemStats(
        int Dmg,
        int Delay,
        int DmgBon,
        int Ac,
        int Haste,
        int SkillMod,
        int Hp,
        int Mana,
        int End,
        int Str,
        int Sta,
        int Agi,
        int Dex,
        int Wis,
        int IntStat,
        int Cha,
        int TotalResist,
        bool Is2H,
        bool IsThrowing,
        bool HasCombatProc,
        FocusTier MaxFocusTier,
        double GenericWornBonus,
        double NonBardWornBonus,
        int MaxBardResonance,
        bool HasClicky);

    private static ParsedItemStats ParseItemStats(IReadOnlyList<string> statLines)
    {
        int dmg = 0;
        int delay = 0;
        int dmgBon = 0;
        int ac = 0;
        int haste = 0;
        int skillMod = 0;
        int hp = 0;
        int mana = 0;
        int end = 0;
        int str = 0;
        int sta = 0;
        int agi = 0;
        int dex = 0;
        int wis = 0;
        int intStat = 0;
        int cha = 0;
        int totalResist = 0;
        bool is2H = false;
        bool isThrowing = false;
        bool hasCombatProc = false;
        FocusTier maxFocusTier = FocusTier.None;
        double genericWornBonus = 0;
        double nonBardWornBonus = 0;
        int maxBardResonance = 0;
        bool hasClicky = false;

        for (int i = 0; i < statLines.Count; i++)
        {
            string line = statLines[i];
            if (IsMetadataStatLine(line))
                continue;

            if (line.Contains("Skill: 2H", StringComparison.OrdinalIgnoreCase))
                is2H = true;
            if (line.Contains("Skill: Throwing", StringComparison.OrdinalIgnoreCase))
                isThrowing = true;

            if (DmgRegex().Match(line) is { Success: true } dm &&
                int.TryParse(dm.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int dv))
                dmg = Math.Max(dmg, dv);

            if (DelayRegex().Match(line) is { Success: true } dly &&
                int.TryParse(dly.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int dlv))
                delay = dlv;

            if (DmgBonRegex().Match(line) is { Success: true } db &&
                int.TryParse(db.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int dbv))
                dmgBon = Math.Max(dmgBon, dbv);

            if (AcRegex().Match(line) is { Success: true } acm &&
                int.TryParse(acm.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int acv))
                ac += acv;

            if (HasteRegex().Match(line) is { Success: true } hm &&
                int.TryParse(hm.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hv))
                haste = Math.Max(haste, hv);

            if (SkillModRegex().Match(line) is { Success: true } smm &&
                int.TryParse(smm.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int smv))
                skillMod += smv;

            foreach (Match sm in StatTokenRegex().Matches(line))
            {
                if (!int.TryParse(sm.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int val))
                    continue;

                string stat = sm.Groups[1].Value.ToUpperInvariant();
                switch (stat)
                {
                    case "HP": hp += val; break;
                    case "MANA": mana += val; break;
                    case "END": end += val; break;
                    case "STR": str += val; break;
                    case "STA": sta += val; break;
                    case "AGI": agi += val; break;
                    case "DEX": dex += val; break;
                    case "WIS": wis += val; break;
                    case "INT": intStat += val; break;
                    case "CHA": cha += val; break;
                    default: totalResist += val; break;
                }
            }

            if (line.Contains("Combat Effect:", StringComparison.OrdinalIgnoreCase))
            {
                hasCombatProc = true;
            }
            else if (FocusLineRegex().Match(line) is { Success: true } fm)
            {
                var tier = ClassifyFocusTier(fm.Groups[1].Value);
                if (tier > maxFocusTier) maxFocusTier = tier;
            }
            else if (WornLineRegex().IsMatch(line) || line.Contains("(Worn)", StringComparison.OrdinalIgnoreCase))
            {
                double utilityBonus = IsMinorUtilityWorn(line) ? 4.0 : 24.0;
                genericWornBonus = Math.Max(genericWornBonus, utilityBonus);

                if (ResonanceRegex().Match(line) is { Success: true } rm &&
                    int.TryParse(rm.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int resVal))
                {
                    if (resVal > maxBardResonance) maxBardResonance = resVal;
                }
                else
                {
                    nonBardWornBonus = Math.Max(nonBardWornBonus, utilityBonus);
                }
            }
            else if (line.Contains("Click Effect:", StringComparison.OrdinalIgnoreCase) ||
                     line.Contains("Clicky", StringComparison.OrdinalIgnoreCase) ||
                     line.Contains("Effect:", StringComparison.OrdinalIgnoreCase))
            {
                hasClicky = true;
            }
        }

        return new ParsedItemStats(
            dmg, delay, dmgBon, ac, haste, skillMod,
            hp, mana, end, str, sta, agi, dex, wis, intStat, cha, totalResist,
            is2H, isThrowing, hasCombatProc, maxFocusTier,
            genericWornBonus, nonBardWornBonus, maxBardResonance, hasClicky);
    }

    public static double ScoreItem(BisItemInfo item)
    {
        var stats = ParseItemStats(item.StatLines);
        return ScoreFromParsed(item, in stats);
    }

    private static double ScoreFromParsed(BisItemInfo item, in ParsedItemStats stats)
    {
        double score =
            stats.Ac * 1.4 +
            stats.SkillMod * 6.0 +
            stats.Hp * 1.0 +
            stats.Mana * 0.9 +
            stats.End * 0.4 +
            (stats.Str + stats.Sta + stats.Agi + stats.Dex + stats.Wis + stats.IntStat) * 3.2 +
            stats.Cha * 1.4 +
            stats.TotalResist * 2.0;

        double throwingFactor = stats.IsThrowing ? 0.25 : 1.0;
        if (stats.Dmg > 0 && stats.Delay > 0)
        {
            double ratio = (double)stats.Dmg / stats.Delay;
            double effBon = stats.Is2H ? stats.DmgBon * 1.1 : stats.DmgBon * 2.2;
            score += (ratio * 160.0 + stats.Dmg * 1.8 + effBon) * throwingFactor;
        }
        else if (stats.Dmg > 0)
        {
            score += stats.Dmg * 2.0 * throwingFactor;
        }

        if (stats.Haste > 0)
            score += stats.Haste * 5.0;

        if (stats.HasCombatProc)
            score += 24.0;

        double focusBonus = stats.MaxFocusTier switch
        {
            FocusTier.Low => 3.0,
            FocusTier.Mid => 10.0,
            FocusTier.Endgame => 36.0,
            _ => 0.0,
        };
        score += focusBonus + stats.GenericWornBonus;

        if (stats.HasClicky)
            score += 22.0;

        if (item.Category == BisCategory.Exaltation)
            score += 55.0;

        if (item.Era == ExpansionEra.Kunark)
            score += 12.0;

        if (item.InstanceMode == DropInstanceType.Raid)
            score += 8.0;

        return Math.Round(score, 1);
    }

    public static double ScoreItemForClass(BisItemInfo item, string classCode)
    {
        var stats = ParseItemStats(item.StatLines);
        return ScoreForClassFromParsed(item, in stats, classCode);
    }

    private static double ScoreForClassFromParsed(BisItemInfo item, in ParsedItemStats stats, string classCode)
    {
        string cls = classCode.Trim().ToUpperInvariant();
        bool isMelee = PureMeleeClasses.Contains(cls);
        bool isHybrid = HybridClasses.Contains(cls);
        bool isMeleeOrHybrid = isMelee || isHybrid;
        bool isPriest = PriestClasses.Contains(cls);
        bool isCaster = CasterClasses.Contains(cls);
        bool isTank = cls is "WAR" or "PAL" or "SHD";
        bool isAgiClass = isTank || cls is "MNK" or "ROG" or "RNG" or "BST" or "BRD";

        double acWeight = isTank ? 2.2 : (isMeleeOrHybrid ? 1.4 : (isPriest ? 1.0 : 0.6));
        double score = stats.Ac * acWeight;

        if (isMeleeOrHybrid && stats.SkillMod > 0)
            score += stats.SkillMod * 8.0;

        score += stats.Hp * (isMeleeOrHybrid ? 1.3 : (isPriest ? 1.1 : 1.0));
        score += stats.Mana * (isCaster ? 1.4 : (isPriest ? 1.35 : (isHybrid ? 0.45 : 0.0)));
        score += stats.End * (isMelee ? 0.5 : (isHybrid ? 0.35 : 0.0));
        score += stats.Str * (isMeleeOrHybrid ? 3.2 : 0.2);
        score += stats.Sta * (isMeleeOrHybrid ? 3.2 : 1.6);
        score += stats.Agi * (isAgiClass ? 2.6 : (isMelee ? 2.0 : 0.4));
        score += stats.Dex * (isMeleeOrHybrid ? 2.8 : 0.2);
        score += stats.Wis * (isPriest ? 3.8 : (cls is "PAL" or "RNG" or "BST" ? 1.5 : 0.0));
        score += stats.IntStat * (isCaster ? 3.8 : (cls == "SHD" ? 1.5 : 0.0));
        score += stats.Cha * (cls is "ENC" or "BRD" ? 2.4 : 0.2);
        score += stats.TotalResist * 2.0;

        double tierVal = stats.MaxFocusTier switch
        {
            FocusTier.Low => 3.0,
            FocusTier.Mid => 10.0,
            FocusTier.Endgame => 40.0,
            _ => 0.0,
        };
        double focusBonus = (isCaster || isPriest) ? tierVal : (isHybrid ? tierVal * 0.4 : 0.0);
        double wornBonus = cls == "BRD"
            ? Math.Max(stats.NonBardWornBonus, stats.MaxBardResonance * 4.0)
            : stats.NonBardWornBonus;

        double throwingFactor = stats.IsThrowing ? 0.25 : 1.0;
        double dpsWeight = isMeleeOrHybrid ? 1.0 : (isPriest ? 0.15 : 0.0);
        if (stats.Dmg > 0 && stats.Delay > 0 && dpsWeight > 0)
        {
            double ratio = (double)stats.Dmg / stats.Delay;
            double effBon = stats.Is2H ? stats.DmgBon * 1.1 : stats.DmgBon * 2.2;
            score += (ratio * 180.0 + stats.Dmg * 2.0 + effBon) * dpsWeight * throwingFactor;
        }
        else if (stats.Dmg > 0 && dpsWeight > 0)
        {
            score += stats.Dmg * 2.0 * dpsWeight * throwingFactor;
        }

        if (stats.Haste > 0 && isMeleeOrHybrid)
            score += stats.Haste * 5.5;

        if (stats.HasCombatProc && isMeleeOrHybrid)
            score += 20.0;

        score += focusBonus + wornBonus;
        if (stats.HasClicky)
            score += 14.0;

        if (item.Category == BisCategory.Exaltation)
            score += 55.0;

        if (item.Era == ExpansionEra.Kunark)
            score += 8.0;

        if (item.InstanceMode == DropInstanceType.Raid)
            score += 6.0;

        return Math.Round(score, 1);
    }

    public static IReadOnlyList<BisItemInfo> RankForEra(IReadOnlyList<BisItemInfo> allItems, BisEraMode era)
    {
        if (allItems.Count == 0) return [];

        var pool = new List<BisItemInfo>(allItems.Count);
        var itemKeys = new string[allItems.Count];
        var itemFocusTiers = new FocusTier[allItems.Count];
        var itemMaxHastes = new int[allItems.Count];
        var itemSlots = new IReadOnlyList<string>[allItems.Count];
        var itemClasses = new IReadOnlyList<string>[allItems.Count];
        var parsedStats = new ParsedItemStats[allItems.Count];

        // Classic Lv50 filters strictly to Classic era items; Kunark Lv55 evaluates Classic + Kunark together
        for (int i = 0; i < allItems.Count; i++)
        {
            var raw = allItems[i];
            var effectiveEra = raw.Era == ExpansionEra.Kunark || IsKunarkZone(raw.CanonicalZoneKey)
                ? ExpansionEra.Kunark
                : ExpansionEra.Classic;

            if (era == BisEraMode.Classic50 && effectiveEra == ExpansionEra.Kunark)
                continue;

            var normalized = raw with { Era = effectiveEra };
            var ps = ParseItemStats(raw.StatLines);
            double score = ScoreFromParsed(normalized, in ps);
            int idx = pool.Count;
            pool.Add(normalized with { PowerScore = score });

            parsedStats[idx] = ps;
            itemKeys[idx] = !string.IsNullOrEmpty(raw.Slug) ? raw.Slug : Tracking.NameMatcher.FoldName(raw.ItemName);
            itemSlots[idx] = ExtractEquippableSlots(raw);
            itemClasses[idx] = ExpandClasses(raw.Classes);
            itemFocusTiers[idx] = ps.MaxFocusTier;
            itemMaxHastes[idx] = ps.Haste;
        }

        if (pool.Count == 0) return [];

        int n = pool.Count;
        var bestBisRank = new int[n];
        var bestAnyRank = new int[n];
        var bisClassesPerRow = new HashSet<string>?[n];
        Array.Fill(bestBisRank, int.MaxValue);
        Array.Fill(bestAnyRank, int.MaxValue);

        double minAbsFloor = era == BisEraMode.Kunark55 ? 65.0 : 45.0;

        // Build per-(Class, Slot) buckets so every item competes directly against all items usable by that class in that slot
        var buckets = new Dictionary<(string ClassCode, string Slot), List<int>>();
        for (int i = 0; i < n; i++)
        {
            var slots = itemSlots[i];
            var classes = itemClasses[i];
            for (int c = 0; c < classes.Count; c++)
            {
                string cls = classes[c];
                for (int s = 0; s < slots.Count; s++)
                {
                    var key = (cls, slots[s]);
                    if (!buckets.TryGetValue(key, out var list))
                    {
                        list = [];
                        buckets[key] = list;
                    }
                    list.Add(i);
                }
            }
        }

        foreach (var (bucketKey, indices) in buckets)
        {
            string cls = bucketKey.ClassCode;
            string slot = bucketKey.Slot;
            bool isMeleeOrHybrid = PureMeleeClasses.Contains(cls) || HybridClasses.Contains(cls);
            bool isCasterOrPriest = CasterClasses.Contains(cls) || PriestClasses.Contains(cls);

            var groupsMap = new Dictionary<string, (double MaxScore, int MinRank, bool Evergreen, List<int> Rows)>(StringComparer.Ordinal);
            foreach (int idx in indices)
            {
                var it = pool[idx];
                string itemKey = itemKeys[idx];
                double clsScore = ScoreForClassFromParsed(it, in parsedStats[idx], cls);
                int itemRank = it.Rank > 0 ? it.Rank : int.MaxValue;
                bool evergreen = it.Category == BisCategory.Exaltation ||
                                 (isMeleeOrHybrid && itemMaxHastes[idx] >= 30) ||
                                 (isCasterOrPriest && itemFocusTiers[idx] == FocusTier.Endgame);

                if (!groupsMap.TryGetValue(itemKey, out var grp))
                {
                    groupsMap[itemKey] = (clsScore, itemRank, evergreen, [idx]);
                }
                else
                {
                    grp.Rows.Add(idx);
                    groupsMap[itemKey] = (
                        Math.Max(grp.MaxScore, clsScore),
                        Math.Min(grp.MinRank, itemRank),
                        grp.Evergreen || evergreen,
                        grp.Rows);
                }
            }

            var groups = new List<(string Key, double MaxScore, int MinRank, bool Evergreen, List<int> Rows)>(groupsMap.Count);
            foreach (var kv in groupsMap)
                groups.Add((kv.Key, kv.Value.MaxScore, kv.Value.MinRank, kv.Value.Evergreen, kv.Value.Rows));

            groups.Sort(static (a, b) =>
            {
                int cmp = b.MaxScore.CompareTo(a.MaxScore);
                if (cmp != 0) return cmp;
                cmp = a.MinRank.CompareTo(b.MinRank);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.Key, b.Key);
            });

            if (groups.Count == 0) continue;

            double topScore = groups[0].MaxScore;
            int topK = DualSlots.Contains(slot) ? 3 : 2;
            double cutoff = Math.Max(minAbsFloor, topScore * 0.72);

            for (int r = 0; r < groups.Count; r++)
            {
                var grp = groups[r];
                int rank = r + 1;
                bool qualifies = (rank <= topK && (rank == 1 ? grp.MaxScore >= 45.0 : grp.MaxScore >= cutoff)) ||
                                 (grp.Evergreen && rank <= topK + 2 && grp.MaxScore >= 45.0);

                foreach (int idx in grp.Rows)
                {
                    if (rank < bestAnyRank[idx])
                        bestAnyRank[idx] = rank;
                    if (qualifies)
                    {
                        if (rank < bestBisRank[idx])
                            bestBisRank[idx] = rank;
                        bisClassesPerRow[idx] ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        bisClassesPerRow[idx]!.Add(cls);
                    }
                }
            }
        }

        var ranked = new List<BisItemInfo>(n);
        for (int i = 0; i < n; i++)
        {
            var bisCls = bisClassesPerRow[i];
            bool isBis = bisCls is { Count: > 0 };
            int finalRank = isBis
                ? bestBisRank[i]
                : (bestAnyRank[i] == int.MaxValue ? 0 : bestAnyRank[i]);
            IReadOnlyList<string>? orderedBisClasses = isBis
                ? AllClassCodes.Where(c => bisCls!.Contains(c)).ToArray()
                : null;

            ranked.Add(pool[i] with
            {
                GlobalSlotRank = finalRank,
                IsEndgameBiS = isBis,
                BisClasses = orderedBisClasses,
            });
        }

        return ranked;
    }

    private static bool IsMetadataStatLine(string line) =>
        string.IsNullOrWhiteSpace(line) ||
        line.StartsWith("Slot:", StringComparison.OrdinalIgnoreCase) ||
        line.StartsWith("Class:", StringComparison.OrdinalIgnoreCase) ||
        line.StartsWith("Race:", StringComparison.OrdinalIgnoreCase) ||
        line.StartsWith("WT:", StringComparison.OrdinalIgnoreCase) ||
        line.StartsWith("Size:", StringComparison.OrdinalIgnoreCase) ||
        line.StartsWith("Drops From:", StringComparison.OrdinalIgnoreCase);

    private static FocusTier ClassifyFocusTier(string focusName)
    {
        string clean = focusName.Trim();
        if (clean.Length == 0) return FocusTier.None;
        int paren = clean.IndexOf('(');
        if (paren > 0) clean = clean[..paren].Trim();

        if (clean.EndsWith(" I", StringComparison.Ordinal) || clean.Equals("I", StringComparison.Ordinal))
            return FocusTier.Low;
        if (clean.EndsWith(" II", StringComparison.Ordinal) || clean.Equals("II", StringComparison.Ordinal))
            return FocusTier.Mid;
        return FocusTier.Endgame;
    }

    private static bool IsMinorUtilityWorn(string line) =>
        line.Contains("See Invisible", StringComparison.OrdinalIgnoreCase) ||
        line.Contains("Ultravision", StringComparison.OrdinalIgnoreCase) ||
        line.Contains("Serpent Sight", StringComparison.OrdinalIgnoreCase) ||
        line.Contains("Enduring Breath", StringComparison.OrdinalIgnoreCase) ||
        line.Contains("Endure ", StringComparison.OrdinalIgnoreCase);
}
