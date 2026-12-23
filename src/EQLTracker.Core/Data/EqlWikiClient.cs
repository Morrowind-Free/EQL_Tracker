using System.Buffers;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using EQLTracker.Core.Tracking;

namespace EQLTracker.Core.Data;

/// <summary>
/// Official MediaWiki & EQLClientData API client for https://eqlwiki.com/api.php
/// and strict URL allowlist builder for clickable Wiki links.
/// </summary>
public sealed partial class EqlWikiClient
{
    public const string WikiOrigin = "https://eqlwiki.com";
    public const string ApiEndpoint = "https://eqlwiki.com/api.php";
    internal const int MaxHttpResponseBytes = 10 * 1024 * 1024;

    [GeneratedRegex(@"\[\[([^\]|]+)(?:\|([^\]]+))?\]\]")]
    private static partial Regex WikiLinkRegex();

    [GeneratedRegex(@"\{\{:([^}|]+?)(?:\|[^}]*)?\}\}")]
    private static partial Regex ItemTemplateLinkRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"\b(?:placeholders?|ph)\b", RegexOptions.IgnoreCase)]
    private static partial Regex PhKeywordRegex();

    [GeneratedRegex(@"\{\{Loc\|([^}]*)\}\}", RegexOptions.IgnoreCase)]
    private static partial Regex LocTemplateRegex();

    [GeneratedRegex(@"\{\{[^{}]*\}\}")]
    private static partial Regex AnyTemplateRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpaceRegex();

    public static string BuildWikiUrl(string? titleOrSearch)
    {
        if (string.IsNullOrWhiteSpace(titleOrSearch))
            return WikiOrigin + "/";

        string clean = titleOrSearch.Trim().TrimStart('#', '*').Trim();
        if (clean.Length == 0)
            return WikiOrigin + "/";
        clean = clean.Replace(' ', '_');
        return $"{WikiOrigin}/index.php?title=Special:Search&go=Go&search={Uri.EscapeDataString(clean)}";
    }

    public static string BuildDirectPageUrl(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return WikiOrigin + "/";
        string slug = title.Trim().Replace(' ', '_');
        return $"{WikiOrigin}/{Uri.EscapeDataString(slug)}";
    }

    public static bool IsAllowedWikiUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        return uri.Scheme == Uri.UriSchemeHttps &&
               uri.IsDefaultPort &&
               string.IsNullOrEmpty(uri.UserInfo) &&
               string.Equals(uri.Host, "eqlwiki.com", StringComparison.OrdinalIgnoreCase);
    }

    internal static async Task<string> ReadBoundedStringAsync(HttpResponseMessage resp, int maxBytes, CancellationToken ct)
    {
        if (resp.Content.Headers.ContentLength is long len && len > maxBytes)
            throw new InvalidDataException($"HTTP response exceeded {maxBytes} bytes ({len}).");

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        int initialCapacity = resp.Content.Headers.ContentLength is long cl && cl > 0 && cl <= maxBytes ? (int)cl : 0;
        using var ms = initialCapacity > 0 ? new MemoryStream(initialCapacity) : new MemoryStream();
        byte[] buffer = ArrayPool<byte>.Shared.Rent(16384);
        int total = 0;
        try
        {
            while (true)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
                if (read <= 0) break;
                total += read;
                if (total > maxBytes)
                    throw new InvalidDataException($"HTTP response exceeded {maxBytes} bytes.");
                ms.Write(buffer, 0, read);
            }
            return System.Text.Encoding.UTF8.GetString(ms.GetBuffer(), 0, total);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public static async Task<IReadOnlyDictionary<(string NpcFolded, string ItemFolded), DropInstanceType>> FetchZoneDropsAsync(
        HttpClient http,
        string wikiZoneTitle,
        CancellationToken ct)
    {
        var map = new Dictionary<(string, string), DropInstanceType>();
        if (string.IsNullOrWhiteSpace(wikiZoneTitle))
            return map;

        bool first = true;
        foreach (var (instanceParam, instanceType) in new[] { ("normal", DropInstanceType.Normal), ("raid", DropInstanceType.Raid) })
        {
            if (!first)
                await Task.Delay(250, ct).ConfigureAwait(false);
            first = false;
            int offset = 0;
            for (int page = 0; page < 4; page++)
            {
                if (page > 0)
                    await Task.Delay(250, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                string offsetPart = offset > 0 ? $"&offset={offset}" : string.Empty;
                string url = $"{ApiEndpoint}?action=eqldrops&zone={Uri.EscapeDataString(wikiZoneTitle)}&instance={instanceParam}&limit=500{offsetPart}&format=json";
                try
                {
                    using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode) break;
                    string json = await ReadBoundedStringAsync(resp, MaxHttpResponseBytes, ct).ConfigureAwait(false);
                    int rowCount = ParseEqlDropsJson(json, instanceType, map);
                    if (rowCount < 500) break;
                    offset += rowCount;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch { break; }
            }
        }

        return map;
    }

    public static int ParseEqlDropsJson(
        string json,
        DropInstanceType fallbackType,
        IDictionary<(string NpcFolded, string ItemFolded), DropInstanceType> target)
    {
        int count = 0;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("eqldrops", out var dropsEl) ||
                !dropsEl.TryGetProperty("rows", out var rowsEl) ||
                rowsEl.ValueKind != JsonValueKind.Array)
            {
                return 0;
            }

            foreach (var row in rowsEl.EnumerateArray())
            {
                count++;
                string npc = row.TryGetProperty("npc", out var nEl) ? (nEl.GetString() ?? string.Empty) : string.Empty;
                string item = row.TryGetProperty("item", out var iEl) ? (iEl.GetString() ?? string.Empty) : string.Empty;
                string inst = row.TryGetProperty("instance", out var inEl) ? (inEl.GetString() ?? string.Empty) : string.Empty;

                if (string.IsNullOrWhiteSpace(npc) || string.IsNullOrWhiteSpace(item))
                    continue;

                var type = inst.Equals("raid", StringComparison.OrdinalIgnoreCase)
                    ? DropInstanceType.Raid
                    : (inst.Equals("normal", StringComparison.OrdinalIgnoreCase) ? DropInstanceType.Normal : fallbackType);

                var key = (NameMatcher.FoldName(npc), NameMatcher.FoldName(item));
                if (!target.TryGetValue(key, out var existing) ||
                    existing == DropInstanceType.Unknown ||
                    (existing == DropInstanceType.Normal && type == DropInstanceType.Raid))
                {
                    target[key] = type;
                }
            }
        }
        catch
        {
            // Ignore malformed JSON
        }
        return count;
    }

    public static async Task<IReadOnlyList<WikiEntitySummary>> FetchSummariesBatchAsync(
        HttpClient http,
        IReadOnlyList<string> titles,
        CancellationToken ct)
    {
        var results = new List<WikiEntitySummary>();
        if (titles.Count == 0) return results;

        // MediaWiki allows up to 50 titles per query; cap both count (<=40) and escaped URL length (<=1500) to avoid HTTP 414
        const int maxTitlesPerBatch = 40;
        const int maxEscapedQueryChars = 1500;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var uniqueTitles = new List<string>(titles.Count);
        foreach (string raw in titles)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string t = raw.Trim();
            if (seen.Add(t))
                uniqueTitles.Add(t);
        }

        int idx = 0;
        bool firstBatch = true;
        while (idx < uniqueTitles.Count)
        {
            if (!firstBatch)
                await Task.Delay(250, ct).ConfigureAwait(false);
            firstBatch = false;
            ct.ThrowIfCancellationRequested();

            var chunk = new List<string>(Math.Min(maxTitlesPerBatch, uniqueTitles.Count - idx));
            int escapedLen = 0;
            while (idx < uniqueTitles.Count && chunk.Count < maxTitlesPerBatch)
            {
                string candidate = uniqueTitles[idx];
                int candEscapedLen = Uri.EscapeDataString(candidate).Length;
                int extra = (chunk.Count > 0 ? 3 : 0) + candEscapedLen; // "%7C" is 3 chars
                if (chunk.Count > 0 && escapedLen + extra > maxEscapedQueryChars)
                    break;
                chunk.Add(candidate);
                escapedLen += extra;
                idx++;
            }

            string joined = string.Join("|", chunk);
            string url = $"{ApiEndpoint}?action=query&prop=revisions&titles={Uri.EscapeDataString(joined)}&rvprop=content|timestamp&rvslots=main&redirects=1&format=json&formatversion=2";
            try
            {
                using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;
                string json = await ReadBoundedStringAsync(resp, MaxHttpResponseBytes, ct).ConfigureAwait(false);
                results.AddRange(ParseQueryRevisionsJson(json));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { /* Ignore single batch failure */ }
        }

        return results;
    }

    public static IReadOnlyList<WikiEntitySummary> ParseQueryRevisionsJson(string json)
    {
        var list = new List<WikiEntitySummary>();
        if (string.IsNullOrWhiteSpace(json)) return list;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("query", out var qEl) ||
                !qEl.TryGetProperty("pages", out var pagesEl) ||
                pagesEl.ValueKind != JsonValueKind.Array)
            {
                return list;
            }

            var aliasesByTarget = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            void AddAliasMap(string propertyName)
            {
                if (!qEl.TryGetProperty(propertyName, out var arr) || arr.ValueKind != JsonValueKind.Array)
                    return;
                foreach (var item in arr.EnumerateArray())
                {
                    string from = item.TryGetProperty("from", out var fEl) ? (fEl.GetString() ?? string.Empty) : string.Empty;
                    string to = item.TryGetProperty("to", out var toEl) ? (toEl.GetString() ?? string.Empty) : string.Empty;
                    if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to))
                        continue;
                    if (!aliasesByTarget.TryGetValue(to, out var aliasList))
                    {
                        aliasList = [];
                        aliasesByTarget[to] = aliasList;
                    }
                    aliasList.Add(from);
                    if (aliasesByTarget.TryGetValue(from, out var chained))
                        aliasList.AddRange(chained);
                }
            }
            AddAliasMap("normalized");
            AddAliasMap("redirects");

            foreach (var page in pagesEl.EnumerateArray())
            {
                if (page.TryGetProperty("missing", out var mEl) && mEl.ValueKind == JsonValueKind.True)
                    continue;

                string title = page.TryGetProperty("title", out var tEl) ? (tEl.GetString() ?? string.Empty) : string.Empty;
                if (string.IsNullOrEmpty(title)) continue;

                if (!page.TryGetProperty("revisions", out var revArr) ||
                    revArr.ValueKind != JsonValueKind.Array ||
                    revArr.GetArrayLength() == 0)
                {
                    continue;
                }

                var rev0 = revArr[0];
                DateTimeOffset touched = DateTimeOffset.UtcNow;
                if (rev0.TryGetProperty("timestamp", out var tsEl) &&
                    DateTimeOffset.TryParse(tsEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsedTs))
                {
                    touched = parsedTs;
                }

                string content = string.Empty;
                if (rev0.TryGetProperty("slots", out var slotsEl) &&
                    slotsEl.TryGetProperty("main", out var mainEl) &&
                    mainEl.TryGetProperty("content", out var cEl))
                {
                    content = cEl.GetString() ?? string.Empty;
                }

                if (string.IsNullOrEmpty(content)) continue;

                var parsed = ParseWikitextEntity(title, content, touched);
                if (parsed is not null)
                {
                    var aliasSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (!string.Equals(parsed.Title, title, StringComparison.OrdinalIgnoreCase))
                        aliasSet.Add(title);
                    if (aliasesByTarget.TryGetValue(title, out var mapped))
                    {
                        foreach (string a in mapped)
                        {
                            if (!string.Equals(a, parsed.Title, StringComparison.OrdinalIgnoreCase))
                                aliasSet.Add(a);
                        }
                    }
                    if (aliasSet.Count > 0)
                        parsed = parsed with { Aliases = [.. aliasSet] };
                    list.Add(parsed);
                }
            }
        }
        catch
        {
            // Ignore malformed response
        }

        return list;
    }

    public static WikiEntitySummary? ParseWikitextEntity(string title, string wikitext, DateTimeOffset touchedUtc)
    {
        if (string.IsNullOrWhiteSpace(wikitext))
            return null;

        if (wikitext.Contains("{{Itempage", StringComparison.OrdinalIgnoreCase))
            return ParseItemTemplate(title, wikitext, touchedUtc);

        if (wikitext.Contains("{{Namedmobpage", StringComparison.OrdinalIgnoreCase) ||
            wikitext.Contains("{{Mobpage", StringComparison.OrdinalIgnoreCase))
            return ParseNpcTemplate(title, wikitext, touchedUtc);

        return null;
    }

    private static WikiEntitySummary ParseNpcTemplate(string title, string wikitext, DateTimeOffset touched)
    {
        var fields = ExtractTemplateFields(wikitext, "{{Namedmobpage", "{{Mobpage");
        string name = CleanWikiMarkup(GetField(fields, "name", title));
        if (string.IsNullOrEmpty(name)) name = title;
        string level = CleanWikiMarkup(GetField(fields, "level"));
        string race = CleanWikiMarkup(GetField(fields, "race"));
        string cls = CleanWikiMarkup(GetField(fields, "class"));
        string hp = CleanWikiMarkup(GetField(fields, "HP"));
        string zone = CleanWikiMarkup(GetField(fields, "zone"));
        string loc = CleanWikiMarkup(GetField(fields, "location"));
        string special = CleanWikiMarkup(GetField(fields, "special"));
        string respawn = CleanWikiMarkup(GetField(fields, "respawn_time"));
        var (phNpcs, phNote) = ExtractPlaceholderInfo(fields, name);

        var summaryLines = new List<string>();
        if (!string.IsNullOrEmpty(race) || !string.IsNullOrEmpty(cls))
            summaryLines.Add(string.Join(" · ", new[] { race, cls }.Where(s => !string.IsNullOrEmpty(s))));
        if (!string.IsNullOrEmpty(zone))
            summaryLines.Add($"Zone: {zone}" + (string.IsNullOrEmpty(loc) ? string.Empty : $" ({loc})"));
        if (!string.IsNullOrEmpty(respawn))
            summaryLines.Add($"Respawn: {respawn}");
        if (!string.IsNullOrEmpty(special))
            summaryLines.Add($"Special: {special}");

        var drops = ExtractBulletWikiLinks(fields, wikitext);
        return new WikiEntitySummary(
            Title: name,
            Kind: WikiEntityKind.Npc,
            SummaryLines: summaryLines,
            LevelText: string.IsNullOrEmpty(level) ? string.Empty : $"Lv{level}",
            HpText: string.IsNullOrEmpty(hp) ? string.Empty : $"HP {hp}",
            ZoneText: zone,
            LocationText: loc,
            SpecialText: special,
            NotableDrops: drops,
            WikiUrl: BuildDirectPageUrl(title),
            TouchedUtc: touched,
            RespawnText: respawn,
            PlaceholderNpcs: phNpcs.Count > 0 ? phNpcs : null,
            PlaceholderNote: phNote);
    }

    private static WikiEntitySummary ParseItemTemplate(string title, string wikitext, DateTimeOffset touched)
    {
        var fields = ExtractTemplateFields(wikitext, "{{Itempage");
        string itemName = CleanWikiMarkup(GetField(fields, "itemname", title));
        if (string.IsNullOrEmpty(itemName)) itemName = title;
        string statsBlock = GetField(fields, "statsblock");
        string dropsFrom = CleanWikiMarkup(GetField(fields, "dropsfrom"));

        var lines = new List<string>();
        if (!string.IsNullOrEmpty(statsBlock))
        {
            string normalized = statsBlock.Replace("<br>", "\n", StringComparison.OrdinalIgnoreCase)
                                          .Replace("<br/>", "\n", StringComparison.OrdinalIgnoreCase)
                                          .Replace("<br />", "\n", StringComparison.OrdinalIgnoreCase);
            foreach (string rawLine in normalized.Split('\n'))
            {
                string clean = CleanWikiMarkup(rawLine);
                if (!string.IsNullOrEmpty(clean))
                    lines.Add(clean);
            }
        }

        var drops = new List<string>();
        foreach (Match m in WikiLinkRegex().Matches(GetField(fields, "dropsfrom")))
        {
            string target = (m.Groups[2].Success ? m.Groups[2].Value : m.Groups[1].Value).Trim();
            if (!string.IsNullOrEmpty(target) && !drops.Contains(target, StringComparer.OrdinalIgnoreCase))
                drops.Add(target);
        }

        return new WikiEntitySummary(
            Title: itemName,
            Kind: WikiEntityKind.Item,
            SummaryLines: lines,
            LevelText: string.Empty,
            HpText: string.Empty,
            ZoneText: dropsFrom,
            LocationText: string.Empty,
            SpecialText: string.Empty,
            NotableDrops: drops,
            WikiUrl: BuildDirectPageUrl(title),
            TouchedUtc: touched);
    }

    private static Dictionary<string, string> ExtractTemplateFields(string wikitext, params string[] templateMarkers)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int startIdx = -1;
        foreach (string marker in templateMarkers)
        {
            int idx = wikitext.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0 && (startIdx < 0 || idx < startIdx))
                startIdx = idx;
        }
        if (startIdx < 0) return dict;

        // Walk brace/link depth starting at the target template; parse "|key=" at depth 1 outside [[...]] and stop when depth hits 0
        int depth = 0;
        int linkDepth = 0;
        string? currentKey = null;
        var currentVal = new System.Text.StringBuilder();

        void Flush()
        {
            if (currentKey is not null)
                dict[currentKey] = currentVal.ToString().Trim();
            currentKey = null;
            currentVal.Clear();
        }

        for (int i = startIdx; i < wikitext.Length; i++)
        {
            char c = wikitext[i];
            if (c == '{' && i + 1 < wikitext.Length && wikitext[i + 1] == '{')
            {
                if (depth >= 1 && currentKey is not null)
                    currentVal.Append("{{");
                depth++;
                i++;
                continue;
            }
            if (c == '}' && i + 1 < wikitext.Length && wikitext[i + 1] == '}')
            {
                depth--;
                i++;
                if (depth <= 0)
                {
                    Flush();
                    break;
                }
                if (currentKey is not null)
                    currentVal.Append("}}");
                continue;
            }
            if (c == '[' && i + 1 < wikitext.Length && wikitext[i + 1] == '[')
            {
                linkDepth++;
                if (currentKey is not null) currentVal.Append("[[");
                i++;
                continue;
            }
            if (c == ']' && i + 1 < wikitext.Length && wikitext[i + 1] == ']')
            {
                if (linkDepth > 0) linkDepth--;
                if (currentKey is not null) currentVal.Append("]]");
                i++;
                continue;
            }

            if (depth == 1 && linkDepth == 0 && c == '|')
            {
                int scan = i + 1;
                int eqPos = -1;
                while (scan < wikitext.Length)
                {
                    char sc = wikitext[scan];
                    if (sc == '=')
                    {
                        eqPos = scan;
                        break;
                    }
                    if (sc is '\n' or '\r' or '|' or '{' or '}' or '[' or ']')
                        break;
                    scan++;
                }

                if (eqPos > i + 1)
                {
                    string keyCand = wikitext[(i + 1)..eqPos].Trim();
                    if (keyCand.Length > 0)
                    {
                        Flush();
                        currentKey = keyCand;
                        i = eqPos;
                        continue;
                    }
                }
            }

            if (currentKey is not null)
                currentVal.Append(c);
        }
        Flush();
        return dict;
    }

    private static string GetField(IReadOnlyDictionary<string, string> fields, string key, string fallback = "") =>
        fields.TryGetValue(key, out string? val) && !string.IsNullOrWhiteSpace(val) ? val.Trim() : fallback;

    private static IReadOnlyList<string> ExtractBulletWikiLinks(IReadOnlyDictionary<string, string> fields, string wikitext)
    {
        var list = new List<string>();
        var sections = new List<string>(3);
        string knownLoot = GetField(fields, "known_loot");
        if (!string.IsNullOrEmpty(knownLoot)) sections.Add(knownLoot);
        string dropsField = GetField(fields, "drops");
        if (!string.IsNullOrEmpty(dropsField)) sections.Add(dropsField);

        int idx = wikitext.IndexOf("== Drops", StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
            sections.Add(wikitext[idx..Math.Min(wikitext.Length, idx + 1500)]);

        foreach (string sub in sections)
        {
            foreach (Match m in ItemTemplateLinkRegex().Matches(sub))
            {
                string name = m.Groups[1].Value.Trim();
                if (!string.IsNullOrEmpty(name) && !list.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(name);
                    if (list.Count >= 12) return list;
                }
            }
            foreach (Match m in WikiLinkRegex().Matches(sub))
            {
                string name = (m.Groups[2].Success ? m.Groups[2].Value : m.Groups[1].Value).Trim();
                if (!string.IsNullOrEmpty(name) &&
                    !name.StartsWith("File:", StringComparison.OrdinalIgnoreCase) &&
                    !name.StartsWith("Category:", StringComparison.OrdinalIgnoreCase) &&
                    !list.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(name);
                    if (list.Count >= 12) return list;
                }
            }
        }
        return list;
    }

    private static (IReadOnlyList<string> Npcs, string Note) ExtractPlaceholderInfo(
        IReadOnlyDictionary<string, string> fields,
        string npcName)
    {
        string raw = string.Join("\n", new[]
        {
            GetField(fields, "description"),
            GetField(fields, "notes"),
            GetField(fields, "spawn_info"),
        }.Where(s => !string.IsNullOrWhiteSpace(s)));

        if (string.IsNullOrWhiteSpace(raw) || !PhKeywordRegex().IsMatch(raw))
            return ([], string.Empty);

        var npcs = new List<string>();
        var noteParts = new List<string>();
        string selfFolded = NameMatcher.FoldName(npcName);

        var lines = raw.Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n');
        bool captureFollowingBullets = false;
        foreach (string line in lines)
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                captureFollowingBullets = false;
                continue;
            }

            bool isBullet = trimmed.StartsWith('*') || trimmed.StartsWith('-');
            bool hasPh = PhKeywordRegex().IsMatch(trimmed);
            if (!hasPh && !(captureFollowingBullets && isBullet))
            {
                captureFollowingBullets = false;
                continue;
            }

            if (hasPh)
                captureFollowingBullets = trimmed.EndsWith(':') || trimmed.Contains("include", StringComparison.OrdinalIgnoreCase);

            foreach (Match m in WikiLinkRegex().Matches(trimmed))
            {
                string candidateRaw = (m.Groups[2].Success ? m.Groups[2].Value : m.Groups[1].Value).Trim();
                if (string.IsNullOrEmpty(candidateRaw) ||
                    candidateRaw.StartsWith("File:", StringComparison.OrdinalIgnoreCase) ||
                    candidateRaw.StartsWith("Category:", StringComparison.OrdinalIgnoreCase) ||
                    ZoneAliasRegistry.TryResolveByText(candidateRaw, out _))
                {
                    continue;
                }

                string cleanNpc = NpcNameSanitizer.CleanSingleTrackLabel(candidateRaw);
                if (cleanNpc.Length < 3 || NameMatcher.FoldName(cleanNpc) == selfFolded)
                    continue;

                if (!npcs.Contains(cleanNpc, StringComparer.OrdinalIgnoreCase))
                    npcs.Add(cleanNpc);
            }

            if (noteParts.Count < 3)
            {
                string cleanedLine = CleanWikiMarkup(trimmed.TrimStart('*', '-').Trim());
                if (!string.IsNullOrEmpty(cleanedLine))
                    noteParts.Add(cleanedLine);
            }
        }

        string note = string.Join(" · ", noteParts);
        if (note.Length > 140)
            note = note[..139] + "…";
        return (npcs, note);
    }

    public static string CleanWikiMarkup(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        if (raw.AsSpan().IndexOfAny("{[<&'\t\r\n") < 0 &&
            !raw.Contains("  ", StringComparison.Ordinal) &&
            !char.IsWhiteSpace(raw[0]) &&
            !char.IsWhiteSpace(raw[^1]))
        {
            return raw;
        }
        string s = LocTemplateRegex().Replace(raw, m =>
        {
            var parts = m.Groups[1].Value.Split('|');
            for (int i = parts.Length - 1; i >= 0; i--)
            {
                string p = parts[i].Trim();
                if (!string.IsNullOrEmpty(p)) return p;
            }
            return string.Empty;
        });
        for (int pass = 0; pass < 5 && s.Contains("{{", StringComparison.Ordinal); pass++)
        {
            string next = AnyTemplateRegex().Replace(s, " ");
            if (next == s) break;
            s = next;
        }
        s = WikiLinkRegex().Replace(s, m =>
        {
            string target = m.Groups[1].Value.Trim();
            if (target.StartsWith("File:", StringComparison.OrdinalIgnoreCase) ||
                target.StartsWith("Category:", StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }
            if (!m.Groups[2].Success) return target;
            string[] parts = m.Groups[2].Value.Split('|');
            return parts[^1].Trim();
        });
        s = HtmlTagRegex().Replace(s, " ");
        s = s.Replace("'''", string.Empty, StringComparison.Ordinal)
             .Replace("''", string.Empty, StringComparison.Ordinal);
        return MultiSpaceRegex().Replace(WebUtility.HtmlDecode(s), " ").Trim();
    }
}
