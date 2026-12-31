using System.Collections.Concurrent;
using Fenpo.Core.Notifications;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Category = Fenpo.Core.Notifications.NotificationCategory;
using PhoneNotification = Fenpo.Core.Notifications.PhoneNotification;
using WireCategory = Fenpo.Protocol.V1.NotificationCategory;
using WireNotification = Fenpo.Protocol.V1.PhoneNotification;

namespace Fenpo.App.Services;

/// <summary>
/// Notifications Android phones mirror over the Fenpo channel (CAPABILITY_NOTIFICATION_MIRROR, notification.proto),
/// as an <see cref="INotificationSource"/> next to ANCS. Order across both channels, the snapshot after each Hello and
/// removed keys follow <see cref="NotificationMirrorState"/>, one per phone; keys start with the phone's id. App icons are
/// asked for once and cached.
/// </summary>
public sealed class AndroidNotificationSource(PhoneChannel channel, AppIconService icons, LocalizationService localization, ILogger<AndroidNotificationSource> logger) : INotificationSource, IHostedService
{
    private static readonly TimeSpan _iconWait = TimeSpan.FromSeconds(1.5);

    // Words phone apps put on call buttons, to tell Answer from Decline when the order is not known.
    private static readonly string[] _answerWords = ["answer", "accept", "yanıtla", "cevapla", "kabul"];
    private static readonly string[] _declineWords = ["decline", "reject", "hang up", "end", "reddet", "kapat", "sonlandır"];

    private readonly PhoneChannel _channel = channel;
    private readonly AppIconService _icons = icons;
    private readonly LocalizationService _localization = localization;
    private readonly ILogger<AndroidNotificationSource> _logger = logger;
    private readonly ConcurrentDictionary<string, Mirror> _mirrors = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _iconRequests = new();
    private readonly SemaphoreSlim _order = new(1, 1);

    /// <inheritdoc/>
    public event EventHandler<PhoneNotification>? Added;

    /// <inheritdoc/>
    public event EventHandler<PhoneNotification>? Modified;

    /// <inheritdoc/>
    public event EventHandler<string>? Removed;

