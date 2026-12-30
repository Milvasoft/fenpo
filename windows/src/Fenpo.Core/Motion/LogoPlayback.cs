namespace Fenpo.Core.Motion;

/// <summary>
/// Which frame of the logo animation to show: it plays once and rests on the logo. While waiting it rests for a moment,
/// fades out and starts again, because the file begins empty and a plain loop would cut from the logo to nothing.
/// </summary>
/// <param name="Frame">Frame of the animation.</param>
/// <param name="Opacity">Opacity of the whole logo, 0 to 1.</param>
/// <param name="IsFinished">Nothing changes any more.</param>
public readonly record struct LogoPlayback(double Frame, double Opacity, bool IsFinished)
{
    /// <summary>A wait shorter than this shows no logo, so it does not flash.</summary>
    public static readonly TimeSpan WaitDelay = TimeSpan.FromMilliseconds(250);

    /// <summary>How long the finished logo rests between two rounds.</summary>
    public static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(700);

    /// <summary>How long the logo takes to fade before the next round.</summary>
    public static readonly TimeSpan Fade = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// Gets what to show at a time.
    /// </summary>
    /// <param name="animation">The animation.</param>
    /// <param name="elapsed">Time since it was started.</param>
    /// <param name="waiting">True while something is awaited: shown after <see cref="WaitDelay"/> and repeated.</param>
    /// <returns>Frame and opacity.</returns>
    public static LogoPlayback At(ShapeAnimation animation, TimeSpan elapsed, bool waiting)
    {
        var play = TimeSpan.FromSeconds(animation.LastFrame / animation.FrameRate);

        if (!waiting)
        {
            return elapsed >= play ? new LogoPlayback(animation.LastFrame, 1, true) : new LogoPlayback(elapsed.TotalSeconds * animation.FrameRate, 1, false);
        }

        if (elapsed < WaitDelay)
        {
            return new LogoPlayback(0, 0, false);
        }

        var time = TimeSpan.FromTicks((elapsed - WaitDelay).Ticks % (play + Rest + Fade).Ticks);

        if (time < play)
        {
            return new LogoPlayback(time.TotalSeconds * animation.FrameRate, 1, false);
        }

        var fading = time - play - Rest;
        return new LogoPlayback(animation.LastFrame, fading <= TimeSpan.Zero ? 1 : 1 - (fading / Fade), false);
    }
}
