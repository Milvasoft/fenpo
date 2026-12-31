namespace Fenpo.Core.Input;

/// <summary>
/// What a device at the PC's screens is; it decides how large it is drawn.
/// </summary>
public enum PlacedKind
{
    /// <summary>A phone.</summary>
    Phone,

    /// <summary>A tablet.</summary>
    Tablet,

    /// <summary>Another PC.</summary>
    Pc,
}

/// <summary>
/// Where the user put a device, as it is saved.
/// </summary>
/// <param name="DeviceId">Its id.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Left">Left, in Windows' coordinates.</param>
/// <param name="Top">Top.</param>
public sealed record DevicePlace(string DeviceId, PlacedKind Kind, int Left, int Top);

/// <summary>
/// A device at the PC's screens.
/// </summary>
/// <param name="DeviceId">Its id.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Area">The area it takes.</param>
public sealed record PlacedDevice(string DeviceId, PlacedKind Kind, ScreenArea Area);

/// <summary>
/// What a device lies against.
/// </summary>
/// <param name="Host">The PC, this one or another.</param>
/// <param name="Screen">Which of this PC's screens, or -1 for another PC.</param>
/// <param name="Side">At which side of it.</param>
/// <param name="Part">Where along that side: -1 at the upper or left end, 1 at the lower or right one, 0 between.</param>
public sealed record PlacedAt(string Host, int Screen, ScreenSide Side, int Part);

/// <summary>
/// The user's devices around the PC's screens, as they stand on the desk. Each lies flush against a screen, none covers
/// another, and the mouse goes over where they touch. Another PC may also stand against a PC; a phone only against a
/// screen of this one, because the mouse reaches it from here.
/// </summary>
public sealed class DeviceLayout
{
    private static readonly ScreenSide[] _sides = [ScreenSide.Left, ScreenSide.Right, ScreenSide.Top, ScreenSide.Bottom];

    private readonly string _me;

    private DeviceLayout(string me, IReadOnlyList<ScreenArea> screens, IReadOnlyList<PlacedDevice> devices)
    {
        _me = me;
        Screens = screens;
        Devices = devices;
    }

    /// <summary>
    /// Gets this PC's screens.
    /// </summary>
    public IReadOnlyList<ScreenArea> Screens { get; }

    /// <summary>
    /// Gets the devices.
    /// </summary>
    public IReadOnlyList<PlacedDevice> Devices { get; }

    /// <summary>
    /// Gets what is to be saved.
    /// </summary>
    public IReadOnlyList<DevicePlace> Places => [.. Devices.Select(d => new DevicePlace(d.DeviceId, d.Kind, d.Area.Left, d.Area.Top))];

    /// <summary>
    /// Puts saved places around the screens there are now. What still fits stays; the rest goes to the nearest edge.
    /// </summary>
    /// <param name="me">This PC's id.</param>
    /// <param name="screens">Its screens.</param>
    /// <param name="places">Saved places.</param>
    /// <returns>The layout.</returns>
    public static DeviceLayout Of(string me, IReadOnlyList<ScreenArea> screens, IReadOnlyList<DevicePlace> places)
    {
        var wanted = places.Where(p => p.DeviceId != me).DistinctBy(p => p.DeviceId).Select(p => At(p, screens)).ToList();
        return new DeviceLayout(me, screens, InOrder(places, Settle([], wanted, screens)));
    }

