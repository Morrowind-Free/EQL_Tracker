using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using EQLTracker.Core.Updates;
using Xunit;

namespace EQLTracker.Tests;

public sealed class AppUpdateServiceTests
{
    private sealed class StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }

    private static string MakeTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"eql_upd_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void TryParseVersion_NormalizesPrefixesPreReleasesAndPartCounts()
    {
        Assert.True(AppUpdateService.TryParseVersion("v1.2.0", out var v120));
        Assert.True(AppUpdateService.TryParseVersion("1.2", out var v12));
        Assert.True(AppUpdateService.TryParseVersion("1.2.1-beta.1+abc", out var v121));
        Assert.Equal(v120, v12);
        Assert.True(v121 > v120);
        Assert.False(AppUpdateService.TryParseVersion("not-a-version", out _));
    }

    [Fact]
    public void UrlAllowlists_AcceptOnlyOfficialRepoAndGitHubReleaseCdnOverHttps()
    {
        Assert.True(AppUpdateService.IsAllowedApiOrReleaseUrl("https://api.github.com/repos/Morrowind-Free/EQL_Tracker/releases/latest"));
        Assert.True(AppUpdateService.IsAllowedApiOrReleaseUrl("https://github.com/Morrowind-Free/EQL_Tracker/releases/tag/v1.2.0"));
        Assert.False(AppUpdateService.IsAllowedApiOrReleaseUrl("http://api.github.com/repos/Morrowind-Free/EQL_Tracker/releases/latest"));
        Assert.False(AppUpdateService.IsAllowedApiOrReleaseUrl("https://api.github.com/repos/Other/Repo/releases/latest"));
        Assert.False(AppUpdateService.IsAllowedApiOrReleaseUrl("https://evil.example.com/repos/Morrowind-Free/EQL_Tracker/releases/latest"));

        Assert.True(AppUpdateService.IsAllowedDownloadUrl("https://github.com/Morrowind-Free/EQL_Tracker/releases/download/v1.2.0/EQL_Tracker-v1.2.0-win-x64.zip"));
        Assert.True(AppUpdateService.IsAllowedDownloadUrl("https://objects.githubusercontent.com/github-production-release-asset-123/file.zip"));
        Assert.True(AppUpdateService.IsAllowedDownloadUrl("https://release-assets.githubusercontent.com/123/file.zip"));
        Assert.False(AppUpdateService.IsAllowedDownloadUrl("https://github.com/Other/Repo/releases/download/v1.0/a.zip"));
        Assert.False(AppUpdateService.IsAllowedDownloadUrl("http://objects.githubusercontent.com/a.zip"));
        Assert.False(AppUpdateService.IsAllowedDownloadUrl("https://user:pass@objects.githubusercontent.com/a.zip"));
    }

    [Fact]
    public void ParseChecksumFile_ParsesSha256SumsAndSingleShaFiles()
    {
        string hash1 = new string('a', 64);
        string hash2 = new string('B', 64);
        string content = $"""
            # comment
            {hash1}  EQL_Tracker-v1.2.0-win-x64.zip
            {hash2} *EQL_Tracker.exe
            """;

        var parsed = AppUpdateService.ParseChecksumFile(content);
        Assert.Equal(hash1, parsed["EQL_Tracker-v1.2.0-win-x64.zip"]);
        Assert.Equal(hash2.ToLowerInvariant(), parsed["EQL_Tracker.exe"]);
    }

    [Fact]
    public void ExtractZipSafely_RejectsZipSlipTraversal()
    {
        string tmp = MakeTempDir();
        try
        {
            string zipPath = Path.Combine(tmp, "evil.zip");
            using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("../../outside.txt");
                using var w = new StreamWriter(entry.Open());
                w.Write("boom");
            }

            string dest = Path.Combine(tmp, "out");
            Assert.Throws<InvalidDataException>(() => AppUpdateService.ExtractZipSafely(zipPath, dest));
            Assert.False(File.Exists(Path.Combine(tmp, "outside.txt")));
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public async Task CheckAndPrepareUpdate_VerifiesDualSha256_AndRejectsTamperedAssetsOrRedirects()
    {
        string tmp = MakeTempDir();
        try
        {
            byte[] fakeExeBytes = Encoding.UTF8.GetBytes("FAKE_PE_PAYLOAD_EQL_TRACKER_120");
            string exeHash = Convert.ToHexString(SHA256.HashData(fakeExeBytes)).ToLowerInvariant();

            byte[] zipBytes;
            using (var ms = new MemoryStream())
            {
                using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
                {
                    var exeEntry = archive.CreateEntry("EQL_Tracker-v1.2.0-win-x64/EQL_Tracker.exe");
                    await using var s = exeEntry.Open();
                    await s.WriteAsync(fakeExeBytes);
                }
                zipBytes = ms.ToArray();
            }
            string zipHash = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant();
            string shaSumsText = $"{zipHash}  EQL_Tracker-v1.2.0-win-x64.zip\n{exeHash}  EQL_Tracker.exe\n";

            string releaseJson = """
                {
                  "tag_name": "v1.2.0",
                  "draft": false,
                  "prerelease": false,
                  "html_url": "https://github.com/Morrowind-Free/EQL_Tracker/releases/tag/v1.2.0",
                  "body": "Bug fixes and improvements",
                  "assets": [
                    {
                      "name": "EQL_Tracker-v1.2.0-win-x64.zip",
                      "size": 100,
                      "browser_download_url": "https://github.com/Morrowind-Free/EQL_Tracker/releases/download/v1.2.0/EQL_Tracker-v1.2.0-win-x64.zip"
                    },
                    {
                      "name": "SHA256SUMS.txt",
                      "size": 128,
                      "browser_download_url": "https://github.com/Morrowind-Free/EQL_Tracker/releases/download/v1.2.0/SHA256SUMS.txt"
                    }
                  ]
                }
                """;

            using var handler = new StubHttpHandler((req, _) =>
            {
                string url = req.RequestUri?.ToString() ?? string.Empty;
                if (url == AppUpdateService.LatestReleaseApiUrl)
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(releaseJson, Encoding.UTF8, "application/json") });
                if (url.EndsWith("SHA256SUMS.txt", StringComparison.Ordinal))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(shaSumsText, Encoding.UTF8, "text/plain") });
                if (url == "https://github.com/Morrowind-Free/EQL_Tracker/releases/download/v1.2.0/EQL_Tracker-v1.2.0-win-x64.zip")
                {
                    var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                    redirect.Headers.Location = new Uri("https://objects.githubusercontent.com/assets/EQL_Tracker-v1.2.0-win-x64.zip");
                    return Task.FromResult(redirect);
                }
                if (url == "https://objects.githubusercontent.com/assets/EQL_Tracker-v1.2.0-win-x64.zip")
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) });

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            });

            using var svc = new AppUpdateService(handler, Path.Combine(tmp, "updates"));
            var check = await svc.CheckForUpdatesAsync(new Version(1, 1, 1, 0), CancellationToken.None);
            Assert.True(check.IsUpdateAvailable);
            Assert.NotNull(check.LatestRelease);

            var prepared = await svc.DownloadAndPrepareUpdateAsync(check.LatestRelease!, null, CancellationToken.None);
            Assert.Equal("1.2.0", prepared.VersionString);
            Assert.True(File.Exists(prepared.ExePath));
            Assert.Equal(fakeExeBytes, await File.ReadAllBytesAsync(prepared.ExePath));

            // Bad ZIP checksum rejection
            string badSums = $"{new string('0', 64)}  EQL_Tracker-v1.2.0-win-x64.zip\n{exeHash}  EQL_Tracker.exe\n";
            using var badZipHandler = new StubHttpHandler((req, _) =>
            {
                string url = req.RequestUri?.ToString() ?? string.Empty;
                if (url.EndsWith("SHA256SUMS.txt", StringComparison.Ordinal))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(badSums, Encoding.UTF8, "text/plain") });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) });
            });
            using var badZipSvc = new AppUpdateService(badZipHandler, Path.Combine(tmp, "updates_badzip"));
            await Assert.ThrowsAsync<InvalidDataException>(() => badZipSvc.DownloadAndPrepareUpdateAsync(check.LatestRelease!, null, CancellationToken.None));

            // Bad EXE checksum rejection (ZIP valid, inner EXE hash mismatched)
            string badExeSums = $"{zipHash}  EQL_Tracker-v1.2.0-win-x64.zip\n{new string('f', 64)}  EQL_Tracker.exe\n";
            using var badExeHandler = new StubHttpHandler((req, _) =>
            {
                string url = req.RequestUri?.ToString() ?? string.Empty;
                if (url.EndsWith("SHA256SUMS.txt", StringComparison.Ordinal))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(badExeSums, Encoding.UTF8, "text/plain") });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) });
            });
            using var badExeSvc = new AppUpdateService(badExeHandler, Path.Combine(tmp, "updates_badexe"));
            await Assert.ThrowsAsync<InvalidDataException>(() => badExeSvc.DownloadAndPrepareUpdateAsync(check.LatestRelease!, null, CancellationToken.None));

            // Disallowed redirect target rejection
            using var evilRedirectHandler = new StubHttpHandler((req, _) =>
            {
                string url = req.RequestUri?.ToString() ?? string.Empty;
                if (url.EndsWith("SHA256SUMS.txt", StringComparison.Ordinal))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(shaSumsText, Encoding.UTF8, "text/plain") });
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("https://evil.example.com/payload.zip");
                return Task.FromResult(redirect);
            });
            using var evilSvc = new AppUpdateService(evilRedirectHandler, Path.Combine(tmp, "updates_evil"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => evilSvc.DownloadAndPrepareUpdateAsync(check.LatestRelease!, null, CancellationToken.None));
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public async Task CheckForUpdatesAsync_IgnoresPrereleasesAndSameOrOlderVersions()
    {
        string tmp = MakeTempDir();
        try
        {
            const string prereleaseJson = """
                {
                  "tag_name": "v2.0.0-rc1",
                  "draft": false,
                  "prerelease": true,
                  "assets": [
                    { "name": "EQL_Tracker-v2.0.0-rc1-win-x64.zip", "browser_download_url": "https://github.com/Morrowind-Free/EQL_Tracker/releases/download/v2.0.0-rc1/EQL_Tracker-v2.0.0-rc1-win-x64.zip" }
                  ]
                }
                """;
            using var handler = new StubHttpHandler((_, _) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(prereleaseJson, Encoding.UTF8, "application/json") }));
            using var svc = new AppUpdateService(handler, tmp);

            var res = await svc.CheckForUpdatesAsync(new Version(1, 1, 1, 0), CancellationToken.None);
            Assert.False(res.IsUpdateAvailable);
            Assert.Null(res.LatestRelease);
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void MirrorHelpers_ValidateNormalizeAndBuildCandidateLists()
    {
        Assert.Equal("direct", AppUpdateService.NormalizeMirrorMode(null));
        Assert.Equal("mirror", AppUpdateService.NormalizeMirrorMode("MIRROR"));
        Assert.Equal("custom", AppUpdateService.NormalizeMirrorMode("Custom"));

        Assert.True(AppUpdateService.TryNormalizeMirrorPrefix("https://ghfast.top", out string norm1));
        Assert.Equal("https://ghfast.top/", norm1);
        Assert.True(AppUpdateService.TryNormalizeMirrorPrefix("https://mirror.example.com/gh/", out string norm2));
        Assert.Equal("https://mirror.example.com/gh/", norm2);

        Assert.False(AppUpdateService.TryNormalizeMirrorPrefix("http://ghfast.top/", out _));
        Assert.False(AppUpdateService.TryNormalizeMirrorPrefix("https://localhost/", out _));
        Assert.False(AppUpdateService.TryNormalizeMirrorPrefix("https://user:pass@ghfast.top/", out _));
        Assert.False(AppUpdateService.TryNormalizeMirrorPrefix("https://ghfast.top/?q=1", out _));
        Assert.False(AppUpdateService.TryNormalizeMirrorPrefix("https://ghfast.top:8443/", out _));

        const string official = "https://github.com/Morrowind-Free/EQL_Tracker/releases/download/v1.2.0/EQL_Tracker-v1.2.0-win-x64.zip";
        var mirrorList = AppUpdateService.BuildDownloadCandidateUrls(official, new UpdateDownloadOptions("mirror"));
        Assert.Equal(AppUpdateService.BuiltInMirrorPrefixes.Length + 1, mirrorList.Count);
        Assert.StartsWith(AppUpdateService.BuiltInMirrorPrefixes[0], mirrorList[0], StringComparison.Ordinal);
        Assert.Equal(official, mirrorList[^1]);

        var customList = AppUpdateService.BuildDownloadCandidateUrls(official, new UpdateDownloadOptions("custom", "https://mirror.example.com/gh"));
        Assert.Equal(2, customList.Count);
        Assert.Equal($"https://mirror.example.com/gh/{official}", customList[0]);
        Assert.Equal(official, customList[1]);

        Assert.True(AppUpdateService.IsAllowedMirrorDownloadUrl($"https://mirror.example.com/gh/{official}", "https://mirror.example.com/gh/"));
        Assert.False(AppUpdateService.IsAllowedMirrorDownloadUrl("https://evil.example.com/a.zip", "https://mirror.example.com/gh/"));
    }

    [Fact]
    public async Task DownloadAndPrepareUpdateAsync_MirrorMode_UsesMirrorAndFallsBackOnErrorOrTamperedZip()
    {
        string tmp = MakeTempDir();
        try
        {
            byte[] fakeExeBytes = Encoding.UTF8.GetBytes("FAKE_PE_PAYLOAD_MIRROR_120");
            string exeHash = Convert.ToHexString(SHA256.HashData(fakeExeBytes)).ToLowerInvariant();

            byte[] zipBytes;
            using (var ms = new MemoryStream())
            {
                using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
                {
                    var exeEntry = archive.CreateEntry("EQL_Tracker-v1.2.0-win-x64/EQL_Tracker.exe");
                    await using var s = exeEntry.Open();
                    await s.WriteAsync(fakeExeBytes);
                }
                zipBytes = ms.ToArray();
            }
            string zipHash = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant();
            string shaSumsText = $"{zipHash}  EQL_Tracker-v1.2.0-win-x64.zip\n{exeHash}  EQL_Tracker.exe\n";

            var release = new UpdateReleaseInfo(
                "v1.2.0",
                new Version(1, 2, 0, 0),
                "Notes",
                "https://github.com/Morrowind-Free/EQL_Tracker/releases/tag/v1.2.0",
                "EQL_Tracker-v1.2.0-win-x64.zip",
                "https://github.com/Morrowind-Free/EQL_Tracker/releases/download/v1.2.0/EQL_Tracker-v1.2.0-win-x64.zip",
                zipBytes.Length,
                "https://github.com/Morrowind-Free/EQL_Tracker/releases/download/v1.2.0/SHA256SUMS.txt",
                "SHA256SUMS.txt");

            // 1. Custom mirror succeeds directly without hitting official ZIP URL
            bool hitOfficialZip = false;
            using (var mirrorOkHandler = new StubHttpHandler((req, _) =>
            {
                string url = req.RequestUri?.ToString() ?? string.Empty;
                if (url.EndsWith("SHA256SUMS.txt", StringComparison.Ordinal))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(shaSumsText, Encoding.UTF8, "text/plain") });
                if (url.StartsWith("https://mirror.example.com/gh/", StringComparison.OrdinalIgnoreCase))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) });
                hitOfficialZip = true;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) });
            }))
            {
                using var svc = new AppUpdateService(mirrorOkHandler, Path.Combine(tmp, "upd_mirror_ok"));
                var prepared = await svc.DownloadAndPrepareUpdateAsync(
                    release, null, CancellationToken.None, new UpdateDownloadOptions("custom", "https://mirror.example.com/gh"));
                Assert.False(hitOfficialZip);
                Assert.Equal("1.2.0", prepared.VersionString);
                Assert.Equal(fakeExeBytes, await File.ReadAllBytesAsync(prepared.ExePath));
            }

            // 2. Mirror returns tampered ZIP -> SHA-256 fails -> falls back to official URL and succeeds
            using (var mirrorTamperHandler = new StubHttpHandler((req, _) =>
            {
                string url = req.RequestUri?.ToString() ?? string.Empty;
                if (url.EndsWith("SHA256SUMS.txt", StringComparison.Ordinal))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(shaSumsText, Encoding.UTF8, "text/plain") });
                if (url.StartsWith("https://mirror.example.com/gh/", StringComparison.OrdinalIgnoreCase))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes("TAMPERED")) });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) });
            }))
            {
                using var svc = new AppUpdateService(mirrorTamperHandler, Path.Combine(tmp, "upd_mirror_fallback"));
                var prepared = await svc.DownloadAndPrepareUpdateAsync(
                    release, null, CancellationToken.None, new UpdateDownloadOptions("custom", "https://mirror.example.com/gh"));
                Assert.Equal("1.2.0", prepared.VersionString);
                Assert.Equal(fakeExeBytes, await File.ReadAllBytesAsync(prepared.ExePath));
            }

            // 3. Official checksum fails (502) -> falls back to mirror checksum and succeeds
            using (var csFallbackHandler = new StubHttpHandler((req, _) =>
            {
                string url = req.RequestUri?.ToString() ?? string.Empty;
                if (url == release.ChecksumUrl)
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
                if (url.StartsWith("https://mirror.example.com/gh/", StringComparison.OrdinalIgnoreCase) && url.EndsWith("SHA256SUMS.txt", StringComparison.Ordinal))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(shaSumsText, Encoding.UTF8, "text/plain") });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) });
            }))
            {
                using var svc = new AppUpdateService(csFallbackHandler, Path.Combine(tmp, "upd_cs_fallback"));
                var prepared = await svc.DownloadAndPrepareUpdateAsync(
                    release, null, CancellationToken.None, new UpdateDownloadOptions("custom", "https://mirror.example.com/gh"));
                Assert.Equal("1.2.0", prepared.VersionString);
            }

            // 4. Stalled mirror header times out quickly -> falls back to official URL and succeeds
            using (var timeoutFallbackHandler = new StubHttpHandler(async (req, reqCt) =>
            {
                string url = req.RequestUri?.ToString() ?? string.Empty;
                if (url.EndsWith("SHA256SUMS.txt", StringComparison.Ordinal))
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(shaSumsText, Encoding.UTF8, "text/plain") };
                if (url.StartsWith("https://mirror.example.com/gh/", StringComparison.OrdinalIgnoreCase))
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), reqCt);
                    return new HttpResponseMessage(HttpStatusCode.GatewayTimeout);
                }
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) };
            }))
            {
                using var svc = new AppUpdateService(timeoutFallbackHandler, Path.Combine(tmp, "upd_timeout_fallback"))
                {
                    MirrorHeaderTimeout = TimeSpan.FromMilliseconds(100),
                };
                var prepared = await svc.DownloadAndPrepareUpdateAsync(
                    release, null, CancellationToken.None, new UpdateDownloadOptions("custom", "https://mirror.example.com/gh"));
                Assert.Equal("1.2.0", prepared.VersionString);
                Assert.Equal(fakeExeBytes, await File.ReadAllBytesAsync(prepared.ExePath));
            }
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }
}
