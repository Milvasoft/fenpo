using System.Net;
using System.Threading.Channels;
using Fenpo.Core.Channel;
using Fenpo.Protocol.V1;
using Fenpo.Transport;
using Google.Protobuf;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// An open media stream from the phone: what it said it sends and its packets as they arrive.
/// </summary>
/// <param name="Open">The stream's first frame.</param>
/// <param name="Packets">Packets in arrival order; completes when the phone closes the stream.</param>
/// <param name="Audio">The stream's sound packets, apart from the picture's; completes with <paramref name="Packets"/>.</param>
public sealed record MediaFeed(MediaStreamOpen Open, ChannelReader<StreamPacket> Packets, ChannelReader<StreamPacket> Audio);

/// <summary>
/// The side of a <see cref="MediaFeed"/> that fills it.
/// </summary>
internal sealed class FeedWriter
{
    // A backlog this long means the player is not keeping up; older video is dropped until the next key frame.
    private const int _maxQueued = 90;

    // Not single-reader: that variant cannot count its backlog, which the drop below needs.
    private readonly Channel<StreamPacket> _packets = Channel.CreateUnbounded<StreamPacket>(new UnboundedChannelOptions { SingleWriter = true });

    // Sound has its own player; about a second of it is kept, the oldest dropped, so a feed nobody plays does not grow.
    private readonly Channel<StreamPacket> _audio = Channel.CreateBounded<StreamPacket>(new BoundedChannelOptions(100) { SingleWriter = true, FullMode = BoundedChannelFullMode.DropOldest });

    /// <summary>
    /// Initializes a new instance of the <see cref="FeedWriter"/> class.
    /// </summary>
    /// <param name="open">The stream's first frame.</param>
    public FeedWriter(MediaStreamOpen open) => Feed = new MediaFeed(open, _packets.Reader, _audio.Reader);

    /// <summary>
    /// Gets the feed.
    /// </summary>
    public MediaFeed Feed { get; }

    /// <summary>
    /// Gets how many pictures wait.
    /// </summary>
    public int Queued => _packets.Reader.Count;

    /// <summary>
    /// Adds a packet.
    /// </summary>
    /// <param name="packet">Packet.</param>
    /// <returns>False when it was dropped.</returns>
    public bool Add(StreamPacket packet)
    {
        if (packet.Track == StreamTrack.Audio)
        {
            return _audio.Writer.TryWrite(packet);
        }

        // Twice that means nobody plays it (the camera serves only Fenpo Kamera while the Camera page is closed):
        // key frames go too, so the backlog stays bounded.
        var queued = _packets.Reader.Count;
        return (queued <= _maxQueued || packet.CodecConfig || (packet.KeyFrame && queued <= _maxQueued * 2)) && _packets.Writer.TryWrite(packet);
    }

    /// <summary>
    /// Ends the feed.
    /// </summary>
    public void Complete()
    {
        _packets.Writer.TryComplete();
        _audio.Writer.TryComplete();
    }
}

/// <summary>
/// Takes the phone's media connections (video.proto) from the control server, reads their packets and hands the
/// stream to the screen mirror or the camera by its kind.
/// </summary>
public sealed class MediaStreamRouter(ControlServer server, ScreenMirrorService screen, CameraService camera, VirtualCameraService virtualCamera, SoundService sound, PcScreenService pcScreen, PhoneMicService microphone, ILogger<MediaStreamRouter> logger) : IMediaStreamConnections, IHostedService
{
    private readonly ControlServer _server = server;
    private readonly ScreenMirrorService _screen = screen;
    private readonly CameraService _camera = camera;
    private readonly SoundService _sound = sound;
    private readonly PcScreenService _pcScreen = pcScreen;
    private readonly PhoneMicService _microphone = microphone;
    private readonly ILogger<MediaStreamRouter> _logger = logger;

