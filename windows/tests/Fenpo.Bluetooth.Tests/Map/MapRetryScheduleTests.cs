using Fenpo.Bluetooth.Map;

namespace Fenpo.Bluetooth.Tests.Map;

public sealed class MapRetryScheduleTests
{
    [Fact]
    public void QuickFirstThenGrowsToTheLongestWait()
    {
        var schedule = new MapRetrySchedule();
        var waits = Enumerable.Range(0, 100).Select(_ => schedule.Next().TotalSeconds).ToList();

        Assert.Equal([20, 20, 20, 20, 20, 20, 40, 80, 160, 320, 600, 600], waits.Take(12));
        Assert.All(waits.Skip(10), wait => Assert.Equal(600, wait));
    }

    [Fact]
    public void ResetIsQuickAgain()
    {
        var schedule = new MapRetrySchedule();

        for (var i = 0; i < 20; i++)
        {
            schedule.Next();
        }

        schedule.Reset();

        Assert.Equal(MapRetrySchedule.QuickDelay, schedule.Next());
    }
}
