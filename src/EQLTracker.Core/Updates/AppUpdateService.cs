using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EQLTracker.Core.Config;

namespace EQLTracker.Core.Updates;

public sealed record UpdateReleaseInfo(
    string TagName,
    Version Version,
    string ReleaseNotes,
    string ReleasePageUrl,
    string ZipAssetName,
    string ZipDownloadUrl,
    long ZipSizeBytes,
    string? ChecksumUrl,
    string? ChecksumFileName);

public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    Version CurrentVersion,
    UpdateReleaseInfo? LatestRelease,
    string? ErrorMessage = null);

public sealed record UpdateProgress(
    string StageKey,
    double Percent,
    long BytesReceived,
    long TotalBytes);

public sealed record PreparedUpdate(
    string VersionString,
    string PayloadDir,
    string ExePath,
    string ZipPath,
    string StageRootDir);

public sealed record UpdateDownloadOptions(
    string MirrorMode = "direct",
    string CustomMirrorPrefix = "");

/// <summary>
/// Checks GitHub Releases for newer EQL Tracker builds, downloads the portable ZIP + SHA-256
/// checksums over strictly allowlisted HTTPS endpoints, verifies hashes, and extracts safely.
/// </summary>
public sealed class AppUpdateService : IDisposable
{
    public const string RepoOwner = "Morrowind-Free";
    public const string RepoName = "EQL_Tracker";
    public const string LatestReleaseApiUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";
    public const string ReleasesPageUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases";
    public static readonly string[] BuiltInMirrorPrefixes =
    [
        "https://ghfast.top/",
        "https://gh-proxy.com/",
    ];
    internal const long MaxZipBytes = 250L * 1024 * 1024;
    internal const int MaxChecksumBytes = 64 * 1024;
    internal const int MaxJsonBytes = 2 * 1024 * 1024;
    private const int MaxRedirects = 5;

    public TimeSpan MirrorHeaderTimeout { get; set; } = TimeSpan.FromSeconds(15);

    private readonly HttpClient _http;
    private readonly string _updatesDir;
    private bool _disposed;

