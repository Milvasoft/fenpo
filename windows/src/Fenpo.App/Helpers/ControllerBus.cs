using System.ComponentModel;
using System.Runtime.InteropServices;
using Fenpo.Core.Input;
using Microsoft.Win32.SafeHandles;

namespace Fenpo.App.Helpers;

/// <summary>
/// An Xbox 360 controller that only exists in software, plugged into the ViGEmBus driver (DECISIONS #81). Talks to the
/// driver by itself; the messages are those of its MIT licensed client. Unplugged when disposed, and by the driver when
/// Fenpo ends.
/// </summary>
internal sealed unsafe partial class ControllerBus : IDisposable
{
    private const uint _plugIn = (0x2A << 16) | (2 << 14) | (0x801 << 2);
    private const uint _unplug = (0x2A << 16) | (2 << 14) | (0x802 << 2);
    private const uint _checkVersion = (0x2A << 16) | (2 << 14) | (0x803 << 2);
    private const uint _waitReady = (0x2A << 16) | (2 << 14) | (0x804 << 2);
    private const uint _notification = (0x2A << 16) | (3 << 14) | (0xA01 << 2);
    private const uint _submit = (0x2A << 16) | (2 << 14) | (0xA02 << 2);
    private const uint _userIndex = (0x2A << 16) | (3 << 14) | (0xA07 << 2);
    private const uint _present = 0;
    private static readonly Guid _interface = new("96E42B22-F5E9-42F8-B043-ED0F932F014F");

    private readonly SafeFileHandle _bus;
    private readonly uint _serial;
    private readonly Lock _lock = new();
    private bool _disposed;

    private ControllerBus(SafeFileHandle bus, uint serial)
    {
        _bus = bus;
        _serial = serial;
    }

    /// <summary>
    /// Raised with the strength of the slow and the quick motor, 0 to 1, when a game changes them.
    /// </summary>
    public event Action<float, float>? Shaken;

    /// <summary>
    /// Gets a value indicating whether the driver is installed and running.
    /// </summary>
    public static bool IsInstalled => Path() is not null;

    /// <summary>
    /// Plugs a controller in.
    /// </summary>
    /// <returns>The controller.</returns>
    /// <exception cref="Win32Exception">The driver is not there or refused.</exception>
    public static ControllerBus Plug()
    {
        var bus = CreateFileW(Path() ?? throw new Win32Exception(2), 0xC0000000, 3, 0, 3, 0x40000000, 0);

        if (bus.IsInvalid)
        {
            throw new Win32Exception();
        }

        try
        {
            var version = new Pair { Size = sizeof(Pair), Value = 1 };
            Ask(bus, _checkVersion, &version, sizeof(Pair));

            // Each place on the bus holds one controller; other programs may have some.
            for (uint serial = 1; serial <= 64; serial++)
            {
                var target = new Target { Size = sizeof(Target), Serial = serial, Vendor = 0x045E, Product = 0x028E };

                if (Try(bus, _plugIn, &target, sizeof(Target)) != 0)
                {
                    continue;
                }

                // Drivers before 1.17 do not know this one; the controller comes up in a moment then.
                var ready = new Pair { Size = sizeof(Pair), Value = serial };
                Try(bus, _waitReady, &ready, sizeof(Pair));
                var controller = new ControllerBus(bus, serial);
                new Thread(controller.Listen) { IsBackground = true, Name = "Fenpo controller" }.Start();
                return controller;
            }

            throw new Win32Exception(170);
        }
        catch
        {
            bus.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Gives games the controller's state.
    /// </summary>
    /// <param name="report">The state.</param>
    /// <exception cref="Win32Exception">The driver went away.</exception>
    public void Send(PadReport report)
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            var state = new State
            {
                Size = sizeof(State),
                Serial = _serial,
                Buttons = report.Buttons,
                LeftTrigger = report.LeftTrigger,
                RightTrigger = report.RightTrigger,
                LeftX = report.LeftX,
                LeftY = report.LeftY,
                RightX = report.RightX,
                RightY = report.RightY,
            };
            Ask(_bus, _submit, &state, sizeof(State));
        }
    }

    /// <summary>
    /// Asks which player the games see.
    /// </summary>
    /// <returns>1 to 4, or 0 when not known.</returns>
    public uint Player()
    {
        var index = new Index { Size = sizeof(Index), Serial = _serial };
        return Try(_bus, _userIndex, &index, sizeof(Index)) == 0 && index.User < 4 ? index.User + 1 : 0;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var target = new Pair { Size = sizeof(Pair), Value = _serial };
            Try(_bus, _unplug, &target, sizeof(Pair));
            CancelIoEx(_bus, 0);
            _bus.Dispose();
        }
    }

    // The driver answers when a game shakes the controller, and no sooner.
    private void Listen()
    {
        while (!_disposed)
        {
            var shake = new Shake { Size = sizeof(Shake), Serial = _serial };
            int error;

            try
            {
                error = Try(_bus, _notification, &shake, sizeof(Shake));
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            if (error != 0)
            {
                return;
            }

            Shaken?.Invoke(shake.Large / 255f, shake.Small / 255f);
        }
    }

    private static void Ask(SafeFileHandle bus, uint code, void* message, int size)
    {
        if (Try(bus, code, message, size) is not 0 and var error)
        {
            throw new Win32Exception(error);
        }
    }

    private static int Try(SafeFileHandle bus, uint code, void* message, int size)
    {
        using var done = new ManualResetEvent(false);
        var waiting = default(NativeOverlapped);
        waiting.EventHandle = done.SafeWaitHandle.DangerousGetHandle();

        if (DeviceIoControl(bus, code, message, size, message, size, out _, &waiting) == 0 && Marshal.GetLastPInvokeError() is not 997 and var error)
        {
            return error;
        }

        return GetOverlappedResult(bus, &waiting, out _, 1) != 0 ? 0 : Marshal.GetLastPInvokeError();
    }

    private static string? Path()
    {
        var id = _interface;

        if (CM_Get_Device_Interface_List_SizeW(out var length, &id, 0, _present) != 0 || length <= 1)
        {
            return null;
        }

        var names = new char[length];

        fixed (char* first = names)
        {
            return CM_Get_Device_Interface_ListW(&id, 0, first, length, _present) == 0 && names[0] != 0 ? new string(first) : null;
        }
    }

    [LibraryImport("cfgmgr32.dll")]
    private static partial int CM_Get_Device_Interface_List_SizeW(out uint length, Guid* id, nint device, uint flags);

    [LibraryImport("cfgmgr32.dll")]
    private static partial int CM_Get_Device_Interface_ListW(Guid* id, nint device, char* names, uint length, uint flags);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint how, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int DeviceIoControl(SafeFileHandle device, uint code, void* input, int inputSize, void* output, int outputSize, out int written, NativeOverlapped* waiting);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int GetOverlappedResult(SafeFileHandle device, NativeOverlapped* waiting, out int written, int wait);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int CancelIoEx(SafeFileHandle device, nint waiting);

    [StructLayout(LayoutKind.Sequential)]
    private struct Pair
    {
        public int Size;
        public uint Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Target
    {
        public int Size;
        public uint Serial;
        public int Kind;
        public ushort Vendor;
        public ushort Product;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct State
    {
        public int Size;
        public uint Serial;
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short LeftX;
        public short LeftY;
        public short RightX;
        public short RightY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Shake
    {
        public int Size;
        public uint Serial;
        public byte Large;
        public byte Small;
        public byte Light;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Index
    {
        public int Size;
        public uint Serial;
        public uint User;
    }
}
