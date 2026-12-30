using System.Globalization;
using System.Net;

namespace Fenpo.Core.Peers;

/// <summary>
/// Where a PC is, as a text: a name or an IPv4 address and a port.
/// </summary>
public static class PeerAddress
{
    /// <summary>
    /// Reads it.
    /// </summary>
    /// <param name="text">Like "192.168.1.14:53113".</param>
    /// <param name="host">The name or address.</param>
    /// <param name="port">The port.</param>
    /// <returns>False when it is not one.</returns>
    public static bool TryRead(string text, out string host, out int port)
    {
        var colon = text.LastIndexOf(':');
        host = colon > 0 ? text[..colon].Trim() : string.Empty;
        port = 0;
        return Uri.CheckHostName(host) is UriHostNameType.Dns or UriHostNameType.IPv4 && int.TryParse(text.AsSpan(colon + 1).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is > 0 and <= 65535;
    }

    /// <summary>
    /// Puts the addresses in a network of this PC first: a PC also tells those of its virtual adapters, which lead nowhere
    /// from outside.
    /// </summary>
    /// <param name="addresses">Addresses with ports.</param>
    /// <param name="mine">This PC's addresses.</param>
    /// <returns>The same addresses, otherwise in their order.</returns>
    public static IReadOnlyList<string> BestFirst(IEnumerable<string> addresses, IReadOnlyList<IPAddress> mine)
    {
        var near = mine.Select(a => NetworkOf(a.ToString())).ToHashSet();
        return [.. addresses.OrderByDescending(a => near.Contains(NetworkOf(a)))];
    }

    private static string NetworkOf(string address) => address[..Math.Max(0, address.LastIndexOf('.'))];
}
