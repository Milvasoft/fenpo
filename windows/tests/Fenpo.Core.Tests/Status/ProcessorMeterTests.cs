using Fenpo.Core.Status;

namespace Fenpo.Core.Tests.Status;

public sealed class ProcessorMeterTests
{
    [Fact]
    public void ItMeasuresBetweenTwoReadings()
    {
        var meter = new ProcessorMeter();
        Assert.Equal(0u, meter.Read(1000, 1500, 500));
        Assert.Equal(25u, meter.Read(1750, 2300, 700));
        Assert.Equal(0u, meter.Read(1750, 2300, 700));
        Assert.Equal(100u, meter.Read(1750, 2400, 800));
        Assert.Equal(0u, meter.Read(0, 10, 10));
    }
}
