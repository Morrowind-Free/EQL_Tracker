using System.Text.Json;
using EQLTracker.Core.Config;

namespace EQLTracker.Core.Memory;

/// <summary>
/// Persists auto-located MemoryOffsets keyed by eqgame.exe SHA-256 so subsequent launches attach instantaneously.
/// </summary>
public sealed class OffsetCache
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    private readonly string _filePath;
    private readonly object _ioLock = new();

    public OffsetCache(string? filePath = null)
    {
        _filePath = filePath ?? FileStorage.GetDefaultPath("offsets-cache.json");
    }

    public MemoryOffsets? TryGet(ClientBuildIdentity build)
    {
        lock (_ioLock)
        {
            var all = LoadAll();
            if (all.TryGetValue(build.Sha256, out var cached) &&
                cached is not null &&
                cached.Build is not null &&
                !string.IsNullOrWhiteSpace(cached.Build.Sha256) &&
                string.Equals(cached.Build.Sha256, build.Sha256, StringComparison.OrdinalIgnoreCase) &&
                cached.SchemaVersion == MemoryOffsets.CurrentSchemaVersion &&
                cached.Build.FileSize == build.FileSize &&
                cached.IsSane())
            {
                return cached with { Source = "cache" };
            }
            return null;
        }
    }

    public void Save(MemoryOffsets offsets)
    {
        if (offsets.Build is null ||
            string.IsNullOrWhiteSpace(offsets.Build.Sha256) ||
            offsets.Build.FileSize <= 0 ||
            !offsets.IsSane())
        {
            return;
        }

        lock (_ioLock)
        {
            var all = LoadAll();
            all[offsets.Build.Sha256] = offsets;
            FileStorage.WriteTextAtomic(_filePath, JsonSerializer.Serialize(all, JsonOptions));
        }
    }

    public void Invalidate(string sha256)
    {
        if (string.IsNullOrWhiteSpace(sha256))
            return;

        lock (_ioLock)
        {
            var all = LoadAll();
            if (all.Remove(sha256))
                FileStorage.WriteTextAtomic(_filePath, JsonSerializer.Serialize(all, JsonOptions));
        }
    }

    private Dictionary<string, MemoryOffsets> LoadAll()
    {
        try
        {
            if (!File.Exists(_filePath))
                return new Dictionary<string, MemoryOffsets>(StringComparer.OrdinalIgnoreCase);

            string json = File.ReadAllText(_filePath);
            var parsed = JsonSerializer.Deserialize<Dictionary<string, MemoryOffsets>>(json, JsonOptions);
            return parsed is not null
                ? new Dictionary<string, MemoryOffsets>(parsed, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, MemoryOffsets>(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, MemoryOffsets>(StringComparer.OrdinalIgnoreCase);
        }
    }
}
