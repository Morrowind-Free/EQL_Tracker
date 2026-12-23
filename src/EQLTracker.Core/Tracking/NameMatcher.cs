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

        // Fast-path: return the original string without allocating when it is already folded
        if (IsAlreadyFolded(name))
            return name;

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

    private static bool IsAlreadyFolded(string name)
    {
        int n = name.Length;
        if (n == 0 || name[0] == ' ' || name[n - 1] == ' ')
            return false;

        bool prevSpace = false;
        for (int i = 0; i < n; i++)
        {
            char ch = name[i];
            if (ch == ' ')
            {
                if (prevSpace) return false;
                prevSpace = true;
                continue;
            }
            prevSpace = false;
            if (ch == '_' || ch is '`' or '\u2019' or '\u2018' || char.IsWhiteSpace(ch) || char.IsUpper(ch))
                return false;
            if (ch > '\u007F' && char.ToLowerInvariant(ch) != ch)
                return false;
        }
        return true;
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

    /// <summary>
    /// Removes leading '#' or '*' prefixes used by EQ named-mob names (e.g. "#Kahaptra_Z'Taj00", "*Stanos Herkanor").
    /// </summary>
    public static string StripLeadingHash(string folded)
    {
        if (folded.Length <= 1) return folded;
        int i = 0;
        while (i < folded.Length && (folded[i] == '#' || folded[i] == '*'))
            i++;
        while (i < folded.Length && folded[i] == ' ')
            i++;
        return i > 0 && i < folded.Length ? folded[i..] : folded;
    }

    /// <summary>
    /// Removes a leading English article ("a ", "an ", "the ") from an already-folded name
    /// when the remaining core name is at least 3 characters long.
    /// </summary>
    public static string StripLeadingArticle(string folded)
    {
        if (folded.StartsWith("the ", StringComparison.Ordinal) && folded.Length - 4 >= 3)
            return folded[4..];
        if (folded.StartsWith("an ", StringComparison.Ordinal) && folded.Length - 3 >= 3)
            return folded[3..];
        if (folded.StartsWith("a ", StringComparison.Ordinal) && folded.Length - 2 >= 3)
            return folded[2..];
        return folded;
    }

    public static string SelectLabel(string displayName, string internalName, string nameMode) =>
        nameMode == "internal"
            ? (string.IsNullOrEmpty(internalName) ? displayName : internalName)
            : (string.IsNullOrEmpty(displayName) ? internalName : displayName);

    /// <summary>
    /// True when wanted matches either displayName or internalName.
    /// Exact FoldName always counts; if wanted has no trailing digits, PlainName, '#' hash-prefix stripping,
    /// and leading-article ("a "/"an "/"the ") equivalence also count without matching partial substrings.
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

        string fdPlain = PlainFromFolded(fd);
        string fiPlain = PlainFromFolded(fi);
        string fdNoHash = StripLeadingHash(fdPlain);
        string fiNoHash = StripLeadingHash(fiPlain);
        string wantedNoHash = StripLeadingHash(plain);

        if (wantedNoHash == fdNoHash || wantedNoHash == fiNoHash)
            return true;

        string baseWanted = StripLeadingArticle(wantedNoHash);
        if (baseWanted.Length < 3)
            return false;

        return baseWanted == StripLeadingArticle(fdNoHash) ||
               baseWanted == StripLeadingArticle(fiNoHash);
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
