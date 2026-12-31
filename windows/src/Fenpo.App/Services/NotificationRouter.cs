using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Fenpo.Core.Devices;
using Fenpo.Core.Notifications;
using Fenpo.Core.Settings;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace Fenpo.App.Services;

/// <summary>
/// Routes phone notifications: keeps them in the <see cref="NotificationStore"/>, shows new ones as Windows
/// notifications with the phone's actions, removes the Windows notification when the phone removes it, and sends
/// "Clear" back to the phone. Incoming calls go to the island instead (calls service).
/// </summary>
public sealed class NotificationRouter(
    INotificationSource source,
    NotificationStore store,
    AppIconService icons,
    ISettingsStore settings,
    LocalizationService localization,
    PhoneChannel channel,
    ClipboardSync clipboard,
    NotificationHistory history,
    ILogger<NotificationRouter> logger) : IHostedService
{
    private const string _group = "phone";
    private const string _pictures = "notification-pictures";

    private readonly INotificationSource _source = source;
    private readonly NotificationStore _store = store;
    private readonly AppIconService _icons = icons;
    private readonly ISettingsStore _settings = settings;
    private readonly LocalizationService _localization = localization;
    private readonly PhoneChannel _channel = channel;
    private readonly ClipboardSync _clipboard = clipboard;
    private readonly NotificationHistory _history = history;
    private readonly ILogger<NotificationRouter> _logger = logger;
    private CancellationTokenSource? _dropDetached;
    private bool _on = settings.Current.IsOn(AppPart.Notifications);

    /// <summary>
    /// Raised from a background thread when a click on a Windows notification should open a Fenpo page.
    /// </summary>
    public event EventHandler<string>? OpenRequested;

    /// <summary>
    /// Raised when Accept or Decline is pressed on a LocalSend offer's notification, with its session.
    /// </summary>
    public event EventHandler<(string Session, bool Accept)>? LocalSendAnswered;

    /// <summary>
    /// Raised when the question whether a phone may see the screen is answered on its notification, with its id.
    /// </summary>
    public event EventHandler<(string Question, bool Allow)>? ScreenAnswered;

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        DeletePictures();

        // Turned off while another program held the file: off means gone.
        if (!_settings.Current.KeepNotificationHistory && !_history.Clear())
        {
            _logger.LogWarning("The notification history could not be deleted; the next start tries again");
        }

        _source.Added += (_, notification) => Take(notification, _store.Add);
        _source.Modified += (_, notification) => Take(notification, _store.Modify);
        _source.Removed += (_, key) => _store.Remove(key);
        _source.Reset += (_, keyPrefix) => OnReset(keyPrefix);
        _store.Received += (sender, notification) => Keep(notification);
        _settings.Changed += OnSettingsChanged;
        _store.Arrived += (sender, stored) => _ = ShowAsync(stored);
        _store.Dismissed += (sender, id) => _ = AppNotificationManager.Default.RemoveByTagAndGroupAsync(id, _group).AsTask();

        AppNotificationManager.Default.NotificationInvoked += (sender, args) => _ = OnInvokedAsync(args.Arguments, args.UserInput);

        try
        {
            AppNotificationManager.Default.Register();
        }
        catch (System.Runtime.InteropServices.COMException exception)
        {
            // Without registration Windows notifications cannot be shown; everything else keeps working.
            _logger.LogError(exception, "Windows notifications could not be registered");
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _settings.Changed -= OnSettingsChanged;
        AppNotificationManager.Default.Unregister();
        DeletePictures();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Sends the negative ("Clear") or positive action of a stored notification to the phone.
    /// </summary>
    /// <param name="id">Stable notification id.</param>
    /// <param name="positive">True for the positive action.</param>
    /// <returns>True when the phone accepted it.</returns>
    public async Task<bool> PerformActionAsync(string id, bool positive)
    {
        if (_store.KeyOf(id) is not { } key)
        {
            _logger.LogInformation("Notification {Id} is not on the phone right now", id);
            return false;
        }

        return await _source.PerformActionAsync(key, positive);
    }

    // What the user turned off is not kept, not even in memory.
    private void Take(PhoneNotification notification, Action<PhoneNotification> keep)
    {
        if (NotificationRules.IsWanted(_settings.Current, notification.Category))
        {
            keep(notification with { PhoneName = PhoneOf(notification)?.Status.Name ?? string.Empty });
        }
        else
        {
            _store.Remove(notification.Key);
        }
    }

    private KnownPhone? PhoneOf(PhoneNotification notification) => _channel.Phones.FirstOrDefault(p => notification.PhoneId is { } id ? p.Id == id : p.Linked);

    // Off takes what is in Windows' notification list along; the calls, which come the same way, go on.
    private void OnSettingsChanged(object? sender, AppSettings current)
    {
        var on = current.IsOn(AppPart.Notifications);

        if (_on && !on)
        {
            _ = AppNotificationManager.Default.RemoveByGroupAsync(_group).AsTask();
        }

        _on = on;
    }

    // Pictures from messages are kept only as long as Fenpo runs.
    private void DeletePictures()
    {
        try
        {
            Directory.Delete(Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, _pictures), recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(exception, "No pictures of earlier notifications to delete");
        }
    }

    private void Keep(PhoneNotification notification)
    {
        if (!_settings.Current.IsOn(AppPart.Notifications) || !_settings.Current.KeepNotificationHistory)
        {
            return;
        }

        try
        {
            _history.Add(notification, () => _settings.Current.KeepNotificationHistory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CryptographicException)
        {
            _logger.LogWarning(exception, "Keeping a notification in the history failed");
        }
    }

    private void OnReset(string keyPrefix)
    {
        _store.Detach(keyPrefix);

        // After a reconnect the phone re-sends what it still has as pre-existing; whatever is not back in a minute is gone.
        _dropDetached?.Cancel();
        _dropDetached = new CancellationTokenSource();
        var token = _dropDetached.Token;
        _ = Task.Delay(TimeSpan.FromMinutes(1), token).ContinueWith(_ => _store.DropDetached(), token, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
    }

    private async Task ShowAsync(StoredNotification stored)
    {
        var notification = stored.Notification;

        if (notification.Category == NotificationCategory.IncomingCall || !_settings.Current.IsOn(AppPart.Notifications))
        {
            return;
        }

        if (_settings.Current.PhoneApps.All(a => a.AppId != notification.AppId))
        {
            _settings.Update(s => NotificationRules.Remember(s, notification.AppId, notification.AppName));
        }

        var code = OneTimeCode.Find(notification.Title, $"{notification.Subtitle}\n{notification.Message}");

        if (code is not null && _settings.Current.CopyCodes)
        {
            _clipboard.CopyPrivately(code);
        }

        if (!_settings.Current.ShowNotifications)
        {
            return;
        }

        // A Focus on that phone keeps the PC quiet too; the notification is still listed.
        if (_settings.Current.FocusSync && PhoneOf(notification)?.Status.FocusActive == true)
        {
            return;
        }

        var show = NotificationRules.Decide(_settings.Current, notification.AppId, TimeOnly.FromDateTime(DateTime.Now));

        if (show == NotificationShow.ListOnly)
        {
            return;
        }

        try
        {
            if (show == NotificationShow.WithoutText)
            {
                await ShowWithoutTextAsync(stored, code);
                return;
            }

            var builder = new AppNotificationBuilder()
                .AddText(string.IsNullOrEmpty(notification.Title) ? notification.AppName : notification.Title)
                .AddText(string.IsNullOrEmpty(notification.Subtitle) ? notification.Message : $"{notification.Subtitle}\n{notification.Message}")
                .SetAttributionText(_channel.Phones.Count > 1 && notification.PhoneName.Length > 0 ? $"{notification.AppName} · {notification.PhoneName}" : notification.AppName)
                .SetTag(stored.Id)
                .SetGroup(_group);

            if (notification.Date is { } date)
            {
                builder.SetTimeStamp(date.LocalDateTime);
            }

            // An Android sender photo goes in the round logo spot; otherwise the app's icon.
            if (SenderPhotoPath(notification) is { } photo)
            {
                builder.SetAppLogoOverride(new Uri(photo), AppNotificationImageCrop.Circle);
            }
            else if (await _icons.GetIconPathAsync(notification.AppId) is { } icon)
            {
                builder.SetAppLogoOverride(new Uri(icon), AppNotificationImageCrop.Default);
            }

            if (PicturePath(notification) is { } picture)
            {
                builder.SetInlineImage(new Uri(picture));
            }

            if (code is not null)
            {
                builder.AddButton(CopyButton(_localization.Format(_settings.Current.CopyCodes ? "Notification_CopiedCode" : "Notification_CopyCode", code), code));
            }

            if (notification.Actions.Count > 0)
            {
                AddPhoneActions(builder, notification, stored.Id, room: code is null ? 4 : 3);
            }
            else if (notification.PositiveActionLabel is { } positive)
            {
                builder.AddButton(new AppNotificationButton(positive).AddArgument("action", "positive").AddArgument("id", stored.Id));
            }

            if (notification.NegativeActionLabel is not null)
            {
                builder.AddButton(new AppNotificationButton(_localization.GetString("Notification_Dismiss")).AddArgument("action", "negative").AddArgument("id", stored.Id));
            }

            var appNotification = builder.BuildNotification();
            appNotification.ExpiresOnReboot = true;
            AppNotificationManager.Default.Show(appNotification);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Showing notification {Id} from {App} failed", stored.Id, notification.AppName);
        }
    }

    private static AppNotificationButton CopyButton(string label, string text) => new AppNotificationButton(label).AddArgument("action", "copy").AddArgument("text", text);

    // For screens others can see: the app's name and icon, nothing of what it says. The code stays off the button too.
    private async Task ShowWithoutTextAsync(StoredNotification stored, string? code)
    {
        var builder = new AppNotificationBuilder()
            .AddText(stored.Notification.AppName)
            .AddText(_localization.GetString("Notification_HiddenText"))
            .SetTag(stored.Id)
            .SetGroup(_group);

        if (await _icons.GetIconPathAsync(stored.Notification.AppId) is { } icon)
        {
            builder.SetAppLogoOverride(new Uri(icon), AppNotificationImageCrop.Default);
        }

        if (code is not null)
        {
            builder.AddButton(CopyButton(_localization.GetString("Notification_CopyHiddenCode"), code));
        }

        var notification = builder.BuildNotification();
        notification.ExpiresOnReboot = true;
        AppNotificationManager.Default.Show(notification);
    }

    // A reply that did not reach the phone is not lost: it stays in a notification that can send it again.
    private void ShowReplyFailed(string id, int index, string reply)
    {
        var notification = new AppNotificationBuilder()
            .AddText(_localization.GetString("Notification_ReplyFailed"))
            .AddText(reply)
            .AddButton(new AppNotificationButton(_localization.GetString("Notification_ReplyAgain")).AddArgument("action", "run").AddArgument("index", index.ToString(CultureInfo.InvariantCulture)).AddArgument("id", id).AddArgument("again", reply))
            .AddButton(CopyButton(_localization.GetString("Notification_CopyReply"), reply))
            .SetTag("reply-" + id)
            .BuildNotification();
        AppNotificationManager.Default.Show(notification);
    }

    // Android's own buttons: the first reply action gets a text box, the others plain buttons; Windows shows at most
    // five buttons, one of which stays for "Clear" and one for a code.
    private void AddPhoneActions(AppNotificationBuilder builder, PhoneNotification notification, string id, int room)
    {
        var reply = notification.Actions.FirstOrDefault(a => a.AcceptsReply);

        if (reply is not null)
        {
            builder.AddTextBox("reply", _localization.GetString("Notification_ReplyHint"), string.Empty);
            builder.AddButton(new AppNotificationButton(reply.Title).AddArgument("action", "run").AddArgument("index", reply.Index.ToString(CultureInfo.InvariantCulture)).AddArgument("id", id).SetInputId("reply"));
        }

        foreach (var action in notification.Actions.Where(a => !a.AcceptsReply).Take(reply is null ? room : room - 1))
        {
            builder.AddButton(new AppNotificationButton(action.Title).AddArgument("action", "run").AddArgument("index", action.Index.ToString(CultureInfo.InvariantCulture)).AddArgument("id", id));
        }
    }

    private string? SenderPhotoPath(PhoneNotification notification) => SaveImage(notification.LargeIconPng, "people", ".png");

    private string? PicturePath(PhoneNotification notification) => SaveImage(notification.PictureJpeg, _pictures, ".jpg");

    // Windows shows images of a notification from files only.
    private string? SaveImage(byte[]? image, string name, string extension)
    {
        if (image is not { Length: > 0 })
        {
            return null;
        }

        try
        {
            var folder = Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, name);
            var path = Path.Combine(folder, Convert.ToHexStringLower(SHA256.HashData(image))[..16] + extension);

            if (!File.Exists(path))
            {
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(path, image);
            }

            return path;
        }
        catch (IOException exception)
        {
            _logger.LogDebug(exception, "Saving an image of a notification failed");
            return null;
        }
    }

    private async Task OnInvokedAsync(IDictionary<string, string> arguments, IDictionary<string, string> userInput)
    {
        if (arguments.TryGetValue(LocalSendBridge.Argument, out var session))
        {
            LocalSendAnswered?.Invoke(this, (session, arguments.TryGetValue("answer", out var answer) && answer == "accept"));
            return;
        }

        // A click beside the buttons is no answer; the question stays open in the notification center.
        if (arguments.TryGetValue(ScreenPermission.Argument, out var question))
        {
            ScreenAnswered?.Invoke(this, (question, arguments.TryGetValue("answer", out var said) && said == "allow"));
            return;
        }

        // The phone rang the PC: "Stop" takes the ringing notification away, and with it the sound.
        if (arguments.TryGetValue("ring", out _))
        {
            await AppNotificationManager.Default.RemoveByTagAsync(PhoneActions.RingTag);
            return;
        }

        // Fenpo's own notifications (received files): "Show" selects the file, a click opens their page.
        if (arguments.TryGetValue("reveal", out var reveal))
        {
            if (File.Exists(reveal))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{reveal}\"") { UseShellExecute = true });
            }

            return;
        }

        if (arguments.TryGetValue("copyfile", out var taken))
        {
            _ = _clipboard.CopyFileAsync(taken);
            return;
        }

        if (arguments.TryGetValue("page", out var page))
        {
            OpenRequested?.Invoke(this, page);
            return;
        }

        if (arguments.TryGetValue("action", out var copy) && copy == "copy" && arguments.TryGetValue("text", out var copied))
        {
            _clipboard.CopyPrivately(copied);
            return;
        }

        if (!arguments.TryGetValue("action", out var action) || !arguments.TryGetValue("id", out var id))
        {
            // A click on the notification itself, not on one of its buttons.
            OpenRequested?.Invoke(this, "Notifications");
            return;
        }

        if (action == "run")
        {
            var key = _store.KeyOf(id);
            var index = arguments.TryGetValue("index", out var text) && int.TryParse(text, CultureInfo.InvariantCulture, out var parsed) ? parsed : -1;
            var reply = userInput.TryGetValue("reply", out var typed) && typed.Length > 0 ? typed : arguments.TryGetValue("again", out var again) ? again : null;
            var ran = key is not null && index >= 0 && await _source.RunActionAsync(key, index, reply);
            _logger.LogInformation("Toast phone action {Index} on {Id}: {Sent}", index, id, ran.ToString(CultureInfo.InvariantCulture));

            if (!ran && reply is not null)
            {
                ShowReplyFailed(id, index, reply);
            }

            return;
        }

        var accepted = await PerformActionAsync(id, action == "positive");
        _logger.LogInformation("Toast action {Action} on {Id}: {Accepted}", action, id, accepted.ToString(CultureInfo.InvariantCulture));
    }
}
