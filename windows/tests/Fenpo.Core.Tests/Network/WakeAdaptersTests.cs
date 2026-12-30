using System.Net;
using System.Net.NetworkInformation;
using Fenpo.Core.Network;

namespace Fenpo.Core.Tests.Network;

public sealed class WakeAdaptersTests
{
    private const string _armed = "HID-compliant mouse\r\nRealtek PCIe 2.5GbE Family Controller\r\nHID Keyboard Device (006)\r\n\r\n";

    [Fact]
    public void OnlyAdaptersWindowsLetsWakeAreGiven()
    {
        var target = Assert.Single(WakeAdapters.Pick(
            [
                Adapter("Hyper-V Virtual Ethernet Adapter", "001122334455", "172.20.0.1", "255.255.240.0"),
                Adapter("Realtek PCIe 2.5GbE Family Controller", "AABBCCDDEEFF", "192.168.1.20", "255.255.255.0"),
            ],
            _armed));

        Assert.Equal([0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF], target.Mac.ToByteArray());
        Assert.Equal("192.168.1.20", target.Address);
        Assert.Equal("192.168.1.255", target.Broadcast);
    }

    [Theory]
    [InlineData("")]
    [InlineData("NONE\r\n")]
    public void NothingArmedGivesNothing(string armed) => Assert.Empty(WakeAdapters.Pick([Adapter("Realtek", "AABBCCDDEEFF", "192.168.1.20", "255.255.255.0")], armed));

    [Theory]
    [InlineData("192.168.1.20", "255.255.255.0", "192.168.1.255")]
    [InlineData("10.4.7.9", "255.255.252.0", "10.4.7.255")]
    [InlineData("172.16.5.4", "255.255.0.0", "172.16.255.255")]
    public void BroadcastFollowsTheMask(string address, string mask, string expected) => Assert.Equal(expected, WakeAdapters.Broadcast(IPAddress.Parse(address), IPAddress.Parse(mask)).ToString());

    private static WakeAdapter Adapter(string name, string mac, string address, string mask) => new(name, PhysicalAddress.Parse(mac), IPAddress.Parse(address), IPAddress.Parse(mask));
}
