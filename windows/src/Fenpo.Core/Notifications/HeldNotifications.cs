namespace Fenpo.Core.Notifications;

/// <summary>
/// Which of the PC's notifications a phone gets that was away when they came: the newest ones of the last hours, not a
/// whole day's worth at once.
/// </summary>
public static class HeldNotifications
{
    /// <summary>
    /// How many are sent at most.
    /// </summary>
    public const int Most = 20;

    private static readonly TimeSpan _longest = TimeSpan.FromHours(12);

    /// <summary>
    /// Gets the time from which on notifications still count.
    /// </summary>
    /// <param name="left">When the phone went away.</param>
    /// <param name="now">Now.</param>
    /// <returns>The time the phone left, or twelve hours ago when it was away longer.</returns>
    public static DateTimeOffset Since(DateTimeOffset left, DateTimeOffset now) => now - left > _longest ? now - _longest : left;

    /// <summary>
    /// Gets the notifications to leave out: those the phone knew before it left, older ones, and all but the newest.
    /// </summary>
    /// <param name="listed">What Windows lists now.</param>
    /// <param name="known">What was listed when the phone left.</param>
    /// <param name="since">From when on they count (<see cref="Since"/>).</param>
    /// <returns>Their ids.</returns>
    public static HashSet<uint> NotSent(IReadOnlyList<(uint Id, DateTimeOffset At)> listed, IReadOnlySet<uint> known, DateTimeOffset since)
    {
        var sent = listed.Where(n => !known.Contains(n.Id) && n.At >= since).OrderByDescending(n => n.At).Take(Most).Select(n => n.Id).ToHashSet();
        return [.. listed.Select(n => n.Id).Where(id => !sent.Contains(id))];
    }
}
