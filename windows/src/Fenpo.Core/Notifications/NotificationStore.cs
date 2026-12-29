using System.Security.Cryptography;
using System.Text;

namespace Fenpo.Core.Notifications;

/// <summary>
/// A notification as Fenpo keeps it: stable <see cref="Id"/> across reconnects, current source key, content.
/// </summary>
/// <param name="Id">Stable id derived from the content (app, title, message, date).</param>
/// <param name="Key">Source key of the current connection, or null when the phone dropped it.</param>
/// <param name="Notification">Latest content.</param>
/// <param name="Source">Key prefix of the source it came from ("i:" for the iPhone, "a:" for Android); empty if none.</param>
public sealed record StoredNotification(string Id, string? Key, PhoneNotification Notification, string Source = "");

/// <summary>
/// Keeps the notifications currently on the phone. ANCS keys change with every connection (S1), so items are identified by
/// a content fingerprint and re-linked to the new key when the phone re-sends them as pre-existing.
/// </summary>
public sealed class NotificationStore
{
    private readonly Lock _lock = new();
    private readonly List<StoredNotification> _items = [];

    // The id follows the content. A Windows notification or a ringing call that still has an earlier one finds the
    // notification here: earlier id -> id now.
    private readonly Dictionary<string, string> _renamed = [];
    private string? _activeSource;

    /// <summary>
    /// Raised after the list changed.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised for a notification that is new to Fenpo (not a pre-existing one re-sent after a reconnect).
    /// </summary>
    public event EventHandler<StoredNotification>? Arrived;

    /// <summary>
    /// Raised for everything new, also what does not pop up: a quiet one, or one of the phone that is not in use.
    /// </summary>
    public event EventHandler<PhoneNotification>? Received;

    /// <summary>
    /// Raised with the id of a notification removed on the phone.
    /// </summary>
    public event EventHandler<string>? Dismissed;

