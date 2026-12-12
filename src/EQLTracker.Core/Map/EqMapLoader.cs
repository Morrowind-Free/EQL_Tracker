using System.Collections.Concurrent;
using System.Globalization;

namespace EQLTracker.Core.Map;

public sealed record EqMapLine(
    float X1, float Y1, float Z1,
    float X2, float Y2, float Z2,
    byte R, byte G, byte B);

public sealed record EqMapLabel(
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
    private readonly ConcurrentDictionary<string, EqMapData> _cache = new(StringComparer.OrdinalIgnoreCase);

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

    public EqMapData LoadZone(string? gameDir, string packName, string zoneFile)
    {
        if (string.IsNullOrWhiteSpace(gameDir) || string.IsNullOrWhiteSpace(zoneFile))
            return new EqMapData(zoneFile ?? string.Empty, packName, [], [], -500, 500, -500, 500);

        string cleanZone = zoneFile.Trim().ToLowerInvariant();
        if (cleanZone.IndexOfAny(['\\', '/', ':']) >= 0 || cleanZone.Contains("..", StringComparison.Ordinal))
            return new EqMapData(string.Empty, packName, [], [], -500, 500, -500, 500);

        string chosenPack = NormalizePackName(packName);
        string cacheKey = $"{gameDir}|{chosenPack}|{cleanZone}";
        if (_cache.TryGetValue(cacheKey, out var cached))
            return cached;

        string mapsRoot = Path.Combine(gameDir, "maps");
        string packDir = string.Equals(chosenPack, "Default", StringComparison.OrdinalIgnoreCase)
            ? mapsRoot
            : Path.Combine(mapsRoot, chosenPack);

        string[] suffixes = ["", "_1", "_2", "_3"];
        if (!HasAnyZoneFile(packDir, cleanZone, suffixes) &&
            Directory.Exists(mapsRoot) &&
            HasAnyZoneFile(mapsRoot, cleanZone, suffixes))
        {
            // Fall back to Default maps/ if chosen pack doesn't have this zone
            packDir = mapsRoot;
        }

        var lines = new List<EqMapLine>();
        var labels = new List<EqMapLabel>();

        foreach (string suffix in suffixes)
        {
            string file = Path.Combine(packDir, $"{cleanZone}{suffix}.txt");
            if (!File.Exists(file)) continue;
            ParseFileInto(file, lines, labels);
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

        var result = new EqMapData(cleanZone, chosenPack, lines, labels, minX, maxX, minY, maxY);
        _cache[cacheKey] = result;
        return result;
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
        string line = rawLine.Trim();
        if (line.Length < 3) return;

        if (line[0] == 'L' && char.IsWhiteSpace(line[1]))
        {
            string[] parts = line[2..].Split(',');
            if (parts.Length < 9) return;
            if (TryF(parts[0], out float x1) && TryF(parts[1], out float y1) && TryF(parts[2], out float z1) &&
                TryF(parts[3], out float x2) && TryF(parts[4], out float y2) && TryF(parts[5], out float z2) &&
                TryB(parts[6], out byte r) && TryB(parts[7], out byte g) && TryB(parts[8], out byte b))
            {
                lines.Add(new EqMapLine(x1, y1, z1, x2, y2, z2, r, g, b));
            }
        }
        else if (line[0] == 'P' && char.IsWhiteSpace(line[1]))
        {
            string[] parts = line[2..].Split(',', 8);
            if (parts.Length < 8) return;
            if (TryF(parts[0], out float x) && TryF(parts[1], out float y) && TryF(parts[2], out float z) &&
                TryB(parts[3], out byte r) && TryB(parts[4], out byte g) && TryB(parts[5], out byte b) &&
                int.TryParse(parts[6].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int sz))
            {
                string text = parts[7].Trim().Replace('_', ' ');
                if (text.Length > 0)
                    labels.Add(new EqMapLabel(x, y, z, r, g, b, sz, text));
            }
        }
    }

    public static string NormalizePackName(string? packName)
    {
        if (string.IsNullOrWhiteSpace(packName)) return "Default";
        string trimmed = packName.Trim();
        if (Path.IsPathRooted(trimmed) ||
            trimmed.IndexOfAny(['\\', '/', ':']) >= 0 ||
            trimmed.Contains("..", StringComparison.Ordinal))
        {
            return "Default";
        }
        return trimmed;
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

    private static bool TryF(string s, out float value) =>
        float.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);

    private static bool TryB(string s, out byte value)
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
