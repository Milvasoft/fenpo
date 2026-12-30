namespace Fenpo.Core.Input;

/// <summary>
/// The side of the PC's screens the phone lies at.
/// </summary>
public enum PhoneSide
{
    /// <summary>The mouse never goes to the phone.</summary>
    None,

    /// <summary>Left of the PC's leftmost screen.</summary>
    Left,

    /// <summary>Right of the PC's rightmost screen.</summary>
    Right,
}

/// <summary>
/// A screen in Windows' coordinates.
/// </summary>
/// <param name="Left">Left.</param>
/// <param name="Top">Top.</param>
/// <param name="Right">Right, not part of it.</param>
/// <param name="Bottom">Bottom, not part of it.</param>
public readonly record struct ScreenArea(int Left, int Top, int Right, int Bottom);

/// <summary>
/// Tells when the user pushes the mouse out of the PC's screens on the phone's side: it has to go on against the edge,
/// so that reaching for a scroll bar or a window's corner does not send it to the phone.
/// </summary>
public sealed class ScreenEdge
{
    /// <summary>
    /// How far the mouse has to go on, in pixels.
    /// </summary>
    public const int Push = 120;

    private static readonly TimeSpan _within = TimeSpan.FromMilliseconds(400);

    private double _pushed;
    private TimeSpan _since;

    /// <summary>
    /// Adds a move that Windows is about to make.
    /// </summary>
    /// <param name="side">The phone's side.</param>
    /// <param name="screens">All screens.</param>
    /// <param name="x">Where the pointer would go; outside of the screens when it is pushed against an edge.</param>
    /// <param name="y">Height.</param>
    /// <param name="buttonDown">Whether a mouse button is held; dragging stays on the PC.</param>
    /// <param name="now">Time from any fixed start.</param>
    /// <returns>The height from 0 to 1 at which it leaves, or null while it stays.</returns>
    public double? Move(PhoneSide side, IReadOnlyList<ScreenArea> screens, int x, int y, bool buttonDown, TimeSpan now)
    {
        if (side == PhoneSide.None || screens.Count == 0 || buttonDown)
        {
            _pushed = 0;
            return null;
        }

        var edge = side == PhoneSide.Left ? screens.Min(s => s.Left) : screens.Max(s => s.Right) - 1;
        var screen = screens.FirstOrDefault(s => (side == PhoneSide.Left ? s.Left == edge : s.Right - 1 == edge) && y >= s.Top && y < s.Bottom);
        var beyond = side == PhoneSide.Left ? edge - x : x - edge;

        if (beyond <= 0 || screen == default)
        {
            if (beyond < 0)
            {
                _pushed = 0;
            }

            return null;
        }

        if (_pushed == 0 || now - _since > _within)
        {
            _pushed = 0;
            _since = now;
        }

        _pushed += beyond;

        if (_pushed < Push)
        {
            return null;
        }

        _pushed = 0;
        return Math.Clamp((y - screen.Top) / (double)(screen.Bottom - screen.Top), 0, 1);
    }

    /// <summary>
    /// Where the pointer comes back to when it left the phone.
    /// </summary>
    /// <param name="side">The phone's side.</param>
    /// <param name="screens">All screens.</param>
    /// <param name="y">Height from 0 to 1.</param>
    /// <returns>A place a little inside of the edge.</returns>
    public static (int X, int Y) Back(PhoneSide side, IReadOnlyList<ScreenArea> screens, double y)
    {
        var screen = side == PhoneSide.Left ? screens.MinBy(s => s.Left) : screens.MaxBy(s => s.Right);
        return (side == PhoneSide.Left ? screen.Left + 4 : screen.Right - 5, screen.Top + (int)(Math.Clamp(y, 0, 1) * (screen.Bottom - screen.Top - 1)));
    }
}
