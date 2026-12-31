using System.Runtime.InteropServices;
using Fenpo.App.Helpers;
using Fenpo.Core.Input;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// Lets the PC's mouse go on to an Android phone over the edge of the screen, with the keyboard
/// (protocol/README.md, The PC's mouse and keyboard on the phone). What goes where is decided in
/// <see cref="PhonePointer"/>; this holds Windows' hooks, and only while such a phone is connected and has a place beside
/// the screens. The mouse goes to the phone that lies where it leaves.
/// </summary>
/// <param name="channel">Channel to the phone.</param>
/// <param name="layout">Where the phones lie.</param>
/// <param name="control">The iPhone's control over Bluetooth, which has hooks of its own.</param>
/// <param name="logger">Logger.</param>
public sealed partial class PhonePointerService(PhoneChannel channel, DeviceLayoutService layout, PhoneControlService control, ILogger<PhonePointerService> logger) : IHostedService
{
    private static readonly TimeSpan _frame = TimeSpan.FromMilliseconds(16);
    private static readonly TimeSpan _answerWithin = TimeSpan.FromSeconds(3);

    private readonly PhoneChannel _channel = channel;
    private readonly DeviceLayoutService _layout = layout;
    private readonly PhoneControlService _control = control;
    private readonly ILogger<PhonePointerService> _logger = logger;
    private readonly PhonePointer _pointer = new();
    private readonly Lock _lock = new();
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private InputHooks? _hooks;

    // The phone that has the mouse or was asked last, and where the mouse left for it.
    private string? _phone;
    private ScreenExit? _exit;
    private int _question;

    /// <summary>
    /// Raised when the mouse goes to the phone or comes back.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets a value indicating whether the mouse and keyboard are the phone's now.
    /// </summary>
    public bool Active => _pointer.Place == PointerPlace.OnPhone;

    /// <summary>
    /// Gets the name of the phone that has them now, or null.
    /// </summary>
    public string? With => Active && _phone is { } phone ? _channel.NameOf(phone) : null;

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
        _layout.Changed += (sender, e) => Apply();
        Apply();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        End(tell: true, back: null);
        _hooks?.Set(false);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Sends the mouse to a phone without the edge, from a button.
    /// </summary>
    /// <param name="deviceId">The phone.</param>
    /// <returns>A task.</returns>
    public Task GoAsync(string deviceId)
    {
        if (_layout.Now.ToPhones.FirstOrDefault(e => e.To == deviceId) is not { } exit)
        {
            return Task.CompletedTask;
        }

        lock (_lock)
        {
            if (!_pointer.Ask())
            {
                return Task.CompletedTask;
            }

            (_phone, _exit) = (deviceId, exit);
        }

        return AskAsync(deviceId, exit.Side, 0.5);
    }

    private void Apply()
    {
        if (_pointer.Place != PointerPlace.OnPc && _phone is { } phone && !(_channel.IsOnWifi(phone) && _channel.Supports(phone, Capability.PhoneInput)))
        {
            End(tell: false, back: null);
        }

        if (_hooks?.Set(Active || _layout.Now.ToPhones.Count > 0) == true)
        {
            _logger.LogInformation("Watching the screens' edges for phones: {Count}", _layout.Now.ToPhones.Count);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private bool OnMouse(MouseEvent e)
    {
        if (_control.Active)
        {
            return false;
        }

        if (e.Action == MouseAction.Move && !Active)
        {
            _layout.Follow(e.X, e.Y);
        }

        bool keep;
        EdgeCrossing? leaves;

        lock (_lock)
        {
            var now = _layout.Now;
            keep = _pointer.Mouse(e.Action, e.Down && e.Action != MouseAction.Other, e.X, e.Y, e.AtX, e.AtY, e.Notches, now.ToPhones, now.Layout.Screens, _clock.Elapsed, out leaves);

            if (leaves is not null)
            {
                (_phone, _exit) = (leaves.Exit.To, leaves.Exit);
            }
        }

        if (leaves is not null)
        {
            _ = AskAsync(leaves.Exit.To, leaves.Exit.Side, leaves.At);
        }

        return keep;
    }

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
            _ = Task.Run(() => End(tell: true, back: _exit?.Middle()));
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

    private async Task AskAsync(string phone, ScreenSide side, double at)
    {
        var question = Interlocked.Increment(ref _question);
        var edge = side switch
        {
            ScreenSide.Left => PhoneEdge.Right,
            ScreenSide.Right => PhoneEdge.Left,
            ScreenSide.Top => PhoneEdge.Bottom,
            _ => PhoneEdge.Top,
        };
        var sent = await _channel.SendOverWifiToAsync(phone, new Envelope { PhoneInputStart = new PhoneInputStart { Edge = edge, Y = (float)at } });

        if (sent)
        {
            await Task.Delay(_answerWithin);
        }

        lock (_lock)
        {
            if (_pointer.Place != PointerPlace.Asked || question != _question)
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

            End(tell: false, back: state.LeftOverEdge ? _exit?.Back(state.Y) : null);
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

    private void End(bool tell, (int X, int Y)? back)
    {
        lock (_lock)
        {
            if (!_pointer.End())
            {
                return;
            }

            _hooks?.Hold(false);

            if (back is { } place)
            {
                InputInjector.MoveTo(place.X, place.Y);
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
