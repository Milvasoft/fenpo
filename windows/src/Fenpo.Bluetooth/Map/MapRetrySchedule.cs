namespace Fenpo.Bluetooth.Map;

/// <summary>
/// How long to wait before asking the phone for message access again. The first minutes are quick, for a user who is
/// just turning on "Show Message Notifications"; a phone that keeps refusing is then asked less and less often, since
/// every try is a classic Bluetooth connection that costs both batteries.
/// </summary>
public sealed class MapRetrySchedule
{
    /// <summary>Quick tries before the waits grow.</summary>
    public const int QuickTries = 6;

    /// <summary>Wait between the quick tries.</summary>
    public static readonly TimeSpan QuickDelay = TimeSpan.FromSeconds(20);

    /// <summary>Longest wait.</summary>
    public static readonly TimeSpan LongestDelay = TimeSpan.FromMinutes(10);

    private int _tries;

    /// <summary>
    /// Gets the wait before the next try and counts it.
    /// </summary>
    /// <returns>The wait.</returns>
    public TimeSpan Next()
    {
        var slowTries = Interlocked.Increment(ref _tries) - QuickTries;

        if (slowTries <= 0)
        {
            return QuickDelay;
        }

        var delay = QuickDelay * Math.Pow(2, Math.Min(slowTries, 10));
        return delay < LongestDelay ? delay : LongestDelay;
    }

    /// <summary>
    /// Starts over with quick tries: access worked, another phone is used or the user is looking at the messages.
    /// </summary>
    public void Reset() => Interlocked.Exchange(ref _tries, 0);
}
