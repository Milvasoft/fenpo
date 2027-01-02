using System.Runtime.InteropServices;
using Fenpo.App.Helpers;
using Fenpo.Core.Channel;
using Fenpo.Core.Media;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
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
/// <param name="permission">Asks the user when it is not allowed yet.</param>
/// <param name="system">The lock screen and Windows' own questions, for phones that may.</param>
/// <param name="logger">Logger.</param>
public sealed class PcScreenService(PhoneChannel channel, ISettingsStore settings, PcIdentity identity, ExtraScreenService extra, ScreenPermission permission, SystemWindowsService system, ILogger<PcScreenService> logger) : IHostedService
{
    // Scaling a monitor down blurs its text far more than H.264 does (spikes/S10-screen-encoder), so a phone gets its own size.
    private const uint _longestSide = 3840;
    private const uint _usualSide = 1920;

    private static readonly TimeSpan _pointerLook = TimeSpan.FromMilliseconds(30);
    private static readonly TimeSpan _openWithin = TimeSpan.FromSeconds(10);

    private readonly PhoneChannel _channel = channel;
    private readonly ISettingsStore _settings = settings;
    private readonly PcIdentity _identity = identity;
    private readonly ExtraScreenService _extra = extra;
    private readonly ScreenPermission _permission = permission;
    private readonly SystemWindowsService _system = system;
    private readonly ILogger<PcScreenService> _logger = logger;
    private readonly Lock _lock = new();
    private Showing? _showing;
    private string? _asking;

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
        _identity.ScreenAskable = _settings.Current.IsOn(AppPart.Control);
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

        var area = (monitors.FirstOrDefault(m => m.Handle == _showing?.Screen.Monitor.Handle) ?? Primary(monitors)).Area;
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
            end = await Task.Run(() => ScreenSender.SendAsync(showing.Screen, connection, withSound: false, _logger, stop.Token), stop.Token);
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

    private static async Task EndWithAsync(MediaConnection connection, CancellationTokenSource stop)
    {
        await connection.WatchAsync(stop.Token);
        await stop.CancelAsync();
    }

    private Func<SystemWay?>? ProtectedOf(PairedAppDevice phone) => _system.Allows(phone.DeviceId) ? () => _system.OpenPictures(phone.DeviceId) : null;

