using Fenpo.Core.Channel;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;

namespace Fenpo.Core.Tests.Channel;

public sealed class PcStatusMessageTests
{
    [Fact]
    public void HelloAnnouncesWhatThePhonesWaitFor()
    {
        var hello = PcHello.Create(new PcIdentity("pc", "PC", "1.0", "Windows", ""));

        Assert.Contains(Capability.PhotoBackup, hello.Capabilities);
        Assert.Contains(Capability.PcCommands, hello.Capabilities);
        Assert.Contains(Capability.PhotoAlbums, hello.Capabilities);
        Assert.Contains(Capability.TransferPause, hello.Capabilities);
        Assert.Contains(Capability.Throw, hello.Capabilities);
    }

    [Fact]
    public void ThePcsScreenIsOfferedOnlyWhileTheUserAllowsIt()
    {
        var pc = new PcIdentity("pc", "PC", "1.0", "Windows", "");
        Assert.DoesNotContain(Capability.PcScreen, PcHello.Create(pc).Capabilities);

        pc.ScreenAllowed = true;
        Assert.Contains(Capability.PcScreen, PcHello.Create(pc).Capabilities);
    }

    [Fact]
    public void AskingForTheScreenIsOfferedApartFromTheScreen()
    {
        var pc = new PcIdentity("pc", "PC", "1.0", "Windows", "") { ScreenAskable = true };

        Assert.Contains(Capability.PcScreenAsk, PcHello.Create(pc).Capabilities);
        Assert.DoesNotContain(Capability.PcScreen, PcHello.Create(pc).Capabilities);
    }

    [Fact]
    public void NothingIsAllowedBeforeTheUserAddsIt() => Assert.Empty(new AppSettings().PcCommands);
}
