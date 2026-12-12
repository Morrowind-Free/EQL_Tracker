namespace EQLTracker.Core.Tracking;

public enum TrackerConnectionState
{
    WaitingForGame,
    AccessDenied,
    LocatingMemory,
    LocateFailed,
    WaitingForWorld,
    Connected,
}
