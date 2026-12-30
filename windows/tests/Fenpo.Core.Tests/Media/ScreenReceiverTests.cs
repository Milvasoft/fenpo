using Fenpo.Core.Media;

namespace Fenpo.Core.Tests.Media;

public sealed class ScreenReceiverTests
{
    private const string _installed = @"C:\Program Files\uxplay-windows\uxplay-windows.exe";

    [Fact]
    public void TheInstalledOneIsFoundAndNamesItself()
    {
        var found = ScreenReceiver.Find(string.Empty, @"C:\Program Files", "MASA", p => p == _installed);

        Assert.Equal(_installed, found?.Path);
        Assert.Empty(found!.Arguments);
        Assert.Null(found.Name);
    }

    [Fact]
    public void TheUsersChoiceComesFirstAndTakesThePcsName()
    {
        var found = ScreenReceiver.Find(@"D:\Araçlar\uxplay.exe", @"C:\Program Files", "MASA", p => true);

        Assert.Equal(@"D:\Araçlar\uxplay.exe", found?.Path);
        Assert.Equal(["-n", "MASA", "-nh", "-nohold"], found!.Arguments);
        Assert.Equal("MASA", found.Name);
    }

    [Fact]
    public void AChoiceThatIsGoneFallsBack() => Assert.Equal(_installed, ScreenReceiver.Find(@"D:\uxplay.exe", @"C:\Program Files", "MASA", p => p == _installed)?.Path);

    [Theory]
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    [InlineData("uxplay.exe")]
    [InlineData("")]
    public void NothingElseIsRun(string path) => Assert.Null(ScreenReceiver.Find(path, @"C:\Program Files", "MASA", p => p == path));
}
