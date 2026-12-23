using System.Net;
using System.Text.RegularExpressions;
using EQLTracker.Core.Tracking;

namespace EQLTracker.Core.Data;

/// <summary>
/// Normalizes NPC names scraped from eqlegendstools.com and eqlwiki.com into clean
/// live-spawn-matchable labels (removing &lt;span class="mob-level"&gt;, splitting multi-mob &lt;br&gt;
/// lists, stripping trailing parenthetical metadata, and resolving [Display|Wiki] pipe syntax).
/// </summary>
public static partial class NpcNameSanitizer
{
    public readonly record struct SanitizedNpcSource(string CleanNpc, string? WikiTitle);

    [GeneratedRegex(@"<span\s+class=""mob-level""[^>]*>[\s\S]*?</span>", RegexOptions.IgnoreCase)]
    private static partial Regex MobLevelSpanRegex();

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BrTagRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    // Matches embedded "(level 16–17)", "(level 50+)", "(Lv 22)", etc. used as separators in flattened legacy text
    [GeneratedRegex(@"\s*\(\s*(?:level|lv\.?)\s*\d+[^)]*\)", RegexOptions.IgnoreCase)]
    private static partial Regex LevelParenRegex();

    // Matches embedded level annotations that act as separators between two mob names (avoiding mid-name splits like "a goblin (level 10) shaman")
    [GeneratedRegex(@"(?i:\s*\(\s*(?:level|lv\.?)\s*\d+[^)]*\))(?=\s*(?:$|[A-Z#]|(?i:a|an|the)\s+))")]
    private static partial Regex LevelSeparatorParenRegex();

    // Matches one or more trailing parenthetical annotations like "(Dark Elf Female)", "(Permafrost)", "(male)", "(Raid)"
    [GeneratedRegex(@"(?:\s*\([^)]*\))+\s*$")]
    private static partial Regex TrailingParensRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpaceRegex();

    public static IReadOnlyList<SanitizedNpcSource> SplitAndCleanBisSources(string? rawHtmlOrText, string? currentZoneName = null)
    {
        if (string.IsNullOrWhiteSpace(rawHtmlOrText))
            return [];

        // 1. Strip <span class="mob-level">...</span> before flattening HTML tags
        string work = MobLevelSpanRegex().Replace(rawHtmlOrText, "\n");
        // 2. Preserve <br> as hard mob-list boundary
        work = BrTagRegex().Replace(work, "\n");
        work = HtmlTagRegex().Replace(work, " ");
        work = WebUtility.HtmlDecode(work);

        // 3. Also split legacy flattened strings that have "(level 16–17)" separating mob names
        work = LevelSeparatorParenRegex().Replace(work, "\n");
        work = work.Replace(';', '\n').Replace('\r', '\n');

        string currentZoneFolded = NameMatcher.FoldName(currentZoneName);
        string currentBaseKey = string.Empty;
        if (!string.IsNullOrWhiteSpace(currentZoneName) && ZoneAliasRegistry.TryResolveByText(currentZoneName, out var currentZid))
        {
            currentBaseKey = currentZid.BaseZoneKey;
            currentZoneFolded = NameMatcher.FoldName(currentZid.CanonicalName);
        }
        var rawSegments = work.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        // If entries carry "ZoneA: MobA; ZoneB: MobB", prefer segments belonging to currentZoneName when present
        var parsedSegments = new List<(string ZoneFolded, string NpcText)>();
        bool hasMatchingCurrentZone = false;
        bool anySegmentHadZonePrefix = false;

        foreach (string rawSeg in rawSegments)
        {
            string seg = rawSeg.Trim().TrimStart('*', '-', '•').Trim();
            if (string.IsNullOrEmpty(seg)) continue;

            string segZoneFolded = string.Empty;
            int colon = seg.IndexOf(':');
            if (colon > 0 && colon + 1 < seg.Length)
            {
                string left = seg[..colon].Trim();
                if (!left.Equals("Quest", StringComparison.OrdinalIgnoreCase) &&
                    ZoneAliasRegistry.TryResolveByText(left, out var resolvedZone))
                {
                    anySegmentHadZonePrefix = true;
                    segZoneFolded = NameMatcher.FoldName(resolvedZone.CanonicalName);
                    bool matchesCurrent =
                        (currentBaseKey.Length > 0 && string.Equals(resolvedZone.BaseZoneKey, currentBaseKey, StringComparison.OrdinalIgnoreCase)) ||
                        (currentZoneFolded.Length > 0 &&
                         (string.Equals(resolvedZone.BaseZoneKey, currentZoneName, StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(segZoneFolded, currentZoneFolded, StringComparison.Ordinal) ||
                          string.Equals(NameMatcher.FoldName(left), currentZoneFolded, StringComparison.Ordinal)));
                    if (matchesCurrent)
                    {
                        hasMatchingCurrentZone = true;
                        segZoneFolded = currentZoneFolded;
                    }
                    seg = seg[(colon + 1)..].Trim();
                }
            }

            if (!string.IsNullOrWhiteSpace(seg))
                parsedSegments.Add((segZoneFolded, seg));
        }

        var result = new List<SanitizedNpcSource>();
        var seenFolded = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (segZoneFolded, npcText) in parsedSegments)
        {
            if (hasMatchingCurrentZone && anySegmentHadZonePrefix && segZoneFolded != currentZoneFolded)
                continue;

            string noLevel = MultiSpaceRegex().Replace(LevelParenRegex().Replace(npcText, " "), " ").Trim();
            string clean = CleanSingleTrackLabel(npcText);
            if (string.IsNullOrWhiteSpace(clean))
                continue;

            string folded = NameMatcher.FoldName(clean);
            if (folded.Length == 0 || !seenFolded.Add(folded))
                continue;

            string wikiTitle = noLevel.Contains('|') ? clean : (noLevel.Length > 0 ? noLevel : clean);
            result.Add(new SanitizedNpcSource(clean, wikiTitle));
        }

        return result;
    }

