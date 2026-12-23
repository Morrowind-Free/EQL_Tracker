using System.Collections.Concurrent;
using System.Net;

namespace EQLTracker.Core.Data;

/// <summary>
/// Polite, rate-limited background and on-demand synchronization service for EPIC, Race, BiS, and Wiki cache.
/// P0: EPIC + ZoneIndex + RaceIndex; P1: current player zone priority;
/// P2: background warmup prioritizing Kunark Lv55 endgame &amp; Raid zones first.
/// </summary>
public sealed class GameDataSyncService : IDisposable
{
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromDays(7);
    private const string BaseToolsUrl = "https://eqlegendstools.com";

    private static readonly string[] HighPriorityZoneKeys =
    [
        "veeshan", "sebilis", "chardok", "charasis", "karnor", "skyfire", "citymist", "burningwood",
        "airplane", "fearplane", "hateplane", "soldungb", "permafrost", "hole", "gukbottom", "nektropos",
    ];

    private readonly GameDataCacheStore _store;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _rateGate = new(1, 1);
    private readonly ConcurrentQueue<ZoneIdentity> _priorityZones = new();
    private readonly HashSet<string> _priorityKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();

    private CancellationTokenSource? _bgCts;
    private CancellationTokenSource? _manualCts;
    private Task? _bgTask;
    private bool _backgroundEnabled;
    private bool _disposed;
    private int _inFlightOps;
    private bool _resourcesDisposed;
    private long _lastRequestTicks;

    private const int MaxPriorityZones = 16;

    public event Action<CacheSyncProgress>? ProgressChanged;

    public GameDataSyncService(GameDataCacheStore store, HttpMessageHandler? handler = null)
    {
        _store = store;
        var effectiveHandler = handler ?? new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
        };
        _http = new HttpClient(effectiveHandler)
        {
            Timeout = TimeSpan.FromSeconds(15),
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("EQLTracker/1.1 (+https://github.com/Morrowind-Free/EQL_Tracker)");
    }

    public bool IsManualSyncRunning
    {
        get { lock (_sync) return _manualCts is not null; }
    }

    public void SetBackgroundWarmupEnabled(bool enabled)
    {
        lock (_sync)
        {
            if (_disposed || _backgroundEnabled == enabled) return;
            _backgroundEnabled = enabled;
            if (enabled)
            {
                var cts = new CancellationTokenSource();
                var prev = _bgTask;
                _bgCts = cts;
                _inFlightOps++;
                _bgTask = Task.Run(async () =>
                {
                    try
                    {
                        if (prev is not null)
                        {
                            try { await prev.ConfigureAwait(false); } catch { }
                        }
                        if (!cts.IsCancellationRequested)
                            await RunBackgroundWarmupAsync(cts.Token).ConfigureAwait(false);
                    }
                    finally
                    {
                        cts.Dispose();
                        ReleaseOp();
                    }
                });
            }
            else
            {
                _bgCts?.Cancel();
                _bgCts = null;
            }
        }
    }

    public void PrioritizeZone(ZoneIdentity? zone)
    {
        if (zone is null || string.IsNullOrWhiteSpace(zone.BaseZoneKey))
            return;

        if (_store.HasBisForZone(zone.BaseZoneKey, DefaultTtl))
            return;

        lock (_sync)
        {
            if (_disposed || _priorityKeys.Count >= MaxPriorityZones || !_priorityKeys.Add(zone.BaseZoneKey))
                return;
            _priorityZones.Enqueue(zone);
        }
    }

