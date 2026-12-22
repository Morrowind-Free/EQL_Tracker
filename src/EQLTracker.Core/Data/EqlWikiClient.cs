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

    [GeneratedRegex(@"\|([A-Za-z0-9_]+)\s*=\s*([^\n\r\|]*?)(?=\n\s*\||\n\s*\}\}|$)", RegexOptions.Singleline)]
    private static partial Regex TemplateFieldRegex();

    [GeneratedRegex(@"\[\[([^\]|]+)(?:\|([^\]]+))?\]\]")]
    private static partial Regex WikiLinkRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    public static string BuildWikiUrl(string? titleOrSearch)
    {
        if (string.IsNullOrWhiteSpace(titleOrSearch))
            return WikiOrigin + "/";

        string clean = titleOrSearch.Trim().Replace(' ', '_');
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
               string.Equals(uri.Host, "eqlwiki.com", StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<IReadOnlyDictionary<(string NpcFolded, string ItemFolded), DropInstanceType>> FetchZoneDropsAsync(
        HttpClient http,
        string wikiZoneTitle,
        CancellationToken ct)
    {
        var map = new Dictionary<(string, string), DropInstanceType>();
        if (string.IsNullOrWhiteSpace(wikiZoneTitle))
            return map;

        foreach (var (instanceParam, instanceType) in new[] { ("normal", DropInstanceType.Normal), ("raid", DropInstanceType.Raid) })
        {
            ct.ThrowIfCancellationRequested();
            string url = $"{ApiEndpoint}?action=eqldrops&zone={Uri.EscapeDataString(wikiZoneTitle)}&instance={instanceParam}&limit=500&format=json";
            try
            {
                using var resp = await http.GetAsync(url, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;
                string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                ParseEqlDropsJson(json, instanceType, map);
            }
            catch (OperationCanceledException) { throw; }
            catch { /* Ignore transient drop API failures */ }
        }

        return map;
    }

    public static void ParseEqlDropsJson(
        string json,
        DropInstanceType fallbackType,
        IDictionary<(string NpcFolded, string ItemFolded), DropInstanceType> target)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("eqldrops", out var dropsEl) ||
                !dropsEl.TryGetProperty("rows", out var rowsEl) ||
                rowsEl.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (var row in rowsEl.EnumerateArray())
            {
                string npc = row.TryGetProperty("npc", out var nEl) ? (nEl.GetString() ?? string.Empty) : string.Empty;
                string item = row.TryGetProperty("item", out var iEl) ? (iEl.GetString() ?? string.Empty) : string.Empty;
                string inst = row.TryGetProperty("instance", out var inEl) ? (inEl.GetString() ?? string.Empty) : string.Empty;

                if (string.IsNullOrWhiteSpace(npc) || string.IsNullOrWhiteSpace(item))
                    continue;

                var type = inst.Equals("raid", StringComparison.OrdinalIgnoreCase)
                    ? DropInstanceType.Raid
                    : (inst.Equals("normal", StringComparison.OrdinalIgnoreCase) ? DropInstanceType.Normal : fallbackType);

                var key = (NameMatcher.FoldName(npc), NameMatcher.FoldName(item));
                if (!target.TryGetValue(key, out var existing) || existing == DropInstanceType.Unknown)
                    target[key] = type;
            }
        }
        catch
        {
            // Ignore malformed JSON
        }
    }

    public static async Task<IReadOnlyList<WikiEntitySummary>> FetchSummariesBatchAsync(
        HttpClient http,
        IReadOnlyList<string> titles,
        CancellationToken ct)
    {
        var results = new List<WikiEntitySummary>();
        if (titles.Count == 0) return results;

        // MediaWiki allows up to 50 titles per query
        for (int i = 0; i < titles.Count; i += 50)
        {
            ct.ThrowIfCancellationRequested();
            var chunk = titles.Skip(i).Take(50).Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (chunk.Count == 0) continue;

            string joined = string.Join("|", chunk);
            string url = $"{ApiEndpoint}?action=query&prop=revisions&titles={Uri.EscapeDataString(joined)}&rvprop=content|timestamp&rvslots=main&redirects=1&format=json&formatversion=2";
            try
            {
                using var resp = await http.GetAsync(url, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;
                string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                results.AddRange(ParseQueryRevisionsJson(json));
            }
            catch (OperationCanceledException) { throw; }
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
                    list.Add(parsed);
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
        var fields = ExtractTemplateFields(wikitext);
        string name = GetField(fields, "name", title);
        string level = GetField(fields, "level");
        string race = GetField(fields, "race");
        string cls = CleanWikiMarkup(GetField(fields, "class"));
        string hp = GetField(fields, "HP");
        string zone = CleanWikiMarkup(GetField(fields, "zone"));
        string loc = CleanWikiMarkup(GetField(fields, "location"));
        string special = CleanWikiMarkup(GetField(fields, "special"));

        var summaryLines = new List<string>();
        if (!string.IsNullOrEmpty(race) || !string.IsNullOrEmpty(cls))
            summaryLines.Add(string.Join(" · ", new[] { race, cls }.Where(s => !string.IsNullOrEmpty(s))));
        if (!string.IsNullOrEmpty(zone))
            summaryLines.Add($"Zone: {zone}" + (string.IsNullOrEmpty(loc) ? string.Empty : $" ({loc})"));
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
            TouchedUtc: touched);
    }

    private static WikiEntitySummary ParseItemTemplate(string title, string wikitext, DateTimeOffset touched)
    {
        var fields = ExtractTemplateFields(wikitext);
        string itemName = GetField(fields, "itemname", title);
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

    private static Dictionary<string, string> ExtractTemplateFields(string wikitext)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Capture single-line or multi-line values before next "|key ="
        var lines = wikitext.Split('\n');
        string? currentKey = null;
        var currentVal = new List<string>();

        void Flush()
        {
            if (currentKey is not null)
                dict[currentKey] = string.Join("\n", currentVal).Trim();
        }

        foreach (string rawLine in lines)
        {
            string trimmed = rawLine.Trim();
            if (trimmed.StartsWith("}}", StringComparison.Ordinal))
            {
                Flush();
                currentKey = null;
                currentVal.Clear();
                continue;
            }

            if (trimmed.StartsWith('|'))
            {
                int eq = trimmed.IndexOf('=');
                if (eq > 1)
                {
                    Flush();
                    currentKey = trimmed[1..eq].Trim();
                    currentVal.Clear();
                    currentVal.Add(trimmed[(eq + 1)..].Trim());
                    continue;
                }
            }

            if (currentKey is not null)
                currentVal.Add(trimmed);
        }
        Flush();
        return dict;
    }

    private static string GetField(IReadOnlyDictionary<string, string> fields, string key, string fallback = "") =>
        fields.TryGetValue(key, out string? val) && !string.IsNullOrWhiteSpace(val) ? val.Trim() : fallback;

    private static IReadOnlyList<string> ExtractBulletWikiLinks(IReadOnlyDictionary<string, string> fields, string wikitext)
    {
        var list = new List<string>();
        string sub = GetField(fields, "drops");
        if (string.IsNullOrEmpty(sub))
        {
            int idx = wikitext.IndexOf("== Drops", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
                sub = wikitext[idx..Math.Min(wikitext.Length, idx + 1500)];
        }
        if (string.IsNullOrEmpty(sub)) return list;

        foreach (Match m in WikiLinkRegex().Matches(sub))
        {
            string name = (m.Groups[2].Success ? m.Groups[2].Value : m.Groups[1].Value).Trim();
            if (!string.IsNullOrEmpty(name) &&
                !name.StartsWith("File:", StringComparison.OrdinalIgnoreCase) &&
                !name.StartsWith("Category:", StringComparison.OrdinalIgnoreCase) &&
                !list.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(name);
                if (list.Count >= 10) break;
            }
        }
        return list;
    }

    private static string CleanWikiMarkup(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string s = WikiLinkRegex().Replace(raw, m => m.Groups[2].Success ? m.Groups[2].Value : m.Groups[1].Value);
        s = HtmlTagRegex().Replace(s, " ");
        s = s.Replace("'''", string.Empty, StringComparison.Ordinal)
             .Replace("''", string.Empty, StringComparison.Ordinal);
        return Regex.Replace(WebUtility.HtmlDecode(s), @"\s+", " ").Trim();
    }
}
