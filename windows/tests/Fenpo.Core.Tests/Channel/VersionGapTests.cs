using Fenpo.Core.Channel;
using Fenpo.Protocol.V1;

namespace Fenpo.Core.Tests.Channel;

public sealed class VersionGapTests
{
    [Fact]
    public void PhoneFromBeforeAlbumsIsOlder() => Assert.Equal(OlderSide.Phone, VersionGap.Of([Capability.Clipboard, Capability.Photos]));

    [Fact]
    public void UnknownCapabilityMeansThisPcIsOlder() => Assert.Equal(OlderSide.Pc, VersionGap.Of([Capability.Photos, Capability.PhotoAlbums, (Capability)900]));

    [Fact]
    public void AMissingPermissionIsNotAnOldVersion()
    {
        Assert.Equal(OlderSide.None, VersionGap.Of([Capability.Clipboard]));
        Assert.Equal(OlderSide.None, VersionGap.Of([Capability.Photos, Capability.PhotoAlbums]));
    }
}
