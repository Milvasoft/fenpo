namespace Fenpo.Core.Input;

/// <summary>
/// A side of a screen.
/// </summary>
public enum ScreenSide
{
    /// <summary>No side.</summary>
    None,

    /// <summary>Left.</summary>
    Left,

    /// <summary>Right.</summary>
    Right,

    /// <summary>Top.</summary>
    Top,

    /// <summary>Bottom.</summary>
    Bottom,
}

/// <summary>
/// A screen in Windows' coordinates.
/// </summary>
/// <param name="Left">Left.</param>
/// <param name="Top">Top.</param>
/// <param name="Right">Right, not part of it.</param>
/// <param name="Bottom">Bottom, not part of it.</param>
public readonly record struct ScreenArea(int Left, int Top, int Right, int Bottom)
{
    /// <summary>
    /// Gets how wide it is.
    /// </summary>
    public int Width => Right - Left;

    /// <summary>
    /// Gets how high it is.
    /// </summary>
    public int Height => Bottom - Top;

    /// <summary>
    /// Tells whether a point is on it.
    /// </summary>
    /// <param name="x">From the left.</param>
    /// <param name="y">From the top.</param>
    /// <returns>True when it is.</returns>
    public bool Contains(double x, double y) => x >= Left && x < Right && y >= Top && y < Bottom;

    /// <summary>
    /// Tells whether two areas share more than an edge.
    /// </summary>
    /// <param name="other">The other one.</param>
    /// <returns>True when they do.</returns>
    public bool Overlaps(ScreenArea other) => Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;

    /// <summary>
    /// Gets where a side begins and ends: from the top for the left and right, from the left for the others.
    /// </summary>
    /// <param name="side">Side.</param>
    /// <returns>Both ends; the last one is not part of it.</returns>
    public (int Start, int End) Along(ScreenSide side) => side is ScreenSide.Left or ScreenSide.Right ? (Top, Bottom) : (Left, Right);

    /// <summary>
    /// Gets a point a little inside of a side.
    /// </summary>
    /// <param name="side">Side.</param>
    /// <param name="along">Place on that side, in Windows' coordinates.</param>
    /// <returns>The point.</returns>
    public (int X, int Y) Inside(ScreenSide side, int along)
    {
        const int depth = 4;
        var (start, end) = Along(side);
        var at = Math.Clamp(along, start, Math.Max(start, end - 1));

        return side switch
        {
            ScreenSide.Left => (Left + depth, at),
            ScreenSide.Right => (Right - 1 - depth, at),
            ScreenSide.Top => (at, Top + depth),
            _ => (at, Bottom - 1 - depth),
        };
    }

    /// <summary>
    /// Gets how far a point is out at a side.
    /// </summary>
    /// <param name="side">Side.</param>
    /// <param name="x">From the left.</param>
    /// <param name="y">From the top.</param>
    /// <returns>Pixels; 0 on the last row or column, less inside.</returns>
    public int Beyond(ScreenSide side, int x, int y) => side switch
    {
        ScreenSide.Left => Left - x,
        ScreenSide.Right => x - (Right - 1),
        ScreenSide.Top => Top - y,
        _ => y - (Bottom - 1),
    };
}

/// <summary>
/// A part of a screen's side that leads to something.
/// </summary>
/// <param name="To">Id of the device there.</param>
/// <param name="From">The screen it leaves.</param>
/// <param name="Side">The side it leaves at.</param>
/// <param name="Start">Where the part begins on that side, in Windows' coordinates.</param>
/// <param name="End">Where it ends, not part of it.</param>
/// <param name="Target">The area it leads to.</param>
public sealed record ScreenExit(string To, ScreenArea From, ScreenSide Side, int Start, int End, ScreenArea Target)
{
    /// <summary>
    /// Gets the place on the device's side.
    /// </summary>
    /// <param name="along">Place on this side, in Windows' coordinates.</param>
    /// <returns>0 to 1, from the top or from the left.</returns>
    public double At(int along)
    {
        var (start, end) = Target.Along(Side);
        return Math.Clamp((along - start) / (double)Math.Max(1, end - start), 0, 1);
    }

    /// <summary>
    /// Gets where the pointer comes back to.
    /// </summary>
    /// <param name="at">Place on the device's side, 0 to 1.</param>
    /// <returns>A place a little inside of this part.</returns>
    public (int X, int Y) Back(double at)
    {
        var (start, end) = Target.Along(Side);
        var along = start + (int)Math.Round((double.IsFinite(at) ? Math.Clamp(at, 0, 1) : 0.5) * (end - start));
        return From.Inside(Side, Math.Clamp(along, Start, Math.Max(Start, End - 1)));
    }

    /// <summary>
    /// Gets where the pointer comes back to when nobody says where it was.
    /// </summary>
    /// <returns>A place a little inside of the middle of this part.</returns>
    public (int X, int Y) Middle() => From.Inside(Side, Start + ((End - Start) / 2));
}

