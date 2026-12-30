namespace Fenpo.Bluetooth.AppChannel;

/// <summary>
/// How long to wait before trying to start the Fenpo channel again: soon at first, since Bluetooth is often only a few
/// seconds late after logon, then once a minute.
/// </summary>
public sealed class ChannelRetrySchedule
{
    /// <summary>Wait between tries in the long run.</summary>
    public static readonly TimeSpan LongestDelay = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan _firstDelay = TimeSpan.FromSeconds(5);

    private int _tries;

    /// <summary>
    /// Gets the wait before the next try and counts it: 5, 10, 20, 40 and then always 60 seconds.
    /// </summary>
    /// <returns>The wait.</returns>
    public TimeSpan Next()
    {
        var delay = _firstDelay * Math.Pow(2, Math.Min(_tries++, 10));
        return delay < LongestDelay ? delay : LongestDelay;
    }

    /// <summary>
    /// Starts over: the channel ran, or something happened that makes a start likely.
    /// </summary>
    public void Reset() => _tries = 0;
}
