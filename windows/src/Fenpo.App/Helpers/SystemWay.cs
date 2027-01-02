using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Fenpo.Core.SystemWindows;

namespace Fenpo.App.Helpers;

/// <summary>
/// One connection to Fenpo's system helper (Fenpo.SystemWindows): input that also reaches Windows' question for
/// administrator rights, Windows Hello and the lock screen, and pictures of those.
/// </summary>
public sealed unsafe partial class SystemWay : IDisposable
{
    private const int _openWithin = 2000;

    private readonly NamedPipeClientStream _pipe;
    private readonly Lock _lock = new();
    private byte[] _inputs = new byte[SystemWire.HeaderSize + (16 * SystemWire.InputSize)];
    private nint _memory;
    private nint _view;
    private bool _closed;

    private SystemWay(NamedPipeClientStream pipe) => _pipe = pipe;

    /// <summary>
    /// Gets a value indicating whether the helper still listens, as far as is known.
    /// </summary>
    public bool IsOpen => !_closed;

    /// <summary>
    /// Connects.
    /// </summary>
    /// <returns>The connection, or null when there is no helper or it does not let this program in.</returns>
    public static SystemWay? Open()
    {
        var pipe = new NamedPipeClientStream(".", SystemWire.PipeName, PipeDirection.InOut, PipeOptions.None, System.Security.Principal.TokenImpersonationLevel.Anonymous);

        try
        {
            pipe.Connect(_openWithin);

            // Passwords go this way: whoever else made a pipe of this name gets none.
            if (IsHelper(pipe) && pipe.ReadByte() == SystemWire.Welcome)
            {
                return new SystemWay(pipe);
            }
        }
        catch (Exception exception) when (exception is IOException or TimeoutException or UnauthorizedAccessException or Win32Exception)
        {
        }

        pipe.Dispose();
        return null;
    }

    /// <summary>
    /// Puts INPUT records into the session.
    /// </summary>
    /// <param name="inputs">The records.</param>
    /// <returns>False when the connection is gone.</returns>
    public bool Send(ReadOnlySpan<byte> inputs)
    {
        lock (_lock)
        {
            while (inputs.Length > 0)
            {
                var part = inputs[..Math.Min(inputs.Length, SystemWire.MostInputs * SystemWire.InputSize)];
                var length = SystemWire.HeaderSize + part.Length;

                if (_inputs.Length < length)
                {
                    _inputs = new byte[length];
                }

                SystemWire.WriteHeader(_inputs, SystemRequest.Input, part.Length);
                part.CopyTo(_inputs.AsSpan(SystemWire.HeaderSize));
                var sent = Write(_inputs.AsSpan(0, length));

                // What was typed may be a password.
                _inputs.AsSpan(0, length).Clear();

                if (!sent)
                {
                    return false;
                }

                inputs = inputs[part.Length..];
            }

            return !_closed;
        }
    }

    /// <summary>
    /// Puts the pointer on a place.
    /// </summary>
    /// <param name="x">Left, in pixels of all screens together.</param>
    /// <param name="y">Top.</param>
    /// <returns>False when the connection is gone.</returns>
    public bool MoveTo(int x, int y)
    {
        lock (_lock)
        {
            return Write(SystemWire.Cursor(x, y));
        }
    }

    /// <summary>
    /// Looks at a protected desktop.
    /// </summary>
    /// <param name="area">Part of the screens.</param>
    /// <param name="take">Gets the picture when it is new: BGRA, its width and its height.</param>
    /// <returns>What was seen.</returns>
    public SystemSight Look(SystemArea area, Action<nint, int, int> take)
    {
        lock (_lock)
        {
            Span<byte> answer = stackalloc byte[SystemWire.LookSize];

            if (!Write(SystemWire.Look(area)) || !Read(answer))
            {
                return SystemSight.Failed;
            }

            var look = SystemWire.ReadAnswer(answer);

            if (look.Memory != 0)
            {
                Forget();
                _memory = (nint)look.Memory;

                // FILE_MAP_READ
                _view = MapViewOfFile(_memory, 4, 0, 0, 0);
            }

            if (look.Sight != SystemSight.New)
            {
                return look.Sight;
            }

            if (_view == 0 || look.Width != area.Right - area.Left || look.Height != area.Bottom - area.Top)
            {
                return SystemSight.Failed;
            }

            take(_view, look.Width, look.Height);
            return SystemSight.New;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        // Not behind the lock: this is also how somebody gets out of a read that never ends.
        _closed = true;
        _pipe.Dispose();

        lock (_lock)
        {
            Forget();
        }
    }

    // The service control manager knows which process the service is, and only administrators make services.
    private static bool IsHelper(NamedPipeClientStream pipe)
    {
        if (GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var server) == 0)
        {
            return false;
        }

        // SC_MANAGER_CONNECT, SERVICE_QUERY_STATUS
        var manager = OpenSCManagerW(null, null, 1);

        if (manager == 0)
        {
            return false;
        }

        var service = OpenServiceW(manager, SystemWire.ServiceName, 4);
        var status = default(ServiceStatus);
        var known = service != 0 && QueryServiceStatusEx(service, 0, &status, sizeof(ServiceStatus), out _) != 0;

        if (service != 0)
        {
            _ = CloseServiceHandle(service);
        }

        _ = CloseServiceHandle(manager);
        return known && status.ProcessId != 0 && status.ProcessId == server;
    }

    private bool Write(ReadOnlySpan<byte> bytes)
    {
        if (_closed)
        {
            return false;
        }

        try
        {
            _pipe.Write(bytes);
            return true;
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
            _closed = true;
            return false;
        }
    }

    private bool Read(Span<byte> bytes)
    {
        try
        {
            _pipe.ReadExactly(bytes);
            return true;
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
            _closed = true;
            return false;
        }
    }

    private void Forget()
    {
        if (_view != 0)
        {
            _ = UnmapViewOfFile(_view);
            _view = 0;
        }

        if (_memory != 0)
        {
            _ = CloseHandle(_memory);
            _memory = 0;
        }
    }

    [LibraryImport("kernel32.dll")]
    private static partial int GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint id);

    [LibraryImport("kernel32.dll")]
    private static partial nint MapViewOfFile(nint mapping, uint access, uint high, uint low, nuint length);

    [LibraryImport("kernel32.dll")]
    private static partial int UnmapViewOfFile(nint view);

    [LibraryImport("kernel32.dll")]
    private static partial int CloseHandle(nint handle);

    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint OpenSCManagerW(string? machine, string? database, uint access);

    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint OpenServiceW(nint manager, string name, uint access);

    [LibraryImport("advapi32.dll")]
    private static partial int QueryServiceStatusEx(nint service, int level, ServiceStatus* status, int size, out int needed);

    [LibraryImport("advapi32.dll")]
    private static partial int CloseServiceHandle(nint handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint Kind;
        public uint State;
        public uint Accepts;
        public uint ExitCode;
        public uint OwnExitCode;
        public uint Step;
        public uint Wait;
        public uint ProcessId;
        public uint Flags;
    }
}
