using System.Net;
using System.Net.Http;
using System.Text;
using EQLTracker.Core.Data;
using Xunit;

namespace EQLTracker.Tests;

public sealed class GameDataSyncServiceTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }

    private static string MakeTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"eql_sync_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public async Task SyncManualAsync_CurrentZoneNull_ReportsSyncNeedZone()
    {
        string tmp = MakeTempDir();
        try
        {
            var store = new GameDataCacheStore(tmp);
            using var handler = new StubHandler((_, _) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
            using var svc = new GameDataSyncService(store, handler);

            CacheSyncProgress? last = null;
            svc.ProgressChanged += p => last = p;

            bool started = await svc.SyncManualAsync(CacheSyncScope.CurrentZone, null);
            Assert.True(started);
            Assert.NotNull(last);
            Assert.False(last.IsRunning);
            Assert.Equal("SyncNeedZone", last.StatusKey);
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public async Task SyncManualAsync_ReturnsFalse_WhenAlreadyRunningOrDisposed()
    {
        string tmp = MakeTempDir();
        try
        {
            var store = new GameDataCacheStore(tmp);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var handler = new StubHandler(async (_, ct) =>
            {
                entered.TrySetResult();
                await gate.Task.WaitAsync(ct);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html></html>") };
            });
            var svc = new GameDataSyncService(store, handler);

            var first = svc.SyncManualAsync(CacheSyncScope.Epic, null);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.False(await svc.SyncManualAsync(CacheSyncScope.Epic, null));
            gate.SetResult();
            Assert.True(await first);

            svc.Dispose();
            Assert.False(await svc.SyncManualAsync(CacheSyncScope.Epic, null));
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public async Task SyncManualAsync_HttpTimeout_ReportsErrorNotCancelled()
    {
        string tmp = MakeTempDir();
        try
        {
            var store = new GameDataCacheStore(tmp);
            using var handler = new StubHandler((_, _) =>
                throw new TaskCanceledException("Simulated HttpClient timeout"));
            using var svc = new GameDataSyncService(store, handler);

            CacheSyncProgress? last = null;
            svc.ProgressChanged += p => last = p;

            bool started = await svc.SyncManualAsync(CacheSyncScope.Epic, null);
            Assert.True(started);
            Assert.NotNull(last);
            Assert.Equal("SyncError", last.StatusKey);
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public async Task SyncRacesAsync_DoesNotStampTimestamp_WhenAllRacePagesFail()
    {
        string tmp = MakeTempDir();
        try
        {
            var store = new GameDataCacheStore(tmp);
            using var handler = new StubHandler((req, _) =>
            {
                string path = req.RequestUri?.AbsolutePath ?? string.Empty;
                if (path == "/races/")
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""<a href="/races/dwarf/">Dwarf</a>""", Encoding.UTF8, "text/html"),
                    });
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
            });
            using var svc = new GameDataSyncService(store, handler);

            await svc.SyncManualAsync(CacheSyncScope.Races, null);
            Assert.Null(store.GetManifest().RacesUpdatedUtc);
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public async Task Dispose_WhileSyncInFlight_DoesNotThrowObjectDisposed()
    {
        string tmp = MakeTempDir();
        try
        {
            var store = new GameDataCacheStore(tmp);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var handler = new StubHandler(async (_, ct) =>
            {
                started.TrySetResult();
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
                return new HttpResponseMessage(HttpStatusCode.OK);
            });
            var svc = new GameDataSyncService(store, handler);

            var task = svc.SyncManualAsync(CacheSyncScope.Epic, null);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            svc.Dispose();

            bool ok = await task;
            Assert.True(ok);
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public async Task SyncZone_PropagatesIndexEraToUnlistedKunarkZone()
    {
        string tmp = MakeTempDir();
        try
        {
            var store = new GameDataCacheStore(tmp);
            store.SaveZoneIndex([
                new ZoneIndexEntry("Mystery Kunark Isle", "mystery-kunark", "mysterykunark", false, ExpansionEra.Kunark, 55),
            ]);

            using var handler = new StubHandler((req, _) =>
            {
                string url = req.RequestUri?.ToString() ?? string.Empty;
                if (url.Contains("/zones/mystery-kunark/", StringComparison.Ordinal))
                {
                    const string html = """
                        <section class="panel"><h2>Top Weapons</h2>
                          <ol><li class="loot-row" data-loot-name="Kunark Test Blade"><div class="rank">1</div><div class="loot-source">Test Boss</div></li></ol>
                        </section>
                        <script id="zoneTooltipData" type="application/json">
                        {"itemTips":{"Kunark Test Blade":{"flags":"MAGIC","lines":["Slot: PRIMARY","DMG: 20","Atk Delay: 25"]}}}
                        </script>
                        """;
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(html, Encoding.UTF8, "text/html"),
                    });
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"eqldrops":{"rows":[]}}""", Encoding.UTF8, "application/json"),
                });
            });
            using var svc = new GameDataSyncService(store, handler);

            await svc.SyncManualAsync(CacheSyncScope.Bis, null);
            var items = store.GetBisForZone("mysterykunark", BisEraMode.Kunark55);
            var blade = Assert.Single(items);
            Assert.Equal(ExpansionEra.Kunark, blade.Era);
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void PrioritizeZone_IgnoresNullBlankAndAlreadyCached()
    {
        string tmp = MakeTempDir();
        try
        {
            var store = new GameDataCacheStore(tmp);
            store.SaveZoneBis("sebilis", [], [], flushManifestImmediately: true);
            using var handler = new StubHandler((_, _) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
            using var svc = new GameDataSyncService(store, handler);

            svc.PrioritizeZone(null);
            svc.PrioritizeZone(new ZoneIdentity("", "", "", "", "", ZoneInstanceMode.Normal, ""));
            svc.PrioritizeZone(new ZoneIdentity("sebilis", "sebilis", "Old Sebilis", "sebilis", "Old Sebilis", ZoneInstanceMode.Normal, "sebilis"));
            svc.PrioritizeZone(new ZoneIdentity("chardok", "chardok", "Chardok", "chardok", "Chardok", ZoneInstanceMode.Normal, "chardok"));
            svc.PrioritizeZone(new ZoneIdentity("chardok", "chardok", "Chardok", "chardok", "Chardok", ZoneInstanceMode.Normal, "chardok"));
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }
}
