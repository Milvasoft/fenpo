using Fenpo.Core.Channel;

namespace Fenpo.Core.Tests.Channel;

public sealed class ConnectionSwitchTests
{
    [Fact]
    public void ItIsOnUntilTheUserTurnsItOffAndTellsEachChangeOnce()
    {
        var connection = new ConnectionSwitch();
        var changes = new List<bool>();
        connection.Changed += (_, _) => changes.Add(connection.IsOff);

        Assert.False(connection.IsOff);

        connection.Turn(on: true);
        connection.Turn(on: false);
        connection.Turn(on: false);
        connection.Turn(on: true);

        Assert.Equal([true, false], changes);
    }
}
