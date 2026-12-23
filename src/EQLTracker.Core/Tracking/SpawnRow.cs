using EQLTracker.Core.Memory;

namespace EQLTracker.Core.Tracking;

public sealed record SpawnRow(
    uint SpawnId,
    SpawnKind Kind,
    int Level,
    string DisplayName,
    string InternalName,
    float Y,
    float X,
    float Z,
    int? HpPercent,
    double Distance,
    RelativeDirection Direction)
{
    public string Label(string nameMode) =>
        NameMatcher.SelectLabel(DisplayName, InternalName, nameMode);

    public bool IsFollowed(TrackSet tracked) => tracked.Matches(DisplayName, InternalName);
}

public sealed record TrackedHit(
    uint SpawnId,
    SpawnKind Kind,
    int Level,
    string DisplayName,
    string InternalName,
    float Y,
    float X,
    float Z,
    double Distance,
    RelativeDirection Direction,
    string MatchedLabel,
    string MatchedEntryKey = "",
    TrackMatchMode MatchedMode = TrackMatchMode.Exact,
    IReadOnlyList<TrackAnnotation>? Annotations = null)
{
    public string Label(string nameMode) =>
        NameMatcher.SelectLabel(DisplayName, InternalName, nameMode);
}
