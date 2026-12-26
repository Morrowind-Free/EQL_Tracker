using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using EQLTracker.Core.Tracking;

namespace EQLTracker.Core.Data;

/// <summary>
/// Parses https://eqlegendstools.com/epic-quests/ inline structured dataset for all 16 classes.
/// </summary>
public static partial class EpicQuestParser
{
    [GeneratedRegex(@"\[([^\]]+)\]")]
    private static partial Regex NpcBracketRegex();

    [GeneratedRegex(@"\{([^}]+)\}")]
    private static partial Regex ItemBraceRegex();

    [GeneratedRegex(@"\((?:about\s+)?([+-]?\d+(?:\.\d+)?)\s*,\s*([+-]?\d+(?:\.\d+)?)(?:[^)]*)\)")]
    private static partial Regex CoordsRegex();

    [GeneratedRegex(@"\b(north|south|east|west)\b", RegexOptions.IgnoreCase)]
    private static partial Regex CardinalWordRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"(?:[Pp]laceholder\s+(?:is|may be)\s+|PH\s*(?:is|:)\s*)(?:an?\s+|the\s+)?([A-Za-z0-9'`'\-\s]+?)(?:\s+or\s+|[.,;(\[{]|$)")]
    private static partial Regex PlaceholderRegex();

    [GeneratedRegex(@"\.\.\.shared\([""'](?:DRU|RNG)[""']\)")]
    private static partial Regex SharedSpreadRegex();

    private static readonly Dictionary<string, string> CityNpcSubZones = new(StringComparer.OrdinalIgnoreCase)
    {
        // Kaladim: South (kaladima) vs North (kaladimb)
        ["Founy Jestands"] = "kaladimb",
        ["Kinlo Strongarm"] = "kaladimb",
        ["Usbak the Old"] = "kaladimb",
        ["Jark"] = "kaladimb",
        ["Nella Stonebraids"] = "kaladimb",

        // Felwithe: North (felwithea) vs South (felwitheb)
        ["Niola Impholder"] = "felwitheb",
        ["Farios Elianos"] = "felwitheb",
        ["Joren Nobleheart"] = "felwitheb",
        ["Merchant Nora"] = "felwithea",
        ["Elia the Pure"] = "felwithea",
        ["Challice"] = "felwithea",

        // Neriak: Foreign Quarter (neriaka) / Commons (neriakb) / Third Gate (neriakc)
        ["Verina Tomb"] = "neriakc",
        ["Tani N'Mar"] = "neriakc",
        ["Tani N`Mar"] = "neriakc",
        ["Rysva To'Biath"] = "neriakb",
        ["Rysva To`Biath"] = "neriakb",

        // Erudin: City (erudnext) vs Palace (erudnint)
        ["Mairee Silentone"] = "erudnint",
        ["Stofo Olan"] = "erudnext",
        ["Tomekeeper Danl"] = "erudnext",
        ["Tiam Khonsir"] = "erudnext",
        ["Reklon Gnallen"] = "erudnext",
        ["Camin"] = "erudnext",

        // Cabilis: West (cabwest) vs East (cabeast)
        ["Vessel Drozlin"] = "cabeast",
        ["Librarian Zimor"] = "cabeast",

        // Qeynos: South (qeynos) vs North (qeynos2)
        ["Lashun Novashine"] = "qeynos2",
        ["Belious Naliedin"] = "qeynos",
    };

    public static ZoneIdentity DisambiguateMultiPartZone(string rawZone, string rawText, string targetNpc, ZoneIdentity initial)
    {
        string zKey = initial.BaseZoneKey;
        if (zKey is not ("kaladima" or "kaladimb" or "felwithea" or "felwitheb" or
            "neriaka" or "neriakb" or "neriakc" or "erudnext" or "erudnint" or
            "cabwest" or "cabeast" or "qeynos" or "qeynos2" or
            "freportn" or "freportw" or "freporte"))
        {
            return initial;
        }

        string? resolvedKey = null;
        if (!string.IsNullOrWhiteSpace(targetNpc) && CityNpcSubZones.TryGetValue(targetNpc.Trim(), out string? mapped))
            resolvedKey = mapped;

        if (resolvedKey is null)
        {
            // First check if rawZone itself already names an explicit sub-zone
            resolvedKey = zKey switch
            {
                "kaladima" or "kaladimb" when rawZone.Contains("north", StringComparison.OrdinalIgnoreCase) => "kaladimb",
                "kaladima" or "kaladimb" when rawZone.Contains("south", StringComparison.OrdinalIgnoreCase) => "kaladima",
                "felwithea" or "felwitheb" when rawZone.Contains("south", StringComparison.OrdinalIgnoreCase) => "felwitheb",
                "felwithea" or "felwitheb" when rawZone.Contains("north", StringComparison.OrdinalIgnoreCase) => "felwithea",
                "neriaka" or "neriakb" or "neriakc" when rawZone.Contains("third", StringComparison.OrdinalIgnoreCase) || rawZone.Contains("3rd", StringComparison.OrdinalIgnoreCase) => "neriakc",
                "neriaka" or "neriakb" or "neriakc" when rawZone.Contains("commons", StringComparison.OrdinalIgnoreCase) => "neriakb",
                "erudnext" or "erudnint" when rawZone.Contains("palace", StringComparison.OrdinalIgnoreCase) => "erudnint",
                "cabwest" or "cabeast" when rawZone.Contains("east", StringComparison.OrdinalIgnoreCase) => "cabeast",
                "cabwest" or "cabeast" when rawZone.Contains("west", StringComparison.OrdinalIgnoreCase) => "cabwest",
                "qeynos" or "qeynos2" when rawZone.Contains("north qeynos", StringComparison.OrdinalIgnoreCase) => "qeynos2",
                "qeynos" or "qeynos2" when rawZone.Contains("south qeynos", StringComparison.OrdinalIgnoreCase) => "qeynos",
                "freportn" or "freportw" or "freporte" when rawZone.Contains("north freeport", StringComparison.OrdinalIgnoreCase) => "freportn",
                "freportn" or "freportw" or "freporte" when rawZone.Contains("west freeport", StringComparison.OrdinalIgnoreCase) => "freportw",
                "freportn" or "freportw" or "freporte" when rawZone.Contains("east freeport", StringComparison.OrdinalIgnoreCase) => "freporte",
                _ => null,
            };
        }

        if (resolvedKey is null)
        {
            bool hasNorth = HasCardinalWord(rawText, "north");
            bool hasSouth = HasCardinalWord(rawText, "south");
            bool hasEast = HasCardinalWord(rawText, "east");
            resolvedKey = zKey switch
            {
                "kaladima" or "kaladimb" when hasNorth && !hasSouth => "kaladimb",
                "kaladima" or "kaladimb" when hasSouth && !hasNorth => "kaladima",
                "felwithea" or "felwitheb" when hasSouth && !hasNorth => "felwitheb",
                "felwithea" or "felwitheb" when hasNorth && !hasSouth => "felwithea",
                "neriaka" or "neriakb" or "neriakc" when rawText.Contains("third gate", StringComparison.OrdinalIgnoreCase) || rawText.Contains("3rd gate", StringComparison.OrdinalIgnoreCase) => "neriakc",
                "neriaka" or "neriakb" or "neriakc" when rawText.Contains("commons", StringComparison.OrdinalIgnoreCase) || rawText.Contains("blind fish", StringComparison.OrdinalIgnoreCase) => "neriakb",
                "erudnext" or "erudnint" when rawText.Contains("palace", StringComparison.OrdinalIgnoreCase) => "erudnint",
                "cabwest" or "cabeast" when hasEast || rawText.Contains("shaman guild", StringComparison.OrdinalIgnoreCase) => "cabeast",
                "qeynos" or "qeynos2" when rawText.Contains("north qeynos", StringComparison.OrdinalIgnoreCase) => "qeynos2",
                "qeynos" or "qeynos2" when rawText.Contains("south qeynos", StringComparison.OrdinalIgnoreCase) => "qeynos",
                "freportn" or "freportw" or "freporte" when rawText.Contains("north freeport", StringComparison.OrdinalIgnoreCase) => "freportn",
                "freportn" or "freportw" or "freporte" when rawText.Contains("west freeport", StringComparison.OrdinalIgnoreCase) => "freportw",
                "freportn" or "freportw" or "freporte" when rawText.Contains("east freeport", StringComparison.OrdinalIgnoreCase) => "freporte",
                _ => null,
            };
        }

        if (resolvedKey is not null && ZoneAliasRegistry.TryGetByBaseKey(resolvedKey, out var exact))
            return exact;

        return initial;
    }

    private static bool HasCardinalWord(string text, string word)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (Match m in CardinalWordRegex().Matches(text))
        {
            if (string.Equals(m.Value, word, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static IReadOnlyList<EpicStepTarget> ParseHtml(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return [];

        int scriptIdx = html.IndexOf("<script>", StringComparison.OrdinalIgnoreCase);
        if (scriptIdx < 0)
            scriptIdx = html.IndexOf("<script ", StringComparison.OrdinalIgnoreCase);
        if (scriptIdx < 0)
            return [];

        string script = html[scriptIdx..];
        var classes = ParseClassesMap(script);
        var wikiNameMap = ParseStringMap(script, "WIKI_NAME=");
        var noPageSet = ParseNoPageSet(script);
        var results = new List<EpicStepTarget>(512);

        // Parse shared("DRU") and shared("RNG") if present
        string? sharedBody = ExtractSharedBody(script);

        foreach (var (clsCode, clsName) in classes)
        {
            string marker = $"DATA.{clsCode}=";
            int idx = script.IndexOf(marker, StringComparison.Ordinal);
            if (idx < 0) continue;

            int arrStart = script.IndexOf('[', idx + marker.Length);
            if (arrStart < 0) continue;

            string arrSource = ExtractBalanced(script, arrStart, '[', ']');
            if (string.IsNullOrEmpty(arrSource)) continue;

            // Expand ...shared("DRU") / ...shared("RNG") if present
            if ((clsCode is "DRU" or "RNG") && sharedBody is not null)
            {
                string expandedShared = ExpandSharedForClass(sharedBody, isRanger: clsCode == "RNG");
                arrSource = SharedSpreadRegex().Replace(arrSource, _ => expandedShared);
            }

            var reader = new JsValueReader(arrSource);
            if (reader.ReadValue() is not List<object?> zoneList)
                continue;

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var zObj in zoneList)
            {
                if (zObj is not List<object?> zPair || zPair.Count < 2) continue;
                string rawZone = zPair[0]?.ToString() ?? string.Empty;
                if (zPair[1] is not List<object?> stepList) continue;

                ZoneAliasRegistry.TryResolveByText(rawZone, out var baseZoneId);

                foreach (var sObj in stepList)
                {
                    if (sObj is not List<object?> stepTuple || stepTuple.Count < 2) continue;
                    int stepNum = stepTuple[0] is double d ? (int)d : 0;
                    string rawText = stepTuple[1]?.ToString() ?? string.Empty;
                    var opts = stepTuple.Count > 2 ? stepTuple[2] as Dictionary<string, object?> : null;

                    var parsed = BuildStepTarget(
                        clsCode, clsName, rawZone, baseZoneId,
                        stepNum, rawText, opts, wikiNameMap, noPageSet);
                    if (parsed is not null)
                    {
                        string uniqueId = parsed.Id;
                        int dup = 2;
                        while (!seenIds.Add(uniqueId))
                            uniqueId = $"{parsed.Id}-{dup++}";
                        if (uniqueId != parsed.Id)
                            parsed = parsed with { Id = uniqueId };
                        results.Add(parsed);
                    }

                    // Also extract explicit Placeholder mob hint if present in note
                    if (parsed is not null && !string.IsNullOrEmpty(parsed.Note))
                    {
                        var phMatch = PlaceholderRegex().Match(parsed.Note);
                        if (phMatch.Success)
                        {
                            string phName = phMatch.Groups[1].Value.Trim();
                            if (phName.Length >= 3 &&
                                !string.Equals(NameMatcher.FoldName(phName), NameMatcher.FoldName(parsed.TargetNpc), StringComparison.Ordinal))
                            {
                                results.Add(parsed with
                                {
                                    Id = $"{parsed.Id}-PH",
                                    TargetNpc = phName,
                                    TargetKind = QuestTargetKind.Placeholder,
                                    Summary = $"PH for {parsed.TargetNpc}: {parsed.Summary}",
                                    NpcWikiTitle = ResolveWikiTitle(phName, wikiNameMap, noPageSet),
                                    AdditionalNpcs = null,
                                    AdditionalNpcWikiTitles = null,
                                });
                            }
                        }
                    }
                }
            }
        }

        return results;
    }

    private static EpicStepTarget? BuildStepTarget(
        string clsCode,
        string clsName,
        string rawZone,
        ZoneIdentity baseZoneId,
        int stepNum,
        string rawText,
        Dictionary<string, object?>? opts,
        Dictionary<string, string> wikiNameMap,
        HashSet<string> noPageSet)
    {
        string cleanText = CleanMarkup(rawText);
        string note = opts is not null && opts.TryGetValue("n", out var nVal) && nVal is not null
            ? CleanHtml(nVal.ToString() ?? string.Empty)
            : string.Empty;

        bool isRaidOpt = opts is not null && opts.TryGetValue("r", out var rVal) && IsTruthy(rVal);
        bool isRaid = isRaidOpt ||
                      baseZoneId.Mode == ZoneInstanceMode.Raid ||
                      rawText.StartsWith("Raid:", StringComparison.OrdinalIgnoreCase) ||
                      rawText.Contains("raid voidling", StringComparison.OrdinalIgnoreCase) ||
                      rawText.Contains("raid-instance", StringComparison.OrdinalIgnoreCase) ||
                      rawZone.Contains("Plane of ", StringComparison.OrdinalIgnoreCase);

        var npcs = new List<string>();
        var npcEntries = new List<(string TrackNpc, string? WikiCandidate)>();
        var seenNpcFolded = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in NpcBracketRegex().Matches(rawText))
        {
            string rawBracket = m.Groups[1].Value.Trim();
            int pipe = rawBracket.IndexOf('|');
            string left = pipe >= 0 ? rawBracket[..pipe] : rawBracket;
            string? right = pipe >= 0 ? rawBracket[(pipe + 1)..] : null;
            var (_, trackNpc, wikiCand) = NpcNameSanitizer.ResolveEpicBracketName(left, right);
            if (!string.IsNullOrEmpty(trackNpc) && seenNpcFolded.Add(NameMatcher.FoldName(trackNpc)))
            {
                npcs.Add(trackNpc);
                npcEntries.Add((trackNpc, wikiCand));
            }
        }

        var items = new List<string>();
        var itemWikis = new List<string>();
        foreach (Match m in ItemBraceRegex().Matches(rawText))
        {
            string rawItem = m.Groups[1].Value;
            int pipe = rawItem.IndexOf('|');
            string primary = (pipe >= 0 ? rawItem[..pipe] : rawItem).Trim();
            string wikiCandidate = (pipe >= 0 ? rawItem[(pipe + 1)..] : rawItem).Trim();
            if (string.IsNullOrEmpty(wikiCandidate)) wikiCandidate = primary;
            if (!string.IsNullOrEmpty(primary) && !items.Contains(primary, StringComparer.OrdinalIgnoreCase))
            {
                items.Add(primary);
                string? w = ResolveWikiTitle(wikiCandidate, wikiNameMap, noPageSet);
                if (w is not null)
                    itemWikis.Add(w);
            }
        }

        var sayPhrases = new List<string>();
        if (opts is not null && opts.TryGetValue("say", out var sayObj) && sayObj is List<object?> sayArr && sayArr.Count >= 2)
        {
            if (sayArr[1] is List<object?> phraseList)
            {
                foreach (var p in phraseList)
                {
                    string ps = p?.ToString()?.Trim() ?? string.Empty;
                    if (!string.IsNullOrEmpty(ps))
                        sayPhrases.Add(ps);
                }
            }
        }

        string coords = string.Empty;
        var cm = CoordsRegex().Match(rawText);
        if (cm.Success)
            coords = $"{cm.Groups[1].Value}, {cm.Groups[2].Value}";

        QuestTargetKind kind;
        string targetNpc = npcs.Count > 0 ? npcs[0] : string.Empty;
        if (rawText.Contains("forage", StringComparison.OrdinalIgnoreCase) ||
            rawText.Contains("ground spawn", StringComparison.OrdinalIgnoreCase) ||
            rawText.Contains("pick up", StringComparison.OrdinalIgnoreCase) ||
            rawText.Contains("fish ", StringComparison.OrdinalIgnoreCase))
        {
            if (npcs.Count > 0 && (rawText.Contains("kill", StringComparison.OrdinalIgnoreCase) || isRaid))
                kind = QuestTargetKind.Kill;
            else if (npcs.Count > 0 &&
                     (rawText.Contains("give", StringComparison.OrdinalIgnoreCase) ||
                      rawText.Contains("hand", StringComparison.OrdinalIgnoreCase) ||
                      rawText.Contains("turn in", StringComparison.OrdinalIgnoreCase) ||
                      rawText.Contains("talk", StringComparison.OrdinalIgnoreCase)))
                kind = QuestTargetKind.Talk;
            else
                kind = QuestTargetKind.ForageOrGround;
        }
        else if (rawText.Contains("combine", StringComparison.OrdinalIgnoreCase) && npcs.Count == 0)
        {
            kind = QuestTargetKind.Combine;
        }
        else if (isRaid ||
                 rawText.Contains("kill", StringComparison.OrdinalIgnoreCase) ||
                 rawText.Contains("loot", StringComparison.OrdinalIgnoreCase) ||
                 rawText.Contains("slay", StringComparison.OrdinalIgnoreCase))
        {
            kind = QuestTargetKind.Kill;
        }
        else if (npcs.Count > 0)
        {
            kind = QuestTargetKind.Talk;
        }
        else
        {
            kind = QuestTargetKind.Combine;
        }

        string? firstNpcWikiCandidate = npcEntries.Count > 0 ? npcEntries[0].WikiCandidate : null;
        string? npcWiki = string.IsNullOrEmpty(targetNpc)
            ? null
            : ResolveWikiTitle(firstNpcWikiCandidate ?? targetNpc, wikiNameMap, noPageSet);

        IReadOnlyList<string>? additionalNpcs = null;
        IReadOnlyList<string>? additionalNpcWikis = null;
        if (npcEntries.Count > 1)
        {
            var extraNpcs = new string[npcEntries.Count - 1];
            var extraWikis = new string[npcEntries.Count - 1];
            for (int i = 1; i < npcEntries.Count; i++)
            {
                extraNpcs[i - 1] = npcEntries[i].TrackNpc;
                extraWikis[i - 1] = ResolveWikiTitle(npcEntries[i].WikiCandidate ?? npcEntries[i].TrackNpc, wikiNameMap, noPageSet) ?? string.Empty;
            }
            additionalNpcs = extraNpcs;
            additionalNpcWikis = extraWikis;
        }

        var zoneId = DisambiguateMultiPartZone(rawZone, rawText, targetNpc, baseZoneId);
        string cleanZoneName = string.IsNullOrWhiteSpace(zoneId.CanonicalName) ? rawZone : zoneId.CanonicalName;

        return new EpicStepTarget(
            Id: $"{clsCode}-{stepNum}",
            ClassCode: clsCode,
            ClassName: clsName,
            ZoneName: cleanZoneName,
            CanonicalZoneKey: zoneId.BaseZoneKey,
            IsRaid: isRaid,
            StepNumber: stepNum,
            TargetNpc: targetNpc,
            TargetKind: kind,
            Items: items,
            Summary: cleanText,
            Note: note,
            CoordsText: coords,
            SayPhrases: sayPhrases,
            NpcWikiTitle: npcWiki,
            ItemWikiTitles: itemWikis,
            AdditionalNpcs: additionalNpcs,
            AdditionalNpcWikiTitles: additionalNpcWikis);
    }

    private static string? ResolveWikiTitle(string rawName, Dictionary<string, string> wikiMap, HashSet<string> noPage)
    {
        if (string.IsNullOrWhiteSpace(rawName)) return null;
        string trimmed = rawName.Trim();
        if (noPage.Contains(trimmed.ToLowerInvariant()))
            return null;
        if (wikiMap.TryGetValue(trimmed, out string? mapped))
            return mapped;
        return trimmed;
    }

    private static string CleanMarkup(string raw)
    {
        string s = NpcBracketRegex().Replace(raw, m => m.Groups[1].Value.Split('|')[0].Trim());
        s = ItemBraceRegex().Replace(s, m => m.Groups[1].Value.Split('|')[0].Trim());
        return CleanHtml(s);
    }

    private static string CleanHtml(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;
        string noTags = HtmlTagRegex().Replace(raw, string.Empty);
        return WebUtility.HtmlDecode(noTags).Trim();
    }

    private static bool IsTruthy(object? v) => v switch
    {
        bool b => b,
        double d => d != 0,
        string s => s.Length > 0 && s != "0",
        _ => v is not null,
    };

    private static Dictionary<string, string> ParseClassesMap(string script)
    {
        var fallback = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["BRD"] = "Bard", ["BST"] = "Beastlord", ["BER"] = "Berserker", ["CLR"] = "Cleric",
            ["DRU"] = "Druid", ["ENC"] = "Enchanter", ["MAG"] = "Magician", ["MNK"] = "Monk",
            ["NEC"] = "Necromancer", ["PAL"] = "Paladin", ["RNG"] = "Ranger", ["ROG"] = "Rogue",
            ["SHD"] = "Shadow Knight", ["SHM"] = "Shaman", ["WAR"] = "Warrior", ["WIZ"] = "Wizard",
        };
        int idx = script.IndexOf("CLASSES={", StringComparison.Ordinal);
        if (idx < 0) return fallback;
        int objStart = script.IndexOf('{', idx);
        string objSrc = ExtractBalanced(script, objStart, '{', '}');
        if (string.IsNullOrEmpty(objSrc)) return fallback;

        var reader = new JsValueReader(objSrc);
        if (reader.ReadValue() is not Dictionary<string, object?> dict)
            return fallback;

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in dict)
        {
            if (v is List<object?> arr && arr.Count > 0 && arr[0]?.ToString() is string name)
                result[k] = name;
        }
        return result.Count > 0 ? result : fallback;
    }

    private static Dictionary<string, string> ParseStringMap(string script, string marker)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int idx = script.IndexOf(marker, StringComparison.Ordinal);
        if (idx < 0) return map;
        int objStart = script.IndexOf('{', idx + marker.Length);
        if (objStart < 0) return map;
        string objSrc = ExtractBalanced(script, objStart, '{', '}');
        if (string.IsNullOrEmpty(objSrc)) return map;

        var reader = new JsValueReader(objSrc);
        if (reader.ReadValue() is Dictionary<string, object?> dict)
        {
            foreach (var (k, v) in dict)
            {
                if (v is string s && !string.IsNullOrEmpty(s))
                    map[k] = s;
            }
        }
        return map;
    }

    private static HashSet<string> ParseNoPageSet(string script)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int idx = script.IndexOf("NO_PAGE=new Set(", StringComparison.Ordinal);
        if (idx < 0) return set;
        int arrStart = script.IndexOf('[', idx);
        if (arrStart < 0) return set;
        string arrSrc = ExtractBalanced(script, arrStart, '[', ']');
        if (string.IsNullOrEmpty(arrSrc)) return set;

        var reader = new JsValueReader(arrSrc);
        if (reader.ReadValue() is List<object?> list)
        {
            foreach (var item in list)
            {
                if (item is string s && !string.IsNullOrEmpty(s))
                    set.Add(s);
            }
        }
        return set;
    }

    private static string? ExtractSharedBody(string script)
    {
        int fnIdx = script.IndexOf("function shared(", StringComparison.Ordinal);
        if (fnIdx < 0) return null;
        int retIdx = script.IndexOf("return[", fnIdx, StringComparison.Ordinal);
        if (retIdx < 0) retIdx = script.IndexOf("return [", fnIdx, StringComparison.Ordinal);
        if (retIdx < 0) return null;
        int arrStart = script.IndexOf('[', retIdx);
        string arr = ExtractBalanced(script, arrStart, '[', ']');
        if (arr.Length < 2) return null;
        return arr[1..^1]; // strip outer [ ] so ...shared(...) expands directly inside parent array
    }

    private static string ExpandSharedForClass(string sharedInner, bool isRanger)
    {
        // Replace ternary expressions used in shared(e) outside quotes/comments:
        // a?52:57, a?"What action should I take?":"I will take action", n:a?"...":"...", etc.
        var sb = new StringBuilder(sharedInner.Length);
        char quote = '\0';
        int i = 0;
        while (i < sharedInner.Length)
        {
            char c = sharedInner[i];
            if (quote != '\0')
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < sharedInner.Length)
                {
                    sb.Append(sharedInner[i + 1]);
                    i += 2;
                    continue;
                }
                if (c == quote) quote = '\0';
                i++;
                continue;
            }
            if (c == '/' && i + 1 < sharedInner.Length && sharedInner[i + 1] == '/')
            {
                int nl = sharedInner.IndexOf('\n', i + 2);
                int end = nl >= 0 ? nl + 1 : sharedInner.Length;
                sb.Append(sharedInner, i, end - i);
                i = end;
                continue;
            }
            if (c == '/' && i + 1 < sharedInner.Length && sharedInner[i + 1] == '*')
            {
                int close = sharedInner.IndexOf("*/", i + 2, StringComparison.Ordinal);
                int end = close >= 0 ? close + 2 : sharedInner.Length;
                sb.Append(sharedInner, i, end - i);
                i = end;
                continue;
            }
            if (c is '"' or '\'')
            {
                quote = c;
                sb.Append(c);
                i++;
                continue;
            }
            if (i + 2 < sharedInner.Length &&
                c == 'a' &&
                sharedInner[i + 1] == '?' &&
                (i == 0 || (!char.IsLetterOrDigit(sharedInner[i - 1]) && sharedInner[i - 1] != '_')))
            {
                int trueStart = i + 2;
                int colonIdx = FindTopLevelColon(sharedInner, trueStart);
                if (colonIdx > trueStart)
                {
                    int falseEnd = FindExprEnd(sharedInner, colonIdx + 1);
                    string chosen = isRanger
                        ? sharedInner[trueStart..colonIdx]
                        : sharedInner[(colonIdx + 1)..falseEnd];
                    sb.Append(chosen);
                    i = falseEnd;
                    continue;
                }
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    private static int FindTopLevelColon(string s, int start)
    {
        int depth = 0;
        char quote = '\0';
        for (int i = start; i < s.Length; i++)
        {
            char c = s[i];
            if (quote != '\0')
            {
                if (c == '\\') { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c is '"' or '\'') { quote = c; continue; }
            if (c is '[' or '{' or '(') depth++;
            else if (c is ']' or '}' or ')') depth--;
            else if (c == ':' && depth == 0) return i;
        }
        return -1;
    }

    private static int FindExprEnd(string s, int start)
    {
        int depth = 0;
        char quote = '\0';
        for (int i = start; i < s.Length; i++)
        {
            char c = s[i];
            if (quote != '\0')
            {
                if (c == '\\') { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c is '"' or '\'') { quote = c; continue; }
            if (c is '[' or '{' or '(') depth++;
            else if (c is ']' or '}' or ')')
            {
                if (depth == 0) return i;
                depth--;
            }
            else if (c == ',' && depth == 0) return i;
        }
        return s.Length;
    }

    private static string ExtractBalanced(string s, int startIdx, char open, char close)
    {
        int depth = 0;
        char quote = '\0';
        for (int i = startIdx; i < s.Length; i++)
        {
            char c = s[i];
            if (quote != '\0')
            {
                if (c == '\\') { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c is '"' or '\'') { quote = c; continue; }
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '/')
            {
                int nl = s.IndexOf('\n', i + 2);
                if (nl < 0) break;
                i = nl;
                continue;
            }
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
            {
                int commentEnd = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (commentEnd < 0) break;
                i = commentEnd + 1;
                continue;
            }
            if (c == open) depth++;
            else if (c == close)
            {
                depth--;
                if (depth == 0)
                    return s[startIdx..(i + 1)];
            }
        }
        return string.Empty;
    }

    private sealed class JsValueReader(string src)
    {
        private int _pos;

        public object? ReadValue()
        {
            SkipWs();
            if (_pos >= src.Length) return null;
            char c = src[_pos];
            return c switch
            {
                '{' => ReadObject(),
                '[' => ReadArray(),
                '"' or '\'' => ReadString(),
                _ => ReadPrimitiveOrIdent(),
            };
        }

        private Dictionary<string, object?> ReadObject()
        {
            var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
            _pos++; // '{'
            while (_pos < src.Length)
            {
                SkipWs();
                if (_pos >= src.Length) break;
                if (src[_pos] == '}') { _pos++; break; }
                int before = _pos;
                string key = src[_pos] is '"' or '\'' ? ReadString() : ReadKeyIdent();
                SkipWs();
                if (_pos < src.Length && src[_pos] == ':') _pos++;
                object? val = ReadValue();
                if (!string.IsNullOrEmpty(key))
                    dict[key] = val;
                SkipWs();
                if (_pos < src.Length && src[_pos] == ',') _pos++;
                else if (_pos == before) _pos++;
            }
            return dict;
        }

        private List<object?> ReadArray()
        {
            var list = new List<object?>();
            _pos++; // '['
            while (_pos < src.Length)
            {
                SkipWs();
                if (_pos >= src.Length) break;
                if (src[_pos] == ']') { _pos++; break; }
                if (src[_pos] == ',') { _pos++; list.Add(null); continue; }
                int before = _pos;
                list.Add(ReadValue());
                SkipWs();
                if (_pos < src.Length && src[_pos] == ',') _pos++;
                else if (_pos == before) _pos++;
            }
            return list;
        }

        private string ReadString()
        {
            char quote = src[_pos++];
            var sb = new StringBuilder();
            while (_pos < src.Length)
            {
                char c = src[_pos++];
                if (c == quote) break;
                if (c == '\\' && _pos < src.Length)
                {
                    char esc = src[_pos++];
                    switch (esc)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case '\\': sb.Append('\\'); break;
                        case '"': sb.Append('"'); break;
                        case '\'': sb.Append('\''); break;
                        case 'u' when _pos + 4 <= src.Length:
                            if (int.TryParse(src.AsSpan(_pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                            {
                                sb.Append((char)code);
                                _pos += 4;
                            }
                            break;
                        default: sb.Append(esc); break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private string ReadKeyIdent()
        {
            int start = _pos;
            while (_pos < src.Length && src[_pos] != ':' && !char.IsWhiteSpace(src[_pos]))
                _pos++;
            return src[start.._pos];
        }

        private object? ReadPrimitiveOrIdent()
        {
            int start = _pos;
            while (_pos < src.Length && src[_pos] is not ',' and not ']' and not '}' and not ':')
                _pos++;
            string token = src[start.._pos].Trim();
            if (token == "true" || token == "!0") return true;
            if (token == "false" || token == "!1") return false;
            if (token is "null" or "undefined" or "void 0") return null;
            if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                return d;
            return token;
        }

        private void SkipWs()
        {
            while (_pos < src.Length)
            {
                char c = src[_pos];
                if (char.IsWhiteSpace(c))
                {
                    _pos++;
                    continue;
                }
                if (c == '/' && _pos + 1 < src.Length)
                {
                    if (src[_pos + 1] == '/')
                    {
                        int nl = src.IndexOf('\n', _pos + 2);
                        _pos = nl >= 0 ? nl + 1 : src.Length;
                        continue;
                    }
                    if (src[_pos + 1] == '*')
                    {
                        int close = src.IndexOf("*/", _pos + 2, StringComparison.Ordinal);
                        _pos = close >= 0 ? close + 2 : src.Length;
                        continue;
                    }
                }
                break;
            }
        }
    }
}
