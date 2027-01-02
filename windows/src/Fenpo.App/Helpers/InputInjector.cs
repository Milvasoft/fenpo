using System.Runtime.InteropServices;

namespace Fenpo.App.Helpers;

/// <summary>
/// Puts pointer, wheel and keyboard input into the current Windows session (SendInput). Relative moves get Windows'
/// own pointer acceleration; text goes as Unicode, whatever the keyboard layout. Windows keeps it out of elevated
/// windows and the secure desktop, unless it goes <see cref="Through"/> the system helper.
/// </summary>
internal static partial class InputInjector
{
    /// <summary>
    /// What Windows counts one notch of a wheel as.
    /// </summary>
    public const int WheelNotch = 120;

    private const uint _mouse = 0;
    private const uint _keyboard = 1;
    private const uint _move = 0x0001;
    private const uint _wheel = 0x0800;
    private const uint _horizontalWheel = 0x1000;
    private const uint _extendedKey = 0x0001;
    private const uint _keyUp = 0x0002;
    private const uint _unicode = 0x0004;

    // Keys that need the extended flag to reach the arrow/navigation block rather than the number pad.
    private static readonly HashSet<ushort> _extended = [0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x5B, 0x5C];

    [ThreadStatic]
    private static SystemWay? _way;

    /// <summary>
    /// Sends what this thread puts in through the system helper until the result is disposed.
    /// </summary>
    /// <param name="way">Connection to the helper; null for the usual way.</param>
    /// <returns>Ends it.</returns>
    public static Passage Through(SystemWay? way)
    {
        _way = way;
        return default;
    }

    /// <summary>
    /// Mouse buttons.
    /// </summary>
    public enum Button
    {
        /// <summary>Left.</summary>
        Left,

        /// <summary>Right.</summary>
        Right,

        /// <summary>Middle.</summary>
        Middle,
    }

    /// <summary>
    /// Moves the pointer by whole pixels.
    /// </summary>
    /// <param name="dx">Right.</param>
    /// <param name="dy">Down.</param>
    public static void Move(int dx, int dy) => Send(Mouse(dx, dy, 0, _move));

    /// <summary>
    /// Puts the pointer on a place.
    /// </summary>
    /// <param name="x">Left, in pixels of all screens together.</param>
    /// <param name="y">Top.</param>
    public static void MoveTo(int x, int y)
    {
        if (_way?.MoveTo(x, y) != true)
        {
            _ = SetCursorPos(x, y);
        }
    }

    /// <summary>
    /// Moves the pointer to a place the way a mouse does: programs and the screen saver notice.
    /// </summary>
    /// <param name="x">Left, in pixels of all screens together.</param>
    /// <param name="y">Top.</param>
    public static void MoveOnto(int x, int y)
    {
        // SM_XVIRTUALSCREEN and the three after it. MOVE | VIRTUALDESK | ABSOLUTE counts 65536 over all screens.
        var (left, top, width, height) = (GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));

