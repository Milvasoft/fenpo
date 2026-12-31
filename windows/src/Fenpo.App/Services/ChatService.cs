using System.Collections.Concurrent;
using Fenpo.Core.Chats;
using Fenpo.Core.Notifications;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WireNotification = Fenpo.Protocol.V1.PhoneNotification;

namespace Fenpo.App.Services;

/// <summary>
/// Collects the messengers' chats from the phones' notifications and answers in them through the notification's own reply
/// button. An iPhone's notifications have none, so its chats are read only.
/// </summary>
/// <param name="channel">Channels to the phone.</param>
/// <param name="android">Answers Android notifications.</param>
/// <param name="store">Notifications of both phones.</param>
/// <param name="book">The chats.</param>
/// <param name="settings">Settings store.</param>
/// <param name="logger">Logger.</param>
public sealed class ChatService(PhoneChannel channel, AndroidNotificationSource android, NotificationStore store, ChatBook book, ISettingsStore settings, ILogger<ChatService> logger) : IHostedService
{
    private readonly PhoneChannel _channel = channel;
    private readonly AndroidNotificationSource _android = android;
    private readonly NotificationStore _store = store;
    private readonly ChatBook _book = book;
    private readonly ISettingsStore _settings = settings;
    private readonly ILogger<ChatService> _logger = logger;

    // Chats whose notification is on the phone now, and the reply button it has.
    private readonly ConcurrentDictionary<string, (string Phone, string Key, int? Reply)> _open = new();
    private bool _on;

    /// <summary>
    /// Raised on a background thread when chats or their reply buttons changed.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets the chats, the newest first.
    /// </summary>
    public IReadOnlyList<Chat> Chats => IsOn ? _book.Chats : [];

    /// <summary>
    /// Gets a value indicating whether chats are collected: like the notification history, they are kept only while the
    /// user wants one.
    /// </summary>
    public bool IsOn => Wanted(_settings.Current);

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _on = IsOn;

        if (!_on)
        {
            Clear();
        }

        _channel.MessageReceived += (sender, message) => OnMessage(message.Device.DeviceId, message.Envelope);
        _channel.Changed += (sender, e) =>
        {
            var gone = _open.Where(o => !_channel.IsPresent(o.Value.Phone)).ToList();
            gone.ForEach(o => _open.TryRemove(o));

            if (gone.Count > 0)
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        };
        _store.Received += (sender, notification) =>
        {
            if (IsOn && Try(() => _book.AddFromIphone(notification)))
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        };
        _settings.Changed += (sender, current) =>
        {
            var on = Wanted(current);

            if (on == _on)
            {
                return;
            }

            _on = on;

            if (!on)
            {
                Clear();
            }

            Changed?.Invoke(this, EventArgs.Empty);
        };
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Gets a value indicating whether a chat can be answered now: its notification is on the phone and has a reply
    /// button.
    /// </summary>
    /// <param name="id">The chat.</param>
    /// <returns>True when it can.</returns>
    public bool CanAnswer(string id) => _open.TryGetValue(id, out var open) && open.Reply is not null;

    /// <summary>
    /// Answers in a chat.
    /// </summary>
    /// <param name="id">The chat.</param>
    /// <param name="text">The answer.</param>
    /// <returns>True when the phone got it.</returns>
    public async Task<bool> AnswerAsync(string id, string text)
    {
        if (!_open.TryGetValue(id, out var open) || open.Reply is not { } reply || !await _android.RunActionAsync(AndroidNotificationSource.KeyOn(open.Phone, open.Key), reply, text))
        {
            return false;
        }

        Try(() =>
        {
            _book.AddAnswer(id, text);
            return true;
        });
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Notes that a chat was opened here.
    /// </summary>
    /// <param name="id">The chat.</param>
    public void MarkRead(string id)
    {
        if (Try(() => _book.MarkRead(id)))
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Starts to keep chats, and with them the notification history they come from.
    /// </summary>
    public void Keep() => _settings.Update(s => s with
    {
        KeepNotificationHistory = true,
        MenuParts = Arrangement.Show(Arrangement.Of<AppPart>(s.MenuParts), nameof(AppPart.Notifications), true),
    });

    /// <summary>
    /// Deletes a chat from this PC; the phone keeps it.
    /// </summary>
    /// <param name="id">The chat.</param>
    public void Delete(string id)
    {
        Try(() =>
        {
            _book.Delete(id);
            return true;
        });
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static bool Wanted(AppSettings settings) => settings.IsOn(AppPart.Messages) && settings.IsOn(AppPart.Notifications) && settings.KeepNotificationHistory;

    private void Clear() => Try(() =>
    {
        _book.Delete(null);
        return true;
    });

    private void OnMessage(string phone, Envelope envelope)
    {
        switch (envelope.BodyCase)
        {
            case Envelope.BodyOneofCase.PhoneNotification when IsOn && ChatBook.IdOf(envelope.PhoneNotification) is { } id:
                Take(phone, id, envelope.PhoneNotification);
                break;
            case Envelope.BodyOneofCase.NotificationRemoved:
                // Read or swiped away on the phone.
                foreach (var (chat, open) in _open.Where(o => o.Value.Phone == phone && o.Value.Key == envelope.NotificationRemoved.Key))
                {
                    _open.TryRemove(new KeyValuePair<string, (string, string, int?)>(chat, open));
                    Try(() => _book.MarkRead(chat));
                    Changed?.Invoke(this, EventArgs.Empty);
                }

                break;
        }
    }

    private void Take(string phone, string id, WireNotification notification)
    {
        var reply = notification.Actions.FirstOrDefault(a => a.AcceptsReply)?.Index;
        _open[id] = (phone, notification.Key, (int?)reply);
        Try(() => _book.Add(notification));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private bool Try(Func<bool> change)
    {
        try
        {
            return change();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("The chats could not be kept: {Reason}", exception.Message);
            return false;
        }
    }
}
