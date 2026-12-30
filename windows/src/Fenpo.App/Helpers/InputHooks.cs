using System.Runtime.InteropServices;
using Fenpo.Core.Input;

namespace Fenpo.App.Helpers;

/// <summary>
/// Something the PC's mouse is about to do.
/// </summary>
/// <param name="Action">What.</param>
/// <param name="Down">For a button: pressed.</param>
/// <param name="X">Where the pointer would go; beyond the screens when it is pushed against an edge.</param>
/// <param name="Y">Height.</param>
/// <param name="AtX">Where it is.</param>
/// <param name="AtY">Height.</param>
/// <param name="Notches">Turn of the wheel; positive away from the user or to the right.</param>
/// <param name="Extra">1 or 2 for a button at the side, which comes as <see cref="MouseAction.Other"/>.</param>
internal readonly record struct MouseEvent(MouseAction Action, bool Down, int X, int Y, int AtX, int AtY, float Notches, uint Extra);

/// <summary>
/// Windows' hooks on the PC's own mouse and keyboard, on a thread of their own. What programs do with them, Fenpo itself
/// among them, does not come here. While one of these holds the mouse and keyboard, the others hear nothing.
/// </summary>
/// <param name="name">Name of the thread.</param>
/// <param name="mouse">Gets the mouse; returns true when Windows must not see it.</param>
/// <param name="key">Gets a key with its virtual-key code, its place on the keyboard, whether that is an extended one, and whether it goes down.</param>
internal sealed unsafe partial class InputHooks(string name, Func<MouseEvent, bool> mouse, Func<ushort, uint, bool, bool, bool> key)
{
    private const uint _quit = 0x0012; // WM_QUIT

    private static volatile InputHooks? _holder;

    // Hooks run on the thread that set them.
    [ThreadStatic]
    private static InputHooks? _here;

    private readonly string _name = name;
    private readonly Func<MouseEvent, bool> _mouse = mouse;
    private readonly Func<ushort, uint, bool, bool, bool> _key = key;
    private readonly Lock _lock = new();
    private uint _threadId;

    /// <summary>
    /// Sets the hooks or takes them away.
    /// </summary>
    /// <param name="on">Whether they are needed.</param>
    /// <returns>True when this changed something.</returns>
    public bool Set(bool on)
    {
        lock (_lock)
        {
            if (on == (_threadId != 0))
            {
                return false;
            }

            if (!on)
            {
                PostThreadMessageW(_threadId, _quit, 0, 0);
                _threadId = 0;
                Hold(false);
                return true;
            }

            using var ready = new ManualResetEventSlim();
            new Thread(() => Run(ready)) { IsBackground = true, Name = _name, Priority = ThreadPriority.AboveNormal }.Start();
            ready.Wait();
            return true;
        }
    }

    /// <summary>
    /// Keeps the mouse and keyboard from the other hooks.
    /// </summary>
    /// <param name="on">Whether they belong here alone.</param>
    public void Hold(bool on)
    {
        if (on)
        {
            _holder = this;
        }
        else
        {
            Interlocked.CompareExchange(ref _holder, null, this);
        }
    }

    /// <summary>
    /// Gets where the pointer is.
    /// </summary>
    /// <returns>Its place, in pixels.</returns>
    public static (int X, int Y) Cursor()
    {
        GetCursorPos(out var at);
        return (at.X, at.Y);
    }

    [UnmanagedCallersOnly]
    private static nint MouseHook(int code, nint wParam, nint lParam) => code >= 0 && OnMouse((uint)wParam, (MouseData*)lParam) ? 1 : CallNextHookEx(0, code, wParam, lParam);

    [UnmanagedCallersOnly]
    private static nint KeyboardHook(int code, nint wParam, nint lParam) => code >= 0 && OnKey((uint)wParam, (KeyData*)lParam) ? 1 : CallNextHookEx(0, code, wParam, lParam);

    private static bool OnMouse(uint what, MouseData* data)
    {
        if ((data->Flags & 0x01) != 0 || _here is not { } here || _holder is { } holder && holder != here)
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
            0x020B => (MouseAction.Other, true),
            _ => (MouseAction.Other, false),
        };
        var (x, y) = Cursor();
        return here._mouse(new MouseEvent(action, down, data->X, data->Y, x, y, (short)(data->Data >> 16) / 120f, what is 0x020B or 0x020C ? data->Data >> 16 : 0));
    }

    private static bool OnKey(uint what, KeyData* data)
    {
        if ((data->Flags & 0x10) != 0 || _here is not { } here || _holder is { } holder && holder != here)
        {
            return false;
        }

        return here._key((ushort)data->Key, data->Scan, (data->Flags & 0x01) != 0, what is 0x0100 or 0x0104);
    }

    private void Run(ManualResetEventSlim ready)
    {
        _here = this;
        PeekMessageW(out _, 0, 0, 0, 0); // Gives the thread its queue before anyone posts to it.
        _threadId = GetCurrentThreadId();
        var module = GetModuleHandleW(null);
        var mouse = SetWindowsHookExW(14, &MouseHook, module, 0);
        var keyboard = SetWindowsHookExW(13, &KeyboardHook, module, 0);
        ready.Set();

        while (GetMessageW(out _, 0, 0, 0) > 0)
        {
        }

        UnhookWindowsHookEx(mouse);
        UnhookWindowsHookEx(keyboard);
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
    private static partial nint SetWindowsHookExW(int hook, delegate* unmanaged<int, nint, nint, nint> called, nint module, uint thread);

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

    [LibraryImport("kernel32", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string? name);

    [LibraryImport("kernel32")]
    private static partial uint GetCurrentThreadId();
}
