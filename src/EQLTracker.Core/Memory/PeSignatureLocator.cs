using System.Buffers.Binary;

namespace EQLTracker.Core.Memory;

/// <summary>
/// Automatically locates global RVAs and dynamic Spawn struct offsets directly from eqgame.exe's
/// .text and .rdata sections using anchored x64 instruction signatures.
/// </summary>
public static class PeSignatureLocator
{
    private const int MinStructOffset = 0x180;
    private const int MaxStructOffset = 0x1400;

    public static MemoryOffsets? TryLocate(PeImage pe, ClientBuildIdentity build)
    {
        var text = pe.Text.Data;
        int textVa = pe.Text.VirtualAddress;

        if (!TryLocateVitalsAndPlayer(pe, text, textVa, out int offPlayer, out int? hp, out int? hpMax, out int? mana, out int? manaMax))
            return null;

        int? level = LocateSpawnLevel(text);
        int? owner = LocateSpawnOwner(text);
        int? instance = LocateSpawnInstance(text);
        int? pet = LocateSpawnPet(text, textVa, offPlayer);
        int? zoneFull = LocateZoneFull(pe, text, textVa);
        int? zone = LocateZoneShort(pe, text, textVa);
        LocateWorldDataAndZoneId(pe, text, textVa, out int? worldData, out int? zoneId);

        var missing = new List<string>();
        if (zone is null) missing.Add(nameof(MemoryOffsets.OffZone));
        if (zoneFull is null) missing.Add(nameof(MemoryOffsets.OffZoneFull));
        if (worldData is null) missing.Add(nameof(MemoryOffsets.OffWorldData));
        if (zoneId is null) missing.Add(nameof(MemoryOffsets.OffZoneId));
        if (level is null) missing.Add(nameof(MemoryOffsets.SpawnLevel));
        if (hp is null) missing.Add(nameof(MemoryOffsets.SpawnHp));
        if (hpMax is null) missing.Add(nameof(MemoryOffsets.SpawnHpMax));
        if (mana is null) missing.Add(nameof(MemoryOffsets.SpawnMana));
        if (manaMax is null) missing.Add(nameof(MemoryOffsets.SpawnManaMax));
        if (owner is null) missing.Add(nameof(MemoryOffsets.SpawnOwner));
        if (pet is null) missing.Add(nameof(MemoryOffsets.SpawnPet));
        if (instance is null) missing.Add(nameof(MemoryOffsets.SpawnInstance));

        return new MemoryOffsets
        {
            SchemaVersion = MemoryOffsets.CurrentSchemaVersion,
            Build = build,
            OffPlayer = offPlayer,
            OffZone = zone,
            OffZoneFull = zoneFull,
            OffWorldData = worldData,
            OffZoneId = zoneId,
            SpawnLevel = level,
            SpawnHp = hp,
            SpawnHpMax = hpMax,
            SpawnMana = mana,
            SpawnManaMax = manaMax,
            SpawnOwner = owner,
            SpawnPet = pet,
            SpawnInstance = instance,
            Source = "signature",
            MissingOptionalFields = missing,
        };
    }

    private static bool TryLocateVitalsAndPlayer(
        PeImage pe, byte[] text, int textVa,
        out int offPlayer, out int? hp, out int? hpMax, out int? mana, out int? manaMax)
    {
        offPlayer = 0;
        hp = hpMax = mana = manaMax = null;

        // Primary exact pattern: 4 consecutive 19-byte blocks calling vtable +0x140..+0x158, followed by 48 3B 3D [OffPlayer]
        ReadOnlySpan<byte> vtable0 = [0xFF, 0x90, 0x40, 0x01, 0x00, 0x00];
        for (int idx = 0; idx <= text.Length - 83; idx++)
        {
            int pos = text.AsSpan(idx).IndexOf(vtable0);
            if (pos < 0) break;
            int call0 = idx + pos;
            if (call0 < 13 || call0 + 70 >= text.Length)
            {
                idx = call0 + 1;
                continue;
            }

            // Check the next three vtable calls at +19, +38, +57
            if (text[call0 + 19] == 0xFF && text[call0 + 20] == 0x90 && text[call0 + 21] == 0x48 &&
                text[call0 + 38] == 0xFF && text[call0 + 39] == 0x90 && text[call0 + 40] == 0x50 &&
                text[call0 + 57] == 0xFF && text[call0 + 58] == 0x90 && text[call0 + 59] == 0x58)
            {
                int candHp = BinaryPrimitives.ReadInt32LittleEndian(text.AsSpan(call0 - 4, 4));
                int candHpMax = BinaryPrimitives.ReadInt32LittleEndian(text.AsSpan(call0 + 15, 4));
                int candMana = BinaryPrimitives.ReadInt32LittleEndian(text.AsSpan(call0 + 34, 4));
                int candManaMax = BinaryPrimitives.ReadInt32LittleEndian(text.AsSpan(call0 + 53, 4));

                // Tail: scan +6..+24 after call3 (call0 + 57) for cmp reg, [rip + disp32]
                int tailStart = call0 + 63;
                int tailEnd = Math.Min(text.Length - 7, tailStart + 18);
                for (int t = tailStart; t <= tailEnd; t++)
                {
                    if ((text[t] == 0x48 || text[t] == 0x4C) &&
                        (text[t + 1] == 0x3B || text[t + 1] == 0x39) &&
                        (text[t + 2] & 0xC7) == 0x05)
                    {
                        int disp = BinaryPrimitives.ReadInt32LittleEndian(text.AsSpan(t + 3, 4));
                        long rvaLong = (long)textVa + t + 7L + disp;
                        if (rvaLong >= 0 && rvaLong <= int.MaxValue && pe.IsInDataSection((int)rvaLong))
                        {
                            offPlayer = (int)rvaLong;
                            hp = ValidOffset(candHp);
                            hpMax = ValidOffset(candHpMax);
                            mana = ValidOffset(candMana);
                            manaMax = ValidOffset(candManaMax);
                            return true;
                        }
                    }
                }
            }

            idx = call0;
        }

        return false;
    }

