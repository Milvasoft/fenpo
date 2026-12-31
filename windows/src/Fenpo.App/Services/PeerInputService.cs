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
/// where it leaves the screens, from there to the one after it and back; the keyboard goes with it, and to the
/// window that shows another PC's screen. The other way round it moves this PC's pointer for the others.
/// </summary>
/// <param name="link">Connections to the PCs.</param>
/// <param name="peers">The PCs.</param>
/// <param name="layout">Where they stand.</param>
/// <param name="control">The iPhone's control over Bluetooth, which has hooks of its own.</param>
/// <param name="logger">Logger.</param>
public sealed partial class PeerInputService(PeerLink link, PeerService peers, DeviceLayoutService layout, PhoneControlService control, ILogger<PeerInputService> logger) : IHostedService
{
    private static readonly TimeSpan _frame = TimeSpan.FromMilliseconds(8);
    private static readonly TimeSpan _answerWithin = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan _lockCheck = TimeSpan.FromMilliseconds(500);

    private readonly PeerLink _link = link;
    private readonly PeerService _peers = peers;
    private readonly DeviceLayoutService _layout = layout;
    private readonly PhoneControlService _control = control;
    private readonly ILogger<PeerInputService> _logger = logger;
    private readonly PeerPointer _pointer = new();
    private readonly ScreenEdge _edge = new();
    private readonly HeldInput _held = new();
    private readonly Lock _lock = new();
    private readonly Lock _guestLock = new();
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private InputHooks? _hooks;

    // The PC that has this one's mouse, or was asked to take it, and where the mouse left this one.
    private string? _with;
    private ScreenExit? _exit;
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
        _layout.Changed += (_, _) => Apply();
        Apply();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        Home(tell: true, back: null);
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

    /// <summary>
    /// Sends the mouse to a PC without the edge, from a button.
    /// </summary>
    /// <param name="deviceId">The PC.</param>
    /// <returns>A task.</returns>
    public Task GoAsync(string deviceId)
    {
        ScreenExit? exit;

        lock (_lock)
        {
            exit = _layout.Now.ToPcs.FirstOrDefault(e => e.To == deviceId);

            if (exit is null || _with is not null || _window is not null)
            {
                return Task.CompletedTask;
            }

            (_with, _asked, _exit) = (deviceId, true, exit);
        }

        return AskAsync(deviceId, exit.Side, 0.5);
    }

    private static PeerEdge EdgeOf(ScreenSide side) => side switch
    {
        ScreenSide.Left => PeerEdge.Left,
        ScreenSide.Right => PeerEdge.Right,
        ScreenSide.Top => PeerEdge.Top,
        ScreenSide.Bottom => PeerEdge.Bottom,
        _ => PeerEdge.Unspecified,
    };

    private static ScreenSide SideOf(PeerEdge edge) => edge switch
    {
        PeerEdge.Left => ScreenSide.Left,
        PeerEdge.Right => ScreenSide.Right,
        PeerEdge.Top => ScreenSide.Top,
        PeerEdge.Bottom => ScreenSide.Bottom,
        _ => ScreenSide.None,
    };

    // Where the other PC's mouse may leave this one. A PC from before the exits only says whether something stands past it.
    private static IReadOnlyList<PeerWay> WaysOf(PeerInputStart start)
    {
        var home = SideOf(start.Edge);

        return start.Exits.Count > 0
            ? [.. start.Exits.Take(32).Where(e => float.IsFinite(e.From) && float.IsFinite(e.To)).Select(e => new PeerWay(SideOf(e.Edge), e.From, e.To))]
            : start.More ? [new PeerWay(home, 0, 1), new PeerWay(ScreenEdge.Opposite(home), 0, 1)] : [new PeerWay(home, 0, 1)];
    }

    private string NameOf(string deviceId) => _peers.Pcs.FirstOrDefault(p => p.DeviceId == deviceId)?.Name ?? string.Empty;

