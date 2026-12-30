using Fenpo.Core.Settings;

namespace Fenpo.Core.Notifications;

/// <summary>
/// How an app's notifications appear on the PC.
/// </summary>
public enum NotificationShow
{
    /// <summary>As a Windows notification.</summary>
    Show,

    /// <summary>As a Windows notification that only names the app.</summary>
    WithoutText,

    /// <summary>In Fenpo's list only.</summary>
    ListOnly,
}

/// <summary>
/// A phone app that showed a notification, and what its user chose for it.
/// </summary>
/// <param name="AppId">Bundle or package id.</param>
/// <param name="Name">The app's name.</param>
/// <param name="Show">How its notifications appear.</param>
public sealed record PhoneAppRule(string AppId, string Name, NotificationShow Show = NotificationShow.Show);

/// <summary>
/// Decides how a phone notification appears on the PC: by app, by time of day and with or without its text.
/// </summary>
public static class NotificationRules
{
    // The phone's apps are few; a list that grows without end is a mistake somewhere.
    private const int _maxApps = 200;

    /// <summary>
    /// Whether the user wants a kind of notification at all: calls come as notifications too, and belong to the calls.
    /// </summary>
    /// <param name="settings">Settings.</param>
    /// <param name="category">Kind.</param>
    /// <returns>False when its feature is off.</returns>
    public static bool IsWanted(AppSettings settings, NotificationCategory category) => settings.IsOn(category is NotificationCategory.IncomingCall or NotificationCategory.MissedCall ? AppPart.Calls : AppPart.Notifications);

    /// <summary>
    /// Decides how a notification appears.
    /// </summary>
    /// <param name="settings">The user's choices.</param>
    /// <param name="appId">App of the notification.</param>
    /// <param name="now">Local time.</param>
    /// <returns>How it appears.</returns>
    public static NotificationShow Decide(AppSettings settings, string appId, TimeOnly now)
    {
        var show = settings.PhoneApps.FirstOrDefault(a => a.AppId == appId)?.Show ?? NotificationShow.Show;

        if (show == NotificationShow.ListOnly || (settings.QuietHours && InQuietHours(settings.QuietFrom, settings.QuietTo, now)))
        {
            return NotificationShow.ListOnly;
        }

        return settings.HideNotificationText ? NotificationShow.WithoutText : show;
    }

    /// <summary>
    /// Says whether a time lies in the quiet hours, which may go past midnight.
    /// </summary>
    /// <param name="from">Start, included.</param>
    /// <param name="to">End, not included. The same time as the start means no quiet hours.</param>
    /// <param name="now">Local time.</param>
    /// <returns>True in the quiet hours.</returns>
    public static bool InQuietHours(TimeOnly from, TimeOnly to, TimeOnly now) => from <= to ? now >= from && now < to : now >= from || now < to;

    /// <summary>
    /// Adds an app to the list the user chooses from.
    /// </summary>
    /// <param name="settings">Settings.</param>
    /// <param name="appId">App.</param>
    /// <param name="name">Its name.</param>
    /// <returns>The same settings when the app is known already.</returns>
    public static AppSettings Remember(AppSettings settings, string appId, string name) => appId.Length == 0 || settings.PhoneApps.Count >= _maxApps || settings.PhoneApps.Any(a => a.AppId == appId)
            ? settings
            : settings with { PhoneApps = [.. settings.PhoneApps, new PhoneAppRule(appId, name)] };
}
