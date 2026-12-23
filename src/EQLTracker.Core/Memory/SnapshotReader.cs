using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace EQLTracker.Core.Memory;

public enum SpawnKind
{
    Mob,
    Player,
    Pet,
}

public sealed record PlayerInfo(
    ulong Address,
    uint SpawnId,
    string InternalName,
    string DisplayName,
    float Y,
    float X,
    float Z,
    float Heading,
    int Level,
    int Hp,
    int HpMax,
    double? HpRatio,
    int Mana,
    int ManaMax,
    double? ManaRatio,
    uint PetId);

public sealed record RawActor(
    ulong Address,
    uint SpawnId,
    SpawnKind Kind,
    int Level,
    string DisplayName,
    string InternalName,
    float Y,
    float X,
    float Z,
    float Heading,
    int? HpPercent,
    uint OwnerId,
    byte Marker);

public readonly record struct SpawnWalkStats(
    int TotalVisited,
    int UnreadableNodes,
    int InvalidPointerLinks,
    int CorruptActorNodes,
    bool HasValidPlayerLink);

public sealed record WorldFrame(
    PlayerInfo Self,
    IReadOnlyList<RawActor> Actors,
    string ZoneName,
    string ZoneFile,
    string HeldName,
    int InstanceId,
    bool HasZoneOffset,
    bool HasHpMaxOffset,
    string MapZoneFile = "",
    SpawnWalkStats WalkStats = default)
{
    public bool IsReadable
    {
        get
        {
            if (HasZoneOffset && string.IsNullOrWhiteSpace(ZoneName))
                return false;
            if (HasHpMaxOffset && Self.HpMax <= 0)
                return false;
            return true;
        }
    }
}

/// <summary>
/// Reads one atomic WorldFrame from process memory using auto-located MemoryOffsets.
/// </summary>
public static class SnapshotReader
{
    private const uint PetNone = 0xFFFFFFFF;
    private const int MaxCachedActorNames = 2048;

    private sealed class CachedActorNames
    {
        public byte[]? InternalBytes;
        public string InternalText = string.Empty;
        public byte[]? DisplayBytes;
        public string DisplayText = string.Empty;
    }

    private sealed class WalkScratch
    {
        public readonly HashSet<ulong> Seen = new(256);
        public readonly Queue<ulong> Queue = new(256);
        public readonly Dictionary<uint, CachedActorNames> NameCache = new(256);
    }

    [ThreadStatic]
    private static WalkScratch? t_scratch;

