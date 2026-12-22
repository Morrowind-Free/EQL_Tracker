using System.IO.Compression;
using System.Text;
using System.Text.Json;
using EQLTracker.Core.Config;
using EQLTracker.Core.Tracking;

namespace EQLTracker.Core.Data;

/// <summary>
/// Thread-safe, atomic GZip-compressed local cache store under %LOCALAPPDATA%\EQL_Tracker\cache\.
/// Maintains fast in-memory lookup indexes for EPIC, Race, BiS, and NPC/Item Wiki summaries.
/// </summary>
public sealed class GameDataCacheStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = false };
    private static readonly JsonSerializerOptions PrettyJsonOpts = new() { WriteIndented = true };

    private readonly string _cacheDir;
    private readonly object _sync = new();

    private GameDataManifest _manifest = new();
    private List<EpicStepTarget> _epics = [];
    private List<RaceQuestTarget> _races = [];
    private List<ZoneIndexEntry> _zoneIndex = [];
    private Dictionary<string, List<BisItemInfo>> _bisByZone = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, WikiEntitySummary> _npcsByFolded = new(StringComparer.Ordinal);
    private Dictionary<string, WikiEntitySummary> _itemsByFolded = new(StringComparer.Ordinal);

    public event Action? CacheUpdated;

    public GameDataCacheStore(string? cacheDir = null)
    {
        _cacheDir = cacheDir ?? Path.Combine(
            Path.GetDirectoryName(FileStorage.GetDefaultPath("settings.json"))!,
            "cache");
        // Always populate race seeds in memory immediately so race guide works even before first network sync
        _races = [.. RaceQuestParser.BuildFromSeedOnly()];
    }

    public string CacheDirectory => _cacheDir;

    public void LoadFromDisk()
    {
        lock (_sync)
        {
            _manifest = ReadJsonFile<GameDataManifest>(Path.Combine(_cacheDir, "manifest.json")) ?? new GameDataManifest();
            _epics = ReadGzipJson<List<EpicStepTarget>>(Path.Combine(_cacheDir, "epic.json.gz")) ?? [];
            var diskRaces = ReadGzipJson<List<RaceQuestTarget>>(Path.Combine(_cacheDir, "races.json.gz"));
            _races = diskRaces is { Count: > 0 } ? diskRaces : [.. RaceQuestParser.BuildFromSeedOnly()];
            _zoneIndex = ReadGzipJson<List<ZoneIndexEntry>>(Path.Combine(_cacheDir, "zones-index.json.gz")) ?? [];

            var bisDict = ReadGzipJson<Dictionary<string, List<BisItemInfo>>>(Path.Combine(_cacheDir, "bis-index.json.gz"));
            _bisByZone = bisDict is not null
                ? new Dictionary<string, List<BisItemInfo>>(bisDict, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, List<BisItemInfo>>(StringComparer.OrdinalIgnoreCase);

            var wikiPack = ReadGzipJson<WikiEntityPack>(Path.Combine(_cacheDir, "wiki-entities.json.gz"));
            _npcsByFolded = new Dictionary<string, WikiEntitySummary>(StringComparer.Ordinal);
            _itemsByFolded = new Dictionary<string, WikiEntitySummary>(StringComparer.Ordinal);
            if (wikiPack is not null)
            {
                foreach (var npc in wikiPack.Npcs)
                    _npcsByFolded[NameMatcher.FoldName(npc.Title)] = npc;
                foreach (var item in wikiPack.Items)
                    _itemsByFolded[NameMatcher.FoldName(item.Title)] = item;
            }
        }
    }

    public GameDataManifest GetManifest()
    {
        lock (_sync) return _manifest;
    }

    public CacheStats GetStats()
    {
        lock (_sync)
        {
            long bytes = 0;
            try
            {
                if (Directory.Exists(_cacheDir))
                {
                    foreach (string f in Directory.EnumerateFiles(_cacheDir))
                        bytes += new FileInfo(f).Length;
                }
            }
            catch { }

            DateTimeOffset? latest = _manifest.EpicUpdatedUtc;
            if (_manifest.RacesUpdatedUtc is { } r && (latest is null || r > latest)) latest = r;
            if (_manifest.ZoneIndexUpdatedUtc is { } z && (latest is null || z > latest)) latest = z;
            foreach (var dt in _manifest.CachedZoneBisUtc.Values)
            {
                if (latest is null || dt > latest) latest = dt;
            }

            int bisCount = _bisByZone.Values.Sum(l => l.Count);
            return new CacheStats(
                _epics.Count,
                _races.Count,
                _manifest.CachedZoneBisUtc.Count,
                _zoneIndex.Count,
                bisCount,
                _npcsByFolded.Count,
                _itemsByFolded.Count,
                bytes,
                latest);
        }
    }

    public IReadOnlyList<ZoneIndexEntry> GetZoneIndex()
    {
        lock (_sync) return _zoneIndex.ToArray();
    }

    public IReadOnlyList<EpicStepTarget> GetEpicsForZone(string canonicalZoneKey)
    {
        lock (_sync)
        {
            if (string.IsNullOrWhiteSpace(canonicalZoneKey)) return [];
            return _epics.Where(e => string.Equals(e.CanonicalZoneKey, canonicalZoneKey, StringComparison.OrdinalIgnoreCase)).ToArray();
        }
    }

    public IReadOnlyList<EpicStepTarget> GetAllEpics()
    {
        lock (_sync) return _epics.ToArray();
    }

    public IReadOnlyList<RaceQuestTarget> GetRacesForZone(string canonicalZoneKey)
    {
        lock (_sync)
        {
            if (string.IsNullOrWhiteSpace(canonicalZoneKey)) return [];
            return _races.Where(r => string.Equals(r.CanonicalZoneKey, canonicalZoneKey, StringComparison.OrdinalIgnoreCase)).ToArray();
        }
    }

    public IReadOnlyList<RaceQuestTarget> GetAllRaces()
    {
        lock (_sync) return _races.ToArray();
    }

    public IReadOnlyList<BisItemInfo> GetBisForZone(string canonicalZoneKey)
    {
        lock (_sync)
        {
            if (string.IsNullOrWhiteSpace(canonicalZoneKey)) return [];
            return _bisByZone.TryGetValue(canonicalZoneKey, out var list) ? list.ToArray() : [];
        }
    }

    public bool HasBisForZone(string canonicalZoneKey, TimeSpan maxAge)
    {
        lock (_sync)
        {
            if (!_manifest.CachedZoneBisUtc.TryGetValue(canonicalZoneKey, out var dt))
                return false;
            return DateTimeOffset.UtcNow - dt <= maxAge;
        }
    }

    public WikiEntitySummary? FindNpc(string? npcName)
    {
        string folded = NameMatcher.FoldName(npcName);
        if (folded.Length == 0) return null;
        string plain = NameMatcher.PlainFromFolded(folded);

        lock (_sync)
        {
            if (_npcsByFolded.TryGetValue(folded, out var hit)) return hit;
            if (plain.Length > 0 && _npcsByFolded.TryGetValue(plain, out hit)) return hit;
            return null;
        }
    }

    public WikiEntitySummary? FindItem(string? itemName)
    {
        string folded = NameMatcher.FoldName(itemName);
        if (folded.Length == 0) return null;

        lock (_sync)
        {
            return _itemsByFolded.TryGetValue(folded, out var hit) ? hit : null;
        }
    }

    public IReadOnlyList<string> GetMissingNpcTitlesForZone(string canonicalZoneKey, int maxCount = 40)
    {
        var titles = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        lock (_sync)
        {
            void AddIfMissing(string? npcTitle)
            {
                if (string.IsNullOrWhiteSpace(npcTitle) || titles.Count >= maxCount) return;
                string f = NameMatcher.FoldName(npcTitle);
                if (f.Length == 0 || _npcsByFolded.ContainsKey(f) || !seen.Add(f)) return;
                titles.Add(npcTitle);
            }

            foreach (var e in _epics)
            {
                if (string.Equals(e.CanonicalZoneKey, canonicalZoneKey, StringComparison.OrdinalIgnoreCase))
                    AddIfMissing(e.NpcWikiTitle);
            }
            foreach (var r in _races)
            {
                if (string.Equals(r.CanonicalZoneKey, canonicalZoneKey, StringComparison.OrdinalIgnoreCase))
                    AddIfMissing(r.NpcWikiTitle);
            }
            if (_bisByZone.TryGetValue(canonicalZoneKey, out var bis))
            {
                foreach (var b in bis)
                    AddIfMissing(b.NpcWikiTitle);
            }
        }
        return titles;
    }

    public void SaveEpics(IReadOnlyList<EpicStepTarget> epics)
    {
        lock (_sync)
        {
            _epics = [.. epics];
            WriteGzipJson(Path.Combine(_cacheDir, "epic.json.gz"), _epics);
            _manifest = _manifest with { EpicUpdatedUtc = DateTimeOffset.UtcNow, EpicCount = _epics.Count };
            WriteManifestLocked();
        }
        CacheUpdated?.Invoke();
    }

    public void SaveRaces(IReadOnlyList<RaceQuestTarget> races)
    {
        lock (_sync)
        {
            _races = [.. races];
            WriteGzipJson(Path.Combine(_cacheDir, "races.json.gz"), _races);
            _manifest = _manifest with { RacesUpdatedUtc = DateTimeOffset.UtcNow, RaceCount = _races.Count };
            WriteManifestLocked();
        }
        CacheUpdated?.Invoke();
    }

    public void SaveZoneIndex(IReadOnlyList<ZoneIndexEntry> zones)
    {
        lock (_sync)
        {
            _zoneIndex = [.. zones];
            WriteGzipJson(Path.Combine(_cacheDir, "zones-index.json.gz"), _zoneIndex);
            _manifest = _manifest with { ZoneIndexUpdatedUtc = DateTimeOffset.UtcNow };
            WriteManifestLocked();
        }
        CacheUpdated?.Invoke();
    }

    public void SaveZoneBis(string canonicalZoneKey, IReadOnlyList<BisItemInfo> items, IReadOnlyList<WikiEntitySummary> itemSummaries)
    {
        lock (_sync)
        {
            _bisByZone[canonicalZoneKey] = [.. items];
            WriteGzipJson(Path.Combine(_cacheDir, "bis-index.json.gz"), _bisByZone);

            bool wikiDirty = false;
            foreach (var s in itemSummaries)
            {
                string f = NameMatcher.FoldName(s.Title);
                if (f.Length > 0)
                {
                    _itemsByFolded[f] = s;
                    wikiDirty = true;
                }
            }
            if (wikiDirty)
                WriteWikiPackLocked();

            _manifest.CachedZoneBisUtc[canonicalZoneKey] = DateTimeOffset.UtcNow;
            _manifest = _manifest with
            {
                BisItemCount = _bisByZone.Values.Sum(l => l.Count),
                NpcSummaryCount = _npcsByFolded.Count,
                ItemSummaryCount = _itemsByFolded.Count,
            };
            WriteManifestLocked();
        }
        CacheUpdated?.Invoke();
    }

    public void MergeWikiSummaries(IEnumerable<WikiEntitySummary> summaries)
    {
        bool any = false;
        lock (_sync)
        {
            foreach (var s in summaries)
            {
                string f = NameMatcher.FoldName(s.Title);
                if (f.Length == 0) continue;
                if (s.Kind == WikiEntityKind.Npc)
                    _npcsByFolded[f] = s;
                else
                    _itemsByFolded[f] = s;
                any = true;
            }
            if (any)
            {
                WriteWikiPackLocked();
                _manifest = _manifest with
                {
                    NpcSummaryCount = _npcsByFolded.Count,
                    ItemSummaryCount = _itemsByFolded.Count,
                };
                WriteManifestLocked();
            }
        }
        if (any)
            CacheUpdated?.Invoke();
    }

    public void ClearAll()
    {
        lock (_sync)
        {
            _epics.Clear();
            _races = [.. RaceQuestParser.BuildFromSeedOnly()];
            _zoneIndex.Clear();
            _bisByZone.Clear();
            _npcsByFolded.Clear();
            _itemsByFolded.Clear();
            _manifest = new GameDataManifest();

            try
            {
                if (Directory.Exists(_cacheDir))
                    Directory.Delete(_cacheDir, recursive: true);
            }
            catch { }
        }
        CacheUpdated?.Invoke();
    }

    private void WriteWikiPackLocked()
    {
        var pack = new WikiEntityPack([.. _npcsByFolded.Values], [.. _itemsByFolded.Values]);
        WriteGzipJson(Path.Combine(_cacheDir, "wiki-entities.json.gz"), pack);
    }

    private void WriteManifestLocked()
    {
        string json = JsonSerializer.Serialize(_manifest, PrettyJsonOpts);
        FileStorage.WriteTextAtomic(Path.Combine(_cacheDir, "manifest.json"), json);
    }

    private static T? ReadJsonFile<T>(string path)
    {
        try
        {
            if (!File.Exists(path)) return default;
            string json = File.ReadAllText(path, Encoding.UTF8);
            return JsonSerializer.Deserialize<T>(json, PrettyJsonOpts);
        }
        catch { return default; }
    }

    private static T? ReadGzipJson<T>(string path)
    {
        try
        {
            if (!File.Exists(path)) return default;
            using var fs = File.OpenRead(path);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            return JsonSerializer.Deserialize<T>(gz, JsonOpts);
        }
        catch { return default; }
    }

    private static void WriteGzipJson<T>(string path, T value)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        string tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var fs = File.Create(tmp))
            using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
            {
                JsonSerializer.Serialize(gz, value, JsonOpts);
            }
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); }
            catch { }
        }
    }

    private sealed record WikiEntityPack(List<WikiEntitySummary> Npcs, List<WikiEntitySummary> Items);
}