    /// <inheritdoc/>
    public event EventHandler<string>? Reset;

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _channel.HelloReceived += (sender, hello) =>
        {
            if (hello.Envelope.Hello.Platform == DevicePlatform.Android)
            {
                var mirror = MirrorOf(hello.Device.DeviceId);
                mirror.Connected = true;
                mirror.State.BeginSnapshot();
            }
        };
        _channel.Changed += (sender, e) => OnChannelChanged();
        _channel.MessageReceived += (sender, message) => _ = OnMessageAsync(message);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc/>
    public async Task<bool> PerformActionAsync(string key, bool positive, CancellationToken cancellationToken = default)
    {
        if (Split(key) is not var (phone, wireKey) || !MirrorOf(phone).Current.TryGetValue(wireKey, out var notification))
        {
            return false;
        }

        // A call is answered or declined with its own buttons; anything else is cleared or gets its first action.
        if (notification.Category == WireCategory.IncomingCall && CallAction(notification, positive) is { } callAction)
        {
            return await RunActionAsync(key, (int)callAction.Index, null, cancellationToken);
        }

        if (!positive)
        {
            return notification.Dismissible && await _channel.SendToAsync(phone, new Envelope { DismissNotification = new DismissNotification { Key = wireKey } }, cancellationToken);
        }

        return notification.Actions.FirstOrDefault(a => !a.AcceptsReply) is { } first && await RunActionAsync(key, (int)first.Index, null, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<bool> RunActionAsync(string key, int index, string? reply, CancellationToken cancellationToken = default)
    {
        if (Split(key) is not var (phone, wireKey))
        {
            return false;
        }

        var sent = await _channel.SendToAsync(phone, new Envelope { RunNotificationAction = new RunNotificationAction { Key = wireKey, ActionIndex = (uint)index, ReplyText = reply ?? string.Empty } }, cancellationToken);
        _logger.LogInformation("Notification action {Index} ({Reply}) sent: {Sent}", index, reply is null ? "no reply" : "reply", sent);
        return sent;
    }

    /// <summary>
    /// Makes the key of a notification on a certain phone; two phones may use the same one.
    /// </summary>
    /// <param name="phone">Phone id.</param>
    /// <param name="wireKey">The phone's key.</param>
    /// <returns>The key here.</returns>
    public static string KeyOn(string phone, string wireKey) => $"{phone}|{wireKey}";

    // Android's own keys have bars too; a phone's id has none.
    private static (string Phone, string WireKey)? Split(string key) => key.IndexOf('|') is > 0 and var bar ? (key[..bar], key[(bar + 1)..]) : null;

    private Mirror MirrorOf(string phone) => _mirrors.GetOrAdd(phone, _ => new Mirror());

    private static NotificationAction? CallAction(WireNotification notification, bool answer)
    {
        var words = answer ? _answerWords : _declineWords;
        var named = notification.Actions.FirstOrDefault(a => words.Any(w => a.Title.Contains(w, StringComparison.OrdinalIgnoreCase)));

        // CallStyle puts Decline first and Answer last.
        return named ?? (answer ? notification.Actions.LastOrDefault() : notification.Actions.FirstOrDefault());
    }

    private static Category ToCategory(WireCategory category) => category switch
    {
        WireCategory.IncomingCall => Category.IncomingCall,
        WireCategory.MissedCall => Category.MissedCall,
        WireCategory.Voicemail => Category.Voicemail,
        WireCategory.Social => Category.Social,
        WireCategory.Schedule => Category.Schedule,
        WireCategory.Email => Category.Email,
        WireCategory.News => Category.News,
        WireCategory.HealthAndFitness => Category.HealthAndFitness,
        WireCategory.BusinessAndFinance => Category.BusinessAndFinance,
        WireCategory.Location => Category.Location,
        WireCategory.Entertainment => Category.Entertainment,
        _ => Category.Other,
    };

    private void OnChannelChanged()
    {
        foreach (var (phone, mirror) in _mirrors.Where(m => m.Value.Connected && !_channel.IsPresent(m.Key)))
        {
            // Like an ANCS disconnect: items stay a minute and come back with the next snapshot.
            mirror.Connected = false;
            mirror.State.Disconnect();
            mirror.Current.Clear();
            Reset?.Invoke(this, KeyOn(phone, string.Empty));
        }
    }

    private async Task OnMessageAsync(ChannelMessage message)
    {
        // Messages about notifications are applied one at a time, in arrival order; seq sorts out the rest.
        if (message.Envelope.BodyCase is not (Envelope.BodyOneofCase.PhoneNotification or Envelope.BodyOneofCase.NotificationRemoved or Envelope.BodyOneofCase.NotificationSnapshotDone or Envelope.BodyOneofCase.AppIcon))
        {
            return;
        }

        var phone = message.Device.DeviceId;

        // An icon must not wait behind the notification that waits for it.
        if (message.Envelope.BodyCase == Envelope.BodyOneofCase.AppIcon)
        {
            OnIcon(message.Envelope.AppIcon);
            return;
        }

        await _order.WaitAsync();

        try
        {
            var mirror = MirrorOf(phone);

            switch (message.Envelope.BodyCase)
            {
                case Envelope.BodyOneofCase.PhoneNotification:
                    await OnPostedAsync(phone, mirror, message.Envelope.PhoneNotification);
                    break;
                case Envelope.BodyOneofCase.NotificationRemoved:
                    OnRemoved(phone, mirror, message.Envelope.NotificationRemoved);
                    break;
                case Envelope.BodyOneofCase.NotificationSnapshotDone:
                    var gone = mirror.State.EndSnapshot();

                    foreach (var key in gone)
                    {
                        mirror.Current.TryRemove(key, out _);
                        Removed?.Invoke(this, KeyOn(phone, key));
                    }

                    _logger.LogInformation("Android notification snapshot from {Phone}: {Count} on the phone, {Gone} gone", message.Device.Name, mirror.State.Shown.Count, gone.Count);
                    break;
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Handling {Body} from {Phone} failed", message.Envelope.BodyCase, message.Device.Name);
        }
        finally
        {
            _order.Release();
        }
    }

    private async Task OnPostedAsync(string phone, Mirror mirror, WireNotification wire)
    {
        var decision = mirror.State.OnPosted(wire.Key, wire.Seq, wire.PreExisting, DateTimeOffset.Now);

        if (decision == MirrorDecision.Ignore)
        {
            return;
        }

        var newMessage = decision == MirrorDecision.Modify && MirroredMessages.HasNew(mirror.Current.GetValueOrDefault(wire.Key), wire);
        mirror.Current[wire.Key] = wire;
        await EnsureIconAsync(phone, wire.AppId);
        var notification = ToNotification(phone, wire);

        if (decision == MirrorDecision.Add)
        {
            _logger.LogInformation("Android notification from {App} ({Category}{Snapshot})", wire.AppId, wire.Category, wire.PreExisting ? ", snapshot" : string.Empty);
            Added?.Invoke(this, notification);
        }
        else
        {
            Modified?.Invoke(this, newMessage ? notification with { Flags = notification.Flags | NotificationFlags.NewMessage } : notification);
        }
    }

    private void OnRemoved(string phone, Mirror mirror, NotificationRemoved removed)
    {
        if (mirror.State.OnRemoved(removed.Key, removed.Seq, DateTimeOffset.Now))
        {
            mirror.Current.TryRemove(removed.Key, out _);
            Removed?.Invoke(this, KeyOn(phone, removed.Key));
        }
    }

    // The first notification of an app waits a moment for its icon so the Windows notification shows it.
    private async Task EnsureIconAsync(string phone, string appId)
    {
        if (string.IsNullOrEmpty(appId) || _icons.GetCachedIconPath(appId) is not null)
        {
            return;
        }

        var waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        if (_iconRequests.TryAdd(appId, waiter))
        {
            await _channel.SendToAsync(phone, new Envelope { AppIconRequest = new AppIconRequest { AppId = appId } });
        }
        else
        {
            waiter = _iconRequests.GetValueOrDefault(appId) ?? waiter;
        }

        // The order lock is held: a late icon must not hold up the next notification for long.
        await Task.WhenAny(waiter.Task, Task.Delay(_iconWait));
    }

    private void OnIcon(AppIcon icon)
    {
        if (icon.Png.IsEmpty)
        {
            return;
        }

        _icons.Save(icon.AppId, icon.Png.ToByteArray());

        if (_iconRequests.TryRemove(icon.AppId, out var waiter))
        {
            waiter.TrySetResult();
        }
    }

    private PhoneNotification ToNotification(string phone, WireNotification wire)
    {
        var message = wire.ContentHidden
            ? _localization.GetString("Notification_ContentHidden")
            : wire.Text.Length > 0 ? wire.Text : wire.Messages.LastOrDefault()?.Text ?? string.Empty;
        var flags = NotificationFlags.None;

        if (wire.Silent)
        {
            flags |= NotificationFlags.Silent | NotificationFlags.Quiet;
        }

        if (wire.PreExisting)
        {
            flags |= NotificationFlags.PreExisting;
        }

        var positive = wire.Actions.FirstOrDefault(a => !a.AcceptsReply)?.Title;

        return new PhoneNotification
        {
            Key = KeyOn(phone, wire.Key),
            PhoneId = phone,
            AppId = wire.AppId,
            AppName = wire.AppName,
            Title = wire.Title,
            Subtitle = wire.ConversationTitle,
            Message = message,
            Date = wire.PostedAt?.ToDateTimeOffset().ToLocalTime(),
            Category = ToCategory(wire.Category),
            Flags = flags,
            PositiveActionLabel = wire.Category == WireCategory.IncomingCall ? CallAction(wire, answer: true)?.Title : positive,
            NegativeActionLabel = wire.Dismissible || wire.Category == WireCategory.IncomingCall ? _localization.GetString("Notification_Dismiss") : null,
            Actions = [.. wire.Actions.Select(a => new NotificationButton((int)a.Index, a.Title, a.AcceptsReply))],
            LargeIconPng = wire.LargeIconPng.IsEmpty ? null : wire.LargeIconPng.ToByteArray(),
            PictureJpeg = wire.PictureJpeg.IsEmpty || wire.ContentHidden ? null : wire.PictureJpeg.ToByteArray(),
        };
    }

    private sealed class Mirror
    {
        public NotificationMirrorState State { get; } = new();

        public ConcurrentDictionary<string, WireNotification> Current { get; } = new();

        public bool Connected { get; set; }
    }
}
