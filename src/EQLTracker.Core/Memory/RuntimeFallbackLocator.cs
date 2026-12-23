using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace EQLTracker.Core.Memory;

public enum LiveValidationResult
{
    Valid,
    PlayerUnavailable,
    InvalidLayout,
}

/// <summary>
/// Live memory validator and fallback locator when PE code signatures do not match.
/// </summary>
public static class RuntimeFallbackLocator
{
    public static LiveValidationResult ValidateLiveFrame(IMemorySource mem, ulong moduleBase, MemoryOffsets offsets)
    {
        if (offsets.OffPlayer <= 0)
            return LiveValidationResult.InvalidLayout;

        Span<byte> ptrBuf = stackalloc byte[8];
        if (!mem.TryRead(moduleBase + (ulong)offsets.OffPlayer, ptrBuf))
            return LiveValidationResult.InvalidLayout;

        ulong playerPtr = BinaryPrimitives.ReadUInt64LittleEndian(ptrBuf);
        if (playerPtr == 0)
            return LiveValidationResult.PlayerUnavailable;

        if (!MemoryOffsets.IsValidUserPointer(playerPtr))
            return LiveValidationResult.InvalidLayout;

        Span<byte> spawnBuf = stackalloc byte[0x180];
        if (!mem.TryRead(playerPtr, spawnBuf))
            return LiveValidationResult.InvalidLayout;

        if (!LooksLikeValidPlayerSpawn(spawnBuf))
            return LiveValidationResult.InvalidLayout;

        Span<byte> neighborBuf = stackalloc byte[0x18];
        return HasValidNeighborLink(mem, playerPtr, spawnBuf, neighborBuf)
            ? LiveValidationResult.Valid
            : LiveValidationResult.InvalidLayout;
    }

    public static MemoryOffsets? TryLocateFromLiveMemory(
        IMemorySource mem, ulong moduleBase, PeImage pe, ClientBuildIdentity build, CancellationToken ct = default)
    {
        int dataRva = pe.Data.VirtualAddress;
        int dataSize = Math.Max(pe.Data.VirtualSize, pe.Data.RawSize);

        int? playerRva = TryFindPlayerRva(mem, moduleBase, dataRva, dataSize, ct);
        if (playerRva is null || ct.IsCancellationRequested) return null;

        int? zoneRva = TryFindZoneRva(mem, moduleBase, dataRva, dataSize, ct);

        return new MemoryOffsets
        {
            SchemaVersion = MemoryOffsets.CurrentSchemaVersion,
            Build = build,
            OffPlayer = playerRva.Value,
            OffZone = zoneRva,
            Source = "runtime-fallback",
            MissingOptionalFields = BuildMissingList(zoneRva),
        };
    }

