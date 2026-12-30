using System.Net;
using System.Security.Cryptography;
using Fenpo.Core.Media;
using Fenpo.Protocol.V1;
using Google.Protobuf;

namespace Fenpo.Transport.Media;

/// <summary>
/// Takes the pictures of another PC's screen as datagrams.
/// </summary>
public sealed class WatchedDatagrams : IDisposable
{
    private readonly DatagramSocket _socket;
    private readonly DatagramReceiver _receiver;
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(DatagramSeal.KeyLength);
    private IPEndPoint? _from;

    /// <summary>
    /// Initializes a new instance of the <see cref="WatchedDatagrams"/> class and starts to listen.
    /// </summary>
    /// <param name="show">Gets pictures in the form of the media connection, on a thread of its own.</param>
    /// <exception cref="System.Net.Sockets.SocketException">No port is free.</exception>
    public WatchedDatagrams(Action<StreamPacket> show)
    {
        _socket = new DatagramSocket(new IPEndPoint(IPAddress.Any, 0));
        _receiver = new DatagramReceiver(_key, show, Answer, TimeProvider.System);
        Offer = new MediaDatagrams { Port = (uint)_socket.Port, Key = ByteString.CopyFrom(_key) };
        _socket.Start(
            (datagram, from) =>
            {
                if (_receiver.Take(datagram))
                {
                    _from = new IPEndPoint(from.Address, from.Port);
                }
            },
            _receiver.Tick);
    }

    /// <summary>
    /// Gets what the first frame of the media connection says about it.
    /// </summary>
    public MediaDatagrams Offer { get; }

    /// <inheritdoc/>
    public void Dispose()
    {
        _socket.Dispose();
        _receiver.Dispose();
    }

    private void Answer(byte[] datagram)
    {
        if (_from is { } to)
        {
            _socket.Send(datagram, to);
        }
    }
}
