using System.Buffers.Binary;
using System.Text;
using EQLTracker.Core.Memory;
using Xunit;

namespace EQLTracker.Tests;

public sealed class SnapshotReaderTests
{
    private static byte[] MakeSpawn(
        ulong prev, ulong next,
        float y, float x, float z, float heading,
        string internalName, string displayName,
        byte marker, uint spawnId,
        byte level = 10, int hp = 100, int hpMax = 100, int mana = 50, int manaMax = 100,
        uint ownerId = 0, uint petId = 0xFFFFFFFF, ushort instanceId = 0)
    {
        byte[] buf = new byte[0x700];
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(MemoryOffsets.SpawnPrev, 8), prev);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(MemoryOffsets.SpawnNext, 8), next);
        BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(MemoryOffsets.SpawnY, 4), y);
        BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(MemoryOffsets.SpawnX, 4), x);
        BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(MemoryOffsets.SpawnZ, 4), z);
        BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(MemoryOffsets.SpawnHeading, 4), heading);
        Encoding.UTF8.GetBytes(internalName, buf.AsSpan(MemoryOffsets.SpawnInternal));
        Encoding.UTF8.GetBytes(displayName, buf.AsSpan(MemoryOffsets.SpawnDisplay));
        buf[MemoryOffsets.SpawnMarker] = marker;
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(MemoryOffsets.SpawnId, 4), spawnId);

        buf[0x5D4] = level;
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(0x6C8, 4), hp);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(0x620, 4), hpMax);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(0x380, 4), mana);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(0x5F8, 4), manaMax);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(0x38C, 4), ownerId);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(0x604, 4), petId);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(0x6C2, 2), instanceId);
        return buf;
    }

    private static MemoryOffsets DefaultOffsets() => new()
    {
        SchemaVersion = MemoryOffsets.CurrentSchemaVersion,
        Build = new ClientBuildIdentity(100, 0, "abc"),
        OffPlayer = 0x100,
        OffZone = 0x280,
        OffZoneFull = 0x300,
        SpawnLevel = 0x5D4,
        SpawnHp = 0x6C8,
        SpawnHpMax = 0x620,
        SpawnMana = 0x380,
        SpawnManaMax = 0x5F8,
        SpawnOwner = 0x38C,
        SpawnPet = 0x604,
        SpawnInstance = 0x6C2,
    };

    [Fact]
    public void TryReadWorld_WalksBothDirections_ClassifiesAndSkipsCorpsesAndNaN()
    {
        const ulong modBase = 0x140000000;
        const ulong playerAddr = 0x20000000;
        const ulong mobPrevAddr = 0x20001000;
        const ulong petAddr = 0x20002000;
        const ulong corpseAddr = 0x20003000;
        const ulong nanActorAddr = 0x20004000;
        const ulong otherPlayerAddr = 0x20005000;

        byte[] data = new byte[0x400];
        BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(0x100, 8), playerAddr);
        Encoding.ASCII.GetBytes("befallen\0", data.AsSpan(0x200));
        Encoding.ASCII.GetBytes("Befallen\0", data.AsSpan(0x280));
        Encoding.ASCII.GetBytes("Befallen (Instance 7)\0", data.AsSpan(0x300));

        var mem = new FakeMemorySource();
        mem.Map(modBase, data);
        mem.Map(mobPrevAddr, MakeSpawn(0, playerAddr, 10, 20, 0, 0, "a_skeleton01", "a skeleton", 1, 10, level: 12));
        mem.Map(playerAddr, MakeSpawn(mobPrevAddr, petAddr, 0, 0, 0, 64, "Moriu", "Moriu", 0, 1, level: 50, hp: 800, hpMax: 1000, mana: 300, manaMax: 600, petId: 20, instanceId: 7));
        mem.Map(petAddr, MakeSpawn(playerAddr, corpseAddr, 5, 5, 0, 0, "Xanab", "Xanab", 1, 20, level: 45, hp: 100, ownerId: 1));
        mem.Map(corpseAddr, MakeSpawn(petAddr, nanActorAddr, 12, 0, 0, 0, "a_skeleton_corpse", "a skeleton's corpse", 2, 30));
        mem.Map(nanActorAddr, MakeSpawn(corpseAddr, otherPlayerAddr, float.NaN, 0, 0, 0, "glitched_mob", "Glitched", 1, 40));
        // Cyclic link back to playerAddr to verify cycle protection
        mem.Map(otherPlayerAddr, MakeSpawn(nanActorAddr, playerAddr, 30, 40, 0, 0, "Ally", "Ally", 0, 50, level: 49));

        var world = SnapshotReader.TryReadWorld(mem, modBase, DefaultOffsets());
        Assert.NotNull(world);
        Assert.True(world.IsReadable);
        Assert.Equal("Befallen", world.ZoneName);
        Assert.Equal("befallen", world.ZoneFile);
        Assert.Equal("Befallen (Instance 7)", world.HeldName);
        Assert.Equal(7, world.InstanceId);
        Assert.Equal(0.8, world.Self.HpRatio);
        Assert.Equal(0.5, world.Self.ManaRatio);
        Assert.True(world.WalkStats.HasValidPlayerLink);
        Assert.Equal(1, world.WalkStats.CorruptActorNodes);

        // Expect: skeleton (Mob), Xanab (Pet), Ally (Player). Corpse and NaN actor skipped.
        Assert.Equal(3, world.Actors.Count);
        Assert.Contains(world.Actors, a => a.SpawnId == 10 && a.Kind == SpawnKind.Mob);
        Assert.Contains(world.Actors, a => a.SpawnId == 20 && a.Kind == SpawnKind.Pet);
        Assert.Contains(world.Actors, a => a.SpawnId == 50 && a.Kind == SpawnKind.Player);
    }

    [Fact]
    public void TryReadWorld_ReadsMapZoneFileFromWorldData_ForPublicAndInstancedZones()
    {
        const ulong modBase = 0x140000000;
        const ulong playerAddr = 0x20000000;
        const ulong worldDataAddr = 0x30000000;
        const ulong zoneInfoAddr = 0x30010000;

        byte[] data = new byte[0x500];
        BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(0x100, 8), playerAddr);
        Encoding.ASCII.GetBytes("veeshan_eqlraidgroup\0", data.AsSpan(0x200));
        Encoding.ASCII.GetBytes("Veeshan's Peak\0", data.AsSpan(0x280));
        Encoding.ASCII.GetBytes("Veeshan's Peak - Group\0", data.AsSpan(0x300));
        BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(0x400, 8), worldDataAddr);
        // Instanced zoneId = (12 << 16) | 108 -> baseId = 108
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x410, 4), (12 << 16) | 108);

        byte[] worldData = new byte[MemoryOffsets.WorldDataZoneArrayOffset + 110 * 8];
        BinaryPrimitives.WriteUInt64LittleEndian(
            worldData.AsSpan(MemoryOffsets.WorldDataZoneArrayOffset + 108 * 8, 8),
            zoneInfoAddr);

        byte[] zoneInfo = new byte[0x100];
        Encoding.ASCII.GetBytes("veeshan\0", zoneInfo.AsSpan(MemoryOffsets.ZoneInfoShortNameOffset));

        var playerSpawn = MakeSpawn(0, 0, 10, 20, 0, 0, "Moriu", "Moriu", 0, 1, level: 50, instanceId: 12);
        BinaryPrimitives.WriteUInt16LittleEndian(playerSpawn.AsSpan(0x6C0, 2), 108);

        var mem = new FakeMemorySource();
        mem.Map(modBase, data);
        mem.Map(playerAddr, playerSpawn);
        mem.Map(worldDataAddr, worldData);
        mem.Map(zoneInfoAddr, zoneInfo);

        var offsets = DefaultOffsets() with { OffWorldData = 0x400, OffZoneId = 0x410 };
        var world = SnapshotReader.TryReadWorld(mem, modBase, offsets);
        Assert.NotNull(world);
        Assert.Equal("veeshan_eqlraidgroup", world.ZoneFile);
        Assert.Equal("veeshan", world.MapZoneFile);

        // Normal zoneId <= 1000
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x410, 4), 108);
        var worldPublic = SnapshotReader.TryReadWorld(mem, modBase, offsets);
        Assert.NotNull(worldPublic);
        Assert.Equal("veeshan", worldPublic.MapZoneFile);

        // Fallback to player SpawnZoneId when OffZoneId is missing
        var worldFallback = SnapshotReader.TryReadWorld(mem, modBase, offsets with { OffZoneId = null });
        Assert.NotNull(worldFallback);
        Assert.Equal("veeshan", worldFallback.MapZoneFile);
    }

    [Fact]
    public void TryReadWorld_TracksWalkStatsForBrokenLinksAndUnreadableNodes()
    {
        const ulong modBase = 0x140000000;
        const ulong playerAddr = 0x20000000;
        const ulong unmappedMobAddr = 0x20009000;

        byte[] data = new byte[0x400];
        BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(0x100, 8), playerAddr);

        var mem = new FakeMemorySource();
        mem.Map(modBase, data);
        // Next points to unmapped memory, Prev is an invalid low pointer
        mem.Map(playerAddr, MakeSpawn(0x123, unmappedMobAddr, 0, 0, 0, 0, "Moriu", "Moriu", 0, 1));

        var world = SnapshotReader.TryReadWorld(mem, modBase, DefaultOffsets());
        Assert.NotNull(world);
        Assert.False(world.WalkStats.HasValidPlayerLink);
        Assert.Equal(1, world.WalkStats.UnreadableNodes);
        Assert.Equal(1, world.WalkStats.InvalidPointerLinks);
    }

    [Fact]
    public void TryReadWorld_HandlesInvalidOffsetsAndNonFiniteSelfSafely()
    {
        const ulong modBase = 0x140000000;
        const ulong playerAddr = 0x20000000;
        byte[] data = new byte[0x200];
        BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(0x100, 8), playerAddr);

        var mem = new FakeMemorySource();
        mem.Map(modBase, data);
        mem.Map(playerAddr, MakeSpawn(0, 0, float.NaN, 0, 0, 0, "Moriu", "Moriu", 0, 1));

        var offsets = DefaultOffsets();
        Assert.Null(SnapshotReader.TryReadWorld(mem, modBase, offsets)); // NaN self

        // Valid self, but out-of-bounds negative optional offsets should not throw
        mem.Map(playerAddr, MakeSpawn(0, 0, 1, 2, 3, 0, "Moriu", "Moriu", 0, 1));
        var badOptOffsets = offsets with { OffZone = null, SpawnLevel = -5, SpawnHp = -1, SpawnHpMax = null };
        var world = SnapshotReader.TryReadWorld(mem, modBase, badOptOffsets);
        Assert.NotNull(world);
        Assert.True(world.IsReadable);
        Assert.Equal(0, world.Self.Level);
        Assert.Equal(0, world.Self.Hp);

        // Negative OffPlayer returns null
        Assert.Null(SnapshotReader.TryReadWorld(mem, modBase, offsets with { OffPlayer = -1 }));

        // Non-finite heading on non-player actor is sanitized to 0f, and out-of-bounds SpawnHpMax sets HasHpMaxOffset=false
        const ulong mobAddr = 0x20001000;
        mem.Map(playerAddr, MakeSpawn(0, mobAddr, 1, 2, 3, 0, "Moriu", "Moriu", 0, 1));
        mem.Map(mobAddr, MakeSpawn(playerAddr, 0, 10, 20, 0, float.NaN, "a_bat01", "a bat", 1, 2));
        var sanitizedWorld = SnapshotReader.TryReadWorld(mem, modBase, offsets with { OffZone = null, SpawnHp = -1, SpawnHpMax = -1 });
        Assert.NotNull(sanitizedWorld);
        Assert.False(sanitizedWorld.HasHpMaxOffset);
        Assert.Single(sanitizedWorld.Actors);
        Assert.Equal(0f, sanitizedWorld.Actors[0].Heading);
        Assert.Null(sanitizedWorld.Actors[0].HpPercent);

        // Living mob containing "corpse" in name (not marker=2, not *_corpse) must remain visible
        mem.Map(mobAddr, MakeSpawn(playerAddr, 0, 10, 20, 0, 0, "a_corpse_eater01", "a corpse eater", 1, 99));
        var eaterWorld = SnapshotReader.TryReadWorld(mem, modBase, offsets with { OffZone = null });
        Assert.NotNull(eaterWorld);
        Assert.Contains(eaterWorld.Actors, a => a.InternalName == "a_corpse_eater01");
    }
}