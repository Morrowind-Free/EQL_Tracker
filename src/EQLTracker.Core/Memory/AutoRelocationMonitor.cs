namespace EQLTracker.Core.Memory;

/// <summary>
/// Tracks consecutive corrupt or incomplete frames and enforces exponential cooldown backoff
/// before triggering automatic cache invalidation and memory relocation.
/// </summary>
public sealed class AutoRelocationMonitor
{
    public const int CorruptFrameThreshold = 3;
    public const int IncompleteFrameThreshold = 12;
    public const long BaseCooldownMs = 3_000;
    public const long MaxCooldownMs = 30_000;

    private int _consecutiveCorrupt;
    private int _consecutiveIncomplete;
    private int _consecutiveRelocations;
    private long _lastRelocationTickMs = long.MinValue;

    public int ConsecutiveCorrupt => _consecutiveCorrupt;
    public int ConsecutiveIncomplete => _consecutiveIncomplete;
    public int ConsecutiveRelocations => _consecutiveRelocations;

    public void RecordValidFrame()
    {
        _consecutiveCorrupt = 0;
        _consecutiveIncomplete = 0;
        _consecutiveRelocations = 0;
        _lastRelocationTickMs = long.MinValue;
    }

    public void RecordPlayerUnavailable()
    {
        _consecutiveCorrupt = 0;
        _consecutiveIncomplete = 0;
    }

    public bool RecordCorruptFrame(long nowMs, string source, out bool skipSignatureNext)
    {
        _consecutiveCorrupt++;
        _consecutiveIncomplete++;
        bool triggered = _consecutiveCorrupt >= CorruptFrameThreshold ||
                         _consecutiveIncomplete >= IncompleteFrameThreshold;
        return TryTriggerRelocation(nowMs, source, triggered, out skipSignatureNext);
    }

    public bool RecordIncompleteFrame(long nowMs, string source, out bool skipSignatureNext)
    {
        _consecutiveIncomplete++;
        return TryTriggerRelocation(nowMs, source, _consecutiveIncomplete >= IncompleteFrameThreshold, out skipSignatureNext);
    }

    public void Reset()
    {
        _consecutiveCorrupt = 0;
        _consecutiveIncomplete = 0;
        _consecutiveRelocations = 0;
        _lastRelocationTickMs = long.MinValue;
    }

    private bool TryTriggerRelocation(long nowMs, string source, bool thresholdReached, out bool skipSignatureNext)
    {
        skipSignatureNext = false;
        if (!thresholdReached)
            return false;

        long cooldown = GetCooldownMs();
        if (_lastRelocationTickMs != long.MinValue && nowMs - _lastRelocationTickMs < cooldown)
            return false;

        _consecutiveCorrupt = 0;
        _consecutiveIncomplete = 0;
        _consecutiveRelocations++;
        _lastRelocationTickMs = nowMs;
        skipSignatureNext = string.Equals(source, "signature", StringComparison.OrdinalIgnoreCase);
        return true;
    }

    private long GetCooldownMs()
    {
        if (_consecutiveRelocations <= 0)
            return 0;

        int shift = Math.Min(_consecutiveRelocations - 1, 4);
        return Math.Min(BaseCooldownMs << shift, MaxCooldownMs);
    }
}
