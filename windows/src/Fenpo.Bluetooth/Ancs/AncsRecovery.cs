namespace Fenpo.Bluetooth.Ancs;

/// <summary>
/// What to do after the iPhone refused the ANCS subscription.
/// </summary>
public enum AncsRecoveryStep
{
    /// <summary>Subscribe again on the same services.</summary>
    Retry,

    /// <summary>Discover the services again, then subscribe.</summary>
    Rediscover,

    /// <summary>Let go of the phone and open it again, then subscribe.</summary>
    Reopen,
}

/// <summary>
/// The way out of a refused ANCS subscription. The iPhone sometimes answers 0x0E although notification sharing is on,
/// and then keeps refusing on the same services for as long as the link stays: up to nine hours without notifications,
/// until the phone happened to reconnect. So the services are renewed early. Where sharing really is off, the plain
/// tries go on for a user who turns it on, and the heavier steps become rare.
/// </summary>
public sealed class AncsRecovery
{
    private static readonly TimeSpan _interval = TimeSpan.FromSeconds(15);
    private const int _rediscoverEvery = 40;
    private const int _reopenEvery = 120;
    private int _refusals;

    /// <summary>
    /// Counts a refusal and gets the next step.
    /// </summary>
    /// <returns>The step and how long to wait before it.</returns>
    public (AncsRecoveryStep Step, TimeSpan Delay) Next()
    {
        var refusals = Interlocked.Increment(ref _refusals);

        return refusals switch
        {
            1 => (AncsRecoveryStep.Retry, TimeSpan.FromSeconds(5)),
            2 => (AncsRecoveryStep.Rediscover, TimeSpan.FromSeconds(5)),
            3 => (AncsRecoveryStep.Reopen, TimeSpan.FromSeconds(10)),
            _ when refusals % _reopenEvery == 0 => (AncsRecoveryStep.Reopen, _interval),
            _ when refusals % _rediscoverEvery == 0 => (AncsRecoveryStep.Rediscover, _interval),
            _ => (AncsRecoveryStep.Retry, _interval),
        };
    }

    /// <summary>
    /// Starts over after the subscription worked.
    /// </summary>
    public void Reset() => Interlocked.Exchange(ref _refusals, 0);
}
