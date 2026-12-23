using System.Collections.Concurrent;
using System.Globalization;

namespace EQLTracker.Core.Map;

public readonly record struct EqMapLine(
    float X1, float Y1, float Z1,
    float X2, float Y2, float Z2,
    byte R, byte G, byte B);

public readonly record struct EqMapLabel(
    float X, float Y, float Z,
    byte R, byte G, byte B,
    int Size, string Text);

public sealed record EqMapData(
    string ZoneFile,
    string PackName,
    IReadOnlyList<EqMapLine> Lines,
    IReadOnlyList<EqMapLabel> Labels,
    float MinX,
    float MaxX,
    float MinY,
    float MaxY)
{
    public bool IsEmpty => Lines.Count == 0 && Labels.Count == 0;
}

/// <summary>
/// Parses EverQuest maps/*.txt files (L lines and P labels) across Default, Brewall, Good, etc.
/// </summary>
public sealed class EqMapLoader
{
    private const int MaxCachedMaps = 32;
    private readonly object _cacheLock = new();
    private readonly Dictionary<string, LinkedListNode<(string Key, EqMapData Data)>> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<(string Key, EqMapData Data)> _lru = new();

    public static IReadOnlyList<string> DiscoverPacks(string? gameDir)
    {
        var packs = new List<string> { "Default" };
        if (string.IsNullOrWhiteSpace(gameDir)) return packs;

        string mapsRoot = Path.Combine(gameDir, "maps");
        if (!Directory.Exists(mapsRoot)) return packs;

        try
        {
            var extras = new List<string>();
            foreach (string dir in Directory.EnumerateDirectories(mapsRoot))
            {
                string name = Path.GetFileName(dir);
                if (!string.IsNullOrWhiteSpace(name) &&
                    !string.Equals(name, "Default", StringComparison.OrdinalIgnoreCase))
                {
                    extras.Add(name);
                }
            }
            extras.Sort(StringComparer.OrdinalIgnoreCase);
            packs.AddRange(extras);
        }
        catch
        {
            // Ignore unreadable directories
        }
        return packs;
    }

