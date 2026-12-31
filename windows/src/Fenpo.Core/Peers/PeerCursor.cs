using Fenpo.Core.Input;

namespace Fenpo.Core.Peers;

/// <summary>
/// A part of this PC's side where the pointer of another PC's mouse may leave.
/// </summary>
/// <param name="Side">Side.</param>
/// <param name="From">Where it begins, 0 to 1 from the top or from the left.</param>
/// <param name="To">Where it ends.</param>
public readonly record struct PeerWay(ScreenSide Side, double From, double To);

/// <summary>
/// The pointer of another PC's mouse on this PC's screens: it moves by what the mouse did there, stays on the screens and
/// tells when the user pushes it out where something stands.
/// </summary>
public sealed class PeerCursor
{
    private readonly IReadOnlyList<ScreenArea> _screens;
    private readonly IReadOnlyList<ScreenExit> _exits;
    private readonly ScreenEdge _edge = new();
    private double _x;
    private double _y;

    /// <summary>
    /// Initializes a new instance of the <see cref="PeerCursor"/> class.
    /// </summary>
    /// <param name="screens">This PC's screens, at least one.</param>
    /// <param name="home">The side it comes in at; none when it stays here until the other PC ends it.</param>
    /// <param name="at">Place on that side, 0 to 1 from the top or from the left.</param>
    /// <param name="ways">Where it may leave; empty when it stays.</param>
    public PeerCursor(IReadOnlyList<ScreenArea> screens, ScreenSide home, double at, IReadOnlyList<PeerWay> ways)
    {
        _screens = screens;
        _exits = [.. ways.Where(w => w.Side != ScreenSide.None && w.From < w.To).SelectMany(w => ScreenEdge.Outermost(screens, w.Side).Select(s => ExitOf(s, w)))];

        if (home == ScreenSide.None)
        {
            (_x, _y) = ((screens[0].Left + screens[0].Right) / 2, (screens[0].Top + screens[0].Bottom) / 2);
        }
        else
        {
            var screen = ScreenEdge.Outermost(screens, home)[0];
            (_x, _y) = screen.Inside(home, Along(screen, home, double.IsFinite(at) ? at : 0.5));
        }
    }

    /// <summary>
    /// Gets where it is.
    /// </summary>
    public (int X, int Y) At => ((int)Math.Round(_x), (int)Math.Round(_y));

    /// <summary>
    /// Goes on from another place, because this PC's own mouse was moved too.
    /// </summary>
    /// <param name="x">Place from the left.</param>
    /// <param name="y">From the top.</param>
    public void Put(int x, int y) => (_x, _y) = (x, y);

    /// <summary>
    /// Moves it.
    /// </summary>
    /// <param name="dx">Right, in pixels.</param>
    /// <param name="dy">Down.</param>
    /// <param name="buttonDown">Whether a button is held; a drag stays here.</param>
    /// <param name="now">Time from any fixed start.</param>
    /// <returns>The side and the place on it, or null while it stays.</returns>
    public (ScreenSide Side, double At)? Move(double dx, double dy, bool buttonDown, TimeSpan now)
    {
        if (!double.IsFinite(dx) || !double.IsFinite(dy))
        {
            return null;
        }

        var (x, y) = (_x + dx, _y + dy);

        // Pushed against a side of all screens, as Windows tells it of the PC's own mouse.
        if (_edge.Move(_exits, _screens, At.X, At.Y, (int)Math.Round(x), (int)Math.Round(y), buttonDown, now) is { } crossing)
        {
            return (crossing.Exit.Side, crossing.At);
        }

        if (!Inside(x, y))
        {
            // Along the edge of the screen it is on, the way Windows' own pointer slides.
            var here = _screens.FirstOrDefault(s => s.Contains(_x, _y), _screens[0]);
            x = Math.Clamp(x, here.Left, here.Right - 1);
            y = Math.Clamp(y, here.Top, here.Bottom - 1);
        }

        (_x, _y) = (x, y);
        return null;
    }

    private static int Along(ScreenArea screen, ScreenSide side, double at)
    {
        var (start, end) = screen.Along(side);
        return start + (int)(Math.Clamp(at, 0, 1) * (end - start - 1));
    }

    // Leads out of the screen itself: the place on it is what the other PC is told.
    private static ScreenExit ExitOf(ScreenArea screen, PeerWay way) => new(string.Empty, screen, way.Side, Along(screen, way.Side, way.From), Along(screen, way.Side, way.To) + 1, screen);

    private bool Inside(double x, double y) => _screens.Any(s => s.Contains(x, y));
}