    public static WorldFrame? TryReadWorld(IMemorySource mem, ulong moduleBase, MemoryOffsets offsets)
    {
        if (offsets.OffPlayer <= 0)
            return null;

        Span<byte> ptrBuf = stackalloc byte[8];
        if (!mem.TryRead(moduleBase + (ulong)offsets.OffPlayer, ptrBuf))
            return null;

        ulong playerAddr = BinaryPrimitives.ReadUInt64LittleEndian(ptrBuf);
        if (!MemoryOffsets.IsValidUserPointer(playerAddr))
            return null;

        int readSize = offsets.SpawnReadSize;
        byte[] buf = ArrayPool<byte>.Shared.Rent(readSize);

        // Walk spawn doubly-linked list using thread-local scratch collections
        var scratch = t_scratch ??= new WalkScratch();
        var seen = scratch.Seen;
        var queue = scratch.Queue;
        var nameCache = scratch.NameCache;
        seen.Clear();
        queue.Clear();
        if (nameCache.Count > MaxCachedActorNames)
            nameCache.Clear();
        queue.Enqueue(playerAddr);

        PlayerInfo? self = null;
        int playerInstance = 0;
        int playerZoneId = 0;
        ulong playerPrev = 0;
        ulong playerNext = 0;
        bool hasValidPlayerLink = false;
        int totalVisited = 0;
        int unreadableNodes = 0;
        int invalidPointerLinks = 0;
        int corruptActorNodes = 0;
        bool hasHpOffset = InBounds(offsets.SpawnHp, 4, readSize);
        var actors = new List<RawActor>(128);

        try
        {
            Span<byte> spawnSpan = buf.AsSpan(0, readSize);
            while (queue.Count > 0)
            {
                ulong addr = queue.Dequeue();
                if (addr == 0 || !MemoryOffsets.IsValidUserPointer(addr))
                    continue;
                if (seen.Count >= MemoryOffsets.MaxSpawnWalk)
                {
                    if (seen.Contains(addr)) continue;
                    break;
                }
                if (!seen.Add(addr))
                    continue;

                totalVisited++;
                if (!mem.TryRead(addr, spawnSpan))
                {
                    if (addr == playerAddr) return null;
                    unreadableNodes++;
                    continue;
                }

                ulong prev = BinaryPrimitives.ReadUInt64LittleEndian(spawnSpan.Slice(MemoryOffsets.SpawnPrev, 8));
                ulong next = BinaryPrimitives.ReadUInt64LittleEndian(spawnSpan.Slice(MemoryOffsets.SpawnNext, 8));
                if (prev != 0 && !MemoryOffsets.IsValidUserPointer(prev)) invalidPointerLinks++;
                if (next != 0 && !MemoryOffsets.IsValidUserPointer(next)) invalidPointerLinks++;

                float y = BinaryPrimitives.ReadSingleLittleEndian(spawnSpan.Slice(MemoryOffsets.SpawnY, 4));
                float x = BinaryPrimitives.ReadSingleLittleEndian(spawnSpan.Slice(MemoryOffsets.SpawnX, 4));
                float z = BinaryPrimitives.ReadSingleLittleEndian(spawnSpan.Slice(MemoryOffsets.SpawnZ, 4));
                float heading = BinaryPrimitives.ReadSingleLittleEndian(spawnSpan.Slice(MemoryOffsets.SpawnHeading, 4));
                byte marker = spawnSpan[MemoryOffsets.SpawnMarker];

                if (addr == playerAddr)
                {
                    if (marker != 0 || !float.IsFinite(y) || !float.IsFinite(x) || !float.IsFinite(z) || !float.IsFinite(heading))
                        return null;

                    playerPrev = prev;
                    playerNext = next;
                    if (prev == 0 && next == 0)
                        hasValidPlayerLink = true;

                    string internalName = ReadCString(spawnSpan.Slice(MemoryOffsets.SpawnInternal, MemoryOffsets.InternalNameLimit));
                    string displayName = ReadCString(spawnSpan.Slice(MemoryOffsets.SpawnDisplay, MemoryOffsets.DisplayNameLimit));
                    uint spawnId = BinaryPrimitives.ReadUInt32LittleEndian(spawnSpan.Slice(MemoryOffsets.SpawnId, 4));
                    int level = InBounds(offsets.SpawnLevel, 1, readSize) ? spawnSpan[offsets.SpawnLevel!.Value] : 0;
                    int hp = hasHpOffset ? BinaryPrimitives.ReadInt32LittleEndian(spawnSpan.Slice(offsets.SpawnHp!.Value, 4)) : 0;
                    uint rawPet = InBounds(offsets.SpawnPet, 4, readSize) ? BinaryPrimitives.ReadUInt32LittleEndian(spawnSpan.Slice(offsets.SpawnPet!.Value, 4)) : 0;
                    uint petId = rawPet == PetNone ? 0 : rawPet;
                    playerInstance = InBounds(offsets.SpawnInstance, 2, readSize) ? BinaryPrimitives.ReadUInt16LittleEndian(spawnSpan.Slice(offsets.SpawnInstance!.Value, 2)) : 0;
                    playerZoneId = InBounds(offsets.SpawnZoneId, 2, readSize) ? BinaryPrimitives.ReadUInt16LittleEndian(spawnSpan.Slice(offsets.SpawnZoneId!.Value, 2)) : 0;

                    int hpMax = InBounds(offsets.SpawnHpMax, 4, readSize) ? BinaryPrimitives.ReadInt32LittleEndian(spawnSpan.Slice(offsets.SpawnHpMax!.Value, 4)) : 0;
                    int mana = InBounds(offsets.SpawnMana, 4, readSize) ? BinaryPrimitives.ReadInt32LittleEndian(spawnSpan.Slice(offsets.SpawnMana!.Value, 4)) : 0;
                    int manaMax = InBounds(offsets.SpawnManaMax, 4, readSize) ? BinaryPrimitives.ReadInt32LittleEndian(spawnSpan.Slice(offsets.SpawnManaMax!.Value, 4)) : 0;
                    self = new PlayerInfo(
                        addr,
                        spawnId,
                        internalName,
                        displayName,
                        y,
                        x,
                        z,
                        heading,
                        level,
                        hp,
                        hpMax,
                        hpMax > 0 ? (double)hp / hpMax : null,
                        mana,
                        manaMax,
                        manaMax > 0 ? (double)mana / manaMax : null,
                        petId);
                }
                else
                {
                    if ((addr == playerPrev && next == playerAddr) ||
                        (addr == playerNext && prev == playerAddr))
                    {
                        hasValidPlayerLink = true;
                    }

                    if (marker > 2 ||
                        !float.IsFinite(y) || !float.IsFinite(x) || !float.IsFinite(z) ||
                        MathF.Abs(y) > 100_000f || MathF.Abs(x) > 100_000f || MathF.Abs(z) > 100_000f)
                    {
                        corruptActorNodes++;
                    }
                    else if (marker != 2)
                    {
                        uint spawnId = BinaryPrimitives.ReadUInt32LittleEndian(spawnSpan.Slice(MemoryOffsets.SpawnId, 4));
                        if (!TryReadPrintableCachedAscii(spawnSpan.Slice(MemoryOffsets.SpawnInternal, MemoryOffsets.InternalNameLimit), spawnId, isDisplay: false, nameCache, out string internalName) ||
                            !TryReadPrintableCachedAscii(spawnSpan.Slice(MemoryOffsets.SpawnDisplay, MemoryOffsets.DisplayNameLimit), spawnId, isDisplay: true, nameCache, out string displayName))
                        {
                            corruptActorNodes++;
                        }
                        else if (!IsCorpse(marker, internalName.AsSpan()))
                        {
                            int? hp = hasHpOffset ? BinaryPrimitives.ReadInt32LittleEndian(spawnSpan.Slice(offsets.SpawnHp!.Value, 4)) : null;
                            uint ownerId = InBounds(offsets.SpawnOwner, 4, readSize) ? BinaryPrimitives.ReadUInt32LittleEndian(spawnSpan.Slice(offsets.SpawnOwner!.Value, 4)) : 0;

                            if (ClassifySpawn(self!.PetId, spawnId, marker, ownerId, hp ?? 0, hasHpOffset, internalName, displayName) is { } kind)
                            {
                                int level = InBounds(offsets.SpawnLevel, 1, readSize) ? spawnSpan[offsets.SpawnLevel!.Value] : 0;
                                float safeHeading = float.IsFinite(heading) ? heading : 0f;
                                actors.Add(new RawActor(
                                    addr,
                                    spawnId,
                                    kind,
                                    level,
                                    displayName,
                                    internalName,
                                    y,
                                    x,
                                    z,
                                    safeHeading,
                                    hp,
                                    ownerId,
                                    marker));
                            }
                        }
                    }
                }

                if (prev != 0 && !seen.Contains(prev) && MemoryOffsets.IsValidUserPointer(prev)) queue.Enqueue(prev);
                if (next != 0 && !seen.Contains(next) && MemoryOffsets.IsValidUserPointer(next)) queue.Enqueue(next);
            }
        }
        finally
        {
            seen.Clear();
            queue.Clear();
            ArrayPool<byte>.Shared.Return(buf);
        }

        if (self is null) return null;

        string zoneName = offsets.OffZone is int zOff && zOff > 0
            ? ReadCStringFromMemory(mem, moduleBase + (ulong)zOff, MemoryOffsets.ZoneNameLimit)
            : string.Empty;

        string zoneFile = offsets.OffZoneFile is int zFileOff && zFileOff > 0
            ? ReadCStringFromMemory(mem, moduleBase + (ulong)zFileOff, MemoryOffsets.ZoneNameLimit)
            : string.Empty;

        string heldName = offsets.OffZoneFull is int zfOff && zfOff > 0
            ? ReadCStringFromMemory(mem, moduleBase + (ulong)zfOff, MemoryOffsets.ZoneNameLimit)
            : string.Empty;

        string mapZoneFile = TryReadWorldDataZoneShortName(mem, moduleBase, offsets, playerZoneId);

        return new WorldFrame(
            self,
            actors,
            zoneName,
            zoneFile,
            heldName,
            playerInstance,
            offsets.OffZone is > 0,
            InBounds(offsets.SpawnHpMax, 4, readSize),
            mapZoneFile,
            new SpawnWalkStats(totalVisited, unreadableNodes, invalidPointerLinks, corruptActorNodes, hasValidPlayerLink));
    }

