namespace EQLTracker.Core.Memory;

/// <summary>
/// Complete set of offsets required to read world, player, zone, and spawn list from eqgame.exe.
/// Spawn header fields (Prev..Id) are stable across builds; global RVAs and dynamic spawn fields
/// are auto-located per build.
/// </summary>
public sealed record MemoryOffsets
{
    // Fixed spawn header offsets (stable across EQL builds)
    public const int SpawnPrev = 0x08;
    public const int SpawnNext = 0x10;
    public const int SpawnY = 0x74;
    public const int SpawnX = 0x78;
    public const int SpawnZ = 0x7C;
    public const int SpawnHeading = 0x94;
    public const int SpawnInternal = 0xB8;
    public const int SpawnDisplay = 0xF8;
    public const int SpawnMarker = 0x139;
    public const int SpawnId = 0x178;

    public const int InternalNameLimit = 0x40;
    public const int DisplayNameLimit = 0x40;
    public const int ZoneNameLimit = 128;

    public const ulong UserPointerMin = 0x10000;
    public const ulong UserPointerMax = 0x7FFFFFFFFFFF;
    public const int MaxSpawnWalk = 5000;

    public const int CurrentSchemaVersion = 2;
    public const int WorldDataZoneArrayOffset = 0x30;
    public const int ZoneInfoShortNameOffset = 0x10;
    public const int MaxBaseZoneId = 1000;
    private const int MaxOptionalOffset = 0x4000;

    public int SchemaVersion { get; init; } = 0;
    public required ClientBuildIdentity Build { get; init; }
    public required int OffPlayer { get; init; }

    public int? OffZone { get; init; }
    public int? OffZoneFull { get; init; }
    public int? OffZoneFile => OffZone is int z && z >= 0x80 ? z - 0x80 : null;
    public int? OffWorldData { get; init; }
    public int? OffZoneId { get; init; }

    public int? SpawnLevel { get; init; }
    public int? SpawnHp { get; init; }
    public int? SpawnHpMax { get; init; }
    public int? SpawnMana { get; init; }
    public int? SpawnManaMax { get; init; }
    public int? SpawnOwner { get; init; }
    public int? SpawnPet { get; init; }
    public int? SpawnInstance { get; init; }
    public int? SpawnZoneId => SpawnInstance is int inst && inst >= 2 ? inst - 2 : null;

    public string Source { get; init; } = "signature";
    public IReadOnlyList<string> MissingOptionalFields { get; init; } = [];

    /// <summary>
    /// Minimum contiguous byte span to read per spawn so all located fields fit in one ReadProcessMemory call.
    /// </summary>
    public int SpawnReadSize
    {
        get
        {
            int max = SpawnId + 4;
            ExtendEnd(ref max, SpawnLevel);
            ExtendEnd(ref max, SpawnHp);
            ExtendEnd(ref max, SpawnHpMax);
            ExtendEnd(ref max, SpawnMana);
            ExtendEnd(ref max, SpawnManaMax);
            ExtendEnd(ref max, SpawnOwner);
            ExtendEnd(ref max, SpawnPet);
            ExtendEnd(ref max, SpawnInstance);
            return Math.Max(0x700, (max + 0x1F) & ~0x1F);
        }
    }

    public bool IsSane() =>
        OffPlayer > 0 &&
        (OffZone is null || OffZone > 0) &&
        (OffZoneFull is null || OffZoneFull > 0) &&
        (OffWorldData is null || OffWorldData > 0) &&
        (OffZoneId is null || OffZoneId > 0) &&
        IsValidOptionalOffset(SpawnLevel) &&
        IsValidOptionalOffset(SpawnHp) &&
        IsValidOptionalOffset(SpawnHpMax) &&
        IsValidOptionalOffset(SpawnMana) &&
        IsValidOptionalOffset(SpawnManaMax) &&
        IsValidOptionalOffset(SpawnOwner) &&
        IsValidOptionalOffset(SpawnPet) &&
        IsValidOptionalOffset(SpawnInstance);

    private static void ExtendEnd(ref int max, int? offset)
    {
        if (offset is int v && v >= 0 && v <= MaxOptionalOffset && v + 8 > max)
            max = v + 8;
    }

    private static bool IsValidOptionalOffset(int? offset) =>
        offset is not int v || (v >= 0 && v <= MaxOptionalOffset);

    public static bool IsValidUserPointer(ulong ptr) => ptr >= UserPointerMin && ptr <= UserPointerMax;
}