    /// <summary>
    /// Makes the layout of what the user had chosen before there was one: a side for the phone and the PCs in a row.
    /// </summary>
    /// <param name="me">This PC's id.</param>
    /// <param name="screens">Its screens.</param>
    /// <param name="side">The phone's side.</param>
    /// <param name="phones">The phones it was meant for.</param>
    /// <param name="row">The PCs from left to right, this one among them.</param>
    /// <returns>The layout.</returns>
    public static DeviceLayout FromBefore(string me, IReadOnlyList<ScreenArea> screens, ScreenSide side, IReadOnlyList<(string DeviceId, PlacedKind Kind)> phones, IReadOnlyList<string> row)
    {
        var layout = new DeviceLayout(me, screens, []);
        var at = row.ToList().IndexOf(me);
        string[] left = at < 0 ? [] : [.. row.Take(at).Reverse()];
        string[] right = [.. row.Skip(at + 1)];

        if (side != ScreenSide.None)
        {
            // The phone kept a PC from that side; both fit when it lies at the lower end.
            var shares = (side == ScreenSide.Left ? left : right).Length > 0;

            foreach (var (id, kind) in phones)
            {
                layout = layout.PutBeside(id, kind, side, null, low: shares);
            }
        }

        foreach (var (ids, to) in new[] { (left, ScreenSide.Left), (right, ScreenSide.Right) })
        {
            string? last = null;

            foreach (var id in ids.Distinct())
            {
                layout = layout.PutBeside(id, PlacedKind.Pc, to, last);
                last = id;
            }
        }

        return layout;
    }

    /// <summary>
    /// Gets how large a device is drawn beside these screens.
    /// </summary>
    /// <param name="kind">What it is.</param>
    /// <param name="screens">The PC's screens.</param>
    /// <returns>Width and height in Windows' pixels.</returns>
    public static (int Width, int Height) SizeOf(PlacedKind kind, IReadOnlyList<ScreenArea> screens)
    {
        var unit = Unit(screens);

        return kind switch
        {
            PlacedKind.Pc => (unit * 16 / 9, unit),
            PlacedKind.Tablet => (unit * 9 / 10, unit * 6 / 10),
            _ => (unit * 3 / 10, unit * 6 / 10),
        };
    }

    /// <summary>
    /// Gets the part of a side nearest to a place on it.
    /// </summary>
    /// <param name="exits">Parts.</param>
    /// <param name="side">Side.</param>
    /// <param name="along">Place, in Windows' coordinates.</param>
    /// <returns>The part, or null when nothing stands at that side.</returns>
    public static ScreenExit? Nearest(IEnumerable<ScreenExit> exits, ScreenSide side, int along) => exits
        .Where(e => e.Side == side)
        .MinBy(e => along < e.Start ? e.Start - along : along >= e.End ? along - e.End + 1 : 0);

    /// <summary>
    /// Gets a device.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <returns>The device, or null when it has no place.</returns>
    public PlacedDevice? Find(string deviceId) => Devices.FirstOrDefault(d => d.DeviceId == deviceId);

    /// <summary>
    /// Puts a device where the user dropped it: at the nearest free place at an edge.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <param name="kind">What it is.</param>
    /// <param name="left">Left.</param>
    /// <param name="top">Top.</param>
    /// <returns>The new layout; the same one when there is no place left.</returns>
    public DeviceLayout Put(string deviceId, PlacedKind kind, int left, int top)
    {
        // What stands by itself stays; what leaned on this device finds its place after it.
        var others = Devices.Where(d => d.DeviceId != deviceId).ToList();
        var firm = Firm([], others);

        if (Snap(At(new DevicePlace(deviceId, kind, left, top), Screens), firm, Screens) is not { } placed)
        {
            return this;
        }

        firm.Add(placed);
        var settled = Settle(firm, [.. others.Where(o => firm.All(f => f.DeviceId != o.DeviceId))], Screens);
        return new DeviceLayout(_me, Screens, InOrder(Find(deviceId) is null ? [.. Places, new DevicePlace(deviceId, kind, 0, 0)] : Places, settled));
    }

    /// <summary>
    /// Puts a device in the middle of a side.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <param name="kind">What it is.</param>
    /// <param name="side">Side.</param>
    /// <param name="next">The device it stands against, or null for the PC's outermost screen there.</param>
    /// <param name="low">At the lower or right end instead of the middle.</param>
    /// <returns>The new layout.</returns>
    public DeviceLayout PutBeside(string deviceId, PlacedKind kind, ScreenSide side, string? next = null, bool low = false)
    {
        if (Screens.Count == 0)
        {
            return this;
        }

        var host = next is not null && Find(next) is { } device ? device.Area : ScreenEdge.Outermost(Screens, side)[0];
        var (width, height) = SizeOf(kind, Screens);
        var (start, end) = host.Along(side);
        var length = side is ScreenSide.Left or ScreenSide.Right ? height : width;
        var along = low ? end - length : start + ((end - start - length) / 2);

        return side switch
        {
            ScreenSide.Left => Put(deviceId, kind, host.Left - width, along),
            ScreenSide.Right => Put(deviceId, kind, host.Right, along),
            ScreenSide.Top => Put(deviceId, kind, along, host.Top - height),
            _ => Put(deviceId, kind, along, host.Bottom),
        };
    }

