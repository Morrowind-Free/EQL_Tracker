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
    int HpPercent,
    uint OwnerId,
    byte Marker);

public sealed record WorldFrame(
    PlayerInfo Self,
    IReadOnlyList<RawActor> Actors,
    string ZoneName,
    string ZoneFile,
    string HeldName,
    int InstanceId,
    bool HasZoneOffset,
    bool HasHpMaxOffset)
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

        // Walk spawn doubly-linked list
        var seen = new HashSet<ulong>(256);
        var queue = new Queue<ulong>(256);
        queue.Enqueue(playerAddr);

        PlayerInfo? self = null;
        int playerInstance = 0;
        bool hasHpOffset = InBounds(offsets.SpawnHp, 4, readSize);
        var actors = new List<RawActor>(128);

        try
        {
            Span<byte> spawnSpan = buf.AsSpan(0, readSize);
            while (queue.Count > 0)
            {
                ulong addr = queue.Dequeue();
                if (addr == 0 || !seen.Add(addr))
                    continue;
                if (seen.Count > MemoryOffsets.MaxSpawnWalk)
                    break;
                if (!MemoryOffsets.IsValidUserPointer(addr))
                    continue;
                if (!mem.TryRead(addr, spawnSpan))
                {
                    if (addr == playerAddr) return null;
                    continue;
                }

                ulong prev = BinaryPrimitives.ReadUInt64LittleEndian(spawnSpan.Slice(MemoryOffsets.SpawnPrev, 8));
                ulong next = BinaryPrimitives.ReadUInt64LittleEndian(spawnSpan.Slice(MemoryOffsets.SpawnNext, 8));
                float y = BinaryPrimitives.ReadSingleLittleEndian(spawnSpan.Slice(MemoryOffsets.SpawnY, 4));
                float x = BinaryPrimitives.ReadSingleLittleEndian(spawnSpan.Slice(MemoryOffsets.SpawnX, 4));
                float z = BinaryPrimitives.ReadSingleLittleEndian(spawnSpan.Slice(MemoryOffsets.SpawnZ, 4));
                float heading = BinaryPrimitives.ReadSingleLittleEndian(spawnSpan.Slice(MemoryOffsets.SpawnHeading, 4));
                byte marker = spawnSpan[MemoryOffsets.SpawnMarker];

                if (addr == playerAddr)
                {
                    if (!float.IsFinite(y) || !float.IsFinite(x) || !float.IsFinite(z) || !float.IsFinite(heading))
                        return null;

                    string internalName = ReadCString(spawnSpan.Slice(MemoryOffsets.SpawnInternal, MemoryOffsets.InternalNameLimit));
                    string displayName = ReadCString(spawnSpan.Slice(MemoryOffsets.SpawnDisplay, MemoryOffsets.DisplayNameLimit));
                    uint spawnId = BinaryPrimitives.ReadUInt32LittleEndian(spawnSpan.Slice(MemoryOffsets.SpawnId, 4));
                    int level = InBounds(offsets.SpawnLevel, 1, readSize) ? spawnSpan[offsets.SpawnLevel!.Value] : 0;
                    int hp = hasHpOffset ? BinaryPrimitives.ReadInt32LittleEndian(spawnSpan.Slice(offsets.SpawnHp!.Value, 4)) : 100;
                    uint rawPet = InBounds(offsets.SpawnPet, 4, readSize) ? BinaryPrimitives.ReadUInt32LittleEndian(spawnSpan.Slice(offsets.SpawnPet!.Value, 4)) : 0;
                    uint petId = rawPet == PetNone ? 0 : rawPet;
                    playerInstance = InBounds(offsets.SpawnInstance, 2, readSize) ? BinaryPrimitives.ReadUInt16LittleEndian(spawnSpan.Slice(offsets.SpawnInstance!.Value, 2)) : 0;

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
                else if (marker != 2 && float.IsFinite(y) && float.IsFinite(x) && float.IsFinite(z))
                {
                    string internalName = ReadCString(spawnSpan.Slice(MemoryOffsets.SpawnInternal, MemoryOffsets.InternalNameLimit));
                    if (!IsCorpse(marker, internalName))
                    {
                        string displayName = ReadCString(spawnSpan.Slice(MemoryOffsets.SpawnDisplay, MemoryOffsets.DisplayNameLimit));
                        uint spawnId = BinaryPrimitives.ReadUInt32LittleEndian(spawnSpan.Slice(MemoryOffsets.SpawnId, 4));
                        int hp = hasHpOffset ? BinaryPrimitives.ReadInt32LittleEndian(spawnSpan.Slice(offsets.SpawnHp!.Value, 4)) : 100;
                        uint ownerId = InBounds(offsets.SpawnOwner, 4, readSize) ? BinaryPrimitives.ReadUInt32LittleEndian(spawnSpan.Slice(offsets.SpawnOwner!.Value, 4)) : 0;

                        if (ClassifySpawn(self!.PetId, spawnId, marker, ownerId, hp, hasHpOffset, internalName, displayName) is { } kind)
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

                if (prev != 0 && !seen.Contains(prev)) queue.Enqueue(prev);
                if (next != 0 && !seen.Contains(next)) queue.Enqueue(next);
            }
        }
        finally
        {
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

        return new WorldFrame(
            self,
            actors,
            zoneName,
            zoneFile,
            heldName,
            playerInstance,
            offsets.OffZone is > 0,
            InBounds(offsets.SpawnHpMax, 4, readSize));
    }

    private static bool InBounds(int? offset, int width, int bufferLen) =>
        offset is int v && v >= 0 && v <= bufferLen - width;

    private static bool IsCorpse(byte marker, string internalName) =>
        marker == 2 || internalName.Contains("corpse", StringComparison.OrdinalIgnoreCase);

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

    private static string ReadCStringFromMemory(IMemorySource mem, ulong address, int maxLen)
    {
        Span<byte> buf = maxLen <= 256 ? stackalloc byte[maxLen] : new byte[maxLen];
        if (!mem.TryRead(address, buf))
            return string.Empty;
        return ReadCString(buf);
    }

    private static string ReadCString(ReadOnlySpan<byte> span)
    {
        int nul = span.IndexOf((byte)0);
        if (nul >= 0) span = span[..nul];
        if (span.IsEmpty) return string.Empty;
        return Encoding.UTF8.GetString(span);
    }
}
