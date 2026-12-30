using Fenpo.Core.Health;

namespace Fenpo.Core.Tests.Health;

public sealed class HangWatchTests
{
    [Fact]
    public void NotesOnceThenAsksToRestartUntilAnAnswer()
    {
        var watch = new HangWatch(2, 4);

        Assert.Equal([HangStep.None, HangStep.Noted, HangStep.None, HangStep.Restart, HangStep.Restart], Enumerable.Range(0, 5).Select(_ => watch.Look(false)));
        Assert.Equal(5, watch.Missed);
        Assert.Equal(HangStep.Recovered, watch.Look(true));
        Assert.Equal(HangStep.None, watch.Look(true));
    }

    [Fact]
    public void AShortWaitIsNothing()
    {
        var watch = new HangWatch(2, 4);

        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HangStep.None, watch.Look(false));
            Assert.Equal(HangStep.None, watch.Look(true));
        }
    }

    [Fact]
    public void RestartsAreAnHourApart()
    {
        var now = new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);

        Assert.True(HangWatch.MayRestart(null, now));
        Assert.False(HangWatch.MayRestart(now.AddMinutes(-59), now));
        Assert.True(HangWatch.MayRestart(now.AddMinutes(-60), now));
        Assert.True(HangWatch.MayRestart(now.AddDays(1), now));
    }
}
