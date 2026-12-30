using System.Net;
using System.Net.Sockets;

namespace Fenpo.Transport.Media;

/// <summary>
/// A UDP socket with a thread of its own that receives and keeps time.
/// </summary>
internal sealed class DatagramSocket : IDisposable
{
    /// <summary>
    /// Gets what is received.
    /// </summary>
    /// <param name="datagram">The datagram.</param>
    /// <param name="from">Where it came from.</param>
    public delegate void Received(ReadOnlySpan<byte> datagram, IPEndPoint from);

    // The way a Windows socket stays usable after a datagram nobody took: SIO_UDP_CONNRESET off.
    private const int _reportsUnreachable = unchecked((int)0x9800000C);
    private const int _largest = 2048;
    private static readonly TimeSpan _tick = TimeSpan.FromMilliseconds(4);

    private readonly Socket _socket;
    private Thread? _thread;
    private volatile bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="DatagramSocket"/> class.
    /// </summary>
    /// <param name="at">Where to listen; port 0 for any free one.</param>
    /// <exception cref="SocketException">There is no such place.</exception>
    public DatagramSocket(IPEndPoint at)
    {
        _socket = new Socket(at.AddressFamily, SocketType.Dgram, ProtocolType.Udp) { ReceiveBufferSize = 4 << 20, SendBufferSize = 1 << 20 };

        try
        {
            _socket.IOControl(_reportsUnreachable, [0, 0, 0, 0], null);
            _socket.Bind(at);
        }
        catch
        {
            _socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Gets the port it listens on.
    /// </summary>
    public int Port => ((IPEndPoint)_socket.LocalEndPoint!).Port;

    /// <summary>
    /// Starts receiving.
    /// </summary>
    /// <param name="received">Gets every datagram.</param>
    /// <param name="tick">Called every few milliseconds and after what came.</param>
    public void Start(Received received, Action tick)
    {
        _thread = new Thread(() => Run(received, tick)) { IsBackground = true, Name = "Fenpo datagrams" };
        _thread.Start();
    }

    /// <summary>
    /// Sends a datagram. One that cannot be sent is lost, like any other.
    /// </summary>
    /// <param name="datagram">The datagram.</param>
    /// <param name="to">Where to.</param>
    public void Send(byte[] datagram, IPEndPoint to)
    {
        try
        {
            _socket.SendTo(datagram, to);
        }
        catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
        {
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _disposed = true;

        if (_thread != Thread.CurrentThread)
        {
            _thread?.Join(TimeSpan.FromSeconds(1));
        }

        _socket.Dispose();
    }

    private void Run(Received received, Action tick)
    {
        var buffer = new byte[_largest];
        EndPoint from = new IPEndPoint(_socket.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0);

        while (!_disposed)
        {
            try
            {
                if (_socket.Poll(_tick, SelectMode.SelectRead))
                {
                    // What waits is taken at once, but not for so long that nothing else gets its turn.
                    for (var i = 0; i < 64 && _socket.Available > 0; i++)
                    {
                        var length = _socket.ReceiveFrom(buffer, ref from);
                        received(buffer.AsSpan(0, length), (IPEndPoint)from);
                    }
                }
            }
            catch (SocketException)
            {
                // Too long to be one of ours, or the network changes just now.
                Thread.Sleep(_disposed ? TimeSpan.Zero : _tick);
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            if (!_disposed)
            {
                tick();
            }
        }
    }
}
