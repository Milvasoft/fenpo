using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Fenpo.App.Helpers;
using Fenpo.Core.Channel;
using Fenpo.Core.Media;
using Fenpo.Core.Peers;
using Fenpo.Protocol.V1;
using Fenpo.Transport.Media;
using Fenpo.Transport.Peers;
using Google.Protobuf;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// The screen of one of the user's PCs in a window of another (protocol/README.md, Two PCs): sends this PC's screen and
/// sound to a PC the user lets, and fetches those of others for <see cref="PeerScreenWindow"/>.
/// </summary>
/// <param name="link">Connections to the PCs.</param>
/// <param name="pcs">The PCs.</param>
/// <param name="input">Their mouse on this PC.</param>
/// <param name="logger">Logger.</param>
public sealed class PeerScreenService(PeerLink link, PairedPcs pcs, PeerInputService input, ILogger<PeerScreenService> logger) : IHostedService
{
    private const uint _most = 3840;
    private static readonly TimeSpan _openWithin = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan _answerWithin = TimeSpan.FromSeconds(6);

    private readonly PeerLink _link = link;
    private readonly PairedPcs _pcs = pcs;
    private readonly PeerInputService _input = input;
    private readonly ILogger<PeerScreenService> _logger = logger;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<PcScreenStatus>> _asked = new();
    private readonly Lock _lock = new();
    private Showing? _showing;

    /// <summary>
    /// Raised when a PC begins or stops looking at this one's screen.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised when a PC whose screen is seen here says something new about it, on any thread.
    /// </summary>
    public event EventHandler<(string DeviceId, PcScreenStatus Status)>? StatusReceived;

    /// <summary>
    /// Gets the name of the PC that looks at this one's screen now, or null.
    /// </summary>
    public string? Viewer => _showing is { Running: true } showing ? showing.Pc.Name : null;

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _link.MessageReceived += OnMessage;
        _link.StreamOpened = ServeAsync;
        _link.Changed += (_, _) =>
        {
            if (_showing is { } showing && (!_link.IsConnected(showing.Pc.DeviceId) || _pcs.Find(showing.Pc.DeviceId)?.MayWatch != true))
            {
                _ = EndAsync(PcScreenState.NotAllowed);
            }
        };
        _input.PlaceOf = PlaceOf;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => EndAsync(PcScreenState.Stopped).WaitAsync(TimeSpan.FromSeconds(1), cancellationToken);

    /// <summary>
    /// Ends the look at this PC's screen.
    /// </summary>
    /// <returns>A task.</returns>
    public Task StopShowingAsync() => EndAsync(PcScreenState.Stopped);

    /// <summary>
    /// Asks a PC for its screen.
    /// </summary>
    /// <param name="deviceId">The PC.</param>
    /// <param name="monitor">Which of its screens, from 1; 0 for the main one.</param>
    /// <param name="longest">The longest side that can be seen here.</param>
    /// <returns>Its answer.</returns>
    public async Task<PcScreenStatus> AskAsync(string deviceId, uint monitor, uint longest)
    {
        var answer = _asked[deviceId] = new(TaskCreationOptions.RunContinuationsAsynchronously);

        if (await _link.SendAsync(deviceId, new Envelope { PcScreenStart = new PcScreenStart { Monitor = monitor, Max = new VideoFormat { Width = longest, Height = longest, Fps = 60 } } }))
        {
            await Task.WhenAny(answer.Task, Task.Delay(_answerWithin));
        }

        _asked.TryRemove(new(deviceId, answer));
        return answer.Task.IsCompletedSuccessfully ? answer.Task.Result : new PcScreenStatus { State = PcScreenState.Failed, Reason = "No answer" };
    }

