using System.Collections.Concurrent;
using Fenpo.Core.Notifications;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Fenpo.App.Services;

/// <summary>
/// The PC's notifications on the phones (pc_notification.proto): reads Windows' notifications with its user's permission
/// and sends those of the picked apps to every phone that wants them, and their removal. Every app that shows a notification is
/// remembered so it can be picked in Settings. Fenpo's own notifications (the phone's, mirrored) are never sent back.
/// </summary>
public sealed class PcNotificationForwarder(PhoneChannel channel, ISettingsStore settings, ILogger<PcNotificationForwarder> logger) : IHostedService
{
    // The listener's change event does not reach desktop apps; Windows' list is read this often instead.
    private static readonly TimeSpan _interval = TimeSpan.FromSeconds(2);

    // While no phone takes them, the list is only read for the apps to pick in Settings. Reading it costs a call to
    // Windows for every notification in it.
    private static readonly TimeSpan _idleInterval = TimeSpan.FromMinutes(1);

    // On BLE the sealed message must stay under 4096 bytes.
    private const int _bleTextLimit = 1500;

    private readonly PhoneChannel _channel = channel;
    private readonly ISettingsStore _settings = settings;
    private readonly ILogger<PcNotificationForwarder> _logger = logger;
    private readonly ConcurrentDictionary<string, byte[]> _icons = new();
    private readonly CancellationTokenSource _stopping = new();
    private HashSet<uint> _known = [];
    private HashSet<uint> _sent = [];
    private HashSet<uint> _listed = [];
    private bool _primed;
    private bool _taking;
    private DateTimeOffset? _left;
    private long _readAt;
    private string _ownId = string.Empty;

    /// <summary>
    /// Gets a value indicating whether Windows lets Fenpo read the PC's notifications.
    /// </summary>
    public bool HasAccess => UserNotificationListener.Current.GetAccessStatus() == UserNotificationListenerAccessStatus.Allowed;

