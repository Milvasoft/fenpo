using System.Net;
using System.Net.NetworkInformation;
using Fenpo.Core.Network;

namespace Fenpo.Core.Tests.Network;

public sealed class NetworkAdaptersTests
{
    [Theory]
    [InlineData("Ethernet", "Realtek PCIe 2.5GbE Family Controller", NetworkInterfaceType.Ethernet, AdapterKind.Lan)]
    [InlineData("Wi-Fi", "Intel(R) Wi-Fi 6E AX211", NetworkInterfaceType.Wireless80211, AdapterKind.Lan)]
    [InlineData("Tailscale", "Tailscale Tunnel", (NetworkInterfaceType)53, AdapterKind.Vpn)]
    [InlineData("ev", "WireGuard Tunnel", (NetworkInterfaceType)53, AdapterKind.Vpn)]
    [InlineData("ZeroTier One [abc]", "ZeroTier Virtual Port", NetworkInterfaceType.Ethernet, AdapterKind.Vpn)]
    [InlineData("Ofis", "WAN Miniport (IKEv2)", NetworkInterfaceType.Ppp, AdapterKind.Vpn)]
    [InlineData("CloudflareWARP", "Cloudflare WARP Interface Tunnel", (NetworkInterfaceType)53, AdapterKind.Other)]
    [InlineData("NordLynx", "NordLynx Tunnel", (NetworkInterfaceType)53, AdapterKind.Other)]
    [InlineData("vEthernet (Default Switch)", "Hyper-V Virtual Ethernet Adapter", NetworkInterfaceType.Ethernet, AdapterKind.Other)]
    [InlineData("Teredo", "Teredo Tunneling Pseudo-Interface", NetworkInterfaceType.Tunnel, AdapterKind.Other)]
    [InlineData("Loopback", "Software Loopback Interface 1", NetworkInterfaceType.Loopback, AdapterKind.Other)]
    public void TellsAdaptersApart(string name, string description, NetworkInterfaceType type, AdapterKind kind) => Assert.Equal(kind, NetworkAdapters.KindOf(name, description, type));

    [Theory]
    [InlineData("100.101.102.103", 32, "100.64.0.0/10")]
    [InlineData("10.8.0.6", 24, "10.8.0.0/24")]
    [InlineData("10.8.77.6", 20, "10.8.64.0/20")]
    [InlineData("10.8.0.6", 32, null)]
    [InlineData("100.200.1.1", 32, null)]
    public void NamesTheNetworkOfAVpn(string address, int prefix, string? network) => Assert.Equal(network, NetworkAdapters.NetworkOf(IPAddress.Parse(address), prefix));
}
