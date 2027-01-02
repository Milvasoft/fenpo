using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Fenpo.App.Helpers;
using Fenpo.Core.SystemWindows;

namespace Fenpo.SystemWindows.Probe;

/// <summary>
/// Goes through what Fenpo does with the system helper, locking the PC on the way. Only for a PC nobody uses.
/// </summary>
internal static unsafe partial class Program
{
    private static StreamWriter _log = null!;
    private static string _folder = null!;
    private static bool _failed;

    private static int Main(string[] args)
    {
        _folder = args[1];
        _log = new StreamWriter(Path.Combine(_folder, $"{args[0]}.txt")) { AutoFlush = true };

        try
        {
            switch (args[0])
            {
                case "refused":
                    using (var way = SystemWay.Open())
                    {
                        Check("a program without the package is refused", way is null);
                    }

                    break;
                default:
                    Use();
                    break;
            }
        }
        catch (Exception exception)
        {
            Check(exception.ToString(), false);
        }

        _log.WriteLine(_failed ? "FAILED" : "PASSED");
        _log.Dispose();
        return _failed ? 1 : 0;
    }

    private static void Use()
    {
        _ = SetProcessDpiAwarenessContext(-4);
        _log.WriteLine($"session {Process.GetCurrentProcess().SessionId}, locked {IsLocked()}");
        using var input = SystemWay.Open();
        using var pictures = SystemWay.Open();
        Check("connected twice", input is not null && pictures is not null);

        if (input is null || pictures is null)
        {
            return;
        }

        var screen = new SystemArea(0, 0, GetSystemMetrics(0), GetSystemMetrics(1), true);
        Check("moved", input.MoveTo(200, 150));
        Check("the pointer is there", Until(() => Pointer() == (200, 150)));
        Check("nudged", input.Send(Mouse(7, 5)));
        Check("the pointer went on", Until(() => Pointer() is var (x, y) && x > 200 && y > 150));
        Check("the user's desktop is left to Fenpo", pictures.Look(screen, Never) == SystemSight.Desktop);

        // LockWorkStation works only for somebody signed in at the screen; the log says what it was.
        Check("locked", LockWorkStation() != 0 && Until(IsLocked));
        Check("the lock screen is seen", Until(() => pictures.Look(screen, (p, w, h) => Save("lock-1", p, w, h)) == SystemSight.New));
        Thread.Sleep(2000);
        Check("still seen", pictures.Look(screen, (p, w, h) => Save("lock-2", p, w, h)) is SystemSight.New or SystemSight.Same);

        // A key lifts the curtain; afterwards letters go into the password box.
        Check("a key", input.Send(Key(0x20, 0)) && input.Send(Key(0x20, 2)));
        Thread.Sleep(3000);
        Check("another picture", Until(() => pictures.Look(screen, (p, w, h) => Save("lock-3", p, w, h)) is SystemSight.New or SystemSight.Same));
        Check("letters", input.Send(Letter('a', 4)) && input.Send(Letter('a', 6)) && input.Send(Letter('b', 4)) && input.Send(Letter('b', 6)));
        Check("the letters are seen", Until(() => pictures.Look(screen with { WithPointer = false }, (p, w, h) => Save("lock-4", p, w, h)) == SystemSight.New));

        var start = Stopwatch.GetTimestamp();

        for (var i = 0; i < 20; i++)
        {
            _ = pictures.Look(screen, static (_, _, _) => { });
        }

        _log.WriteLine($"one look takes {Stopwatch.GetElapsedTime(start).TotalMilliseconds / 20:F1} ms at {screen.Right}x{screen.Bottom}");
    }

    private static void Never(nint pixels, int width, int height) => Check("no picture of the user's desktop", false);

    private static void Check(string what, bool good)
    {
        _failed |= !good;
        _log.WriteLine($"{(good ? "ok  " : "FAIL")} {what}");
    }

    private static bool Until(Func<bool> done)
    {
        for (var i = 0; i < 100; i++)
        {
            if (done())
            {
                return true;
            }

            Thread.Sleep(100);
        }

        return false;
    }

    private static (int X, int Y) Pointer()
    {
        long place;
        _ = GetCursorPos(&place);
        return ((int)place, (int)(place >> 32));
    }

    private static byte[] Mouse(int dx, int dy)
    {
        var bytes = new byte[SystemWire.InputSize];
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), dx);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), dy);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(20), 1);
        return bytes;
    }

    private static byte[] Key(ushort key, uint flags) => Keyboard(key, 0, flags);

    private static byte[] Letter(char letter, uint flags) => Keyboard(0, letter, flags);

    private static byte[] Keyboard(ushort key, ushort scan, uint flags)
    {
        var bytes = new byte[SystemWire.InputSize];
        bytes[0] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8), key);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(10), scan);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), flags);
        return bytes;
    }

    private static void Save(string name, nint pixels, int width, int height)
    {
        var size = width * height * 4;
        var header = new byte[54];
        header[0] = (byte)'B';
        header[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(2), header.Length + size);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(10), header.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(18), width);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(22), -height);
        header[26] = 1;
        header[28] = 32;
        using var file = File.Create(Path.Combine(_folder, $"{name}.bmp"));
        file.Write(header);
        file.Write(new ReadOnlySpan<byte>((void*)pixels, size));
    }

    private static bool IsLocked()
    {
        var desktop = OpenInputDesktop(0, 0, 0x100);

        if (desktop == 0)
        {
            return true;
        }

        var locked = SwitchDesktop(desktop) == 0;
        _ = CloseDesktop(desktop);
        return locked;
    }

    [LibraryImport("user32.dll")]
    private static partial int SetProcessDpiAwarenessContext(nint context);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    private static partial int GetCursorPos(long* place);

    [LibraryImport("user32.dll")]
    private static partial int LockWorkStation();

    [LibraryImport("user32.dll")]
    private static partial nint OpenInputDesktop(uint flags, int inherit, uint access);

    [LibraryImport("user32.dll")]
    private static partial int SwitchDesktop(nint desktop);

    [LibraryImport("user32.dll")]
    private static partial int CloseDesktop(nint desktop);
}
