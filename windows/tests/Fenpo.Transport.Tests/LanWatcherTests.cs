using System.Net;
using Fenpo.Core.Network;

namespace Fenpo.Transport.Tests;

public sealed class LanWatcherTests
{
    private readonly TestClock _clock = new();
    private readonly List<string> _seen = [];
    private IPAddress[] _addresses = [IPAddress.Parse("192.168.1.5")];

    [Fact]
    public void SeveralChangesInARowAreReportedOnceWithTheLastAddress()
    {
        using var watcher = Watch();

        _addresses = [];
        watcher.Touch();
        _clock.Advance(TimeSpan.FromSeconds(1));
        _addresses = [IPAddress.Parse("10.0.0.8")];
        watcher.Touch();
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Empty(_seen);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(["10.0.0.8"], _seen);
        Assert.Equal(_addresses, watcher.Addresses);
    }

    [Fact]
    public void SameAddressIsReportedOnlyWhenAskedToRenew()
    {
        using var watcher = Watch();

        watcher.Touch();
        _clock.Advance(LanWatcher.Settle);
        Assert.Empty(_seen);

        watcher.Renew();
        _clock.Advance(LanWatcher.Settle);
        watcher.Touch();
        _clock.Advance(LanWatcher.Settle);
        Assert.Equal(["192.168.1.5"], _seen);
    }

    // The real firewall of the PC the tests run on: whatever it says, reading it must work without rights.
    [Fact]
    public void FirewallOfThisPcCanBeRead()
    {
        var (access, networks) = FirewallReader.Read(Environment.ProcessPath!, 50000);

        Assert.True(Enum.IsDefined(access));
        Assert.True(networks == NetworkKinds.None || access != FirewallAccess.Unknown, $"{access} on {networks}");
    }

    private LanWatcher Watch()
    {
        var watcher = new LanWatcher(() => _addresses, _clock);
        watcher.Changed += (_, addresses) => _seen.Add(string.Join(",", addresses));
        return watcher;
    }
}