    private static bool InBounds(int? offset, int width, int bufferLen) =>
        offset is int v && v >= 0 && v <= bufferLen - width;

    private static bool IsCorpse(byte marker, ReadOnlySpan<char> internalName)
    {
        if (marker == 2) return true;
        if (internalName.IsEmpty) return false;
        int end = internalName.Length;
        while (end > 0 && (uint)(internalName[end - 1] - '0') <= 9)
            end--;
        return internalName[..end].EndsWith("_corpse", StringComparison.OrdinalIgnoreCase);
    }

    private static SpawnKind? ClassifySpawn(
        uint selfPetId, uint spawnId, byte marker, uint ownerId, int hp, bool hasHpOffset, string internalName, string displayName)
    {
        if (selfPetId != 0 && spawnId == selfPetId)
            return (!hasHpOffset || hp > 0) ? SpawnKind.Pet : null;

        if (string.IsNullOrEmpty(internalName) && string.IsNullOrEmpty(displayName))
            return null;

        // EverQuest SPAWN_MARKER: 0 = Player, 1 = NPC/Mob (ownerId != 0 = Pet), 2 = Corpse
        if (marker == 0)
            return SpawnKind.Player;

        if (marker == 1)
            return ownerId == 0 ? SpawnKind.Mob : SpawnKind.Pet;

        return SpawnKind.Mob;
    }