    /// <summary>
    /// Gets or sets the source whose notifications show (the phone in use), or null for all. The others are kept so a
    /// switch shows them at once, but they neither show nor pop up.
    /// </summary>
    public string? ActiveSource
    {
        get
        {
            lock (_lock)
            {
                return _activeSource;
            }
        }

        set
        {
            lock (_lock)
            {
                if (_activeSource == value)
                {
                    return;
                }

                _activeSource = value;
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Gets a snapshot of the shown notifications, newest first.
    /// </summary>
    public IReadOnlyList<StoredNotification> Items
    {
        get
        {
            lock (_lock)
            {
                return [.. _items.Where(IsShown).OrderByDescending(i => i.Notification.Date ?? i.Notification.ReceivedAt)];
            }
        }
    }

    /// <summary>
    /// Computes the stable id of a notification.
    /// </summary>
    /// <param name="notification">Notification.</param>
    /// <returns>16 hex characters.</returns>
    public static string Fingerprint(PhoneNotification notification)
    {
        var text = $"{notification.AppId}\n{notification.Title}\n{notification.Subtitle}\n{notification.Message}\n{notification.Date:O}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
    }

    /// <summary>
    /// Adds or re-links a notification.
    /// </summary>
    /// <param name="notification">Notification from the source.</param>
    public void Add(PhoneNotification notification)
    {
        var id = Fingerprint(notification);
        StoredNotification stored;
        bool isNew;

        lock (_lock)
        {
            var index = _items.FindIndex(i => i.Id == id);
            isNew = index < 0;
            stored = new StoredNotification(id, notification.Key, notification, SourceOf(notification.Key));

            if (isNew)
            {
                _items.Add(stored);
            }
            else
            {
                _items[index] = stored with { Notification = notification with { ReceivedAt = _items[index].Notification.ReceivedAt } };
            }
        }

        if (isNew && !notification.Flags.HasFlag(NotificationFlags.PreExisting))
        {
            Received?.Invoke(this, notification);
        }

        if (isNew && (notification.Flags & (NotificationFlags.PreExisting | NotificationFlags.Quiet)) == 0 && IsShown(stored))
        {
            Arrived?.Invoke(this, stored);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Updates a notification whose content changed. One with a new message arrives again, in place of the earlier.
    /// </summary>
    /// <param name="notification">Notification from the source.</param>
    public void Modify(PhoneNotification notification)
    {
        var stored = new StoredNotification(Fingerprint(notification), notification.Key, notification, SourceOf(notification.Key));
        IReadOnlyList<string> earlier = [];

        lock (_lock)
        {
            var before = _items.FirstOrDefault(i => i.Key == notification.Key)?.Id;
            _items.RemoveAll(i => i.Key == notification.Key);
            _items.Add(stored);

            if (before is not null && before != stored.Id)
            {
                earlier = IdsOf(before);

                foreach (var id in earlier)
                {
                    _renamed[id] = stored.Id;
                }

                _renamed.Remove(stored.Id);
            }
        }

        if (notification.Flags.HasFlag(NotificationFlags.NewMessage))
        {
            Received?.Invoke(this, notification);
        }

        if (notification.Flags.HasFlag(NotificationFlags.NewMessage) && IsShown(stored))
        {
            foreach (var id in earlier.Where(i => i != stored.Id))
            {
                Dismissed?.Invoke(this, id);
            }

            Arrived?.Invoke(this, stored);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Removes the notification with this source key.
    /// </summary>
    /// <param name="key">Source key.</param>
    public void Remove(string key)
    {
        IReadOnlyList<string> ids = [];

        lock (_lock)
        {
            if (_items.FirstOrDefault(i => i.Key == key)?.Id is { } id)
            {
                ids = IdsOf(id);
                _items.RemoveAll(i => i.Key == key);
                ForgetEarlier(id);
            }
        }

        foreach (var id in ids)
        {
            Dismissed?.Invoke(this, id);
        }

        if (ids.Count > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Marks keys as stale after a disconnect; items stay until the phone re-sends or drops them.
    /// </summary>
    /// <param name="keyPrefix">Only keys with this prefix (one source's); empty for all.</param>
    public void Detach(string keyPrefix = "")
    {
        lock (_lock)
        {
            for (var i = 0; i < _items.Count; i++)
            {
                if (_items[i].Key?.StartsWith(keyPrefix, StringComparison.Ordinal) ?? false)
                {
                    _items[i] = _items[i] with { Key = null };
                }
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Drops items the phone did not re-send after reconnecting (called once the pre-existing burst is over).
    /// </summary>
    public void DropDetached()
    {
        int removed;

        lock (_lock)
        {
            foreach (var item in _items.Where(i => i.Key is null))
            {
                ForgetEarlier(item.Id);
            }

            removed = _items.RemoveAll(i => i.Key is null);
        }

        if (removed > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    // "i:1:5" -> "i:"; keys without a source prefix belong to no source.
    private static string SourceOf(string? key) => key is { Length: > 2 } && key[1] == ':' ? key[..2] : string.Empty;

    private bool IsShown(StoredNotification item) => _activeSource is null || item.Source.Length == 0 || item.Source == _activeSource;

    /// <summary>
    /// Gets the current source key of a stored notification.
    /// </summary>
    /// <param name="id">Stable id.</param>
    /// <returns>The key, or null when it is not on the phone right now.</returns>
    public string? KeyOf(string id)
    {
        lock (_lock)
        {
            var now = _renamed.GetValueOrDefault(id, id);
            return _items.FirstOrDefault(i => i.Id == now)?.Key;
        }
    }

    // The id and the ones it had before.
    private List<string> IdsOf(string id) => [id, .. _renamed.Where(r => r.Value == id).Select(r => r.Key)];

    private void ForgetEarlier(string id)
    {
        foreach (var earlier in _renamed.Where(r => r.Value == id).Select(r => r.Key).ToList())
        {
            _renamed.Remove(earlier);
        }
    }
}