        if (width > 0 && height > 0)
        {
            Send(Mouse((int)((((x - left) * 65536L) + (width / 2)) / width), (int)((((y - top) * 65536L) + (height / 2)) / height), 0, _move | 0x4000 | 0x8000));
        }
    }

    /// <summary>
    /// Turns the wheel, also by parts of a notch.
    /// </summary>
    /// <param name="notchesRight">Positive scrolls the content right.</param>
    /// <param name="notchesDown">Positive scrolls the content down.</param>
    public static void Turn(float notchesRight, float notchesDown) => Wheel((int)MathF.Round(notchesDown * WheelNotch), (int)MathF.Round(notchesRight * WheelNotch));

    /// <summary>
    /// Presses or releases a button at the mouse's side.
    /// </summary>
    /// <param name="number">1 or 2.</param>
    /// <param name="down">True to press.</param>
    public static void SideButton(uint number, bool down) => Send(Mouse(0, 0, number, down ? 0x0080u : 0x0100u));

    /// <summary>
    /// Presses or releases a key by its place on the keyboard; this PC's layout decides what it writes.
    /// </summary>
    /// <param name="scan">Its place; 0 for a key without one.</param>
    /// <param name="extended">Whether it is one of the later added places.</param>
    /// <param name="virtualKey">Virtual-key code, for a key without a place.</param>
    /// <param name="down">True to press.</param>
    public static void KeyAt(ushort scan, bool extended, ushort virtualKey, bool down)
    {
        // Pause and Num Lock share a place.
        var byPlace = scan != 0 && virtualKey is not (0x13 or 0x90);
        Send(Keyboard(byPlace ? (ushort)0 : virtualKey, scan, (down ? 0 : _keyUp) | (extended ? _extendedKey : 0) | (byPlace ? 0x0008u : 0)));
    }

    /// <summary>
    /// Presses or releases a button.
    /// </summary>
    /// <param name="button">Button.</param>
    /// <param name="down">True to press.</param>
    public static void ButtonEvent(Button button, bool down)
    {
        var flags = button switch
        {
            Button.Right => down ? 0x0008u : 0x0010u,
            Button.Middle => down ? 0x0020u : 0x0040u,
            _ => down ? 0x0002u : 0x0004u,
        };
        Send(Mouse(0, 0, 0, flags));
    }

    /// <summary>
    /// Turns the wheel.
    /// </summary>
    /// <param name="down">Positive scrolls the content down; <see cref="WheelNotch"/> is one notch.</param>
    /// <param name="right">Positive scrolls the content right.</param>
    public static void Wheel(int down, int right)
    {
        if (down != 0)
        {
            Send(Mouse(0, 0, unchecked((uint)-down), _wheel));
        }

        if (right != 0)
        {
            Send(Mouse(0, 0, unchecked((uint)right), _horizontalWheel));
        }
    }

    /// <summary>
    /// Presses or releases a key by its virtual-key code. The key's place on the keyboard goes with it: games read that.
    /// </summary>
    /// <param name="virtualKey">Virtual-key code.</param>
    /// <param name="down">True to press.</param>
    public static void Key(ushort virtualKey, bool down) => Send(Keyboard(virtualKey, (ushort)MapVirtualKeyW(virtualKey, 0), (down ? 0 : _keyUp) | (_extended.Contains(virtualKey) ? _extendedKey : 0)));

    /// <summary>
    /// Types text as Unicode characters.
    /// </summary>
    /// <param name="text">Text.</param>
    public static void Type(string text)
    {
        var inputs = new List<Input>(text.Length * 2);

        foreach (var c in text)
        {
            inputs.Add(Keyboard(0, c, _unicode));
            inputs.Add(Keyboard(0, c, _unicode | _keyUp));
        }

        Send([.. inputs]);
    }

    private static Input Mouse(int dx, int dy, uint data, uint flags) => new() { Type = _mouse, Union = new InputUnion { Mouse = new MouseInput { Dx = dx, Dy = dy, MouseData = data, Flags = flags } } };

    private static Input Keyboard(ushort virtualKey, ushort scan, uint flags) => new() { Type = _keyboard, Union = new InputUnion { Keyboard = new KeyboardInput { VirtualKey = virtualKey, Scan = scan, Flags = flags } } };

    private static void Send(params Input[] inputs)
    {
        if (inputs.Length > 0 && _way?.Send(MemoryMarshal.AsBytes<Input>(inputs)) != true)
        {
            _ = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
        }
    }

    /// <summary>
    /// Ends <see cref="Through"/>.
    /// </summary>
    public readonly struct Passage : IDisposable
    {
        /// <inheritdoc/>
        public void Dispose() => _way = null;
    }

    [LibraryImport("user32.dll")]
    private static partial uint MapVirtualKeyW(uint code, uint kind);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    private static partial int SetCursorPos(int x, int y);

    [LibraryImport("user32.dll")]
    private static partial uint SendInput(uint count, [In] Input[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Union;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MouseInput Mouse;

        [FieldOffset(0)]
        public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }
}