    /// <summary>
    /// Moves a device with the arrow keys: a step along its edge, at its end around the corner to the next one.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <param name="to">Direction.</param>
    /// <returns>The new layout; the same one when there is no place that way.</returns>
    public DeviceLayout Step(string deviceId, ScreenSide to)
    {
        if (Find(deviceId) is not { } device || Screens.Count == 0)
        {
            return this;
        }

        var step = Math.Max(1, Unit(Screens) / 20);
        var (dx, dy) = to switch
        {
            ScreenSide.Left => (-1, 0),
            ScreenSide.Right => (1, 0),
            ScreenSide.Top => (0, -1),
            _ => (0, 1),
        };
        var reach = Screens.Max(s => s.Right) - Screens.Min(s => s.Left) + Screens.Max(s => s.Bottom) - Screens.Min(s => s.Top) + (2 * SizeOf(PlacedKind.Pc, Screens).Width);

        for (var far = step; far <= reach; far += step)
        {
            var moved = Put(deviceId, device.Kind, device.Area.Left + (dx * far), device.Area.Top + (dy * far));

            if (moved.Find(deviceId) is { } there && ((there.Area.Left - device.Area.Left) * dx) + ((there.Area.Top - device.Area.Top) * dy) > 0)
            {
                return moved;
            }
        }

        return this;
    }

    /// <summary>
    /// Takes a device away.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <returns>The new layout.</returns>
    public DeviceLayout Without(string deviceId) => Of(_me, Screens, [.. Places.Where(p => p.DeviceId != deviceId)]);

    /// <summary>
    /// Gets where the mouse goes over from this PC or from another one. A PC that cannot take it now is passed over to
    /// what stands behind it.
    /// </summary>
    /// <param name="deviceId">The PC it leaves.</param>
    /// <param name="takes">Whether a device can take it when it leaves at that side.</param>
    /// <returns>Parts of its sides.</returns>
    public IReadOnlyList<ScreenExit> ExitsOf(string deviceId, Func<string, ScreenSide, bool> takes)
    {
        IReadOnlyList<ScreenArea> surfaces = deviceId == _me ? Screens : Find(deviceId) is { } device ? [device.Area] : [];
        var exits = new List<ScreenExit>();

        foreach (var surface in surfaces)
        {
            foreach (var side in _sides)
            {
                var (start, end) = surface.Along(side);
                Follow(deviceId, surface, side, surface, start, end, takes, exits);
            }
        }

        return exits;
    }

    /// <summary>
    /// Gets the sides of this PC's screens a device lies at.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <returns>Sides, none when it stands against another PC.</returns>
    public IReadOnlyList<ScreenSide> SidesOf(string deviceId) => Find(deviceId) is { } device
        ? [.. _sides.Where(side => Screens.Any(s => Touches(s, side, device.Area)))]
        : [];

    /// <summary>
    /// Gets what a device lies against; the longest edge when it touches several.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <returns>Null when it has no place.</returns>
    public PlacedAt? Against(string deviceId)
    {
        var pcs = Devices.Where(d => d.Kind == PlacedKind.Pc && d.DeviceId != deviceId).Select(d => d.DeviceId);
        var touching = ExitsOf(_me, (_, _) => true).Where(e => e.To == deviceId).Select(e => (Host: _me, Exit: e)).ToList();

        if (touching.Count == 0)
        {
            touching = [.. pcs.SelectMany(pc => ExitsOf(pc, (_, _) => true).Where(e => e.To == deviceId).Select(e => (Host: pc, Exit: e)))];
        }

        if (touching.Count == 0)
        {
            return null;
        }

        var (host, exit) = touching.MaxBy(t => t.Exit.End - t.Exit.Start);
        var (start, end) = exit.From.Along(exit.Side);
        var middle = (exit.Start + exit.End) / 2.0;
        var part = middle < start + ((end - start) / 3.0) ? -1 : middle > end - ((end - start) / 3.0) ? 1 : 0;
        return new PlacedAt(host, host == _me ? Screens.ToList().IndexOf(exit.From) : -1, exit.Side, part);
    }