    public static int? TryFindPlayerRva(IMemorySource mem, ulong moduleBase, int dataRva, int dataSize, CancellationToken ct = default)
    {
        const int chunkSize = 0x10000;
        const int pageSize = 0x1000;
        Span<byte> spawnBuf = stackalloc byte[0x180];
        Span<byte> neighborBuf = stackalloc byte[0x18];
        byte[] chunk = ArrayPool<byte>.Shared.Rent(chunkSize);
        try
        {
            for (int off = 0; off + 8 <= dataSize; off += chunkSize)
            {
                if (ct.IsCancellationRequested) return null;
                int len = Math.Min(chunkSize, dataSize - off);
                Span<byte> chunkSpan = chunk.AsSpan(0, len);
                if (mem.TryRead(moduleBase + (ulong)(dataRva + off), chunkSpan))
                {
                    int? found = ScanPlayerCandidates(mem, chunkSpan, dataRva + off, spawnBuf, neighborBuf);
                    if (found is not null) return found;
                    continue;
                }

                // Fallback page-by-page so a single uncommitted/guarded page does not skip the whole 64 KB chunk
                for (int pOff = 0; pOff + 8 <= len; pOff += pageSize)
                {
                    if (ct.IsCancellationRequested) return null;
                    int pLen = Math.Min(pageSize, len - pOff);
                    Span<byte> pageSpan = chunk.AsSpan(pOff, pLen);
                    if (!mem.TryRead(moduleBase + (ulong)(dataRva + off + pOff), pageSpan))
                        continue;
                    int? found = ScanPlayerCandidates(mem, pageSpan, dataRva + off + pOff, spawnBuf, neighborBuf);
                    if (found is not null) return found;
                }
            }

            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }

    private static int? ScanPlayerCandidates(
        IMemorySource mem, ReadOnlySpan<byte> span, int baseRva, Span<byte> spawnBuf, Span<byte> neighborBuf)
    {
        for (int i = 0; i + 8 <= span.Length; i += 8)
        {
            ulong cand = BinaryPrimitives.ReadUInt64LittleEndian(span.Slice(i, 8));
            if (!MemoryOffsets.IsValidUserPointer(cand)) continue;
            if (!mem.TryRead(cand, spawnBuf)) continue;
            if (!LooksLikeValidPlayerSpawn(spawnBuf)) continue;

            if (HasValidNeighborLink(mem, cand, spawnBuf, neighborBuf))
                return baseRva + i;
        }
        return null;
    }

    public static int? TryFindZoneRva(IMemorySource mem, ulong moduleBase, int dataRva, int dataSize, CancellationToken ct = default)
    {
        const int chunkSize = 0x20000;
        const int pageSize = 0x1000;
        Span<bool> pageOk = stackalloc bool[(chunkSize + pageSize - 1) / pageSize];
        byte[] chunk = ArrayPool<byte>.Shared.Rent(chunkSize);
        try
        {
            for (int off = 0; off + 0xC1 <= dataSize; off += chunkSize - pageSize)
            {
                if (ct.IsCancellationRequested) return null;
                int len = Math.Min(chunkSize, dataSize - off);
                Span<byte> chunkSpan = chunk.AsSpan(0, len);
                if (!mem.TryRead(moduleBase + (ulong)(dataRva + off), chunkSpan))
                {
                    // Zero-fill failed range, then read page-by-page with readability flags
                    chunkSpan.Clear();
                    pageOk.Clear();
                    int readablePages = 0;
                    for (int pIdx = 0, pOff = 0; pOff < len; pIdx++, pOff += pageSize)
                    {
                        if (ct.IsCancellationRequested) return null;
                        int pLen = Math.Min(pageSize, len - pOff);
                        if (mem.TryRead(moduleBase + (ulong)(dataRva + off + pOff), chunk.AsSpan(pOff, pLen)))
                        {
                            pageOk[pIdx] = true;
                            readablePages++;
                        }
                    }
                    if (readablePages == 0) continue;
                    int? foundPage = ScanZoneCandidates(chunkSpan, dataRva + off, pageOk, pageSize);
                    if (foundPage is not null) return foundPage;
                    continue;
                }

                int? found = ScanZoneCandidates(chunkSpan, dataRva + off, [], pageSize);
                if (found is not null) return found;
            }
            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }

    private static int? ScanZoneCandidates(ReadOnlySpan<byte> chunkSpan, int baseRva, ReadOnlySpan<bool> pageOk, int pageSize)
    {
        for (int i = 0x81; i + 0x40 <= chunkSpan.Length; i++)
        {
            if (!pageOk.IsEmpty)
            {
                int pStart = (i - 0x81) / pageSize;
                int pEnd = (i + 0x3F) / pageSize;
                bool allOk = true;
                for (int p = pStart; p <= pEnd; p++)
                {
                    if (!pageOk[p]) { allOk = false; break; }
                }
                if (!allOk) continue;
            }
            // Zone short name is NUL-preceded printable ASCII, and i - 0x80 is NUL-preceded lowercase zone file name padded with NULs for 128 bytes
            if (chunkSpan[i - 1] != 0 || chunkSpan[i - 0x81] != 0) continue;
            if (!IsPrintableZoneName(chunkSpan.Slice(i, 64))) continue;
            if (!IsZeroPaddedZoneFile(chunkSpan.Slice(i - 0x80, 128))) continue;
            return baseRva + i;
        }
        return null;
    }

    private static bool HasValidNeighborLink(
        IMemorySource mem, ulong spawnAddr, ReadOnlySpan<byte> spawnBuf, Span<byte> neighborBuf)
    {
        ulong prev = BinaryPrimitives.ReadUInt64LittleEndian(spawnBuf.Slice(MemoryOffsets.SpawnPrev, 8));
        ulong next = BinaryPrimitives.ReadUInt64LittleEndian(spawnBuf.Slice(MemoryOffsets.SpawnNext, 8));
        if (prev == 0 && next == 0)
            return true;

        if (MemoryOffsets.IsValidUserPointer(next) && mem.TryRead(next, neighborBuf) &&
            BinaryPrimitives.ReadUInt64LittleEndian(neighborBuf.Slice(MemoryOffsets.SpawnPrev, 8)) == spawnAddr)
        {
            return true;
        }

        if (MemoryOffsets.IsValidUserPointer(prev) && mem.TryRead(prev, neighborBuf) &&
            BinaryPrimitives.ReadUInt64LittleEndian(neighborBuf.Slice(MemoryOffsets.SpawnNext, 8)) == spawnAddr)
        {
            return true;
        }

        return false;
    }

    private static bool LooksLikeValidPlayerSpawn(ReadOnlySpan<byte> buf)
    {
        byte marker = buf[MemoryOffsets.SpawnMarker];
        if (marker != 0) return false;

        uint spawnId = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(MemoryOffsets.SpawnId, 4));
        if (spawnId == 0) return false;

        float y = BinaryPrimitives.ReadSingleLittleEndian(buf.Slice(MemoryOffsets.SpawnY, 4));
        float x = BinaryPrimitives.ReadSingleLittleEndian(buf.Slice(MemoryOffsets.SpawnX, 4));
        float z = BinaryPrimitives.ReadSingleLittleEndian(buf.Slice(MemoryOffsets.SpawnZ, 4));
        float heading = BinaryPrimitives.ReadSingleLittleEndian(buf.Slice(MemoryOffsets.SpawnHeading, 4));

        if (!float.IsFinite(y) || !float.IsFinite(x) || !float.IsFinite(z) || !float.IsFinite(heading))
            return false;
        if (MathF.Abs(y) > 100000f || MathF.Abs(x) > 100000f || MathF.Abs(z) > 100000f)
            return false;
        if (heading < -1f || heading > 513f)
            return false;

        string internalName = ReadCString(buf.Slice(MemoryOffsets.SpawnInternal, MemoryOffsets.InternalNameLimit));
        if (internalName.Length < 2 || !IsPrintableAscii(internalName))
            return false;

        string displayName = ReadCString(buf.Slice(MemoryOffsets.SpawnDisplay, MemoryOffsets.DisplayNameLimit));
        if (displayName.Length > 0 && !IsPrintableAscii(displayName))
            return false;

        return true;
    }

    private static bool IsPrintableZoneName(ReadOnlySpan<byte> span)
    {
        int nul = span.IndexOf((byte)0);
        if (nul < 3 || nul > 60) return false;
        for (int i = 0; i < nul; i++)
        {
            byte b = span[i];
            if (b < 0x20 || b > 0x7E) return false;
        }
        return char.IsLetter((char)span[0]);
    }

    private static bool IsZeroPaddedZoneFile(ReadOnlySpan<byte> span)
    {
        int nul = span.IndexOf((byte)0);
        if (nul < 3 || nul > 64) return false;
        for (int i = 0; i < nul; i++)
        {
            char c = (char)span[i];
            if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_'))
                return false;
        }
        for (int i = nul; i < span.Length; i++)
        {
            if (span[i] != 0) return false;
        }
        return true;
    }

    private static string ReadCString(ReadOnlySpan<byte> span)
    {
        int nul = span.IndexOf((byte)0);
        if (nul >= 0) span = span[..nul];
        return Encoding.ASCII.GetString(span);
    }

    private static bool IsPrintableAscii(string text)
    {
        foreach (char c in text)
        {
            if (c < 0x20 || c > 0x7E) return false;
        }
        return true;
    }

    private static IReadOnlyList<string> BuildMissingList(int? zoneRva)
    {
        var list = new List<string>();
        if (zoneRva is null) list.Add(nameof(MemoryOffsets.OffZone));
        list.AddRange([
            nameof(MemoryOffsets.OffZoneFull),
            nameof(MemoryOffsets.OffWorldData),
            nameof(MemoryOffsets.OffZoneId),
            nameof(MemoryOffsets.SpawnLevel),
            nameof(MemoryOffsets.SpawnHp),
            nameof(MemoryOffsets.SpawnHpMax),
            nameof(MemoryOffsets.SpawnMana),
            nameof(MemoryOffsets.SpawnManaMax),
            nameof(MemoryOffsets.SpawnOwner),
            nameof(MemoryOffsets.SpawnPet),
            nameof(MemoryOffsets.SpawnInstance),
        ]);
        return list;
    }
}