    public bool TryGetCachedZone(string? gameDir, string packName, string zoneFile, string? fallbackZoneFile, out EqMapData data)
    {
        string chosenPack = NormalizePackName(packName);
        string cleanPrimary = SanitizeZoneToken(zoneFile);
        string cleanFallback = SanitizeZoneToken(fallbackZoneFile);
        if (string.IsNullOrWhiteSpace(gameDir) || (cleanPrimary.Length == 0 && cleanFallback.Length == 0))
        {
            data = new EqMapData(cleanPrimary, chosenPack, [], [], -500, 500, -500, 500);
            return true;
        }

        string normDir = NormalizeGameDirKey(gameDir);
        string cacheKey = $"{normDir}|{chosenPack}|{cleanPrimary}|{cleanFallback}";
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(cacheKey, out var node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                data = node.Value.Data;
                return true;
            }
        }
        data = null!;
        return false;
    }

    public EqMapData LoadZone(string? gameDir, string packName, string zoneFile) =>
        LoadZone(gameDir, packName, zoneFile, null);

    public EqMapData LoadZone(string? gameDir, string packName, string zoneFile, string? fallbackZoneFile)
    {
        string chosenPack = NormalizePackName(packName);
        string cleanPrimary = SanitizeZoneToken(zoneFile);
        string cleanFallback = SanitizeZoneToken(fallbackZoneFile);
        var candidates = BuildZoneCandidates(cleanPrimary, cleanFallback);

        if (string.IsNullOrWhiteSpace(gameDir) || candidates.Count == 0)
            return new EqMapData(cleanPrimary, chosenPack, [], [], -500, 500, -500, 500);

        string normDir = NormalizeGameDirKey(gameDir);
        string cacheKey = $"{normDir}|{chosenPack}|{cleanPrimary}|{cleanFallback}";
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(cacheKey, out var node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                return node.Value.Data;
            }
        }

        string mapsRoot;
        string packDir;
        try
        {
            mapsRoot = Path.GetFullPath(Path.Combine(normDir, "maps"));
            packDir = string.Equals(chosenPack, "Default", StringComparison.OrdinalIgnoreCase)
                ? mapsRoot
                : Path.GetFullPath(Path.Combine(mapsRoot, chosenPack));
            if (!IsPathUnderRoot(packDir, mapsRoot))
                packDir = mapsRoot;
        }
        catch
        {
            return new EqMapData(cleanPrimary, chosenPack, [], [], -500, 500, -500, 500);
        }

        string[] suffixes = ["", "_1", "_2", "_3"];
        string? resolvedZone = FindFirstMatchingZone(packDir, candidates, suffixes);
        string resolvedDir = packDir;

        if (resolvedZone is null &&
            !string.Equals(packDir, mapsRoot, StringComparison.OrdinalIgnoreCase) &&
            Directory.Exists(mapsRoot))
        {
            resolvedZone = FindFirstMatchingZone(mapsRoot, candidates, suffixes);
            if (resolvedZone is not null)
                resolvedDir = mapsRoot;
        }

        var lines = new List<EqMapLine>();
        var labels = new List<EqMapLabel>();

        if (resolvedZone is not null)
        {
            foreach (string suffix in suffixes)
            {
                string file = Path.Combine(resolvedDir, $"{resolvedZone}{suffix}.txt");
                if (!File.Exists(file)) continue;
                ParseFileInto(file, lines, labels);
            }
        }

        float minX = float.MaxValue, maxX = float.MinValue;
        float minY = float.MaxValue, maxY = float.MinValue;

        foreach (var l in lines)
        {
            if (l.X1 < minX) minX = l.X1;
            if (l.X1 > maxX) maxX = l.X1;
            if (l.X2 < minX) minX = l.X2;
            if (l.X2 > maxX) maxX = l.X2;
            if (l.Y1 < minY) minY = l.Y1;
            if (l.Y1 > maxY) maxY = l.Y1;
            if (l.Y2 < minY) minY = l.Y2;
            if (l.Y2 > maxY) maxY = l.Y2;
        }
        foreach (var p in labels)
        {
            if (p.X < minX) minX = p.X;
            if (p.X > maxX) maxX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.Y > maxY) maxY = p.Y;
        }

        if (minX > maxX || minY > maxY)
        {
            minX = -500; maxX = 500;
            minY = -500; maxY = 500;
        }

        string effectiveZone = resolvedZone ?? (cleanPrimary.Length > 0 ? cleanPrimary : cleanFallback);
        var result = new EqMapData(effectiveZone, chosenPack, lines, labels, minX, maxX, minY, maxY);
        if (!result.IsEmpty)
        {
            lock (_cacheLock)
            {
                if (_cache.TryGetValue(cacheKey, out var existing))
                {
                    _lru.Remove(existing);
                    existing.Value = (cacheKey, result);
                    _lru.AddFirst(existing);
                }
                else
                {
                    var node = _lru.AddFirst((cacheKey, result));
                    _cache[cacheKey] = node;
                    while (_lru.Count > MaxCachedMaps && _lru.Last is { } oldest)
                    {
                        _lru.RemoveLast();
                        _cache.Remove(oldest.Value.Key);
                    }
                }
            }
        }
        return result;
    }

    public static IReadOnlyList<string> BuildZoneCandidates(string? zoneFile, string? fallbackZoneFile = null)
    {
        var list = new List<string>(6);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string cand)
        {
            if (cand.Length > 0 && seen.Add(cand))
                list.Add(cand);
        }

        string primary = SanitizeZoneToken(zoneFile);
        string fallback = SanitizeZoneToken(fallbackZoneFile);

        Add(primary);
        Add(fallback);

        AddUnderscorePrefixes(primary, Add);
        AddUnderscorePrefixes(fallback, Add);

        int baseCount = list.Count;
        for (int i = 0; i < baseCount; i++)
        {
            string cand = list[i];
            if (cand.Length > 3 && cand.EndsWith("eql", StringComparison.Ordinal))
                Add(cand[..^3]);
        }

        return list;
    }

    private static void AddUnderscorePrefixes(string token, Action<string> add)
    {
        if (token.Length == 0) return;
        int idx = token.LastIndexOf('_');
        while (idx > 0)
        {
            add(token[..idx]);
            idx = token.LastIndexOf('_', idx - 1);
        }
    }

    private static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();

    private static string SanitizeZoneToken(string? zoneFile)
    {
        if (string.IsNullOrWhiteSpace(zoneFile)) return string.Empty;
        string clean = zoneFile.Trim().ToLowerInvariant();
        if (clean == "." ||
            clean.IndexOfAny(['\\', '/', ':']) >= 0 ||
            clean.IndexOfAny(InvalidNameChars) >= 0 ||
            clean.Contains("..", StringComparison.Ordinal))
        {
            return string.Empty;
        }
        return clean;
    }

    private static string? FindFirstMatchingZone(string dir, IReadOnlyList<string> candidates, string[] suffixes)
    {
        if (!Directory.Exists(dir)) return null;
        foreach (string cand in candidates)
        {
            if (HasAnyZoneFile(dir, cand, suffixes))
                return cand;
        }
        return null;
    }

    public static void ParseFileInto(string filePath, List<EqMapLine> lines, List<EqMapLabel> labels)
    {
        try
        {
            foreach (string rawLine in File.ReadLines(filePath))
            {
                ParseLine(rawLine, lines, labels);
            }
        }
        catch
        {
            // Ignore unreadable map file
        }
    }

    public static void ParseLine(string rawLine, List<EqMapLine> lines, List<EqMapLabel> labels)
    {
        if (string.IsNullOrWhiteSpace(rawLine)) return;
        ReadOnlySpan<char> line = rawLine.AsSpan().Trim();
        if (line.Length < 3) return;

        if (line[0] == 'L' && char.IsWhiteSpace(line[1]))
        {
            ReadOnlySpan<char> rest = line[2..];
            if (TryNextFloat(ref rest, out float x1) && TryNextFloat(ref rest, out float y1) && TryNextFloat(ref rest, out float z1) &&
                TryNextFloat(ref rest, out float x2) && TryNextFloat(ref rest, out float y2) && TryNextFloat(ref rest, out float z2) &&
                TryNextByte(ref rest, out byte r) && TryNextByte(ref rest, out byte g) && TryLastByte(rest, out byte b))
            {
                lines.Add(new EqMapLine(x1, y1, z1, x2, y2, z2, r, g, b));
            }
        }
        else if (line[0] == 'P' && char.IsWhiteSpace(line[1]))
        {
            ReadOnlySpan<char> rest = line[2..];
            if (TryNextFloat(ref rest, out float x) && TryNextFloat(ref rest, out float y) && TryNextFloat(ref rest, out float z) &&
                TryNextByte(ref rest, out byte r) && TryNextByte(ref rest, out byte g) && TryNextByte(ref rest, out byte b) &&
                TryNextInt(ref rest, out int sz))
            {
                ReadOnlySpan<char> tail = rest.Trim();
                if (!tail.IsEmpty)
                {
                    string text = tail.ToString().Replace('_', ' ');
                    if (text.Length > 0)
                        labels.Add(new EqMapLabel(x, y, z, r, g, b, sz, text));
                }
            }
        }
    }

    private static string NormalizeGameDirKey(string gameDir) =>
        Path.TrimEndingDirectorySeparator(gameDir.Trim());

    private static bool TryNextToken(ref ReadOnlySpan<char> rest, out ReadOnlySpan<char> token)
    {
        int comma = rest.IndexOf(',');
        if (comma < 0)
        {
            token = default;
            return false;
        }
        token = rest[..comma];
        rest = rest[(comma + 1)..];
        return true;
    }

    private static bool TryNextFloat(ref ReadOnlySpan<char> rest, out float value)
    {
        if (!TryNextToken(ref rest, out var tok))
        {
            value = 0;
            return false;
        }
        return float.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);
    }

    private static bool TryNextByte(ref ReadOnlySpan<char> rest, out byte value)
    {
        if (!TryNextToken(ref rest, out var tok))
        {
            value = 0;
            return false;
        }
        return TryB(tok, out value);
    }

    private static bool TryLastByte(ReadOnlySpan<char> rest, out byte value)
    {
        int comma = rest.IndexOf(',');
        var tok = comma >= 0 ? rest[..comma] : rest;
        return TryB(tok, out value);
    }

    private static bool TryNextInt(ref ReadOnlySpan<char> rest, out int value)
    {
        if (!TryNextToken(ref rest, out var tok))
        {
            value = 0;
            return false;
        }
        return int.TryParse(tok, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    public static string NormalizePackName(string? packName)
    {
        if (string.IsNullOrWhiteSpace(packName)) return "Default";
        string trimmed = packName.Trim();
        if (trimmed == "." ||
            Path.IsPathRooted(trimmed) ||
            trimmed.IndexOfAny(['\\', '/', ':']) >= 0 ||
            trimmed.IndexOfAny(InvalidNameChars) >= 0 ||
            trimmed.Contains("..", StringComparison.Ordinal))
        {
            return "Default";
        }
        return trimmed;
    }

    private static bool IsPathUnderRoot(string candidatePath, string rootPath)
    {
        string normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
        string normalizedCandidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidatePath));
        return string.Equals(normalizedCandidate, normalizedRoot, StringComparison.OrdinalIgnoreCase) ||
               normalizedCandidate.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasAnyZoneFile(string dir, string cleanZone, string[] suffixes)
    {
        foreach (string suffix in suffixes)
        {
            if (File.Exists(Path.Combine(dir, $"{cleanZone}{suffix}.txt")))
                return true;
        }
        return false;
    }

    private static bool TryB(ReadOnlySpan<char> s, out byte value)
    {
        if (int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
        {
            value = (byte)Math.Clamp(n, 0, 255);
            return true;
        }
        value = 0;
        return false;
    }
}
