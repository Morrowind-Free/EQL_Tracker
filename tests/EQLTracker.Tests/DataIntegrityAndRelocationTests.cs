using EQLTracker.Core.Memory;
using Xunit;

namespace EQLTracker.Tests;

public sealed class DataIntegrityAndRelocationTests
{
    private static MemoryOffsets FullOffsets(string source = "signature") => new()
    {
        SchemaVersion = MemoryOffsets.CurrentSchemaVersion,
        Build = new ClientBuildIdentity(16_000_000, 0, "testsha256"),
        OffPlayer = 0x100,
        OffZone = 0x280,
        OffZoneFull = 0x300,
        OffWorldData = 0x400,
        OffZoneId = 0x410,
        SpawnLevel = 0x5D4,
        SpawnHp = 0x6C8,
        SpawnHpMax = 0x620,
        SpawnMana = 0x380,
        SpawnManaMax = 0x5F8,
        SpawnOwner = 0x38C,
        SpawnPet = 0x604,
        SpawnInstance = 0x6C2,
        Source = source,
    };

    private static PlayerInfo ValidSelf(
        int level = 50,
        int hp = 2000,
        int hpMax = 2500,
        int mana = 1200,
        int manaMax = 1500,
        float y = 10f,
        float x = 20f,
        float z = 5f,
        float heading = 128f,
        uint spawnId = 1,
        string internalName = "Moriu",
        string displayName = "Moriu") =>
        new(
            0x20000000,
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
            0);

    private static WorldFrame ValidWorld(
        PlayerInfo? self = null,
        IReadOnlyList<RawActor>? actors = null,
        string zoneName = "The Ruins of Sebilis",
        string zoneFile = "sebilis",
        string heldName = "",
        SpawnWalkStats? walkStats = null) =>
        new(
            self ?? ValidSelf(),
            actors ?? [],
            zoneName,
            zoneFile,
            heldName,
            0,
            true,
            true,
            "sebilis",
            walkStats ?? new SpawnWalkStats(1, 0, 0, 0, true));

    [Fact]
    public void WorldFrameValidator_AcceptsValidMeleeUnconsciousAndSoloFrames()
    {
        var offsets = FullOffsets();

        // Standard frame
        Assert.Equal(FrameIntegrityKind.Valid, WorldFrameValidator.Evaluate(ValidWorld(), offsets).Kind);

        // Melee class with Mana = 0, ManaMax = 0 and unconscious negative HP
        var meleeSelf = ValidSelf(hp: -5, hpMax: 2500, mana: 0, manaMax: 0);
        Assert.Equal(FrameIntegrityKind.Valid, WorldFrameValidator.Evaluate(ValidWorld(meleeSelf), offsets).Kind);
    }

    [Fact]
    public void WorldFrameValidator_DetectsDefinitiveCorruptionCases()
    {
        var offsets = FullOffsets();

        // Garbled zone strings
        Assert.Equal(FrameIntegrityKind.Corrupt,
            WorldFrameValidator.Evaluate(ValidWorld(zoneName: "\u0001\u0002bad"), offsets).Kind);
        Assert.Equal(FrameIntegrityKind.Corrupt,
            WorldFrameValidator.Evaluate(ValidWorld(zoneFile: "bad zone!"), offsets).Kind);
        Assert.Equal(FrameIntegrityKind.Corrupt,
            WorldFrameValidator.Evaluate(ValidWorld(heldName: "12345!!!"), offsets).Kind);

        // Impossible vitals
        Assert.Equal(FrameIntegrityKind.Corrupt,
            WorldFrameValidator.Evaluate(ValidWorld(ValidSelf(hpMax: -10)), offsets).Kind);
        Assert.Equal(FrameIntegrityKind.Corrupt,
            WorldFrameValidator.Evaluate(ValidWorld(ValidSelf(hpMax: 60_000_000)), offsets).Kind);
        Assert.Equal(FrameIntegrityKind.Corrupt,
            WorldFrameValidator.Evaluate(ValidWorld(ValidSelf(hp: 7000, hpMax: 2500)), offsets).Kind);
        Assert.Equal(FrameIntegrityKind.Corrupt,
            WorldFrameValidator.Evaluate(ValidWorld(ValidSelf(manaMax: -1)), offsets).Kind);
        Assert.Equal(FrameIntegrityKind.Corrupt,
            WorldFrameValidator.Evaluate(ValidWorld(ValidSelf(mana: 5000, manaMax: 1500)), offsets).Kind);
        Assert.Equal(FrameIntegrityKind.Corrupt,
            WorldFrameValidator.Evaluate(ValidWorld(ValidSelf(mana: 200_000, manaMax: 0)), offsets).Kind);

        // Invalid level
        Assert.Equal(FrameIntegrityKind.Corrupt,
            WorldFrameValidator.Evaluate(ValidWorld(ValidSelf(level: 250)), offsets).Kind);
        Assert.Equal(FrameIntegrityKind.Corrupt,
            WorldFrameValidator.Evaluate(ValidWorld(ValidSelf(level: 0)), offsets).Kind);

        // >= 80% actors with invalid level
        var badActors = Enumerable.Range(1, 10)
            .Select(i => new RawActor(0x20001000 + (ulong)(i * 0x100), (uint)i, SpawnKind.Mob, 0, "a mob", "a_mob00", i, i, 0, 0, 100, 0, 1))
            .ToArray();
        Assert.Equal(FrameIntegrityKind.Corrupt,
            WorldFrameValidator.Evaluate(ValidWorld(actors: badActors), offsets).Kind);

        // Broken player neighbor link & corrupt/unreadable spawn walk
        Assert.Equal(FrameIntegrityKind.Corrupt,
            WorldFrameValidator.Evaluate(ValidWorld(walkStats: new SpawnWalkStats(5, 0, 0, 0, false)), offsets).Kind);
        Assert.Equal(FrameIntegrityKind.Corrupt,
            WorldFrameValidator.Evaluate(ValidWorld(walkStats: new SpawnWalkStats(10, 0, 5, 0, true)), offsets).Kind);
        Assert.Equal(FrameIntegrityKind.Corrupt,
            WorldFrameValidator.Evaluate(ValidWorld(walkStats: new SpawnWalkStats(10, 0, 0, 5, true)), offsets).Kind);
        Assert.Equal(FrameIntegrityKind.Corrupt,
            WorldFrameValidator.Evaluate(ValidWorld(walkStats: new SpawnWalkStats(10, 5, 0, 0, true)), offsets).Kind);
    }

