using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Core.Devices;
using Fenpo.Core.Notifications;
using Fenpo.Core.Settings;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;

namespace Fenpo.App.ViewModels;

/// <summary>
/// Notifications grouped by app.
/// </summary>
/// <param name="AppName">App name.</param>
/// <param name="AppIcon">Icon, if cached.</param>
/// <param name="AppInitial">Fallback initial.</param>
/// <param name="AppBrush">Fallback tile color.</param>
/// <param name="CountText">"2 bildirim".</param>
/// <param name="Rows">Notifications of the app, newest first.</param>
public sealed record NotificationGroupViewModel(string AppName, ImageSource? AppIcon, string AppInitial, Brush AppBrush, string CountText, IReadOnlyList<NotificationRowViewModel> Rows)
{
    /// <summary>Gets a value indicating whether an icon image exists.</summary>
    public bool HasAppIcon => AppIcon is not null;
}

/// <summary>
/// Notifications page: filter, groups by app, dismiss one or all.
/// </summary>
public sealed partial class NotificationsViewModel : ObservableObject, IDisposable
{
    /// <summary>The filter that shows the last days.</summary>
    public const int HistoryFilter = 4;

    private readonly NotificationStore _store;
    private readonly NotificationRouter _router;
    private readonly AppIconService _icons;
    private readonly LocalizationService _localization;
    private readonly ClipboardSync _clipboard;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly IPhoneStatusSource _status;
    private readonly NotificationHistory _history;
    private readonly ISettingsStore _settings;
    private readonly DevicesViewModel _devices;

    /// <summary>
    /// Initializes a new instance of the <see cref="NotificationsViewModel"/> class.
    /// </summary>
    /// <param name="store">Notification store.</param>
    /// <param name="router">Sends actions to the phone.</param>
    /// <param name="icons">App icons.</param>
    /// <param name="localization">Strings.</param>
    /// <param name="clipboard">Takes copied codes.</param>
    /// <param name="status">Phone status, for the notice when the iPhone refuses notification access.</param>
    /// <param name="history">Notifications of the last days.</param>
    /// <param name="settings">Whether they are kept.</param>
    /// <param name="devices">The paired phones, to tell whose a notification is.</param>
    public NotificationsViewModel(NotificationStore store, NotificationRouter router, AppIconService icons, LocalizationService localization, ClipboardSync clipboard, IPhoneStatusSource status, NotificationHistory history, ISettingsStore settings, DevicesViewModel devices)
    {
        _devices = devices;
        _history = history;
        _settings = settings;
        KeepsHistory = settings.Current.KeepNotificationHistory;
        _clipboard = clipboard;
        _status = status;
        _status.Changed += OnStatusChanged;
        NotificationsRefused = IsRefused();
        _store = store;
        _router = router;
        _icons = icons;
        _localization = localization;
        _store.Changed += OnChanged;
        Refresh();
    }

    /// <summary>Gets the groups to show.</summary>
    public ObservableCollection<NotificationGroupViewModel> Groups { get; } = [];

    /// <summary>Gets or sets the filter: 0 all, 1 messages, 2 calls, 3 other, 4 the last days.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsHistory))]
    public partial int FilterIndex { get; set; }

    /// <summary>Gets or sets a value indicating whether the iPhone refuses to share its notifications.</summary>
    [ObservableProperty]
    public partial bool NotificationsRefused { get; set; }

    /// <summary>Gets a value indicating whether the notifications of the last days show instead of those on the phone.</summary>
    public bool ShowsHistory => FilterIndex == HistoryFilter;

    /// <summary>Gets or sets a value indicating whether notifications are kept after they were cleared.</summary>
    [ObservableProperty]
    public partial bool KeepsHistory { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone has no notifications.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    /// <summary>Gets or sets a value indicating whether the kept list is on, but has nothing yet.</summary>
    [ObservableProperty]
    public partial bool IsHistoryEmpty { get; set; }

    /// <inheritdoc/>
    public void Dispose()
    {
        _store.Changed -= OnChanged;
        _status.Changed -= OnStatusChanged;
    }

    private bool IsRefused() => _status.StatusOf(PhoneKind.Iphone).NotificationsRefused;

    private void OnStatusChanged(object? sender, PhoneStatus status) => _dispatcher.Post(() => NotificationsRefused = IsRefused());

    partial void OnFilterIndexChanged(int value) => Refresh();

    // Off means gone: nothing that was kept stays behind.
    partial void OnKeepsHistoryChanged(bool value)
    {
        if (value == _settings.Current.KeepNotificationHistory)
        {
            return;
        }

        _settings.Update(s => s with { KeepNotificationHistory = value });

        if (!value)
        {
            _history.Clear();
        }

        Refresh();
    }

    [RelayCommand]
    private Task DismissAsync(string id) => _router.PerformActionAsync(id, positive: false);

    [RelayCommand]
    private Task PositiveAsync(string id) => _router.PerformActionAsync(id, positive: true);

    [RelayCommand]
    private void CopyCode(string code) => _clipboard.CopyPrivately(code);

    [RelayCommand]
    private async Task ClearAllAsync()
    {
        if (ShowsHistory)
        {
            _history.Clear();
            Refresh();
            return;
        }

        foreach (var row in Groups.SelectMany(g => g.Rows).Where(r => r.CanDismiss).ToList())
        {
            await _router.PerformActionAsync(row.Id, positive: false);
        }
    }

    private void OnChanged(object? sender, EventArgs e) => _dispatcher.Post(Refresh);

    private void Refresh()
    {
        IReadOnlyList<StoredNotification> items = ShowsHistory
            ? KeepsHistory ? [.. _history.Items.Select(ToStored)] : []
            : [.. _store.Items.Where(i => Matches(i.Notification.Category))];
        Groups.Clear();

        foreach (var group in items.GroupBy(i => i.Notification.AppId).OrderByDescending(g => g.Max(i => i.Notification.Date ?? i.Notification.ReceivedAt)))
        {
            var icon = _icons.GetCachedIconPath(group.Key);
            var rows = group.Select(i => new NotificationRowViewModel(i, icon, NotificationRowViewModel.When(i.Notification, _devices.HasMany, _localization))).ToList();
            var first = rows[0];
            Groups.Add(new NotificationGroupViewModel(first.AppName, first.AppIcon, first.AppInitial, first.AppBrush, rows.Count == 1 ? _localization.GetString("Notifications_One") : _localization.Format("Notifications_Count", rows.Count), rows));
        }

        IsEmpty = Groups.Count == 0 && !ShowsHistory;
        IsHistoryEmpty = Groups.Count == 0 && ShowsHistory && KeepsHistory;
    }

    // Without a key there is nothing on the phone to clear or to answer.
    private static StoredNotification ToStored(PastNotification past) => new(string.Empty, null, new PhoneNotification
    {
        Key = string.Empty,
        AppId = past.AppId,
        AppName = past.AppName,
        Title = past.Title,
        Subtitle = past.Subtitle,
        Message = past.Message,
        Date = past.At,
        Category = past.Category,
        PhoneName = past.Phone,
    });

    private bool Matches(NotificationCategory category) => FilterIndex switch
    {
        1 => category is NotificationCategory.Social or NotificationCategory.Email,
        2 => category is NotificationCategory.IncomingCall or NotificationCategory.MissedCall or NotificationCategory.Voicemail,
        3 => category is not (NotificationCategory.Social or NotificationCategory.Email or NotificationCategory.IncomingCall or NotificationCategory.MissedCall or NotificationCategory.Voicemail),
        _ => true,
    };
}
