using Fenpo.Core.Channel;

namespace Fenpo.Core.Tests.Channel;

public sealed class InOrderTests
{
    [Fact]
    public async Task WorkThatTakesLongerStillComesFirst()
    {
        var order = new InOrder();
        var done = new List<int>();
        var running = 0;

        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => order.Run(async () =>
        {
            Assert.Equal(1, Interlocked.Increment(ref running));
            await Task.Delay(i % 3 == 0 ? 5 : 0, TestContext.Current.CancellationToken);
            done.Add(i);
            Interlocked.Decrement(ref running);
        })));

        Assert.Equal(Enumerable.Range(0, 20), done);
    }

    [Fact]
    public async Task AFailureDoesNotStopWhatFollows()
    {
        var order = new InOrder();
        var failing = order.Run(() => throw new InvalidOperationException());
        var ran = false;

        await order.Run(() =>
        {
            ran = true;
            return Task.CompletedTask;
        });

        Assert.True(ran);
        await Assert.ThrowsAsync<InvalidOperationException>(() => failing);
    }
}
