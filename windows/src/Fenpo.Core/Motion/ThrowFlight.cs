namespace Fenpo.Core.Motion;

/// <summary>
/// The way of a photo thrown from the phone over the PC's screen: it comes in at the bottom where it left the phone's top,
/// keeps its direction, slows down and stays where the screen has room for it.
/// </summary>
public sealed class ThrowFlight
{
    private const double _steepest = 80;

    private readonly double _fromX;
    private readonly double _fromY;
    private readonly double _toX;
    private readonly double _toY;
    private readonly double _fromTurn;
    private readonly double _toTurn;

    /// <summary>
    /// Initializes a new instance of the <see cref="ThrowFlight"/> class. The numbers come from the phone, so any value is
    /// taken as the nearest one that makes sense.
    /// </summary>
    /// <param name="width">Width of the screen's free area.</param>
    /// <param name="height">Its height.</param>
    /// <param name="card">Side of the square the photo turns in.</param>
    /// <param name="x">Where it left the phone's top edge, 0..1 from the left.</param>
    /// <param name="angle">Degrees from straight up, positive to the right.</param>
    /// <param name="speed">Phone screens per second.</param>
    public ThrowFlight(double width, double height, double card, double x, double angle, double speed)
    {
        angle = Math.Clamp(Finite(angle), -_steepest, _steepest);
        speed = Math.Clamp(Finite(speed), 0.5, 8);
        var half = card / 2;
        _fromX = Inside(Math.Clamp(Finite(x), 0, 1) * width, half, width);
        _fromY = height + half;
        var rise = height * Math.Clamp(0.4 + (speed * 0.06), 0.45, 0.8);
        _toY = Inside(height - rise, half, height);
        _toX = Inside(_fromX + (Math.Tan(angle * Math.PI / 180) * (_fromY - _toY)), half, width);
        _fromTurn = angle * 0.6;
        _toTurn = Math.Clamp(angle / 12, -4, 4);
        Length = TimeSpan.FromMilliseconds(Math.Clamp(1050 - (speed * 80), 500, 1000));
    }

    /// <summary>
    /// Gets how long it flies.
    /// </summary>
    public TimeSpan Length { get; }

    /// <summary>
    /// Gets where it is.
    /// </summary>
    /// <param name="time">Time since it came in.</param>
    /// <returns>Its centre from the area's top left corner, how far it is turned in degrees, and its size, 1 at the end.</returns>
    public (double X, double Y, double Turn, double Scale) At(TimeSpan time)
    {
        var left = 1 - Math.Clamp(time / Length, 0, 1);
        var way = 1 - (left * left * left);
        return (_fromX + ((_toX - _fromX) * way), _fromY + ((_toY - _fromY) * way), _fromTurn + ((_toTurn - _fromTurn) * way), 0.6 + (0.4 * way));
    }

    private static double Finite(double value) => double.IsFinite(value) ? value : 0;

    private static double Inside(double at, double half, double length) => length <= half * 2 ? length / 2 : Math.Clamp(at, half, length - half);
}