    public AppUpdateService(HttpMessageHandler? handler = null, string? updatesDir = null)
    {
        var effectiveHandler = handler ?? new HttpClientHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
        };
        _http = new HttpClient(effectiveHandler)
        {
            Timeout = TimeSpan.FromMinutes(3),
        };
        _updatesDir = updatesDir ?? Path.Combine(
            Path.GetDirectoryName(FileStorage.GetDefaultPath("settings.json"))!,
            "updates");
    }

    public string UpdatesDirectory => _updatesDir;

    public static bool TryParseVersion(string? raw, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw)) return false;

        string s = raw.Trim();
        if (s.StartsWith('v') || s.StartsWith('V'))
            s = s[1..].Trim();

        int plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];
        int dash = s.IndexOf('-');
        if (dash >= 0) s = s[..dash];

        if (!Version.TryParse(s, out var parsed) || parsed.Major < 0 || parsed.Minor < 0)
            return false;

        version = new Version(
            parsed.Major,
            parsed.Minor,
            Math.Max(0, parsed.Build),
            Math.Max(0, parsed.Revision));
        return true;
    }

    public static bool IsAllowedApiOrReleaseUrl(string? url)
    {
        if (!TryCreateHttpsUri(url, out var uri)) return false;
        if (uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase))
            return uri.AbsolutePath.StartsWith($"/repos/{RepoOwner}/{RepoName}/", StringComparison.OrdinalIgnoreCase);

        if (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            string prefix = $"/{RepoOwner}/{RepoName}";
            return uri.AbsolutePath.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                   uri.AbsolutePath.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    public static bool IsAllowedDownloadUrl(string? url)
    {
        if (!TryCreateHttpsUri(url, out var uri)) return false;
        if (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
            return uri.AbsolutePath.StartsWith($"/{RepoOwner}/{RepoName}/", StringComparison.OrdinalIgnoreCase);

        return uri.Host.Equals("objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
               uri.Host.Equals("release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
               uri.Host.Equals("github-releases.githubusercontent.com", StringComparison.OrdinalIgnoreCase);
    }

    public static string NormalizeMirrorMode(string? mode) =>
        mode?.Trim().ToLowerInvariant() switch
        {
            "mirror" => "mirror",
            "custom" => "custom",
            _ => "direct",
        };

    public static bool TryNormalizeMirrorPrefix(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        string trimmed = raw.Trim();
        if (!TryCreateHttpsUri(trimmed, out var uri)) return false;
        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) return false;
        if (!uri.Host.Contains('.') || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return false;

        string path = uri.AbsolutePath;
        if (!path.EndsWith('/'))
            path += "/";

        normalized = $"https://{uri.Host}{path}";
        return true;
    }

    public static IReadOnlyList<string> BuildDownloadCandidateUrls(string officialUrl, UpdateDownloadOptions? options)
    {
        if (!IsAllowedDownloadUrl(officialUrl))
            return [];

        string mode = NormalizeMirrorMode(options?.MirrorMode);
        if (mode == "custom")
        {
            if (TryNormalizeMirrorPrefix(options?.CustomMirrorPrefix, out string prefix))
                return [prefix + officialUrl, officialUrl];
            return [officialUrl];
        }

        if (mode == "mirror")
        {
            var list = new List<string>(BuiltInMirrorPrefixes.Length + 1);
            foreach (string prefix in BuiltInMirrorPrefixes)
                list.Add(prefix + officialUrl);
            list.Add(officialUrl);
            return list;
        }

        return [officialUrl];
    }

    public static bool IsAllowedMirrorDownloadUrl(string? url, string? mirrorPrefix)
    {
        if (IsAllowedDownloadUrl(url))
            return true;

        if (!TryNormalizeMirrorPrefix(mirrorPrefix, out string normPrefix))
            return false;
        if (!TryCreateHttpsUri(url, out var uri))
            return false;
        if (!Uri.TryCreate(normPrefix, UriKind.Absolute, out var prefixUri))
            return false;

        return uri.Host.Equals(prefixUri.Host, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryCreateHttpsUri(string? url, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var parsed)) return false;
        if (parsed.Scheme != Uri.UriSchemeHttps || !parsed.IsDefaultPort || !string.IsNullOrEmpty(parsed.UserInfo))
            return false;
        uri = parsed;
        return true;
    }

    public static IReadOnlyDictionary<string, string> ParseChecksumFile(string content)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(content)) return map;

        foreach (string rawLine in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (rawLine.StartsWith('#')) continue;
            int sep = -1;
            for (int i = 0; i < rawLine.Length; i++)
            {
                if (char.IsWhiteSpace(rawLine[i]))
                {
                    sep = i;
                    break;
                }
            }
            if (sep != 64) continue;
            string hash = rawLine[..64];
            if (!IsHex64(hash)) continue;

            string filePart = rawLine[(sep + 1)..].Trim().TrimStart('*').Trim();
            if (filePart.Length == 0) continue;
            string fileName = Path.GetFileName(filePart);
            if (!string.IsNullOrEmpty(fileName))
                map[fileName] = hash.ToLowerInvariant();
        }
        return map;
    }

    private static bool IsHex64(string s)
    {
        if (s.Length != 64) return false;
        foreach (char c in s)
        {
            bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!hex) return false;
        }
        return true;
    }

    public static bool VerifyFileSha256(string filePath, string expectedHex)
    {
        if (!File.Exists(filePath) || string.IsNullOrWhiteSpace(expectedHex)) return false;
        string cleanExpected = expectedHex.Trim().ToLowerInvariant();
        if (!IsHex64(cleanExpected)) return false;

        using var fs = File.OpenRead(filePath);
        byte[] hash = SHA256.HashData(fs);
        string actual = Convert.ToHexString(hash).ToLowerInvariant();
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(actual),
            Encoding.ASCII.GetBytes(cleanExpected));
    }

    public static void ExtractZipSafely(string zipPath, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        string rootFull = Path.GetFullPath(destinationDir);
        if (!rootFull.EndsWith(Path.DirectorySeparatorChar))
            rootFull += Path.DirectorySeparatorChar;

        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            string entryPath = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
            string destFull = Path.GetFullPath(Path.Combine(rootFull, entryPath));
            if (!destFull.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Blocked unsafe ZIP entry path: {entry.FullName}");

            if (string.IsNullOrEmpty(entry.Name) || entry.FullName.EndsWith('/'))
            {
                Directory.CreateDirectory(destFull);
                continue;
            }

            string? parentDir = Path.GetDirectoryName(destFull);
            if (!string.IsNullOrEmpty(parentDir))
                Directory.CreateDirectory(parentDir);

            entry.ExtractToFile(destFull, overwrite: true);
        }
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(Version currentVersion, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var normalizedCurrent = TryParseVersion(currentVersion.ToString(), out var norm) ? norm : currentVersion;
        try
        {
            using var resp = await SendWithAllowedRedirectsAsync(
                LatestReleaseApiUrl, IsAllowedApiOrReleaseUrl, isGitHubApi: true, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return new UpdateCheckResult(false, normalizedCurrent, null, $"HTTP {(int)resp.StatusCode}");

            string json = await ReadBoundedStringAsync(resp, MaxJsonBytes, ct).ConfigureAwait(false);
            var release = ParseLatestReleaseJson(json);
            if (release is null)
                return new UpdateCheckResult(false, normalizedCurrent, null);

            bool available = release.Version > normalizedCurrent;
            return new UpdateCheckResult(available, normalizedCurrent, release);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, normalizedCurrent, null, ex.Message);
        }
    }

    public static UpdateReleaseInfo? ParseLatestReleaseJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (root.TryGetProperty("draft", out var dEl) && dEl.ValueKind == JsonValueKind.True)
            return null;
        if (root.TryGetProperty("prerelease", out var pEl) && pEl.ValueKind == JsonValueKind.True)
            return null;

        string tagName = root.TryGetProperty("tag_name", out var tEl) ? (tEl.GetString() ?? string.Empty) : string.Empty;
        if (!TryParseVersion(tagName, out var version))
            return null;

        string htmlUrl = root.TryGetProperty("html_url", out var hEl) ? (hEl.GetString() ?? ReleasesPageUrl) : ReleasesPageUrl;
        if (!IsAllowedApiOrReleaseUrl(htmlUrl))
            htmlUrl = ReleasesPageUrl;

        string notes = root.TryGetProperty("body", out var bEl) ? (bEl.GetString() ?? string.Empty).Trim() : string.Empty;
        if (notes.Length > 1500)
            notes = notes[..1499] + "…";

        string zipName = string.Empty;
        string zipUrl = string.Empty;
        long zipSize = 0;
        string? shaSumsUrl = null;
        string? shaSumsName = null;
        string? singleShaUrl = null;
        string? singleShaName = null;

        if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assetsEl.EnumerateArray())
            {
                string name = asset.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? string.Empty) : string.Empty;
                string url = asset.TryGetProperty("browser_download_url", out var uEl) ? (uEl.GetString() ?? string.Empty) : string.Empty;
                long size = asset.TryGetProperty("size", out var sEl) && sEl.TryGetInt64(out long sv) ? sv : 0;

                if (!IsAllowedDownloadUrl(url) || string.IsNullOrWhiteSpace(name))
                    continue;

                if (name.StartsWith("EQL_Tracker-", StringComparison.OrdinalIgnoreCase) &&
                    name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase))
                {
                    zipName = name;
                    zipUrl = url;
                    zipSize = size;
                }
                else if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                {
                    shaSumsName = name;
                    shaSumsUrl = url;
                }
                else if (name.EndsWith(".zip.sha256", StringComparison.OrdinalIgnoreCase))
                {
                    singleShaName = name;
                    singleShaUrl = url;
                }
            }
        }

        if (string.IsNullOrEmpty(zipUrl))
            return null;

        string? checksumUrl = shaSumsUrl ?? singleShaUrl;
        string? checksumName = shaSumsUrl is not null ? shaSumsName : singleShaName;

        return new UpdateReleaseInfo(tagName, version, notes, htmlUrl, zipName, zipUrl, zipSize, checksumUrl, checksumName);
    }

    public async Task<PreparedUpdate> DownloadAndPrepareUpdateAsync(
        UpdateReleaseInfo release,
        IProgress<UpdateProgress>? progress,
        CancellationToken ct,
        UpdateDownloadOptions? downloadOptions = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!IsAllowedDownloadUrl(release.ZipDownloadUrl))
            throw new InvalidOperationException("Disallowed update ZIP download URL.");
        if (string.IsNullOrWhiteSpace(release.ChecksumUrl) || !IsAllowedDownloadUrl(release.ChecksumUrl))
            throw new InvalidDataException("Release is missing a verified SHA-256 checksum asset.");

        Directory.CreateDirectory(_updatesDir);

        progress?.Report(new UpdateProgress("UpdateVerifying", 0, 0, release.ZipSizeBytes));
        var checksums = await FetchChecksumsWithFallbackAsync(release, downloadOptions, ct).ConfigureAwait(false);
        if (!checksums.TryGetValue(release.ZipAssetName, out string? expectedZipHash))
            throw new InvalidDataException($"SHA-256 entry for {release.ZipAssetName} not found in {release.ChecksumFileName}.");

        string safeZipName = Path.GetFileName(release.ZipAssetName);
        string zipPath = Path.Combine(_updatesDir, safeZipName);
        string partPath = zipPath + ".part";
        if (File.Exists(partPath)) File.Delete(partPath);

        var zipCandidates = BuildDownloadCandidateUrls(release.ZipDownloadUrl, downloadOptions);
        if (zipCandidates.Count == 0)
            throw new InvalidOperationException("Disallowed update ZIP download URL.");

        for (int i = 0; i < zipCandidates.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            string candidateUrl = zipCandidates[i];
            bool isLast = i == zipCandidates.Count - 1;
            string? prefix = ExtractMatchingMirrorPrefix(candidateUrl, release.ZipDownloadUrl);
            Func<string, bool> validator = prefix is null
                ? IsAllowedDownloadUrl
                : (u => IsAllowedMirrorDownloadUrl(u, prefix));

            try
            {
                if (File.Exists(partPath)) File.Delete(partPath);
                using var headerCts = !isLast
                    ? CancellationTokenSource.CreateLinkedTokenSource(ct)
                    : null;
                if (headerCts is not null)
                    headerCts.CancelAfter(MirrorHeaderTimeout);
                var headerCt = headerCts?.Token ?? ct;

                using (var zipResp = await SendWithAllowedRedirectsAsync(
                    candidateUrl, validator, isGitHubApi: false, headerCt).ConfigureAwait(false))
                {
                    zipResp.EnsureSuccessStatusCode();
                    if (zipResp.Content.Headers.ContentLength is long cl && cl > MaxZipBytes)
                        throw new InvalidDataException($"Update package exceeds {MaxZipBytes} bytes ({cl}).");

                    long totalBytes = zipResp.Content.Headers.ContentLength ?? release.ZipSizeBytes;
                    await using var netStream = await zipResp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                    await using var fileStream = File.Create(partPath);

                    byte[] buffer = new byte[65536];
                    long received = 0;
                    long lastReportTicks = 0;
                    while (true)
                    {
                        int read = await netStream.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                        if (read <= 0) break;
                        received += read;
                        if (received > MaxZipBytes)
                            throw new InvalidDataException($"Update package exceeded {MaxZipBytes} bytes.");

                        await fileStream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);

                        long nowTicks = Environment.TickCount64;
                        if (nowTicks - lastReportTicks >= 100 || (totalBytes > 0 && received >= totalBytes))
                        {
                            lastReportTicks = nowTicks;
                            double pct = totalBytes > 0 ? Math.Clamp(100.0 * received / totalBytes, 0, 100) : 0;
                            progress?.Report(new UpdateProgress("UpdateDownloadingFmt", pct, received, totalBytes));
                        }
                    }
                }

                File.Move(partPath, zipPath, overwrite: true);

                progress?.Report(new UpdateProgress("UpdateVerifying", 100, release.ZipSizeBytes, release.ZipSizeBytes));
                if (!VerifyFileSha256(zipPath, expectedZipHash))
                {
                    try { File.Delete(zipPath); } catch { }
                    throw new InvalidDataException("SHA-256 verification failed for downloaded ZIP archive.");
                }
                break;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                try { if (File.Exists(partPath)) File.Delete(partPath); } catch { }
                throw;
            }
            catch when (!isLast)
            {
                try { if (File.Exists(partPath)) File.Delete(partPath); } catch { }
                try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
            }
            catch
            {
                try { if (File.Exists(partPath)) File.Delete(partPath); } catch { }
                throw;
            }
        }

        progress?.Report(new UpdateProgress("UpdateExtracting", 100, release.ZipSizeBytes, release.ZipSizeBytes));
        string stageDir = Path.Combine(_updatesDir, $"stage-{release.Version.ToString(3)}");
        if (Directory.Exists(stageDir))
            Directory.Delete(stageDir, recursive: true);

        ExtractZipSafely(zipPath, stageDir);

        string? exePath = FindExtractedExecutable(stageDir);
        if (exePath is null)
            throw new InvalidDataException("Extracted update package does not contain EQL_Tracker.exe.");

        if (checksums.TryGetValue("EQL_Tracker.exe", out string? expectedExeHash) &&
            !VerifyFileSha256(exePath, expectedExeHash))
        {
            try { Directory.Delete(stageDir, recursive: true); } catch { }
            throw new InvalidDataException("SHA-256 verification failed for extracted EQL_Tracker.exe.");
        }

        string payloadDir = Path.GetDirectoryName(exePath)!;
        return new PreparedUpdate(release.Version.ToString(3), payloadDir, exePath, zipPath, stageDir);
    }

    private async Task<IReadOnlyDictionary<string, string>> FetchChecksumsWithFallbackAsync(
        UpdateReleaseInfo release,
        UpdateDownloadOptions? downloadOptions,
        CancellationToken ct)
    {
        string officialUrl = release.ChecksumUrl!;
        var rawCandidates = BuildDownloadCandidateUrls(officialUrl, downloadOptions);
        var ordered = rawCandidates.Count > 1
            ? rawCandidates.Where(u => u.Equals(officialUrl, StringComparison.OrdinalIgnoreCase))
                .Concat(rawCandidates.Where(u => !u.Equals(officialUrl, StringComparison.OrdinalIgnoreCase)))
                .ToArray()
            : rawCandidates;

        for (int i = 0; i < ordered.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            string candidateUrl = ordered[i];
            bool isLast = i == ordered.Count - 1;
            string? prefix = ExtractMatchingMirrorPrefix(candidateUrl, officialUrl);
            Func<string, bool> validator = prefix is null
                ? IsAllowedDownloadUrl
                : (u => IsAllowedMirrorDownloadUrl(u, prefix));

            using var attemptCts = (!isLast && prefix is null)
                ? CancellationTokenSource.CreateLinkedTokenSource(ct)
                : null;
            if (attemptCts is not null)
                attemptCts.CancelAfter(TimeSpan.FromSeconds(10));
            var attemptCt = attemptCts?.Token ?? ct;

            try
            {
                using var csResp = await SendWithAllowedRedirectsAsync(
                    candidateUrl, validator, isGitHubApi: false, attemptCt).ConfigureAwait(false);
                csResp.EnsureSuccessStatusCode();
                string csText = await ReadBoundedStringAsync(csResp, MaxChecksumBytes, attemptCt).ConfigureAwait(false);
                var parsed = ParseChecksumFile(csText);
                if (!parsed.ContainsKey(release.ZipAssetName))
                    throw new InvalidDataException($"SHA-256 entry for {release.ZipAssetName} not found in {release.ChecksumFileName}.");
                return parsed;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch when (!isLast)
            {
            }
        }

        throw new InvalidDataException($"SHA-256 entry for {release.ZipAssetName} not found in {release.ChecksumFileName}.");
    }

    private static string? ExtractMatchingMirrorPrefix(string candidateUrl, string officialUrl)
    {
        if (candidateUrl.Equals(officialUrl, StringComparison.OrdinalIgnoreCase))
            return null;
        if (candidateUrl.EndsWith(officialUrl, StringComparison.Ordinal))
            return candidateUrl[..^officialUrl.Length];
        return null;
    }

    private static string? FindExtractedExecutable(string stageDir)
    {
        string direct = Path.Combine(stageDir, "EQL_Tracker.exe");
        if (File.Exists(direct)) return direct;

        foreach (string subDir in Directory.EnumerateDirectories(stageDir))
        {
            string nested = Path.Combine(subDir, "EQL_Tracker.exe");
            if (File.Exists(nested)) return nested;
        }
        return null;
    }

    private async Task<HttpResponseMessage> SendWithAllowedRedirectsAsync(
        string initialUrl,
        Func<string, bool> urlValidator,
        bool isGitHubApi,
        CancellationToken ct)
    {
        string currentUrl = initialUrl;
        for (int hop = 0; hop <= MaxRedirects; hop++)
        {
            if (!urlValidator(currentUrl))
                throw new InvalidOperationException($"Disallowed update URL: {currentUrl}");

            using var req = new HttpRequestMessage(HttpMethod.Get, currentUrl);
            req.Headers.UserAgent.ParseAdd($"EQLTracker/{RepoName} (+https://github.com/{RepoOwner}/{RepoName})");
            if (isGitHubApi)
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if ((int)resp.StatusCode is 301 or 302 or 303 or 307 or 308 && resp.Headers.Location is { } loc)
            {
                Uri baseUri = new(currentUrl);
                Uri nextUri = loc.IsAbsoluteUri ? loc : new Uri(baseUri, loc);
                resp.Dispose();
                currentUrl = nextUri.ToString();
                isGitHubApi = false;
                continue;
            }
            return resp;
        }
        throw new InvalidOperationException("Too many redirects while contacting update server.");
    }

    private static async Task<string> ReadBoundedStringAsync(HttpResponseMessage resp, int maxBytes, CancellationToken ct)
    {
        if (resp.Content.Headers.ContentLength is long len && len > maxBytes)
            throw new InvalidDataException($"Update response exceeded {maxBytes} bytes ({len}).");

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        byte[] buffer = new byte[16384];
        int total = 0;
        while (true)
        {
            int read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read <= 0) break;
            total += read;
            if (total > maxBytes)
                throw new InvalidDataException($"Update response exceeded {maxBytes} bytes.");
            ms.Write(buffer, 0, read);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _http.Dispose();
    }
}