    private static int Unit(IReadOnlyList<ScreenArea> screens)
    {
        // Windows has the main screen's corner at 0, 0.
        var main = screens.FirstOrDefault(s => s.Contains(0, 0), screens.Count > 0 ? screens[0] : new ScreenArea(0, 0, 1920, 1080));
        return Math.Max(10, Math.Min(main.Width, main.Height));
    }

    private static PlacedDevice At(DevicePlace place, IReadOnlyList<ScreenArea> screens)
    {
        var (width, height) = SizeOf(place.Kind, screens);

        // A damaged file must not carry it out of the range of numbers.
        var left = Math.Clamp(place.Left, -1_000_000, 1_000_000);
        var top = Math.Clamp(place.Top, -1_000_000, 1_000_000);
        return new PlacedDevice(place.DeviceId, place.Kind, new ScreenArea(left, top, left + width, top + height));
    }

    private static List<PlacedDevice> InOrder(IReadOnlyList<DevicePlace> places, List<PlacedDevice> devices)
    {
        var order = places.Select(p => p.DeviceId).ToList();
        return [.. devices.OrderBy(d => order.IndexOf(d.DeviceId))];
    }

    // Whether an area lies flush against a side, sharing a part of it.
    private static bool Touches(ScreenArea area, ScreenSide side, ScreenArea other)
    {
        var (start, end) = area.Along(side);
        var (otherStart, otherEnd) = other.Along(side);
        var flush = side switch
        {
            ScreenSide.Left => other.Right == area.Left,
            ScreenSide.Right => other.Left == area.Right,
            ScreenSide.Top => other.Bottom == area.Top,
            _ => other.Top == area.Bottom,
        };
        return flush && start < otherEnd && otherStart < end;
    }

    private static IEnumerable<ScreenArea> HostsOf(PlacedKind kind, IEnumerable<PlacedDevice> devices, IReadOnlyList<ScreenArea> screens) => kind == PlacedKind.Pc
        ? screens.Concat(devices.Where(d => d.Kind == PlacedKind.Pc).Select(d => d.Area))
        : screens;

    // Adds what stands well where it is, leaning on the screens or on what was added before.
    private static List<PlacedDevice> AddFirm(List<PlacedDevice> placed, List<PlacedDevice> waiting, IReadOnlyList<ScreenArea> screens)
    {
        while (waiting.Find(Stands) is { } next)
        {
            placed.Add(next);
            waiting.Remove(next);
        }

        return placed;

        bool Stands(PlacedDevice device) => !screens.Concat(placed.Select(p => p.Area)).Any(device.Area.Overlaps)
            && HostsOf(device.Kind, placed, screens).Any(host => _sides.Any(side => Touches(host, side, device.Area)));
    }

    private static List<PlacedDevice> Settle(List<PlacedDevice> placed, List<PlacedDevice> waiting, IReadOnlyList<ScreenArea> screens)
    {
        while (true)
        {
            AddFirm(placed, waiting, screens);

            if (waiting.Count == 0)
            {
                return placed;
            }

            if (Snap(waiting[0], placed, screens) is { } snapped)
            {
                placed.Add(snapped);
            }

            waiting.RemoveAt(0);
        }
    }