    private static string TryReadWorldDataZoneShortName(
        IMemorySource mem, ulong moduleBase, MemoryOffsets offsets, int playerZoneId)
    {
        if (offsets.OffWorldData is not int wdOff || wdOff <= 0)
            return string.Empty;

        int zoneId = 0;
        Span<byte> buf = stackalloc byte[8];
        if (offsets.OffZoneId is int zIdOff && zIdOff > 0 &&
            mem.TryRead(moduleBase + (ulong)zIdOff, buf[..4]))
        {
            zoneId = BinaryPrimitives.ReadInt32LittleEndian(buf[..4]);
        }

        if (zoneId <= 0)
            zoneId = playerZoneId;

        if (zoneId <= 0)
            return string.Empty;

        int baseId = zoneId <= MemoryOffsets.MaxBaseZoneId ? zoneId : (zoneId & 0x7FFF);
        if (baseId < 1 || baseId > MemoryOffsets.MaxBaseZoneId)
            return string.Empty;

        if (!mem.TryRead(moduleBase + (ulong)wdOff, buf))
            return string.Empty;

        ulong worldDataPtr = BinaryPrimitives.ReadUInt64LittleEndian(buf);
        if (!MemoryOffsets.IsValidUserPointer(worldDataPtr))
            return string.Empty;

        ulong zoneSlotAddr = worldDataPtr + MemoryOffsets.WorldDataZoneArrayOffset + (ulong)baseId * 8;
        if (!mem.TryRead(zoneSlotAddr, buf))
            return string.Empty;

        ulong zoneInfoPtr = BinaryPrimitives.ReadUInt64LittleEndian(buf);
        if (!MemoryOffsets.IsValidUserPointer(zoneInfoPtr))
            return string.Empty;

        string shortName = ReadCStringFromMemory(mem, zoneInfoPtr + MemoryOffsets.ZoneInfoShortNameOffset, 64);
        return IsValidZoneShortName(shortName) ? shortName : string.Empty;
    }

    private static bool IsValidZoneShortName(string text)
    {
        if (text.Length < 2)
            return false;

        foreach (char c in text)
        {
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-'))
                return false;
        }
        return true;
    }

    private static bool TryReadPrintableCachedAscii(
        ReadOnlySpan<byte> span,
        uint spawnId,
        bool isDisplay,
        Dictionary<uint, CachedActorNames> cache,
        out string value)
    {
        int nul = span.IndexOf((byte)0);
        if (nul >= 0) span = span[..nul];

        for (int i = 0; i < span.Length; i++)
        {
            byte b = span[i];
            if (b < 0x20 || b > 0x7E)
            {
                value = string.Empty;
                return false;
            }
        }

        if (span.IsEmpty)
        {
            value = string.Empty;
            return true;
        }

        if (cache.TryGetValue(spawnId, out var slot))
        {
            byte[]? cachedBytes = isDisplay ? slot.DisplayBytes : slot.InternalBytes;
            if (cachedBytes is not null && cachedBytes.AsSpan().SequenceEqual(span))
            {
                value = isDisplay ? slot.DisplayText : slot.InternalText;
                return true;
            }
        }
        else
        {
            if (cache.Count >= MaxCachedActorNames)
                cache.Clear();
            slot = new CachedActorNames();
            cache[spawnId] = slot;
        }

        value = Encoding.ASCII.GetString(span);
        if (isDisplay)
        {
            slot.DisplayBytes = span.ToArray();
            slot.DisplayText = value;
        }
        else
        {
            slot.InternalBytes = span.ToArray();
            slot.InternalText = value;
        }
        return true;
    }

    private static string ReadCStringFromMemory(IMemorySource mem, ulong address, int maxLen)
    {
        Span<byte> buf = maxLen <= 256 ? stackalloc byte[maxLen] : new byte[maxLen];
        if (mem.TryRead(address, buf))
            return ReadCString(buf);

        // Fallback when string sits near an unmapped page boundary
        int pageRemaining = (int)(0x1000UL - (address & 0xFFFUL));
        if (pageRemaining >= maxLen)
            return string.Empty;

        int readLen = Math.Min(maxLen, pageRemaining);
        if (readLen > 0 && mem.TryRead(address, buf[..readLen]))
            return ReadCString(buf[..readLen]);

        for (int len = Math.Min(readLen, 32); len >= 4; len /= 2)
        {
            if (mem.TryRead(address, buf[..len]))
                return ReadCString(buf[..len]);
        }
        return string.Empty;
    }

    private static string ReadCString(ReadOnlySpan<byte> span)
    {
        int nul = span.IndexOf((byte)0);
        if (nul >= 0) span = span[..nul];
        if (span.IsEmpty) return string.Empty;
        return Encoding.UTF8.GetString(span);
    }
}
