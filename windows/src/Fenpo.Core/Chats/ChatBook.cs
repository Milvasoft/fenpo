using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Fenpo.Core.Notifications;
using Fenpo.Core.Storage;
using WireNotification = Fenpo.Protocol.V1.PhoneNotification;

namespace Fenpo.Core.Chats;

/// <summary>
/// One message of a chat, as a notification showed it.
/// </summary>
/// <param name="Sender">Who wrote it; empty when the user did.</param>
/// <param name="Text">Text.</param>
/// <param name="At">When.</param>
public sealed record ChatMessage(string Sender, string Text, DateTimeOffset At)
{
    /// <summary>
    /// Gets a value indicating whether the user wrote it.
    /// </summary>
    public bool IsOutgoing => Sender.Length == 0;
}

/// <summary>
/// A chat in a messenger, put together from its notifications.
/// </summary>
/// <param name="Id">Stable id: the app and the chat's name.</param>
/// <param name="AppId">The app on the phone.</param>
/// <param name="AppName">Its name.</param>
/// <param name="Name">The person or the group.</param>
/// <param name="IsGroup">Whether several people write in it, so each message shows who did.</param>
/// <param name="Messages">Messages, oldest first.</param>
/// <param name="ReadUntil">Everything up to here was seen.</param>
public sealed record Chat(string Id, string AppId, string AppName, string Name, bool IsGroup, IReadOnlyList<ChatMessage> Messages, DateTimeOffset ReadUntil)
{
    /// <summary>
    /// Gets a value indicating whether a message came that was not seen yet.
    /// </summary>
    public bool HasUnread => Messages.LastOrDefault(m => !m.IsOutgoing) is { } last && last.At > ReadUntil;
}

/// <summary>
/// The messengers' chats in one place. There is no way into the messengers themselves, so this holds only what their
/// notifications said since Fenpo runs, and an answer goes the way the notification offers. On this PC only, encrypted.
/// </summary>
/// <param name="file">Where it is kept.</param>
/// <param name="time">Clock.</param>
public sealed partial class ChatBook(PrivateFile<List<Chat>> file, TimeProvider time)
{
    private const int _maxChats = 100;
    private const int _maxMessages = 200;