    private static int? LocateSpawnLevel(byte[] text)
    {
        // Exact: 48 8B 07 48 8B CF 40 88 B7 [level:i32] FF 90 B8 01 00 00
        ReadOnlySpan<byte> prefix = [0x48, 0x8B, 0x07, 0x48, 0x8B, 0xCF, 0x40, 0x88, 0xB7];
        ReadOnlySpan<byte> suffix = [0xFF, 0x90, 0xB8, 0x01, 0x00, 0x00];

        int idx = 0;
        while (idx <= text.Length - 19)
        {
            int pos = text.AsSpan(idx).IndexOf(prefix);
            if (pos < 0) break;
            int at = idx + pos;
            if (at + 19 <= text.Length && text.AsSpan(at + 13, 6).SequenceEqual(suffix))
            {
                int val = BinaryPrimitives.ReadInt32LittleEndian(text.AsSpan(at + 9, 4));
                if (ValidOffset(val) is int ok) return ok;
            }
            idx = at + 1;
        }

        // Relaxed fallback: any 40 88 [modrm] [disp32] FF 90 B8 01 00 00
        idx = 0;
        while (idx <= text.Length - 13)
        {
            int pos = text.AsSpan(idx).IndexOf(suffix);
            if (pos < 0) break;
            int at = idx + pos;
            if (at >= 7 && text[at - 7] == 0x40 && text[at - 6] == 0x88 && (text[at - 5] & 0xC0) == 0x80)
            {
                int val = BinaryPrimitives.ReadInt32LittleEndian(text.AsSpan(at - 4, 4));
                if (ValidOffset(val) is int ok) return ok;
            }
            idx = at + 1;
        }

        return null;
    }

    private static int? LocateSpawnOwner(byte[] text)
    {
        // 89 B1 58 01 00 00 89 B1 [owner:i32]
        ReadOnlySpan<byte> sig = [0x89, 0xB1, 0x58, 0x01, 0x00, 0x00, 0x89, 0xB1];
        int idx = 0;
        while (idx <= text.Length - 12)
        {
            int pos = text.AsSpan(idx).IndexOf(sig);
            if (pos < 0) break;
            int at = idx + pos;
            if (at + 12 > text.Length) break;
            int val = BinaryPrimitives.ReadInt32LittleEndian(text.AsSpan(at + 8, 4));
            if (ValidOffset(val) is int ok) return ok;
            idx = at + 1;
        }
        return null;
    }

    private static int? LocateSpawnInstance(byte[] text)
    {
        // 40 88 B1 B8 00 00 00 89 B1 [zoneDword:i32] 48 89 71 74
        ReadOnlySpan<byte> sig = [0x40, 0x88, 0xB1, 0xB8, 0x00, 0x00, 0x00, 0x89, 0xB1];
        ReadOnlySpan<byte> tail = [0x48, 0x89, 0x71, 0x74];
        int idx = 0;
        while (idx <= text.Length - 17)
        {
            int pos = text.AsSpan(idx).IndexOf(sig);
            if (pos < 0) break;
            int at = idx + pos;
            if (at + 17 > text.Length) break;
            if (text.AsSpan(at + 13, 4).SequenceEqual(tail))
            {
                int zoneDword = BinaryPrimitives.ReadInt32LittleEndian(text.AsSpan(at + 9, 4));
                if (ValidOffset(zoneDword + 2) is int ok) return ok;
            }
            idx = at + 1;
        }
        return null;
    }

