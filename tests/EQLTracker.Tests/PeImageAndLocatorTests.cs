using System.Buffers.Binary;
using System.Text;
using EQLTracker.Core.Memory;
using Xunit;

namespace EQLTracker.Tests;

public sealed class PeImageAndLocatorTests
{
    private static byte[] BuildSyntheticPe(byte[] textBytes, byte[] rdataBytes, byte[] dataBytes)
    {
        const int headerSize = 0x200;
        int textOff = headerSize;
        int rdataOff = textOff + textBytes.Length;
        int dataOff = rdataOff + rdataBytes.Length;
        int totalSize = dataOff + dataBytes.Length;

        byte[] blob = new byte[totalSize];
        blob[0] = (byte)'M';
        blob[1] = (byte)'Z';
        const int eLfanew = 0x80;
        BinaryPrimitives.WriteInt32LittleEndian(blob.AsSpan(0x3C, 4), eLfanew);

        blob[eLfanew] = (byte)'P';
        blob[eLfanew + 1] = (byte)'E';
        BinaryPrimitives.WriteUInt16LittleEndian(blob.AsSpan(eLfanew + 6, 2), 3); // 3 sections
        BinaryPrimitives.WriteUInt16LittleEndian(blob.AsSpan(eLfanew + 20, 2), 0xF0); // OptionalHeader size
        BinaryPrimitives.WriteUInt16LittleEndian(blob.AsSpan(eLfanew + 24, 2), 0x20B); // PE32+
        BinaryPrimitives.WriteInt32LittleEndian(blob.AsSpan(eLfanew + 24 + 56, 4), 0x50000); // SizeOfImage

        int secOff = eLfanew + 24 + 0xF0;
        WriteSection(blob, secOff, ".text", 0x1000, textOff, textBytes.Length);
        WriteSection(blob, secOff + 40, ".rdata", 0x10000, rdataOff, rdataBytes.Length);
        WriteSection(blob, secOff + 80, ".data", 0x20000, dataOff, dataBytes.Length);

        textBytes.CopyTo(blob, textOff);
        rdataBytes.CopyTo(blob, rdataOff);
        dataBytes.CopyTo(blob, dataOff);
        return blob;
    }

    private static void WriteSection(byte[] blob, int off, string name, int va, int roff, int rsize)
    {
        Encoding.ASCII.GetBytes(name, blob.AsSpan(off, 8));
        BinaryPrimitives.WriteInt32LittleEndian(blob.AsSpan(off + 8, 4), Math.Max(0x1000, rsize));
        BinaryPrimitives.WriteInt32LittleEndian(blob.AsSpan(off + 12, 4), va);
        BinaryPrimitives.WriteInt32LittleEndian(blob.AsSpan(off + 16, 4), rsize);
        BinaryPrimitives.WriteInt32LittleEndian(blob.AsSpan(off + 20, 4), roff);
    }

