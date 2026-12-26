using System.Text.Json.Serialization;

namespace EQLTracker.Core.Data;

public enum ExpansionEra
{
    Classic = 0,
    Kunark = 1,
}

public enum BisEraMode
{
    Kunark55 = 0,
    Classic50 = 1,
}

public enum CacheDataKind
{
    Epic = 0,
    Races = 1,
    ZoneIndex = 2,
    Bis = 3,
    Wiki = 4,
    Cleared = 5,
}

public sealed record CacheUpdateEvent(CacheDataKind Kind, string? ZoneKey = null);

public enum QuestTargetKind
{
    Kill = 0,
    Talk = 1,
    Placeholder = 2,
    ForageOrGround = 3,
    Combine = 4,
}

public enum BisCategory
{
    Weapon = 0,
    Gear = 1,
    Exaltation = 2,
}

public enum DropInstanceType
{
    Unknown = 0,
    Normal = 1,
    Raid = 2,
}

public enum WikiEntityKind
{
    Npc = 0,
    Item = 1,
}

public sealed record EpicStepTarget(
    string Id,
    string ClassCode,
    string ClassName,
    string ZoneName,
    string CanonicalZoneKey,
    bool IsRaid,
    int StepNumber,
    string TargetNpc,
    QuestTargetKind TargetKind,
    IReadOnlyList<string> Items,
    string Summary,
    string Note,
    string CoordsText,
    IReadOnlyList<string> SayPhrases,
    string? NpcWikiTitle,
    IReadOnlyList<string> ItemWikiTitles,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? AdditionalNpcs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? AdditionalNpcWikiTitles = null);

public sealed record RaceQuestTarget(
    string Id,
    string RaceSlug,
    string RaceName,
    string ZoneName,
    string CanonicalZoneKey,
    bool IsRaid,
    string TargetNpc,
    QuestTargetKind TargetKind,
    string Summary,
    string RouteNotes,
    string CoordsText,
    string? NpcWikiTitle,
    IReadOnlyList<string> ItemWikiTitles);

public sealed record BisItemInfo(
    string ItemName,
    string Slug,
    BisCategory Category,
    int Rank,
    string Slot,
    IReadOnlyList<string> Classes,
    string Flags,
    IReadOnlyList<string> StatLines,
    string EffectTag,
    string DropNpc,
    string ZoneName,
    string CanonicalZoneKey,
    DropInstanceType InstanceMode,
    string ItemWikiTitle,
    string? NpcWikiTitle,
    ExpansionEra Era = ExpansionEra.Classic,
    double PowerScore = 0,
    bool IsEndgameBiS = false,
    int GlobalSlotRank = 0,
    [property: JsonIgnore] IReadOnlyList<string>? BisClasses = null);

public sealed record WikiEntitySummary(
    string Title,
    WikiEntityKind Kind,
    IReadOnlyList<string> SummaryLines,
    string LevelText,
    string HpText,
    string ZoneText,
    string LocationText,
    string SpecialText,
    IReadOnlyList<string> NotableDrops,
    string WikiUrl,
    DateTimeOffset TouchedUtc,
    string RespawnText = "",
    IReadOnlyList<string>? PlaceholderNpcs = null,
    string PlaceholderNote = "",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Aliases = null);

public sealed record ZoneIndexEntry(
    string ZoneName,
    string Slug,
    string CanonicalZoneKey,
    bool HasRaidFlag,
    ExpansionEra Era = ExpansionEra.Classic,
    int LevelMax = 50);

public sealed record GameDataManifest
{
    public int SchemaVersion { get; init; } = 4;
    public DateTimeOffset? EpicUpdatedUtc { get; init; }
    public DateTimeOffset? RacesUpdatedUtc { get; init; }
    public DateTimeOffset? ZoneIndexUpdatedUtc { get; init; }
    public Dictionary<string, DateTimeOffset> CachedZoneBisUtc { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public int EpicCount { get; init; }
    public int RaceCount { get; init; }
    public int BisItemCount { get; init; }
    public int NpcSummaryCount { get; init; }
    public int ItemSummaryCount { get; init; }
}

public sealed record ZoneGuideAvailability(
    int EpicCount,
    int RaceCount,
    int BisCount,
    bool HasZoneBisCache);

public sealed record CacheStats(
    int EpicCount,
    int RaceCount,
    int CachedZoneCount,
    int TotalKnownZoneCount,
    int BisItemCount,
    int NpcSummaryCount,
    int ItemSummaryCount,
    long TotalBytes,
    DateTimeOffset? LastUpdatedUtc);

public enum CacheSyncScope
{
    All = 0,
    CurrentZone = 1,
    Epic = 2,
    Races = 3,
    Bis = 4,
    WikiEntities = 5,
}

public sealed record CacheSyncProgress(
    bool IsRunning,
    CacheSyncScope Scope,
    string StatusKey,
    string Detail,
    int Completed,
    int Total,
    string? LastError = null);
