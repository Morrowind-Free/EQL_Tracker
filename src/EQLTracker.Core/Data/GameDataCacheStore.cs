using System.IO.Compression;
using System.Text;
using System.Text.Json;
using EQLTracker.Core.Config;
using EQLTracker.Core.Tracking;

namespace EQLTracker.Core.Data;

/// <summary>
/// Thread-safe, lock-free-read GZip cache store under %LOCALAPPDATA%\EQL_Tracker\cache\.
/// Stores BiS per zone under cache/zones/&lt;zoneKey&gt;.json.gz and performs all disk serialization
/// outside the in-memory read lock so UI switching never stalls on background sync.
/// </summary>
public sealed class GameDataCacheStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = false };
    private static readonly JsonSerializerOptions PrettyJsonOpts = new() { WriteIndented = true };

    private readonly string _cacheDir;
    private readonly string _zonesDir;
    private readonly object _sync = new();
    private readonly object _ioLock = new();

    private GameDataManifest _manifest = new();
    private List<EpicStepTarget> _epics = [];
    private List<RaceQuestTarget> _races = [];
    private List<ZoneIndexEntry> _zoneIndex = [];
    private Dictionary<string, List<BisItemInfo>> _bisByZone = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, WikiEntitySummary> _npcsByFolded = new(StringComparer.Ordinal);
    private Dictionary<string, WikiEntitySummary> _npcAliasesByFolded = new(StringComparer.Ordinal);
    private Dictionary<string, WikiEntitySummary> _npcsByNoHash = new(StringComparer.Ordinal);
    private Dictionary<string, WikiEntitySummary> _npcsByBase = new(StringComparer.Ordinal);
    private Dictionary<string, WikiEntitySummary> _itemsByFolded = new(StringComparer.Ordinal);
    private Dictionary<string, WikiEntitySummary> _itemAliasesByFolded = new(StringComparer.Ordinal);

    private readonly Dictionary<BisEraMode, (IReadOnlyList<BisItemInfo> All, Dictionary<string, IReadOnlyList<BisItemInfo>> ByZone)> _rankedCache = [];
    private long _bisVersion;
    private bool _wikiDirty;
    private bool _manifestDirty;
    private long _cachedDiskBytes;

    public event Action<CacheUpdateEvent>? CacheUpdatedDetailed;

    public GameDataCacheStore(string? cacheDir = null)
    {
        _cacheDir = cacheDir ?? Path.Combine(
            Path.GetDirectoryName(FileStorage.GetDefaultPath("settings.json"))!,
            "cache");
        _zonesDir = Path.Combine(_cacheDir, "zones");
        _races = [.. RaceQuestParser.BuildFromSeedOnly()];
    }

    public string CacheDirectory => _cacheDir;

    public void LoadFromDisk()
    {
        lock (_ioLock)
        {
            var manifest = ReadJsonFile<GameDataManifest>(Path.Combine(_cacheDir, "manifest.json")) ?? new GameDataManifest();
            manifest = manifest with
            {
                CachedZoneBisUtc = manifest.CachedZoneBisUtc is null
                    ? new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, DateTimeOffset>(manifest.CachedZoneBisUtc, StringComparer.OrdinalIgnoreCase),
            };
            var epics = ReadGzipJson<List<EpicStepTarget>>(Path.Combine(_cacheDir, "epic.json.gz")) ?? [];
            var diskRaces = ReadGzipJson<List<RaceQuestTarget>>(Path.Combine(_cacheDir, "races.json.gz"));
            var races = diskRaces is { Count: > 0 } ? diskRaces : [.. RaceQuestParser.BuildFromSeedOnly()];
            var zoneIndex = ReadGzipJson<List<ZoneIndexEntry>>(Path.Combine(_cacheDir, "zones-index.json.gz")) ?? [];

            var bisByZone = new Dictionary<string, List<BisItemInfo>>(StringComparer.OrdinalIgnoreCase);
            // Load per-zone files first
            if (Directory.Exists(_zonesDir))
            {
                foreach (string file in Directory.EnumerateFiles(_zonesDir, "*.json.gz"))
                {
                    string key = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(file));
                    var zoneItems = ReadGzipJson<List<BisItemInfo>>(file);
                    if (zoneItems is not null && !string.IsNullOrEmpty(key))
                        bisByZone[key] = zoneItems;
                }
            }
            // Also merge any zones still present only in legacy monolithic bis-index.json.gz
            string legacyBisPath = Path.Combine(_cacheDir, "bis-index.json.gz");
            bool mergedLegacyBis = false;
            if (File.Exists(legacyBisPath))
            {
                var legacy = ReadGzipJson<Dictionary<string, List<BisItemInfo>>>(legacyBisPath);
                if (legacy is not null)
                {
                    foreach (var kv in legacy)
                    {
                        if (!bisByZone.ContainsKey(kv.Key) && kv.Value is not null)
                        {
                            bisByZone[kv.Key] = kv.Value;
                            mergedLegacyBis = true;
                        }
                    }
                }
            }

            bool migratedSchema2 = false;
            if (manifest.SchemaVersion < 2)
            {
                migratedSchema2 = true;
                bisByZone = SanitizeLegacyBisByZone(bisByZone);
                manifest = manifest with
                {
                    CachedZoneBisUtc = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase),
                };
            }

            bool migratedSchema3 = false;
            if (manifest.SchemaVersion < 3)
            {
                migratedSchema3 = true;
                epics = SanitizeLegacyEpics(epics);
                races = SanitizeLegacyRaces(races);
                manifest = manifest with
                {
                    EpicUpdatedUtc = null,
                    RacesUpdatedUtc = null,
                    EpicCount = epics.Count,
                    RaceCount = races.Count,
                };
            }

            bool migratedSchema4 = false;
            List<string> staleZoneFilesToDelete = [];
            if (manifest.SchemaVersion < 4)
            {
                migratedSchema4 = true;
                if (!migratedSchema3)
                    epics = SanitizeLegacyEpics(epics);
                var (remappedBis, remappedKeys, deletedKeys) = RemapLegacyBisZoneKeys(bisByZone);
                bisByZone = remappedBis;
                staleZoneFilesToDelete = deletedKeys;

                var nextCachedBisUtc = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in manifest.CachedZoneBisUtc)
                {
                    if (remappedKeys.TryGetValue(kv.Key, out string? mappedKey))
                        nextCachedBisUtc.TryAdd(mappedKey, kv.Value);
                    else if (!deletedKeys.Contains(kv.Key, StringComparer.OrdinalIgnoreCase))
                        nextCachedBisUtc[kv.Key] = kv.Value;
                }

                manifest = manifest with
                {
                    SchemaVersion = 4,
                    EpicUpdatedUtc = null,
                    ZoneIndexUpdatedUtc = null,
                    CachedZoneBisUtc = nextCachedBisUtc,
                    EpicCount = epics.Count,
                    BisItemCount = bisByZone.Values.Sum(l => l.Count),
                };
            }

            var wikiPack = ReadGzipJson<WikiEntityPack>(Path.Combine(_cacheDir, "wiki-entities.json.gz"));
            var npcs = new Dictionary<string, WikiEntitySummary>(StringComparer.Ordinal);
            var items = new Dictionary<string, WikiEntitySummary>(StringComparer.Ordinal);
            bool sanitizedAnyWiki = false;
            if (wikiPack is not null)
            {
                if (wikiPack.Npcs is not null)
                {
                    foreach (var npc in wikiPack.Npcs)
                    {
                        if (npc is null) continue;
                        var cleanNpc = NeedsWikiCleanup(npc) ? SanitizeWikiSummaryAndTrack(npc, ref sanitizedAnyWiki) : npc;
                        string f = NameMatcher.FoldName(cleanNpc.Title);
                        if (f.Length > 0) npcs[f] = cleanNpc;
                    }
                }
                if (wikiPack.Items is not null)
                {
                    foreach (var item in wikiPack.Items)
                    {
                        if (item is null) continue;
                        var cleanItem = NeedsWikiCleanup(item) ? SanitizeWikiSummaryAndTrack(item, ref sanitizedAnyWiki) : item;
                        string f = NameMatcher.FoldName(cleanItem.Title);
                        if (f.Length > 0) items[f] = cleanItem;
                    }
                }
            }

            bool hadDiskState = File.Exists(Path.Combine(_cacheDir, "manifest.json")) || mergedLegacyBis || File.Exists(legacyBisPath);
            if (hadDiskState && (migratedSchema2 || migratedSchema3 || migratedSchema4 || mergedLegacyBis || File.Exists(legacyBisPath) || sanitizedAnyWiki))
            {
                if (migratedSchema2 || migratedSchema4 || mergedLegacyBis)
                {
                    foreach (var kv in bisByZone)
                    {
                        string safeKey = SanitizeKey(kv.Key);
                        WriteGzipJson(Path.Combine(_zonesDir, $"{safeKey}.json.gz"), kv.Value);
                    }
                    foreach (string staleKey in staleZoneFilesToDelete)
                    {
                        try
                        {
                            string stalePath = Path.Combine(_zonesDir, $"{SanitizeKey(staleKey)}.json.gz");
                            if (File.Exists(stalePath)) File.Delete(stalePath);
                        }
                        catch { }
                    }
                }
                if ((migratedSchema3 || migratedSchema4) && File.Exists(Path.Combine(_cacheDir, "epic.json.gz")))
                    WriteGzipJson(Path.Combine(_cacheDir, "epic.json.gz"), epics);
                if (migratedSchema3 && File.Exists(Path.Combine(_cacheDir, "races.json.gz")))
                    WriteGzipJson(Path.Combine(_cacheDir, "races.json.gz"), races);
                if (sanitizedAnyWiki && File.Exists(Path.Combine(_cacheDir, "wiki-entities.json.gz")))
                    WriteGzipJson(Path.Combine(_cacheDir, "wiki-entities.json.gz"), new WikiEntityPack([.. npcs.Values], [.. items.Values]));
                if (migratedSchema2 || migratedSchema3 || migratedSchema4)
                    WriteManifestFile(manifest);
                if (File.Exists(legacyBisPath))
                {
                    try { File.Delete(legacyBisPath); } catch { }
                }
            }

            long bytes = MeasureDirectoryBytes(_cacheDir);

            lock (_sync)
            {
                _manifest = manifest;
                _epics = epics;
                _races = races;
                _zoneIndex = zoneIndex;
                _bisByZone = bisByZone;
                _npcsByFolded = npcs;
                _itemsByFolded = items;
                RebuildWikiSecondaryIndicesLocked();
                _bisVersion++;
                _rankedCache.Clear();
                _cachedDiskBytes = bytes;
            }
        }
    }

    public GameDataManifest GetManifest()
    {
        lock (_sync) return CloneManifestLocked();
    }

    internal bool NeedsBaseMetadataRefresh(
        TimeSpan ttl,
        DateTimeOffset now,
        out bool needEpic,
        out bool needZoneIndex,
        out bool needRaces)
    {
        lock (_sync)
        {
            needEpic = _manifest.EpicUpdatedUtc is null || now - _manifest.EpicUpdatedUtc.Value > ttl;
            needZoneIndex = _manifest.ZoneIndexUpdatedUtc is null || now - _manifest.ZoneIndexUpdatedUtc.Value > ttl;
            needRaces = _manifest.RacesUpdatedUtc is null || now - _manifest.RacesUpdatedUtc.Value > ttl;
            return needEpic || needZoneIndex || needRaces;
        }
    }

    public CacheStats GetStats()
    {
        lock (_sync)
        {
            DateTimeOffset? latest = _manifest.EpicUpdatedUtc;
            if (_manifest.RacesUpdatedUtc is { } r && (latest is null || r > latest)) latest = r;
            if (_manifest.ZoneIndexUpdatedUtc is { } z && (latest is null || z > latest)) latest = z;
            foreach (var dt in _manifest.CachedZoneBisUtc.Values)
            {
                if (latest is null || dt > latest) latest = dt;
            }

            int bisCount = 0;
            foreach (var l in _bisByZone.Values)
                bisCount += l.Count;

            return new CacheStats(
                _epics.Count,
                _races.Count,
                _manifest.CachedZoneBisUtc.Count,
                _zoneIndex.Count,
                bisCount,
                _npcsByFolded.Count,
                _itemsByFolded.Count,
                _cachedDiskBytes,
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

    public IReadOnlyList<BisItemInfo> GetBisForZone(string canonicalZoneKey, BisEraMode era = BisEraMode.Kunark55)
    {
        if (string.IsNullOrWhiteSpace(canonicalZoneKey)) return [];
        var (_, byZone) = GetOrBuildRanked(era);
        return byZone.TryGetValue(canonicalZoneKey.Trim(), out var list) ? list : [];
    }

    public IReadOnlyList<BisItemInfo> GetAllBisRanked(BisEraMode era) =>
        GetOrBuildRanked(era).All;

    private (IReadOnlyList<BisItemInfo> All, Dictionary<string, IReadOnlyList<BisItemInfo>> ByZone) GetOrBuildRanked(BisEraMode era)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            List<BisItemInfo> snapshot;
            long version;
            lock (_sync)
            {
                if (_rankedCache.TryGetValue(era, out var cached))
                    return cached;

                version = _bisVersion;
                snapshot = new List<BisItemInfo>(256);
                foreach (var list in _bisByZone.Values)
                    snapshot.AddRange(list);
            }

            // Compute ranking outside lock, then store only if _bisByZone did not change concurrently
            var ranked = BisRankingEngine.RankForEra(snapshot, era);
            var byZone = BuildRankedByZone(ranked);

            var entry = (ranked, byZone);
            lock (_sync)
            {
                if (_bisVersion == version)
                {
                    _rankedCache[era] = entry;
                    return entry;
                }
            }
        }

        // Contended fallback: return fresh without poisoning cache
        List<BisItemInfo> finalSnap;
        lock (_sync)
        {
            if (_rankedCache.TryGetValue(era, out var cached))
                return cached;
            finalSnap = new List<BisItemInfo>(256);
            foreach (var list in _bisByZone.Values)
                finalSnap.AddRange(list);
        }
        var finalRanked = BisRankingEngine.RankForEra(finalSnap, era);
        return (finalRanked, BuildRankedByZone(finalRanked));
    }

    private static Dictionary<string, IReadOnlyList<BisItemInfo>> BuildRankedByZone(IReadOnlyList<BisItemInfo> ranked)
    {
        var byZoneTmp = new Dictionary<string, List<BisItemInfo>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < ranked.Count; i++)
        {
            var item = ranked[i];
            if (string.IsNullOrWhiteSpace(item.CanonicalZoneKey)) continue;
            if (!byZoneTmp.TryGetValue(item.CanonicalZoneKey, out var zlist))
            {
                zlist = [];
                byZoneTmp[item.CanonicalZoneKey] = zlist;
            }
            zlist.Add(item);
        }
        var byZone = new Dictionary<string, IReadOnlyList<BisItemInfo>>(byZoneTmp.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in byZoneTmp)
            byZone[kv.Key] = kv.Value;
        return byZone;
    }

    public ZoneGuideAvailability GetZoneAvailability(string? canonicalZoneKey, BisEraMode era, bool bisOnlyGlobalTop)
    {
        if (string.IsNullOrWhiteSpace(canonicalZoneKey))
            return new ZoneGuideAvailability(0, 0, 0, false);

        int epicCount = 0;
        int raceCount = 0;
        bool hasBisCache;
        lock (_sync)
        {
            foreach (var e in _epics)
            {
                if (string.Equals(e.CanonicalZoneKey, canonicalZoneKey, StringComparison.OrdinalIgnoreCase))
                    epicCount++;
            }
            foreach (var r in _races)
            {
                if (string.Equals(r.CanonicalZoneKey, canonicalZoneKey, StringComparison.OrdinalIgnoreCase))
                    raceCount++;
            }
            hasBisCache = _manifest.CachedZoneBisUtc.ContainsKey(canonicalZoneKey) ||
                          (_bisByZone.TryGetValue(canonicalZoneKey, out var rawList) && rawList.Count > 0);
        }

        int bisCount = 0;
        var zoneBis = GetBisForZone(canonicalZoneKey, era);
        for (int i = 0; i < zoneBis.Count; i++)
        {
            if (!bisOnlyGlobalTop || zoneBis[i].IsEndgameBiS)
                bisCount++;
        }

        return new ZoneGuideAvailability(epicCount, raceCount, bisCount, hasBisCache);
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

    public bool HasNonEmptyBisForZone(string canonicalZoneKey)
    {
        if (string.IsNullOrWhiteSpace(canonicalZoneKey)) return false;
        lock (_sync)
        {
            return _bisByZone.TryGetValue(canonicalZoneKey, out var list) && list.Count > 0;
        }
    }

    public WikiEntitySummary? FindNpc(string? npcName)
    {
        string folded = NameMatcher.FoldName(npcName);
        if (folded.Length == 0) return null;
        string plain = NameMatcher.PlainFromFolded(folded);
        string noHash = NameMatcher.StripLeadingHash(plain);
        string baseName = NameMatcher.StripLeadingArticle(noHash);

        lock (_sync)
        {
            if (_npcsByFolded.TryGetValue(folded, out var hit)) return hit;
            if (_npcAliasesByFolded.TryGetValue(folded, out hit)) return hit;
            if (plain.Length > 0 && plain != folded)
            {
                if (_npcsByFolded.TryGetValue(plain, out hit)) return hit;
                if (_npcAliasesByFolded.TryGetValue(plain, out hit)) return hit;
            }
            if (noHash.Length > 0 && _npcsByNoHash.TryGetValue(noHash, out hit)) return hit;
            if (baseName.Length >= 3 && _npcsByBase.TryGetValue(baseName, out hit)) return hit;
            return null;
        }
    }

    public WikiEntitySummary? FindItem(string? itemName)
    {
        string folded = NameMatcher.FoldName(itemName);
        if (folded.Length == 0) return null;

        lock (_sync)
        {
            if (_itemsByFolded.TryGetValue(folded, out var hit)) return hit;
            if (_itemAliasesByFolded.TryGetValue(folded, out hit)) return hit;
            return null;
        }
    }

    public IReadOnlyList<string> GetAllNpcTitlesForZone(string canonicalZoneKey, int maxCount = 40) =>
        CollectZoneNpcTitles(canonicalZoneKey, onlyMissing: false, maxCount);

    public IReadOnlyList<string> GetMissingNpcTitlesForZone(string canonicalZoneKey, int maxCount = 40) =>
        CollectZoneNpcTitles(canonicalZoneKey, onlyMissing: true, maxCount);

    private IReadOnlyList<string> CollectZoneNpcTitles(string canonicalZoneKey, bool onlyMissing, int maxCount)
    {
        var titles = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        lock (_sync)
        {
            void AddCandidate(string? npcTitle)
            {
                if (string.IsNullOrWhiteSpace(npcTitle) || titles.Count >= maxCount) return;
                string f = NameMatcher.FoldName(npcTitle);
                if (f.Length == 0 || !seen.Add(f)) return;
                if (onlyMissing && (_npcsByFolded.ContainsKey(f) || _npcAliasesByFolded.ContainsKey(f) ||
                                    _npcsByNoHash.ContainsKey(NameMatcher.StripLeadingHash(NameMatcher.PlainFromFolded(f)))))
                    return;
                titles.Add(npcTitle);
            }

            foreach (var e in _epics)
            {
                if (string.Equals(e.CanonicalZoneKey, canonicalZoneKey, StringComparison.OrdinalIgnoreCase))
                    AddCandidate(e.NpcWikiTitle);
            }
            foreach (var r in _races)
            {
                if (string.Equals(r.CanonicalZoneKey, canonicalZoneKey, StringComparison.OrdinalIgnoreCase))
                    AddCandidate(r.NpcWikiTitle);
            }
            if (_bisByZone.TryGetValue(canonicalZoneKey, out var bis))
            {
                foreach (var b in bis)
                    AddCandidate(b.NpcWikiTitle);
            }
        }
        return titles;
    }

    public void SaveEpics(IReadOnlyList<EpicStepTarget> epics)
    {
        lock (_ioLock)
        {
            List<EpicStepTarget> copy;
            GameDataManifest manifestSnap;
            lock (_sync)
            {
                _epics = [.. epics];
                copy = [.. _epics];
                _manifest = _manifest with { EpicUpdatedUtc = DateTimeOffset.UtcNow, EpicCount = _epics.Count };
                manifestSnap = CloneManifestLocked();
                _manifestDirty = false;
            }

            long delta = WriteGzipJson(Path.Combine(_cacheDir, "epic.json.gz"), copy);
            delta += WriteManifestFile(manifestSnap);
            AddDiskBytes(delta);
        }
        NotifyUpdated(CacheDataKind.Epic, null);
    }

    public void SaveRaces(IReadOnlyList<RaceQuestTarget> races)
    {
        lock (_ioLock)
        {
            List<RaceQuestTarget> copy;
            GameDataManifest manifestSnap;
            lock (_sync)
            {
                _races = [.. races];
                copy = [.. _races];
                _manifest = _manifest with { RacesUpdatedUtc = DateTimeOffset.UtcNow, RaceCount = _races.Count };
                manifestSnap = CloneManifestLocked();
                _manifestDirty = false;
            }

            long delta = WriteGzipJson(Path.Combine(_cacheDir, "races.json.gz"), copy);
            delta += WriteManifestFile(manifestSnap);
            AddDiskBytes(delta);
        }
        NotifyUpdated(CacheDataKind.Races, null);
    }

    public void SaveZoneIndex(IReadOnlyList<ZoneIndexEntry> zones)
    {
        lock (_ioLock)
        {
            List<ZoneIndexEntry> copy;
            GameDataManifest manifestSnap;
            lock (_sync)
            {
                _zoneIndex = [.. zones];
                copy = [.. _zoneIndex];
                _manifest = _manifest with { ZoneIndexUpdatedUtc = DateTimeOffset.UtcNow };
                manifestSnap = CloneManifestLocked();
                _manifestDirty = false;
            }

            long delta = WriteGzipJson(Path.Combine(_cacheDir, "zones-index.json.gz"), copy);
            delta += WriteManifestFile(manifestSnap);
            AddDiskBytes(delta);
        }
        NotifyUpdated(CacheDataKind.ZoneIndex, null);
    }

    public void SaveZoneBis(
        string canonicalZoneKey,
        IReadOnlyList<BisItemInfo> items,
        IReadOnlyList<WikiEntitySummary> itemSummaries,
        bool flushManifestImmediately = true)
    {
        lock (_ioLock)
        {
            List<BisItemInfo> zoneCopy;
            GameDataManifest? manifestSnap = null;
            WikiEntityPack? wikiSnap = null;
            lock (_sync)
            {
                zoneCopy = [.. items];
                _bisByZone[canonicalZoneKey] = zoneCopy;
                _bisVersion++;
                _rankedCache.Clear();

                foreach (var s in itemSummaries)
                {
                    string f = NameMatcher.FoldName(s.Title);
                    if (f.Length > 0)
                    {
                        _itemsByFolded[f] = s;
                        IndexItemAliasesLocked(s);
                        _wikiDirty = true;
                    }
                }

                _manifest.CachedZoneBisUtc[canonicalZoneKey] = DateTimeOffset.UtcNow;
                _manifest = _manifest with
                {
                    BisItemCount = _bisByZone.Values.Sum(l => l.Count),
                    NpcSummaryCount = _npcsByFolded.Count,
                    ItemSummaryCount = _itemsByFolded.Count,
                };
                _manifestDirty = true;
                if (flushManifestImmediately)
                {
                    manifestSnap = CloneManifestLocked();
                    _manifestDirty = false;
                    if (_wikiDirty)
                    {
                        wikiSnap = new WikiEntityPack([.. _npcsByFolded.Values], [.. _itemsByFolded.Values]);
                        _wikiDirty = false;
                    }
                }
            }

            string safeKey = SanitizeKey(canonicalZoneKey);
            long delta = WriteGzipJson(Path.Combine(_zonesDir, $"{safeKey}.json.gz"), zoneCopy);
            if (wikiSnap is not null)
                delta += WriteGzipJson(Path.Combine(_cacheDir, "wiki-entities.json.gz"), wikiSnap);
            if (manifestSnap is not null)
                delta += WriteManifestFile(manifestSnap);
            AddDiskBytes(delta);
        }

        NotifyUpdated(CacheDataKind.Bis, canonicalZoneKey);
    }

    public void MergeWikiSummaries(IEnumerable<WikiEntitySummary> summaries, bool flushImmediately = false)
    {
        bool any = false;
        lock (_sync)
        {
            foreach (var s in summaries)
            {
                string f = NameMatcher.FoldName(s.Title);
                if (f.Length == 0) continue;
                if (s.Kind == WikiEntityKind.Npc)
                {
                    _npcsByFolded[f] = s;
                    IndexNpcAliasesLocked(f, s);
                }
                else
                {
                    _itemsByFolded[f] = s;
                    IndexItemAliasesLocked(s);
                }
                any = true;
            }
            if (any)
            {
                _wikiDirty = true;
                _manifest = _manifest with
                {
                    NpcSummaryCount = _npcsByFolded.Count,
                    ItemSummaryCount = _itemsByFolded.Count,
                };
                _manifestDirty = true;
            }
        }
        if (any)
        {
            if (flushImmediately)
                FlushPendingWrites();
            NotifyUpdated(CacheDataKind.Wiki, null);
        }
    }

    public void FlushPendingWrites()
    {
        lock (_ioLock)
        {
            WikiEntityPack? wikiSnap = null;
            GameDataManifest? manifestSnap = null;

            lock (_sync)
            {
                if (_wikiDirty)
                {
                    wikiSnap = new WikiEntityPack([.. _npcsByFolded.Values], [.. _itemsByFolded.Values]);
                    _wikiDirty = false;
                }
                if (_manifestDirty)
                {
                    manifestSnap = CloneManifestLocked();
                    _manifestDirty = false;
                }
            }

            if (wikiSnap is null && manifestSnap is null)
                return;

            long delta = 0;
            if (wikiSnap is not null)
                delta += WriteGzipJson(Path.Combine(_cacheDir, "wiki-entities.json.gz"), wikiSnap);
            if (manifestSnap is not null)
                delta += WriteManifestFile(manifestSnap);
            AddDiskBytes(delta);
        }
    }

    public void ClearAll()
    {
        lock (_ioLock)
        {
            lock (_sync)
            {
                _epics.Clear();
                _races = [.. RaceQuestParser.BuildFromSeedOnly()];
                _zoneIndex.Clear();
                _bisByZone.Clear();
                _npcsByFolded.Clear();
                _npcAliasesByFolded.Clear();
                _npcsByNoHash.Clear();
                _npcsByBase.Clear();
                _itemsByFolded.Clear();
                _itemAliasesByFolded.Clear();
                _bisVersion++;
                _rankedCache.Clear();
                _manifest = new GameDataManifest();
                _wikiDirty = false;
                _manifestDirty = false;
            }

            try
            {
                if (Directory.Exists(_cacheDir))
                    Directory.Delete(_cacheDir, recursive: true);
            }
            catch { }

            long remaining = MeasureDirectoryBytes(_cacheDir);
            lock (_sync)
            {
                _cachedDiskBytes = remaining;
            }
        }
        NotifyUpdated(CacheDataKind.Cleared, null);
    }

    private void NotifyUpdated(CacheDataKind kind, string? zoneKey)
    {
        CacheUpdatedDetailed?.Invoke(new CacheUpdateEvent(kind, zoneKey));
    }

    private GameDataManifest CloneManifestLocked() => _manifest with
    {
        CachedZoneBisUtc = new Dictionary<string, DateTimeOffset>(_manifest.CachedZoneBisUtc, StringComparer.OrdinalIgnoreCase),
    };

    private void AddDiskBytes(long delta)
    {
        if (delta == 0) return;
        lock (_sync)
        {
            _cachedDiskBytes = Math.Max(0, _cachedDiskBytes + delta);
        }
    }

    private long WriteManifestFile(GameDataManifest manifest)
    {
        string path = Path.Combine(_cacheDir, "manifest.json");
        long prev = File.Exists(path) ? new FileInfo(path).Length : 0;
        string json = JsonSerializer.Serialize(manifest, PrettyJsonOpts);
        FileStorage.WriteTextAtomic(path, json);
        long curr = File.Exists(path) ? new FileInfo(path).Length : 0;
        return curr - prev;
    }

    private static string SanitizeKey(string key)
    {
        var sb = new StringBuilder(key.Length);
        foreach (char c in key.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c) || c is '_' or '-')
                sb.Append(c);
        }
        return sb.Length > 0 ? sb.ToString() : "zone";
    }

    private static long MeasureDirectoryBytes(string dir)
    {
        long total = 0;
        try
        {
            if (!Directory.Exists(dir)) return 0;
            foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                total += new FileInfo(f).Length;
        }
        catch { }
        return total;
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

    private static long WriteGzipJson<T>(string path, T value)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        long prev = File.Exists(path) ? new FileInfo(path).Length : 0;
        string tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var fs = File.Create(tmp))
            using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
            {
                JsonSerializer.Serialize(gz, value, JsonOpts);
            }
            File.Move(tmp, path, overwrite: true);
            long curr = File.Exists(path) ? new FileInfo(path).Length : 0;
            return curr - prev;
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); }
            catch { }
        }
    }

    private static List<EpicStepTarget> SanitizeLegacyEpics(List<EpicStepTarget> epics)
    {
        if (epics.Count == 0) return epics;
        var result = new List<EpicStepTarget>(epics.Count);
        foreach (var step in epics)
        {
            string cleanNpc = NpcNameSanitizer.CleanSingleTrackLabel(step.TargetNpc);
            ZoneAliasRegistry.TryGetByBaseKey(step.CanonicalZoneKey, out var baseZid);
            if (string.IsNullOrEmpty(baseZid.BaseZoneKey))
                ZoneAliasRegistry.TryResolveByText(step.ZoneName, out baseZid);

            var disambiguated = EpicQuestParser.DisambiguateMultiPartZone(step.ZoneName, step.Summary, cleanNpc, baseZid);
            string nextKey = string.IsNullOrEmpty(disambiguated.BaseZoneKey) ? step.CanonicalZoneKey : disambiguated.BaseZoneKey;
            string nextZone = string.IsNullOrEmpty(disambiguated.CanonicalName) ? step.ZoneName : disambiguated.CanonicalName;

            if (cleanNpc == step.TargetNpc && nextKey == step.CanonicalZoneKey && nextZone == step.ZoneName)
                result.Add(step);
            else
                result.Add(step with { TargetNpc = cleanNpc, CanonicalZoneKey = nextKey, ZoneName = nextZone });
        }
        return result;
    }

    private static List<RaceQuestTarget> SanitizeLegacyRaces(List<RaceQuestTarget> races)
    {
        if (races.Count == 0) return races;
        var result = new List<RaceQuestTarget>(races.Count);
        foreach (var r in races)
        {
            if (r.TargetNpc.Equals("Tiam Khonsir", StringComparison.OrdinalIgnoreCase) &&
                !r.CanonicalZoneKey.Equals("erudnext", StringComparison.OrdinalIgnoreCase))
            {
                result.Add(r with { ZoneName = "Erudin", CanonicalZoneKey = "erudnext" });
            }
            else
            {
                result.Add(r);
            }
        }
        return result;
    }

    private static Dictionary<string, List<BisItemInfo>> SanitizeLegacyBisByZone(Dictionary<string, List<BisItemInfo>> byZone)
    {
        if (byZone.Count == 0) return byZone;
        var sanitized = new Dictionary<string, List<BisItemInfo>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (zoneKey, list) in byZone)
        {
            var next = new List<BisItemInfo>(list.Count);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in list)
            {
                var sources = NpcNameSanitizer.SplitAndCleanBisSources(item.DropNpc, item.ZoneName);
                if (sources.Count == 0)
                {
                    string clean = NpcNameSanitizer.CleanSingleTrackLabel(item.DropNpc);
                    string dedup = $"{item.Category}|{item.ItemName}|{clean}";
                    if (seen.Add(dedup))
                    {
                        next.Add(item with
                        {
                            DropNpc = clean,
                            NpcWikiTitle = string.IsNullOrEmpty(clean) ? null : clean,
                        });
                    }
                    continue;
                }

                foreach (var src in sources)
                {
                    string dedup = $"{item.Category}|{item.ItemName}|{src.CleanNpc}";
                    if (!seen.Add(dedup)) continue;
                    next.Add(item with
                    {
                        DropNpc = src.CleanNpc,
                        NpcWikiTitle = src.WikiTitle ?? src.CleanNpc,
                    });
                }
            }
            sanitized[zoneKey] = next;
        }
        return sanitized;
    }

    private static (Dictionary<string, List<BisItemInfo>> Remapped, Dictionary<string, string> KeyMap, List<string> DeletedKeys) RemapLegacyBisZoneKeys(
        Dictionary<string, List<BisItemInfo>> byZone)
    {
        if (byZone.Count == 0)
            return (byZone, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), []);

        var remapped = new Dictionary<string, List<BisItemInfo>>(StringComparer.OrdinalIgnoreCase);
        var seenPerZone = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var keyMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var deletedKeys = new List<string>();

        foreach (var (zoneKey, list) in byZone)
        {
            string targetKey = zoneKey;
            string? targetZoneName = null;
            if (!ZoneAliasRegistry.TryGetByBaseKey(zoneKey, out _))
            {
                string? sampleName = list.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.ZoneName))?.ZoneName;
                if ((sampleName is not null && ZoneAliasRegistry.TryResolveByText(sampleName, out var resolved)) ||
                    ZoneAliasRegistry.TryResolveByText(zoneKey.Replace('_', ' '), out resolved))
                {
                    targetKey = resolved.BaseZoneKey;
                    targetZoneName = resolved.CanonicalName;
                    if (!string.Equals(targetKey, zoneKey, StringComparison.OrdinalIgnoreCase))
                    {
                        keyMap[zoneKey] = targetKey;
                        deletedKeys.Add(zoneKey);
                    }
                }
            }

            if (!remapped.TryGetValue(targetKey, out var destList))
            {
                destList = new List<BisItemInfo>(list.Count);
                remapped[targetKey] = destList;
                seenPerZone[targetKey] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }
            var seen = seenPerZone[targetKey];

            foreach (var item in list)
            {
                string dedup = $"{item.Category}|{item.ItemName}|{item.DropNpc}";
                if (!seen.Add(dedup)) continue;
                destList.Add(targetZoneName is null
                    ? item
                    : item with { CanonicalZoneKey = targetKey, ZoneName = targetZoneName });
            }
        }

        return (remapped, keyMap, deletedKeys);
    }

    private void RebuildWikiSecondaryIndicesLocked()
    {
        _npcAliasesByFolded.Clear();
        _npcsByNoHash.Clear();
        _npcsByBase.Clear();
        _itemAliasesByFolded.Clear();

        foreach (var (folded, s) in _npcsByFolded)
            IndexNpcAliasesLocked(folded, s);
        foreach (var s in _itemsByFolded.Values)
            IndexItemAliasesLocked(s);
    }

    private void IndexNpcAliasesLocked(string titleFolded, WikiEntitySummary s)
    {
        RegisterNpcKeyLocked(titleFolded, s, isPrimaryTitle: true);
        if (s.Aliases is { Count: > 0 })
        {
            foreach (string alias in s.Aliases)
            {
                string af = NameMatcher.FoldName(alias);
                if (af.Length > 0)
                    RegisterNpcKeyLocked(af, s, isPrimaryTitle: false);
            }
        }
    }

    private void RegisterNpcKeyLocked(string folded, WikiEntitySummary s, bool isPrimaryTitle)
    {
        if (!isPrimaryTitle)
            _npcAliasesByFolded.TryAdd(folded, s);

        string plain = NameMatcher.PlainFromFolded(folded);
        if (plain.Length > 0 && plain != folded)
            _npcAliasesByFolded.TryAdd(plain, s);

        string noHash = NameMatcher.StripLeadingHash(plain);
        if (noHash.Length > 0)
            _npcsByNoHash.TryAdd(noHash, s);

        string baseName = NameMatcher.StripLeadingArticle(noHash);
        if (baseName.Length >= 3)
            _npcsByBase.TryAdd(baseName, s);
    }

    private void IndexItemAliasesLocked(WikiEntitySummary s)
    {
        if (s.Aliases is not { Count: > 0 }) return;
        foreach (string alias in s.Aliases)
        {
            string af = NameMatcher.FoldName(alias);
            if (af.Length > 0)
                _itemAliasesByFolded.TryAdd(af, s);
        }
    }

    private static bool NeedsWikiCleanup(WikiEntitySummary s)
    {
        if (NeedsMarkupCleanup(s.Title) || NeedsMarkupCleanup(s.ZoneText) ||
            NeedsMarkupCleanup(s.LocationText) || NeedsMarkupCleanup(s.SpecialText))
        {
            return true;
        }
        if (s.SummaryLines is not null)
        {
            foreach (string line in s.SummaryLines)
            {
                if (NeedsMarkupCleanup(line))
                    return true;
            }
        }
        return false;
    }

    private static bool NeedsMarkupCleanup(string? s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        return s.AsSpan().IndexOfAny("{[<&'\t\r\n") >= 0 ||
               s.Contains("  ", StringComparison.Ordinal) ||
               char.IsWhiteSpace(s[0]) ||
               char.IsWhiteSpace(s[^1]);
    }

    private static WikiEntitySummary SanitizeWikiSummaryAndTrack(WikiEntitySummary summary, ref bool modified)
    {
        var cleaned = SanitizeWikiSummary(summary);
        if (!ReferenceEquals(cleaned, summary) &&
            (!string.Equals(cleaned.Title, summary.Title, StringComparison.Ordinal) ||
             !string.Equals(cleaned.ZoneText, summary.ZoneText, StringComparison.Ordinal) ||
             !string.Equals(cleaned.LocationText, summary.LocationText, StringComparison.Ordinal) ||
             !string.Equals(cleaned.SpecialText, summary.SpecialText, StringComparison.Ordinal) ||
             cleaned.SummaryLines.Count != (summary.SummaryLines?.Count ?? 0) ||
             !cleaned.SummaryLines.SequenceEqual(summary.SummaryLines ?? [])))
        {
            modified = true;
        }
        return cleaned;
    }

    private static WikiEntitySummary SanitizeWikiSummary(WikiEntitySummary summary)
    {
        string rawTitle = summary.Title ?? string.Empty;
        string cleanTitle = EqlWikiClient.CleanWikiMarkup(rawTitle);
        if (string.IsNullOrEmpty(cleanTitle)) cleanTitle = rawTitle;

        var cleanLines = (summary.SummaryLines ?? [])
            .Select(EqlWikiClient.CleanWikiMarkup)
            .Where(l => !string.IsNullOrEmpty(l))
            .ToArray();

        return summary with
        {
            Title = cleanTitle,
            SummaryLines = cleanLines,
            ZoneText = EqlWikiClient.CleanWikiMarkup(summary.ZoneText),
            LocationText = EqlWikiClient.CleanWikiMarkup(summary.LocationText),
            SpecialText = EqlWikiClient.CleanWikiMarkup(summary.SpecialText),
        };
    }

    private sealed record WikiEntityPack(List<WikiEntitySummary> Npcs, List<WikiEntitySummary> Items);
}
