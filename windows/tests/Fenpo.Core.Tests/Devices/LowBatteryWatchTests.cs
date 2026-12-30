using Fenpo.Core.Devices;

namespace Fenpo.Core.Tests.Devices;

public sealed class LowBatteryWatchTests
{
    [Fact]
    public void TellsOnceAtEachLevel()
    {
        var watch = new LowBatteryWatch();

        Assert.False(watch.Read(null, null));
        Assert.False(watch.Read(21, false));
        Assert.True(watch.Read(20, false));
        Assert.False(watch.Read(15, false));
        Assert.False(watch.Read(20, null));
        Assert.True(watch.Read(10, false));
        Assert.False(watch.Read(3, false));
    }

    [Fact]
    public void ASmallRiseDoesNotStartOver()
    {
        var watch = new LowBatteryWatch();
        watch.Read(20, false);

        Assert.False(watch.Read(22, false));
        Assert.False(watch.Read(19, false));
    }

    [Fact]
    public void ChargingStartsOver()
    {
        var watch = new LowBatteryWatch();
        watch.Read(9, false);

        Assert.False(watch.Read(9, true));
        Assert.True(watch.Read(9, false));
    }

    [Fact]
    public void FirstReadingBelowTenTellsOnce()
    {
        var watch = new LowBatteryWatch();

        Assert.True(watch.Read(6, false));
        Assert.False(watch.Read(6, false));
    }
}
