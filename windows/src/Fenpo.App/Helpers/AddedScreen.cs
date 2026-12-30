using System.Runtime.InteropServices;

namespace Fenpo.App.Helpers;

/// <summary>
/// The screen of the Virtual Display Driver: joins it to the desktop and takes it off again, which any user may do for the
/// screens of their own session. While it is off, Windows treats it like a monitor that is not used.
/// </summary>
internal static unsafe partial class AddedScreen
{
    private const uint _attached = 0x1;
    private const uint _position = 0x20;
    private const uint _size = 0x180000;
    private const uint _update = 0x1;
    private const uint _noReset = 0x10000000;

    /// <summary>
    /// Gets a value indicating whether the driver is there and works. One that another program installed does not count: its
    /// screen may be in use.
    /// </summary>
    public static bool IsInstalled => Find() is not null;

    /// <summary>
    /// Gets Windows' name of it, e.g. <c>\\.\DISPLAY5</c>, while it is part of the desktop; otherwise <see langword="null"/>.
    /// </summary>
    public static string? Attached => Find() is { On: true } screen ? screen.Name : null;

    /// <summary>
    /// Lists how large it can be.
    /// </summary>
    /// <returns>The sizes.</returns>
    public static IReadOnlyList<(int Width, int Height)> Sizes()
    {
        var sizes = new List<(int, int)>();

        if (Find() is { } screen)
        {
            var mode = new Mode { Size = (ushort)sizeof(Mode) };

            for (var i = 0; EnumDisplaySettingsW(screen.Name, i, &mode) != 0; i++)
            {
                sizes.Add(((int)mode.Width, (int)mode.Height));
            }
        }

        return sizes;
    }

    /// <summary>
    /// Joins it to the desktop, to the right of everything.
    /// </summary>
    /// <param name="width">Its width.</param>
    /// <param name="height">Its height.</param>
    /// <returns>True when Windows did.</returns>
    public static bool Attach(int width, int height)
    {
        if (Find() is not { } screen)
        {
            return false;
        }

        var others = Monitors.All().Where(m => m.Device != screen.Name).ToList();
        var mode = new Mode
        {
            Size = (ushort)sizeof(Mode),
            Fields = _position | _size,
            Width = (uint)width,
            Height = (uint)height,
            X = others.Count == 0 ? 0 : others.Max(m => m.Area.Right),
            Y = others.FirstOrDefault(m => m.Primary)?.Area.Top ?? 0,
        };
        return Change(screen.Name, &mode);
    }

    /// <summary>
    /// Takes it off the desktop. Windows moves what was on it to the other screens.
    /// </summary>
    /// <returns>True when it is off.</returns>
    public static bool Detach()
    {
        if (Find() is not { On: true } screen)
        {
            return true;
        }

        // The only screen there is stays: a PC without a monitor would have no desktop at all.
        if (Monitors.All().Count <= 1)
        {
            return false;
        }

        var mode = new Mode { Size = (ushort)sizeof(Mode), Fields = _position | _size };
        return Change(screen.Name, &mode);
    }

    private static bool Change(string name, Mode* mode)
    {
        // First noted, then done for all screens at once.
        return ChangeDisplaySettingsExW(name, mode, 0, _update | _noReset, 0) == 0 && ChangeDisplaySettingsExW(null, null, 0, 0, 0) == 0;
    }

    private static (string Name, bool On)? Find()
    {
        if (!File.Exists(Path.Combine(Services.DriverSetup.Folder, "Screen.installed")))
        {
            return null;
        }

        var device = new Device { Size = sizeof(Device) };

        for (uint i = 0; EnumDisplayDevicesW(null, i, &device, 0) != 0; i++)
        {
            if (new string(device.Id).Equals(@"Root\MttVDD", StringComparison.OrdinalIgnoreCase))
            {
                return (new string(device.Name), (device.State & _attached) != 0);
            }
        }

        return null;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int EnumDisplayDevicesW(string? name, uint number, Device* device, uint flags);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int EnumDisplaySettingsW(string name, int number, Mode* mode);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int ChangeDisplaySettingsExW(string? name, Mode* mode, nint window, uint flags, nint video);

    [StructLayout(LayoutKind.Sequential)]
    private struct Device
    {
        public int Size;
        public fixed char Name[32];
        public fixed char Text[128];
        public uint State;
        public fixed char Id[128];
        public fixed char Key[128];
    }

    // DEVMODEW, with the part of it that belongs to screens.
    [StructLayout(LayoutKind.Sequential)]
    private struct Mode
    {
        public fixed char Name[32];
        public ushort Spec;
        public ushort Driver;
        public ushort Size;
        public ushort Extra;
        public uint Fields;
        public int X;
        public int Y;
        public uint Orientation;
        public uint FixedOutput;
        public short Color;
        public short Duplex;
        public short Resolution;
        public short TrueType;
        public short Collate;
        public fixed char Form[32];
        public ushort Pixels;
        public uint Bits;
        public uint Width;
        public uint Height;
        public uint Flags;
        public uint Frequency;
        public uint IcmMethod;
        public uint IcmIntent;
        public uint Media;
        public uint Dither;
        public uint Reserved1;
        public uint Reserved2;
        public uint PanningWidth;
        public uint PanningHeight;
    }
}