    // Text messages have their own list.
    private static readonly HashSet<string> _smsApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "com.google.android.apps.messaging", "com.samsung.android.messaging", "com.android.mms", "com.android.messaging", "com.apple.MobileSMS",
    };

    // An iPhone's notifications do not say that they are messages; these apps' are.
    private static readonly HashSet<string> _iphoneApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "net.whatsapp.WhatsApp", "net.whatsapp.WhatsAppSMB", "ph.telegra.Telegraph", "org.whispersystems.signal", "com.facebook.Messenger", "com.burbn.instagram", "com.viber", "com.hammerandchisel.discord", "com.tinyspeck.chatlyio", "com.microsoft.skype.teams", "com.turkcell.bip",
    };

    private readonly PrivateFile<List<Chat>> _file = file;
    private readonly TimeProvider _time = time;
    private readonly Lock _lock = new();
    private List<Chat>? _chats;

    /// <summary>
    /// Gets how long a message is kept.
    /// </summary>
    public static TimeSpan KeepsFor { get; } = TimeSpan.FromDays(30);

    /// <summary>
    /// Gets the chats, the one with the newest message first.
    /// </summary>
    public IReadOnlyList<Chat> Chats
    {
        get
        {
            lock (_lock)
            {
                return [.. Current().OrderByDescending(c => c.Messages[^1].At)];
            }
        }
    }

    /// <summary>
    /// Gets a chat's id.
    /// </summary>
    /// <param name="appId">The app.</param>
    /// <param name="name">The chat's name as the notification has it.</param>
    /// <returns>The id.</returns>
    public static string IdOf(string appId, string name) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{appId}\n{Plain(name)}")))[..16];

    /// <summary>
    /// Gets the chat an Android notification belongs to.
    /// </summary>
    /// <param name="notification">The notification.</param>
    /// <returns>Its id, or null when it is not a message in a messenger.</returns>
    public static string? IdOf(WireNotification notification) => IsChat(notification) ? IdOf(notification.AppId, NameOf(notification)) : null;

    /// <summary>
    /// Adds what an Android notification says.
    /// </summary>
    /// <param name="notification">The notification; it repeats earlier messages.</param>
    /// <returns>True when something new was in it.</returns>
    public bool Add(WireNotification notification)
    {
        if (!IsChat(notification))
        {
            return false;
        }

        var posted = notification.PostedAt?.ToDateTimeOffset() ?? _time.GetUtcNow();
        var messages = notification.Messages.Where(m => m.Text.Length > 0).Select(m => new ChatMessage(m.Sender, m.Text, m.SentAt?.ToDateTimeOffset() ?? posted)).ToList();
        var group = notification.ConversationTitle.Length > 0 || messages.Select(m => m.Sender).Where(s => s.Length > 0).Distinct().Skip(1).Any();
        return Add(notification.AppId, notification.AppName, NameOf(notification), group, messages);
    }

    /// <summary>
    /// Adds what an iPhone's notification says: one message, who it is from in the title, a group's name above it.
    /// </summary>
    /// <param name="notification">The notification.</param>
    /// <returns>True when it was a message in a messenger that was not known.</returns>
    public bool AddFromIphone(PhoneNotification notification)
    {
        if (!_iphoneApps.Contains(notification.AppId) || notification.Title.Length == 0 || notification.Message.Length == 0 || notification.Category is NotificationCategory.IncomingCall or NotificationCategory.MissedCall)
        {
            return false;
        }

        var group = notification.Subtitle.Length > 0;
        return Add(notification.AppId, notification.AppName, notification.Title, group, [new ChatMessage(group ? notification.Subtitle : notification.Title, notification.Message, notification.Date ?? notification.ReceivedAt)]);
    }

    /// <summary>
    /// Notes what the user answered from the PC.
    /// </summary>
    /// <param name="id">The chat.</param>
    /// <param name="text">What they wrote.</param>
    public void AddAnswer(string id, string text)
    {
        lock (_lock)
        {
            if (Current().FirstOrDefault(c => c.Id == id) is { } chat)
            {
                Merge(chat, [new ChatMessage(string.Empty, text, _time.GetUtcNow())]);
                Save();
            }
        }
    }

    /// <summary>
    /// Notes that the user saw a chat, here or on the phone.
    /// </summary>
    /// <param name="id">The chat.</param>
    /// <returns>True when there was something unseen.</returns>
    public bool MarkRead(string id)
    {
        lock (_lock)
        {
            var chats = Current();
            var index = chats.FindIndex(c => c.Id == id);

            if (index < 0 || !chats[index].HasUnread)
            {
                return false;
            }

            chats[index] = chats[index] with { ReadUntil = chats[index].Messages[^1].At };
            Save();
            return true;
        }
    }

    /// <summary>
    /// Deletes one chat from this PC, or all of them.
    /// </summary>
    /// <param name="id">The chat; null for all.</param>
    public void Delete(string? id)
    {
        lock (_lock)
        {
            var chats = Current();
            chats.RemoveAll(c => id is null || c.Id == id);

            if (chats.Count == 0)
            {
                _file.Delete();
            }
            else
            {
                Save();
            }
        }
    }

    private static bool IsChat(WireNotification notification) => notification.Messages.Any(m => m.Text.Length > 0) && !notification.ContentHidden && !_smsApps.Contains(notification.AppId) && NameOf(notification).Length > 0;

    private static string NameOf(WireNotification notification) => Plain(notification.ConversationTitle.Length > 0 ? notification.ConversationTitle : notification.Title);

    // Some apps add how many messages wait: "Family (3 messages)".
    private static string Plain(string name) => Counted().Replace(name, string.Empty).Trim();

    [GeneratedRegex(@"\s*\(\d+\s[^()]+\)\s*:?$")]
    private static partial Regex Counted();

    private static bool Same(ChatMessage known, ChatMessage other) => known.Text == other.Text && known.Sender == other.Sender
        && (known.At - other.At).Duration() <= (known.IsOutgoing ? TimeSpan.FromMinutes(2) : TimeSpan.FromSeconds(1));

    private bool Add(string appId, string appName, string name, bool group, IReadOnlyList<ChatMessage> messages)
    {
        if (messages.Count == 0)
        {
            return false;
        }

        lock (_lock)
        {
            var chats = Current();
            var id = IdOf(appId, name);
            var chat = chats.FirstOrDefault(c => c.Id == id);

            if (chat is null)
            {
                chat = new Chat(id, appId, appName, Plain(name), group, [], DateTimeOffset.MinValue);
            }

            if (!Merge(chat with { IsGroup = chat.IsGroup || group, AppName = appName.Length > 0 ? appName : chat.AppName }, messages))
            {
                return false;
            }

            Save();
            return true;
        }
    }

    private bool Merge(Chat chat, IReadOnlyList<ChatMessage> added)
    {
        var messages = chat.Messages.ToList();

        // One-time codes are not kept anywhere in Fenpo.
        var fresh = added.Where(m => !messages.Any(k => Same(k, m)) && OneTimeCode.Find(m.Sender, m.Text) is null).ToList();

        if (fresh.Count == 0)
        {
            return false;
        }

        messages.AddRange(fresh);
        var chats = Current();
        var merged = chat with { Messages = [.. messages.OrderBy(m => m.At).TakeLast(_maxMessages)] };
        var index = chats.FindIndex(c => c.Id == chat.Id);

        if (index < 0)
        {
            chats.Add(merged);
        }
        else
        {
            chats[index] = merged;
        }

        return true;
    }

    private List<Chat> Current()
    {
        _chats ??= _file.Read() ?? [];
        var from = _time.GetUtcNow() - KeepsFor;

        for (var index = _chats.Count - 1; index >= 0; index--)
        {
            if (_chats[index].Messages.Count > 0 && _chats[index].Messages[0].At < from)
            {
                _chats[index] = _chats[index] with { Messages = [.. _chats[index].Messages.Where(m => m.At >= from)] };
            }
        }

        _chats.RemoveAll(c => c.Messages.Count == 0);
        return _chats;
    }

    private void Save()
    {
        if (_chats!.Count > _maxChats)
        {
            _chats = [.. _chats.OrderByDescending(c => c.Messages[^1].At).Take(_maxChats)];
        }

        _file.Write(_chats);
    }
}
