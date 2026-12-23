using System.Buffers.Binary;
using System.Text;
using EQLTracker.Core.Memory;
using Xunit;

namespace EQLTracker.Tests;

public sealed class RuntimeFallbackTests
{
    [Fact]
    public void ValidateAndFallback_FindsPlayerAndZoneAndDetectsNullPointer()
    {
        const ulong moduleBase = 0x140000000;
        const int dataRva = 0xCF0000;
        const ulong playerAddr = 0x20000000;
        const ulong mobAddr = 0x20002000;

        var dataBytes = new byte[0x2000];
        BinaryPrimitives.WriteUInt64LittleEndian(dataBytes.AsSpan(0x100, 8), playerAddr);
        Encoding.ASCII.GetBytes("crushbone\0", dataBytes.AsSpan(0x200));
        Encoding.ASCII.GetBytes("Clan Crushbone\0", dataBytes.AsSpan(0x280));

        var playerBytes = new byte[0x780];
        BinaryPrimitives.WriteUInt64LittleEndian(playerBytes.AsSpan(MemoryOffsets.SpawnNext, 8), mobAddr);
        BinaryPrimitives.WriteSingleLittleEndian(playerBytes.AsSpan(MemoryOffsets.SpawnY, 4), 10f);
        BinaryPrimitives.WriteSingleLittleEndian(playerBytes.AsSpan(MemoryOffsets.SpawnHeading, 4), 128f);
        Encoding.ASCII.GetBytes("Moriu\0", playerBytes.AsSpan(MemoryOffsets.SpawnInternal));
        Encoding.ASCII.GetBytes("Moriu\0", playerBytes.AsSpan(MemoryOffsets.SpawnDisplay));
        playerBytes[MemoryOffsets.SpawnMarker] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(playerBytes.AsSpan(MemoryOffsets.SpawnId, 4), 101);

        var mobBytes = new byte[0x780];
        BinaryPrimitives.WriteUInt64LittleEndian(mobBytes.AsSpan(MemoryOffsets.SpawnPrev, 8), playerAddr);
        BinaryPrimitives.WriteSingleLittleEndian(mobBytes.AsSpan(MemoryOffsets.SpawnY, 4), 25f);
        Encoding.ASCII.GetBytes("a_orc01\0", mobBytes.AsSpan(MemoryOffsets.SpawnInternal));
        Encoding.ASCII.GetBytes("an orc\0", mobBytes.AsSpan(MemoryOffsets.SpawnDisplay));
        mobBytes[MemoryOffsets.SpawnMarker] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(mobBytes.AsSpan(MemoryOffsets.SpawnId, 4), 202);

        var mem = new FakeMemorySource();
        mem.Map(moduleBase + (ulong)dataRva, dataBytes);
        mem.Map(playerAddr, playerBytes);
        mem.Map(mobAddr, mobBytes);

        int? foundPlayer = RuntimeFallbackLocator.TryFindPlayerRva(mem, moduleBase, dataRva, dataBytes.Length);
        int? foundZone = RuntimeFallbackLocator.TryFindZoneRva(mem, moduleBase, dataRva, dataBytes.Length);

        Assert.Equal(dataRva + 0x100, foundPlayer);
        Assert.Equal(dataRva + 0x280, foundZone);

        var offsets = new MemoryOffsets
        {
            Build = new ClientBuildIdentity(100, 0, "abc123456789"),
            OffPlayer = foundPlayer!.Value,
            OffZone = foundZone,
        };
        Assert.Equal(LiveValidationResult.Valid, RuntimeFallbackLocator.ValidateLiveFrame(mem, moduleBase, offsets));

        // Zeroing player pointer (zoning/char select) yields PlayerUnavailable, not InvalidLayout
        BinaryPrimitives.WriteUInt64LittleEndian(dataBytes.AsSpan(0x100, 8), 0);
        Assert.Equal(LiveValidationResult.PlayerUnavailable, RuntimeFallbackLocator.ValidateLiveFrame(mem, moduleBase, offsets));

        // Negative OffPlayer yields InvalidLayout
        Assert.Equal(LiveValidationResult.InvalidLayout, RuntimeFallbackLocator.ValidateLiveFrame(mem, moduleBase, offsets with { OffPlayer = -4 }));

        // Broken neighbor back-pointer yields InvalidLayout
        BinaryPrimitives.WriteUInt64LittleEndian(dataBytes.AsSpan(0x100, 8), playerAddr);
        BinaryPrimitives.WriteUInt64LittleEndian(mobBytes.AsSpan(MemoryOffsets.SpawnPrev, 8), 0x20009999);
        Assert.Equal(LiveValidationResult.InvalidLayout, RuntimeFallbackLocator.ValidateLiveFrame(mem, moduleBase, offsets));

        // Solo player (prev=0, next=0) yields Valid
        BinaryPrimitives.WriteUInt64LittleEndian(playerBytes.AsSpan(MemoryOffsets.SpawnNext, 8), 0);
        Assert.Equal(LiveValidationResult.Valid, RuntimeFallbackLocator.ValidateLiveFrame(mem, moduleBase, offsets));
    }

    [Fact]
    public void TryFindPlayerRva_FallsBackPageByPage_WhenChunkContainsUnmappedTail()
    {
        const ulong moduleBase = 0x140000000;
        const int dataRva = 0xCF0000;
        const ulong playerAddr = 0x20000000;

        // Only first 0x1000 page mapped out of a 0x10000 chunk, so full-chunk read fails
        var firstPage = new byte[0x1000];
        BinaryPrimitives.WriteUInt64LittleEndian(firstPage.AsSpan(0x200, 8), playerAddr);

        var playerBytes = new byte[0x780];
        BinaryPrimitives.WriteSingleLittleEndian(playerBytes.AsSpan(MemoryOffsets.SpawnY, 4), 10f);
        Encoding.ASCII.GetBytes("Moriu\0", playerBytes.AsSpan(MemoryOffsets.SpawnInternal));
        playerBytes[MemoryOffsets.SpawnMarker] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(playerBytes.AsSpan(MemoryOffsets.SpawnId, 4), 101);

        var mem = new FakeMemorySource();
        mem.Map(moduleBase + (ulong)dataRva, firstPage);
        mem.Map(playerAddr, playerBytes);

        int? found = RuntimeFallbackLocator.TryFindPlayerRva(mem, moduleBase, dataRva, 0x10000);
        Assert.Equal(dataRva + 0x200, found);
    }
}
