using System.Runtime.InteropServices;
using Fenpo.App.Helpers;
using Fenpo.Core.Input;
using Fenpo.Core.Peers;
using Fenpo.Protocol.V1;
using Fenpo.Transport.Peers;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// One mouse and keyboard for several PCs (protocol/README.md, Two PCs). This PC's mouse goes on to the PC that stands
/// next over the edge of the screen, from there to the one after it and back; the keyboard goes with it, and to the
/// window that shows another PC's screen. The other way round it moves this PC's pointer for the others.
/// </summary>
/// <param name="link">Connections to the PCs.</param>
/// <param name="peers">The PCs and their row.</param>
/// <param name="phone">The phone at the edge.</param>
/// <param name="control">The iPhone's control over Bluetooth, which has hooks of its own.</param>
/// <param name="logger">Logger.</param>
public sealed partial class PeerInputService(PeerLink link, PeerService peers, PhonePointerService phone, PhoneControlService control, ILogger<PeerInputService> logger) : IHostedService
{
    private static readonly TimeSpan _frame = TimeSpan.FromMilliseconds(8);
    private static readonly TimeSpan _answerWithin = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan _lockCheck = TimeSpan.FromMilliseconds(500);
    private static readonly PhoneSide[] _sides = [PhoneSide.Left, PhoneSide.Right];

    private readonly PeerLink _link = link;
    private readonly PeerService _peers = peers;
    private readonly PhonePointerService _phone = phone;
    private readonly PhoneControlService _control = control;
    private readonly ILogger<PeerInputService> _logger = logger;
    private readonly PeerPointer _pointer = new();
    private readonly ScreenEdge[] _edges = [new(), new()];
    private readonly HeldInput _held = new();
    private readonly Lock _lock = new();
    private readonly Lock _guestLock = new();
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private InputHooks? _hooks;
    private IReadOnlyList<ScreenArea> _screens = [];

    // The PC next to this one on each side, or null.
    private string? _left;
    private string? _right;

    // The PC that has this one's mouse, or was asked to take it.
    private string? _with;
    private bool _asked;
    private bool _sending;
    private int _question;

    // The PC whose screen is in the window the user works in.
    private string? _window;

    // The PC whose mouse is here.
    private string? _guest;
    private PeerCursor? _cursor;

    /// <summary>
    /// Raised when a mouse goes over or comes back, on any thread.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets the name of the PC that has this one's mouse and keyboard now, or null.
    /// </summary>
    public string? With => _pointer.Away && _with is { } with ? NameOf(with) : null;

    /// <summary>
    /// Gets the name of the PC whose mouse is here now, or null.
    /// </summary>
    public string? Guest => _guest is { } guest ? NameOf(guest) : null;

    /// <summary>
    /// Gets or sets where a point of a picture that a PC watches is on this PC's screens.
    /// </summary>
    internal Func<string, float, float, (int X, int Y)?>? PlaceOf { get; set; }

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _hooks = new InputHooks("Fenpo mouse to other PCs", OnMouse, OnKey);
        _link.MessageReceived += OnMessage;
        _link.Changed += (_, _) => Apply();
        _peers.Changed += (_, _) => Apply();
        _phone.Changed += (_, _) => Apply();
        Apply();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        Home(tell: true, height: null);
        EndGuest(PeerEdge.Unspecified, 0, "Fenpo ends");
        _hooks?.Set(false);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Sends the keyboard to a PC whose screen is in the window the user works in.
    /// </summary>
    /// <param name="deviceId">The PC, or null when the user left the window.</param>
    public void WorkIn(string? deviceId)
    {
        string? before;

        lock (_lock)
        {
            if (_window == deviceId || (deviceId is not null && _with is not null))
            {
                return;
            }

            before = _window;
            _window = deviceId;

            if (deviceId is null)
            {
                _pointer.Return();
            }
            else
            {
                _pointer.Leave();
            }
        }

        if (before is not null)
        {
            _ = _link.SendAsync(before, new Envelope { PeerInputStop = new PeerInputStop() });
        }

        if (deviceId is not null)
        {
            _ = _link.SendAsync(deviceId, new Envelope { PeerInputStart = new PeerInputStart() });
            _ = SendLoopAsync();
        }

        Apply();
    }

