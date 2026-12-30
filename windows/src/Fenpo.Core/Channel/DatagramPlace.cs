using System.Net;
using Fenpo.Core.Media;
using Fenpo.Protocol.V1;

namespace Fenpo.Core.Channel;

/// <summary>
/// Where pictures may go as datagrams, as whoever opened a media connection offered it.
/// </summary>
/// <param name="Address">Address the connection comes from.</param>
/// <param name="Port">UDP port there.</param>
/// <param name="Key">Key for this connection.</param>
public sealed record DatagramPlace(IPAddress Address, int Port, byte[] Key)
{
    /// <summary>
    /// Reads an offer.
    /// </summary>
    /// <param name="address">Address the connection comes from, when known.</param>
    /// <param name="open">First frame of the connection.</param>
    /// <returns>The place, or null without a usable offer.</returns>
    public static DatagramPlace? Of(IPAddress? address, MediaStreamOpen open)
    {
        if (address is null || open.Kind != StreamKind.PcScreen || open.Datagrams is not { Port: > 1023 and <= ushort.MaxValue, Key.Length: DatagramSeal.KeyLength } offer)
        {
            return null;
        }

        return new DatagramPlace(address, (int)offer.Port, offer.Key.ToByteArray());
    }
}
