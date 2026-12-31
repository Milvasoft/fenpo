using System.ComponentModel;
using System.Diagnostics;
using Fenpo.App.Helpers;
using Fenpo.Core.Channel;
using Fenpo.Core.Input;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// The phone as a game controller (protocol/README.md, DECISIONS #81): with the driver games see an Xbox 360 controller,
/// without it the controller presses keys and moves the mouse. Only while the user allows input from the phone.
/// </summary>
/// <param name="channel">Channel to the phone.</param>
/// <param name="settings">Settings.</param>
/// <param name="identity">What the PC says about itself.</param>
/// <param name="permission">Asks about the screen; the controller must not answer.</param>
/// <param name="logger">Logger.</param>
public sealed class PadService(PhoneChannel channel, ISettingsStore settings, PcIdentity identity, ScreenPermission permission, ILogger<PadService> logger) : IHostedService
{
    // Nothing for this long while something is held: the phone is gone, and a car would drive on for ever.
    private static readonly TimeSpan _silence = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan _rumbleAgain = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan _rumbleBetween = TimeSpan.FromMilliseconds(34);

    private readonly PhoneChannel _channel = channel;
    private readonly ISettingsStore _settings = settings;
    private readonly PcIdentity _identity = identity;
    private readonly ScreenPermission _permission = permission;
    private readonly ILogger<PadService> _logger = logger;
    private readonly Lock _lock = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private CancellationTokenSource? _open;
    private string? _phone;
    private ControllerBus? _controller;
    private PadKeys? _keys;
    private PadState _state = new();
    private TimeSpan _heard;
    private float _moveX;
    private float _moveY;
    private (float Strong, float Weak) _rumble;

    /// <summary>
    /// Raised from any thread when a controller comes or goes.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets how the phone plays now; <see cref="PadMode.Unspecified"/> while it does not.
    /// </summary>
    public PadMode Mode { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the driver for a real controller is there.
    /// </summary>
    public static bool HasDriver => ControllerBus.IsInstalled;

    private static bool Allowed(AppSettings settings) => settings.PcInputEnabled && settings.IsOn(AppPart.Control);

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _identity.PadAllowed = Allowed(_settings.Current);
        _settings.Changed += OnSettingsChanged;
        _channel.MessageReceived += (sender, message) => OnMessage(message);
        _channel.Changed += (sender, e) =>
        {
            if (Mode != PadMode.Unspecified && _phone is { } phone && !_channel.IsOnWifi(phone))
            {
                Close();
            }
        };
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _settings.Changed -= OnSettingsChanged;
        Close();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Ends it from the PC.
    /// </summary>
    /// <returns>A task.</returns>
    public Task StopPlayingAsync() => EndAsync(PadResult.Closed);

    private void OnSettingsChanged(object? sender, AppSettings current)
    {
        if (Allowed(current) == _identity.PadAllowed)
        {
            return;
        }

        _identity.PadAllowed = Allowed(current);
        _ = _channel.SendToEveryAsync(Capability.Notes, new Envelope { Hello = PcHello.Create(_identity) });

        if (!_identity.PadAllowed)
        {
            _ = EndAsync(PadResult.NotAllowed);
        }
    }

    private void OnMessage(ChannelMessage message)
    {
        switch (message.Envelope.BodyCase)
        {
            case Envelope.BodyOneofCase.PadState when message.Device.DeviceId == _phone:
                Take(message.Envelope.PadState);
                break;
            case Envelope.BodyOneofCase.PadOpen:
                _ = Task.Run(() => OpenAsync(message));
                break;
            case Envelope.BodyOneofCase.PadClose:
                if (message.Device.DeviceId == _phone)
                {
                    Close();
                }

                _ = _channel.ReplyAsync(message, new Envelope { PadStatus = new PadStatus { Result = PadResult.Closed } });
                break;
        }
    }

    private async Task OpenAsync(ChannelMessage message)
    {
        try
        {
            // The one who asks last plays; the other phone sees that its controller closed.
            if (_phone is { } before && before != message.Device.DeviceId && Allowed(_settings.Current))
            {
                await EndAsync(PadResult.Closed);
            }

            var status = Allowed(_settings.Current) ? Open(message.Device.DeviceId, message.Envelope.PadOpen.Wanted) : new PadStatus { Result = PadResult.NotAllowed };
            _logger.LogInformation("{Phone} opens a controller: {Result} {Mode} {Number}", message.Device.Name, status.Result, status.Mode, status.Number);
            await _channel.ReplyAsync(message, new Envelope { PadStatus = status });
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Opening the controller failed");
        }
    }

    private PadStatus Open(string phone, PadMode wanted)
    {
        Close();
        var status = new PadStatus { Result = PadResult.Open, Mode = PadMode.Keys, ControllerMissing = !ControllerBus.IsInstalled };
        ControllerBus? controller = null;

        if (wanted != PadMode.Keys && !_settings.Current.PadAsKeys && !status.ControllerMissing)
        {
            try
            {
                controller = ControllerBus.Plug();
                status.Mode = PadMode.Controller;
                status.Number = controller.Player();
            }
            catch (Win32Exception exception)
            {
                // Keys still work; the phone sees which one it got.
                _logger.LogWarning("The controller could not be plugged in: {Reason}", exception.Message);
                status.Reason = exception.Message;
            }
        }

        var open = new CancellationTokenSource();

        lock (_lock)
        {
            _controller = controller;
            _keys = controller is null ? new PadKeys(_settings.Current.PadKeys) : null;
            _state = new PadState();
            _heard = _clock.Elapsed;
            _rumble = default;
            _open = open;
            _phone = phone;
            Mode = status.Mode;
        }

        if (controller is not null)
        {
            controller.Shaken += (strong, weak) => _rumble = (strong, weak);
        }

        _ = Task.Run(() => FollowAsync(open.Token));
        Changed?.Invoke(this, EventArgs.Empty);
        return status;
    }

    private void Take(PadState state)
    {
        lock (_lock)
        {
            if (_open is null)
            {
                return;
            }

            _heard = _clock.Elapsed;

            // As keys it could press Allow. Everything is let go meanwhile.
            Apply(_permission.IsAsking && _keys is not null ? new PadState() : state);
        }
    }

    // Under the lock.
    private void Apply(PadState state)
    {
        _state = state;

        try
        {
            _controller?.Send(PadReport.From(state));
        }
        catch (Win32Exception exception)
        {
            _logger.LogWarning("The controller's driver went away: {Reason}", exception.Message);
            _ = Task.Run(() => EndAsync(PadResult.Failed));
        }

        if (_keys is not null)
        {
            Press(_keys.Take(state));
        }
    }

    private static void Press(IReadOnlyList<(int Key, bool Down)> changes)
    {
        foreach (var (key, down) in changes)
        {
            switch (key)
            {
                case PadKeys.MouseLeft:
                    InputInjector.ButtonEvent(InputInjector.Button.Left, down);
                    break;
                case PadKeys.MouseRight:
                    InputInjector.ButtonEvent(InputInjector.Button.Right, down);
                    break;
                case PadKeys.MouseMiddle:
                    InputInjector.ButtonEvent(InputInjector.Button.Middle, down);
                    break;
                default:
                    InputInjector.Key((ushort)key, down);
                    break;
            }
        }
    }

    // While it is open: moves the pointer with the right stick, lets go of what a silent phone held, and tells the phone
    // how hard the game shakes it.
    private async Task FollowAsync(CancellationToken cancellationToken)
    {
        var phone = _phone ?? string.Empty;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(8));
        var last = _clock.Elapsed;
        var told = (Strong: 0f, Weak: 0f);
        var toldAt = TimeSpan.Zero;

        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                var now = _clock.Elapsed;

                lock (_lock)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }

                    if (now - _heard > _silence && PadReport.IsHeld(_state))
                    {
                        _logger.LogInformation("The phone's controller went silent: everything let go");
                        Apply(new PadState());
                    }

                    if (_keys is not null)
                    {
                        MovePointer((float)Math.Min(0.1, (now - last).TotalSeconds));
                    }
                }

                last = now;
                var rumble = _rumble;

                if (now - toldAt >= (rumble == told ? _rumbleAgain : _rumbleBetween) && (rumble != told || rumble != default))
                {
                    told = rumble;
                    toldAt = now;
                    await _channel.SendOverWifiToAsync(phone, new Envelope { PadRumble = new PadRumble { Strong = rumble.Strong, Weak = rumble.Weak } }, cancellationToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Closed.
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Following the controller failed");
        }
    }

    // Under the lock. Parts of a pixel add up, so that aiming slowly works.
    private void MovePointer(float seconds)
    {
        var (x, y) = PadKeys.Pointer(_state);
        _moveX += x * seconds;
        _moveY += y * seconds;
        var (dx, dy) = ((int)_moveX, (int)_moveY);

        if (dx != 0 || dy != 0)
        {
            _moveX -= dx;
            _moveY -= dy;
            InputInjector.Move(dx, dy);
        }
    }

    private async Task EndAsync(PadResult result)
    {
        if (_phone is { } phone && Close())
        {
            await _channel.SendToAsync(phone, new Envelope { PadStatus = new PadStatus { Result = result } });
        }
    }

    private bool Close()
    {
        ControllerBus? controller;

        lock (_lock)
        {
            if (_open is null)
            {
                return false;
            }

            _open.Cancel();
            _open = null;
            _phone = null;

            if (_keys is not null)
            {
                Press(_keys.LetGo());
            }

            controller = _controller;
            _controller = null;
            _keys = null;
            Mode = PadMode.Unspecified;
        }

        controller?.Dispose();
        _logger.LogInformation("The phone's controller closed");
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }
}