    public static string CleanSingleTrackLabel(string? rawLabel)
    {
        if (string.IsNullOrWhiteSpace(rawLabel))
            return string.Empty;

        string s = WebUtility.HtmlDecode(rawLabel).Trim();
        int pipe = s.IndexOf('|');
        if (pipe >= 0)
        {
            string left = s[..pipe].Trim();
            string right = s[(pipe + 1)..].Trim();
            return ResolveEpicBracketName(left, right).TrackNpc;
        }

        s = LevelParenRegex().Replace(s, " ");
        s = TrailingParensRegex().Replace(s, string.Empty);
        s = MultiSpaceRegex().Replace(s, " ").Trim();
        string stripped = s.TrimStart('#', '*').Trim();
        return stripped.Length > 0 ? stripped : s;
    }

    public static (string DisplayLabel, string TrackNpc, string WikiCandidate) ResolveEpicBracketName(string left, string? right)
    {
        string cleanLeft = CleanPlainFragment(left);
        if (string.IsNullOrWhiteSpace(right))
        {
            return (cleanLeft, cleanLeft, cleanLeft);
        }

        string rawRight = WebUtility.HtmlDecode(right).Trim();
        string cleanRight = CleanPlainFragment(rawRight);
        if (string.IsNullOrEmpty(cleanRight))
            return (cleanLeft, cleanLeft, rawRight);

        string baseLeft = NameMatcher.StripLeadingArticle(NameMatcher.FoldName(cleanLeft));
        string baseRight = NameMatcher.StripLeadingArticle(NameMatcher.FoldName(cleanRight));

        // When left/right refer to the same NPC (e.g. "black reaver|a black reaver" or "goblin wizard|a goblin wizard (Permafrost)"),
        // choose the cleaned right variant (preserves authentic EQ article/casing) while passing rawRight for WIKI_NAME lookup.
        string trackNpc = string.Equals(baseLeft, baseRight, StringComparison.Ordinal)
            ? cleanRight
            : cleanLeft;

        return (cleanLeft, trackNpc, rawRight);
    }

    private static string CleanPlainFragment(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string s = LevelParenRegex().Replace(WebUtility.HtmlDecode(raw), " ");
        s = TrailingParensRegex().Replace(s, string.Empty);
        return MultiSpaceRegex().Replace(s, " ").Trim();
    }
}
