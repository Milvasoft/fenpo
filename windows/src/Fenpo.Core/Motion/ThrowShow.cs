namespace Fenpo.Core.Motion;

/// <summary>
/// What is drawn around a thrown photo.
/// </summary>
public enum ThrowShape
{
    /// <summary>A round dot.</summary>
    Dot,

    /// <summary>A seed of Fenpo's logo, its tip up.</summary>
    Seed,

    /// <summary>A circle's outline.</summary>
    Ring,

    /// <summary>A paper plane, its nose up. Has its own colours.</summary>
    Plane,

    /// <summary>A balloon with its string; the string ends at the shape's lower edge. Has its own colours.</summary>
    Balloon,
}

/// <summary>
/// Colours of Fenpo's palette (design dictionary).
/// </summary>
public enum ThrowInk
{
    /// <summary>Çiçek.</summary>
    Bloom,

    /// <summary>Alacakaranlık.</summary>
    Dusk,

    /// <summary>Yaprak.</summary>
    Leaf,

    /// <summary>The logo's light core.</summary>
    Cream,
}

/// <summary>
/// Where the photo is and how it looks.
/// </summary>
/// <param name="X">Its centre from the area's left.</param>
/// <param name="Y">Its centre from the area's top.</param>
/// <param name="Turn">Degrees, clockwise.</param>
/// <param name="ScaleX">Width, 1 at the end.</param>
/// <param name="ScaleY">Height, 1 at the end.</param>
/// <param name="Opacity">1 at the end.</param>
public readonly record struct ThrowPose(double X, double Y, double Turn, double ScaleX, double ScaleY, double Opacity = 1);

/// <summary>
/// One shape behind the photo.
/// </summary>
/// <param name="Shape">What.</param>
/// <param name="Ink">Its colour.</param>
/// <param name="X">Its centre from the area's left.</param>
/// <param name="Y">Its centre from the area's top.</param>
/// <param name="Size">Side of the square it fills.</param>
/// <param name="Turn">Degrees, clockwise.</param>
/// <param name="Opacity">0..1.</param>
public readonly record struct ThrowSprite(ThrowShape Shape, ThrowInk Ink, double X, double Y, double Size, double Turn, double Opacity);

/// <summary>
/// How a thrown photo comes in. A function of time only, so the window just draws it and the tests can look at any moment.
/// A new animation is one more of these, a line in <see cref="ThrowAnimations"/> and its name in the string files.
/// </summary>
/// <param name="flight">The way the phone gave it.</param>
/// <param name="stage">The room it has.</param>
public abstract class ThrowShow(ThrowFlight flight, ThrowStage stage)
{
    /// <summary>
    /// Gets the way the phone gave it.
    /// </summary>
    protected ThrowFlight Flight { get; } = flight;

    /// <summary>
    /// Gets the room it has.
    /// </summary>
    protected ThrowStage Stage { get; } = stage;

    /// <summary>
    /// Gets when the photo rests.
    /// </summary>
    public virtual TimeSpan Length => Flight.Length;

    /// <summary>
    /// Gets when the last shape is gone; not before <see cref="Length"/>.
    /// </summary>
    public virtual TimeSpan End => Length;

    /// <summary>
    /// Gets the scene the graphics card draws around the photo: an entry point in ThrowScenes.hlsl. Without a graphics card
    /// the photo moves the same way with the shapes of <see cref="Draw"/>, if it has any.
    /// </summary>
    public virtual string? Scene => null;

    /// <summary>
    /// Gets where the photo is.
    /// </summary>
    /// <param name="time">Time since it came in.</param>
    /// <returns>Its place and look.</returns>
    public virtual ThrowPose At(TimeSpan time)
    {
        var (x, y, turn, scale) = Flight.At(time);
        return new ThrowPose(x, y, turn, scale, scale);
    }

    /// <summary>
    /// Adds the shapes to draw behind the photo.
    /// </summary>
    /// <param name="time">Time since it came in.</param>
    /// <param name="into">Where they go.</param>
    public virtual void Draw(TimeSpan time, List<ThrowSprite> into)
    {
    }

    /// <summary>
    /// How far a part of the time is over.
    /// </summary>
    /// <param name="time">Now.</param>
    /// <param name="from">Milliseconds at its start.</param>
    /// <param name="to">Milliseconds at its end.</param>
    /// <returns>0..1.</returns>
    protected static double Part(TimeSpan time, double from, double to) => Math.Clamp((time.TotalMilliseconds - from) / (to - from), 0, 1);

    /// <summary>Slows down at the end.</summary>
    /// <param name="part">0..1.</param>
    /// <returns>0..1.</returns>
    protected static double Out(double part) => 1 - Math.Pow(1 - part, 3);

    /// <summary>Slow at both ends.</summary>
    /// <param name="part">0..1.</param>
    /// <returns>0..1.</returns>
    protected static double Smooth(double part) => part * part * (3 - (2 * part));

    /// <summary>Goes a little past the end and comes back.</summary>
    /// <param name="part">0..1.</param>
    /// <returns>1 at the end.</returns>
    protected static double Over(double part)
    {
        const double past = 1.4;
        var left = part - 1;
        return 1 + ((past + 1) * left * left * left) + (past * left * left);
    }

    /// <summary>
    /// A number that looks random but is the same each time it is asked for, so a shape does not jump between two pictures.
    /// </summary>
    /// <param name="index">Which shape.</param>
    /// <param name="salt">Which of its numbers.</param>
    /// <returns>0..1.</returns>
    protected static double Chance(int index, int salt)
    {
        var value = Math.Sin((index * 12.9898) + (salt * 78.233)) * 43758.5453;
        return value - Math.Floor(value);
    }
}

/// <summary>
/// The free area of the screen.
/// </summary>
/// <param name="Width">Its width.</param>
/// <param name="Height">Its height.</param>
/// <param name="Card">Side of the square the photo turns in; the shapes' sizes follow it.</param>
public readonly record struct ThrowStage(double Width, double Height, double Card);
