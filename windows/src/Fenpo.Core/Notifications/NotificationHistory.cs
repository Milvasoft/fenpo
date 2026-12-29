using Fenpo.Core.Storage;

namespace Fenpo.Core.Notifications;

/// <summary>
/// A notification that came in the last days, kept after it was cleared.
/// </summary>
/// <param name="AppId">Bundle or package id.</param>
/// <param name="AppName">App name.</param>
/// <param name="Title">Title.</param>
/// <param name="Subtitle">Subtitle.</param>
/// <param name="Message">Text.</param>
/// <param name="At">When it came.</param>
/// <param name="Category">Category.</param>
public sealed record PastNotification(string AppId, string AppName, string Title, string Subtitle, string Message, DateTimeOffset At, NotificationCategory Category);

/// <summary>
/// The notifications of the last days, for the user who turned this on: on this PC only, encrypted, without one-time
/// codes and calls.
/// </summary>
/// <param name="file">Where they are kept.</param>
/// <param name="time">Clock.</param>
public sealed class NotificationHistory(PrivateFile<List<PastNotification>> file, TimeProvider time)
{
    private const int _capacity = 500;

    private readonly PrivateFile<List<PastNotification>> _file = file;
    private readonly TimeProvider _time = time;
    private readonly Lock _lock = new();
    private List<PastNotification>? _items;

    /// <summary>
    /// Gets how long a notification is kept.
    /// </summary>
    public static TimeSpan KeepsFor { get; } = TimeSpan.FromDays(7);

    /// <summary>
    /// Gets the kept notifications, newest first.
    /// </summary>
    public IReadOnlyList<PastNotification> Items
    {
        get
        {
            lock (_lock)
            {
                return [.. Current().OrderByDescending(i => i.At)];
            }
        }
    }

    /// <summary>
    /// Keeps a notification that came.
    /// </summary>
    /// <param name="notification">Notification.</param>
    /// <returns>False when it is one that is not kept.</returns>
    public bool Add(PhoneNotification notification)
    {
        if (notification.Category is NotificationCategory.IncomingCall || OneTimeCode.Find(notification.Title, $"{notification.Subtitle}\n{notification.Message}") is not null)
        {
            return false;
        }

        lock (_lock)
        {
            var items = Current();
            items.Add(new PastNotification(notification.AppId, notification.AppName, notification.Title, notification.Subtitle, notification.Message, notification.Date ?? notification.ReceivedAt, notification.Category));

            if (items.Count > _capacity)
            {
                items.RemoveRange(0, items.Count - _capacity);
            }

            _file.Write(items);
            return true;
        }
    }

    /// <summary>
    /// Forgets everything.
    /// </summary>
    public void Clear()
    {
        lock (_lock)
        {
            _items = [];
            _file.Delete();
        }
    }

    private List<PastNotification> Current()
    {
        _items ??= _file.Read() ?? [];
        var oldest = _time.GetUtcNow() - KeepsFor;
        _items.RemoveAll(i => i.At < oldest);
        return _items;
    }
}