    [Fact]
    public void WorldFrameValidator_ClassifiesMidZoningStatesAsTransientIncomplete()
    {
        var offsets = FullOffsets();

        Assert.Equal(FrameIntegrityKind.TransientIncomplete,
            WorldFrameValidator.Evaluate(ValidWorld(zoneName: "", zoneFile: ""), offsets).Kind);
        Assert.Equal(FrameIntegrityKind.TransientIncomplete,
            WorldFrameValidator.Evaluate(ValidWorld(ValidSelf(hp: 0, hpMax: 0)), offsets).Kind);
        Assert.Equal(FrameIntegrityKind.TransientIncomplete,
            WorldFrameValidator.Evaluate(ValidWorld(ValidSelf(level: 0, hp: 0, hpMax: 0)), offsets).Kind);
    }

    [Fact]
    public void AutoRelocationMonitor_ThresholdsSourceAwareFallbackAndCooldownBackoffWork()
    {
        var monitor = new AutoRelocationMonitor();

        // 2 corrupt frames followed by valid frame -> no relocate, resets streak
        Assert.False(monitor.RecordCorruptFrame(1000, "cache", out _));
        Assert.False(monitor.RecordCorruptFrame(1300, "cache", out _));
        monitor.RecordValidFrame();
        Assert.Equal(0, monitor.ConsecutiveCorrupt);

        // PlayerUnavailable clears transient streak without relocating
        Assert.False(monitor.RecordCorruptFrame(1600, "cache", out _));
        monitor.RecordPlayerUnavailable();
        Assert.Equal(0, monitor.ConsecutiveCorrupt);

        // 3 consecutive corrupt frames on "cache" triggers relocate WITHOUT skipping signature
        Assert.False(monitor.RecordCorruptFrame(2000, "cache", out _));
        Assert.False(monitor.RecordCorruptFrame(2300, "cache", out _));
        Assert.True(monitor.RecordCorruptFrame(2600, "cache", out bool skipSigFromCache));
        Assert.False(skipSigFromCache);

        // Within 3s cooldown -> suppressed even after 3 corrupt frames
        Assert.False(monitor.RecordCorruptFrame(3000, "signature", out _));
        Assert.False(monitor.RecordCorruptFrame(3300, "signature", out _));
        Assert.False(monitor.RecordCorruptFrame(3600, "signature", out _));

        // After 3s cooldown elapses -> "signature" triggers relocate AND sets skipSignatureNext = true
        Assert.True(monitor.RecordCorruptFrame(5700, "signature", out bool skipSigFromSignature));
        Assert.True(skipSigFromSignature);

        // Next cooldown is 6s (2nd relocation, last was at 5700 -> ready at 11700), and "runtime-fallback" does not skip signature flag
        Assert.False(monitor.RecordCorruptFrame(8000, "runtime-fallback", out _));
        Assert.False(monitor.RecordCorruptFrame(8300, "runtime-fallback", out _));
        Assert.False(monitor.RecordCorruptFrame(8600, "runtime-fallback", out _)); // Still inside 6s cooldown
        Assert.True(monitor.RecordCorruptFrame(11800, "runtime-fallback", out bool skipSigFromFallback));
        Assert.False(skipSigFromFallback);

        // Valid frame clears backoff
        monitor.RecordValidFrame();
        Assert.Equal(0, monitor.ConsecutiveRelocations);

        // 12 consecutive incomplete frames trigger relocation
        for (int i = 0; i < AutoRelocationMonitor.IncompleteFrameThreshold - 1; i++)
            Assert.False(monitor.RecordIncompleteFrame(20_000 + i * 300, "signature", out _));
        Assert.True(monitor.RecordIncompleteFrame(25_000, "signature", out bool skipFromIncomplete));
        Assert.True(skipFromIncomplete);

        monitor.Reset();
        Assert.Equal(0, monitor.ConsecutiveIncomplete);
        Assert.Equal(0, monitor.ConsecutiveRelocations);
    }
}
