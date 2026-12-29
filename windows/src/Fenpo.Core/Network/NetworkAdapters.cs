using System.Net;
using System.Net.NetworkInformation;

namespace Fenpo.Core.Network;

/// <summary>
/// What a network adapter of the PC leads to.
/// </summary>
public enum AdapterKind
{
    /// <summary>The home or work network.</summary>
    Lan,

    /// <summary>The user's own VPN (Tailscale, WireGuard...), where the phone can be too.</summary>
    Vpn,

    /// <summary>Virtual machines, or a VPN that only leads to the internet: no phone is ever there.</summary>
    Other,
}

/// <summary>
/// Tells the PC's network adapters apart by what Windows says about them.
/// </summary>
public static class NetworkAdapters
{
    // Wintun and other adapters without hardware ("proprietary virtual"); .NET has no name for the number.
    private const NetworkInterfaceType _virtualType = (NetworkInterfaceType)53;

    private static readonly string[] _machines = ["Hyper-V", "vEthernet", "WSL", "VirtualBox", "VMware", "Virtual Adapter", "Wi-Fi Direct"];

    // Their addresses are for the way to the internet; two devices of one user do not see each other there.
    private static readonly string[] _internetOnly = ["Cloudflare WARP", "NordLynx", "NordVPN", "ProtonVPN", "Proton VPN", "Mullvad", "Surfshark", "ExpressVPN", "Windscribe"];

    private static readonly string[] _own = ["Tailscale", "WireGuard", "ZeroTier", "NetBird", "OpenVPN", "TAP-Windows", "Nebula", "Hamachi", "Radmin VPN", "SoftEther"];

    /// <summary>
    /// Gets what an adapter leads to.
    /// </summary>
    /// <param name="name">Its name in Windows, which its user can change.</param>
    /// <param name="description">Its driver's description.</param>
    /// <param name="type">Its type.</param>
    /// <returns>The kind.</returns>
    public static AdapterKind KindOf(string name, string description, NetworkInterfaceType type)
    {
        bool Says(string[] words) => words.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase) || description.Contains(w, StringComparison.OrdinalIgnoreCase));

        return type == NetworkInterfaceType.Loopback || Says(_internetOnly) ? AdapterKind.Other
            : Says(_own) ? AdapterKind.Vpn
            : type == NetworkInterfaceType.Tunnel || Says(_machines) ? AdapterKind.Other
            : type is NetworkInterfaceType.Ppp or _virtualType ? AdapterKind.Vpn
            : AdapterKind.Lan;
    }

    /// <summary>
    /// Gets the network behind a VPN address, for a firewall rule.
    /// </summary>
    /// <param name="address">The PC's IPv4 address in the VPN.</param>
    /// <param name="prefixLength">Length of its network's prefix.</param>
    /// <returns>For example "10.8.0.0/24"; null when the address does not say how large the network is.</returns>
    public static string? NetworkOf(IPAddress address, int prefixLength)
    {
        var bytes = address.GetAddressBytes();

        // Tailscale gives every device a single address out of this range.
        if (bytes is [100, >= 64 and < 128, _, _])
        {
            return "100.64.0.0/10";
        }

        if (bytes.Length != 4 || prefixLength is < 8 or > 30)
        {
            return null;
        }

        for (var bit = prefixLength; bit < 32; bit++)
        {
            bytes[bit / 8] &= (byte)~(0x80 >> (bit % 8));
        }

        return $"{new IPAddress(bytes)}/{prefixLength}";
    }
}
