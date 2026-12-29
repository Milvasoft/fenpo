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
    private const uint _quit = 0x0012; // WM_QUIT
    private static readonly TimeSpan _frame = TimeSpan.FromMilliseconds(16);
    private static readonly TimeSpan _answerWithin = TimeSpan.FromSeconds(3);

    private static PhonePointerService? _instance;

    private readonly PhoneChannel _channel = channel;
    private readonly ISettingsStore _settings = settings;
    private readonly PhoneControlService _control = control;
    private readonly ILogger<PhonePointerService> _logger = logger;
    private readonly PhonePointer _pointer = new();
    private readonly Lock _lock = new();
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private Thread? _thread;
    private uint _threadId;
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

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _instance = this;
        _channel.MessageReceived += (sender, message) =>
        {
            if (message.Envelope.BodyCase == Envelope.BodyOneofCase.PhoneInputState)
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

    [UnmanagedCallersOnly]
    private static unsafe nint MouseHook(int code, nint wParam, nint lParam) => code >= 0 && _instance?.OnMouse((uint)wParam, (MouseData*)lParam) == true ? 1 : CallNextHookEx(0, code, wParam, lParam);

    [UnmanagedCallersOnly]
    private static unsafe nint KeyboardHook(int code, nint wParam, nint lParam) => code >= 0 && _instance?.OnKey((uint)wParam, (KeyData*)lParam) == true ? 1 : CallNextHookEx(0, code, wParam, lParam);

    private void Apply()
    {
        var available = Available;

        if (!available)
        {
            End(tell: false, back: null);
        }

        Hook(available && _settings.Current.IsOn(AppPart.Control) ? _settings.Current.PhoneSide : PhoneSide.None);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Hook(PhoneSide side)
    {
        lock (_lock)
        {
            _side = side;

            if (side == PhoneSide.None)
            {
                if (_threadId != 0)
                {
                    PostThreadMessageW(_threadId, _quit, 0, 0);
                    _threadId = 0;
                    _thread = null;
                }

                return;
            }

            if (_thread is not null)
            {
                return;
            }

            using var ready = new ManualResetEventSlim();
            _thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "Fenpo mouse to the phone", Priority = ThreadPriority.AboveNormal };
            _thread.Start();
            ready.Wait();
        }
    }

    // Hooks run on the thread that set them, between its messages.
    private unsafe void Run(ManualResetEventSlim ready)
    {
        _threadId = GetCurrentThreadId();
        PeekMessageW(out _, 0, 0, 0, 0); // Gives the thread its queue before anyone posts to it.
        var module = GetModuleHandleW(null);
        var mouse = SetWindowsHookExW(14, &MouseHook, module, 0);
        var keyboard = SetWindowsHookExW(13, &KeyboardHook, module, 0);
        _logger.LogInformation("Watching the screen's edge for the phone: {Mouse}, {Keyboard}", mouse != 0, keyboard != 0);
        ready.Set();

        while (GetMessageW(out _, 0, 0, 0) > 0)
        {
        }

        UnhookWindowsHookEx(mouse);
        UnhookWindowsHookEx(keyboard);
        _logger.LogInformation("The screen's edge is only an edge again");
    }

    private unsafe bool OnMouse(uint what, MouseData* data)
    {
        // Moves other programs make, Fenpo's own among them, are the PC's.
        if ((data->Flags & 0x01) != 0 || _control.Active)
        {
            return false;
        }

        var (action, down) = what switch
        {
            0x0200 => (MouseAction.Move, false),
            0x0201 => (MouseAction.Left, true),
            0x0202 => (MouseAction.Left, false),
            0x0204 => (MouseAction.Right, true),
            0x0205 => (MouseAction.Right, false),
            0x0207 => (MouseAction.Middle, true),
            0x0208 => (MouseAction.Middle, false),
            0x020A => (MouseAction.Wheel, false),
            0x020E => (MouseAction.SideWheel, false),
            _ => (MouseAction.Other, false),
        };
        GetCursorPos(out var at);
        bool keep;
        double? leave;

        lock (_lock)
        {
            if (_pointer.Place == PointerPlace.OnPc && action == MouseAction.Move && NearEdge(data->X))
            {
                _screens = [.. Monitors.All().Select(m => m.Area)];
            }

            keep = _pointer.Mouse(action, down, data->X, data->Y, at.X, at.Y, (short)(data->Data >> 16) / 120f, _side, _screens, _clock.Elapsed, out leave);
        }

        if (leave is { } height)
        {
            _ = AskAsync(height);
        }

        return keep;
    }

    // Screens are listed again only when the pointer is somewhere it could leave.
    private bool NearEdge(int x) => _screens.Count == 0 || (_side == PhoneSide.Left ? x <= _screens.Min(s => s.Left) : x >= _screens.Max(s => s.Right) - 1);

    private unsafe bool OnKey(uint what, KeyData* data)
    {
        if ((data->Flags & 0x10) != 0 || _control.Active)
        {
            return false;
        }

        var key = (ushort)data->Key;
        var scan = data->Scan;
        bool keep;
        bool end;

        lock (_lock)
        {
            keep = _pointer.Key(key, what is 0x0100 or 0x0104, () => TextOf(key, scan), out end);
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
        var sent = await _channel.SendOverWifiAsync(new Envelope { PhoneInputStart = new PhoneInputStart { Edge = edge, Y = (float)height } });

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
            await _channel.SendAsync(new Envelope { PhoneInputStop = new PhoneInputStop() });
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
        }

        _logger.LogInformation("The mouse and keyboard are the phone's");
        Changed?.Invoke(this, EventArgs.Empty);
        _ = SendLoopAsync();
    }

    private async Task SendLoopAsync()
    {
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
                arrived &= await _channel.SendOverWifiAsync(new Envelope { PhoneInput = input });
            }

            // The user must never wait for a phone that is gone or stand before a locked PC without a mouse.
            if (!arrived || !_channel.WifiConnected || (sinceCheck.ElapsedMilliseconds > 500 && NativeMethods.IsLocked()))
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

            if (back is { } height && _screens.Count > 0)
            {
                var (x, y) = ScreenEdge.Back(_side, _screens, height);
                InputInjector.MoveTo(x, y);
            }
        }

        _logger.LogInformation("The mouse and keyboard are the PC's again");

        if (tell)
        {
            _ = _channel.SendAsync(new Envelope { PhoneInputStop = new PhoneInputStop() });
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Place
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseData
    {
        public int X;
        public int Y;
        public uint Data;
        public uint Flags;
        public uint Time;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyData
    {
        public uint Key;
        public uint Scan;
        public uint Flags;
        public uint Time;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Kind;
        public nint WParam;
        public nint LParam;
        public uint Time;
        public Place At;
        public uint Private;
    }

    [LibraryImport("user32", SetLastError = true)]
    private static unsafe partial nint SetWindowsHookExW(int hook, delegate* unmanaged<int, nint, nint, nint> called, nint module, uint thread);

    [LibraryImport("user32")]
    private static partial int UnhookWindowsHookEx(nint hook);

    [LibraryImport("user32")]
    private static partial nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);

    [LibraryImport("user32")]
    private static partial int GetMessageW(out Message message, nint window, uint first, uint last);

    [LibraryImport("user32")]
    private static partial int PeekMessageW(out Message message, nint window, uint first, uint last, uint remove);

    [LibraryImport("user32")]
    private static partial int PostThreadMessageW(uint thread, uint message, nint wParam, nint lParam);

    [LibraryImport("user32")]
    private static partial int GetCursorPos(out Place place);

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

    [LibraryImport("kernel32", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string? name);

    [LibraryImport("kernel32")]
    private static partial uint GetCurrentThreadId();
}