    /// <summary>
    /// Gets a value indicating whether a PC has the keyboard through its window.
    /// </summary>
    /// <param name="deviceId">The PC.</param>
    /// <returns>True while it has.</returns>
    public bool WorksIn(string deviceId) => _window == deviceId;

    /// <summary>
    /// Sends the mouse in the window that shows a PC's screen.
    /// </summary>
    /// <param name="point">Where it is on the picture.</param>
    /// <param name="other">A button or a turn of the wheel there, or null.</param>
    public void Point(PcPoint point, PeerInput? other)
    {
        if (_window is not { } window)
        {
            return;
        }

        _ = _link.SendAsync(window, new Envelope { PeerInput = new PeerInput { Point = point } });

        if (other is not null)
        {
            _ = _link.SendAsync(window, new Envelope { PeerInput = other });
        }
    }

    private static PeerEdge Opposite(PhoneSide side) => side == PhoneSide.Left ? PeerEdge.Right : PeerEdge.Left;

    private string NameOf(string deviceId) => _peers.Pcs.FirstOrDefault(p => p.DeviceId == deviceId)?.Name ?? string.Empty;

    private bool Takes(string deviceId) => deviceId == _peers.Me || (_link.IsConnected(deviceId) && _link.GrantedBy(deviceId).Input);

