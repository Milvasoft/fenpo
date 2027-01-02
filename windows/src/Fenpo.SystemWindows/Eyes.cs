using System.Runtime.InteropServices;
using Fenpo.Core.SystemWindows;

namespace Fenpo.SystemWindows;

/// <summary>
/// Takes pictures of a protected desktop into memory that Fenpo may only read.
/// </summary>
/// <param name="client">Fenpo's process.</param>
internal sealed unsafe class Eyes(nint client)
{
    private readonly nint _client = client;
    private nint _context;
    private nint _bitmap;
    private nint _before;
    private byte* _pixels;
    private nint _memory;
    private byte* _shared;
    private int _width;
    private int _height;
    private long _handle;
    private bool _woken;

    /// <summary>
    /// Looks once.
    /// </summary>
    /// <param name="area">Part of the screens.</param>
    /// <param name="secure">Whether a protected desktop is in front; null when there is none.</param>
    /// <returns>What was seen.</returns>
    public SystemLook Look(SystemArea area, bool? secure)
    {
        if (secure is not true)
        {
            _woken = false;
            return new SystemLook(secure is null ? SystemSight.Failed : SystemSight.Desktop, 0, 0, 0);
        }

        // The lock screen turns the monitors off after a minute, and there is no picture then.
        // ES_CONTINUOUS | ES_DISPLAY_REQUIRED keeps them on while somebody looks; a mouse that stays where it is wakes them.
        if (!_woken)
        {
            _woken = true;
            _ = Native.SetThreadExecutionState(0x80000002);
            var nudge = new Native.Input { Mouse = new Native.MouseInput { Flags = 1 } };
            _ = Native.SendInput(1, &nudge, sizeof(Native.Input));
        }

        var (width, height) = (area.Right - area.Left, area.Bottom - area.Top);

        if (!area.IsValid || ((width != _width || height != _height) && !Prepare(width, height)))
        {
            return new SystemLook(SystemSight.Failed, 0, 0, 0);
        }

        var screen = Native.GetDC(0);

        // SRCCOPY | CAPTUREBLT
        var taken = screen != 0 && Native.BitBlt(_context, 0, 0, width, height, screen, area.Left, area.Top, 0x00CC0020 | 0x40000000) != 0;

        if (screen != 0)
        {
            _ = Native.ReleaseDC(0, screen);
        }

        if (!taken)
        {
            return new SystemLook(SystemSight.Failed, 0, 0, 0);
        }

        if (area.WithPointer)
        {
            DrawPointer(area);
        }

        _ = Native.GdiFlush();
        var size = width * height * 4;
        var picture = new ReadOnlySpan<byte>(_pixels, size);
        var shared = new Span<byte>(_shared, size);

        // A new memory is black, which the lock screen of a dark wallpaper may be too: the first one always counts.
        if (_handle == 0 && picture.SequenceEqual(shared))
        {
            return new SystemLook(SystemSight.Same, width, height, 0);
        }

        picture.CopyTo(shared);
        var handle = _handle;
        _handle = 0;
        return new SystemLook(SystemSight.New, width, height, handle);
    }

    private static void DrawPointer(nint context, int x, int y, nint cursor)
    {
        Native.IconInfo icon;

        if (Native.GetIconInfo(cursor, &icon) == 0)
        {
            return;
        }

        // DI_NORMAL
        _ = Native.DrawIconEx(context, x - (int)icon.HotspotX, y - (int)icon.HotspotY, cursor, 0, 0, 0, 0, 3);
        _ = Native.DeleteObject(icon.Mask);
        _ = Native.DeleteObject(icon.Color);
    }

    private void DrawPointer(SystemArea area)
    {
        var info = new Native.CursorInfo { Size = sizeof(Native.CursorInfo) };

        if (Native.GetCursorInfo(&info) != 0 && info.Flags == 1)
        {
            DrawPointer(_context, info.X - area.Left, info.Y - area.Top, info.Cursor);
        }
    }

    private bool Prepare(int width, int height)
    {
        Free();
        var size = (ulong)width * (ulong)height * 4;

        // PAGE_READWRITE; FILE_MAP_WRITE | FILE_MAP_READ
        _memory = Native.CreateFileMappingW(-1, 0, 4, (uint)(size >> 32), (uint)size, 0);
        _shared = _memory == 0 ? null : (byte*)Native.MapViewOfFile(_memory, 6, 0, 0, (nuint)size);
        var header = new Native.BitmapHeader { Size = sizeof(Native.BitmapHeader), Width = width, Height = -height, Planes = 1, Bits = 32 };
        void* pixels = null;
        _context = Native.CreateCompatibleDC(0);
        _bitmap = _context == 0 ? 0 : Native.CreateDIBSection(_context, &header, 0, &pixels, 0, 0);
        nint handle = 0;

        // FILE_MAP_READ: Fenpo cannot change it.
        if (_shared == null || _bitmap == 0 || Native.DuplicateHandle(Native.GetCurrentProcess(), _memory, _client, &handle, 4, 0, 0) == 0)
        {
            Free();
            return false;
        }

        _before = Native.SelectObject(_context, _bitmap);
        _pixels = (byte*)pixels;
        _handle = handle;
        _width = width;
        _height = height;
        return true;
    }

    private void Free()
    {
        if (_context != 0)
        {
            if (_before != 0)
            {
                _ = Native.SelectObject(_context, _before);
            }

            _ = Native.DeleteObject(_bitmap);
            _ = Native.DeleteDC(_context);
        }

        if (_shared != null)
        {
            _ = Native.UnmapViewOfFile((nint)_shared);
        }

        if (_memory != 0)
        {
            _ = Native.CloseHandle(_memory);
        }

        (_context, _bitmap, _before, _memory, _handle, _width, _height) = (0, 0, 0, 0, 0, 0, 0);
        _pixels = null;
        _shared = null;
    }
}
