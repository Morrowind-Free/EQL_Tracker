using System.Security.Cryptography;

namespace EQLTracker.Core.Memory;

/// <summary>
/// Identifies a specific eqgame.exe binary by size, last-write timestamp, and SHA-256 hash.
/// </summary>
public sealed record ClientBuildIdentity(long FileSize, long LastWriteUtcTicks, string Sha256)
{
    public string ShortBuildId =>
        string.IsNullOrEmpty(Sha256)
            ? "unknown"
            : (Sha256.Length >= 12 ? Sha256[..12] : Sha256);

    public static ClientBuildIdentity FromFile(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
            throw new FileNotFoundException("Client executable not found.", path);

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var hashBytes = SHA256.HashData(stream);
        var sha256 = Convert.ToHexString(hashBytes).ToLowerInvariant();
        return new ClientBuildIdentity(info.Length, info.LastWriteTimeUtc.Ticks, sha256);
    }
}