/// <summary>
/// The pointer leaves.
/// </summary>
/// <param name="Exit">Where.</param>
/// <param name="At">Place on the device's side, 0 to 1.</param>
public sealed record EdgeCrossing(ScreenExit Exit, double At);

/// <summary>
/// Tells when the user pushes the mouse out of the screens where something stands: it has to go on against the edge, so
/// that reaching for a scroll bar or a window's corner does not send it away.
/// </summary>
public sealed class ScreenEdge
{
    /// <summary>
    /// How far the mouse has to go on, in pixels.
    /// </summary>
    public const int Push = 120;

    private static readonly TimeSpan _within = TimeSpan.FromMilliseconds(400);
    private static readonly ScreenSide[] _sides = [ScreenSide.Left, ScreenSide.Right, ScreenSide.Top, ScreenSide.Bottom];

    private ScreenExit? _exit;
    private double _pushed;
    private TimeSpan _since;

    /// <summary>
    /// Gets the side across from one.
    /// </summary>
    /// <param name="side">Side.</param>
    /// <returns>The opposite side.</returns>
    public static ScreenSide Opposite(ScreenSide side) => side switch
    {
        ScreenSide.Left => ScreenSide.Right,
        ScreenSide.Right => ScreenSide.Left,
        ScreenSide.Top => ScreenSide.Bottom,
        ScreenSide.Bottom => ScreenSide.Top,
        _ => ScreenSide.None,
    };

    /// <summary>
    /// Gets the screens that are farthest out at a side.
    /// </summary>
    /// <param name="screens">All screens.</param>
    /// <param name="side">Side.</param>
    /// <returns>At least one when there is a screen.</returns>
    public static IReadOnlyList<ScreenArea> Outermost(IReadOnlyList<ScreenArea> screens, ScreenSide side)
    {
        if (screens.Count == 0)
        {
            return [];
        }

        // How far out a screen is, as seen from the point 0, 0.
        var farthest = screens.Min(s => s.Beyond(side, 0, 0));
        return [.. screens.Where(s => s.Beyond(side, 0, 0) == farthest)];
    }

    /// <summary>
    /// Adds a move that Windows is about to make.
    /// </summary>
    /// <param name="exits">Where it may leave.</param>
    /// <param name="screens">All screens.</param>
    /// <param name="fromX">Where the pointer is.</param>
    /// <param name="fromY">Height.</param>
    /// <param name="x">Where it would go; outside of the screens when it is pushed against an edge.</param>
    /// <param name="y">Height.</param>
    /// <param name="buttonDown">Whether a mouse button is held; dragging stays here.</param>
    /// <param name="now">Time from any fixed start.</param>
    /// <returns>Where it leaves, or null while it stays.</returns>
    public EdgeCrossing? Move(IReadOnlyList<ScreenExit> exits, IReadOnlyList<ScreenArea> screens, int fromX, int fromY, int x, int y, bool buttonDown, TimeSpan now)
    {
        if (buttonDown || exits.Count == 0)
        {
            _exit = null;
            return null;
        }

        if (screens.Any(s => s.Contains(x, y)))
        {
            // Along the edge it goes on, away from it starts again.
            if (_exit is { } last && last.From.Beyond(last.Side, x, y) < 0)
            {
                _exit = null;
            }

            return null;
        }

        if (ExitAt(exits, screens, fromX, fromY, x, y) is not { } exit)
        {
            _exit = null;
            return null;
        }

        if (_exit != exit || now - _since > _within)
        {
            (_exit, _pushed, _since) = (exit, 0, now);
        }

        _pushed += exit.From.Beyond(exit.Side, x, y);

        if (_pushed < Push)
        {
            return null;
        }

        _exit = null;
        return new EdgeCrossing(exit, exit.At(AlongOf(exit.From, exit.Side, x, y)));
    }

    private static int AlongOf(ScreenArea screen, ScreenSide side, int x, int y)
    {
        var (start, end) = screen.Along(side);
        return Math.Clamp(side is ScreenSide.Left or ScreenSide.Right ? y : x, start, Math.Max(start, end - 1));
    }

    // Pushed into a corner, the side it is pushed against harder comes first.
    private static ScreenExit? ExitAt(IReadOnlyList<ScreenExit> exits, IReadOnlyList<ScreenArea> screens, int fromX, int fromY, int x, int y)
    {
        var here = screens.FirstOrDefault(s => s.Contains(fromX, fromY));

        return _sides
            .Where(side => here != default && here.Beyond(side, x, y) > 0)
            .OrderByDescending(side => here.Beyond(side, x, y))
            .Select(side => (Side: side, Along: AlongOf(here, side, x, y)))
            .Select(at => exits.FirstOrDefault(e => e.Side == at.Side && e.From == here && at.Along >= e.Start && at.Along < e.End))
            .FirstOrDefault(e => e is not null);
    }
}
