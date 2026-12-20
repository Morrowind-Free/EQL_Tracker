using EQLTracker.Core.Memory;
using Xunit;

namespace EQLTracker.Tests;

public sealed class PeSignatureLocatorTests
{
    private const string LocalClientPath = @"E:\EverQuest Legends\eqgame.exe";

    [Fact]
    public void LocateAgainstRealClient_MatchesVerifiedOffsets()
    {
        if (!File.Exists(LocalClientPath))
            return; // Skip gracefully on CI runners without local game client

        var build = ClientBuildIdentity.FromFile(LocalClientPath);
        var pe = PeImage.LoadFromFile(LocalClientPath);
        var offsets = PeSignatureLocator.TryLocate(pe, build);

        Assert.NotNull(offsets);
        Assert.Equal("signature", offsets.Source);
        Assert.Empty(offsets.MissingOptionalFields);

        Assert.True(offsets.IsSane());
        Assert.True(pe.IsInDataSection(offsets.OffPlayer));
        Assert.True(offsets.OffZone is int z && pe.IsInDataSection(z));
        Assert.True(offsets.OffZoneFull is int zf && pe.IsInDataSection(zf));
        Assert.True(offsets.OffZoneFile is > 0);
        Assert.True(offsets.OffWorldData is int wd && pe.IsInDataSection(wd));
        Assert.True(offsets.OffZoneId is int zi && pe.IsInDataSection(zi));
        Assert.InRange(offsets.SpawnLevel ?? -1, 1, offsets.SpawnReadSize - 1);
        Assert.InRange(offsets.SpawnHp ?? -1, 1, offsets.SpawnReadSize - 1);
        Assert.InRange(offsets.SpawnHpMax ?? -1, 1, offsets.SpawnReadSize - 1);
        Assert.InRange(offsets.SpawnMana ?? -1, 1, offsets.SpawnReadSize - 1);
        Assert.InRange(offsets.SpawnManaMax ?? -1, 1, offsets.SpawnReadSize - 1);
        Assert.InRange(offsets.SpawnOwner ?? -1, 1, offsets.SpawnReadSize - 1);
        Assert.InRange(offsets.SpawnPet ?? -1, 1, offsets.SpawnReadSize - 1);
        Assert.InRange(offsets.SpawnInstance ?? -1, 1, offsets.SpawnReadSize - 1);
    }
}