    private static int? LocateSpawnPet(byte[] text, int textVa, int offPlayer)
    {
        // mov rax, [OffPlayer] (48 8B 05 disp32) followed by cmp dword ptr [rax + petOff], -1 (83 B8 disp32 FF)
        ReadOnlySpan<byte> movRaxRip = [0x48, 0x8B, 0x05];
        var counts = new Dictionary<int, int>();
        int idx = 0;
        while (idx <= text.Length - 14)
        {
            int pos = text.AsSpan(idx, text.Length - idx - 11).IndexOf(movRaxRip);
            if (pos < 0) break;
            int i = idx + pos;
            int disp = BinaryPrimitives.ReadInt32LittleEndian(text.AsSpan(i + 3, 4));
            if ((long)textVa + i + 7L + disp == offPlayer &&
                text[i + 7] == 0x83 && text[i + 8] == 0xB8 && text[i + 13] == 0xFF)
            {
                int petOff = BinaryPrimitives.ReadInt32LittleEndian(text.AsSpan(i + 9, 4));
                if (ValidOffset(petOff) is int ok)
                    counts[ok] = counts.GetValueOrDefault(ok) + 1;
            }
            idx = i + 1;
        }

        if (counts.Count == 0) return null;

        int bestKey = 0;
        int bestCount = 0;
        foreach (var (key, count) in counts)
        {
            if (count > bestCount)
            {
                bestCount = count;
                bestKey = key;
            }
        }
        return bestKey;
    }

    private static int? LocateZoneFull(PeImage pe, byte[] text, int textVa)
    {
        int? strRva = pe.FindAsciiStringRva("Current Instance: %s");
        if (strRva is null) return null;

        foreach (int xref in pe.FindRipLeaXrefs(strRva.Value))
        {
            int lo = Math.Max(0, xref - 32);
            for (int i = xref - 7; i >= lo; i--)
            {
                if ((text[i] == 0x48 || text[i] == 0x4C) && text[i + 1] == 0x8D && (text[i + 2] & 0xC7) == 0x05)
                {
                    int disp = BinaryPrimitives.ReadInt32LittleEndian(text.AsSpan(i + 3, 4));
                    long rvaLong = (long)textVa + i + 7L + disp;
                    if (rvaLong >= 0 && rvaLong <= int.MaxValue && pe.IsInDataSection((int)rvaLong))
                        return (int)rvaLong;
                }
            }
        }

        return null;
    }

    private static int? LocateZoneShort(PeImage pe, byte[] text, int textVa)
    {
        int? strRva = pe.FindAsciiStringRva("PGW_ChooseBtn");
        if (strRva is null) return null;

        foreach (int xref in pe.FindRipLeaXrefs(strRva.Value))
        {
            int start = xref + 7;
            int end = Math.Min(text.Length - 17, xref + 0xE0);
            for (int i = start; i <= end; i++)
            {
                // 41 80 BD ?? ?? 00 00 00 74 ?? 48 8D 15 [OffZone]
                if (text[i] == 0x41 && text[i + 1] == 0x80 && text[i + 2] == 0xBD &&
                    text[i + 7] == 0x00 && text[i + 8] == 0x74 &&
                    (text[i + 10] == 0x48 || text[i + 10] == 0x4C) &&
                    text[i + 11] == 0x8D && (text[i + 12] & 0xC7) == 0x05)
                {
                    int disp = BinaryPrimitives.ReadInt32LittleEndian(text.AsSpan(i + 13, 4));
                    long rvaLong = (long)textVa + i + 17L + disp;
                    if (rvaLong >= 0 && rvaLong <= int.MaxValue && pe.IsInDataSection((int)rvaLong))
                        return (int)rvaLong;
                }
            }
        }

        return null;
    }

    private static void LocateWorldDataAndZoneId(
        PeImage pe, byte[] text, int textVa,
        out int? offWorldData, out int? offZoneId)
    {
        offWorldData = null;
        offZoneId = null;

        int? strRva = pe.FindAsciiStringRva("World initialized: %s");
        if (strRva is null) return;

        foreach (int xref in pe.FindRipLeaXrefs(strRva.Value))
        {
            int lo = Math.Max(0, xref - 0xB0);
            for (int j = xref - 12; j >= lo; j--)
            {
                if ((text[j] == 0x48 || text[j] == 0x4C) && text[j + 1] == 0x8B && (text[j + 2] & 0xC7) == 0x05 &&
                    (text[j + 7] == 0x48 || text[j + 7] == 0x4C) && text[j + 8] == 0x8B && text[j + 11] == 0x30)
                {
                    int disp = BinaryPrimitives.ReadInt32LittleEndian(text.AsSpan(j + 3, 4));
                    long rvaLong = (long)textVa + j + 7L + disp;
                    if (rvaLong < 0 || rvaLong > int.MaxValue || !pe.IsInDataSection((int)rvaLong))
                        continue;

                    offWorldData = (int)rvaLong;
                    int zLo = Math.Max(0, j - 0x38);
                    for (int k = j - 6; k >= zLo; k--)
                    {
                        if (text[k] == 0x8B && (text[k + 1] & 0xC7) == 0x05)
                        {
                            int zDisp = BinaryPrimitives.ReadInt32LittleEndian(text.AsSpan(k + 2, 4));
                            long zRvaLong = (long)textVa + k + 6L + zDisp;
                            if (zRvaLong >= 0 && zRvaLong <= int.MaxValue && pe.IsInDataSection((int)zRvaLong))
                            {
                                offZoneId = (int)zRvaLong;
                                break;
                            }
                        }
                    }
                    return;
                }
            }
        }
    }

    private static int? ValidOffset(int value) =>
        value >= MinStructOffset && value <= MaxStructOffset ? value : null;
}
