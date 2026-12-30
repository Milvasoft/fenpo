namespace Fenpo.Core.Health;

/// <summary>
/// What to do after a look at the window.
/// </summary>
public enum HangStep
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>The window has not answered for a while: write it down.</summary>
    Noted,

    /// <summary>The window will not come back by itself: start again. Said at every look until it answers.</summary>
    Restart,

    /// <summary>The window answers again after <see cref="Noted"/>.</summary>
    Recovered,
}

/// <summary>
/// Decides from regular looks at the window whether it hangs. It counts looks instead of time: a PC that slept, or a
/// process Windows held still, did not look either, so nothing is counted.
/// </summary>
/// <param name="noteAfter">Looks without an answer until it is written down.</param>
/// <param name="restartAfter">Looks without an answer until Fenpo starts again.</param>
public sealed class HangWatch(int noteAfter, int restartAfter)
{
    private readonly int _noteAfter = noteAfter;
    private readonly int _restartAfter = restartAfter;

    /// <summary>
    /// How long after a restart because of a hanging window Fenpo does not start itself again: a window that hangs at
    /// every start would otherwise go on for ever.
    /// </summary>
    public static readonly TimeSpan RestartsApart = TimeSpan.FromHours(1);

    /// <summary>
    /// Gets how many looks in a row had no answer.
    /// </summary>
    public int Missed { get; private set; }

    /// <summary>
    /// Whether Fenpo may start itself again.
    /// </summary>
    /// <param name="last">When it last did, or null.</param>
    /// <param name="now">Now.</param>
    /// <returns>False within <see cref="RestartsApart"/>. A time in the future (the clock was put back) does not count.</returns>
    public static bool MayRestart(DateTimeOffset? last, DateTimeOffset now) => last is not { } at || at > now || now - at >= RestartsApart;

    /// <summary>
    /// Takes in one look.
    /// </summary>
    /// <param name="answered">Whether the window answered since the last look.</param>
    /// <returns>What to do.</returns>
    public HangStep Look(bool answered)
    {
        if (answered)
        {
            var hung = Missed >= _noteAfter;
            Missed = 0;
            return hung ? HangStep.Recovered : HangStep.None;
        }

        Missed++;
        return Missed >= _restartAfter ? HangStep.Restart : Missed == _noteAfter ? HangStep.Noted : HangStep.None;
    }
}
