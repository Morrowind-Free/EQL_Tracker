namespace EQLTracker.Core.Tracking;

/// <summary>
/// Empty-to-present chime state machine. Loading/zoning frames (ObserveEntries(null, null))
/// keep previous per-entry state and never trigger a false chime.
/// </summary>
public sealed class PresenceChimeTracker
{
    private readonly Dictionary<string, bool> _entryPresence = new(StringComparer.Ordinal);

    public bool WasPresent { get; private set; }

    public bool ObserveEntries(IReadOnlyCollection<string>? activeKeys, IReadOnlySet<string>? presentKeys)
    {
        if (activeKeys is null || presentKeys is null)
            return false;

        if (activeKeys.Count == 0)
        {
            _entryPresence.Clear();
            WasPresent = false;
            return false;
        }

        var activeSet = activeKeys as IReadOnlySet<string> ?? new HashSet<string>(activeKeys, StringComparer.Ordinal);
        if (_entryPresence.Count > 0)
        {
            List<string>? toRemove = null;
            foreach (string existing in _entryPresence.Keys)
            {
                if (!activeSet.Contains(existing))
                {
                    toRemove ??= [];
                    toRemove.Add(existing);
                }
            }
            if (toRemove is not null)
            {
                foreach (string key in toRemove)
                    _entryPresence.Remove(key);
            }
        }

        bool shouldChime = false;
        bool anyPresent = false;
        foreach (string key in activeKeys)
        {
            bool isPresent = presentKeys.Contains(key);
            if (isPresent)
            {
                anyPresent = true;
                if (!(_entryPresence.TryGetValue(key, out bool wasPresent) && wasPresent))
                    shouldChime = true;
            }
            _entryPresence[key] = isPresent;
        }

        WasPresent = anyPresent;
        return shouldChime;
    }

    public void Reset()
    {
        WasPresent = false;
        _entryPresence.Clear();
    }
}
