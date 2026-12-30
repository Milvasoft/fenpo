using Fenpo.Bluetooth.AppChannel;
using Fenpo.Core.Devices;
using Fenpo.Transport.Tests;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fenpo.Bluetooth.Tests.AppChannel;

public sealed class ChannelSupervisorTests : IAsyncDisposable
{
    private readonly TestClock _clock = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _started = new(0);
    private readonly ChannelSupervisor _supervisor;
    private volatile BluetoothState _next = BluetoothState.Off;
    private volatile bool _throws;
    private int _starts;
    private int _services;
    private int _mostServices;
    private Task _run = Task.CompletedTask;

    public ChannelSupervisorTests()
    {
        _supervisor = new ChannelSupervisor(StartAsync, StopAsync, NullLogger.Instance, _clock);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _run;
        _stop.Dispose();
        _started.Dispose();
    }

    [Fact]
    public void WaitsGrowToAMinute()
    {
        var schedule = new ChannelRetrySchedule();

        Assert.Equal([5, 10, 20, 40, 60, 60, 60], Enumerable.Range(0, 7).Select(_ => schedule.Next().TotalSeconds));

        schedule.Reset();

        Assert.Equal(5, schedule.Next().TotalSeconds);
    }

    [Fact]
    public async Task TriesAgainOnScheduleUntilItRuns()
    {
        await RunAsync();

        foreach (var seconds in new[] { 5, 10, 20, 40, 60, 60 })
        {
            await WaitingAsync();
            _clock.Advance(TimeSpan.FromSeconds(seconds - 1));
            Assert.False(await _started.WaitAsync(20, TestContext.Current.CancellationToken));

            _clock.Advance(TimeSpan.FromSeconds(1));
            await StartedAsync();
        }

        Assert.Equal(BluetoothState.Off, _supervisor.State);
        Assert.Equal(7, _starts);
    }

    [Fact]
    public async Task StartsAtOnceWhenBluetoothComesOn()
    {
        await RunAsync();
        await WaitingAsync();
        _next = BluetoothState.Running;

        _supervisor.TryNow();
        await StartedAsync();
        await StateAsync(BluetoothState.Running);

        Assert.Equal(1, _services);
    }

    [Fact]
    public async Task AThrowingStartIsTriedAgain()
    {
        _throws = true;
        await RunAsync();
        await StateAsync(BluetoothState.Retrying);
        await WaitingAsync();
        _throws = false;
        _next = BluetoothState.Running;

        _clock.Advance(TimeSpan.FromSeconds(5));
        await StartedAsync();
        await StateAsync(BluetoothState.Running);
    }

    [Fact]
    public async Task OffAndOnLeavesOneService()
    {
        _next = BluetoothState.Running;
        await RunAsync();
        await StateAsync(BluetoothState.Running);

        _next = BluetoothState.Off;
        _supervisor.Rebuild();
        await StartedAsync();
        await StateAsync(BluetoothState.Off);
        Assert.Equal(0, _services);

        _next = BluetoothState.Running;
        _supervisor.TryNow();
        await StartedAsync();
        await StateAsync(BluetoothState.Running);

        Assert.Equal(1, _services);
        Assert.Equal(1, _mostServices);
    }

    [Fact]
    public async Task WakingRebuildsARunningChannel()
    {
        _next = BluetoothState.Running;
        await RunAsync();
        await StateAsync(BluetoothState.Running);

        _supervisor.Rebuild();
        await StartedAsync();
        await StateAsync(BluetoothState.Running);

        Assert.Equal(2, _starts);
        Assert.Equal(1, _services);
        Assert.Equal(1, _mostServices);
    }

    [Fact]
    public async Task ARunningChannelIsLeftAlone()
    {
        _next = BluetoothState.Running;
        await RunAsync();
        await StateAsync(BluetoothState.Running);

        _supervisor.TryNow();
        _clock.Advance(TimeSpan.FromHours(1));

        Assert.False(await _started.WaitAsync(50, TestContext.Current.CancellationToken));
        Assert.Equal(1, _starts);
    }

    private Task<BluetoothState> StartAsync()
    {
        _starts++;
        var state = _next;

        if (!_throws && state == BluetoothState.Running)
        {
            _services++;
            _mostServices = Math.Max(_mostServices, _services);
        }

        _started.Release();
        return _throws ? throw new InvalidOperationException("The adapter is gone") : Task.FromResult(state);
    }

    private Task StopAsync()
    {
        _services = 0;
        return Task.CompletedTask;
    }

    private async Task RunAsync()
    {
        _run = Task.Run(() => _supervisor.RunAsync(_stop.Token));
        await StartedAsync();
    }

    private async Task StartedAsync() => Assert.True(await _started.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

    private Task StateAsync(BluetoothState state) => UntilAsync(() => _supervisor.State == state);

    private Task WaitingAsync() => UntilAsync(() => _clock.Waiting > 0);

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 1000 && !condition(); i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.True(condition());
    }
}