    private bool Takes(string deviceId) => _link.IsConnected(deviceId) && _link.GrantedBy(deviceId).Input;

    private void Apply()
    {
        var ways = _peers.IsOn ? _layout.Now.ToPcs.Count : 0;
        bool lost;
        bool lostWindow;

        lock (_lock)
        {
            lost = _with is { } with && !Takes(with);
            lostWindow = _window is { } window && !Takes(window);
        }

        if (lost)
        {
            Home(tell: false, back: _exit?.Middle());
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

        if (_hooks?.Set(ways > 0 || _with is not null || _window is not null) == true)
        {
            _logger.LogInformation("The mouse can go to other PCs: {Count}", ways);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private bool OnMouse(MouseEvent e)
    {
        if (_control.Active)
        {
            return false;
        }

        if (e.Action == MouseAction.Move && !_pointer.Away)
        {
            _layout.Follow(e.X, e.Y);
        }

        EdgeCrossing? leaves = null;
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
                        var now = _layout.Now;
                        leaves = _edge.Move(_peers.IsOn ? now.ToPcs : [], now.Layout.Screens, e.AtX, e.AtY, e.X, e.Y, _pointer.Dragging, _clock.Elapsed);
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

            if (leaves is not null)
            {
                (_with, _asked, _exit) = (leaves.Exit.To, true, leaves.Exit);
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
                    Home(tell: true, back: _exit?.Middle());
                }
            });
        }

        return keep;
    }

    private async Task AskAsync(string to, ScreenSide side, double at)
    {
        var question = Interlocked.Increment(ref _question);
        var home = EdgeOf(ScreenEdge.Opposite(side));
        var exits = _layout.ExitsOf(to);
        var start = new PeerInputStart { Edge = home, Y = (float)at, More = exits.Any(e => e.Side == side) };
        start.Exits.AddRange(exits.Select(e =>
        {
            var (first, last) = e.From.Along(e.Side);
            return new PeerExit { Edge = EdgeOf(e.Side), From = (e.Start - first) / (float)(last - first), To = (e.End - first) / (float)(last - first) };
        }));

        // There is always a way back.
        if (start.Exits.All(e => e.Edge != home))
        {
            start.Exits.Add(new PeerExit { Edge = home, To = 1 });
        }

        var sent = await _link.SendAsync(to, new Envelope { PeerInputStart = start });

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
        Home(tell: sent, back: _exit?.Middle());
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
        var side = SideOf(state.LeftOver);
        var at = 0.5;
        (int X, int Y)? back = null;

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
            else if (!_asked && side != ScreenSide.None)
            {
                back = _exit?.Middle();

                if (_layout.Now.Layout.Find(pc.DeviceId) is { } place)
                {
                    var (first, last) = place.Area.Along(side);
                    var along = first + (int)((float.IsFinite(state.Y) ? Math.Clamp(state.Y, 0, 1) : 0.5f) * (last - first));

                    if (DeviceLayout.Nearest(_layout.ExitsOf(pc.DeviceId), side, along) is { } exit)
                    {
                        along = Math.Clamp(along, exit.Start, exit.End - 1);

                        if (exit.To == _peers.Me)
                        {
                            back = exit.Target.Inside(ScreenEdge.Opposite(side), along);
                        }
                        else
                        {
                            (next, at) = (exit.To, exit.At(along));
                            (_with, _asked) = (next, true);
                        }
                    }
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
            _ = AskAsync(next, side, at);
        }
        else
        {
            Home(tell: false, back);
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
                    Home(tell: true, back: null);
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

    private void Home(bool tell, (int X, int Y)? back)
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

            if (away && back is { } place)
            {
                InputInjector.MoveTo(place.X, place.Y);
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
                _cursor = new PeerCursor(screens, SideOf(start.Edge), start.Y, WaysOf(start));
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
        (ScreenSide Side, double At)? left = null;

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
            EndGuest(EdgeOf(leaving.Side), (float)leaving.At, null);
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
