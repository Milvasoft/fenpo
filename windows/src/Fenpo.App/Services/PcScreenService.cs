using System.Runtime.InteropServices;
using Fenpo.App.Helpers;
using Fenpo.Core.Channel;
using Fenpo.Core.Media;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Google.Protobuf;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// Shows this PC's screen on the phone while the user allows it (protocol/README.md, The PC's screen on the phone).
/// </summary>
/// <param name="channel">Channel to the phone.</param>
/// <param name="settings">Settings.</param>
/// <param name="identity">What the PC says about itself.</param>
/// <param name="extra">The screen that can be added for the phone.</param>
/// <param name="logger">Logger.</param>
public sealed class PcScreenService(PhoneChannel channel, ISettingsStore settings, PcIdentity identity, ExtraScreenService extra, ILogger<PcScreenService> logger) : IHostedService
{
    private const uint _longestSide = 1920;
    private const uint _fps = 30;
    private const uint _kbps = 8000;

    // After the last change the picture is sent a few times more: the first one after a change is coarse.
    private const int _refinements = 4;

    private static readonly TimeSpan _openWithin = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan _between = TimeSpan.FromSeconds(1d / _fps);

    private readonly PhoneChannel _channel = channel;
    private readonly ISettingsStore _settings = settings;
    private readonly PcIdentity _identity = identity;
    private readonly ExtraScreenService _extra = extra;
    private readonly ILogger<PcScreenService> _logger = logger;
    private readonly Lock _lock = new();
    private Showing? _showing;

    /// <summary>
    /// Raised when a phone begins or stops looking.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets the name of the phone that looks at the screen now, or null.
    /// </summary>
    public string? Viewer => _showing is { Running: true } showing ? showing.Phone.Name : null;

    /// <summary>
    /// Gets a value indicating whether it looks at a screen of its own.
    /// </summary>
    public bool ViewerHasOwnScreen => _showing is { Running: true, Added: true };

