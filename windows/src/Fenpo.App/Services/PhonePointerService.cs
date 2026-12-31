using System.Runtime.InteropServices;
using Fenpo.App.Helpers;
using Fenpo.Core.Input;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// Lets the PC's mouse go on to an Android phone over the edge of the screen, with the keyboard
/// (protocol/README.md, The PC's mouse and keyboard on the phone). What goes where is decided in
/// <see cref="PhonePointer"/>; this holds Windows' hooks, and only while such a phone is connected and the user picked a side.
/// </summary>
/// <param name="channel">Channel to the phone.</param>
/// <param name="settings">Settings.</param>
/// <param name="control">The iPhone's control over Bluetooth, which has hooks of its own.</param>
/// <param name="logger">Logger.</param>
public sealed partial class PhonePointerService(PhoneChannel channel, ISettingsStore settings, PhoneControlService control, ILogger<PhonePointerService> logger) : IHostedService
{
    private static readonly TimeSpan _frame = TimeSpan.FromMilliseconds(16);
    private static readonly TimeSpan _answerWithin = TimeSpan.FromSeconds(3);

    private readonly PhoneChannel _channel = channel;
    private string? _phone;
    private readonly ISettingsStore _settings = settings;
    private readonly PhoneControlService _control = control;
    private readonly ILogger<PhonePointerService> _logger = logger;
    private readonly PhonePointer _pointer = new();
    private readonly Lock _lock = new();
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private InputHooks? _hooks;
    private PhoneSide _side;
    private IReadOnlyList<ScreenArea> _screens = [];

    /// <summary>
    /// Raised when the mouse goes to the phone or comes back.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets a value indicating whether the mouse and keyboard are the phone's now.
    /// </summary>
    public bool Active => _pointer.Place == PointerPlace.OnPhone;

    /// <summary>
    /// Gets a value indicating whether the phone can take them.
    /// </summary>
    public bool Available => _channel.IsConnected && _channel.Supports(Capability.PhoneInput);

    /// <summary>
    /// Gets the side of the screens that leads to the phone now.
    /// </summary>
    public PhoneSide Side => _side;

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _hooks = new InputHooks("Fenpo mouse to the phone", OnMouse, OnKey);
        _channel.MessageReceived += (sender, message) =>
        {
            if (message.Envelope.BodyCase == Envelope.BodyOneofCase.PhoneInputState && message.Device.DeviceId == _phone)
            {
                OnState(message.Envelope.PhoneInputState);
            }
        };
        _channel.Changed += (sender, e) => Apply();
        _settings.Changed += (sender, e) => Apply();
        Apply();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        End(tell: true, back: null);
        Hook(PhoneSide.None);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Sends the mouse to the phone without the edge, from a button.
    /// </summary>
    /// <returns>A task.</returns>
    public Task GoAsync()
    {
        if (!Available || _side == PhoneSide.None)
        {
            return Task.CompletedTask;
        }

        lock (_lock)
        {
            _screens = [.. Monitors.All().Select(m => m.Area)];
            var edge = _side == PhoneSide.Left ? _screens.MinBy(s => s.Left) : _screens.MaxBy(s => s.Right);
            var y = (edge.Top + edge.Bottom) / 2;
            _pointer.Mouse(MouseAction.Move, false, _side == PhoneSide.Left ? edge.Left - 1000 : edge.Right + 1000, y, 0, 0, 0, _side, _screens, _clock.Elapsed, out _);
        }

        return AskAsync(0.5);
    }

