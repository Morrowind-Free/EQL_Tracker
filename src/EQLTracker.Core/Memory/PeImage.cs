using System.Buffers.Binary;
using System.Text;

namespace EQLTracker.Core.Memory;

/// <summary>
/// Minimal PE32+ (64-bit) parser for reading .text, .rdata, and .data sections from eqgame.exe.
/// </summary>
public sealed class PeImage
{
    public sealed record Section(string Name, int VirtualAddress, int VirtualSize, int RawOffset, int RawSize, byte[] Data);

    public IReadOnlyDictionary<string, Section> Sections { get; }
    public int SizeOfImage { get; }

    public Section Text => Sections[".text"];
    public Section RData => Sections[".rdata"];
    public Section Data => Sections[".data"];

    private PeImage(int sizeOfImage, Dictionary<string, Section> sections)
    {
        SizeOfImage = sizeOfImage;
        Sections = sections;
    }

    private const long MaxPeFileBytes = 256L * 1024 * 1024;

    public static PeImage LoadFromFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long length = stream.Length;
        if (length <= 0 || length > MaxPeFileBytes)
            throw new InvalidDataException($"PE file size out of range: {length} bytes.");

        byte[] blob = new byte[length];
        int total = 0;
        while (total < blob.Length)
        {
            int read = stream.Read(blob, total, blob.Length - total);
            if (read <= 0) break;
            total += read;
        }
        if (total < blob.Length)
            Array.Resize(ref blob, total);
        return Parse(blob);
    }

    public static PeImage Parse(byte[] blob)
    {
        if (blob.Length < 0x100 || blob[0] != (byte)'M' || blob[1] != (byte)'Z')
            throw new InvalidDataException("Not a valid MZ/PE file.");

        int eLfanew = BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(0x3C, 4));
        if (eLfanew < 0 || (long)eLfanew + 24L + 60L > blob.Length)
            throw new InvalidDataException("Invalid PE header offset.");

        if (blob[eLfanew] != (byte)'P' || blob[eLfanew + 1] != (byte)'E' ||
            blob[eLfanew + 2] != 0 || blob[eLfanew + 3] != 0)
            throw new InvalidDataException("Missing PE signature.");

        ushort magic = BinaryPrimitives.ReadUInt16LittleEndian(blob.AsSpan(eLfanew + 24, 2));
        if (magic != 0x20B)
            throw new InvalidDataException("Only 64-bit PE32+ executables are supported.");

        int nSections = BinaryPrimitives.ReadUInt16LittleEndian(blob.AsSpan(eLfanew + 6, 2));
        int optHeaderSize = BinaryPrimitives.ReadUInt16LittleEndian(blob.AsSpan(eLfanew + 20, 2));
        if (optHeaderSize < 60 || (long)eLfanew + 24L + optHeaderSize > blob.Length)
            throw new InvalidDataException("Invalid optional header size.");

        int sizeOfImage = BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(eLfanew + 24 + 56, 4));

        int off = eLfanew + 24 + optHeaderSize;
        var sections = new Dictionary<string, Section>(StringComparer.Ordinal);
        for (int i = 0; i < nSections && off + 40 <= blob.Length; i++, off += 40)
        {
            var nameSpan = blob.AsSpan(off, 8);
            int nul = nameSpan.IndexOf((byte)0);
            if (nul >= 0) nameSpan = nameSpan[..nul];
            string name = Encoding.ASCII.GetString(nameSpan);

            int vsize = BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(off + 8, 4));
            int va = BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(off + 12, 4));
            int rsize = BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(off + 16, 4));
            int roff = BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(off + 20, 4));

            if (va < 0 || vsize < 0 || roff < 0 || rsize < 0 || roff > blob.Length)
                throw new InvalidDataException($"Invalid section bounds for {name}.");

            bool keepData = string.Equals(name, ".text", StringComparison.Ordinal) ||
                            string.Equals(name, ".rdata", StringComparison.Ordinal);
            int copyLen = keepData ? Math.Min(rsize, blob.Length - roff) : 0;
            byte[] secBytes = copyLen > 0 ? blob.AsSpan(roff, copyLen).ToArray() : [];
            sections[name] = new Section(name, va, vsize, roff, rsize, secBytes);
        }

        if (!sections.ContainsKey(".text") || !sections.ContainsKey(".rdata") || !sections.ContainsKey(".data"))
            throw new InvalidDataException("PE image is missing required .text, .rdata, or .data section.");

        return new PeImage(sizeOfImage, sections);
    }

    public bool IsInDataSection(int rva)
    {
        var d = Data;
        return rva >= 0 &&
               (long)rva >= d.VirtualAddress &&
               (long)rva < (long)d.VirtualAddress + Math.Max((long)d.VirtualSize, d.RawSize);
    }

    public int? FindAsciiStringRva(string exactText)
    {
        var r = RData;
        byte[] needle = new byte[exactText.Length + 1];
        Encoding.ASCII.GetBytes(exactText, needle);
        needle[^1] = 0;

        var span = r.Data.AsSpan();
        int firstNonExact = -1;
        int offset = 0;
        while (offset <= span.Length - needle.Length)
        {
            int pos = span[offset..].IndexOf(needle);
            if (pos < 0) break;
            int idx = offset + pos;
            if (idx == 0 || span[idx - 1] == 0)
                return r.VirtualAddress + idx;
            if (firstNonExact < 0)
                firstNonExact = idx;
            offset = idx + 1;
        }
        return firstNonExact >= 0 ? r.VirtualAddress + firstNonExact : null;
    }

    public List<int> FindRipLeaXrefs(int targetRva)
    {
        var t = Text;
        var bytes = t.Data;
        var hits = new List<int>();
        if (bytes.Length < 7)
            return hits;

        ReadOnlySpan<byte> span = bytes;
        int searchLimit = bytes.Length - 5;
        int pos = 1;
        while (pos < searchLimit)
        {
            int rel = span[pos..searchLimit].IndexOf((byte)0x8D);
            if (rel < 0) break;
            int m = pos + rel;
            int i = m - 1;
            byte b0 = bytes[i];
            if ((b0 == 0x48 || b0 == 0x4C) && (bytes[i + 2] & 0xC7) == 0x05)
            {
                int disp = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(i + 3, 4));
                long rva = (long)t.VirtualAddress + i + 7L + disp;
                if (rva == targetRva)
                    hits.Add(i);
            }
            pos = m + 1;
        }
        return hits;
    }
}
