namespace EQLTracker.Core.Memory;

public enum FrameIntegrityKind
{
    Valid,
    TransientIncomplete,
    Corrupt,
}

public readonly record struct FrameIntegrityReport(FrameIntegrityKind Kind, string Reason);

/// <summary>
/// Validates live WorldFrame telemetry against structural and domain invariants
/// to distinguish transient zoning states from definitive memory layout corruption.
/// </summary>
public static class WorldFrameValidator
{
    private const float MaxWorldCoord = 100_000f;
    private const int MaxReasonableHpMana = 50_000_000;
    private const int MaxReasonableLevel = 150;

    public static FrameIntegrityReport Evaluate(WorldFrame world, MemoryOffsets offsets)
    {
        var self = world.Self;

        // 1. Self header, coordinates, names, and neighbor link
        if (!float.IsFinite(self.Y) || !float.IsFinite(self.X) || !float.IsFinite(self.Z) || !float.IsFinite(self.Heading))
            return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Non-finite player coordinates or heading");

        if (MathF.Abs(self.Y) > MaxWorldCoord || MathF.Abs(self.X) > MaxWorldCoord || MathF.Abs(self.Z) > MaxWorldCoord)
            return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Player coordinates out of world bounds");

        if (self.Heading < -1f || self.Heading > 513f)
            return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Player heading out of range");

        if (self.SpawnId == 0)
            return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Player SpawnId is zero");

        if (self.InternalName.Length < 2 || !IsPrintableAscii(self.InternalName))
            return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Invalid player internal name");

        if (!string.IsNullOrEmpty(self.DisplayName) && !IsPrintableAscii(self.DisplayName))
            return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Invalid player display name");

        var walk = world.WalkStats;
        if (walk.TotalVisited > 0 && !walk.HasValidPlayerLink)
            return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Broken player doubly-linked list neighbor");

        // 2. Spawn walk health
        if (walk.InvalidPointerLinks >= 5)
            return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Excessive invalid spawn pointer links");

        if (walk.TotalVisited >= 10 && walk.CorruptActorNodes * 2 >= walk.TotalVisited)
            return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Majority of spawn nodes are corrupt");

        if (walk.TotalVisited >= 10 && walk.UnreadableNodes * 2 >= walk.TotalVisited)
            return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Majority of spawn nodes are unreadable");

        // 3. Vitals (checked only when respective offsets were located)
        bool hasHpMax = offsets.SpawnHpMax is int hmOff && hmOff >= 0;
        bool hasHp = offsets.SpawnHp is int hOff && hOff >= 0;
        bool hasManaMax = offsets.SpawnManaMax is int mmOff && mmOff >= 0;
        bool hasMana = offsets.SpawnMana is int mOff && mOff >= 0;

        if (hasHpMax && (self.HpMax < 0 || self.HpMax > MaxReasonableHpMana))
            return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Player HpMax out of reasonable range");

        if (hasHp && (self.Hp < -100_000 || self.Hp > MaxReasonableHpMana))
            return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Player Hp out of reasonable range");

        if (hasHp && hasHpMax && self.HpMax > 0 && self.Hp > (long)self.HpMax * 2 + 1000)
            return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Player Hp exceeds 2x HpMax");

        if (hasManaMax && (self.ManaMax < 0 || self.ManaMax > MaxReasonableHpMana))
            return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Player ManaMax out of reasonable range");

        if (hasMana && (self.Mana < -1000 || self.Mana > MaxReasonableHpMana))
            return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Player Mana out of reasonable range");

        if (hasMana && hasManaMax && self.ManaMax > 0 && self.Mana > (long)self.ManaMax * 2 + 1000)
            return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Player Mana exceeds 2x ManaMax");

        if (hasMana && hasManaMax && self.ManaMax == 0 && self.Mana > 100_000)
            return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Player Mana unreasonable when ManaMax is 0");

        // 4. Level checks (when SpawnLevel was located)
        bool hasLevel = offsets.SpawnLevel is int lvlOff && lvlOff >= 0;
        if (hasLevel)
        {
            if (self.Level < 0 || self.Level > MaxReasonableLevel)
                return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Player level out of range");

            if (self.Level == 0 &&
                (!world.HasHpMaxOffset || self.HpMax > 0) &&
                (!world.HasZoneOffset || !string.IsNullOrWhiteSpace(world.ZoneName)))
            {
                return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Player level is zero while in world");
            }

            if (world.Actors.Count >= 10)
            {
                int invalidActors = 0;
                foreach (var actor in world.Actors)
                {
                    if (actor.Level <= 0 || actor.Level > MaxReasonableLevel)
                        invalidActors++;
                }
                if (invalidActors * 10 >= world.Actors.Count * 8)
                    return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "Majority of actor levels are invalid");
            }
        }

        // 5. Zone strings
        if (offsets.OffZone is int zOff && zOff > 0)
        {
            if (!string.IsNullOrWhiteSpace(world.ZoneName) && !IsValidZoneDisplayName(world.ZoneName))
                return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "ZoneName contains non-printable or invalid text");

            if (!string.IsNullOrWhiteSpace(world.ZoneFile) && !IsValidZoneFileToken(world.ZoneFile))
                return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "ZoneFile contains invalid characters");
        }

        if (offsets.OffZoneFull is int zfOff && zfOff > 0 &&
            !string.IsNullOrWhiteSpace(world.HeldName) && !IsValidZoneDisplayName(world.HeldName))
        {
            return new FrameIntegrityReport(FrameIntegrityKind.Corrupt, "HeldName contains non-printable or invalid text");
        }

        // 6. Transient incomplete states (e.g. mid-zoning)
        if (world.HasZoneOffset && string.IsNullOrWhiteSpace(world.ZoneName))
            return new FrameIntegrityReport(FrameIntegrityKind.TransientIncomplete, "ZoneName is empty");

        if (world.HasHpMaxOffset && self.HpMax == 0)
            return new FrameIntegrityReport(FrameIntegrityKind.TransientIncomplete, "Player HpMax is zero");

        if (hasLevel && self.Level == 0)
            return new FrameIntegrityReport(FrameIntegrityKind.TransientIncomplete, "Player level is zero");

        return new FrameIntegrityReport(FrameIntegrityKind.Valid, string.Empty);
    }

    private static bool IsPrintableAscii(string text)
    {
        foreach (char c in text)
        {
            if (c < 0x20 || c > 0x7E)
                return false;
        }
        return true;
    }

    private static bool IsValidZoneDisplayName(string text)
    {
        bool hasLetter = false;
        foreach (char c in text)
        {
            if (c < 0x20 || c > 0x7E)
                return false;
            if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'))
                hasLetter = true;
        }
        return hasLetter;
    }

    private static bool IsValidZoneFileToken(string text)
    {
        if (text.Length < 2)
            return false;
        foreach (char c in text)
        {
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-'))
                return false;
        }
        return true;
    }
}