    private void Apply()
    {
        var available = Available;

        // While they are on a phone, that one counts, not the one the pages show.
        if (Active ? _phone is not { } phone || !_channel.IsOnWifi(phone) || !_channel.Supports(phone, Capability.PhoneInput) : !available)
        {
            End(tell: false, back: null);
        }

        Hook((available || Active) && _settings.Current.IsOn(AppPart.Control) ? _settings.Current.PhoneSide : PhoneSide.None);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Hook(PhoneSide side)
    {
        _side = side;

        if (_hooks?.Set(side != PhoneSide.None) == true)
        {
            _logger.LogInformation("Watching the screen's edge for the phone: {Side}", side);
        }
    }

    private bool OnMouse(MouseEvent e)
    {
        if (_control.Active)
        {
            return false;
        }

        bool keep;
        double? leave;

        lock (_lock)
        {
            if (_pointer.Place == PointerPlace.OnPc && e.Action == MouseAction.Move && NearEdge(e.X))
            {
                _screens = [.. Monitors.All().Select(m => m.Area)];
            }

            keep = _pointer.Mouse(e.Action, e.Down && e.Action != MouseAction.Other, e.X, e.Y, e.AtX, e.AtY, e.Notches, _side, _screens, _clock.Elapsed, out leave);
        }

        if (leave is { } height)
        {
            _ = AskAsync(height);
        }

        return keep;
    }

    // Screens are listed again only when the pointer is somewhere it could leave.
    private bool NearEdge(int x) => _screens.Count == 0 || (_side == PhoneSide.Left ? x <= _screens.Min(s => s.Left) : x >= _screens.Max(s => s.Right) - 1);

    private bool OnKey(ushort key, uint scan, bool extended, bool down)
    {
        if (_control.Active)
        {
            return false;
        }

        bool keep;
        bool end;

        lock (_lock)
        {
            keep = _pointer.Key(key, down, () => TextOf(key, scan), out end);
        }

        if (end)
        {
            _ = Task.Run(() => End(tell: true, back: 0.5));
        }

        return keep;
    }

    private unsafe string TextOf(ushort key, uint scan)
    {
        var state = stackalloc byte[256];
        state[0x10] = (byte)(_pointer.Shift ? 0x80 : 0);
        state[0x11] = state[0x12] = (byte)(_pointer.AltGr ? 0x80 : 0);
        state[0x14] = (byte)(GetKeyState(0x14) & 1);
        state[0x90] = (byte)(GetKeyState(0x90) & 1);
        var text = stackalloc char[8];

        // 4: a key that only prepares an accent leaves nothing behind in Windows.
        var length = ToUnicodeEx(key, scan, state, text, 8, 4, GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), 0)));
        return length > 0 ? new string(text, 0, length) : string.Empty;
    }

    private async Task AskAsync(double height)
    {
        var edge = _side == PhoneSide.Left ? PhoneEdge.Right : PhoneEdge.Left;

        if (_channel.Phone?.DeviceId is not { } phone)
        {
            End(tell: false, back: null);
            return;
        }

        _phone = phone;
        var sent = await _channel.SendOverWifiToAsync(phone, new Envelope { PhoneInputStart = new PhoneInputStart { Edge = edge, Y = (float)height } });

        if (sent)
        {
            await Task.Delay(_answerWithin);
        }

        lock (_lock)
        {
            if (_pointer.Place != PointerPlace.Asked)
            {
                return;
            }

            _pointer.End();
        }

        _logger.LogInformation("The phone did not take the mouse (sent: {Sent})", sent);

        if (sent)
        {
            await _channel.SendToAsync(phone, new Envelope { PhoneInputStop = new PhoneInputStop() });
        }
    }

    private void OnState(PhoneInputState state)
    {
        if (!state.Active)
        {
            if (state.Reason.Length > 0)
            {
                _logger.LogInformation("The phone gives the mouse back: {Reason}", state.Reason);
            }

            End(tell: false, back: state.LeftOverEdge ? state.Y : null);
            return;
        }

        lock (_lock)
        {
            if (!_pointer.Begin())
            {
                return;
            }

            _hooks?.Hold(true);
        }

        _logger.LogInformation("The mouse and keyboard are the phone's");
        Changed?.Invoke(this, EventArgs.Empty);
        _ = SendLoopAsync();
    }

    private async Task SendLoopAsync()
    {
        var phone = _phone ?? string.Empty;
        var sinceCheck = System.Diagnostics.Stopwatch.StartNew();

        while (Active)
        {
            await Task.Delay(_frame);
            IReadOnlyList<PhoneInput> inputs;

            lock (_lock)
            {
                inputs = _pointer.Take();
            }

            var arrived = true;

            foreach (var input in inputs)
            {
                arrived &= await _channel.SendOverWifiToAsync(phone, new Envelope { PhoneInput = input });
            }

            // The user must never wait for a phone that is gone or stand before a locked PC without a mouse.
            if (!arrived || !_channel.IsOnWifi(phone) || (sinceCheck.ElapsedMilliseconds > 500 && NativeMethods.IsLocked()))
            {
                End(tell: true, back: null);
                return;
            }

            if (sinceCheck.ElapsedMilliseconds > 500)
            {
                sinceCheck.Restart();
            }
        }
    }

    private void End(bool tell, double? back)
    {
        lock (_lock)
        {
            if (!_pointer.End())
            {
                return;
            }

            _hooks?.Hold(false);

            if (back is { } height && _screens.Count > 0)
            {
                var (x, y) = ScreenEdge.Back(_side, _screens, height);
                InputInjector.MoveTo(x, y);
            }
        }

        _logger.LogInformation("The mouse and keyboard are the PC's again");

        if (tell && _phone is { } phone)
        {
            _ = _channel.SendToAsync(phone, new Envelope { PhoneInputStop = new PhoneInputStop() });
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    [LibraryImport("user32")]
    private static partial short GetKeyState(int key);

    [LibraryImport("user32")]
    private static partial nint GetKeyboardLayout(uint thread);

    [LibraryImport("user32")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32")]
    private static partial uint GetWindowThreadProcessId(nint window, nint process);

    [LibraryImport("user32")]
    private static unsafe partial int ToUnicodeEx(uint key, uint scan, byte* state, char* text, int size, uint flags, nint layout);
}
