using System.Net;
using System.Net.Sockets;
using Fenpo.Core.Channel;
using Fenpo.Core.Media;
using Microsoft.Extensions.Logging;

namespace Fenpo.Transport.Media;

/// <summary>
/// The way of a screen's pictures as datagrams beside its media connection (protocol/README.md, "Pictures as datagrams").
/// Each connection that takes the place of the one before brings a new way.
/// </summary>
/// <param name="connection">The media connection.</param>
/// <param name="logger">Logger.</param>
public sealed class ScreenDatagrams(MediaConnection connection, ILogger logger) : IDisposable
{
    private readonly MediaConnection _connection = connection;
    private readonly ILogger _logger = logger;
    private readonly HashSet<string> _used = [];
    private Way? _way;
    private int _renewals = -1;
    private bool _open;

    /// <summary>
    /// Looks after the way. Called before every picture.
    /// </summary>
    /// <returns>The sender when pictures go this way now; null when they go on the connection.</returns>
    public DatagramSender? Current()
    {
        if (_connection.Renewals != _renewals)
        {
            _renewals = _connection.Renewals;
            _way?.Dispose();

            // A key that is used twice would seal two datagrams under the same number.
            _way = _connection.Datagrams is { } place && _used.Add(Convert.ToHexString(place.Key)) ? Open(place) : null;
        }

        var open = _way?.Sender.IsOpen == true;

        if (open != _open)
        {
            _open = open;
            _logger.LogInformation("The screen's pictures go {Way}", open ? "as datagrams" : "on the connection");
        }

        return open ? _way!.Sender : null;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _way?.Dispose();
        _way = null;
    }

    private Way? Open(DatagramPlace place)
    {
        try
        {
            return new Way(place);
        }
        catch (SocketException exception)
        {
            _logger.LogInformation("No datagrams to this device: {Reason}", exception.Message);
            return null;
        }
    }

    private sealed class Way : IDisposable
    {
        private readonly DatagramSocket _socket;

        public Way(DatagramPlace place)
        {
            // A connection to a socket for both kinds shows an IPv4 address in IPv6 form.
            var address = place.Address.IsIPv4MappedToIPv6 ? place.Address.MapToIPv4() : place.Address;
            _socket = new DatagramSocket(new IPEndPoint(address.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0));
            var to = new IPEndPoint(address, place.Port);
            Sender = new DatagramSender(place.Key, datagram => _socket.Send(datagram, to), TimeProvider.System);
            _socket.Start((datagram, _) => Sender.Take(datagram), Sender.Tick);
        }

        public DatagramSender Sender { get; }

        public void Dispose()
        {
            _socket.Dispose();
            Sender.Dispose();
        }
    }
}