    /// <summary>
    /// Asks Windows for access to the PC's notifications. Call on the UI thread; Windows may show its own prompt.
    /// </summary>
    /// <returns>True when allowed.</returns>
    public async Task<bool> RequestAccessAsync()
    {
        var status = await UserNotificationListener.Current.RequestAccessAsync();
        _logger.LogInformation("Access to the PC's notifications: {Status}", status);
        return status == UserNotificationListenerAccessStatus.Allowed;
    }

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _ownId = Windows.ApplicationModel.AppInfo.Current.AppUserModelId;
        _ = Task.Run(() => RunAsync(_stopping.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _stopping.Cancel();
        return Task.CompletedTask;
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var phoneTakes = _settings.Current.PcNotificationsToPhone && _channel.AnyOffers(Capability.PcNotifications);

                if ((phoneTakes || _taking || !_primed || System.Diagnostics.Stopwatch.GetElapsedTime(_readAt) >= _idleInterval) && HasAccess)
                {
                    _readAt = System.Diagnostics.Stopwatch.GetTimestamp();
                    await ReadAsync(phoneTakes);
                }
            }
            catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
            {
                _logger.LogWarning(exception, "Reading the PC's notifications failed");
            }

            try
            {
                await Task.Delay(_interval, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task ReadAsync(bool phoneTakes)
    {
        var listed = await UserNotificationListener.Current.GetNotificationsAsync(NotificationKinds.Toast);
        var ids = listed.Select(n => n.Id).ToHashSet();
        var started = phoneTakes && !_taking;

        if (_primed && phoneTakes == _taking && ids.SetEquals(_listed))
        {
            return;
        }

        var wasTaking = _taking;
        _taking = phoneTakes;
        var notifications = listed
            .Where(n => n.AppInfo?.AppUserModelId is { } id && id != _ownId)
            .ToList();
        Remember(notifications);

        var current = notifications.Select(n => n.Id).ToHashSet();

        if (_primed && wasTaking && !phoneTakes && _settings.Current.PcNotificationsToPhone)
        {
            _left = DateTimeOffset.Now;
        }

        // The phone was here before and is back: what came meanwhile and is still in the list goes to it, if wanted.
        if (_primed && started && _left is { } left)
        {
            _left = null;

            if (_settings.Current.PcNotificationsHeld)
            {
                _known = HeldNotifications.NotSent([.. notifications.Select(n => (n.Id, n.CreationTime))], _known, HeldNotifications.Since(left, DateTimeOffset.Now));
                started = false;
            }
        }

        // What was already there when Fenpo started (or the phone came) is not news.
        if (!_primed || !phoneTakes || started)
        {
            // While the phone is away, what it knew stays noted.
            if (_left is null)
            {
                _known = current;
            }

            _listed = ids;
            _sent.Clear();
            _primed = true;
            return;
        }

        var picked = _settings.Current.PcNotificationApps.Where(a => a.Send).Select(a => a.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var notification in notifications.Where(n => !_known.Contains(n.Id) && picked.Contains(n.AppInfo.AppUserModelId)))
        {
            if (await SendAsync(notification))
            {
                _sent.Add(notification.Id);
            }
        }

        foreach (var gone in _sent.Where(id => !current.Contains(id)).ToList())
        {
            await _channel.SendToEveryAsync(Capability.PcNotifications, new Envelope { PcNotificationRemoved = new PcNotificationRemoved { Id = gone.ToString(System.Globalization.CultureInfo.InvariantCulture) } });
            _sent.Remove(gone);
        }

        _known = current;
        _listed = ids;
    }

    private async Task<bool> SendAsync(UserNotification notification)
    {
        var sent = false;

        foreach (var phone in _channel.Offering(Capability.PcNotifications))
        {
            sent |= await SendAsync(phone, notification);
        }

        return sent;
    }

    private async Task<bool> SendAsync(string phone, UserNotification notification)
    {
        var texts = notification.Notification.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements().Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)).ToList() ?? [];
        var overWifi = _channel.IsOnWifi(phone);
        var text = string.Join(Environment.NewLine, texts.Skip(1));

        if (!overWifi && text.Length > _bleTextLimit)
        {
            text = text[.._bleTextLimit];
        }

        var message = new PcNotification
        {
            Id = notification.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            AppId = notification.AppInfo.AppUserModelId,
            AppName = notification.AppInfo.DisplayInfo?.DisplayName ?? string.Empty,
            Title = texts.FirstOrDefault() ?? string.Empty,
            Text = text,
            PostedAt = Timestamp.FromDateTimeOffset(notification.CreationTime),
        };

        if (overWifi && await IconAsync(notification) is { Length: > 0 } icon)
        {
            message.AppIconPng = ByteString.CopyFrom(icon);
        }

        var sent = await _channel.SendToAsync(phone, new Envelope { PcNotification = message });
        _logger.LogInformation("PC notification from {App} to {Phone}: {Sent}", message.AppId, _channel.NameOf(phone), sent);
        return sent;
    }

    // The app's logo at 64x64, once per app.
    private async Task<byte[]?> IconAsync(UserNotification notification)
    {
        var id = notification.AppInfo.AppUserModelId;

        if (_icons.TryGetValue(id, out var cached))
        {
            return cached;
        }

        try
        {
            var logo = notification.AppInfo.DisplayInfo.GetLogo(new Windows.Foundation.Size(64, 64));
            using var stream = await logo.OpenReadAsync();
            var bytes = new byte[stream.Size];
            using var reader = new Windows.Storage.Streams.DataReader(stream);
            await reader.LoadAsync((uint)stream.Size);
            reader.ReadBytes(bytes);
            _icons[id] = bytes;
            return bytes;
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or IOException)
        {
            _icons[id] = [];
            return null;
        }
    }

    // Every app that shows a notification can be picked in Settings; new ones start unpicked.
    private void Remember(List<UserNotification> notifications)
    {
        var known = _settings.Current.PcNotificationApps;
        var added = notifications
            .Select(n => n.AppInfo)
            .Where(app => known.All(k => !string.Equals(k.Id, app.AppUserModelId, StringComparison.OrdinalIgnoreCase)))
            .GroupBy(app => app.AppUserModelId, StringComparer.OrdinalIgnoreCase)
            .Select(group => new PcNotificationApp(group.Key, group.First().DisplayInfo?.DisplayName ?? group.Key, false))
            .ToList();

        if (added.Count > 0)
        {
            _settings.Update(s => s with { PcNotificationApps = [.. s.PcNotificationApps, .. added] });
        }
    }
}