    /// <summary>
    /// Fetches the screen and sound a PC offered, until it is cancelled or that PC ends it.
    /// </summary>
    /// <param name="deviceId">The PC.</param>
    /// <param name="status">Its answer.</param>
    /// <param name="play">Gets what arrives, once it arrives.</param>
    /// <param name="cancellationToken">Cancelled when the window closes.</param>
    /// <returns>A task that ends with the picture.</returns>
    public async Task WatchAsync(string deviceId, PcScreenStatus status, Action<MediaFeed> play, CancellationToken cancellationToken)
    {
        var open = new MediaStreamOpen { StreamId = status.StreamId, Kind = StreamKind.PcScreen, Video = status.Video, Audio = AudioCodec.PcmS16Le, AudioSampleRate = 48000, AudioChannels = 2 };
        var writer = new FeedWriter(open);
        var joined = new NewestFirst(packet => writer.Add(packet));
        using var datagrams = Datagrams(joined);
        open.Datagrams = datagrams?.Offer;
        await using var stream = await _link.OpenStreamAsync(deviceId, open, cancellationToken);

        if (stream is null)
        {
            return;
        }

        try
        {
            play(writer.Feed);

            while (await EnvelopeFraming.ReadFrameAsync(stream, EnvelopeFraming.MaxMediaLength, cancellationToken) is { } frame)
            {
                joined.Take(StreamPacket.Parser.ParseFrom(frame));
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidProtocolBufferException or OperationCanceledException or ObjectDisposedException)
        {
            _logger.LogInformation("The other PC's screen ended: {Reason}", exception.Message);
        }
        finally
        {
            datagrams?.Dispose();
            writer.Complete();
        }
    }

    /// <summary>
    /// Asks for a whole picture.
    /// </summary>
    /// <param name="deviceId">The PC.</param>
    /// <param name="streamId">The stream.</param>
    public void RenewPicture(string deviceId, string streamId) => _ = _link.SendAsync(deviceId, new Envelope { RequestKeyFrame = new RequestKeyFrame { StreamId = streamId } });

    /// <summary>
    /// Says that nobody looks any more.
    /// </summary>
    /// <param name="deviceId">The PC.</param>
    public void Leave(string deviceId) => _ = _link.SendAsync(deviceId, new Envelope { PcScreenStop = new PcScreenStop() });

    private WatchedDatagrams? Datagrams(NewestFirst joined)
    {
        try
        {
            return new WatchedDatagrams(joined.Take);
        }
        catch (SocketException exception)
        {
            _logger.LogInformation("No datagrams for the other PC's screen: {Reason}", exception.Message);
            return null;
        }
    }

    private static VideoFormat FormatOf(MonitorPlace monitor, VideoFormat? max)
    {
        var wanted = max is { Width: > 0, Height: > 0 } ? Math.Max(max.Width, max.Height) : _most;
        var (width, height) = PictureSize.Fit(monitor.Area.Right - monitor.Area.Left, monitor.Area.Bottom - monitor.Area.Top, Math.Clamp(wanted, 640, _most));
        return ScreenQuality.Of(width, height, max);
    }

    private (int X, int Y)? PlaceOf(string deviceId, float x, float y)
    {
        if (_showing is not { Running: true } showing || showing.Pc.DeviceId != deviceId || !float.IsFinite(x) || !float.IsFinite(y))
        {
            return null;
        }

        var area = showing.Screen.Monitor.Area;
        return (area.Left + (int)(Math.Clamp(x, 0, 1) * (area.Right - area.Left - 1)), area.Top + (int)(Math.Clamp(y, 0, 1) * (area.Bottom - area.Top - 1)));
    }

    private void OnMessage(object? sender, (PairedPc Pc, Envelope Envelope) message)
    {
        var (pc, envelope) = message;

        switch (envelope.BodyCase)
        {
            case Envelope.BodyOneofCase.PcScreenStart:
                _ = Task.Run(() => BeginAsync(pc, envelope.PcScreenStart));
                break;
            case Envelope.BodyOneofCase.PcScreenStop when _showing?.Pc.DeviceId == pc.DeviceId:
                _ = EndAsync(PcScreenState.Stopped);
                break;
            case Envelope.BodyOneofCase.RequestKeyFrame when _showing is { } showing && showing.Id == envelope.RequestKeyFrame.StreamId:
                showing.Screen.KeyFrameWanted = true;
                break;
            case Envelope.BodyOneofCase.PcScreenStatus:
                if (_asked.TryGetValue(pc.DeviceId, out var asked) && asked.TrySetResult(envelope.PcScreenStatus))
                {
                    break;
                }

                StatusReceived?.Invoke(this, (pc.DeviceId, envelope.PcScreenStatus));
                break;
        }
    }

    private async Task BeginAsync(PairedPc pc, PcScreenStart start)
    {
        var monitors = Monitors.All();
        var refused = !pc.MayWatch ? PcScreenState.NotAllowed
            : NativeMethods.IsLocked() ? PcScreenState.Locked
            : monitors.Count == 0 ? PcScreenState.Failed
            : PcScreenState.Unspecified;

        if (refused != PcScreenState.Unspecified)
        {
            _logger.LogInformation("{Name} asked for this PC's screen: {State}", pc.Name, refused);
            await _link.SendAsync(pc.DeviceId, new Envelope { PcScreenStatus = new PcScreenStatus { State = refused } });
            return;
        }

        var monitor = start.Monitor > 0 && start.Monitor <= monitors.Count ? monitors[(int)start.Monitor - 1] : monitors.FirstOrDefault(m => m.Primary) ?? monitors[0];

        // Its own pointer over the picture is faster than a picture of this one.
        var showing = new Showing(Guid.NewGuid().ToString(), pc, new ShownScreen(monitor, FormatOf(monitor, start.Max)) { WithPointer = !pc.MayControl });
        Showing? before;

        lock (_lock)
        {
            before = _showing;
            _showing = showing;
        }

        if (before is not null)
        {
            await before.Stop.CancelAsync();

            if (before.Pc.DeviceId != pc.DeviceId)
            {
                await _link.SendAsync(before.Pc.DeviceId, new Envelope { PcScreenStatus = new PcScreenStatus { State = PcScreenState.Stopped } });
            }
        }

        var status = new PcScreenStatus { State = PcScreenState.Streaming, StreamId = showing.Id, Video = showing.Screen.Video, Monitor = (uint)monitors.TakeWhile(m => m != monitor).Count() + 1 };
        status.Monitors.AddRange(monitors.Select((m, i) => new PcMonitor { Number = (uint)i + 1, Name = m.Name, Width = (uint)(m.Area.Right - m.Area.Left), Height = (uint)(m.Area.Bottom - m.Area.Top), Primary = m.Primary }));
        _logger.LogInformation("{Name} asked for this PC's screen: {Video}", pc.Name, showing.Screen.Video);
        await _link.SendAsync(pc.DeviceId, new Envelope { PcScreenStatus = status });
        await Task.Delay(_openWithin);

        if (_showing == showing && !showing.Running)
        {
            await EndAsync(PcScreenState.Stopped);
        }
    }

    private async Task ServeAsync(PairedPc pc, MediaStreamOpen open, Stream stream, IPAddress? address, CancellationToken cancellationToken)
    {
        Showing showing;

        lock (_lock)
        {
            if (_showing is not { Running: false } waiting || waiting.Id != open.StreamId || waiting.Pc.DeviceId != pc.DeviceId)
            {
                return;
            }

            showing = waiting;
            showing.Running = true;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        var connection = new MediaConnection(stream, TimeSpan.Zero, TimeProvider.System, DatagramPlace.Of(address, open));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(showing.Stop.Token, cancellationToken);
        var end = PcScreenState.Stopped;

        try
        {
            // The other PC writes nothing here; the end of its side says that it is gone while the screen is still.
            var gone = connection.WatchAsync(stop.Token).ContinueWith(_ => stop.CancelAsync(), TaskScheduler.Default).Unwrap();
            end = await Task.Run(() => ScreenSender.SendAsync(showing.Screen, connection, open.Audio == AudioCodec.PcmS16Le, _logger, stop.Token), stop.Token);
            await stop.CancelAsync();
            await gone;
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException)
        {
            _logger.LogInformation("Showing this PC's screen ended: {Reason}", exception.Message);
        }
        catch (Exception exception)
        {
            _logger.LogWarning("Showing this PC's screen failed: {Reason} (0x{Result:X8})", exception.Message, exception.HResult);
            end = PcScreenState.Failed;
        }
        finally
        {
            connection.End();

            if (_showing == showing)
            {
                await EndAsync(end);
            }
        }
    }

    private async Task EndAsync(PcScreenState state)
    {
        Showing? showing;

        lock (_lock)
        {
            showing = _showing;
            _showing = null;
        }

        if (showing is null)
        {
            return;
        }

        await showing.Stop.CancelAsync();
        Changed?.Invoke(this, EventArgs.Empty);
        await _link.SendAsync(showing.Pc.DeviceId, new Envelope { PcScreenStatus = new PcScreenStatus { State = state } });
    }

    private sealed class Showing(string id, PairedPc pc, ShownScreen screen)
    {
        public string Id { get; } = id;

        public PairedPc Pc { get; } = pc;

        public ShownScreen Screen { get; } = screen;

        public CancellationTokenSource Stop { get; } = new();

        public bool Running { get; set; }
    }
}
