using EQLTracker.Core.Memory;

namespace EQLTracker.Tests;

internal sealed class FakeMemorySource : IMemorySource
{
    private readonly Dictionary<ulong, byte[]> _blocks = new();

    public void Map(ulong baseAddress, byte[] data) => _blocks[baseAddress] = data;

    public bool TryRead(ulong address, Span<byte> buffer)
    {
        foreach (var (baseAddress, data) in _blocks)
        {
            if (address >= baseAddress && address + (ulong)buffer.Length <= baseAddress + (ulong)data.Length)
            {
                data.AsSpan((int)(address - baseAddress), buffer.Length).CopyTo(buffer);
                return true;
            }
        }
        return false;
    }
}
