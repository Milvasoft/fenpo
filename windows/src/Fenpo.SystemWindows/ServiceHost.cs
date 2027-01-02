using System.Runtime.InteropServices;
using Fenpo.Core.SystemWindows;

namespace Fenpo.SystemWindows;

/// <summary>
/// What Windows' service control manager talks to.
/// </summary>
internal static unsafe class ServiceHost
{
    private const uint _running = 4;
    private const uint _stopped = 1;
    private const uint _stop = 1;
    private const uint _shutdown = 5;

    private static string _family = string.Empty;
    private static nint _status;

    /// <summary>
    /// Runs until the service is stopped.
    /// </summary>
    /// <param name="family">Package family of the Fenpo that may use it.</param>
    /// <returns>Exit code.</returns>
    public static int Run(string family)
    {
        _family = family;

        fixed (char* name = SystemWire.ServiceName)
        {
            var table = stackalloc Native.ServiceEntry[2];
            table[0] = new Native.ServiceEntry { Name = name, Main = &Work };
            table[1] = default;
            return Native.StartServiceCtrlDispatcherW(table) != 0 ? 0 : Marshal.GetLastPInvokeError();
        }
    }

    [UnmanagedCallersOnly]
    private static void Work(uint count, char** arguments)
    {
        _status = Native.RegisterServiceCtrlHandlerExW(SystemWire.ServiceName, &Control, 0);

        // Fenpo was uninstalled: nobody may use this any more, so it goes too.
        if (!Packages.IsInstalled(_family))
        {
            Packages.RemoveService();
            Tell(_stopped);
            return;
        }

        Tell(_running);

        try
        {
            Door.Serve(_family);
        }
        catch (Exception)
        {
            Environment.ExitCode = 1;
        }

        Tell(_stopped);
    }

    [UnmanagedCallersOnly]
    private static uint Control(uint control, uint kind, void* data, void* context)
    {
        if (control is _stop or _shutdown)
        {
            // The agents are in a job that ends with this process.
            Tell(_stopped);
            Environment.Exit(0);
        }

        return 0;
    }

    private static void Tell(uint state)
    {
        var status = new Native.ServiceStatus { Kind = 0x10, State = state, Accepts = state == _running ? 1u | 4u : 0 }; // OWN_PROCESS; STOP, SHUTDOWN
        _ = Native.SetServiceStatus(_status, &status);
    }
}
