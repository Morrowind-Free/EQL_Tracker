namespace EQLTracker.Core.Memory;

/// <summary>
/// Read-only abstraction over a target process memory space or an in-memory test double.
/// </summary>
public interface IMemorySource
{
    bool TryRead(ulong address, Span<byte> buffer);
}