    private static PlacedDevice? Snap(PlacedDevice device, List<PlacedDevice> placed, IReadOnlyList<ScreenArea> screens)
    {
        ScreenArea[] taken = [.. screens, .. placed.Select(p => p.Area)];
        var tolerance = Unit(screens) / 30;
        var best = HostsOf(device.Kind, placed, screens)
            .SelectMany(host => _sides.Select(side => Against(device.Area, host, side, taken, tolerance)))
            .OfType<ScreenArea>()
            .OrderBy(area => Square(area.Left - device.Area.Left) + Square(area.Top - device.Area.Top))
            .Cast<ScreenArea?>()
            .FirstOrDefault();
        return best is { } found ? device with { Area = found } : null;

        static long Square(long value) => value * value;
    }

    // The free place at one side of one screen that is nearest to where the device is wanted.
    private static ScreenArea? Against(ScreenArea wanted, ScreenArea host, ScreenSide side, IReadOnlyList<ScreenArea> taken, int tolerance)
    {
        var upright = side is ScreenSide.Left or ScreenSide.Right;
        var length = upright ? wanted.Height : wanted.Width;
        var (start, end) = host.Along(side);

        // Enough of it has to be at the edge for the mouse to find it.
        var share = Math.Max(1, Math.Min(length, end - start) / 3);
        var (low, high) = (start - length + share, end - share);
        var ideal = upright ? wanted.Top : wanted.Left;
        var blocked = taken.Where(t => Place(low) is var strip && (upright ? strip.Left < t.Right && t.Left < strip.Right : strip.Top < t.Bottom && t.Top < strip.Bottom))
            .Select(t => t.Along(side))
            .Select(t => (From: t.Start - length, To: t.End))
            .ToList();

        // In line with the screen when it is nearly so already.
        int[] lined = [start, end - length, start + ((end - start - length) / 2)];
        var places = lined.Where(p => Math.Abs(p - ideal) <= tolerance && Free(p)).OrderBy(p => Math.Abs(p - ideal))
            .Concat(blocked.SelectMany(b => new[] { b.From, b.To }).Append(Math.Clamp(ideal, low, high)).Where(Free).OrderBy(p => Math.Abs(p - ideal)))
            .ToList();
        return places.Count > 0 ? Place(places[0]) : null;

        bool Free(int along) => along >= low && along <= high && blocked.All(b => along <= b.From || along >= b.To);

        ScreenArea Place(int along) => side switch
        {
            ScreenSide.Left => new ScreenArea(host.Left - wanted.Width, along, host.Left, along + wanted.Height),
            ScreenSide.Right => new ScreenArea(host.Right, along, host.Right + wanted.Width, along + wanted.Height),
            ScreenSide.Top => new ScreenArea(along, host.Top - wanted.Height, along + wanted.Width, host.Top),
            _ => new ScreenArea(along, host.Bottom, along + wanted.Width, host.Bottom + wanted.Height),
        };
    }

    private List<PlacedDevice> Firm(List<PlacedDevice> placed, List<PlacedDevice> devices) => AddFirm(placed, [.. devices], Screens);

    private void Follow(string from, ScreenArea surface, ScreenSide side, ScreenArea behind, int start, int end, Func<string, ScreenSide, bool> takes, List<ScreenExit> exits)
    {
        if (from != _me)
        {
            foreach (var screen in Screens.Where(s => Touches(behind, side, s)))
            {
                Add(_me, screen);
            }
        }

        foreach (var device in Devices.Where(d => d.DeviceId != from && Touches(behind, side, d.Area)))
        {
            // Phones are reached from this PC's own screens only.
            if (device.Kind != PlacedKind.Pc && (from != _me || behind != surface))
            {
                continue;
            }

            if (takes(device.DeviceId, side))
            {
                Add(device.DeviceId, device.Area);
            }
            else if (device.Kind == PlacedKind.Pc && Shared(device.Area) is var (first, last) && first < last)
            {
                Follow(from, surface, side, device.Area, first, last, takes, exits);
            }
        }

        void Add(string to, ScreenArea area)
        {
            if (Shared(area) is var (first, last) && first < last)
            {
                exits.Add(new ScreenExit(to, surface, side, first, last, area));
            }
        }

        (int First, int Last) Shared(ScreenArea area)
        {
            var (areaStart, areaEnd) = area.Along(side);
            return (Math.Max(start, areaStart), Math.Min(end, areaEnd));
        }
    }
}
