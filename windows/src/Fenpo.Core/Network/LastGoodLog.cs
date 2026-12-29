using Fenpo.Core.Devices;

namespace Fenpo.Core.Network;

/// <summary>
/// Remembers when each part of the connection last worked, for the connection check. Lives as long as Fenpo runs.
/// </summary>
/// <param name="time">Clock.</param>
public sealed class LastGoodLog(TimeProvider time)
{
    private readonly TimeProvider _time = time;
    private readonly Lock _lock = new();
    private readonly Dictionary<(PhoneKind Kind, CheckSubject Subject), (bool Good, DateTimeOffset At)> _seen = [];

    /// <summary>
    /// Takes in a phone's new status.
    /// </summary>
    /// <param name="kind">Phone.</param>
    /// <param name="status">Its status.</param>
    public void Note(PhoneKind kind, PhoneStatus status)
    {
        Note(kind, CheckSubject.PhoneBluetooth, status.BluetoothConnected);
        Note(kind, CheckSubject.PhoneApp, status.AppConnected);
        Note(kind, CheckSubject.Notifications, kind == PhoneKind.Iphone ? status.NotificationsAvailable : status.AppConnected);
        Note(kind, CheckSubject.Messages, status.MessagesAvailable);
    }

    /// <summary>
    /// Gets when each part last worked.
    /// </summary>
    /// <param name="kind">Phone.</param>
    /// <returns>The times; a part that never worked is missing.</returns>
    public IReadOnlyDictionary<CheckSubject, DateTimeOffset> Of(PhoneKind kind)
    {
        lock (_lock)
        {
            return _seen.Where(e => e.Key.Kind == kind).ToDictionary(e => e.Key.Subject, e => e.Value.Good ? _time.GetLocalNow() : e.Value.At);
        }
    }

    // What stops working worked until now; what never did leaves no trace.
    private void Note(PhoneKind kind, CheckSubject subject, bool good)
    {
        lock (_lock)
        {
            if (good || (_seen.TryGetValue((kind, subject), out var before) && before.Good))
            {
                _seen[(kind, subject)] = (good, _time.GetLocalNow());
            }
        }
    }
}
