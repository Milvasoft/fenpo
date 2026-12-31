using Fenpo.Core.Channel;

namespace Fenpo.Core.Tests.Channel;

/// <summary>
/// The name by which phones look for the PC over Bluetooth.
/// </summary>
public class PcIdentityTests
{
    [Theory]
    [InlineData("bugra-pc", "BUGRA-PC", "BUGRA-PC")]
    [InlineData("BUGRA-PC", "BUGRA-PC", "BUGRA-PC")]
    [InlineData("Desktop-Muhasebe-Ofis", "DESKTOP-MUHASEB", "Desktop-Muhasebe-Ofis")]
    public void TheNameIsWrittenAsBluetoothShowsIt(string fullName, string shortName, string expected)
    {
        Assert.Equal(expected, PcIdentity.NameLikeBluetooth(fullName, shortName));
    }
}
