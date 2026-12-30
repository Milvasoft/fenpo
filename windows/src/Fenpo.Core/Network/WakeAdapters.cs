using System.Net;
using System.Net.NetworkInformation;
using Fenpo.Protocol.V1;
using Google.Protobuf;

namespace Fenpo.Core.Network;

/// <summary>
/// A network adapter of the PC, as far as waking it matters.
/// </summary>
/// <param name="Description">Device name, the same Windows uses for its list of devices that may wake the PC.</param>
/// <param name="Mac">Hardware address.</param>
/// <param name="Address">IPv4 address.</param>
/// <param name="Mask">Subnet mask.</param>
public sealed record WakeAdapter(string Description, PhysicalAddress Mac, IPAddress Address, IPAddress Mask);

/// <summary>
/// The network adapters a phone can wake the PC through.
/// </summary>
public interface IWakeTargets
{
    /// <summary>
    /// Raised from any thread when <see cref="Current"/> changed.
    /// </summary>
    event EventHandler? Changed;

    /// <summary>
    /// Gets the adapters.
    /// </summary>
    IReadOnlyList<WakeTarget> Current { get; }
}

/// <summary>
/// Picks the adapters Windows lets wake the PC.
/// </summary>
public static class WakeAdapters
{
    // The status goes over Bluetooth too; nobody has more adapters that wake.
    private const int _most = 4;

    /// <summary>
    /// Picks the targets for the phone.
    /// </summary>
    /// <param name="adapters">Adapters with an address.</param>
    /// <param name="armed">Output of <c>powercfg -devicequery wake_armed</c>: one device name on each line.</param>
    /// <returns>Targets.</returns>
    public static IReadOnlyList<WakeTarget> Pick(IEnumerable<WakeAdapter> adapters, string armed)
    {
        var names = armed.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. adapters
            .Where(a => names.Contains(a.Description) && a.Mac.GetAddressBytes().Length == 6)
            .DistinctBy(a => a.Mac)
            .Take(_most)
            .Select(a => new WakeTarget { Mac = ByteString.CopyFrom(a.Mac.GetAddressBytes()), Address = a.Address.ToString(), Broadcast = Broadcast(a.Address, a.Mask).ToString() })];
    }

    /// <summary>
    /// Gets the broadcast address of a network.
    /// </summary>
    /// <param name="address">An address in it.</param>
    /// <param name="mask">Subnet mask.</param>
    /// <returns>For example 192.168.1.255.</returns>
    public static IPAddress Broadcast(IPAddress address, IPAddress mask) => new([.. address.GetAddressBytes().Zip(mask.GetAddressBytes(), (a, m) => (byte)(a | ~m))]);
}