    private void Apply()
    {
        var on = _peers.IsOn;
        var row = _peers.Row;
        var left = on && _phone.Side != PhoneSide.Left ? PcRow.Next(row, _peers.Me, PhoneSide.Left, Takes) : null;
        var right = on && _phone.Side != PhoneSide.Right ? PcRow.Next(row, _peers.Me, PhoneSide.Right, Takes) : null;
        bool lost;
        bool lostWindow;

        lock (_lock)
        {
            (_left, _right) = (left, right);
            lost = _with is { } with && !Takes(with);
            lostWindow = _window is { } window && !Takes(window);
        }

        if (lost)
        {
            Home(tell: false, height: 0.5);
        }

        if (lostWindow)
        {
            WorkIn(null);
            return;
        }

        if (_guest is { } guest && (!_link.IsConnected(guest) || _peers.Pcs.FirstOrDefault(p => p.DeviceId == guest)?.MayControl != true))
        {
            EndGuest(PeerEdge.Unspecified, 0, "Not allowed any more");
        }

        if (_hooks?.Set(left is not null || right is not null || _with is not null || _window is not null) == true)
        {
            _logger.LogInformation("The mouse can go to another PC: {Left}, {Right}", left is not null, right is not null);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private bool OnMouse(MouseEvent e)
    {
        if (_control.Active)
        {
            return false;
        }

        (string To, PhoneSide Side, double Height)? leave = null;
        bool keep;

        lock (_lock)
        {
            // In the window the mouse stays Windows': the window tells where it is.
            if (_window is not null)
            {
                return false;
            }

            switch (e.Action)
            {
                case MouseAction.Move:
                    keep = _pointer.Move(e.X - e.AtX, e.Y - e.AtY);

                    if (!keep && _with is null)
                    {
                        leave = Leaves(e);
                    }

                    break;
                case MouseAction.Wheel:
                    keep = _pointer.Wheel(0, -e.Notches);
                    break;
                case MouseAction.SideWheel:
                    keep = _pointer.Wheel(e.Notches, 0);
                    break;
                case MouseAction.Other:
                    keep = e.Extra is 1 or 2 ? _pointer.Button(PcButton.Unspecified, e.Extra, e.Down) : _pointer.Away;
                    break;
                default:
                    keep = _pointer.Button(e.Action switch { MouseAction.Left => PcButton.Left, MouseAction.Right => PcButton.Right, _ => PcButton.Middle }, 0, e.Down);
                    break;
            }

            if (leave is { } going)
            {
                (_with, _asked) = (going.To, true);
            }
        }

        if (leave is { } asked)
        {
            _ = AskAsync(asked.To, asked.Side, asked.Height);
        }

        return keep;
    }

    // Screens are listed again only when the pointer is somewhere it could leave.
    private (string To, PhoneSide Side, double Height)? Leaves(MouseEvent e)
    {
        if (_screens.Count == 0 || e.X <= _screens.Min(s => s.Left) || e.X >= _screens.Max(s => s.Right) - 1)
        {
            _screens = [.. Monitors.All().Select(m => m.Area)];
        }

        for (var i = 0; i < _sides.Length; i++)
        {
            if ((_sides[i] == PhoneSide.Left ? _left : _right) is { } next && _edges[i].Move(_sides[i], _screens, e.X, e.Y, _pointer.Dragging, _clock.Elapsed) is { } height)
            {
                return (next, _sides[i], height);
            }
        }

        return null;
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
            keep = _pointer.Key(key, scan, extended, down, out end);
        }

        if (end)
        {
            _ = Task.Run(() =>
            {
                if (_window is not null)
                {
                    WorkIn(null);
                }
                else
                {
                    Home(tell: true, height: 0.5);
                }
            });
        }

        return keep;
    }

    private async Task AskAsync(string to, PhoneSide side, double height)
    {
        var question = Interlocked.Increment(ref _question);
        var sent = await _link.SendAsync(to, new Envelope { PeerInputStart = new PeerInputStart { Edge = Opposite(side), Y = (float)height, More = PcRow.Next(_peers.Row, to, side, Takes) is not null } });

        if (sent)
        {
            await Task.Delay(_answerWithin);
        }

        lock (_lock)
        {
            if (!_asked || question != _question)
            {
                return;
            }
        }

        _logger.LogInformation("The other PC did not take the mouse (sent: {Sent})", sent);
        Home(tell: sent, height: 0.5);
    }

    private void OnMessage(object? sender, (PairedPc Pc, Envelope Envelope) message)
    {
        var (pc, envelope) = message;

        switch (envelope.BodyCase)
        {
            case Envelope.BodyOneofCase.PeerInputState:
                OnState(pc, envelope.PeerInputState);
                break;
            case Envelope.BodyOneofCase.PeerInputStart:
                BeginGuest(pc, envelope.PeerInputStart);
                break;
            case Envelope.BodyOneofCase.PeerInput:
                OnGuest(pc, envelope.PeerInput);
                break;
            case Envelope.BodyOneofCase.PeerInputStop when _guest == pc.DeviceId:
                EndGuest(PeerEdge.Unspecified, 0, null);
                break;
        }
    }

    private void OnState(PairedPc pc, PeerInputState state)
    {
        if (state.Reason.Length > 0)
        {
            _logger.LogInformation("{Name} ends the mouse: {Reason}", pc.Name, state.Reason);
        }

        string? next = null;
        var side = PhoneSide.None;

        lock (_lock)
        {
            if (_window == pc.DeviceId && !state.Active)
            {
                _ = Task.Run(() => WorkIn(null));
                return;
            }

            if (_with != pc.DeviceId)
            {
                return;
            }

            if (state.Active)
            {
                if (!_asked)
                {
                    return;
                }

                _asked = false;

                if (_pointer.Away)
                {
                    // From one PC to the next.
                    _pointer.Change();
                }
                else
                {
                    _pointer.Leave();
                    _hooks?.Hold(true);
                }
            }
            else if (!_asked && state.LeftOver != PeerEdge.Unspecified)
            {
                side = state.LeftOver == PeerEdge.Left ? PhoneSide.Left : PhoneSide.Right;
                next = PcRow.Next(_peers.Row, pc.DeviceId, side, Takes);

                if (next == _peers.Me)
                {
                    next = null;
                }

                if (next is not null)
                {
                    (_with, _asked) = (next, true);
                }
            }
        }

        if (state.Active)
        {
            _logger.LogInformation("The mouse and keyboard are at {Name}", pc.Name);
            _link.Hurry(pc.DeviceId, true);
            Changed?.Invoke(this, EventArgs.Empty);
            _ = SendLoopAsync();
        }
        else if (next is not null)
        {
            _link.Hurry(pc.DeviceId, false);
            _ = AskAsync(next, side, state.Y);
        }
        else
        {
            Home(tell: false, height: state.LeftOver == PeerEdge.Unspecified ? null : state.Y);
        }
    }

    private async Task SendLoopAsync()
    {
        lock (_lock)
        {
            if (_sending)
            {
                return;
            }

            _sending = true;
        }

        // Windows' timers are twice as slow as a mouse otherwise.
        _ = timeBeginPeriod(1);
        var sinceCheck = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            while (true)
            {
                await Task.Delay(_frame).ConfigureAwait(false);
                IReadOnlyList<PeerInput> inputs;
                string? to;

                lock (_lock)
                {
                    to = _window ?? _with;

                    if (to is null || !_pointer.Away)
                    {
                        _sending = false;
                        return;
                    }

                    // While the next PC is asked, what the mouse does belongs to nobody.
                    inputs = _asked ? [] : _pointer.Take();
                }

                var arrived = true;

                foreach (var input in inputs)
                {
                    arrived &= await _link.SendAsync(to, new Envelope { PeerInput = input }).ConfigureAwait(false);
                }

                // The user must never stand before a PC without a mouse.
                if (!arrived || (sinceCheck.Elapsed > _lockCheck && NativeMethods.IsLocked()))
                {
                    Home(tell: true, height: null);
                    WorkIn(null);
                }

                if (sinceCheck.Elapsed > _lockCheck)
                {
                    sinceCheck.Restart();
                }
            }
        }
        finally
        {
            _ = timeEndPeriod(1);
        }
    }

