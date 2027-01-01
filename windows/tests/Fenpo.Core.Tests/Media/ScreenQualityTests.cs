using Fenpo.Core.Media;
using Fenpo.Protocol.V1;

namespace Fenpo.Core.Tests.Media;

public class ScreenQualityTests
{
    [Fact]
    public void APhoneFromBeforeGetsWhatItAsksFor()
    {
        var format = ScreenQuality.Of(1920, 1080, new VideoFormat { Fps = 30, BitrateKbps = 8000 });

        Assert.Equal((30u, 8000u), (format.Fps, format.BitrateKbps));
    }

    [Theory]
    [InlineData(1920, 1080, 0, 30)]
    [InlineData(1920, 1080, 60, 60)]
    [InlineData(1920, 1080, 240, 120)]
    [InlineData(2560, 1440, 120, 120)]
    [InlineData(3840, 2160, 120, 60)]
    public void AsManyPicturesAsWantedAndAsTheSizeAllows(uint width, uint height, uint wanted, uint fps)
    {
        Assert.Equal(fps, ScreenQuality.Of(width, height, new VideoFormat { Fps = wanted }).Fps);
    }

    [Fact]
    public void MorePicturesTakeMoreBitsButNotTwiceAsMany()
    {
        var thirty = ScreenQuality.Of(1920, 1080, new VideoFormat { Fps = 30 }).BitrateKbps;
        var sixty = ScreenQuality.Of(1920, 1080, new VideoFormat { Fps = 60 }).BitrateKbps;

        Assert.InRange(thirty, 7500u, 8500u);
        Assert.InRange(sixty, (thirty * 14 / 10) + 1, thirty * 16 / 10);
    }

    [Fact]
    public void ALateLinkGetsFewerBitsAndMoreAgainOnceItIsCalm()
    {
        var control = new BitrateControl(10_000);
        var slow = TimeSpan.FromMilliseconds(200);
        var quick = TimeSpan.FromMilliseconds(3);

        Assert.True(control.Sent(slow, TimeSpan.FromSeconds(1)));
        Assert.Equal(7000u, control.Kbps);

        // The next one waited for the same pictures; it says nothing new.
        Assert.False(control.Sent(slow, TimeSpan.FromSeconds(1.1)));
        Assert.True(control.Sent(slow, TimeSpan.FromSeconds(1.6)));
        Assert.Equal(4900u, control.Kbps);

        Assert.False(control.Sent(quick, TimeSpan.FromSeconds(3)));
        Assert.True(control.Sent(quick, TimeSpan.FromSeconds(4.7)));
        Assert.InRange(control.Kbps, 6100u, 6200u);

        for (var second = 8; second < 40; second += 3)
        {
            control.Sent(quick, TimeSpan.FromSeconds(second));
        }

        Assert.Equal(10_000u, control.Kbps);
    }

    [Fact]
    public void AVeryLateLinkGetsHalfAndComesBackWithinSeconds()
    {
        var control = new BitrateControl(20_000);

        Assert.True(control.Sent(TimeSpan.FromMilliseconds(400), TimeSpan.FromSeconds(1)));
        Assert.Equal(10_000u, control.Kbps);

        for (var second = 2; second < 9; second++)
        {
            control.Sent(TimeSpan.FromMilliseconds(3), TimeSpan.FromSeconds(second));
        }

        Assert.Equal(20_000u, control.Kbps);
    }

    [Fact]
    public void AScreenAtRestGetsMoreBitsButNeverMoreThanAGoodLink()
    {
        var control = new BitrateControl(20_000);
        Assert.Equal(20_000u, control.KbpsAtRest);

        for (var second = 1; second < 4; second++)
        {
            control.Sent(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(second));
        }

        Assert.Equal((2500u, 10_000u), (control.Kbps, control.KbpsAtRest));
    }

    [Fact]
    public void ItNeverGoesToNothing()
    {
        var control = new BitrateControl(10_000);

        for (var second = 1; second < 60; second++)
        {
            control.Sent(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(second));
        }

        Assert.Equal(800u, control.Kbps);
    }
}
