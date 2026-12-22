using System.Text.RegularExpressions;

namespace EQLTracker.Core.Tracking;

/// <summary>
/// Matches spawn display/internal names with exact EQL Track semantics.
/// </summary>
public static partial class NameMatcher
{
    [GeneratedRegex(@"[,，、;；\r\n]+")]
    private static partial Regex TargetSeparatorsRegex();

    /// <summary>
    /// Lowercase, underscores as spaces, backticks/curly apostrophes normalized to ASCII ', collapsed whitespace. Trailing digits are kept.
    /// </summary>
    public static string FoldName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;

        Span<char> buf = name.Length <= 128 ? stackalloc char[128] : new char[name.Length];
        int len = 0;
        bool pendingSpace = false;

        foreach (char ch in name)
        {
            if (ch == '_' || char.IsWhiteSpace(ch))
            {
                if (len > 0)
                    pendingSpace = true;
                continue;
            }

            if (pendingSpace)
            {
                buf[len++] = ' ';
                pendingSpace = false;
            }
            char normalized = ch is '`' or '\u2019' or '\u2018' ? '\'' : char.ToLowerInvariant(ch);
            buf[len++] = normalized;
        }

        return len == 0 ? string.Empty : new string(buf[..len]);
    }

    /// <summary>
    /// Strips trailing digits and spaces from an already-folded name.
    /// </summary>
    public static string PlainFromFolded(string folded)
    {
        if (string.IsNullOrEmpty(folded)) return string.Empty;

        int end = folded.Length;
        while (end > 0 && char.IsDigit(folded[end - 1]))
            end--;
        while (end > 0 && folded[end - 1] == ' ')
            end--;

        return end == folded.Length ? folded : folded[..end];
    }

    /// <summary>
    /// FoldName with trailing digits removed (so "a_lion01" matches "a lion", while "a lioness" does not).
    /// </summary>
    public static string PlainName(string? name) => PlainFromFolded(FoldName(name));

    public static string SelectLabel(string displayName, string internalName, string nameMode) =>
        nameMode == "internal"
            ? (string.IsNullOrEmpty(internalName) ? displayName : internalName)
            : (string.IsNullOrEmpty(displayName) ? internalName : displayName);

    /// <summary>
    /// True when wanted matches either displayName or internalName.
    /// Exact FoldName always counts; if wanted has no trailing digits, PlainName also counts.
    /// </summary>
    public static bool NameMeets(string? displayName, string? internalName, string? wanted)
    {
        string folded = FoldName(wanted);
        if (folded.Length == 0) return false;

        string fd = FoldName(displayName);
        string fi = FoldName(internalName);
        if (folded == fd || folded == fi)
            return true;

        string plain = PlainFromFolded(folded);
        if (folded != plain || plain.Length == 0)
            return false;

        return plain == PlainFromFolded(fd) || plain == PlainFromFolded(fi);
    }

    public static bool NameContains(string? displayName, string? internalName, string? wanted)
    {
        string folded = FoldName(wanted);
        if (folded.Length == 0) return false;
        return FoldName(displayName).Contains(folded, StringComparison.Ordinal) ||
               FoldName(internalName).Contains(folded, StringComparison.Ordinal);
    }

    public static IReadOnlyList<string> ParseTargetInputs(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return [];
        var kept = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string part in TargetSeparatorsRegex().Split(input))
        {
            string trimmed = part.Trim();
            string folded = FoldName(trimmed);
            if (folded.Length == 0 || !seen.Add(folded))
                continue;
            kept.Add(trimmed);
        }
        return kept;
    }
}