    public async Task<bool> SyncManualAsync(CacheSyncScope scope, ZoneIdentity? currentZone, CancellationToken externalCt = default)
    {
        CancellationTokenSource cts;
        lock (_sync)
        {
            if (_disposed || _manualCts is not null)
                return false;
            cts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
            _manualCts = cts;
            _inFlightOps++;
        }

        var ct = cts.Token;
        try
        {
            ReportProgress(true, scope, "SyncStarting", string.Empty, 0, 1);

            if (scope == CacheSyncScope.CurrentZone && currentZone is null)
            {
                ReportProgress(false, scope, "SyncNeedZone", string.Empty, 0, 1);
                return true;
            }

            if (scope is CacheSyncScope.Epic or CacheSyncScope.All)
            {
                ReportProgress(true, scope, "SyncFetchingEpic", "eqlegendstools.com/epic-quests", 0, 3);
                await SyncEpicsAsync(ct).ConfigureAwait(false);
            }

            if (scope is CacheSyncScope.Races or CacheSyncScope.All)
            {
                ReportProgress(true, scope, "SyncFetchingRaces", "eqlegendstools.com/races", 1, 3);
                await SyncRacesAsync(ct).ConfigureAwait(false);
            }

            if (scope is CacheSyncScope.CurrentZone && currentZone is not null)
            {
                int totalSteps = _store.GetAllEpics().Count == 0 ? 3 : 2;
                int step = 0;
                if (_store.GetAllEpics().Count == 0)
                {
                    ReportProgress(true, scope, "SyncFetchingEpic", "eqlegendstools.com/epic-quests", step++, totalSteps);
                    await SyncEpicsAsync(ct).ConfigureAwait(false);
                }
                ReportProgress(true, scope, "SyncFetchingZone", currentZone.CanonicalName, step++, totalSteps);
                await EnsureZoneIndexAsync(ct).ConfigureAwait(false);
                await SyncZoneBisAndWikiAsync(currentZone, force: true, flushImmediately: true, ct).ConfigureAwait(false);
                ReportProgress(false, scope, "SyncDone", currentZone.CanonicalName, totalSteps, totalSteps);
                return true;
            }

            if (scope is CacheSyncScope.Bis or CacheSyncScope.All)
            {
                await EnsureZoneIndexAsync(ct).ConfigureAwait(false);
                var zones = OrderZonesByEndgamePriority(_store.GetZoneIndex());
                int total = Math.Max(1, zones.Count);
                for (int i = 0; i < zones.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var z = zones[i];
                    ReportProgress(true, scope, "SyncFetchingBis", z.ZoneName, i, total);
                    await SyncZoneByEntryAsync(z, fetchNpcWiki: scope == CacheSyncScope.All, flushImmediately: false, ct).ConfigureAwait(false);
                }
            }

            if (scope == CacheSyncScope.WikiEntities)
            {
                await SyncKnownWikiEntitiesAsync(currentZone, ct).ConfigureAwait(false);
            }

            _store.FlushPendingWrites();
            ReportProgress(false, scope, "SyncDone", string.Empty, 1, 1);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _store.FlushPendingWrites();
            ReportProgress(false, scope, "SyncCancelled", string.Empty, 0, 1);
            return true;
        }
        catch (Exception ex)
        {
            _store.FlushPendingWrites();
            ReportProgress(false, scope, "SyncError", ex.Message, 0, 1, ex.Message);
            return true;
        }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_manualCts, cts))
                    _manualCts = null;
            }
            cts.Dispose();
            ReleaseOp();
        }
    }

    public void CancelManualSync()
    {
        lock (_sync)
        {
            _manualCts?.Cancel();
        }
    }

    public async Task<WikiEntitySummary?> FetchSingleEntityAsync(string title, bool isItem, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        var existing = isItem ? _store.FindItem(title) : _store.FindNpc(title);
        if (existing is not null) return existing;

        lock (_sync)
        {
            if (_disposed) return null;
            _inFlightOps++;
        }
        try
        {
            await ThrottleAsync(250, ct).ConfigureAwait(false);
            var fetched = await EqlWikiClient.FetchSummariesBatchAsync(_http, [title], ct).ConfigureAwait(false);
            if (fetched.Count > 0)
            {
                _store.MergeWikiSummaries(fetched, flushImmediately: true);
                string folded = Tracking.NameMatcher.FoldName(title);
                var exact = fetched.FirstOrDefault(f => string.Equals(Tracking.NameMatcher.FoldName(f.Title), folded, StringComparison.Ordinal));
                return exact ?? (fetched.Count == 1 ? fetched[0] : null);
            }
            return null;
        }
        finally
        {
            ReleaseOp();
        }
    }

    private async Task RunBackgroundWarmupAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(2500, ct).ConfigureAwait(false);

            var manifest = _store.GetManifest();
            if (manifest.EpicUpdatedUtc is null || DateTimeOffset.UtcNow - manifest.EpicUpdatedUtc.Value > DefaultTtl)
                await SafeRun(() => SyncEpicsAsync(ct), ct).ConfigureAwait(false);

            if (manifest.ZoneIndexUpdatedUtc is null || DateTimeOffset.UtcNow - manifest.ZoneIndexUpdatedUtc.Value > DefaultTtl)
                await SafeRun(() => EnsureZoneIndexAsync(ct), ct).ConfigureAwait(false);

            if (manifest.RacesUpdatedUtc is null || DateTimeOffset.UtcNow - manifest.RacesUpdatedUtc.Value > DefaultTtl)
                await SafeRun(() => SyncRacesAsync(ct), ct).ConfigureAwait(false);

            int zonesSinceFlush = 0;
            while (!ct.IsCancellationRequested)
            {
                if (_priorityZones.TryDequeue(out var pz))
                {
                    lock (_sync) _priorityKeys.Remove(pz.BaseZoneKey);
                    await SafeRun(() => SyncZoneBisAndWikiAsync(pz, force: false, flushImmediately: true, ct), ct).ConfigureAwait(false);
                    zonesSinceFlush = 0;
                    continue;
                }

                var nextUnwarmed = FindNextUnwarmedZone();
                if (nextUnwarmed is not null)
                {
                    await SafeRun(() => SyncZoneByEntryAsync(nextUnwarmed, fetchNpcWiki: true, flushImmediately: false, ct), ct).ConfigureAwait(false);
                    zonesSinceFlush++;
                    if (zonesSinceFlush >= 4)
                    {
                        _store.FlushPendingWrites();
                        zonesSinceFlush = 0;
                    }
                    await Task.Delay(650, ct).ConfigureAwait(false);
                    continue;
                }

                if (zonesSinceFlush > 0)
                {
                    _store.FlushPendingWrites();
                    zonesSinceFlush = 0;
                }
                await Task.Delay(4000, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _store.FlushPendingWrites();
        }
    }

    private ZoneIndexEntry? FindNextUnwarmedZone()
    {
        var ordered = OrderZonesByEndgamePriority(_store.GetZoneIndex());
        foreach (var entry in ordered)
        {
            if (!_store.HasBisForZone(entry.CanonicalZoneKey, DefaultTtl))
                return entry;
        }
        return null;
    }

    private static IReadOnlyList<ZoneIndexEntry> OrderZonesByEndgamePriority(IReadOnlyList<ZoneIndexEntry> zones)
    {
        if (zones.Count <= 1) return zones;

        return zones.OrderBy(z =>
        {
            int hi = Array.FindIndex(HighPriorityZoneKeys, k => k.Equals(z.CanonicalZoneKey, StringComparison.OrdinalIgnoreCase));
            if (hi >= 0) return hi;
            if (z.Era == ExpansionEra.Kunark) return 100 + (100 - z.LevelMax);
            return 300 + (z.HasRaidFlag ? 0 : 100) + (100 - z.LevelMax);
        }).ToArray();
    }

    private async Task SyncEpicsAsync(CancellationToken ct)
    {
        string html = await FetchStringPoliteAsync($"{BaseToolsUrl}/epic-quests/", ct).ConfigureAwait(false);
        var epics = EpicQuestParser.ParseHtml(html);
        if (epics.Count > 0)
            _store.SaveEpics(epics);
    }

    private async Task SyncRacesAsync(CancellationToken ct)
    {
        string indexHtml = await FetchStringPoliteAsync($"{BaseToolsUrl}/races/", ct).ConfigureAwait(false);
        var raceSlugs = RaceQuestParser.ParseRaceIndex(indexHtml);
        var pages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (slug, _) in raceSlugs)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                pages[slug] = await FetchStringPoliteAsync($"{BaseToolsUrl}/races/{slug}/", ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }
        }

        if (pages.Count > 0)
        {
            var races = RaceQuestParser.BuildFromLivePages(pages);
            _store.SaveRaces(races);
        }
    }

    private async Task EnsureZoneIndexAsync(CancellationToken ct)
    {
        if (_store.GetZoneIndex().Count > 0 &&
            _store.GetManifest().ZoneIndexUpdatedUtc is { } dt &&
            DateTimeOffset.UtcNow - dt <= DefaultTtl)
        {
            return;
        }

        string html = await FetchStringPoliteAsync($"{BaseToolsUrl}/zones/", ct).ConfigureAwait(false);
        var zones = BisZoneParser.ParseZoneIndex(html);
        if (zones.Count > 0)
            _store.SaveZoneIndex(zones);
    }

    private async Task SyncZoneBisAndWikiAsync(ZoneIdentity zone, bool force, bool flushImmediately, CancellationToken ct)
    {
        if (!force && _store.HasBisForZone(zone.BaseZoneKey, DefaultTtl))
            return;

        var index = _store.GetZoneIndex();
        var match = index.FirstOrDefault(z =>
            string.Equals(z.CanonicalZoneKey, zone.BaseZoneKey, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(z.Slug, zone.ToolsSlug, StringComparison.OrdinalIgnoreCase));

        string slug = match?.Slug ?? (index.Count == 0 ? zone.ToolsSlug : string.Empty);
        string zoneName = match?.ZoneName ?? zone.CanonicalName;
        bool hasRaidFlag = match?.HasRaidFlag ?? (zone.Mode == ZoneInstanceMode.Raid);

        await SyncZoneInternalAsync(zone.BaseZoneKey, zoneName, slug, hasRaidFlag, match?.Era, zone.WikiTitle, fetchNpcWiki: true, forceRefreshWiki: force, flushImmediately, ct).ConfigureAwait(false);
    }

    private async Task SyncZoneByEntryAsync(ZoneIndexEntry entry, bool fetchNpcWiki, bool flushImmediately, CancellationToken ct)
    {
        ZoneAliasRegistry.TryResolveByText(entry.ZoneName, out var zid);
        string wikiTitle = string.IsNullOrWhiteSpace(zid.WikiTitle) ? entry.ZoneName : zid.WikiTitle;
        await SyncZoneInternalAsync(entry.CanonicalZoneKey, entry.ZoneName, entry.Slug, entry.HasRaidFlag, entry.Era, wikiTitle, fetchNpcWiki, forceRefreshWiki: false, flushImmediately, ct).ConfigureAwait(false);
    }

    private async Task SyncZoneInternalAsync(
        string canonicalKey,
        string zoneName,
        string slug,
        bool hasRaidFlag,
        ExpansionEra? indexEra,
        string wikiZoneTitle,
        bool fetchNpcWiki,
        bool forceRefreshWiki,
        bool flushImmediately,
        CancellationToken ct)
    {
        string? html = null;
        if (!string.IsNullOrEmpty(slug))
            html = await TryFetchStringPoliteAsync($"{BaseToolsUrl}/zones/{slug}/", ct).ConfigureAwait(false);

        if (!string.IsNullOrEmpty(html))
        {
            await ThrottleAsync(300, ct).ConfigureAwait(false);
            var wikiDrops = await EqlWikiClient.FetchZoneDropsAsync(_http, wikiZoneTitle, ct).ConfigureAwait(false);
            var (bisItems, itemSummaries) = BisZoneParser.ParseZonePage(html, zoneName, slug, hasRaidFlag, wikiDrops, indexEra, canonicalKey);
            _store.SaveZoneBis(canonicalKey, bisItems, itemSummaries, flushManifestImmediately: flushImmediately);
        }
        else
        {
            // Safe city zones without loot pages still get marked checked so Wiki NPC sync proceeds cleanly
            _store.SaveZoneBis(canonicalKey, [], [], flushManifestImmediately: flushImmediately);
        }

        if (fetchNpcWiki)
        {
            var npcTitles = forceRefreshWiki
                ? _store.GetAllNpcTitlesForZone(canonicalKey, maxCount: 40)
                : _store.GetMissingNpcTitlesForZone(canonicalKey, maxCount: 30);
            if (npcTitles.Count > 0)
            {
                await ThrottleAsync(350, ct).ConfigureAwait(false);
                var summaries = await EqlWikiClient.FetchSummariesBatchAsync(_http, npcTitles, ct).ConfigureAwait(false);
                if (summaries.Count > 0)
                    _store.MergeWikiSummaries(summaries, flushImmediately: flushImmediately);
            }
        }
    }

    private async Task SyncKnownWikiEntitiesAsync(ZoneIdentity? currentZone, CancellationToken ct)
    {
        var titles = new List<string>();
        if (currentZone is not null)
            titles.AddRange(_store.GetMissingNpcTitlesForZone(currentZone.BaseZoneKey, 50));

        if (titles.Count < 50)
        {
            foreach (var epic in _store.GetAllEpics())
            {
                if (!string.IsNullOrWhiteSpace(epic.NpcWikiTitle) && _store.FindNpc(epic.NpcWikiTitle) is null)
                {
                    titles.Add(epic.NpcWikiTitle);
                    if (titles.Count >= 150) break;
                }
            }
        }

        var distinct = titles.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        int total = Math.Max(1, distinct.Count);
        for (int i = 0; i < distinct.Count; i += 50)
        {
            ct.ThrowIfCancellationRequested();
            ReportProgress(true, CacheSyncScope.WikiEntities, "SyncFetchingWiki", $"{i}/{total}", i, total);
            var batch = distinct.Skip(i).Take(50).ToList();
            await ThrottleAsync(350, ct).ConfigureAwait(false);
            var summaries = await EqlWikiClient.FetchSummariesBatchAsync(_http, batch, ct).ConfigureAwait(false);
            if (summaries.Count > 0)
                _store.MergeWikiSummaries(summaries, flushImmediately: false);
        }
    }

    private async Task<string> FetchStringPoliteAsync(string url, CancellationToken ct)
    {
        await ThrottleAsync(350, ct).ConfigureAwait(false);
        using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        return await EqlWikiClient.ReadBoundedStringAsync(resp, EqlWikiClient.MaxHttpResponseBytes, ct).ConfigureAwait(false);
    }

    private async Task<string?> TryFetchStringPoliteAsync(string url, CancellationToken ct)
    {
        await ThrottleAsync(350, ct).ConfigureAwait(false);
        using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound)
            return null;
        resp.EnsureSuccessStatusCode();
        return await EqlWikiClient.ReadBoundedStringAsync(resp, EqlWikiClient.MaxHttpResponseBytes, ct).ConfigureAwait(false);
    }

    private async Task ThrottleAsync(int minGapMs, CancellationToken ct)
    {
        await _rateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            long elapsedMs = Environment.TickCount64 - _lastRequestTicks;
            if (elapsedMs < minGapMs)
                await Task.Delay((int)(minGapMs - elapsedMs), ct).ConfigureAwait(false);
            _lastRequestTicks = Environment.TickCount64;
        }
        finally
        {
            _rateGate.Release();
        }
    }

    private static async Task SafeRun(Func<Task> action, CancellationToken ct)
    {
        try { await action().ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { }
    }

    private void ReportProgress(bool running, CacheSyncScope scope, string statusKey, string detail, int completed, int total, string? error = null)
    {
        ProgressChanged?.Invoke(new CacheSyncProgress(running, scope, statusKey, detail, completed, total, error));
    }

    private void ReleaseOp()
    {
        bool disposeResources = false;
        lock (_sync)
        {
            _inFlightOps = Math.Max(0, _inFlightOps - 1);
            if (_disposed && _inFlightOps == 0 && !_resourcesDisposed)
            {
                _resourcesDisposed = true;
                disposeResources = true;
            }
        }
        if (disposeResources)
        {
            _http.Dispose();
            _rateGate.Dispose();
        }
    }

    public void Dispose()
    {
        bool disposeNow = false;
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            _bgCts?.Cancel();
            _bgCts = null;
            _manualCts?.Cancel();
            if (_inFlightOps == 0 && !_resourcesDisposed)
            {
                _resourcesDisposed = true;
                disposeNow = true;
            }
        }
        _store.FlushPendingWrites();
        if (disposeNow)
        {
            _http.Dispose();
            _rateGate.Dispose();
        }
    }
}
