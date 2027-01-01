using System.Runtime.InteropServices;
using Fenpo.Core.Input;

namespace Fenpo.App.Helpers;

/// <summary>
/// A screen of the PC.
/// </summary>
/// <param name="Handle">HMONITOR.</param>
/// <param name="Device">What Windows calls it, e.g. <c>\\.\DISPLAY1</c>.</param>
/// <param name="Name">The monitor's name.</param>
/// <param name="Area">Its place, in pixels.</param>
/// <param name="Primary">Whether it is the main one.</param>
internal sealed record MonitorPlace(nint Handle, string Device, string Name, ScreenArea Area, bool Primary)
{
    /// <summary>
    /// Gets how large Windows draws on it, in percent.
    /// </summary>
    public uint Scale { get; init; } = 100;
}

/// <summary>
/// The PC's screens, left to right.
/// </summary>
internal static unsafe partial class Monitors
{
    /// <summary>
    /// Lists them.
    /// </summary>
    /// <returns>At least one while somebody is signed in.</returns>
    public static IReadOnlyList<MonitorPlace> All()
    {
        var handles = new List<nint>();
        var pinned = GCHandle.Alloc(handles);

        try
        {
            EnumDisplayMonitors(0, 0, &Add, GCHandle.ToIntPtr(pinned));
        }
        finally
        {
            pinned.Free();
        }

        return [.. handles.Select(Read).OfType<MonitorPlace>().OrderBy(m => m.Area.Left).ThenBy(m => m.Area.Top)];
    }

    [UnmanagedCallersOnly]
    private static int Add(nint monitor, nint context, nint area, nint list)
    {
        ((List<nint>)GCHandle.FromIntPtr(list).Target!).Add(monitor);
        return 1;
    }

    private static MonitorPlace? Read(nint monitor)
    {
        var info = new Info { Size = sizeof(Info) };

        if (GetMonitorInfoW(monitor, &info) == 0)
        {
            return null;
        }

        var device = new string(info.Device);
        var display = new DisplayDevice { Size = sizeof(DisplayDevice) };
        var name = EnumDisplayDevicesW(device, 0, &display, 0) != 0 ? new string(display.Text) : string.Empty;
        return new MonitorPlace(monitor, device, name, new ScreenArea(info.Left, info.Top, info.Right, info.Bottom), (info.Flags & 1) != 0)
        {
            Scale = GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi * 100 / 96 : 100,
        };
    }

    [LibraryImport("user32.dll")]
    private static partial int EnumDisplayMonitors(nint context, nint clip, delegate* unmanaged<nint, nint, nint, nint, int> found, nint data);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(nint monitor, int kind, out uint x, out uint y);

    [LibraryImport("user32.dll")]
    private static partial int GetMonitorInfoW(nint monitor, Info* info);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int EnumDisplayDevicesW(string device, uint number, DisplayDevice* display, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct Info
    {
        public int Size;
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public int WorkLeft;
        public int WorkTop;
        public int WorkRight;
        public int WorkBottom;
        public uint Flags;
        public fixed char Device[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayDevice
    {
        public int Size;
        public fixed char Name[32];
        public fixed char Text[128];
        public uint State;
        public fixed char Id[128];
        public fixed char Key[128];
    }
}