    // Streams that are open or wait for the phone to open them again, by id.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Phone, string Stream), MediaConnection> _open = new();

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _server.UseMediaStreams(this);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc/>
    public async Task HandleAsync(PairedAppDevice device, MediaStreamOpen open, Stream stream, IPAddress? address, CancellationToken cancellationToken)
    {
        _logger.LogInformation("{Kind} stream from {Phone}: {Codec} {Width}x{Height} at {Fps} fps", open.Kind, device.Name, open.Video?.Codec, open.Video?.Width, open.Video?.Height, open.Video?.Fps);

        // The phone changed to another connection: the stream goes on where it was.
        if (_open.TryGetValue((device.DeviceId, open.StreamId), out var known) && known.Renew(stream, DatagramPlace.Of(address, open)))
        {
            _logger.LogInformation("The {Kind} stream goes on over a new connection", open.Kind);
            await known.Ended.WaitAsync(cancellationToken);
            return;
        }

        var connection = new MediaConnection(stream, _server.StreamsGoOn(device.DeviceId), TimeProvider.System, DatagramPlace.Of(address, open));
        _open[(device.DeviceId, open.StreamId)] = connection;

        try
        {
            await ServeAsync(device, open, connection, cancellationToken);
        }
        finally
        {
            connection.End();
            _open.TryRemove(new((device.DeviceId, open.StreamId), connection));
        }
    }

    private async Task ServeAsync(PairedAppDevice device, MediaStreamOpen open, MediaConnection connection, CancellationToken cancellationToken)
    {
        // The PC writes on these.
        if (open.Kind is StreamKind.PcSound or StreamKind.PcScreen)
        {
            await (open.Kind == StreamKind.PcSound ? _sound.ServeAsync(open, connection, cancellationToken) : _pcScreen.ServeAsync(open, connection, cancellationToken));
            _logger.LogInformation("{Kind} stream to {Phone} closed", open.Kind, device.Name);
            return;
        }

        var writer = new FeedWriter(open);
        var feed = writer.Feed;

        try
        {
            switch (open.Kind)
            {
                case StreamKind.Screen:
                    await _screen.AcceptAsync(feed);
                    break;
                case StreamKind.Camera:
                    await _camera.AcceptAsync(feed);
                    break;
                case StreamKind.PhoneSound when _sound.Accept(feed):
                case StreamKind.PhoneMic when _microphone.Accept(device, feed):
                    break;
                default:
                    return;
            }

            var traffic = new Traffic(open.Kind, _logger);

            while (await connection.ReadAsync(cancellationToken) is { } frame)
            {
                var packet = StreamPacket.Parser.ParseFrom(frame);

                // Fenpo Kamera gets every camera frame as it arrives, whatever the preview does.
                if (open.Kind == StreamKind.Camera)
                {
                    virtualCamera.Write(packet);
                }

                traffic.Add(frame.Length, writer.Queued, dropped: !writer.Add(packet));
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidProtocolBufferException or OperationCanceledException or ObjectDisposedException)
        {
            _logger.LogInformation("{Kind} stream ended: {Reason}", open.Kind, exception.Message);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "{Kind} stream broke", open.Kind);
        }
        finally
        {
            writer.Complete();

            if (open.Kind == StreamKind.PhoneSound)
            {
                _sound.PhoneSoundEnded(open.StreamId);
            }
            else if (open.Kind == StreamKind.PhoneMic)
            {
                _microphone.Ended(open.StreamId);
            }

            _logger.LogInformation("{Kind} stream from {Phone} closed", open.Kind, device.Name);
        }
    }

    // What arrives from the phone, every few seconds, so a frozen picture can be told apart: nothing coming in (the
    // phone stopped) or packets piling up (the PC stopped taking them).
    private sealed class Traffic(StreamKind kind, ILogger logger)
    {
        private readonly StreamKind _kind = kind;
        private readonly ILogger _logger = logger;
        private readonly System.Diagnostics.Stopwatch _window = System.Diagnostics.Stopwatch.StartNew();
        private readonly System.Diagnostics.Stopwatch _sinceLast = System.Diagnostics.Stopwatch.StartNew();
        private int _packets;
        private long _bytes;
        private int _dropped;

        public void Add(int bytes, int queued, bool dropped)
        {
            if (_sinceLast.Elapsed > TimeSpan.FromSeconds(1))
            {
                _logger.LogInformation("{Kind} stream: nothing came from the phone for {Silence} ms", _kind, (int)_sinceLast.Elapsed.TotalMilliseconds);
            }

            _sinceLast.Restart();
            _packets++;
            _bytes += bytes;
            _dropped += dropped ? 1 : 0;

            if (_window.Elapsed >= TimeSpan.FromSeconds(3))
            {
                var seconds = _window.Elapsed.TotalSeconds;
                _logger.LogInformation("{Kind} stream: {Rate:F1} packets/s in, {Kbps} kbit/s, {Queued} waiting, {Dropped} dropped", _kind, _packets / seconds, (int)(_bytes * 8 / 1000 / seconds), queued, _dropped);
                _packets = 0;
                _bytes = 0;
                _dropped = 0;
                _window.Restart();
            }
        }
    }
}
