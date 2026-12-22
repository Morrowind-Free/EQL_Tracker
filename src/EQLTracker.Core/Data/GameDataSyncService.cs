using System.Collections.Concurrent;
using System.Net;

namespace EQLTracker.Core.Data;

/// <summary>
/// Polite, rate-limited background and on-demand synchronization service for EPIC, Race, BiS, and Wiki cache.
/// P0: EPIC + ZoneIndex + RaceIndex; P1: current player zone priority; P2: background warmup.
/// </summary>
public sealed class GameDataSyncService : IDisposable
{
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromDays(7);
    private const string BaseToolsUrl = "https://eqlegendstools.com";

    private readonly GameDataCacheStore _store;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _rateGate = new(1, 1);
    private readonly ConcurrentQueue<ZoneIdentity> _priorityZones = new();
    private readonly object _sync = new();

    private CancellationTokenSource? _bgCts;
    private CancellationTokenSource? _manualCts;
    private Task? _bgTask;
    private bool _backgroundEnabled;
    private bool _disposed;
    private long _lastRequestTicks;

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
                _bgCts = new CancellationTokenSource();
                var token = _bgCts.Token;
                _bgTask = Task.Run(() => RunBackgroundWarmupAsync(token), token);
            }
            else
            {
                _bgCts?.Cancel();
                _bgCts?.Dispose();
                _bgCts = null;
            }
        }
    }

    public void PrioritizeZone(ZoneIdentity? zone)
    {
        if (zone is null || string.IsNullOrWhiteSpace(zone.BaseZoneKey))
            return;

        if (!_store.HasBisForZone(zone.BaseZoneKey, DefaultTtl))
            _priorityZones.Enqueue(zone);
    }

    public async Task SyncManualAsync(CacheSyncScope scope, ZoneIdentity? currentZone, CancellationToken externalCt = default)
    {
        CancellationTokenSource? cts;
        lock (_sync)
        {
            if (_disposed || _manualCts is not null)
                return;
            _manualCts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
            cts = _manualCts;
        }

        var ct = cts.Token;
        try
        {
            ReportProgress(true, scope, "SyncStarting", string.Empty, 0, 1);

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
                ReportProgress(true, scope, "SyncFetchingZone", currentZone.CanonicalName, 0, 2);
                await EnsureZoneIndexAsync(ct).ConfigureAwait(false);
                await SyncZoneBisAndWikiAsync(currentZone, force: true, ct).ConfigureAwait(false);
                ReportProgress(false, scope, "SyncDone", currentZone.CanonicalName, 2, 2);
                return;
            }

            if (scope is CacheSyncScope.Bis or CacheSyncScope.All)
            {
                await EnsureZoneIndexAsync(ct).ConfigureAwait(false);
                var zones = _store.GetZoneIndex();
                int total = Math.Max(1, zones.Count);
                for (int i = 0; i < zones.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var z = zones[i];
                    ReportProgress(true, scope, "SyncFetchingBis", z.ZoneName, i, total);
                    await SyncZoneByEntryAsync(z, fetchNpcWiki: scope == CacheSyncScope.All, ct).ConfigureAwait(false);
                }
            }

            if (scope == CacheSyncScope.WikiEntities)
            {
                await SyncKnownWikiEntitiesAsync(currentZone, ct).ConfigureAwait(false);
            }

            ReportProgress(false, scope, "SyncDone", string.Empty, 1, 1);
        }
        catch (OperationCanceledException)
        {
            ReportProgress(false, scope, "SyncCancelled", string.Empty, 0, 1);
        }
        catch (Exception ex)
        {
            ReportProgress(false, scope, "SyncError", ex.Message, 0, 1, ex.Message);
        }
        finally
        {
            lock (_sync)
            {
                _manualCts?.Dispose();
                _manualCts = null;
            }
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

        await ThrottleAsync(ct).ConfigureAwait(false);
        var fetched = await EqlWikiClient.FetchSummariesBatchAsync(_http, [title], ct).ConfigureAwait(false);
        if (fetched.Count > 0)
        {
            _store.MergeWikiSummaries(fetched);
            return fetched[0];
        }
        return null;
    }

    private async Task RunBackgroundWarmupAsync(CancellationToken ct)
    {
        try
        {
            // Small initial delay so app startup & memory locate get full CPU priority
            await Task.Delay(2500, ct).ConfigureAwait(false);

            var manifest = _store.GetManifest();
            if (manifest.EpicUpdatedUtc is null || DateTimeOffset.UtcNow - manifest.EpicUpdatedUtc.Value > DefaultTtl)
                await SafeRun(() => SyncEpicsAsync(ct)).ConfigureAwait(false);

            if (manifest.ZoneIndexUpdatedUtc is null || DateTimeOffset.UtcNow - manifest.ZoneIndexUpdatedUtc.Value > DefaultTtl)
                await SafeRun(() => EnsureZoneIndexAsync(ct)).ConfigureAwait(false);

            if (manifest.RacesUpdatedUtc is null || DateTimeOffset.UtcNow - manifest.RacesUpdatedUtc.Value > DefaultTtl)
                await SafeRun(() => SyncRacesAsync(ct)).ConfigureAwait(false);

            // Process priority zones first, then slowly warm remaining zones
            while (!ct.IsCancellationRequested)
            {
                if (_priorityZones.TryDequeue(out var pz))
                {
                    await SafeRun(() => SyncZoneBisAndWikiAsync(pz, force: false, ct)).ConfigureAwait(false);
                    continue;
                }

                var nextUnwarmed = FindNextUnwarmedZone();
                if (nextUnwarmed is not null)
                {
                    await SafeRun(() => SyncZoneByEntryAsync(nextUnwarmed, fetchNpcWiki: true, ct)).ConfigureAwait(false);
                    await Task.Delay(450, ct).ConfigureAwait(false);
                    continue;
                }

                await Task.Delay(3000, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown/toggle off
        }
    }

    private ZoneIndexEntry? FindNextUnwarmedZone()
    {
        var index = _store.GetZoneIndex();
        foreach (var entry in index)
        {
            if (!_store.HasBisForZone(entry.CanonicalZoneKey, DefaultTtl))
                return entry;
        }
        return null;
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
            catch (OperationCanceledException) { throw; }
            catch { }
        }

        var races = RaceQuestParser.BuildFromLivePages(pages);
        _store.SaveRaces(races);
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

    private async Task SyncZoneBisAndWikiAsync(ZoneIdentity zone, bool force, CancellationToken ct)
    {
        if (!force && _store.HasBisForZone(zone.BaseZoneKey, DefaultTtl))
            return;

        var index = _store.GetZoneIndex();
        var match = index.FirstOrDefault(z =>
            string.Equals(z.CanonicalZoneKey, zone.BaseZoneKey, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(z.Slug, zone.ToolsSlug, StringComparison.OrdinalIgnoreCase));

        string slug = match?.Slug ?? zone.ToolsSlug;
        string zoneName = match?.ZoneName ?? zone.CanonicalName;
        bool hasRaidFlag = match?.HasRaidFlag ?? (zone.Mode == ZoneInstanceMode.Raid);

        if (!string.IsNullOrEmpty(slug))
        {
            await SyncZoneInternalAsync(zone.BaseZoneKey, zoneName, slug, hasRaidFlag, zone.WikiTitle, fetchNpcWiki: true, ct).ConfigureAwait(false);
        }
    }

    private async Task SyncZoneByEntryAsync(ZoneIndexEntry entry, bool fetchNpcWiki, CancellationToken ct)
    {
        ZoneAliasRegistry.TryResolveByText(entry.ZoneName, out var zid);
        string wikiTitle = string.IsNullOrWhiteSpace(zid.WikiTitle) ? entry.ZoneName : zid.WikiTitle;
        await SyncZoneInternalAsync(entry.CanonicalZoneKey, entry.ZoneName, entry.Slug, entry.HasRaidFlag, wikiTitle, fetchNpcWiki, ct).ConfigureAwait(false);
    }

    private async Task SyncZoneInternalAsync(
        string canonicalKey,
        string zoneName,
        string slug,
        bool hasRaidFlag,
        string wikiZoneTitle,
        bool fetchNpcWiki,
        CancellationToken ct)
    {
        string html = await FetchStringPoliteAsync($"{BaseToolsUrl}/zones/{slug}/", ct).ConfigureAwait(false);
        await ThrottleAsync(ct).ConfigureAwait(false);
        var wikiDrops = await EqlWikiClient.FetchZoneDropsAsync(_http, wikiZoneTitle, ct).ConfigureAwait(false);

        var (bisItems, itemSummaries) = BisZoneParser.ParseZonePage(html, zoneName, slug, hasRaidFlag, wikiDrops);
        _store.SaveZoneBis(canonicalKey, bisItems, itemSummaries);

        if (fetchNpcWiki)
        {
            var missingNpcs = _store.GetMissingNpcTitlesForZone(canonicalKey, maxCount: 30);
            if (missingNpcs.Count > 0)
            {
                await ThrottleAsync(ct).ConfigureAwait(false);
                var summaries = await EqlWikiClient.FetchSummariesBatchAsync(_http, missingNpcs, ct).ConfigureAwait(false);
                if (summaries.Count > 0)
                    _store.MergeWikiSummaries(summaries);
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
            await ThrottleAsync(ct).ConfigureAwait(false);
            var summaries = await EqlWikiClient.FetchSummariesBatchAsync(_http, batch, ct).ConfigureAwait(false);
            if (summaries.Count > 0)
                _store.MergeWikiSummaries(summaries);
        }
    }

    private async Task<string> FetchStringPoliteAsync(string url, CancellationToken ct)
    {
        await ThrottleAsync(ct).ConfigureAwait(false);
        using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    private async Task ThrottleAsync(CancellationToken ct)
    {
        await _rateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            long elapsedMs = (Environment.TickCount64 - _lastRequestTicks);
            if (elapsedMs < 350)
                await Task.Delay((int)(350 - elapsedMs), ct).ConfigureAwait(false);
            _lastRequestTicks = Environment.TickCount64;
        }
        finally
        {
            _rateGate.Release();
        }
    }

    private static async Task SafeRun(Func<Task> action)
    {
        try { await action().ConfigureAwait(false); }
        catch (OperationCanceledException) { throw; }
        catch { /* Swallow transient network errors in silent background warmup */ }
    }

    private void ReportProgress(bool running, CacheSyncScope scope, string statusKey, string detail, int completed, int total, string? error = null)
    {
        ProgressChanged?.Invoke(new CacheSyncProgress(running, scope, statusKey, detail, completed, total, error));
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            _bgCts?.Cancel();
            _bgCts?.Dispose();
            _bgCts = null;
            _manualCts?.Cancel();
            _manualCts?.Dispose();
            _manualCts = null;
        }
        _http.Dispose();
        _rateGate.Dispose();
    }
}