    private void Home(bool tell, double? height)
    {
        string with;

        lock (_lock)
        {
            if (_with is null)
            {
                return;
            }

            with = _with;
            (_with, _asked) = (null, false);
            _question++;
            var away = _pointer.Return();
            _hooks?.Hold(false);

            if (away && height is { } at && _screens.Count > 0)
            {
                var row = _peers.Row.ToList();
                var (x, y) = ScreenEdge.Back(row.IndexOf(with) < row.IndexOf(_peers.Me) ? PhoneSide.Left : PhoneSide.Right, _screens, at);
                InputInjector.MoveTo(x, y);
            }
        }

        _logger.LogInformation("The mouse and keyboard are this PC's again");
        _link.Hurry(with, false);

        if (tell)
        {
            _ = _link.SendAsync(with, new Envelope { PeerInputStop = new PeerInputStop() });
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void BeginGuest(PairedPc pc, PeerInputStart start)
    {
        var screens = Monitors.All().Select(m => m.Area).ToList();
        var refusal = !pc.MayControl ? "Not allowed"
            : NativeMethods.IsLocked() ? "Locked"
            : screens.Count == 0 ? "No screen"
            : _guest is { } guest && guest != pc.DeviceId ? "Another PC's mouse is here"
            : start.Edge != PeerEdge.Unspecified && _with is not null ? "This PC's own mouse is away"
            : null;

        if (refusal is not null)
        {
            _logger.LogInformation("{Name} wanted to bring its mouse: {Reason}", pc.Name, refusal);
            _ = _link.SendAsync(pc.DeviceId, new Envelope { PeerInputState = new PeerInputState { Reason = refusal } });
            return;
        }

        lock (_guestLock)
        {
            LetGo();
            _guest = pc.DeviceId;
            _cursor = null;

            if (start.Edge != PeerEdge.Unspecified)
            {
                _cursor = new PeerCursor(screens, start.Edge == PeerEdge.Left ? PhoneSide.Left : PhoneSide.Right, start.Y, start.More);
                InputInjector.MoveOnto(_cursor.At.X, _cursor.At.Y);
            }
        }

        _logger.LogInformation("The mouse of {Name} is here", pc.Name);
        _ = _link.SendAsync(pc.DeviceId, new Envelope { PeerInputState = new PeerInputState { Active = true } });
        _ = WatchGuestAsync(pc.DeviceId);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnGuest(PairedPc pc, PeerInput input)
    {
        (PhoneSide Side, double Height)? left = null;

        lock (_guestLock)
        {
            if (_guest != pc.DeviceId)
            {
                return;
            }

            _held.Note(input);

            switch (input.ActionCase)
            {
                case PeerInput.ActionOneofCase.Move when _cursor is { } cursor:
                    // This PC's own mouse was moved, or a program put the pointer somewhere.
                    var (x, y) = InputHooks.Cursor();

                    if (Math.Abs(x - cursor.At.X) > 2 || Math.Abs(y - cursor.At.Y) > 2)
                    {
                        cursor.Put(x, y);
                    }

                    left = cursor.Move(input.Move.Dx, input.Move.Dy, _held.Dragging, _clock.Elapsed);

                    if (left is null)
                    {
                        InputInjector.MoveOnto(cursor.At.X, cursor.At.Y);
                    }

                    break;
                case PeerInput.ActionOneofCase.Point when PlaceOf?.Invoke(pc.DeviceId, input.Point.X, input.Point.Y) is { } place:
                    InputInjector.MoveOnto(place.X, place.Y);
                    break;
                case PeerInput.ActionOneofCase.Scroll when float.IsFinite(input.Scroll.Dx) && float.IsFinite(input.Scroll.Dy):
                    InputInjector.Turn(Math.Clamp(input.Scroll.Dx, -100, 100), Math.Clamp(input.Scroll.Dy, -100, 100));
                    break;
                case PeerInput.ActionOneofCase.Button or PeerInput.ActionOneofCase.Key:
                    Press(input);
                    break;
            }
        }

        if (left is { } leaving)
        {
            EndGuest(leaving.Side == PhoneSide.Left ? PeerEdge.Left : PeerEdge.Right, (float)leaving.Height, null);
        }
    }

    private static void Press(PeerInput input)
    {
        if (input.ActionCase == PeerInput.ActionOneofCase.Key)
        {
            InputInjector.KeyAt((ushort)input.Key.ScanCode, input.Key.Extended, (ushort)input.Key.VirtualKey, input.Key.Down);
        }
        else if (input.Button.Button == PcButton.Unspecified)
        {
            InputInjector.SideButton(input.Button.Extra == 2 ? 2u : 1u, input.Button.Down);
        }
        else
        {
            InputInjector.ButtonEvent(input.Button.Button switch { PcButton.Right => InputInjector.Button.Right, PcButton.Middle => InputInjector.Button.Middle, _ => InputInjector.Button.Left }, input.Button.Down);
        }
    }

    private void LetGo()
    {
        foreach (var held in _held.LetGo())
        {
            Press(held);
        }
    }

    // A null reason: the other PC knows why.
    private void EndGuest(PeerEdge leftOver, float height, string? reason)
    {
        string? guest;

        lock (_guestLock)
        {
            guest = _guest;
            LetGo();
            _guest = null;
            _cursor = null;
        }

        if (guest is null)
        {
            return;
        }

        _logger.LogInformation("The other PC's mouse left");

        if (leftOver != PeerEdge.Unspecified || reason is not null)
        {
            _ = _link.SendAsync(guest, new Envelope { PeerInputState = new PeerInputState { LeftOver = leftOver, Y = height, Reason = reason ?? string.Empty } });
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    // The sign-in screen takes nothing from programs: the mouse goes back to its own PC.
    private async Task WatchGuestAsync(string guest)
    {
        while (_guest == guest)
        {
            await Task.Delay(_lockCheck);

            if (_guest == guest && NativeMethods.IsLocked())
            {
                EndGuest(PeerEdge.Unspecified, 0, "Locked");
            }
        }
    }

    [LibraryImport("winmm")]
    private static partial uint timeBeginPeriod(uint milliseconds);

    [LibraryImport("winmm")]
    private static partial uint timeEndPeriod(uint milliseconds);
}
