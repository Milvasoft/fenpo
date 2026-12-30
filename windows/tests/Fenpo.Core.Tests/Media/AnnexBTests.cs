using Fenpo.Core.Media;

namespace Fenpo.Core.Tests.Media;

public sealed class AnnexBTests
{
    [Fact]
    public void AKeyFrameGivesItsParameterSetsApart()
    {
        var picture = AnnexB.Read([0, 0, 0, 1, 0x09, 0x10, 0, 0, 0, 1, 0x67, 1, 2, 0, 0, 1, 0x68, 3, 0, 0, 1, 0x65, 9, 0, 7]);

        Assert.True(picture.KeyFrame);
        Assert.Equal([0, 0, 0, 1, 0x67, 1, 2, 0, 0, 1, 0x68, 3], picture.Config);
        Assert.Equal([0, 0, 1, 0x65, 9, 0, 7], picture.Picture);
    }

    [Fact]
    public void AnOrdinaryPictureHasNone()
    {
        var picture = AnnexB.Read([0, 0, 0, 1, 0x41, 5, 5]);

        Assert.False(picture.KeyFrame);
        Assert.Empty(picture.Config);
        Assert.Equal([0, 0, 0, 1, 0x41, 5, 5], picture.Picture);
        Assert.Empty(AnnexB.Read([1, 2, 3]).Picture);
    }
}
