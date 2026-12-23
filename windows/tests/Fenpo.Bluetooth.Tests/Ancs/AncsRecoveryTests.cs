using Fenpo.Bluetooth.Ancs;

namespace Fenpo.Bluetooth.Tests.Ancs;

public sealed class AncsRecoveryTests
{
    [Fact]
    public void RenewsTheServicesWithinTheFirstMinute()
    {
        var recovery = new AncsRecovery();
        var steps = Enumerable.Range(0, 4).Select(_ => recovery.Next()).ToList();

        Assert.Equal([AncsRecoveryStep.Retry, AncsRecoveryStep.Rediscover, AncsRecoveryStep.Reopen, AncsRecoveryStep.Retry], steps.Select(s => s.Step));
        Assert.True(steps.Sum(s => s.Delay.TotalSeconds) < 60);
    }

    [Fact]
    public void HeavierStepsAreRareWhileSharingStaysOff()
    {
        var recovery = new AncsRecovery();
        var steps = Enumerable.Range(0, 240).Select(_ => recovery.Next().Step).ToList().Skip(3).ToList();

        Assert.Equal(2, steps.Count(s => s == AncsRecoveryStep.Reopen));
        Assert.Equal(4, steps.Count(s => s == AncsRecoveryStep.Rediscover));
    }

    [Fact]
    public void StartsOverAfterASuccess()
    {
        var recovery = new AncsRecovery();

        for (var i = 0; i < 10; i++)
        {
            recovery.Next();
        }

        recovery.Reset();
        recovery.Next();

        Assert.Equal(AncsRecoveryStep.Rediscover, recovery.Next().Step);
    }
}
