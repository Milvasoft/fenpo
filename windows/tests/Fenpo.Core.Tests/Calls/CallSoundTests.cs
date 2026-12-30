using Fenpo.Core.Calls;

namespace Fenpo.Core.Tests.Calls;

public sealed class CallSoundTests
{
    [Fact]
    public void ThePhoneInUseIsPickedByItsName()
    {
        Assert.Equal(1, CallSound.Choose(["Galaxy S10+", "iPhone"], "iphone "));
    }

    [Fact]
    public void ASinglePhoneIsPickedWhateverItsName()
    {
        Assert.Equal(0, CallSound.Choose(["iPhone"], "Sena'nın telefonu"));
        Assert.Equal(0, CallSound.Choose(["iPhone"], null));
    }

    [Fact]
    public void AmongSeveralUnknownOnesNoneIsPicked()
    {
        Assert.Equal(-1, CallSound.Choose(["Galaxy", "Pixel"], "iPhone"));
        Assert.Equal(-1, CallSound.Choose([], "iPhone"));
    }

    [Fact]
    public void ThePhonesOwnLineIsNoMicrophone()
    {
        Assert.False(CallSound.CanTalk([]));
        Assert.False(CallSound.CanTalk([new("phone", Bluetooth: true)]));
        Assert.True(CallSound.CanTalk([new("phone", Bluetooth: true), new("desk", Bluetooth: false)]));
    }

    [Fact]
    public void ThePauseGrowsToAMinute()
    {
        Assert.Equal(5, CallSound.Pause(0).TotalSeconds);
        Assert.Equal(10, CallSound.Pause(1).TotalSeconds);
        Assert.Equal(60, CallSound.Pause(4).TotalSeconds);
        Assert.Equal(60, CallSound.Pause(5000).TotalSeconds);
    }

    [Theory]
    [InlineData(-4, "0:00")]
    [InlineData(187, "3:07")]
    [InlineData(3729, "1:02:09")]
    public void TheLengthReads(int seconds, string text) => Assert.Equal(text, CallSound.Length(TimeSpan.FromSeconds(seconds)));
}