    [Fact]
    public void Parse_RejectsMalformedPebytesWithInvalidDataException()
    {
        Assert.Throws<InvalidDataException>(() => PeImage.Parse(new byte[10]));

        byte[] badSig = BuildSyntheticPe(new byte[32], new byte[32], new byte[32]);
        badSig[0x80] = (byte)'X';
        Assert.Throws<InvalidDataException>(() => PeImage.Parse(badSig));

        // 32-bit PE magic 0x10B
        byte[] pe32 = BuildSyntheticPe(new byte[32], new byte[32], new byte[32]);
        BinaryPrimitives.WriteUInt16LittleEndian(pe32.AsSpan(0x80 + 24, 2), 0x10B);
        Assert.Throws<InvalidDataException>(() => PeImage.Parse(pe32));

        // Bad section raw offset
        byte[] badSec = BuildSyntheticPe(new byte[32], new byte[32], new byte[32]);
        int secOff = 0x80 + 24 + 0xF0;
        BinaryPrimitives.WriteInt32LittleEndian(badSec.AsSpan(secOff + 20, 4), 9999999);
        Assert.Throws<InvalidDataException>(() => PeImage.Parse(badSec));

        // Overflow eLfanew
        byte[] overflowLfanew = new byte[0x200];
        overflowLfanew[0] = (byte)'M';
        overflowLfanew[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(overflowLfanew.AsSpan(0x3C, 4), int.MaxValue - 10);
        Assert.Throws<InvalidDataException>(() => PeImage.Parse(overflowLfanew));

        // Negative section VirtualAddress
        byte[] negVa = BuildSyntheticPe(new byte[32], new byte[32], new byte[32]);
        BinaryPrimitives.WriteInt32LittleEndian(negVa.AsSpan(secOff + 12, 4), -1);
        Assert.Throws<InvalidDataException>(() => PeImage.Parse(negVa));
    }

    [Fact]
    public void MemoryOffsets_SpawnReadSize_IgnoresNegativeAndHugeOptionalOffsets()
    {
        var offsets = new MemoryOffsets
        {
            Build = new ClientBuildIdentity(100, 0, "abc"),
            OffPlayer = 0x100,
            SpawnHp = -10,
            SpawnHpMax = int.MaxValue,
            SpawnLevel = 0x5D4,
        };
        Assert.Equal(0x700, offsets.SpawnReadSize);
        Assert.False(offsets.IsSane());

        var saneOffsets = new MemoryOffsets
        {
            Build = new ClientBuildIdentity(100, 0, "abc"),
            OffPlayer = 0x100,
            OffZone = 0x200,
            OffZoneFull = 0x300,
            SpawnLevel = 0x5D4,
        };
        Assert.True(saneOffsets.IsSane());
        Assert.False((saneOffsets with { OffPlayer = 0 }).IsSane());
        Assert.False((saneOffsets with { OffZone = -1 }).IsSane());
        Assert.False((saneOffsets with { OffWorldData = 0 }).IsSane());
        Assert.False((saneOffsets with { OffZoneId = -1 }).IsSane());
        Assert.Equal(0x6C0, (saneOffsets with { SpawnInstance = 0x6C2 }).SpawnZoneId);
    }

    [Fact]
    public void TryLocate_FindsAllOffsetsInSyntheticPe()
    {
        byte[] text = new byte[0x400];
        byte[] rdata = new byte[0x200];
        byte[] data = new byte[0x2000];

        const int textVa = 0x1000;
        const int rdataVa = 0x10000;
        const int dataVa = 0x20000;

        // Strings in .rdata
        Encoding.ASCII.GetBytes("Current Instance: %s\0", rdata.AsSpan(0x20));
        Encoding.ASCII.GetBytes("PGW_ChooseBtn\0", rdata.AsSpan(0x60));
        Encoding.ASCII.GetBytes("World initialized: %s\0", rdata.AsSpan(0x90));

        // 1. Primary vitals + OffPlayer at text[0x20..0x70]
        // call0 at 0x30 (needs call0 >= 13)
        int call0 = 0x30;
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(call0 - 4, 4), 0x6C8); // SpawnHp
        text[call0] = 0xFF; text[call0 + 1] = 0x90; text[call0 + 2] = 0x40; text[call0 + 3] = 0x01;
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(call0 + 15, 4), 0x620); // SpawnHpMax
        text[call0 + 19] = 0xFF; text[call0 + 20] = 0x90; text[call0 + 21] = 0x48;
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(call0 + 34, 4), 0x380); // SpawnMana
        text[call0 + 38] = 0xFF; text[call0 + 39] = 0x90; text[call0 + 40] = 0x50;
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(call0 + 53, 4), 0x5F8); // SpawnManaMax
        text[call0 + 57] = 0xFF; text[call0 + 58] = 0x90; text[call0 + 59] = 0x58;

        int cmpOff = call0 + 65;
        text[cmpOff] = 0x48; text[cmpOff + 1] = 0x3B; text[cmpOff + 2] = 0x3D;
        int offPlayerRva = dataVa + 0x100;
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(cmpOff + 3, 4), offPlayerRva - (textVa + cmpOff + 7));

        // 2. SpawnLevel exact pattern at 0x100
        byte[] lvlPrefix = [0x48, 0x8B, 0x07, 0x48, 0x8B, 0xCF, 0x40, 0x88, 0xB7];
        lvlPrefix.CopyTo(text, 0x100);
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(0x109, 4), 0x5D4);
        byte[] lvlSuffix = [0xFF, 0x90, 0xB8, 0x01, 0x00, 0x00];
        lvlSuffix.CopyTo(text, 0x10D);

        // 3. SpawnOwner at 0x130
        byte[] ownSig = [0x89, 0xB1, 0x58, 0x01, 0x00, 0x00, 0x89, 0xB1];
        ownSig.CopyTo(text, 0x130);
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(0x138, 4), 0x38C);

        // 4. SpawnInstance at 0x150
        byte[] instSig = [0x40, 0x88, 0xB1, 0xB8, 0x00, 0x00, 0x00, 0x89, 0xB1];
        instSig.CopyTo(text, 0x150);
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(0x159, 4), 0x6C0); // +2 => 0x6C2
        byte[] instTail = [0x48, 0x89, 0x71, 0x74];
        instTail.CopyTo(text, 0x15D);

        // 5. SpawnPet at 0x180
        text[0x180] = 0x48; text[0x181] = 0x8B; text[0x182] = 0x05;
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(0x183, 4), offPlayerRva - (textVa + 0x180 + 7));
        text[0x187] = 0x83; text[0x188] = 0xB8;
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(0x189, 4), 0x604);
        text[0x18D] = 0xFF;

        // 6. ZoneFull before lea "Current Instance: %s" at 0x220
        int zoneFullRva = dataVa + 0x400;
        text[0x212] = 0x48; text[0x213] = 0x8D; text[0x214] = 0x0D;
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(0x215, 4), zoneFullRva - (textVa + 0x212 + 7));
        text[0x220] = 0x48; text[0x221] = 0x8D; text[0x222] = 0x0D;
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(0x223, 4), (rdataVa + 0x20) - (textVa + 0x220 + 7));

        // 7. ZoneShort after lea "PGW_ChooseBtn" at 0x260
        text[0x260] = 0x48; text[0x261] = 0x8D; text[0x262] = 0x0D;
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(0x263, 4), (rdataVa + 0x60) - (textVa + 0x260 + 7));
        int zOff = 0x270;
        text[zOff] = 0x41; text[zOff + 1] = 0x80; text[zOff + 2] = 0xBD;
        text[zOff + 7] = 0x00; text[zOff + 8] = 0x74;
        text[zOff + 10] = 0x48; text[zOff + 11] = 0x8D; text[zOff + 12] = 0x15;
        int zoneRva = dataVa + 0x500;
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(zOff + 13, 4), zoneRva - (textVa + zOff + 17));

        // 8. WorldData + ZoneId before lea "World initialized: %s" at 0x340
        int zoneIdRva = dataVa + 0x600;
        int worldDataRva = dataVa + 0x700;
        // 8B 05 [OffZoneId] at 0x2F0
        text[0x2F0] = 0x8B; text[0x2F1] = 0x05;
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(0x2F2, 4), zoneIdRva - (textVa + 0x2F0 + 6));
        // 48 8B 05 [OffWorldData] 4C 8B 44 C8 30 at 0x310
        text[0x310] = 0x48; text[0x311] = 0x8B; text[0x312] = 0x05;
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(0x313, 4), worldDataRva - (textVa + 0x310 + 7));
        text[0x317] = 0x4C; text[0x318] = 0x8B; text[0x319] = 0x44; text[0x31A] = 0xC8; text[0x31B] = 0x30;
        // 48 8D 0D [World initialized: %s] at 0x340
        text[0x340] = 0x48; text[0x341] = 0x8D; text[0x342] = 0x0D;
        BinaryPrimitives.WriteInt32LittleEndian(text.AsSpan(0x343, 4), (rdataVa + 0x90) - (textVa + 0x340 + 7));

        var pe = PeImage.Parse(BuildSyntheticPe(text, rdata, data));
        var build = new ClientBuildIdentity(1000, 0, "synth123456789");
        var offsets = PeSignatureLocator.TryLocate(pe, build);

        Assert.NotNull(offsets);
        Assert.Empty(offsets.MissingOptionalFields);
        Assert.Equal(offPlayerRva, offsets.OffPlayer);
        Assert.Equal(zoneRva, offsets.OffZone);
        Assert.Equal(zoneFullRva, offsets.OffZoneFull);
        Assert.Equal(worldDataRva, offsets.OffWorldData);
        Assert.Equal(zoneIdRva, offsets.OffZoneId);
        Assert.Equal(0x5D4, offsets.SpawnLevel);
        Assert.Equal(0x6C8, offsets.SpawnHp);
        Assert.Equal(0x620, offsets.SpawnHpMax);
        Assert.Equal(0x380, offsets.SpawnMana);
        Assert.Equal(0x5F8, offsets.SpawnManaMax);
        Assert.Equal(0x38C, offsets.SpawnOwner);
        Assert.Equal(0x604, offsets.SpawnPet);
        Assert.Equal(0x6C2, offsets.SpawnInstance);

        // Blank PE returns null
        var emptyPe = PeImage.Parse(BuildSyntheticPe(new byte[128], new byte[64], new byte[64]));
        Assert.Null(PeSignatureLocator.TryLocate(emptyPe, build));
    }
}