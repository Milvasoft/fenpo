using System.Runtime.InteropServices;
using Fenpo.Core.SystemWindows;

namespace Fenpo.SystemWindows;

/// <summary>
/// Does what one connection of Fenpo asks for, in the user's session, on whichever desktop is in front. Ends with the
/// connection, and lets go of everything that is still held then.
/// </summary>
internal static unsafe class Agent
{
    private const uint _mouse = 0;
    private const uint _keyboard = 1;
    private const uint _keyUp = 2;
    private const uint _unicode = 4;

    private static readonly HashSet<(ushort Key, ushort Scan, uint Flags)> _keys = [];
    private static readonly HashSet<(uint Up, uint Data)> _buttons = [];
    private static nint _pipe;
    private static nint _desktop;

    /// <summary>
    /// Runs until Fenpo closes the connection.
    /// </summary>
    /// <param name="pipe">The connection.</param>
    /// <param name="client">Fenpo's process.</param>
    /// <returns>Exit code.</returns>
    public static int Run(nint pipe, nint client)
    {
        _pipe = pipe;

        // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2: places are in real pixels, as Fenpo counts them.
        _ = Native.SetProcessDpiAwarenessContext(-4);
        var eyes = new Eyes(client);
        var header = new byte[SystemWire.HeaderSize];
        var content = new byte[SystemWire.InputSize * SystemWire.MostInputs];
        Write([SystemWire.Welcome]);

        while (Read(header) && SystemWire.TryReadHeader(header, out var request, out var length) && Read(content.AsSpan(0, length)))
        {
            var secure = Follow();

            switch (request)
            {
                case SystemRequest.Input:
                    Put(MemoryMarshal.Cast<byte, Native.Input>(content.AsSpan(0, length)));
                    break;
                case SystemRequest.Cursor:
                    var (x, y) = SystemWire.ReadCursor(content);
                    _ = Native.SetCursorPos(x, y);
                    break;
                case SystemRequest.Look:
                    Write(SystemWire.Answer(eyes.Look(SystemWire.ReadArea(content), secure)));
                    break;
            }
        }

        _ = Follow();
        LetGo();
        return 0;
    }

    // Goes to the desktop that gets input now. True when it is one the user's programs cannot reach, null when there is none.
    private static bool? Follow()
    {
        // MAXIMUM_ALLOWED
        var desktop = Native.OpenInputDesktop(0, 0, 0x2000000);

        if (desktop == 0)
        {
            return null;
        }

        const int room = 64;
        var name = stackalloc char[room];
        uint needed;

        // UOI_NAME
        var known = Native.GetUserObjectInformationW(desktop, 2, name, room * sizeof(char), &needed) != 0;

        if (!known || Native.SetThreadDesktop(desktop) == 0)
        {
            _ = Native.CloseDesktop(desktop);
            return null;
        }

        if (_desktop != 0)
        {
            _ = Native.CloseDesktop(_desktop);
        }

        _desktop = desktop;
        return !string.Equals(new string(name), "Default", StringComparison.OrdinalIgnoreCase);
    }

    private static void Put(Span<Native.Input> inputs)
    {
        foreach (ref var input in inputs)
        {
            // INPUT_HARDWARE and what may come one day stay out.
            if (input.Type > _keyboard)
            {
                return;
            }

            Note(in input);
        }

        fixed (Native.Input* first = inputs)
        {
            _ = Native.SendInput((uint)inputs.Length, first, sizeof(Native.Input));
        }
    }

    private static void Note(in Native.Input input)
    {
        if (input.Type == _keyboard)
        {
            var key = input.Keyboard;
            var place = (key.VirtualKey, key.Scan, key.Flags & ~_keyUp);

            if ((key.Flags & _unicode) != 0)
            {
                return;
            }

            _ = (key.Flags & _keyUp) != 0 ? _keys.Remove(place) : _keys.Add(place);
            return;
        }

        // Each button's flag to release it is the one to press it, doubled: left 2/4, right 8/10, middle 20/40, side 80/100.
        foreach (var down in (ReadOnlySpan<uint>)[0x2, 0x8, 0x20, 0x80])
        {
            var button = (down << 1, down == 0x80 ? input.Mouse.Data : 0);

            if ((input.Mouse.Flags & down) != 0)
            {
                _buttons.Add(button);
            }

            if ((input.Mouse.Flags & (down << 1)) != 0)
            {
                _buttons.Remove(button);
            }
        }
    }

    private static void LetGo()
    {
        Native.Input[] all =
        [
            .. _keys.Select(k => new Native.Input { Type = _keyboard, Keyboard = new Native.KeyboardInput { VirtualKey = k.Key, Scan = k.Scan, Flags = k.Flags | _keyUp } }),
            .. _buttons.Select(b => new Native.Input { Type = _mouse, Mouse = new Native.MouseInput { Flags = b.Up, Data = b.Data } }),
        ];

        fixed (Native.Input* first = all)
        {
            if (all.Length > 0)
            {
                _ = Native.SendInput((uint)all.Length, first, sizeof(Native.Input));
            }
        }
    }

    private static bool Read(Span<byte> to)
    {
        while (to.Length > 0)
        {
            uint read;

            fixed (byte* bytes = to)
            {
                if (Native.ReadFile(_pipe, bytes, (uint)to.Length, &read, 0) == 0 || read == 0)
                {
                    return false;
                }
            }

            to = to[(int)read..];
        }

        return true;
    }

    private static void Write(ReadOnlySpan<byte> from)
    {
        uint written;

        // A connection that is gone ends the next read.
        fixed (byte* bytes = from)
        {
            _ = Native.WriteFile(_pipe, bytes, (uint)from.Length, &written, 0);
        }
    }
}