    private void OnSettingsChanged(object? sender, AppSettings current)
    {
        // Allowed or taken away while the phone looks; without it the lock screen ends the picture.
        if (_showing is { } showing)
        {
            showing.Screen.Protected = ProtectedOf(showing.Phone);
        }

        if (Allowed(current) == _identity.ScreenAllowed && current.IsOn(AppPart.Control) == _identity.ScreenAskable)
        {
            return;
        }

        _identity.ScreenAllowed = Allowed(current);
        _identity.ScreenAskable = current.IsOn(AppPart.Control);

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
                    if (_asking == message.Device.DeviceId)
                    {
                        _permission.TakeBack();
                    }

                    if (_showing?.Phone.DeviceId == message.Device.DeviceId)
                    {
                        await EndAsync(PcScreenState.Stopped);
                    }

                    break;
                case Envelope.BodyOneofCase.PcScreenPointer when _showing is { } showing && showing.Phone.DeviceId == message.Device.DeviceId:
                    await DrawPointerAsync(showing, message.Envelope.PcScreenPointer.PhoneDraws);
                    break;
                case Envelope.BodyOneofCase.RequestKeyFrame when _showing is { } showing && showing.Id == message.Envelope.RequestKeyFrame.StreamId:
                    showing.Screen.KeyFrameWanted = true;
                    break;
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Handling {Body} failed", message.Envelope.BodyCase);
        }
    }

    // The phone draws the pointer where its mouse is and has to know the shape; what has no name stays in the picture.
    private async Task DrawPointerAsync(Showing showing, bool phoneDraws)
    {
        // The newest word counts; what follows an older one ends.
        var turn = ++showing.PointerTurn;
        showing.Screen.WithPointer |= !phoneDraws;
        PcPointerKind? said = null;

        while (phoneDraws && showing.PointerTurn == turn && _showing == showing)
        {
            var kind = PointerShape.Now();

            if (kind != said)
            {
                said = kind;
                showing.Screen.WithPointer = kind == PcPointerKind.InPicture;
                await _channel.SendOverWifiToAsync(showing.Phone.DeviceId, new Envelope { PcPointerShape = new PcPointerShape { Kind = kind } });
            }

            await Task.Delay(_pointerLook);
        }
    }

    // Nobody asks at the lock screen, where whoever stands there may not be the user.
    private bool CanAsk() => !Allowed(_settings.Current) && _settings.Current.IsOn(AppPart.Control) && !NativeMethods.IsLocked();

    // Tells the phone that its user is asked, and waits. True when the start goes on.
    private async Task<bool> AskAsync(ChannelMessage message)
    {
        var asking = new Envelope { PcScreenStatus = new PcScreenStatus { State = PcScreenState.Asking } };

        // The phone asked again while the question is open: what was asked first gets the answer.
        if (_permission.IsAsking)
        {
            await _channel.ReplyAsync(message, asking);
            return false;
        }

        if (_permission.Ask(message.Device.Name) is not { } question)
        {
            await _channel.ReplyAsync(message, new Envelope { PcScreenStatus = new PcScreenStatus { State = PcScreenState.NotAllowed } });
            return false;
        }

        _logger.LogInformation("{Phone} asks for the PC's screen; its user is asked", message.Device.Name);
        _asking = message.Device.DeviceId;
        await _channel.ReplyAsync(message, asking);

        switch (await _permission.WaitAsync(question))
        {
            case true:
                return true;
            case false:
                await _channel.SendOverWifiToAsync(message.Device.DeviceId, new Envelope { PcScreenStatus = new PcScreenStatus { State = PcScreenState.NotAllowed } });
                return false;
            default:
                return false;
        }
    }

    private async Task BeginAsync(ChannelMessage message)
    {
        _permission.Renew();
        var asked = CanAsk();

        if (asked && !await AskAsync(message))
        {
            return;
        }

        // The phone's request was answered with ASKING; what follows is a message of its own.
        Task AnswerAsync(PcScreenStatus status)
        {
            var envelope = new Envelope { PcScreenStatus = status };
            return asked ? _channel.SendOverWifiToAsync(message.Device.DeviceId, envelope) : _channel.ReplyAsync(message, envelope);
        }

        var start = message.Envelope.PcScreenStart;
        var behindLock = _system.Allows(message.Device.DeviceId);
        var refusedEarly = !Allowed(_settings.Current) || NativeMethods.IsLocked();
        var added = start.Extra && !refusedEarly ? await _extra.AddAsync(start.Max?.Width ?? 0, start.Max?.Height ?? 0) : null;
        var monitors = Monitors.All();
        var refused = !Allowed(_settings.Current) ? PcScreenState.NotAllowed
            : NativeMethods.IsLocked() && (start.Extra || !behindLock) ? PcScreenState.Locked
            : monitors.Count == 0 || (start.Extra && added is null) ? PcScreenState.Failed
            : PcScreenState.Unspecified;

        if (refused != PcScreenState.Unspecified)
        {
            _logger.LogInformation("{Phone} asked for the PC's screen: {State}", message.Device.Name, refused);
            await AnswerAsync(new PcScreenStatus { State = refused });
            return;
        }

        var monitor = added is not null ? monitors.First(m => m.Device == added) : start.Monitor > 0 && start.Monitor <= monitors.Count ? monitors[(int)start.Monitor - 1] : Primary(monitors);
        var wanted = start.Max is { Width: > 0, Height: > 0 } max ? Math.Max(max.Width, max.Height) : _usualSide;
        var (width, height) = PictureSize.Fit(monitor.Area.Right - monitor.Area.Left, monitor.Area.Bottom - monitor.Area.Top, Math.Clamp(wanted, 320, _longestSide));
        var showing = new Showing(Guid.NewGuid().ToString(), message.Device, new ShownScreen(monitor, ScreenQuality.Of(width, height, start.Max)) { Protected = ProtectedOf(message.Device) }, added is not null);
        Showing? before;

        lock (_lock)
        {
            before = _showing;
            _showing = showing;
        }

        if (before is not null)
        {
            await before.Stop.CancelAsync();

            if (before.Phone.DeviceId != showing.Phone.DeviceId)
            {
                _ = _channel.SendOverWifiToAsync(before.Phone.DeviceId, new Envelope { PcScreenStatus = new PcScreenStatus { State = PcScreenState.Stopped } });
            }

            // Back to one of the PC's own screens: the added one goes.
            if (before.Added && !showing.Added)
            {
                _extra.Remove();
            }
        }

        var status = new PcScreenStatus { State = PcScreenState.Streaming, StreamId = showing.Id, Video = showing.Screen.Video, Extra = showing.Added, Monitor = (uint)monitors.TakeWhile(m => m != monitor).Count() + 1 };
        status.Monitors.AddRange(monitors.Select((m, i) => new PcMonitor { Number = (uint)i + 1, Name = m.Name, Width = (uint)(m.Area.Right - m.Area.Left), Height = (uint)(m.Area.Bottom - m.Area.Top), Primary = m.Primary, Scale = m.Scale }));
        _logger.LogInformation("{Phone} asked for the PC's screen: {Width}x{Height}", message.Device.Name, width, height);
        await AnswerAsync(status);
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

    private sealed class Showing(string id, PairedAppDevice phone, ShownScreen screen, bool added)
    {
        public string Id { get; } = id;

        public PairedAppDevice Phone { get; } = phone;

        public ShownScreen Screen { get; } = screen;

        public bool Added { get; } = added;

        public CancellationTokenSource Stop { get; } = new();

        public bool Running { get; set; }

        public int PointerTurn { get; set; }
    }
}