    // The page of it can be switched off as a whole.
    private static bool Allowed(AppSettings settings) => settings.PcScreenOnPhone && settings.IsOn(AppPart.Control);

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _identity.ScreenAllowed = Allowed(_settings.Current);
        _settings.Changed += OnSettingsChanged;
        _channel.MessageReceived += (sender, message) => _ = OnMessageAsync(message);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _settings.Changed -= OnSettingsChanged;
        return EndAsync(PcScreenState.Stopped).WaitAsync(TimeSpan.FromSeconds(1), cancellationToken);
    }

    /// <summary>
    /// Ends it from the PC.
    /// </summary>
    /// <returns>A task.</returns>
    public Task StopShowingAsync() => EndAsync(PcScreenState.Stopped);

    /// <summary>
    /// Puts the pointer on a place of the screen the phone shows.
    /// </summary>
    /// <param name="x">0 to 1 from the left.</param>
    /// <param name="y">0 to 1 from the top.</param>
    public void Point(float x, float y)
    {
        var monitors = Monitors.All();

        if (monitors.Count == 0)
        {
            return;
        }

        var area = (monitors.FirstOrDefault(m => m.Handle == _showing?.Monitor.Handle) ?? Primary(monitors)).Area;
        InputInjector.MoveTo(
            area.Left + (int)(Math.Clamp(x, 0, 1) * (area.Right - area.Left - 1)),
            area.Top + (int)(Math.Clamp(y, 0, 1) * (area.Bottom - area.Top - 1)));
    }

    /// <summary>
    /// Writes the screen on a connection the phone opened, until either side ends it.
    /// </summary>
    /// <param name="open">First frame.</param>
    /// <param name="connection">Connection.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that ends with the picture.</returns>
    public async Task ServeAsync(MediaStreamOpen open, MediaConnection connection, CancellationToken cancellationToken)
    {
        Showing showing;

        lock (_lock)
        {
            if (_showing is not { Running: false } waiting || waiting.Id != open.StreamId)
            {
                _logger.LogInformation("A connection for the PC's screen that nobody waits for was closed");
                return;
            }

            showing = waiting;
            showing.Running = true;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(showing.Stop.Token, cancellationToken);
        var end = PcScreenState.Stopped;

        try
        {
            // The phone writes nothing here; the end of its side says that it is gone while the screen is still.
            var gone = EndWithAsync(connection, stop);
            end = await Task.Run(() => SendAsync(showing, connection, stop.Token), stop.Token);
            await stop.CancelAsync();
            await gone;
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException)
        {
            _logger.LogInformation("Showing the PC's screen ended: {Reason}", exception.Message);
        }
        catch (Exception exception)
        {
            _logger.LogWarning("Showing the PC's screen failed: {Reason} (0x{Result:X8})", exception.Message, exception.HResult);
            end = PcScreenState.Failed;
        }
        finally
        {
            if (_showing == showing)
            {
                await EndAsync(end);
            }
        }
    }

    private static MonitorPlace Primary(IReadOnlyList<MonitorPlace> monitors) => monitors.FirstOrDefault(m => m.Primary) ?? monitors[0];

    // One after another: the next picture is taken once the last one is on its way, so a slow network gives fewer
    // pictures instead of late ones.
    private static async Task<PcScreenState> SendAsync(Showing showing, MediaConnection connection, CancellationToken cancellationToken)
    {
        using var screen = new ScreenPictures(showing.Monitor.Handle, showing.Video.Width, showing.Video.Height);
        using var encoder = new H264Encoder(showing.Video.Width, showing.Video.Height, _fps, _kbps);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var lastSent = TimeSpan.FromSeconds(-1);
        var lockCheck = TimeSpan.Zero;
        var locked = 0;
        var refinements = 0;
        var first = true;
        var renewals = 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // A new connection starts with a whole picture.
            if (connection.Renewals != renewals)
            {
                renewals = connection.Renewals;
                showing.KeyFrameWanted = true;
            }

            var changed = screen.Wait(refinements > 0 || showing.KeyFrameWanted ? TimeSpan.FromMilliseconds(100) : TimeSpan.FromMilliseconds(250));

            if (clock.Elapsed - lockCheck > TimeSpan.FromSeconds(1))
            {
                lockCheck = clock.Elapsed;

                // Windows' question for administrator rights looks the same for a moment; the picture stands still then.
                locked = NativeMethods.IsLocked() ? locked + 1 : 0;

                if (locked == 5)
                {
                    return PcScreenState.Locked;
                }
            }

            if (changed)
            {
                refinements = _refinements;
                first = false;
            }
            else if (first || (refinements == 0 && !showing.KeyFrameWanted))
            {
                continue;
            }
            else
            {
                refinements = Math.Max(0, refinements - 1);
            }

            if (_between - (clock.Elapsed - lastSent) is { Ticks: > 0 } early)
            {
                await Task.Delay(early, cancellationToken);
            }

            var time = lastSent = clock.Elapsed;
            var wanted = showing.KeyFrameWanted;
            var picture = AnnexB.Read(encoder.Encode(screen.Last, time, wanted));

            if (picture.Picture.Length == 0 || (connection.Renewals != renewals && !picture.KeyFrame))
            {
                continue;
            }

            if (picture.KeyFrame)
            {
                showing.KeyFrameWanted = false;
                await WriteAsync(connection, time, picture.Config, key: false, config: true, cancellationToken);
            }

            await WriteAsync(connection, time, picture.Picture, picture.KeyFrame, config: false, cancellationToken);
        }
    }

    private static async Task EndWithAsync(MediaConnection connection, CancellationTokenSource stop)
    {
        await connection.WatchAsync(stop.Token);
        await stop.CancelAsync();
    }

    private static Task WriteAsync(MediaConnection connection, TimeSpan time, byte[] data, bool key, bool config, CancellationToken cancellationToken) => connection.WriteAsync(
        new StreamPacket { Track = StreamTrack.Video, PtsUs = (ulong)(time.Ticks / 10), KeyFrame = key, CodecConfig = config, Data = UnsafeByteOperations.UnsafeWrap(data) },
        cancellationToken);

    private void OnSettingsChanged(object? sender, AppSettings current)
    {
        if (Allowed(current) == _identity.ScreenAllowed)
        {
            return;
        }

        _identity.ScreenAllowed = Allowed(current);

        // Phones with an app from before take a second Hello for a new connection; the notes tell which ones are newer.
        _ = _channel.SendToEveryAsync(Capability.Notes, new Envelope { Hello = PcHello.Create(_identity) });

        if (!Allowed(current))
        {
            _ = EndAsync(PcScreenState.NotAllowed);
        }
    }

    private async Task OnMessageAsync(ChannelMessage message)
    {
        try
        {
            switch (message.Envelope.BodyCase)
            {
                case Envelope.BodyOneofCase.PcScreenStart:
                    await BeginAsync(message);
                    break;
                case Envelope.BodyOneofCase.PcScreenStop:
                    await EndAsync(PcScreenState.Stopped);
                    break;
                case Envelope.BodyOneofCase.RequestKeyFrame when _showing is { } showing && showing.Id == message.Envelope.RequestKeyFrame.StreamId:
                    showing.KeyFrameWanted = true;
                    break;
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Handling {Body} failed", message.Envelope.BodyCase);
        }
    }

    private async Task BeginAsync(ChannelMessage message)
    {
        var start = message.Envelope.PcScreenStart;
        var refusedEarly = !Allowed(_settings.Current) || NativeMethods.IsLocked();
        var added = start.Extra && !refusedEarly ? await _extra.AddAsync(start.Max?.Width ?? 0, start.Max?.Height ?? 0) : null;
        var monitors = Monitors.All();
        var refused = !Allowed(_settings.Current) ? PcScreenState.NotAllowed
            : NativeMethods.IsLocked() ? PcScreenState.Locked
            : monitors.Count == 0 || (start.Extra && added is null) ? PcScreenState.Failed
            : PcScreenState.Unspecified;

        if (refused != PcScreenState.Unspecified)
        {
            _logger.LogInformation("{Phone} asked for the PC's screen: {State}", message.Device.Name, refused);
            await _channel.ReplyAsync(message, new Envelope { PcScreenStatus = new PcScreenStatus { State = refused } });
            return;
        }

        var monitor = added is not null ? monitors.First(m => m.Device == added) : start.Monitor > 0 && start.Monitor <= monitors.Count ? monitors[(int)start.Monitor - 1] : Primary(monitors);
        var wanted = start.Max is { Width: > 0, Height: > 0 } max ? Math.Max(max.Width, max.Height) : _longestSide;
        var (width, height) = PictureSize.Fit(monitor.Area.Right - monitor.Area.Left, monitor.Area.Bottom - monitor.Area.Top, Math.Clamp(wanted, 320, _longestSide));
        var showing = new Showing(Guid.NewGuid().ToString(), message.Device, monitor, new VideoFormat { Codec = VideoCodec.H264, Width = width, Height = height, Fps = _fps, BitrateKbps = _kbps }, added is not null);
        Showing? before;

        lock (_lock)
        {
            before = _showing;
            _showing = showing;
        }

        if (before is not null)
        {
            await before.Stop.CancelAsync();

            // Back to one of the PC's own screens: the added one goes.
            if (before.Added && !showing.Added)
            {
                _extra.Remove();
            }
        }

        var status = new PcScreenStatus { State = PcScreenState.Streaming, StreamId = showing.Id, Video = showing.Video, Extra = showing.Added, Monitor = (uint)monitors.TakeWhile(m => m != monitor).Count() + 1 };
        status.Monitors.AddRange(monitors.Select((m, i) => new PcMonitor { Number = (uint)i + 1, Name = m.Name, Width = (uint)(m.Area.Right - m.Area.Left), Height = (uint)(m.Area.Bottom - m.Area.Top), Primary = m.Primary }));
        _logger.LogInformation("{Phone} asked for the PC's screen: {Width}x{Height}", message.Device.Name, width, height);
        await _channel.ReplyAsync(message, new Envelope { PcScreenStatus = status });
        await Task.Delay(_openWithin);

        if (_showing == showing && !showing.Running)
        {
            await EndAsync(PcScreenState.Stopped);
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

        if (showing.Added)
        {
            _extra.Remove();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        await _channel.SendOverWifiToAsync(showing.Phone.DeviceId, new Envelope { PcScreenStatus = new PcScreenStatus { State = state } });
    }

    private sealed class Showing(string id, PairedAppDevice phone, MonitorPlace monitor, VideoFormat video, bool added)
    {
        public string Id { get; } = id;

        public PairedAppDevice Phone { get; } = phone;

        public MonitorPlace Monitor { get; } = monitor;

        public VideoFormat Video { get; } = video;

        public bool Added { get; } = added;

        public CancellationTokenSource Stop { get; } = new();

        public bool Running { get; set; }

        public bool KeyFrameWanted { get; set; } = true;
    }
}
