using Fenpo.Core.Input;

namespace Fenpo.Core.Peers;

/// <summary>
/// The pointer of another PC's mouse on this PC's screens: it moves by what the mouse did there, stays on the screens and
/// tells when the user pushes it out at a side.
/// </summary>
public sealed class PeerCursor
{
    private readonly IReadOnlyList<ScreenArea> _screens;
    private readonly PhoneSide _home;
    private readonly bool _more;
    private readonly ScreenEdge _left = new();
    private readonly ScreenEdge _right = new();
    private double _x;
    private double _y;

    /// <summary>
    /// Initializes a new instance of the <see cref="PeerCursor"/> class.
    /// </summary>
    /// <param name="screens">This PC's screens, at least one.</param>
    /// <param name="home">The side it comes in at; none when it stays here until the other PC ends it.</param>
    /// <param name="height">Height it comes in at, 0 to 1.</param>
    /// <param name="more">Whether it may leave at the other side too.</param>
    public PeerCursor(IReadOnlyList<ScreenArea> screens, PhoneSide home, double height, bool more)
    {
        _screens = screens;
        _home = home;
        _more = more;
        (_x, _y) = home == PhoneSide.None ? ((screens[0].Left + screens[0].Right) / 2, (screens[0].Top + screens[0].Bottom) / 2) : ScreenEdge.Back(home, screens, double.IsFinite(height) ? height : 0.5);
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
    /// <returns>The side and the height it leaves at, or null while it stays.</returns>
    public (PhoneSide Side, double Height)? Move(double dx, double dy, bool buttonDown, TimeSpan now)
    {
        if (!double.IsFinite(dx) || !double.IsFinite(dy))
        {
            return null;
        }

        var (x, y) = (_x + dx, _y + dy);

        // Pushed against a side of all screens, as Windows tells it of the PC's own mouse.
        foreach (var (side, edge) in new[] { (PhoneSide.Left, _left), (PhoneSide.Right, _right) })
        {
            if (Leaves(side) && edge.Move(side, _screens, (int)Math.Round(x), (int)Math.Round(y), buttonDown, now) is { } height)
            {
                return (side, height);
            }
        }

        if (!Inside(x, y))
        {
            // Along the edge of the screen it is on, the way Windows' own pointer slides.
            var here = _screens.FirstOrDefault(s => Contains(s, _x, _y), _screens[0]);
            x = Math.Clamp(x, here.Left, here.Right - 1);
            y = Math.Clamp(y, here.Top, here.Bottom - 1);
        }

        (_x, _y) = (x, y);
        return null;
    }

    private static bool Contains(ScreenArea screen, double x, double y) => x >= screen.Left && x < screen.Right && y >= screen.Top && y < screen.Bottom;

    private bool Leaves(PhoneSide side) => _home != PhoneSide.None && (side == _home || _more);

    private bool Inside(double x, double y) => _screens.Any(s => Contains(s, x, y));
}
